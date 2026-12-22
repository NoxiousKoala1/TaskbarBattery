<div align="center">
  <img src="docs/logo.png" alt="TaskbarBattery Logo" width="84" height="84" />
  <h1>TaskbarBattery</h1>
  <p><strong>轻量、独立的 Windows 任务栏无线键鼠电量显示工具</strong><br/>兼容 ATK / VXE / VGN 等无线鼠标与键盘，无需后台常驻官方 HUB</p>

  <p>
    <strong>简体中文</strong> | <a href="README_EN.md">English</a>
  </p>

  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?style=flat&logo=windows" alt="Windows" />
    <img src="https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat&logo=dotnet" alt=".NET 10" />
    <img src="https://img.shields.io/badge/License-GPL%20v3-10B981?style=flat" alt="GPL v3" />
    <a href="https://github.com/NoxiousKoala1/TaskbarBattery/actions/workflows/build.yml">
      <img src="https://github.com/NoxiousKoala1/TaskbarBattery/actions/workflows/build.yml/badge.svg" alt="Build Status" />
    </a>
  </p>
</div>

---

## 效果预览

<div align="center">
  <img src="docs/screenshot.png" alt="TaskbarBattery 实际运行截图" width="270" />
</div>

> 上图为 Windows 任务栏实际运行截图（鼠标充电中 `⚡ 90%`、键盘 `69%`）；程序会自动识别型号并拉取对应设备图片，离线或未知型号时自动回退至内置原创图标。

## 核心特性

- **完全独立、超低占用**：基于 .NET 10 WPF 与 Windows 原生 Win32 / HID API（`hid.dll` / `setupapi.dll` / `Shell_NotifyIconW`），无 Electron 与 WinForms 依赖，无需后台常驻官方 ATK HUB。
- **自动识别型号与拉取设备图**：
  - 鼠标通过 Compx HID 协议（`OP 0x03`）读取硬件 `CID/MID` 识别具体型号；键盘通过 USB 产品名识别型号。
  - 按优先级自动加载图片：用户自定义 `icons/` → 本机 ATK HUB 配色缓存 → 官方 CDN 自动下载并缓存 → 原创内置图标。
- **任务栏无缝嵌入 + 自由拖动定位**：
  - 自动跟随 Windows 深色 / 浅色任务栏主题；玩全屏游戏或看全屏视频时自动隐藏。
  - **按住左键拖动**可自由移动到任务栏空位或桌面任意位置，靠近任务栏时自动垂直磁吸对齐，拖出任务栏后自动切换为半透明圆角悬浮胶囊，并持久化记忆位置。
- **单击直接唤起 ATK HUB**：轻点任务栏电量条（不拖动）即可启动 ATK HUB，若已在运行则直接置顶唤出；自动从注册表探测安装路径，也支持手动指定。
- **贴心状态指示**：低电量（≤ 20%）自动标红，充电时显示绿色闪电图标，设备休眠时自动半透明并保留上次电量。

## 支持的协议与设备

| 类型 | 通信方案 | USB VID | HID 接口 | 代表设备 |
| --- | --- | --- | --- | --- |
| 无线鼠标 | Compx 17 字节协议 | `0x3554` / `0x373B` | `UsagePage 0xFF02` | VXE R1 系列、F1 系列、ATK 无线鼠标等 |
| 无线键盘 | RDR / Evision 64 字节协议 | `0x320F` | `UsagePage 0xFF1C` | VGN V98pro V2、S99、V75、N75 Pro 等 |

## 快速开始

### 直接下载（推荐）
前往 [Releases 页面](https://github.com/NoxiousKoala1/TaskbarBattery/releases/latest) 下载最新版本：
- **`*-win-x64-standalone.zip`**：独立免环境版，解压后双击 `TaskbarBattery.exe` 即可运行。
- **`*-win-x64.zip`**：极简轻量版（需本机安装 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)）。

