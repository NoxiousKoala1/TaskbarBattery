using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskbarBattery.Services;

public sealed record TaskbarPlacement(
    bool ShouldShow,
    int PhysicalX,
    int PhysicalY,
    int PhysicalHeight,
    double ScaleFactor,
    bool IsDarkTheme,
    IntPtr TaskbarHwnd,
    TaskbarLocator.RECT TaskbarRect);

public static class TaskbarLocator
{
    public static TaskbarPlacement GetPlacement(int desiredPhysicalWidth)
    {
        IntPtr taskbarHwnd = FindWindow("Shell_TrayWnd", null);
        if (taskbarHwnd == IntPtr.Zero || !IsWindowVisible(taskbarHwnd))
            return new TaskbarPlacement(false, 0, 0, 0, 1.0, false, IntPtr.Zero, default);

        if (!GetWindowRect(taskbarHwnd, out RECT taskbarRect))
            return new TaskbarPlacement(false, 0, 0, 0, 1.0, false, taskbarHwnd, default);

        int barWidth = taskbarRect.Right - taskbarRect.Left;
        int barHeight = taskbarRect.Bottom - taskbarRect.Top;
        if (barWidth <= 0 || barHeight <= 0)
            return new TaskbarPlacement(false, 0, 0, 0, 1.0, false, taskbarHwnd, taskbarRect);

        // Hide if taskbar is auto-hidden off-screen or a fullscreen app covers the primary monitor
        if (IsFullscreenAppCoveringTaskbar(taskbarHwnd, taskbarRect))
            return new TaskbarPlacement(false, 0, 0, 0, 1.0, IsTaskbarDarkTheme(), taskbarHwnd, taskbarRect);

        uint dpi = GetDpiForWindow(taskbarHwnd);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;

        // Default anchor: right side of taskbar minus tray area
        int rightEdge = taskbarRect.Right - (int)(160 * scale);

        IntPtr trayHwnd = FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        if (trayHwnd != IntPtr.Zero && GetWindowRect(trayHwnd, out RECT trayRect) && trayRect.Left > taskbarRect.Left)
        {
            rightEdge = trayRect.Left;
        }

        // Check for Windows 11 system tray chevron / overflow button if separate
        int margin = (int)(8 * scale);
        int x = rightEdge - desiredPhysicalWidth - margin;

        // Clamp within taskbar bounds
        int minX = taskbarRect.Left + (int)(8 * scale);
        if (x < minX)
            x = minX;

        bool isDark = IsTaskbarDarkTheme();
        return new TaskbarPlacement(true, x, taskbarRect.Top, barHeight, scale, isDark, taskbarHwnd, taskbarRect);
    }

    public static (int X, int Y) GetCursorPhysicalPos()
    {
        return GetCursorPos(out POINT pt) ? (pt.X, pt.Y) : (0, 0);
    }

    public static bool TryGetWindowPhysicalRect(IntPtr hwnd, out RECT rect)
    {
        return GetWindowRect(hwnd, out rect);
    }

    public static RECT GetVirtualScreenBounds()
    {
        int left = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int top = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int height = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        return new RECT
        {
            Left = left,
            Top = top,
            Right = left + width,
            Bottom = top + height
        };
    }

    public static bool IsTaskbarDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int val)
                return val == 0;
        }
        catch
        {
            // Fallback to dark
        }
        return true;
    }

    public static void ApplyNoActivateTopmost(IntPtr hwnd)
    {
        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        exStyle &= ~WS_EX_APPWINDOW;
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
    }

    public static void PositionAboveTaskbar(IntPtr hwnd, int x, int y, int width, int height)
    {
        SetWindowPos(
            hwnd,
            HWND_TOPMOST,
            x, y, width, height,
            SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private static bool IsFullscreenAppCoveringTaskbar(IntPtr taskbarHwnd, RECT taskbarRect)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == taskbarHwnd)
            return false;

        // Ignore desktop / worker windows
        var sb = new System.Text.StringBuilder(64);
        GetClassName(fg, sb, sb.Capacity);
        string cls = sb.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        if (!GetWindowRect(fg, out RECT fgRect))
            return false;

        IntPtr monitor = MonitorFromWindow(taskbarHwnd, MONITOR_DEFAULTTOPRIMARY);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi))
            return false;

        // Foreground window covers the entire monitor including the taskbar
        return fgRect.Left <= mi.rcMonitor.Left &&
               fgRect.Top <= mi.rcMonitor.Top &&
               fgRect.Right >= mi.rcMonitor.Right &&
               fgRect.Bottom >= mi.rcMonitor.Bottom;
    }

    #region Win32 P/Invoke

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    #endregion
}
