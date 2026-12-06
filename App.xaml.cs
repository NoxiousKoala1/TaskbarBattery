using System.Windows;

namespace TaskbarBattery;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // CLI check mode: --check prints live battery readings, identified models, image sources, and ATK HUB path
        if (e.Args.Contains("--check", StringComparer.OrdinalIgnoreCase))
        {
            var svc = new Services.HidBatteryService();
            var imgSvc = new Services.DeviceImageService();
            var list = svc.PollDevices();
            foreach (var d in list)
            {
                _ = imgSvc.GetBestImageSync(d, out string imgSrc);
                if (imgSrc == "fallback")
                {
                    if (imgSvc.EnsureImageFetchedAsync(d).GetAwaiter().GetResult())
                        _ = imgSvc.GetBestImageSync(d, out imgSrc);
                }
                Console.WriteLine($"{d.Kind}: {d.Name} (model={d.ModelKey}, cid={d.ChipCid}, mid={d.ChipMid}) | {d.BatteryLevel}% | Charging={d.IsCharging} | Sleep={d.IsSleeping} | Voltage={d.VoltageMv}mV | Image={imgSrc}");
            }
            Console.WriteLine($"ATK HUB: {Services.AtkHubLauncher.FindExecutablePath() ?? "<not found>"}");
            Shutdown();
            return;
        }

        _singleInstanceMutex = new Mutex(true, @"Local\TaskbarBattery_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _mainWindow = new MainWindow();
        _mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainWindow?.Close();
        if (_singleInstanceMutex is not null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
