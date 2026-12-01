# 视频预处理：便携 Python 环境使用说明

`tools/portable/` 自带一份**隔离的 Python 运行环境**，预处理脚本用它运行，不依赖也不修改设备上的默认 Python。

## 1. 包含内容

| 组件 | 版本 | 说明 |
| --- | --- | --- |
| Python | 3.11.9 Windows embeddable | 官方嵌入式发行版，免安装 |
| numpy | 2.4.6 (cp311, win_amd64) | 已解压进 `Lib\site-packages` |
| Pillow | 13.0.0 (cp311, win_amd64) | 已解压进 `Lib\site-packages` |

目录结构：

```
tools/
├── prep_video.py          预处理脚本
├── prep.bat               ★ 一键入口（推荐）
├── get_ffmpeg.bat         可选：下载 ffmpeg 到便携目录
└── portable/
    ├── python.exe         便携解释器
    ├── python311._pth     路径配置（只加载本目录）
    ├── python311.zip      标准库
    ├── Lib/site-packages/ numpy / Pillow
    └── ffmpeg/bin/        可选：ffmpeg.exe / ffprobe.exe
```

## 2. 一键运行

```bat
cd tools
prep.bat input.mp4 -o demo.cvd --cols 160 --rows 90 --fps 15
```

也可以**把视频文件直接拖到 `prep.bat` 图标上**，会用默认参数生成同名 `.cvd`。

查看全部参数：

```bat
portable\python.exe prep_video.py --help
```

## 3. 为什么不会改变设备默认 Python 环境

1. `prep.bat` 使用随包的 `portable\python.exe`，**不调用系统 `python`**。
2. 启动前清空 `PYTHONHOME` 与 `PYTHONPATH`，并设置 `PYTHONNOUSERSITE=1`，因此不会读取系统或用户级的 `site-packages`。
3. `python311._pth` 中只加入 `python311.zip`、`.` 与 `Lib\site-packages`，显式隔离搜索路径。
4. 不写注册表、不建开始菜单项、不修改系统 `PATH`。
5. 删除 `portable` 目录即可完全移除，无任何残留。

## 4. ffmpeg 准备

预处理需要 `ffmpeg` 与 `ffprobe` 两个命令行程序。两种方式任选：

- **方式 A（推荐）**：双击 `tools\get_ffmpeg.bat`，脚本会把它们下载到 `tools\portable\ffmpeg\bin\`。`prep.bat` 会自动优先使用该目录，不修改系统 PATH。
- **方式 B**：自行下载 ffmpeg，放到系统 PATH，或放到 `tools\portable\ffmpeg\bin\`。

## 5. 常用参数示例

```bat
rem 默认 160x90、沿用视频帧率
prep.bat clip.mp4 -o clip.cvd

rem 低分辨率换取更高帧率
prep.bat clip.mp4 -o clip.cvd --cols 120 --rows 68 --fps 12

rem 只截取片段
prep.bat clip.mp4 -o part.cvd --start 10 --duration 20

rem 图片序列
prep.bat "frames\*.png" -o frames.cvd --cols 160 --rows 90 --fps 15
```

## 6. 常见问题

| 现象 | 原因 / 处理 |
| --- | --- |
| `Portable Python not found` | `portable` 目录不完整，请重新解压完整交付包 |
| `ffmpeg not found` | 运行 `get_ffmpeg.bat`，或把 ffmpeg 放到系统 PATH |
| `ImportError: numpy` | `python311._pth` 被改动，恢复为随包版本（应包含 `Lib\site-packages` 和 `import site`） |
| 输出 `.cvd` 但 CAD 中黑屏 | 确认加载的 DLL 与 AutoCAD 版本匹配；确认 `CadVideo.Core.dll` 与主 DLL 同目录 |

## 7. 可选：改用系统 Python + venv

如果不想用随包环境，可自行创建虚拟环境（依赖只装进 venv，同样不影响系统 Python）：

```bat
py -3.11 -m venv .venv
.venv\Scripts\pip install pillow numpy
.venv\Scripts\python prep_video.py input.mp4 -o demo.cvd
```
