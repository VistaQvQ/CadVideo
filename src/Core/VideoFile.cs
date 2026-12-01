using System;
using System.IO;
using System.Text;

namespace CadVideo.Core
{
    public readonly struct Vec3
    {
        public readonly double X, Y, Z;
        public Vec3(double x, double y, double z = 0.0) { X = x; Y = y; Z = z; }
        public override string ToString() => $"({X:F1},{Y:F1},{Z:F4})";
    }

    public readonly struct ColorBlock
    {
        public readonly int X, Y, W, H, Color;
        public ColorBlock(int x, int y, int w, int h, int color)
        { X = x; Y = y; W = w; H = h; Color = color; }
        public int Area => W * H;
    }

    public sealed class VideoFrame
    {
        public double Time { get; internal set; }
        public int Cols { get; internal set; }
        public int Rows { get; internal set; }
        public ColorBlock[] Blocks { get; internal set; } = Array.Empty<ColorBlock>();
    }

    /// <summary>
    /// 只读解析 .cvd（CadVideo 预处理格式）。所有文件访问在构造时完成索引/时间戳，
    /// 解码帧时可随机 seek；调用方负责在后台线程读取，AutoCAD UI 线程不碰文件。
    /// </summary>
    public sealed class VideoFile : IDisposable
    {
        private readonly FileStream fs;
        private readonly BinaryReader br;
        private readonly long[] offsets;
        private readonly double[] times;
        private readonly long paletteOffset;
        private bool disposed;

        public string Path { get; }
        public int Cols { get; }
        public int Rows { get; }
        public int PaletteCount { get; }
        public float Fps { get; }
        public int FrameCount => offsets.Length;
        public double Duration => FrameCount == 0 ? 0 : times[FrameCount - 1];
        public int[] Palette { get; }

        public VideoFile(string path)
        {
            Path = path;
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                                1 << 16, FileOptions.RandomAccess);
            br = new BinaryReader(fs, Encoding.ASCII);
            try
            {
                byte[] magic = br.ReadBytes(4);
                if (magic.Length != 4 || magic[0] != (byte)'C' || magic[1] != (byte)'V' ||
                    magic[2] != (byte)'D' || magic[3] != (byte)'1')
                    throw new InvalidDataException("Not a CadVideo .cvd file (bad magic).");
                ushort version = br.ReadUInt16();
                if (version != 1) throw new InvalidDataException("Unsupported .cvd version: " + version);
                Cols = br.ReadUInt16();
                Rows = br.ReadUInt16();
                PaletteCount = br.ReadUInt16();
                Fps = br.ReadSingle();
                int count = br.ReadInt32();
                long indexOff = br.ReadUInt32();
                if (Cols == 0 || Rows == 0 || PaletteCount == 0 || count <= 0)
                    throw new InvalidDataException("Invalid .cvd header.");
                if (indexOff < 24 || indexOff + 8L * count > fs.Length)
                    throw new InvalidDataException("Invalid .cvd frame index.");
                offsets = new long[count];
                times = new double[count];
                fs.Position = indexOff;
                for (int i = 0; i < count; i++) offsets[i] = (long)br.ReadUInt64();
                for (int i = 0; i < count; i++)
                {
                    if (offsets[i] < indexOff + 8L * count || offsets[i] + 8 > fs.Length)
                        throw new InvalidDataException("Invalid .cvd frame offset at " + i);
                    fs.Position = offsets[i];
                    times[i] = br.ReadSingle();
                }
                paletteOffset = fs.Length - PaletteCount * 3L;
                if (paletteOffset < indexOff + 8L * count)
                    throw new InvalidDataException("Invalid .cvd palette offset.");
                fs.Position = paletteOffset;
                Palette = new int[PaletteCount];
                for (int i = 0; i < PaletteCount; i++)
                {
                    int r = fs.ReadByte(), g = fs.ReadByte(), b = fs.ReadByte();
                    if (r < 0 || g < 0 || b < 0) throw new EndOfStreamException("Truncated palette.");
                    Palette[i] = (r << 16) | (g << 8) | b;
                }
            }
            catch { br.Dispose(); fs.Dispose(); throw; }
        }

        private void EnsureOpen()
        {
            if (disposed) throw new ObjectDisposedException(nameof(VideoFile));
        }

        /// <summary>返回不大于 time 的最后一帧索引；time 早于首帧时返回 0。</summary>
        public int IndexAt(double time)
        {
            EnsureOpen();
            if (FrameCount == 0) return -1;
            int lo = 0, hi = FrameCount - 1, best = 0;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (times[mid] <= time + 1e-9) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return best;
        }

        public double TimeAt(int index)
        {
            EnsureOpen();
            return index >= 0 && index < FrameCount ? times[index] : 0;
        }

        public VideoFrame? ReadFrame(int index)
        {
            EnsureOpen();
            if (index < 0 || index >= FrameCount) return null;
            lock (fs)
            {
                fs.Position = offsets[index];
                float t = br.ReadSingle();
                int n = br.ReadInt32();
                int max = Cols * Rows;
                if (n < 0 || n > max) throw new InvalidDataException("Invalid block count in frame " + index);
                var blocks = new ColorBlock[n];
                for (int i = 0; i < n; i++)
                {
                    int x = br.ReadUInt16(), y = br.ReadUInt16(), w = br.ReadUInt16(), h = br.ReadUInt16();
                    int c = br.ReadByte();
                    br.ReadByte(); // padding
                    if (x >= Cols || y >= Rows || w == 0 || h == 0 || x + w > Cols || y + h > Rows || c >= PaletteCount)
                        throw new InvalidDataException($"Invalid block in frame {index}: {x},{y},{w},{h},{c}");
                    blocks[i] = new ColorBlock(x, y, w, h, c);
                }
                return new VideoFrame { Time = t, Cols = Cols, Rows = Rows, Blocks = blocks };
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            br.Dispose();
            fs.Dispose();
        }
    }
}
