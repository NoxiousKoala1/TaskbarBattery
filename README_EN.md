<div align="center">
  <img src="docs/logo.png" alt="TaskbarBattery Logo" width="84" height="84" />
  <h1>TaskbarBattery</h1>
  <p><strong>Lightweight, standalone Windows taskbar battery indicator for wireless mice &amp; keyboards</strong><br/>Compatible with ATK / VXE / VGN wireless peripherals — no background HUB required</p>

  <p>
    <a href="README.md">简体中文</a> | <strong>English</strong>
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

## Preview

<div align="center">
  <img src="docs/screenshot.png" alt="TaskbarBattery Live Taskbar Screenshot" width="270" />
</div>

> Actual Windows taskbar screenshot (mouse charging `⚡ 90%`, keyboard `69%`). TaskbarBattery automatically identifies connected devices and fetches matching product images, falling back to built-in original icons when offline or for unknown models.

## Features

- **Standalone & Ultra-Lightweight**: Built natively with .NET 10 WPF and Windows Win32 / HID APIs (`hid.dll` / `setupapi.dll` / `Shell_NotifyIconW`) — zero Electron or WinForms overhead, and no need to keep ATK HUB running in the background.
- **Auto Model Identification & Image Fetching**:
  - Identifies wireless mouse models via Compx HID `OP 0x03` (`CID/MID`) and keyboards via USB product descriptors.
  - Multi-tier icon resolution: user custom `icons/` → local ATK HUB colorway cache → automatic official CDN fetch & local cache → original built-in vector icons.
- **Seamless Taskbar Integration & Free Dragging**:
  - Automatically adapts to Windows Light / Dark taskbar themes and hides during fullscreen games or videos.
  - **Drag with left mouse button** to move anywhere on the taskbar or desktop (avoiding overlapping taskbar icons), with magnetic vertical snapping near the taskbar, a frosted pill background when floating on the desktop, and automatic position persistence.
- **One-Click Launch ATK HUB**: Single-click any device reading (without dragging) to launch or bring ATK HUB to the foreground; automatically detects the installation path from the Windows Registry or lets you choose it manually.
- **Clear Visual Indicators**: Highlights low battery (≤ 20%) in red, displays a green lightning bolt while charging, and dims sleeping/offline devices while retaining the last known percentage.

## Supported Protocols & Devices

| Category | Protocol | USB VID | HID Interface | Example Devices |
| --- | --- | --- | --- | --- |
| Wireless Mice | Compx 17-byte HID | `0x3554` / `0x373B` | `UsagePage 0xFF02` | VXE R1 series, F1 series, ATK wireless mice |
| Wireless Keyboards | RDR / Evision 64-byte HID | `0x320F` | `UsagePage 0xFF1C` | VGN V98pro V2, S99, V75, N75 Pro, etc. |

## Getting Started

### Download (Recommended)
Grab the latest release from the [Releases page](https://github.com/NoxiousKoala1/TaskbarBattery/releases/latest):
- **`*-win-x64-standalone.zip`**: Self-contained single-file build — extract and run `TaskbarBattery.exe` directly with no runtime required.
- **`*-win-x64.zip`**: Lightweight build (requires [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)).

### Build from Source (requires .NET 10 SDK)
```powershell
git clone https://github.com/NoxiousKoala1/TaskbarBattery.git
cd TaskbarBattery
dotnet build TaskbarBattery.csproj -c Release
```
Run `bin/Release/net10.0-windows/TaskbarBattery.exe`.

### CLI Diagnostic Check
```powershell
.\bin\Release\net10.0-windows\TaskbarBattery.exe --check
```
Example output:
```text
Mouse: VXE R1 PRO (model=r1-pro, cid=1, mid=201) | 80% | Charging=False | Sleep=False | Voltage=4017mV | Image=atk-hub-cache
Keyboard: VGN V98pro V2 2.4G Dongle (model=v98pro-v2, cid=, mid=) | 70% | Charging=False | Sleep=False | Voltage=mV | Image=atk-hub-cache
ATK HUB: D:\A\Tools\HUB\ATK HUB\ATK HUB.exe
```

## Usage

- **Left-click**: Launch or activate ATK HUB.
- **Left-click & drag**: Freely reposition the bar (auto-saves position; magnetically snaps to the taskbar).
- **Right-click (bar or tray icon)**:
  - Open ATK HUB / Refresh Battery / Re-fetch Device Images
  - Show on Taskbar / Lock Position / Reset to Auto Position
  - Start with Windows / Set ATK HUB Path / Open Custom Icons Folder (`icons/mouse.png`, `icons/keyboard.png`)

## Project Structure

```text
TaskbarBattery/
├── Assets/                  # Original multi-resolution app icon & fallback device icons
├── Models/
│   └── DeviceBatteryInfo.cs # Device battery & model state
├── Services/
│   ├── HidBatteryService.cs # Native Win32 HID enumeration, model ID & battery polling
│   ├── DeviceImageService.cs# Automatic image matching, CDN download & caching
│   ├── TaskbarLocator.cs    # Taskbar geometry, light/dark theme & fullscreen detection
│   ├── TrayIconService.cs   # Native Win32 tray icon & popup menu (no WinForms dependency)
│   ├── AtkHubLauncher.cs    # Registry auto-discovery & ATK HUB launcher
│   ├── AppSettingsService.cs# Persistent position & path settings
│   └── AutoStartService.cs  # Windows startup registry management
├── MainWindow.xaml(.cs)     # Taskbar overlay UI & drag-to-move interaction
└── App.xaml(.cs)            # Single-instance mutex & --check CLI mode
```

## License, Credits & Disclaimer

- **Inspiration & Origin**: The concept of this project is inspired by the taskbar battery display feature in the official **ATK HUB**. Built on standard hardware HID protocols, it is **independently implemented from scratch** in native .NET WPF (with additions such as free drag-to-move positioning, position lock, and one-click ATK HUB launch). This repository contains no source code or binaries from the official client.
- **License**: All source code in this repository and the original icons in `Assets/` and `docs/logo.png` are licensed under the **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)**.
- **Copyright & Disclaimer**:
  - This is an independent community open-source utility and is not affiliated with or endorsed by ATK / VXE / VGN.
  - Device product thumbnails shown in `docs/screenshot.png` or loaded on demand on the user's machine at runtime remain the copyright and trademarks of their respective hardware manufacturers. This repository does not store or redistribute any official product image assets.
