# AtkBatteryBar

一个轻量、独立运行的 Windows 任务栏无线键鼠电量显示工具，面向 ATK / VXE / VGN 无线鼠标与键盘，**无需后台运行官方 HUB 软件**。

## 功能特性

- **零依赖原生实现**：基于 .NET 10 WPF + Windows 原生 HID API (`hid.dll` / `setupapi.dll`)，内存占用低，不依赖 Electron 或官方 HUB 后台常驻。
- **自动识别设备型号与拉取图片**：
  - 鼠标通过 Compx 协议读取硬件 `CID/MID` 识别型号；键盘通过 USB 产品名识别型号。
  - 自动匹配设备产品图并本地缓存，也支持在 `icons/` 目录放置自定义 `mouse.png` / `keyboard.png`。
- **任务栏无缝显示与自由拖动**：
  - 自动适配 Windows 10 / 11 深色与浅色任务栏，全屏应用（游戏/视频）时自动隐藏。
  - **按住左键拖动**可自由调整位置，靠近任务栏时自动垂直磁吸对齐；拖出任务栏后自动切换为半透明圆角悬浮胶囊，并记忆上次位置。
  - 托盘右键支持「锁定位置」「重置为自动位置」「开机自动启动」。
- **单击唤起 ATK HUB**：轻点任务栏电量条（不拖动）即可直接启动或置顶已运行的 ATK HUB（自动从注册表探测安装路径，也可手动指定）。

## 支持的协议与设备

- **鼠标**：基于 Compx 无线方案的 VXE / ATK 无线鼠标（VID `0x3554` / `0x373B`，Usage Page `0xFF02`，17 字节报告），如 VXE R1 系列、F1 系列等。
- **键盘**：基于 RDR / Evision 无线方案的 VGN / VXE 无线键盘（VID `0x320F`，Usage Page `0xFF1C`，64 字节报告），如 VGN V98pro V2、S99、V75 等。

## 编译与运行

### 环境要求
- Windows 10 / 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（运行时需 .NET 10 Desktop Runtime）

### 编译
```powershell
dotnet build AtkBatteryBar.csproj -c Release
```

编译产物位于 `bin/Release/net10.0-windows/AtkBatteryBar.exe`。

### 命令行快速检测设备
```powershell
.\bin\Release\net10.0-windows\AtkBatteryBar.exe --check
```

## 版权与免责声明

- 本项目为独立开源工具，与 ATK / VXE / VGN 官方无任何关联。
- 仓库内所有代码及内置图标（`Assets/`）均为原创，按 [MIT License](LICENSE) 开源。
