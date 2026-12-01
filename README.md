# CadVideo — 在 AutoCAD 中播放视频

参考 [mihonder/AutoCAD-CS](https://github.com/mihonder/AutoCAD-CS) 的渲染管线实现的视频播放插件。视频不是以「嵌入对象」方式播放，而是把每一帧转换成带真彩色的三角形网格，通过 AutoCAD 自身的 `DrawableOverrule.WorldDraw → Geometry.Shell` 直接绘制到当前视图。

**本仓库所有代码由Workbuddy基于hy4flash模型创建**
## 1. 渲染机制

| 环节 | AutoCAD-CS 的做法 | 本插件的对应实现 |
| --- | --- | --- |
| 投影 | 后台线程把 BSP 场景投影为 `ScreenPolygon[]`（正交 1600×900，中心原点） | 预处理阶段把视频帧降采样为色块网格 |
| 三角化 | `VectorBatch.Build()` 耳切三角化，chunk 顶点 ≤1024 避免 LOH | `FramePacker.Build()` 把每个色块拆成 2 个三角形，同样限制 chunk 大小 |
| 提交 CAD | 瞬态 `Polyline` 锚点 + `DrawableOverrule.WorldDraw()` 中 `Geometry.Shell()` + `FaceData.SetTrueColors()` | 完全复用同一套机制 |
| 刷新 | `TransientManager.UpdateTransient()` + `Editor.UpdateScreen()` | 相同 |
| 帧驱动 | 隐藏 Win32 窗口 + 工作线程 `PostMessage`（16ms），绕开 WM_TIMER 饥饿 | 相同（`MessagePulse`） |
| 线程模型 | `LatestWorker<T,R>` 后台预计算、最新帧胜出；原生对象只在 UI 线程创建/销毁 | 相同 |

关键取舍：AutoCAD 的 `WorldDraw.Geometry` **没有直接绘制位图的 API**。因此把视频预处理成「矩形色块」，每个色块用两个带真彩色的三角形表达。这样既避开了在 AutoCAD 进程内引入解码器，又完全走通了原项目已验证的高性能路径。

## 2. 目录结构

```
CadVideo/
├── CadVideo.sln                 # Visual Studio 解决方案
├── BUILD-VS.md                  # ★ VS 构建步骤（详细）
├── BUILD-PY.md                  # ★ 便携 Python 环境说明（详细）
├── build.ps1
├── src/
│   ├── CadVideo.csproj          # AutoCAD 插件项目（4 个目标框架）
│   ├── Compat.cs / VideoRenderer.cs / VideoPlayer.cs / VideoCommands.cs
│   └── Core/                    # 与 CAD 无关的纯逻辑（可独立测试）
├── tools/
│   ├── prep_video.py            # 视频 → .cvd 预处理
│   ├── prep.bat                 # ★ 一键运行（使用隔离 Python）
│   ├── get_ffmpeg.bat           # 可选：下载 ffmpeg 到便携目录
│   └── portable/                # ★ 随包携带的隔离 Python 环境
├── dist/                        # 已预编译的 4 个 AutoCAD 版本 DLL
├── tests/demo.cvd               # 可直接试播的样例
└── README.md
```

## 3. 快速开始

### 3.1 预处理视频（免安装 Python）

```bat
cd tools
prep.bat input.mp4 -o demo.cvd --cols 160 --rows 90 --fps 15
```

`prep.bat` 使用随包的隔离 Python，**不修改设备默认 Python 环境**。首次使用若提示缺少 ffmpeg，运行一次 `get_ffmpeg.bat` 即可。详见 [BUILD-PY.md](BUILD-PY.md)。

### 3.2 获取 DLL（已预编译）

`dist/` 下已提供四个版本的 Release 产物，**无需自行编译**：

| 目录 | AutoCAD | 目标框架 / API |
| --- | --- | --- |
| `dist/AutoCAD2020_net47/` | 2020 | net47 / AutoCAD.NET 23.1 |
| `dist/AutoCAD2021-2024_net48/` | 2021–2024 | net48 / AutoCAD.NET 24.0 |
| `dist/AutoCAD2025-2026_net8.0-windows/` | 2025–2026 | net8.0-windows / AutoCAD.NET 25.0.1 |
| `dist/AutoCAD2027_net10.0-windows/` | 2027 | net10.0-windows / AutoCAD.NET 26.0 |

每个目录含 `CadVideo.dll` 与 `CadVideo.Core.dll`，**两者必须放在同一目录**。

### 3.3 加载与播放

1. 把对应版本的两个 DLL 复制到同一目录。
2. AutoCAD 中执行 `NETLOAD`，选择该目录下的 `CadVideo.dll`。
3. 输入 `VIDEOLOAD`，指定 `.cvd` 文件路径。 注意：`.cvd` 文件路径不能包含有空格，否则无法正确识别路径。
4. 输入 `VIDEOPLAY` 开始播放。

## 4. 命令

| 命令 | 作用 |
| --- | --- |
| `VIDEOLOAD` | 打开 `.cvd` 并准备首帧（未加载时自动安装渲染钩子并暂停） |
| `VIDEOPLAY` / `VIDEOPAUSE` | 继续 / 暂停 |
| `VIDEOSTOP` | 停止并恢复视图与系统变量 |
| `VIDEOSEEK` | 跳转到指定秒数 |
| `VIDEOLOOP` | 切换循环 |
| `VIDEOINFO` | 显示帧数、分辨率、时长、当前位置 |

## 5. 自行构建

- **Visual Studio**：打开 `CadVideo.sln`，选 Release，生成解决方案。完整步骤与排错见 [BUILD-VS.md](BUILD-VS.md)。
- **命令行**：`dotnet build CadVideo.sln -c Release`，或运行 `build.ps1`。
- **Python 环境隔离细节**：见 [BUILD-PY.md](BUILD-PY.md)。

## 6. 预处理参数

| 参数 | 默认值 | 说明 |
| --- | --- | --- |
| `--cols` / `--rows` | 160 / 90 | 色块网格；屏幕固定 1600×900，每格 10×10 绘图单位 |
| `--fps` | 视频原始帧率 | 输出帧率；图片序列默认 15 |
| `--colors` | 256 | 调色板颜色数（8–256） |
| `--palette` | `cube` | `cube`（RGB 均分）或 `web216` |
| `--start` / `--duration` | 0 / 全部 | 截取片段 |
| `--max-frames` | 全部 | 限制帧数 |

默认 160×90 下，彩条测试视频平均约 2400 色块/帧 = 4800 三角形/帧。卡顿可降到 `120×68`，性能充裕可升到 `240×135`。调色板固定 256 色以避免帧间闪烁，照片级素材会有可见色带。

## 7. 兼容性

AutoCAD 2020（net47）、2021–2024（net48）、2025–2026（net8.0-windows）、2027（net10.0-windows），Windows x64 完整版。不支持 AutoCAD LT / macOS / x86。

## 8. 已知限制

- **无音频**；播放时视图临时设为 1600×900 正交，`VIDEOSTOP` 恢复原视图与系统变量。
- `.cvd` 为未压缩色块格式，体积大于原视频。
- 便携 Python 仅 Windows x64；ffmpeg 需首次下载或自行提供。

## 9. 验证记录

- `CadVideo.sln` Release 构建：**0 警告 / 0 错误**，三个项目全部成功。
- 四个 AutoCAD 目标均用真实 AutoCAD.NET 引用程序集编译通过（23.1 / 24.0 / 25.0.1 / 26.0.0），四个 DLL 的 MD5 各不相同。
- Core 单元测试 12 项断言全部通过（48310 色块 / 96620 三角形）。
- 预处理冒烟：20 帧 / 160×90 / 256 色，平均 2415 色块/帧。
