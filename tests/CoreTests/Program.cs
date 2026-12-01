using System;
using System.IO;
using CadVideo.Core;

internal static class Program
{
    private static int failed;

    private static void Check(bool condition, string name)
    {
        Console.WriteLine((condition ? "  PASS  " : "  FAIL  ") + name);
        if (!condition) failed++;
    }

    private static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : "/workspace/CadVideo/tests/demo.cvd";
        if (!File.Exists(path))
        {
            Console.Error.WriteLine("missing fixture: " + path);
            return 2;
        }
        Console.WriteLine("CadVideo.Core smoke tests: " + path);
        using (var file = new VideoFile(path))
        {
            Check(file.Cols == 160 && file.Rows == 90, "header cols/rows = 160x90");
            Check(file.FrameCount == 20, "header frameCount = 20");
            Check(Math.Abs(file.Fps - 15f) < 1e-4, "header fps = 15");
            Check(file.PaletteCount == 256 && file.Palette.Length == 256, "palette = 256 colors");
            Check(file.Duration > 1.2 && file.Duration < 1.4, "duration ~= 1.2667s");
            Check(file.TimeAt(0) == 0, "first timestamp = 0");
            Check(file.IndexAt(-1) == 0, "IndexAt before first frame clamps to 0");
            Check(file.IndexAt(999) == file.FrameCount - 1, "IndexAt after last frame clamps to last");
            Check(file.IndexAt(file.TimeAt(10)) == 10, "IndexAt exact frame 10");

            int totalBlocks = 0, totalTriangles = 0, badBlock = 0, badColor = 0, outOfScreen = 0;
            for (int i = 0; i < file.FrameCount; i++)
            {
                VideoFrame? frame = file.ReadFrame(i);
                CheckLite(frame != null, "frame " + i + " decoded");
                if (frame == null) continue;
                CheckLite(Math.Abs(frame.Time - file.TimeAt(i)) < 1e-6, "frame " + i + " timestamp");
                var batch = FramePacker.Build(frame, file.Palette);
                totalBlocks += batch.Blocks;
                totalTriangles += batch.Triangles;
                if (batch.Blocks != frame.Blocks.Length) badBlock++;
                if (batch.Triangles != frame.Blocks.Length * 2) badBlock++;
                foreach (var chunk in batch.Chunks)
                {
                    if (chunk.Vertices.Length > 1024) badBlock++;
                    if (chunk.Faces.Length != chunk.Colors.Length * 4) badBlock++;
                    foreach (int c in chunk.Colors)
                        if (c < 0 || c > 0xFFFFFF) badColor++;
                    foreach (var v in chunk.Vertices)
                        if (v.X < -800.001 || v.X > 800.001 || v.Y < -450.001 || v.Y > 450.001) outOfScreen++;
                }
            }
            Check(badBlock == 0, "all frames: block/triangle/chunk invariants");
            Check(badColor == 0, "all colors in 0xRRGGBB range");
            Check(outOfScreen == 0, "all vertices inside 1600x900 screen rect");
            Console.WriteLine($"  INFO  {totalBlocks} blocks, {totalTriangles} triangles, avg {totalBlocks / file.FrameCount} blocks/frame");
        }
        Console.WriteLine(failed == 0 ? "ALL TESTS PASSED" : failed + " TEST(S) FAILED");
        return failed == 0 ? 0 : 1;
    }

    private static void CheckLite(bool condition, string name)
    {
        // 逐帧断言只在失败时输出，避免 20 帧刷屏
        if (!condition) { Console.WriteLine("  FAIL  " + name); failed++; }
    }
}
