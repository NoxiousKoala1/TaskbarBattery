using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TaskbarBattery.Models;

namespace TaskbarBattery.Services;

public sealed class DeviceImageService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static readonly string CacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TaskbarBattery",
        "image-cache");

    private static readonly string AtkHubCacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ATK-HUB",
        "device-taskbar-images",
        "v1");

    // Official ATK / VXE / VGN CDN product images (extracted from ATK HUB 3.2.35)
    private static readonly (string Keyword, DeviceKind Kind, string Url)[] OfficialCatalog =
    [
        // Keyboards (VGN / VXE / ATK)
        ("v98pro v2", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/v98pro-v2-skin/bc/v98pro-v2-bc.png"),
        ("v98pro", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/v98pro-skin/haiyan/v98pro-haiyan.png"),
        ("s99 pro", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/s99-skin/abl/s99pro-abl.png"),
        ("s99", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/s99-skin/white/s99-white.png"),
        ("v75 pro", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/device/keyboard/v75pro/pink/v75pro-pink.png"),
        ("v75 evo", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/v75evo-skin/green/v75evo-green.png"),
        ("v75x ultra", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/v75x-ultra/jidi.png"),
        ("v75x", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/v75x/v75x-white.webp"),
        ("n75 pro", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/n75pro-skin/green/n75pro-green.webp"),
        ("a98", DeviceKind.Keyboard, "https://bpcdn.atkgear.com/device/ossAssets/a98/sea-salt.webp"),

        // Mice (VXE / ATK)
        ("r1 pro", DeviceKind.Mouse, "https://bpcdn.atkgear.com/device/ossAssets/f1/sky-f1-v2-white.webp"),
        ("f1 v2", DeviceKind.Mouse, "https://bpcdn.atkgear.com/device/ossAssets/f1/sky-f1-v2-white.webp"),
        ("f1", DeviceKind.Mouse, "https://bpcdn.atkgear.com/device/ossAssets/f1/sky-f1-v2-white.webp"),
        ("a9", DeviceKind.Mouse, "https://bpcdn.atkgear.com/device/ossAssets/a9/white.webp"),
    ];

    private readonly Dictionary<string, ImageSource> _memoryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _attemptedFetch = new(StringComparer.OrdinalIgnoreCase);

    private ImageSource? _fallbackMouse;
    private ImageSource? _fallbackKeyboard;

    static DeviceImageService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) TaskbarBattery/1.0");
    }

    public DeviceImageService()
    {
        _fallbackMouse = LoadPackBitmap("pack://application:,,,/Assets/mouse.png");
        _fallbackKeyboard = LoadPackBitmap("pack://application:,,,/Assets/keyboard.png");
    }

    public void ClearCache()
    {
        _memoryCache.Clear();
        _attemptedFetch.Clear();
        try
        {
            if (Directory.Exists(CacheDir))
                Directory.Delete(CacheDir, recursive: true);
        }
        catch { }
    }

    /// <summary>
    /// Returns the best currently available icon synchronously, and if needed triggers an async fetch/download.
    /// </summary>
    public ImageSource? GetBestImageSync(DeviceBatteryInfo device, out string sourceLabel)
    {
        string key = BuildDeviceKey(device);
        if (_memoryCache.TryGetValue(key, out var cached))
        {
            sourceLabel = "memory";
            return cached;
        }

        // Tier 1: User custom override in <exeDir>\icons\
        string? customFile = FindUserCustomIcon(device);
        if (customFile is not null && TryLoadFileBitmap(customFile) is { } customBmp)
        {
            _memoryCache[key] = customBmp;
            sourceLabel = $"custom:{Path.GetFileName(customFile)}";
            return customBmp;
        }

        // Tier 2: ATK HUB's own local taskbar image cache (matches exact user colorway!)
        string? atkHubPng = FindAtkHubCachedImage(device);
        if (atkHubPng is not null && TryLoadFileBitmap(atkHubPng) is { } hubBmp)
        {
            _memoryCache[key] = hubBmp;
            sourceLabel = "atk-hub-cache";
            return hubBmp;
        }

        // Tier 3: Local downloaded CDN cache (%LOCALAPPDATA%\TaskbarBattery\image-cache\)
        string localCachePath = GetLocalCachePath(key);
        if (File.Exists(localCachePath) && TryLoadFileBitmap(localCachePath) is { } dlBmp)
        {
            _memoryCache[key] = dlBmp;
            sourceLabel = "cdn-cache";
            return dlBmp;
        }

        sourceLabel = "fallback";
        return device.Kind == DeviceKind.Mouse ? _fallbackMouse : _fallbackKeyboard;
    }

    /// <summary>
    /// Asynchronously fetches the official device image from ATK's CDN if not already cached locally.
    /// Returns true if a new image was downloaded and cached.
    /// </summary>
    public async Task<bool> EnsureImageFetchedAsync(DeviceBatteryInfo device)
    {
        string key = BuildDeviceKey(device);
        if (_memoryCache.ContainsKey(key) || _attemptedFetch.Contains(key))
            return false;

        // If Tier 1/2/3 already exist on disk, no need to download
        if (FindUserCustomIcon(device) is not null ||
            FindAtkHubCachedImage(device) is not null ||
            File.Exists(GetLocalCachePath(key)))
        {
            return false;
        }

        _attemptedFetch.Add(key);

        string? url = ResolveOfficialCdnUrl(device);
        if (string.IsNullOrWhiteSpace(url))
            return false;

        try
        {
            byte[] bytes = await Http.GetByteArrayAsync(url);
            if (bytes.Length < 100)
                return false;

            Directory.CreateDirectory(CacheDir);
            string dest = GetLocalCachePath(key);
            await File.WriteAllBytesAsync(dest, bytes);

            var bmp = TryLoadFileBitmap(dest);
            if (bmp is not null)
            {
                _memoryCache[key] = bmp;
                return true;
            }
        }
        catch
        {
            // Offline or CDN unreachable -> stay on fallback gracefully
        }

        return false;
    }

    private static string BuildDeviceKey(DeviceBatteryInfo device)
    {
        string raw = $"{device.Kind}_{device.VendorId:X4}_{device.ProductId:X4}_{device.Name}";
        var chars = raw.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return new string(chars);
    }

    private static string GetLocalCachePath(string key) => Path.Combine(CacheDir, $"{key}.img");

    private static string? FindUserCustomIcon(DeviceBatteryInfo device)
    {
        string iconsDir = Path.Combine(AppContext.BaseDirectory, "icons");
        if (!Directory.Exists(iconsDir)) return null;

        string kindName = device.Kind == DeviceKind.Mouse ? "mouse.png" : "keyboard.png";
        string path = Path.Combine(iconsDir, kindName);
        return File.Exists(path) ? path : null;
    }

    private static string? FindAtkHubCachedImage(DeviceBatteryInfo device)
    {
        try
        {
            if (!Directory.Exists(AtkHubCacheDir))
                return null;

            string normName = NormalizeForMatch(device.Name);
            string normRaw = NormalizeForMatch(device.RawProductName ?? string.Empty);

            string? bestPng = null;
            int bestScore = 0;

            foreach (string jsonPath in Directory.EnumerateFiles(AtkHubCacheDir, "*.json"))
            {
                string pngPath = Path.ChangeExtension(jsonPath, ".png");
                if (!File.Exists(pngPath))
                    continue;

                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
                    if (!doc.RootElement.TryGetProperty("name", out var nameProp))
                        continue;

                    string cachedName = nameProp.GetString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(cachedName))
                        continue;

                    string normCached = NormalizeForMatch(cachedName);
                    int score = 0;

                    if (normCached == normName || (!string.IsNullOrEmpty(normRaw) && normCached == normRaw))
                        score = 100;
                    else if (normName.Contains(normCached) || normCached.Contains(normName))
                        score = 80;
                    else if (!string.IsNullOrEmpty(normRaw) && (normRaw.Contains(normCached) || normCached.Contains(normRaw)))
                        score = 70;
                    else if (device.Kind == DeviceKind.Mouse && IsMouseName(cachedName))
                        score = 30;
                    else if (device.Kind == DeviceKind.Keyboard && IsKeyboardName(cachedName))
                        score = 30;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPng = pngPath;
                    }
                }
                catch { }
            }

            return bestScore >= 30 ? bestPng : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveOfficialCdnUrl(DeviceBatteryInfo device)
    {
        string hay = $"{device.Name} {device.RawProductName}".ToLowerInvariant();
        foreach (var (keyword, kind, url) in OfficialCatalog)
        {
            if (kind == device.Kind && hay.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return url;
        }

        // Generic brand fallback from official CDN
        return device.Kind == DeviceKind.Mouse
            ? "https://bpcdn.atkgear.com/device/ossAssets/f1/sky-f1-v2-white.webp"
            : "https://bpcdn.atkgear.com/device/ossAssets/v98pro-v2-skin/bc/v98pro-v2-bc.png";
    }

    private static bool IsMouseName(string name)
    {
        string s = name.ToLowerInvariant();
        return s.Contains("mouse") || s.Contains("r1") || s.Contains("f1") || s.Contains("x1") ||
               s.Contains("z1") || s.Contains("a9") || s.Contains("mad") || s.Contains("dragonfly") ||
               s.Contains("u2") || s.Contains("duckbill");
    }

    private static bool IsKeyboardName(string name)
    {
        string s = name.ToLowerInvariant();
        return s.Contains("keyboard") || s.Contains("v98") || s.Contains("s99") || s.Contains("v75") ||
               s.Contains("n75") || s.Contains("a98") || s.Contains("rs6") || s.Contains("rs7") ||
               s.Contains("68") || s.Contains("75") || s.Contains("87") || s.Contains("98") || s.Contains("108");
    }

    private static string NormalizeForMatch(string s)
    {
        return new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    private static ImageSource? TryLoadFileBitmap(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? LoadPackBitmap(string packUri)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(packUri, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
