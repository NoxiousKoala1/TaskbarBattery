using System.IO;
using System.Runtime.InteropServices;

namespace TaskbarBattery.Services;

public sealed class TrayMenuItem
{
    public bool IsSeparator { get; init; }
    public string Text { get; init; } = string.Empty;
    public bool Enabled { get; init; } = true;
    public bool IsChecked { get; init; }
    public Action? OnClick { get; init; }

    public static TrayMenuItem Separator() => new() { IsSeparator = true };

    public static TrayMenuItem Command(string text, Action? onClick = null, bool enabled = true, bool isChecked = false)
        => new()
        {
            Text = text,
            OnClick = onClick,
            Enabled = enabled,
            IsChecked = isChecked
        };
}

/// <summary>
/// Lightweight Win32 system tray icon and popup menu backed directly by Shell_NotifyIconW
/// and TrackPopupMenu, eliminating the System.Windows.Forms / System.Drawing dependency.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const uint TrayIconId = 1;
    private const int WmTrayIcon = 0x8000 + 0x101; // WM_APP + 0x101
    private const int WmNull = 0x0000;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;

    private const uint NiifInfo = 0x00000001;
    private const uint NiifWarning = 0x00000002;

    private const uint MfString = 0x00000000;
    private const uint MfGrayed = 0x00000001;
    private const uint MfChecked = 0x00000008;
    private const uint MfSeparator = 0x00000800;

    private const uint TpmRightButton = 0x0002;
    private const uint TpmNoNotify = 0x0080;
    private const uint TpmReturnCmd = 0x0100;

    private const int SmCxSmIcon = 49;
    private const uint LrDefaultColor = 0x0000;
    private const int IdiApplication = 32512;

    private readonly IntPtr _hwnd;
    private readonly uint _taskbarCreatedMsg;
    private readonly IntPtr _ownedIcon;
    private readonly IntPtr _icon;
    private string _tooltip = "TaskbarBattery";
    private bool _added;
    private bool _disposed;
    private bool _menuOpen;

    public event Action? LeftDoubleClick;
    public Func<IReadOnlyList<TrayMenuItem>>? MenuItemsProvider { get; set; }

    public TrayIconService(IntPtr hwnd, Stream? iconStream, string initialTooltip)
    {
        _hwnd = hwnd;
        _tooltip = Truncate(initialTooltip, 127);
        _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

        int iconSize = GetSystemMetrics(SmCxSmIcon);
        if (iconSize <= 0)
            iconSize = 16;

        _ownedIcon = iconStream is not null ? LoadIconFromIcoStream(iconStream, iconSize) : IntPtr.Zero;
        _icon = _ownedIcon != IntPtr.Zero ? _ownedIcon : LoadIconW(IntPtr.Zero, new IntPtr(IdiApplication));

        AddIcon();
    }

    public void SetTooltip(string text)
    {
        if (_disposed) return;
        _tooltip = Truncate(text, 127);
        if (!_added) return;

        var nid = CreateBaseNotifyIconData();
        nid.uFlags = NifTip;
        nid.szTip = _tooltip;
        Shell_NotifyIconW(NimModify, ref nid);
    }

    public void ShowBalloon(string title, string message, bool isWarning = false, int timeoutMs = 3000)
    {
        if (_disposed || !_added) return;

        var nid = CreateBaseNotifyIconData();
        nid.uFlags = NifInfo;
        nid.szInfoTitle = Truncate(title, 63);
        nid.szInfo = Truncate(message, 255);
        nid.dwInfoFlags = isWarning ? NiifWarning : NiifInfo;
        nid.uTimeoutOrVersion = (uint)Math.Max(1000, timeoutMs);
        Shell_NotifyIconW(NimModify, ref nid);
    }

    public bool ProcessMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if (_disposed) return false;

        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            _added = false;
            AddIcon();
            return false;
        }

        if (msg != WmTrayIcon)
            return false;

        int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
        if (mouseMsg == WmLButtonDblClk)
        {
            LeftDoubleClick?.Invoke();
            return true;
        }

        if (mouseMsg is WmRButtonUp or WmContextMenu)
        {
            var (x, y) = TaskbarLocator.GetCursorPhysicalPos();
            ShowContextMenu(x, y);
            return true;
        }

        return false;
    }

    public void ShowContextMenu(int screenX, int screenY)
    {
        if (_disposed || _menuOpen) return;
        var items = MenuItemsProvider?.Invoke();
        if (items is null || items.Count == 0) return;

        IntPtr hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return;

        _menuOpen = true;
        try
        {
            var actions = new Dictionary<uint, Action>();
            uint nextId = 1;

            foreach (var item in items)
            {
                if (item.IsSeparator)
                {
                    AppendMenuW(hMenu, MfSeparator, UIntPtr.Zero, null);
                    continue;
                }

                uint flags = MfString;
                if (!item.Enabled) flags |= MfGrayed;
                if (item.IsChecked) flags |= MfChecked;

                uint id = nextId++;
                if (item.OnClick is not null && item.Enabled)
                    actions[id] = item.OnClick;

                AppendMenuW(hMenu, flags, new UIntPtr(id), item.Text);
            }

            // Per Win32 docs (KB135788), foreground window + trailing WM_NULL ensure outside clicks dismiss the menu.
            SetForegroundWindow(_hwnd);
            uint selected = TrackPopupMenu(hMenu, TpmRightButton | TpmReturnCmd | TpmNoNotify, screenX, screenY, 0, _hwnd, IntPtr.Zero);
            PostMessageW(_hwnd, WmNull, IntPtr.Zero, IntPtr.Zero);

            if (selected != 0 && actions.TryGetValue(selected, out var callback))
                callback();
        }
        finally
        {
            DestroyMenu(hMenu);
            _menuOpen = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_added)
        {
            var nid = CreateBaseNotifyIconData();
            Shell_NotifyIconW(NimDelete, ref nid);
            _added = false;
        }

        if (_ownedIcon != IntPtr.Zero)
            DestroyIcon(_ownedIcon);
    }

    private void AddIcon()
    {
        var nid = CreateBaseNotifyIconData();
        nid.uFlags = NifMessage | NifIcon | NifTip;
        nid.uCallbackMessage = WmTrayIcon;
        nid.hIcon = _icon;
        nid.szTip = _tooltip;
        _added = Shell_NotifyIconW(NimAdd, ref nid);
    }

    private NOTIFYICONDATAW CreateBaseNotifyIconData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = TrayIconId,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    private static IntPtr LoadIconFromIcoStream(Stream stream, int targetSize)
    {
        try
        {
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            byte[] data = ms.ToArray();
            if (data.Length < 6) return IntPtr.Zero;

            ushort reserved = BitConverter.ToUInt16(data, 0);
            ushort type = BitConverter.ToUInt16(data, 2);
            ushort count = BitConverter.ToUInt16(data, 4);
            if (reserved != 0 || type != 1 || count == 0 || data.Length < 6 + count * 16)
                return IntPtr.Zero;

            int bestIndex = -1;
            int bestScore = int.MaxValue;
            int bestBits = -1;

            for (int i = 0; i < count; i++)
            {
                int entryOffset = 6 + i * 16;
                int width = data[entryOffset] == 0 ? 256 : data[entryOffset];
                int bits = BitConverter.ToUInt16(data, entryOffset + 6);
                uint bytesInRes = BitConverter.ToUInt32(data, entryOffset + 8);
                uint imageOffset = BitConverter.ToUInt32(data, entryOffset + 12);

                if (bytesInRes == 0 || imageOffset + bytesInRes > (ulong)data.Length)
                    continue;

                // Prefer exact match, then smallest icon larger than target, then largest smaller icon.
                int diff = width - targetSize;
                int score = diff == 0 ? 0 : (diff > 0 ? diff : 1000 - diff);
                if (score < bestScore || (score == bestScore && bits > bestBits))
                {
                    bestScore = score;
                    bestBits = bits;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0) return IntPtr.Zero;

            int bestEntry = 6 + bestIndex * 16;
            uint len = BitConverter.ToUInt32(data, bestEntry + 8);
            uint offset = BitConverter.ToUInt32(data, bestEntry + 12);

            byte[] frame = new byte[len];
            Buffer.BlockCopy(data, (int)offset, frame, 0, (int)len);

            return CreateIconFromResourceEx(frame, len, true, 0x00030000, targetSize, targetSize, LrDefaultColor);
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    #region Win32 P/Invoke

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconFromResourceEx(
        byte[] pbIconBits,
        uint cbIconBits,
        bool fIcon,
        uint dwVersion,
        int cxDesired,
        int cyDesired,
        uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    #endregion
}
