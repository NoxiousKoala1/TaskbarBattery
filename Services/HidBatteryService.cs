using System.Runtime.InteropServices;
using System.Text;
using TaskbarBattery.Models;

namespace TaskbarBattery.Services;

public sealed class HidBatteryService
{
    private readonly Dictionary<string, DeviceBatteryInfo> _cache = new();

    public IReadOnlyList<DeviceBatteryInfo> PollDevices()
    {
        var candidates = EnumerateTargetDevices();
        var results = new List<DeviceBatteryInfo>();
        var seenIds = new HashSet<string>();

        foreach (var dev in candidates)
        {
            if (!seenIds.Add(dev.Id))
                continue;

            _cache.TryGetValue(dev.Id, out var prev);

            var info = new DeviceBatteryInfo
            {
                Id = dev.Id,
                Name = prev?.Name ?? dev.Name,
                RawProductName = dev.Name,
                ModelKey = prev?.ModelKey,
                Kind = dev.Kind,
                VendorId = dev.VendorId,
                ProductId = dev.ProductId,
                ChipCid = prev?.ChipCid,
                ChipMid = prev?.ChipMid,
                BatteryLevel = prev?.BatteryLevel,
                IsCharging = prev?.IsCharging ?? false,
                VoltageMv = prev?.VoltageMv,
                LastUpdated = prev?.LastUpdated ?? DateTime.MinValue
            };

            if (dev.Kind == DeviceKind.Mouse)
            {
                QueryCompxMouse(dev, info);
                IdentifyMouseModel(info);
            }
            else
            {
                QueryRdrKeyboard(dev, info);
                IdentifyKeyboardModel(info);
            }

            _cache[dev.Id] = info;
            results.Add(info);
        }

        // Keep stable order: mice first, then keyboards
        results.Sort((a, b) =>
        {
            int cmp = a.Kind.CompareTo(b.Kind);
            return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
        });

        return results;
    }

    private static void QueryCompxMouse(HidCandidate dev, DeviceBatteryInfo info)
    {
        // Query device ID (OP 0x03) once to identify exact mouse model (CID/MID)
        if (info.ChipCid is null)
        {
            var idReq = new byte[dev.OutputLen];
            idReq[0] = 0x08;
            idReq[1] = 0x03;
            idReq[16] = 0x4A; // 0x4D - 0x03

            var idResp = ExchangeReport(dev.Path, idReq, dev.InputLen,
                r => r.Length >= 10 && r[0] == 0x08 && r[1] == 0x03,
                timeoutMs: 450);

            if (idResp is not null && idResp[5] == 0x01 && (idResp[6] != 0 || idResp[7] != 0))
            {
                info.ChipCid = idResp[6];
                info.ChipMid = idResp[7];
            }
        }

        var req = new byte[dev.OutputLen];
        req[0] = 0x08;
        req[1] = 0x04;
        req[16] = 0x49; // 0x4D - 0x04

        var resp = ExchangeReport(dev.Path, req, dev.InputLen,
            r => r.Length >= 10 && r[0] == 0x08 && r[1] == 0x04,
            timeoutMs: 700);

        if (resp is null)
        {
            info.IsSleeping = true;
            return;
        }

        int pct = resp[6];
        bool charging = resp[7] == 1;
        int voltage = (resp[8] << 8) | resp[9];

        if (pct == 0 && voltage == 0)
        {
            // Dongle responded with empty stats -> mouse is asleep / disconnected
            info.IsSleeping = true;
            return;
        }

        info.BatteryLevel = Math.Clamp(pct, 0, 100);
        info.IsCharging = charging;
        info.VoltageMv = voltage > 0 ? voltage : null;
        info.IsSleeping = false;
        info.LastUpdated = DateTime.Now;
    }

