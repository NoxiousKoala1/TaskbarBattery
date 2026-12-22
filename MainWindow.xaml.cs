using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarBattery.Models;
using TaskbarBattery.Services;
using Microsoft.Win32;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;

namespace TaskbarBattery;

public partial class MainWindow : Window
{
    private const int ItemDipWidth = 86;
    private const int DragThresholdPx = 6;
    private const int TaskbarSnapPx = 24;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;

    private readonly HidBatteryService _hidService = new();
    private readonly DeviceImageService _imageService = new();
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _positionTimer;
    private TrayIconService? _trayIcon;

    private IReadOnlyList<DeviceBatteryInfo> _devices = Array.Empty<DeviceBatteryInfo>();
    private AppSettings _settings;
    private bool _taskbarEnabled = true;
    private bool _isDarkTheme = false;
    private bool _isPolling = false;
    private bool _isFloatingOutsideTaskbar = false;
    private IntPtr _hwnd;

    // Drag state (in physical screen pixels)
    private bool _pointerDown = false;
    private bool _isDragging = false;
    private int _dragStartCursorX;
    private int _dragStartCursorY;
    private int _dragStartWinX;
    private int _dragStartWinY;
    private int _lastPhysWidth = 180;
    private int _lastPhysHeight = 48;
    private TaskbarLocator.RECT _lastTaskbarRect;

    public MainWindow()
    {
        _settings = AppSettingsService.Load();
        InitializeComponent();

        PillBorder.MouseLeftButtonDown += OnPillMouseLeftButtonDown;
        PillBorder.MouseMove += OnPillMouseMove;
        PillBorder.MouseLeftButtonUp += OnPillMouseLeftButtonUp;
        PillBorder.MouseRightButtonUp += OnPillMouseRightButtonUp;

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _pollTimer.Tick += async (_, _) => await RefreshDevicesAsync();

        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _positionTimer.Tick += (_, _) => UpdateTaskbarPosition();

        SourceInitialized += OnSourceInitialized;
        Loaded += async (_, _) =>
        {
            await RefreshDevicesAsync();
            _pollTimer.Start();
            _positionTimer.Start();
        };
        Closed += (_, _) => Cleanup();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        TaskbarLocator.ApplyNoActivateTopmost(_hwnd);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);

