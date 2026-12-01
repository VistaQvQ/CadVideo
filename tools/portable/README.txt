CadVideo Python 便携环境
========================

内容：Python 3.11.9 Windows embeddable + numpy 2.4.6 + Pillow 13.0.0（cp311 / win_amd64）。

  python.exe            解释器
  python311.zip         标准库压缩包
  python311._pth        路径配置：仅加载本目录与 Lib\site-packages
  Lib\site-packages\    已解压的 numpy / Pillow
  ffmpeg\bin\           可选：由 get_ffmpeg.bat 下载的 ffmpeg.exe / ffprobe.exe

隔离保证
--------
  * 不安装、不注册、不写入注册表或系统 PATH。
  * 不修改设备默认 Python：prep.bat 会清空 PYTHONHOME / PYTHONPATH，
    并设置 PYTHONNOUSERSITE=1，因此不会读取系统或用户 site-packages。
  * python311._pth 显式只加入 Lib\site-packages 与当前目录。
  * 删除整个 portable 目录即可完全移除，不留残留。

用法
----
  从 tools 目录运行：

      prep.bat input.mp4 -o demo.cvd --cols 160 --rows 90 --fps 15

  或把视频文件直接拖到 prep.bat 图标上。

  查看全部参数：

      portable\python.exe prep_video.py --help

ffmpeg
------
  预处理依赖 ffmpeg / ffprobe。可先运行一次 get_ffmpeg.bat 下载到
  portable\ffmpeg\bin\，或把它们放到系统 PATH 中。
