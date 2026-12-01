CadVideo 1.0.0 — AutoCAD 2021 / 2022 / 2023 / 2024 (Windows x64)
Target: net48 / AutoCAD.NET 24.0.0

Contents:
  CadVideo.dll      插件主程序
  CadVideo.Core.dll 核心逻辑（必须与主程序放在同一目录）

Load:
  1. AutoCAD 中执行 APPLOAD
  2. 选择本目录下的 CadVideo.dll
  3. 命令行输入 VIDEOLOAD，指定 .cvd 文件
  4. 输入 VIDEOPLAY 开始播放

Commands: VIDEOLOAD / VIDEOPLAY / VIDEOPAUSE / VIDEOSTOP / VIDEOSEEK / VIDEOLOOP / VIDEOINFO