    private static void IdentifyMouseModel(DeviceBatteryInfo info)
    {
        string raw = info.RawProductName.ToLowerInvariant();

        // Check known ProductString patterns first (wired or specific dongles)
        if (raw.Contains("r1 pro max") || raw.Contains("r1-pro-max") || raw.Contains("r1promax"))
        {
            info.Name = "VXE R1 PRO MAX";
            info.ModelKey = "r1-pro-max";
            return;
        }
        if (raw.Contains("r1 pro") || raw.Contains("r1-pro") || raw.Contains("r1pro"))
        {
            info.Name = "VXE R1 PRO";
            info.ModelKey = "r1-pro";
            return;
        }
        if (raw.Contains("r1 se+") || raw.Contains("r1se+"))
        {
            info.Name = "VXE R1 SE+";
            info.ModelKey = "r1-se+";
            return;
        }
        if (raw.Contains("r1 se") || raw.Contains("r1se"))
        {
            info.Name = "VXE R1 SE";
            info.ModelKey = "r1-se";
            return;
        }
        if (raw.Contains("mad r"))
        {
            info.Name = "VXE MAD R";
            info.ModelKey = "mad-r";
            return;
        }
        if (raw.Contains("f1 moba"))
        {
            info.Name = "VGN Dragonfly F1 MOBA";
            info.ModelKey = "f1-moba";
            return;
        }
        if (raw.Contains("f1 pro max"))
        {
            info.Name = "VGN Dragonfly F1 Pro Max";
            info.ModelKey = "f1-pro-max";
            return;
        }
        if (raw.Contains("f1") && (raw.Contains("atk") || raw.Contains("sky") || raw.Contains("blazing")))
        {
            info.Name = "ATK Blazing Sky F1";
            info.ModelKey = "atk-f1";
            return;
        }
        if (raw.Contains("x1"))
        {
            info.Name = "ATK Blazing Sky X1";
            info.ModelKey = "atk-x1";
            return;
        }
        if (raw.Contains("z1"))
        {
            info.Name = "ATK Blazing Sky Z1";
            info.ModelKey = "atk-z1";
            return;
        }
        if (raw.Contains("a9"))
        {
            info.Name = "ATK Dragonfly A9";
            info.ModelKey = "atk-a9";
            return;
        }

        // Identify via Compx CID/MID returned by OP 0x03 (for shared 1K/4K/8K dongles like 3554:F58A)
        if (info.ChipCid == 0x01 && info.ChipMid is byte mid)
        {
            switch (mid)
            {
                case 0xC9:
                    info.Name = "VXE R1 PRO";
                    info.ModelKey = "r1-pro";
                    return;
                case 0xCA:
                    info.Name = "VXE R1 PRO MAX";
                    info.ModelKey = "r1-pro-max";
                    return;
                case 0xC8:
                    info.Name = "VXE R1";
                    info.ModelKey = "r1";
                    return;
            }
        }

        // Fallback via PID heuristics from ATK HUB
        switch (info.ProductId)
        {
            case 0xF58C:
                info.Name = "VXE R1 PRO";
                info.ModelKey = "r1-pro";
                return;
            case 0xF58F:
                info.Name = "VXE R1";
                info.ModelKey = "r1";
                return;
            case 0xF506:
                info.Name = "VGN Dragonfly F1";
                info.ModelKey = "f1-moba";
                return;
            default:
                info.ModelKey ??= $"mouse-{info.VendorId:x4}-{info.ProductId:x4}";
                return;
        }
    }

    private static void IdentifyKeyboardModel(DeviceBatteryInfo info)
    {
        string raw = info.RawProductName.ToLowerInvariant();
        if (raw.Contains("v98pro") && raw.Contains("v2"))
        {
            info.ModelKey = "v98pro-v2";
        }
        else if (raw.Contains("v98pro"))
        {
            info.ModelKey = "v98pro";
        }
        else if (raw.Contains("s99") && raw.Contains("pro"))
        {
            info.ModelKey = "s99-pro";
        }
        else if (raw.Contains("s99"))
        {
            info.ModelKey = "s99";
        }
        else if (raw.Contains("n75"))
        {
            info.ModelKey = "n75-pro";
        }
        else if (raw.Contains("v75x") && raw.Contains("ultra"))
        {
            info.ModelKey = "v75x-ultra";
        }
        else if (raw.Contains("v75x"))
        {
            info.ModelKey = "v75x";
        }
        else if (raw.Contains("v75") && raw.Contains("evo"))
        {
            info.ModelKey = "v75-evo";
        }
        else if (raw.Contains("v75"))
        {
            info.ModelKey = "v75-pro";
        }
        else if (raw.Contains("a98"))
        {
            info.ModelKey = "a98";
        }
        else
        {
            info.ModelKey ??= $"keyboard-{info.VendorId:x4}-{info.ProductId:x4}";
        }
    }