        SetupTrayIcon();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }

        if (_trayIcon is not null && _trayIcon.ProcessMessage(msg, wParam, lParam))
        {
            handled = true;
            return IntPtr.Zero;
        }

        return IntPtr.Zero;
    }

    private void OnPillMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pointerDown = true;
        _isDragging = false;
        (_dragStartCursorX, _dragStartCursorY) = TaskbarLocator.GetCursorPhysicalPos();
        if (TaskbarLocator.TryGetWindowPhysicalRect(_hwnd, out var rect))
        {
            _dragStartWinX = rect.Left;
            _dragStartWinY = rect.Top;
        }
        PillBorder.CaptureMouse();
        e.Handled = true;
    }

    private void OnPillMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_pointerDown || _settings.PositionLocked || e.LeftButton != MouseButtonState.Pressed)
            return;

        var (curX, curY) = TaskbarLocator.GetCursorPhysicalPos();
        int dx = curX - _dragStartCursorX;
        int dy = curY - _dragStartCursorY;

        if (!_isDragging && (Math.Abs(dx) >= DragThresholdPx || Math.Abs(dy) >= DragThresholdPx))
        {
            _isDragging = true;
            PillBorder.Cursor = System.Windows.Input.Cursors.SizeAll;
        }

        if (!_isDragging)
            return;

        int newX = _dragStartWinX + dx;
        int newY = _dragStartWinY + dy;

        // Magnetic snap vertically to taskbar so horizontal adjustment stays neatly aligned
        if (_lastTaskbarRect.Bottom > _lastTaskbarRect.Top &&
            Math.Abs(newY - _lastTaskbarRect.Top) <= TaskbarSnapPx)
        {
            newY = _lastTaskbarRect.Top;
        }

        // Clamp within virtual screen bounds
        var vScreen = TaskbarLocator.GetVirtualScreenBounds();
        newX = Math.Clamp(newX, vScreen.Left, Math.Max(vScreen.Left, vScreen.Right - _lastPhysWidth));
        newY = Math.Clamp(newY, vScreen.Top, Math.Max(vScreen.Top, vScreen.Bottom - _lastPhysHeight));

        _settings.UseCustomPosition = true;
        _settings.CustomX = newX;
        _settings.CustomY = newY;

        UpdateFloatingAppearance(newY);
        TaskbarLocator.PositionAboveTaskbar(_hwnd, newX, newY, _lastPhysWidth, _lastPhysHeight);
        e.Handled = true;
    }

    private void OnPillMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pointerDown)
            return;

        bool wasDragging = _isDragging;
        _pointerDown = false;
        _isDragging = false;
        PillBorder.Cursor = System.Windows.Input.Cursors.Hand;
        if (PillBorder.IsMouseCaptured)
            PillBorder.ReleaseMouseCapture();

        if (wasDragging)
        {
            AppSettingsService.Save(_settings);
        }
        else
        {
            LaunchAtkHubWithFeedback();
        }
        e.Handled = true;
    }

    private void OnPillMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_trayIcon is not null)
        {
            var (x, y) = TaskbarLocator.GetCursorPhysicalPos();
            _trayIcon.ShowContextMenu(x, y);
        }
        e.Handled = true;
    }

    private void UpdateFloatingAppearance(int physicalY)
    {
        bool outside = _lastTaskbarRect.Bottom > _lastTaskbarRect.Top &&
                       Math.Abs(physicalY - _lastTaskbarRect.Top) > 4;
        if (_isFloatingOutsideTaskbar == outside && PillBorder.BorderThickness.Left > 0 == outside)
            return;

        _isFloatingOutsideTaskbar = outside;
        if (outside)
        {
            PillBorder.Background = _isDarkTheme
                ? new SolidColorBrush(MediaColor.FromArgb(0xEC, 0x23, 0x25, 0x2A))
                : new SolidColorBrush(MediaColor.FromArgb(0xEC, 0xF6, 0xF7, 0xF9));
            PillBorder.BorderBrush = _isDarkTheme
                ? new SolidColorBrush(MediaColor.FromArgb(0x28, 0xFF, 0xFF, 0xFF))
                : new SolidColorBrush(MediaColor.FromArgb(0x1E, 0x00, 0x00, 0x00));
            PillBorder.BorderThickness = new Thickness(1);
        }
        else
        {
            PillBorder.Background = MediaBrushes.Transparent;
            PillBorder.BorderBrush = MediaBrushes.Transparent;
            PillBorder.BorderThickness = new Thickness(0);
        }
    }

    private void SetupTrayIcon()
    {
        Stream? iconStream = null;
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            iconStream = streamInfo?.Stream;
        }
        catch
        {
            iconStream = null;
        }

        using (iconStream)
        {
            _trayIcon = new TrayIconService(_hwnd, iconStream, "TaskbarBattery - 读取中...");
        }

        _trayIcon.LeftDoubleClick += LaunchAtkHubWithFeedback;
        _trayIcon.MenuItemsProvider = BuildTrayMenuItems;
    }

    private IReadOnlyList<TrayMenuItem> BuildTrayMenuItems()
    {
        var items = new List<TrayMenuItem>();

        if (_devices.Count == 0)
        {
            items.Add(TrayMenuItem.Command("未检测到 ATK/VXE/VGN 无线设备", enabled: false));
        }
        else
        {
            foreach (var d in _devices)
            {
                items.Add(TrayMenuItem.Command(d.TooltipText.Replace(" · 单击唤起 ATK HUB", ""), enabled: false));
            }
        }

        items.Add(TrayMenuItem.Separator());
        items.Add(TrayMenuItem.Command("打开 ATK HUB", LaunchAtkHubWithFeedback));
        items.Add(TrayMenuItem.Command("立即刷新电量", () => _ = RefreshDevicesAsync()));
        items.Add(TrayMenuItem.Command("重新拉取设备图片", () =>
        {
            _imageService.ClearCache();
            _ = RefreshDevicesAsync();
        }));

        items.Add(TrayMenuItem.Separator());
        items.Add(TrayMenuItem.Command("在任务栏显示", () =>
        {
            _taskbarEnabled = !_taskbarEnabled;
            UpdateTaskbarPosition();
        }, isChecked: _taskbarEnabled));

        items.Add(TrayMenuItem.Command("锁定位置（禁止拖动）", () =>
        {
            _settings.PositionLocked = !_settings.PositionLocked;
            AppSettingsService.Save(_settings);
            RenderDevices();
        }, isChecked: _settings.PositionLocked));

        items.Add(TrayMenuItem.Command("重置为自动位置", () =>
        {
            _settings.UseCustomPosition = false;
            AppSettingsService.Save(_settings);
            UpdateTaskbarPosition();
        }));

        bool autoStartEnabled = AutoStartService.IsEnabled();
        items.Add(TrayMenuItem.Command("开机自动启动", () => AutoStartService.SetEnabled(!autoStartEnabled), isChecked: autoStartEnabled));
        items.Add(TrayMenuItem.Command("设置 ATK HUB 路径...", BrowseAtkHubPath));
        items.Add(TrayMenuItem.Command("自定义图标文件夹...", OpenCustomIconsFolder));

        items.Add(TrayMenuItem.Separator());
        items.Add(TrayMenuItem.Command("退出", () => System.Windows.Application.Current.Shutdown()));

        return items;
    }

    private void LaunchAtkHubWithFeedback()
    {
        if (!AtkHubLauncher.LaunchOrActivate(out string msg))
        {
            _trayIcon?.ShowBalloon("TaskbarBattery", msg, isWarning: true, timeoutMs: 3500);
        }
    }

    private void BrowseAtkHubPath()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 ATK HUB.exe",
            Filter = "ATK HUB 可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            FileName = "ATK HUB.exe"
        };

        string? current = AtkHubLauncher.FindExecutablePath();
        if (!string.IsNullOrWhiteSpace(current))
        {
            string? dir = Path.GetDirectoryName(current);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                dlg.InitialDirectory = dir;
        }

        if (dlg.ShowDialog() == true && File.Exists(dlg.FileName))
        {
            _settings.AtkHubExePath = dlg.FileName;
            AppSettingsService.Save(_settings);
            _trayIcon?.ShowBalloon("TaskbarBattery", $"已保存 ATK HUB 路径：{dlg.FileName}", isWarning: false, timeoutMs: 2500);
        }
    }

    private void OpenCustomIconsFolder()
    {
        try
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "icons");
            Directory.CreateDirectory(dir);
            string readme = Path.Combine(dir, "说明.txt");
            if (!File.Exists(readme))
            {
                File.WriteAllText(readme,
                    "程序会自动识别设备型号并拉取官方图片；如需手动覆盖默认图标，可将 PNG 放入此文件夹并重启：\r\n" +
                    "  mouse.png    -> 覆盖鼠标图标\r\n" +
                    "  keyboard.png -> 覆盖键盘图标\r\n");
            }
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private async Task RefreshDevicesAsync()
    {
        if (_isPolling) return;
        _isPolling = true;
        try
        {
            var latest = await Task.Run(() => _hidService.PollDevices());
            _devices = latest;
            RenderDevices();
            UpdateTrayTooltipAndMenu();
            UpdateTaskbarPosition();

            bool anyDownloaded = false;
            foreach (var dev in latest)
            {
                if (await _imageService.EnsureImageFetchedAsync(dev))
                    anyDownloaded = true;
            }
            if (anyDownloaded)
                RenderDevices();
        }
        catch { }
        finally
        {
            _isPolling = false;
        }
    }

    private void RenderDevices()
    {
        DevicesPanel.Children.Clear();

        MediaBrush textBrush = _isDarkTheme
            ? new SolidColorBrush(MediaColor.FromRgb(0xF5, 0xF5, 0xF7))
            : new SolidColorBrush(MediaColor.FromRgb(0x20, 0x21, 0x24));

        MediaBrush lowBrush = _isDarkTheme
            ? new SolidColorBrush(MediaColor.FromRgb(0xFF, 0x9B, 0x91))
            : new SolidColorBrush(MediaColor.FromRgb(0xBB, 0x31, 0x27));

        MediaBrush hoverBrush = _isDarkTheme
            ? new SolidColorBrush(MediaColor.FromArgb(0x22, 0xFF, 0xFF, 0xFF))
            : new SolidColorBrush(MediaColor.FromArgb(0x14, 0x00, 0x00, 0x00));

        MediaBrush chargeBrush = _isDarkTheme
            ? new SolidColorBrush(MediaColor.FromRgb(0x4A, 0xDE, 0x80))
            : new SolidColorBrush(MediaColor.FromRgb(0x16, 0xA3, 0x4A));

        string dragHint = _settings.PositionLocked ? "（位置已锁定）" : " · 按住拖动可自由移动";

        foreach (var dev in _devices)
        {
            var border = new Border
            {
                Width = ItemDipWidth,
                Height = double.NaN,
                CornerRadius = new CornerRadius(4),
                Background = MediaBrushes.Transparent,
                Padding = new Thickness(4, 2, 4, 2),
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = dev.IsSleeping ? 0.55 : 1.0,
                ToolTip = dev.TooltipText + dragHint
            };

            border.MouseEnter += (_, _) => border.Background = hoverBrush;
            border.MouseLeave += (_, _) => border.Background = MediaBrushes.Transparent;

            var row = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var imgSource = _imageService.GetBestImageSync(dev, out _);
            if (imgSource is not null)
            {
                var img = new System.Windows.Controls.Image
                {
                    Source = imgSource,
                    Width = 24,
                    Height = 24,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                row.Children.Add(img);
            }

            if (dev.IsCharging && !dev.IsSleeping)
            {
                var bolt = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 6,0 L 1,7 L 5,7 L 4,13 L 10,5.5 L 6,5.5 Z"),
                    Fill = chargeBrush,
                    Width = 10,
                    Height = 13,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(0, 0, 2, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(bolt);
            }

            string pctText = dev.BatteryLevel is int lvl ? $"{lvl}%" : "--";
            bool isLow = dev.BatteryLevel is int l && l <= 20 && !dev.IsCharging;

            var txt = new TextBlock
            {
                Text = pctText,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI, Microsoft YaHei UI"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = isLow ? lowBrush : textBrush,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(txt);

            border.Child = row;
            DevicesPanel.Children.Add(border);
        }
    }

    private void UpdateTrayTooltipAndMenu()
    {
        if (_trayIcon is null) return;

        if (_devices.Count == 0)
        {
            _trayIcon.SetTooltip("TaskbarBattery - 未检测到设备");
        }
        else
        {
            var summary = string.Join(" | ", _devices.Select(d =>
            {
                string tag = d.Kind == DeviceKind.Mouse ? "鼠标" : "键盘";
                string val = d.IsSleeping ? "休眠" : (d.BatteryLevel is int l ? $"{l}%" : "--");
                if (d.IsCharging && !d.IsSleeping) val += "⚡";
                return $"{tag} {val}";
            }));
            _trayIcon.SetTooltip($"电量: {summary}");
        }
    }

    private void UpdateTaskbarPosition()
    {
        if (_hwnd == IntPtr.Zero || _isDragging) return;

        if (!_taskbarEnabled || _devices.Count == 0)
        {
            if (Visibility == Visibility.Visible)
                Hide();
            return;
        }

        int dipWidth = Math.Max(1, _devices.Count) * ItemDipWidth + 8;

        var probe = TaskbarLocator.GetPlacement(dipWidth);
        if (!probe.ShouldShow)
        {
            if (Visibility == Visibility.Visible)
                Hide();
            return;
        }

        int physWidth = (int)Math.Round(dipWidth * probe.ScaleFactor);
        var placement = TaskbarLocator.GetPlacement(physWidth);
        if (!placement.ShouldShow)
        {
            if (Visibility == Visibility.Visible)
                Hide();
            return;
        }

        _lastPhysWidth = physWidth;
        _lastPhysHeight = placement.PhysicalHeight;
        _lastTaskbarRect = placement.TaskbarRect;

        if (_isDarkTheme != placement.IsDarkTheme)
        {
            _isDarkTheme = placement.IsDarkTheme;
            RenderDevices();
            _isFloatingOutsideTaskbar = !_isFloatingOutsideTaskbar; // force style refresh
        }

        int targetX = placement.PhysicalX;
        int targetY = placement.PhysicalY;

        if (_settings.UseCustomPosition)
        {
            var vScreen = TaskbarLocator.GetVirtualScreenBounds();
            targetX = Math.Clamp(_settings.CustomX, vScreen.Left, Math.Max(vScreen.Left, vScreen.Right - physWidth));
            targetY = Math.Clamp(_settings.CustomY, vScreen.Top, Math.Max(vScreen.Top, vScreen.Bottom - placement.PhysicalHeight));
        }

        UpdateFloatingAppearance(targetY);

        if (Visibility != Visibility.Visible)
            Show();

        TaskbarLocator.PositionAboveTaskbar(
            _hwnd,
            targetX,
            targetY,
            physWidth,
            placement.PhysicalHeight);
    }

    private async void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            await Task.Delay(2000);
            await Dispatcher.InvokeAsync(async () => await RefreshDevicesAsync());
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(UpdateTaskbarPosition);
    }

    private void Cleanup()
    {
        _pollTimer.Stop();
        _positionTimer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        if (_trayIcon is not null)
        {
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }
}
