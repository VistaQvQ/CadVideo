using System;
using System.Collections.Generic;

namespace CadVideo.Core
{
    /// <summary>已投影的三角形批次；Z 只表达绘制顺序，不向 CAD 提交 3D 场景。</summary>
    public sealed class VectorChunk
    {
        public Vec3[] Vertices = Array.Empty<Vec3>();
        public int[] Faces = Array.Empty<int>();
        public int[] Colors = Array.Empty<int>();
    }

    public sealed class VectorBatch
    {
        public VectorChunk[] Chunks = Array.Empty<VectorChunk>();
        public int Triangles;
        public int Blocks;
    }

    /// <summary>
    /// 把 .cvd 色块帧转换成 CAD 可直接 Shell 的三角形批次。
    /// 屏幕坐标系与 AutoCAD-CS 一致：正交视图 1600x900，中心 (0,0)，X 向右、Y 向上。
    /// 每个 chunk 顶点数控制在 1024 以内，避免大对象堆（LOH）分配。
    /// </summary>
    public static class FramePacker
    {
        public const double ScreenWidth = 1600.0;
        public const double ScreenHeight = 900.0;
        private const int MaxVerticesPerChunk = 1024;

        public static VectorBatch Build(VideoFrame frame, int[] palette,
                                        double screenWidth = ScreenWidth,
                                        double screenHeight = ScreenHeight)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            if (palette == null) throw new ArgumentNullException(nameof(palette));
            double cellW = screenWidth / frame.Cols, cellH = screenHeight / frame.Rows;
            double halfW = screenWidth / 2.0, halfH = screenHeight / 2.0;
            var chunks = new List<VectorChunk>(Math.Max(1, frame.Blocks.Length / 256 + 1));
            var vertices = new List<Vec3>(MaxVerticesPerChunk);
            var faces = new List<int>(MaxVerticesPerChunk * 4);
            var colors = new List<int>(MaxVerticesPerChunk / 4);
            int order = 0, triangles = 0, blocks = 0;
            void Flush()
            {
                if (vertices.Count == 0) return;
                chunks.Add(new VectorChunk
                {
                    Vertices = vertices.ToArray(),
                    Faces = faces.ToArray(),
                    Colors = colors.ToArray()
                });
                vertices.Clear(); faces.Clear(); colors.Clear();
            }
            foreach (ColorBlock b in frame.Blocks)
            {
                if (b.Color < 0 || b.Color >= palette.Length) continue;
                if (vertices.Count + 4 > MaxVerticesPerChunk) Flush();
                double left = -halfW + b.X * cellW, right = -halfW + (b.X + b.W) * cellW;
                double top = halfH - b.Y * cellH, bottom = halfH - (b.Y + b.H) * cellH;
                double z = order++ * 0.0001; // 与 AutoCAD-CS 相同的面序策略
                int color = palette[b.Color];
                int i0 = vertices.Count;
                vertices.Add(new Vec3(left, bottom, z));
                vertices.Add(new Vec3(right, bottom, z));
                vertices.Add(new Vec3(right, top, z));
                vertices.Add(new Vec3(left, top, z));
                faces.Add(3); faces.Add(i0); faces.Add(i0 + 1); faces.Add(i0 + 2); colors.Add(color);
                faces.Add(3); faces.Add(i0); faces.Add(i0 + 2); faces.Add(i0 + 3); colors.Add(color);
                triangles += 2; blocks++;
            }
            Flush();
            return new VectorBatch { Chunks = chunks.ToArray(), Triangles = triangles, Blocks = blocks };
        }
    }
}