    private static void QueryRdrKeyboard(HidCandidate dev, DeviceBatteryInfo info)
    {
        var req = new byte[dev.OutputLen];
        req[0] = 0x04;
        req[1] = 0x00;
        req[2] = 0x00;
        req[3] = 0x1A;

        var resp = ExchangeReport(dev.Path, req, dev.InputLen,
            r => r.Length >= 10 && r[0] == 0x04 && r[3] == 0x1A,
            timeoutMs: 700);

        if (resp is null)
        {
            info.IsSleeping = true;
            return;
        }

        int pct = resp[8];
        bool charging = resp[9] == 1;

        if (pct <= 0 || pct > 100)
        {
            info.IsSleeping = true;
            return;
        }

        info.BatteryLevel = pct;
        info.IsCharging = charging;
        info.IsSleeping = false;
        info.LastUpdated = DateTime.Now;
    }

    private static List<HidCandidate> EnumerateTargetDevices()
    {
        var list = new List<HidCandidate>();
        HidD_GetHidGuid(out Guid hidGuid);

        IntPtr hDevInfo = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (hDevInfo == IntPtr.Zero || hDevInfo == INVALID_HANDLE_VALUE)
            return list;

        try
        {
            uint index = 0;
            while (true)
            {
                var ifaceData = new SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
                };

                if (!SetupDiEnumDeviceInterfaces(hDevInfo, IntPtr.Zero, ref hidGuid, index, ref ifaceData))
                    break;
                index++;

                SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifaceData, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                if (reqSize == 0)
                    continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    // cbSize for SP_DEVICE_INTERFACE_DETAIL_DATA_W is 8 on 64-bit, 6 on 32-bit
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(hDevInfo, ref ifaceData, detailBuf, reqSize, out _, IntPtr.Zero))
                        continue;

                    string path = Marshal.PtrToStringUni(detailBuf + 4) ?? string.Empty;
                    if (string.IsNullOrEmpty(path))
                        continue;

                    InspectDevicePath(path, list);
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(hDevInfo);
        }

