using System;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Acad = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using Exception = System.Exception;

[assembly: ExtensionApplication(typeof(CadVideo.VideoApp))]
[assembly: CommandClass(typeof(CadVideo.VideoCommands))]

namespace CadVideo
{
    public sealed class VideoApp : IExtensionApplication
    {
        public void Initialize()
        {
            Acad.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(
                "\nCadVideo 1.0: VIDEOLOAD <.cvd>, VIDEOPLAY, VIDEOPAUSE, VIDEOSTOP, VIDEOSEEK, VIDEOLOOP, VIDEOINFO.\n");
        }
        public void Terminate() => VideoCommands.StopSession();
    }

    public class VideoCommands
    {
        private static Editor Ed => Acad.DocumentManager.MdiActiveDocument.Editor;

        internal static void StopSession()
        {
            VideoPlayer? player = VideoPlayer.Current;
            if (player == null) return;
            player.Dispose();
        }

        [CommandMethod("VIDEOLOAD", CommandFlags.Modal)]
        public void Load()
        {
            PromptResult result = Ed.GetString("\nCadVideo file (.cvd): ");
            if (result.Status != PromptStatus.OK) return;
            string path = result.StringResult.Trim('"');
            if (!File.Exists(path))
            {
                Ed.WriteMessage("\nCadVideo: file not found: " + path + "\n");
                return;
            }
            try
            {
                VideoPlayer? player = VideoPlayer.Current;
                if (player == null)
                {
                    player = new VideoPlayer(Acad.DocumentManager.MdiActiveDocument);
                    player.Load(path);
                    player.Start();
                    VideoPlayer.Current = player;
                }
                else player.Load(path);
                Ed.WriteMessage($"\nCadVideo loaded: {path}\n");
            }
            catch (Exception ex)
            {
                Ed.WriteMessage("\nCadVideo load failed: " + ex.Message + "\n");
                if (VideoPlayer.Current != null) StopSession();
            }
        }

        [CommandMethod("VIDEOPLAY", CommandFlags.Modal)]
        public void Play()
        {
            VideoPlayer? player = VideoPlayer.Current;
            if (player == null) { Ed.WriteMessage("\nCadVideo: use VIDEOLOAD first.\n"); return; }
            if (player.IsPlaying) { Ed.WriteMessage("\nCadVideo: already playing.\n"); return; }
            player.Resume();
            Ed.WriteMessage("\nCadVideo: playing.\n");
        }

        [CommandMethod("VIDEOPAUSE", CommandFlags.Modal)]
        public void Pause()
        {
            VideoPlayer? player = VideoPlayer.Current;
            if (player == null) return;
            player.Pause();
            Ed.WriteMessage("\nCadVideo: paused.\n");
        }

        [CommandMethod("VIDEOSTOP", CommandFlags.Modal)]
        public void Stop()
        {
            if (VideoPlayer.Current == null) { Ed.WriteMessage("\nCadVideo: nothing to stop.\n"); return; }
            StopSession();
            Ed.WriteMessage("\nCadVideo stopped. Drawing view restored.\n");
        }

        [CommandMethod("VIDEOSEEK", CommandFlags.Modal)]
        public void Seek()
        {
            VideoPlayer? player = VideoPlayer.Current;
            if (player == null || player.File == null) { Ed.WriteMessage("\nCadVideo: use VIDEOLOAD first.\n"); return; }
            PromptDoubleResult result = Ed.GetDouble("\nSeek to seconds: ");
            if (result.Status != PromptStatus.OK) return;
            player.Seek(result.Value);
            Ed.WriteMessage($"\nCadVideo: seek to {result.Value:F2}s.\n");
        }

        [CommandMethod("VIDEOLOOP", CommandFlags.Modal)]
        public void Loop()
        {
            VideoPlayer? player = VideoPlayer.Current;
            if (player == null) return;
            player.Loop = !player.Loop;
            Ed.WriteMessage("\nCadVideo loop: " + (player.Loop ? "ON" : "OFF") + "\n");
        }

        [CommandMethod("VIDEOINFO", CommandFlags.Modal)]
        public void Info()
        {
            VideoPlayer? player = VideoPlayer.Current;
            if (player == null || player.File == null) { Ed.WriteMessage("\nCadVideo: use VIDEOLOAD first.\n"); return; }
            var f = player.File;
            Ed.WriteMessage($"\nCadVideo: {f.Path}\n" +
                            $"  {f.Cols}x{f.Rows} grid, {f.FrameCount} frames, {f.Fps:F2} fps, " +
                            $"{f.Duration:F2}s, palette {f.PaletteCount} colors\n" +
                            $"  position {player.Position:F2}s, frame {player.FrameIndex + 1}, " +
                            $"{(player.IsPlaying ? "playing" : "paused")}, loop {player.Loop}\n");
        }
    }
}
