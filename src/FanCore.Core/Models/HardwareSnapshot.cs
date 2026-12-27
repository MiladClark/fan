namespace FanCore.Core.Models;

public sealed class GpuSnapshot
{
    public string Name { get; set; } = "GPU";
    public bool IsAvailable { get; set; }
    public double? TemperatureC { get; set; }
    public double? HotSpotC { get; set; }
    public double? LoadPercent { get; set; }
    public double? CoreClockMHz { get; set; }
    public double? MemoryClockMHz { get; set; }
    public double? VoltageMv { get; set; }
    public double? PowerWatts { get; set; }
    public double? VramUsedGb { get; set; }
    public double? VramTotalGb { get; set; }
    public double? VramPercent =>
        VramUsedGb.HasValue && VramTotalGb is > 0
            ? Math.Clamp((VramUsedGb.Value / VramTotalGb.Value) * 100.0, 0, 100)
            : null;
}

public sealed class CpuSnapshot
{
    public string Name { get; set; } = "CPU";
    public bool IsAvailable { get; set; }
    public double? TemperatureC { get; set; }
    public double? LoadPercent { get; set; }
    public double? ClockGHz { get; set; }
    public double? PowerWatts { get; set; }
    public double? VoltageV { get; set; }
}

public sealed class RamSnapshot
{
    public bool IsAvailable { get; set; }
    public double? UsedGb { get; set; }
    public double? AvailableGb { get; set; }
    public double? TotalGb { get; set; }
    public double? LoadPercent { get; set; }
    public double? SpeedMHz { get; set; }
}

public sealed class TempReading
{
    public string Label { get; set; } = string.Empty;
    public double? ValueC { get; set; }
}

public sealed class MotherboardSnapshot
{
    public string Name { get; set; } = "Motherboard";
    public bool IsAvailable { get; set; }
    public double? SystemTempC { get; set; }
    public double? VrmTempC { get; set; }
    public double? ChipsetTempC { get; set; }
    public double? NvmeTempC { get; set; }
    public List<TempReading> StorageTemps { get; set; } = new();
    public List<TempReading> ExtraTemperatures { get; set; } = new();
}

public sealed class FanChannelState
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ShortLabel { get; set; } = string.Empty;
    public FanCategory Category { get; set; }
    public int Index { get; set; }
    public bool IsAvailable { get; set; }
    public bool IsControllable { get; set; }
    public bool HasRpmSensor { get; set; }
    public bool HasControlInterface { get; set; }
    public double? Rpm { get; set; }
    public double? Percent { get; set; }
}

public sealed class HardwareSnapshot
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public bool IsSimulated { get; set; }
    public string StatusNote { get; set; } = string.Empty;
    public GpuSnapshot Gpu { get; set; } = new();
    public CpuSnapshot Cpu { get; set; } = new();
    public RamSnapshot Ram { get; set; } = new();
    public MotherboardSnapshot Motherboard { get; set; } = new();
    public List<FanChannelState> Fans { get; set; } = new();
}
