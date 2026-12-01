using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Autodesk.AutoCAD.Runtime;
using CadVideo.Core;
using Polyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace CadVideo
{
    /// <summary>UI 线程专用：把托管的三角形批次转成 AutoCAD 原生集合。</summary>
    internal sealed class NativeBatch : IDisposable
    {
        internal readonly Point3dCollection Points;
        internal readonly IntegerCollection Faces;
        internal readonly FaceData FaceData = new FaceData();
        internal readonly EdgeData EdgeData = new EdgeData();

        internal NativeBatch(VectorChunk batch)
        {
            var points = new Point3d[batch.Vertices.Length];
            for (int i = 0; i < points.Length; i++)
            {
                Vec3 v = batch.Vertices[i];
                points[i] = new Point3d(v.X, v.Y, v.Z);
            }
            Points = new Point3dCollection(points);
            Faces = new IntegerCollection(batch.Faces);
            var colors = new EntityColor[batch.Colors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                int c = batch.Colors[i];
                colors[i] = new EntityColor((byte)(c >> 16), (byte)(c >> 8), (byte)c);
            }
            FaceData.SetTrueColors(colors);
            EdgeData.SetVisibility(new byte[batch.Colors.Length * 3]); // 隐藏所有三角形边
        }
        public void Dispose() => Points.Dispose();
    }

    /// <summary>
    /// 与 AutoCAD-CS 相同的渲染钩子：只作用于瞬态锚点 Polyline，
    /// 在 WorldDraw 中用 Geometry.Shell 一次性提交整帧真彩色三角形。
    /// </summary>
    internal sealed class VideoPainter : DrawableOverrule
    {
        private readonly Polyline anchor;
        private NativeBatch[] batches = Array.Empty<NativeBatch>();
        private readonly Dictionary<double, TextStyle> fonts = new Dictionary<double, TextStyle>();
        internal long DrawCalls;
        internal string HudText = "";

        internal VideoPainter(Polyline anchor) { this.anchor = anchor; SetCustomFilter(); }

        internal void Replace(VectorBatch values)
        {
            var next = new List<NativeBatch>(values.Chunks.Length);
            try { foreach (VectorChunk chunk in values.Chunks) next.Add(new NativeBatch(chunk)); }
            catch { foreach (NativeBatch item in next) item.Dispose(); throw; }
            NativeBatch[] old = batches;
            batches = next.ToArray();
            foreach (NativeBatch item in old) item.Dispose();
        }

        private TextStyle Font(double height)
        {
            TextStyle style;
            if (fonts.TryGetValue(height, out style!)) return style;
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "isocpeur.ttf");
            style = new TextStyle { FileName = File.Exists(file) ? file : "isocp.shx", TextSize = height, XScale = 1 };
            _ = style.LoadStyleRec;
            fonts.Add(height, style);
            return style;
        }

        public override bool IsApplicable(RXObject subject) => subject.UnmanagedObject == anchor.UnmanagedObject;
        public override int SetAttributes(Drawable drawable, DrawableTraits traits)
            => base.SetAttributes(drawable, traits) | (int)DrawableAttributes.RegenDraw;

        public override bool WorldDraw(Drawable drawable, WorldDraw wd)
        {
            if (batches.Length == 0) return true;
            wd.SubEntityTraits.FillType = FillType.FillAlways;
            foreach (NativeBatch batch in batches)
                wd.Geometry.Shell(batch.Points, batch.Faces, batch.EdgeData, batch.FaceData, null!, false);
            if (HudText.Length > 0)
            {
                wd.SubEntityTraits.TrueColor = new EntityColor(16, 16, 16);
                using (var frame = new Point3dCollection(new[]
                {
                    new Point3d(-800, 400, 99), new Point3d(800, 400, 99),
                    new Point3d(800, 450, 99), new Point3d(-800, 450, 99)
                })) wd.Geometry.Polygon(frame);
                wd.SubEntityTraits.TrueColor = new EntityColor(230, 230, 230);
                wd.Geometry.Text(new Point3d(-775, 416, 100), Vector3d.ZAxis, Vector3d.XAxis, HudText, true, Font(18));
            }
            DrawCalls++;
            return true;
        }

        internal void Clear()
        {
            foreach (NativeBatch item in batches) item.Dispose();
            batches = Array.Empty<NativeBatch>();
            foreach (TextStyle font in fonts.Values) font.Dispose();
            fonts.Clear();
        }
    }

    /// <summary>
    /// 帧脉冲：隐藏 Win32 消息窗口 + 工作线程 PostMessage，避免 WM_TIMER 在 CAD
    /// 处理输入/重绘时被饿死。与 AutoCAD-CS 的 MessagePulse 同构。
    /// </summary>
    internal sealed class MessagePulse : NativeWindow, IDisposable
    {
        private const int Pulse = 0x8000 + 574;
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);

        private readonly object gate = new object();
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private readonly Action action;
        private bool stopped, pending;
        internal volatile bool DrivesFrames;

        internal MessagePulse(Action action)
        {
            this.action = action;
            CreateHandle(new CreateParams { Parent = (IntPtr)(-3), Caption = "CadVideo frame pulse" });
            try { new Thread(Run) { IsBackground = true, Name = "CadVideo frame wakeup" }.Start(); }
            catch { stop.Dispose(); DestroyHandle(); throw; }
        }

        private void Run()
        {
            try
            {
                while (!stop.WaitOne(16))
                {
                    lock (gate)
                    {
                        if (stopped || pending || !DrivesFrames) continue;
                        pending = true;
                        if (!PostMessage(Handle, Pulse, IntPtr.Zero, IntPtr.Zero)) pending = false;
                    }
                }
            }
            finally { lock (gate) stop.Dispose(); }
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == Pulse)
            {
                lock (gate) { if (stopped || !pending) return; }
                try { if (DrivesFrames) action(); }
                finally { lock (gate) pending = false; }
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (stopped) return;
                stopped = true; DrivesFrames = false; stop.Set(); DestroyHandle();
            }
        }
    }
}
