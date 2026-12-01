using System;
using System.Diagnostics;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using Autodesk.AutoCAD.Runtime;
using CadVideo.Core;
using Acad = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Exception = System.Exception;
using Polyline = Autodesk.AutoCAD.DatabaseServices.Polyline;

namespace CadVideo
{
    internal sealed record PlayRequest(int Generation, int FrameIndex, long Stamp);
    internal sealed record PreparedFrame(PlayRequest Request, VectorBatch Batch, int Blocks, double BuildMs);

    /// <summary>
    /// 播放会话：文件解码与三角化在后台线程（LatestWorker），AutoCAD UI 线程只做
    /// 原生对象转换 + TransientManager 刷新，帧由隐藏窗口 PostMessage 驱动。
    /// </summary>
    internal sealed class VideoPlayer : IDisposable
    {
        internal static VideoPlayer? Current;

        private readonly Document doc;
        private readonly ViewTableRecord savedView;
        private readonly object savedGrid, savedCursor, savedUcs, savedLineweight, savedCursorType, savedPickbox;
        private readonly bool savedOverruling;
        private readonly Polyline anchor = new Polyline(4);
        private readonly VideoPainter painter;
        private readonly IntegerCollection viewports = new IntegerCollection();
        private readonly Stopwatch clock = new Stopwatch();
        private MessagePulse? pulse;
        private LatestWorker<PlayRequest, PreparedFrame>? worker;
        private VideoFile? file;
        private readonly System.Collections.Generic.List<VideoFile> retiredFiles =
            new System.Collections.Generic.List<VideoFile>();
        private bool disposed, playing, inTick, loop = true, registered, added;
        private int generation, frameIndex;
        private double videoTime, lastWall;
        private string sourceName = "";

        internal bool IsPlaying => playing;
        internal bool Loop { get => loop; set => loop = value; }
        internal VideoFile? File => file;
        internal double Position => videoTime;
        internal int FrameIndex => frameIndex;

        internal VideoPlayer(Document document)
        {
            doc = document;
            savedView = doc.Editor.GetCurrentView();
            savedGrid = Acad.GetSystemVariable("GRIDMODE");
            savedCursor = Acad.GetSystemVariable("CURSORSIZE");
            savedUcs = Acad.GetSystemVariable("UCSICON");
            savedLineweight = Acad.GetSystemVariable("LWDISPLAY");
            savedCursorType = Acad.GetSystemVariable("CURSORTYPE");
            savedPickbox = Acad.GetSystemVariable("PICKBOX");
            savedOverruling = Overrule.Overruling;
            anchor.AddVertexAt(0, new Point2d(-800, -450), 0, 0, 0);
            anchor.AddVertexAt(1, new Point2d(800, -450), 0, 0, 0);
            anchor.AddVertexAt(2, new Point2d(800, 450), 0, 0, 0);
            anchor.AddVertexAt(3, new Point2d(-800, 450), 0, 0, 0);
            anchor.Closed = true;
            painter = new VideoPainter(anchor);
        }

