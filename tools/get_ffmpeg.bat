@echo off
setlocal EnableExtensions
rem 可选：下载 ffmpeg / ffprobe 到随包便携目录，不安装到系统、不修改系统 PATH。
set "TOOLS=%~dp0"
set "DEST=%TOOLS%portable\ffmpeg\bin"

if exist "%DEST%\ffmpeg.exe" if exist "%DEST%\ffprobe.exe" (
  echo [CadVideo] ffmpeg already present in %DEST%
  exit /b 0
)

if not exist "%DEST%" mkdir "%DEST%"
echo [CadVideo] Downloading ffmpeg win64 build (~150 MB), please wait...
curl -L --retry 3 --fail -o "%TOOLS%ffmpeg.zip" ^
  "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
if errorlevel 1 (
  echo [CadVideo] Download failed. Please download ffmpeg manually and put ffmpeg.exe / ffprobe.exe into:
  echo             %DEST%
  exit /b 1
)

echo [CadVideo] Extracting...
powershell -NoProfile -Command ^
  "Expand-Archive -Force '%TOOLS%ffmpeg.zip' '%TOOLS%ffmpeg_tmp'; ^
   $d = Get-ChildItem -Directory '%TOOLS%ffmpeg_tmp' | Select-Object -First 1; ^
   Copy-Item (Join-Path $d.FullName 'bin\ffmpeg.exe') '%DEST%\ffmpeg.exe' -Force; ^
   Copy-Item (Join-Path $d.FullName 'bin\ffprobe.exe') '%DEST%\ffprobe.exe' -Force"

if exist "%DEST%\ffmpeg.exe" if exist "%DEST%\ffprobe.exe" (
  echo [CadVideo] ffmpeg ready: %DEST%
  del /q "%TOOLS%ffmpeg.zip" >nul 2>&1
  rmdir /s /q "%TOOLS%ffmpeg_tmp" >nul 2>&1
) else (
  echo [CadVideo] Extraction failed. Put ffmpeg.exe / ffprobe.exe into:
  echo             %DEST%
)
endlocal