### 从源码编译（需要 .NET 10 SDK）
```powershell
git clone https://github.com/NoxiousKoala1/TaskbarBattery.git
cd TaskbarBattery
dotnet build TaskbarBattery.csproj -c Release
```
编译产物位于 `bin/Release/net10.0-windows/TaskbarBattery.exe`，双击即可运行。

### 命令行快速检测设备
```powershell
.\bin\Release\net10.0-windows\TaskbarBattery.exe --check
```
示例输出：
```text
Mouse: VXE R1 PRO (model=r1-pro, cid=1, mid=201) | 80% | Charging=False | Sleep=False | Voltage=4017mV | Image=atk-hub-cache
Keyboard: VGN V98pro V2 2.4G Dongle (model=v98pro-v2, cid=, mid=) | 70% | Charging=False | Sleep=False | Voltage=mV | Image=atk-hub-cache
ATK HUB: D:\A\Tools\HUB\ATK HUB\ATK HUB.exe
```

## 操作指南

- **左键轻点电量条**：直接唤起或启动 ATK HUB。
- **左键按住拖动**：自由移动位置（松手自动保存，靠近任务栏自动磁吸对齐）。
- **右键点击电量条或系统托盘图标**：
  - **打开 ATK HUB** / **立即刷新电量** / **重新拉取设备图片**
  - **在任务栏显示**：快速隐藏或恢复任务栏组件
  - **锁定位置（禁止拖动）**：调好位置后防止误触拖动
  - **重置为自动位置**：恢复默认任务栏托盘左侧停靠
  - **开机自动启动**：通过当前用户注册表项配置自启
  - **设置 ATK HUB 路径...**：手动指定 `ATK HUB.exe` 位置
  - **自定义图标文件夹...**：在程序同级 `icons/` 目录放入 `mouse.png` / `keyboard.png` 即可自定义图标

## 目录结构

```text
TaskbarBattery/
├── Assets/                  # 原创多分辨率应用图标与默认键鼠图标
├── Models/
│   └── DeviceBatteryInfo.cs # 设备电量与型号状态模型
├── Services/
│   ├── HidBatteryService.cs # 原生 Win32 HID 枚举、型号识别与电量查询
│   ├── DeviceImageService.cs# 自动图片匹配、CDN 拉取与本地缓存
│   ├── TaskbarLocator.cs    # 任务栏几何定位、深浅色与全屏检测
│   ├── TrayIconService.cs   # 原生 Win32 系统托盘图标与右键菜单（无 WinForms 依赖）
│   ├── AtkHubLauncher.cs    # 注册表探测与唤起 ATK HUB
│   ├── AppSettingsService.cs# 位置与路径配置持久化
│   └── AutoStartService.cs  # Windows 开机自启管理
├── MainWindow.xaml(.cs)     # 任务栏悬浮界面与自由拖动交互
└── App.xaml(.cs)            # 单实例互斥锁与 --check 命令行入口
```

## 开源协议、致谢与免责声明

- **设计来源**：本项目的功能灵感来源于官方 **ATK HUB** 的任务栏设备电量显示功能，在理解交互逻辑与公开硬件 HID 协议的基础上，使用原生 .NET WPF **完全独立重写**，并扩展了自由拖动定位、位置锁定、单击唤起 ATK HUB 等功能；本仓库不包含任何来自官方客户端的源码或二进制文件。
- **开源协议**：本仓库全部源码及 `Assets/`、`docs/logo.png` 中的原创图标均采用 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 协议开源。
- **版权与免责声明**：
  - 本项目为社区独立开发的第三方轻量工具，与 ATK / VXE / VGN 官方无任何隶属或合作关系。
  - `docs/screenshot.png` 为实际运行截图，以及程序在用户本机运行时从本地缓存或网络按需加载的设备产品图，其版权与商标均归对应硬件厂商所有；本仓库不存储或分发任何官方图片资源。