        private static string LogDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string path = Path.Combine(root, "CadVideo", "logs");
                Directory.CreateDirectory(path);
                return path;
            }
        }

        /// <summary>打开 .cvd 文件并准备首帧；可在 Start 之前或播放中调用。</summary>
        internal void Load(string path)
        {
            VideoFile next = new VideoFile(path);
            VideoFile? old = file;
            file = next;
            sourceName = System.IO.Path.GetFileName(path);
            frameIndex = 0;
            videoTime = 0;
            playing = false;
            generation++;
            PreparedFrame prepared = Prepare(new PlayRequest(generation, 0, Stopwatch.GetTimestamp()));
            painter.Replace(prepared.Batch);
            // 后台线程可能仍持有旧文件的读取请求：延迟到会话结束统一释放，避免竞态。
            if (old != null) retiredFiles.Add(old);
            UpdateHud();
            if (added) Present();
        }

        internal void Start()
        {
            try
            {
                ResetView();
                Acad.SetSystemVariable("GRIDMODE", 0);
                Acad.SetSystemVariable("CURSORSIZE", (short)1);
                Acad.SetSystemVariable("UCSICON", (short)0);
                Acad.SetSystemVariable("LWDISPLAY", (short)1);
                Overrule.AddOverrule(RXObject.GetClass(typeof(Polyline)), painter, false);
                registered = true;
                Overrule.Overruling = true;
                added = TransientManager.CurrentTransientManager.AddTransient(
                    anchor, TransientDrawingMode.DirectShortTerm, 129, viewports);
                if (!added) throw new InvalidOperationException("AutoCAD rejected the transient drawable.");
                worker = new LatestWorker<PlayRequest, PreparedFrame>(Prepare);
                pulse = new MessagePulse(Tick) { DrivesFrames = true };
                lastWall = 0;
                clock.Start();
                playing = file != null;
                UpdateHud();
                Present();
                Current = this;
            }
            catch { Dispose(); throw; }
        }

        private PreparedFrame Prepare(PlayRequest request)
        {
            long stamp = Stopwatch.GetTimestamp();
            VideoFile source = file ?? throw new InvalidOperationException("No video loaded.");
            VideoFrame? frame = source.ReadFrame(request.FrameIndex);
            if (frame == null) throw new InvalidDataException("Frame out of range: " + request.FrameIndex);
            VectorBatch batch = FramePacker.Build(frame, source.Palette);
            return new PreparedFrame(request, batch, batch.Blocks,
                                     (Stopwatch.GetTimestamp() - stamp) * 1000.0 / Stopwatch.Frequency);
        }

        private void Tick()
        {
            if (disposed || inTick || file == null) return;
            inTick = true;
            try
            {
                Exception? error = worker?.TakeError();
                if (error != null) throw new InvalidOperationException("Frame preparation failed.", error);
                double now = clock.Elapsed.TotalSeconds;
                VideoFile source = file;
                if (playing)
                {
                    double dt = now - lastWall;
                    lastWall = now;
                    videoTime += dt;
                    if (videoTime >= source.Duration)
                    {
                        if (loop) videoTime = 0;
                        else { videoTime = source.Duration; playing = false; }
                    }
                    int target = source.IndexAt(videoTime);
                    if (target != frameIndex)
                    {
                        frameIndex = target;
                        generation++;
                        worker?.Submit(new PlayRequest(generation, frameIndex, Stopwatch.GetTimestamp()));
                    }
                }
                else lastWall = now;

                PreparedFrame? ready = worker?.Take();
                if (ready != null && ready.Request.Generation == generation)
                {
                    painter.Replace(ready.Batch);
                    UpdateHud();
                    Present();
                }
            }
            catch (Exception ex)
            {
                playing = false;
                try { System.IO.File.WriteAllText(System.IO.Path.Combine(LogDirectory, "error.txt"), ex.ToString()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                doc.Editor.WriteMessage("\nCadVideo stopped after an error: " + ex.Message +
                                        "\nDetails: %LOCALAPPDATA%/CadVideo/logs/error.txt\n");
            }
            finally { inTick = false; }
        }

        private void Present()
        {
            TransientManager.CurrentTransientManager.UpdateTransient(anchor, viewports);
            doc.Editor.UpdateScreen();
        }

        private void UpdateHud()
        {
            VideoFile? source = file;
            if (source == null) { painter.HudText = "CadVideo - no video loaded"; return; }
            painter.HudText = $"{sourceName}   frame {frameIndex + 1}/{source.FrameCount}   " +
                              $"{videoTime:F1}/{source.Duration:F1}s   " +
                              (playing ? (loop ? "LOOP" : "PLAY") : "PAUSED") +
                              $"   {painter.DrawCalls} draws";
        }

        internal void TogglePause()
        {
            if (disposed || file == null) return;
            playing = !playing;
            lastWall = clock.Elapsed.TotalSeconds;
            UpdateHud();
            Present();
        }

        internal void Pause()
        {
            if (disposed || !playing) return;
            TogglePause();
        }

        internal void Resume()
        {
            if (disposed || playing || file == null) return;
            TogglePause();
        }

        internal void Seek(double seconds)
        {
            if (disposed || file == null) return;
            videoTime = Math.Max(0, Math.Min(seconds, file.Duration));
            frameIndex = file.IndexAt(videoTime);
            generation++;
            worker?.Submit(new PlayRequest(generation, frameIndex, Stopwatch.GetTimestamp()));
            lastWall = clock.Elapsed.TotalSeconds;
        }

        private void ResetView()
        {
            using ViewTableRecord view = doc.Editor.GetCurrentView();
            view.ViewDirection = Vector3d.ZAxis;
            view.Target = Point3d.Origin;
            view.CenterPoint = Point2d.Origin;
            view.ViewTwist = 0;
            view.PerspectiveEnabled = false;
            view.Height = 900;
            view.Width = 1600;
            doc.Editor.SetCurrentView(view);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            playing = false;
            pulse?.Dispose();
            worker?.Dispose();
            clock.Stop();
            if (added) TransientManager.CurrentTransientManager.EraseTransient(anchor, viewports);
            if (registered) Overrule.RemoveOverrule(RXObject.GetClass(typeof(Polyline)), painter);
            painter.Clear();
            painter.Dispose();
            anchor.Dispose();
            if (!savedOverruling) Overrule.Overruling = false;
            file?.Dispose();
            file = null;
            foreach (VideoFile retired in retiredFiles) retired.Dispose();
            retiredFiles.Clear();
            if (Acad.DocumentManager.MdiActiveDocument == doc)
            {
                doc.Editor.SetCurrentView(savedView);
                Acad.SetSystemVariable("GRIDMODE", savedGrid);
                Acad.SetSystemVariable("UCSICON", savedUcs);
                Acad.SetSystemVariable("LWDISPLAY", savedLineweight);
                doc.Editor.UpdateScreen();
            }
            Acad.SetSystemVariable("CURSORTYPE", savedCursorType);
            Acad.SetSystemVariable("PICKBOX", savedPickbox);
            Acad.SetSystemVariable("CURSORSIZE", savedCursor);
            savedView.Dispose();
            if (ReferenceEquals(Current, this)) Current = null;
        }
    }
}
