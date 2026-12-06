namespace TaskbarBattery.Models;

public enum DeviceKind
{
    Mouse,
    Keyboard
}

public sealed class DeviceBatteryInfo
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string RawProductName { get; init; }
    public string? ModelKey { get; set; }
    public required DeviceKind Kind { get; init; }
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public byte? ChipCid { get; set; }
    public byte? ChipMid { get; set; }
    public int? BatteryLevel { get; set; }
    public bool IsCharging { get; set; }
    public bool IsSleeping { get; set; }
    public int? VoltageMv { get; set; }
    public DateTime LastUpdated { get; set; }

    public string TooltipText
    {
        get
        {
            var parts = new List<string> { Name };
            if (IsSleeping)
            {
                parts.Add("休眠 / 离线");
                if (BatteryLevel is int cached)
                    parts.Add($"上次 {cached}%");
            }
            else if (BatteryLevel is int lvl)
            {
                parts.Add($"{lvl}%");
                if (IsCharging)
                    parts.Add("充电中");
                if (VoltageMv is int mv and > 0)
                    parts.Add($"{mv / 1000.0:F2}V");
            }
            else
            {
                parts.Add("读取中...");
            }
            parts.Add("单击唤起 ATK HUB");
            return string.Join(" · ", parts);
        }
    }
}
