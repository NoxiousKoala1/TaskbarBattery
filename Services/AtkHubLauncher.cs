using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskbarBattery.Services;

public static class AtkHubLauncher
{
    public static string? FindExecutablePath()
    {
        // 1. User-configured path
        string? configured = LoadConfiguredPath();
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        // 2. Windows Registry Uninstall keys (handles custom install locations like D:\A\Tools\HUB\ATK HUB\ATK HUB.exe)
        string? fromReg = FindInUninstallRegistry();
        if (!string.IsNullOrWhiteSpace(fromReg) && File.Exists(fromReg))
            return fromReg;

        // 3. Running process path (if ATK HUB happens to be open)
        try
        {
            foreach (var proc in Process.GetProcessesByName("ATK HUB"))
            {
                try
                {
                    string? path = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                        return path;
                }
                catch { }
                finally { proc.Dispose(); }
            }
        }
        catch { }

        // 4. Common install paths
        string[] commonPaths =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ATK HUB", "ATK HUB.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "atk-hub", "ATK HUB.exe"),
            @"C:\Program Files\ATK HUB\ATK HUB.exe",
            @"C:\Program Files (x86)\ATK HUB\ATK HUB.exe",
            @"D:\Program Files\ATK HUB\ATK HUB.exe",
        ];

        foreach (string p in commonPaths)
        {
            if (File.Exists(p))
                return p;
        }

        return null;
    }

    public static bool LaunchOrActivate(out string message)
    {
        string? exePath = FindExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            message = "未找到 ATK HUB.exe，请在托盘右键菜单中选择「设置 ATK HUB 路径...」";
            return false;
        }

        try
        {
            // If ATK HUB is already running, try bringing its window to the foreground first;
            // launching ATK HUB.exe also triggers Electron's single-instance wake handler!
            foreach (var proc in Process.GetProcessesByName("ATK HUB"))
            {
                try
                {
                    if (proc.MainWindowHandle != IntPtr.Zero)
                    {
                        ShowWindow(proc.MainWindowHandle, SW_RESTORE);
                        SetForegroundWindow(proc.MainWindowHandle);
                    }
                }
                catch { }
                finally { proc.Dispose(); }
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
                UseShellExecute = true
            });

            message = $"已唤起 {exePath}";
            return true;
        }
        catch (Exception ex)
        {
            message = $"启动 ATK HUB 失败: {ex.Message}";
            return false;
        }
    }

    public static void SaveConfiguredPath(string exePath)
    {
        var settings = AppSettingsService.Load();
        settings.AtkHubExePath = exePath;
        AppSettingsService.Save(settings);
    }

    private static string? LoadConfiguredPath()
    {
        return AppSettingsService.Load().AtkHubExePath;
    }

    private static string? FindInUninstallRegistry()
    {
        (RegistryKey Root, string SubKey)[] roots =
        [
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        ];

        foreach (var (root, subKey) in roots)
        {
            try
            {
                using var uninstallKey = root.OpenSubKey(subKey);
                if (uninstallKey is null) continue;

                foreach (string name in uninstallKey.GetSubKeyNames())
                {
                    try
                    {
                        using var appKey = uninstallKey.OpenSubKey(name);
                        if (appKey is null) continue;

                        string displayName = appKey.GetValue("DisplayName") as string ?? string.Empty;
                        if (!displayName.Contains("ATK", StringComparison.OrdinalIgnoreCase) ||
                            !displayName.Contains("HUB", StringComparison.OrdinalIgnoreCase))
                            continue;

                        string? displayIcon = appKey.GetValue("DisplayIcon") as string;
                        string? candidate = ExtractExePath(displayIcon);
                        if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                            return candidate;

                        string? installLoc = appKey.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(installLoc))
                        {
                            string exe = Path.Combine(installLoc.Trim('"'), "ATK HUB.exe");
                            if (File.Exists(exe))
                                return exe;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        return null;
    }

    private static string? ExtractExePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim();
        int comma = s.LastIndexOf(',');
        if (comma > 0)
            s = s[..comma];
        return s.Trim().Trim('"');
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
