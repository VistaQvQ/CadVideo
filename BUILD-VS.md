# 使用 Visual Studio 构建 CadVideo

本仓库提供传统格式的 `CadVideo.sln`，可直接用 Visual Studio 打开并构建，**无需先运行任何脚本**。

## 1. 环境要求

| 项目 | 要求 |
| --- | --- |
| 操作系统 | Windows 10 / 11 x64 |
| Visual Studio | **2022 17.12 或更高**（构建 AutoCAD 2027 目标需要 .NET 10 支持；若只构建 2020–2026 三个目标，17.8+ 即可） |
| 工作负载 | **使用 .NET 的桌面开发**（`Microsoft.VisualStudio.Workload.ManagedDesktop`） |
| 单个组件 | .NET 8 SDK、.NET 10 SDK（在 VS 安装程序中勾选） |
| NuGet | 可访问 `nuget.org`，用于下载 AutoCAD.NET 引用程序集 |

> 项目已通过 `Microsoft.NETFramework.ReferenceAssemblies` NuGet 包提供 .NET Framework 4.7/4.8 引用程序集，**无需**在 VS 安装程序中单独安装对应的 Targeting Pack。

## 2. 构建步骤

1. 解压本仓库到任意目录（路径可含空格），进入 `CadVideo` 目录。
2. **双击 `CadVideo.sln`**，用 Visual Studio 打开。
3. 等待 NuGet 自动还原。若未自动还原，执行菜单：
   `工具 → NuGet 包管理器 → 还原 NuGet 包`。
4. 在工具栏选择配置 **Release**，平台 **Any CPU**。
5. 执行菜单 `生成 → 生成解决方案`（快捷键 `Ctrl+Shift+B`）。
6. 在“输出”窗口确认构建结果，应类似：

```
CadVideo.Core -> ...\src\Core\bin\Release\netstandard2.0\CadVideo.Core.dll
CadVideo      -> ...\src\bin\Release\net47\CadVideo.dll
CadVideo      -> ...\src\bin\Release\net48\CadVideo.dll
CadVideo      -> ...\src\bin\Release\net8.0-windows\CadVideo.dll
CadVideo      -> ...\src\bin\Release\net10.0-windows\CadVideo.dll
========== 生成: 成功 3 个，失败 0 个 ==========
```

7. 产物位于 `src\bin\Release\<目标框架>\`，每个目录含 `CadVideo.dll` + `CadVideo.Core.dll`：

| 目录 | 对应 AutoCAD |
| --- | --- |
| `net47` | 2020 |
| `net48` | 2021–2024 |
| `net8.0-windows` | 2025–2026 |
| `net10.0-windows` | 2027 |

## 3. 只构建单个 AutoCAD 版本

默认会构建全部四个目标。若只需某一个：

- 在解决方案资源管理器中右键 **`CadVideo`** 项目 → **属性** → **生成** → 把“目标框架”改为所需框架（如 `net48`），再按 `F6` 生成项目；或
- 直接编辑 `src/CadVideo.csproj`，把 `<TargetFrameworks>net47;net48;net8.0-windows;net10.0-windows</TargetFrameworks>` 临时改为单个 `<TargetFramework>net48</TargetFramework>`。

> 注意：`CoreTests` 项目是核心逻辑单元测试，与 AutoCAD 加载无关；它固定在 `net8.0`。

## 4. 命令行等价方式

在“开发者命令提示符”或任意已安装 .NET SDK 的终端中：

```powershell
dotnet build CadVideo.sln -c Release
```

结果与 VS 中“生成解决方案”完全一致。

## 5. 常见错误

| 错误 / 现象 | 原因 | 处理 |
| --- | --- | --- |
| `NETSDK1045：当前 SDK 不支持 .NET 10.0` | VS 版本过旧 | 升级 VS 2022 到 17.12+，或只构建 net47/net48/net8.0-windows |
| `NU1101 找不到包 AutoCAD.NET` | NuGet 源不可达 | 检查 `nuget.org` 连接或代理设置；`工具 → 选项 → NuGet 包管理器 → 程序包源` |
| `MSB3644 找不到 .NET Framework 引用程序集` | NuGet 未还原 | 执行“还原 NuGet 包”；不要手动改 `TargetFramework` |
| 生成成功但 AutoCAD 加载报缺少程序集 | 两个 DLL 未同目录 | 把 `CadVideo.Core.dll` 与 `CadVideo.dll` 放在同一目录 |
| 加载时提示版本不匹配 | DLL 选错版本 | 按上表选择对应 AutoCAD 版本的目录 |

## 6. 与预编译产物的关系

`dist/` 目录下已提供四个版本的 Release DLL，可跳过本节直接加载。本节只在需要自行修改源码并重新编译时才需要。
