@echo off
setlocal EnableExtensions DisableDelayedExpansion
rem CadVideo 视频预处理一键入口。使用随包携带的隔离 Python，不修改系统环境。
set "TOOLS=%~dp0"
set "PY=%TOOLS%portable\python.exe"

if not exist "%PY%" (
  echo [CadVideo] Portable Python not found: %PY%
  echo             Please keep the whole CadVideo folder intact.
  exit /b 1
)

rem 彻底隔离系统 Python：清空 HOME/PATH 注入，禁用用户 site-packages。
set "PYTHONHOME="
set "PYTHONPATH="
set "PYTHONNOUSERSITE=1"
set "PYTHONDONTWRITEBYTECODE=1"

rem 若用户已把 ffmpeg 放进便携目录，则优先使用；否则沿用系统 PATH。
if exist "%TOOLS%portable\ffmpeg\bin\ffmpeg.exe" set "PATH=%TOOLS%portable\ffmpeg\bin;%PATH%"

where ffmpeg >nul 2>&1
if errorlevel 1 (
  echo [CadVideo] ffmpeg not found.
  echo             Put ffmpeg.exe and ffprobe.exe into:
  echo             %TOOLS%portable\ffmpeg\bin\
  echo             or run get_ffmpeg.bat once to download them.
  exit /b 1
)

if "%~1"=="" (
  echo CadVideo video preprocessor
  echo.
  echo Usage:
  echo   prep.bat input.mp4 -o demo.cvd --cols 160 --rows 90 --fps 15
  echo.
  echo You can also drag a video file onto this .bat file.
  echo Full options: portable\python.exe prep_video.py --help
  exit /b 0
)

"%PY%" "%TOOLS%prep_video.py" %*
exit /b %ERRORLEVEL%