        return list;
    }

    private static void InspectDevicePath(string path, List<HidCandidate> list)
    {
        IntPtr h = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == IntPtr.Zero || h == INVALID_HANDLE_VALUE)
            return;

        try
        {
            var attrs = new HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>() };
            if (!HidD_GetAttributes(h, ref attrs))
                return;

            // Quick VID filter: Compx/VXE/ATK (0x3554, 0x373B) or RDR/VGN (0x320F)
            bool isCompxVid = attrs.VendorID is 0x3554 or 0x373B;
            bool isRdrVid = attrs.VendorID is 0x320F;
            if (!isCompxVid && !isRdrVid)
                return;

            if (!HidD_GetPreparsedData(h, out IntPtr ppData))
                return;

            try
            {
                if (HidP_GetCaps(ppData, out HIDP_CAPS caps) != HIDP_STATUS_SUCCESS)
                    return;

                string product = GetHidString(h, HidD_GetProductString);
                if (string.IsNullOrWhiteSpace(product))
                    product = $"{attrs.VendorID:X4}:{attrs.ProductID:X4}";

                // Compx / VXE / ATK Wireless Mouse vendor channel
                if (isCompxVid && caps.UsagePage == 0xFF02 && caps.InputReportByteLength == 17 && caps.OutputReportByteLength == 17)
                {
                    list.Add(new HidCandidate(
                        Id: $"mouse:{attrs.VendorID:X4}:{attrs.ProductID:X4}",
                        Name: product.Trim(),
                        Kind: DeviceKind.Mouse,
                        VendorId: attrs.VendorID,
                        ProductId: attrs.ProductID,
                        Path: path,
                        InputLen: caps.InputReportByteLength,
                        OutputLen: caps.OutputReportByteLength));
                }
                // RDR / VGN Wireless Keyboard vendor channel
                else if (isRdrVid && caps.UsagePage == 0xFF1C && caps.InputReportByteLength == 64 && caps.OutputReportByteLength == 64)
                {
                    list.Add(new HidCandidate(
                        Id: $"keyboard:{attrs.VendorID:X4}:{attrs.ProductID:X4}",
                        Name: product.Trim(),
                        Kind: DeviceKind.Keyboard,
                        VendorId: attrs.VendorID,
                        ProductId: attrs.ProductID,
                        Path: path,
                        InputLen: caps.InputReportByteLength,
                        OutputLen: caps.OutputReportByteLength));
                }
            }
            finally
            {
                HidD_FreePreparsedData(ppData);
            }
        }
        finally
        {
            CloseHandle(h);
        }
    }

    private static string GetHidString(IntPtr handle, Func<IntPtr, byte[], uint, bool> getter)
    {
        var buf = new byte[512];
        if (!getter(handle, buf, (uint)buf.Length))
            return string.Empty;
        string s = Encoding.Unicode.GetString(buf);
        int nul = s.IndexOf('\0');
        return nul >= 0 ? s[..nul] : s;
    }

    private static byte[]? ExchangeReport(string path, byte[] outReport, int inLen, Func<byte[], bool> match, int timeoutMs)
    {
        IntPtr h = CreateFile(
            path,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (h == IntPtr.Zero || h == INVALID_HANDLE_VALUE)
            return null;

        try
        {
            HidD_FlushQueue(h);

            if (!WriteOverlapped(h, outReport, timeoutMs))
                return null;

            // Read up to 4 reports within the timeout budget in case an unrelated report arrives first
            var deadline = Environment.TickCount64 + timeoutMs;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int remaining = (int)(deadline - Environment.TickCount64);
                if (remaining <= 0)
                    break;

                var data = ReadOverlapped(h, inLen, remaining);
                if (data is null)
                    break;

                if (match(data))
                    return data;
            }
            return null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    private static bool WriteOverlapped(IntPtr handle, byte[] buffer, int timeoutMs)
    {
        IntPtr hEvent = CreateEvent(IntPtr.Zero, true, false, null);
        if (hEvent == IntPtr.Zero)
            return false;

        try
        {
            var ov = new NativeOverlapped { EventHandle = hEvent };
            bool ok = WriteFile(handle, buffer, (uint)buffer.Length, out uint written, ref ov);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                    return false;

                uint wait = WaitForSingleObject(hEvent, (uint)timeoutMs);
                if (wait != WAIT_OBJECT_0)
                {
                    CancelIo(handle);
                    return false;
                }
                if (!GetOverlappedResult(handle, ref ov, out written, false))
                    return false;
            }
            return written > 0;
        }
        finally
        {
            CloseHandle(hEvent);
        }
    }

    private static byte[]? ReadOverlapped(IntPtr handle, int length, int timeoutMs)
    {
        IntPtr hEvent = CreateEvent(IntPtr.Zero, true, false, null);
        if (hEvent == IntPtr.Zero)
            return null;

        try
        {
            var buf = new byte[length];
            var ov = new NativeOverlapped { EventHandle = hEvent };
            bool ok = ReadFile(handle, buf, (uint)length, out uint read, ref ov);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                    return null;

                uint wait = WaitForSingleObject(hEvent, (uint)timeoutMs);
                if (wait != WAIT_OBJECT_0)
                {
                    CancelIo(handle);
                    return null;
                }
                if (!GetOverlappedResult(handle, ref ov, out read, false))
                    return null;
            }
            return read > 0 ? buf[..(int)read] : null;
        }
        finally
        {
            CloseHandle(hEvent);
        }
    }

    private sealed record HidCandidate(
        string Id,
        string Name,
        DeviceKind Kind,
        ushort VendorId,
        ushort ProductId,
        string Path,
        int InputLen,
        int OutputLen);

    #region Win32 P/Invoke

    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);
    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x01;
    private const uint FILE_SHARE_WRITE = 0x02;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const int ERROR_IO_PENDING = 997;
    private const uint WAIT_OBJECT_0 = 0;
    private const int HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public uint Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll", SetLastError = true)]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(IntPtr hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(IntPtr hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetProductString(IntPtr hidDeviceObject, [Out] byte[] buffer, uint bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FlushQueue(IntPtr hidDeviceObject);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, ref NativeOverlapped lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr hFile, [Out] byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, ref NativeOverlapped lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(IntPtr hFile, ref NativeOverlapped lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIo(IntPtr hFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    #endregion
}
