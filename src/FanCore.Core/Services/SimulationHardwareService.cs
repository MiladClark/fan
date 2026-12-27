using FanCore.Core.Models;

namespace FanCore.Core.Services;

/// <summary>
/// Safe fallback simulator used when hardware sensors require elevation or on non-Windows environments.
/// Always clearly flagged via IsSimulated = true.
/// </summary>
public sealed class SimulationHardwareService : IHardwareMonitorService
{
    private readonly Dictionary<string, double?> _softwareTargets = new(StringComparer.OrdinalIgnoreCase);
    private double _tick;

    public bool IsSimulated => true;
    public string StatusMessage { get; }

    public SimulationHardwareService(string? statusMessage = null)
    {
        StatusMessage = statusMessage ?? "DEMO MODE — Run as Administrator on Windows for real hardware control";
    }

    public HardwareSnapshot ReadSnapshot()
    {
        _tick += 0.35;
        var wave = Math.Sin(_tick);
        var slowWave = Math.Sin(_tick * 0.35);

        var gpuTemp = Math.Round(41 + slowWave * 8 + wave * 1.5, 0);
        var cpuTemp = Math.Round(46 + slowWave * 9 + wave * 2.0, 0);

        double fan1Pct = _softwareTargets.GetValueOrDefault("sim-gpu-1") ?? Math.Clamp((gpuTemp - 28) * 1.6, 30, 85);
        double fan2Pct = _softwareTargets.GetValueOrDefault("sim-gpu-2") ?? Math.Clamp((gpuTemp - 27) * 1.62, 31, 86);
        double cpuFanPct = _softwareTargets.GetValueOrDefault("sim-cpu-1") ?? Math.Clamp((cpuTemp - 25) * 1.4, 30, 90);
        double sys1Pct = _softwareTargets.GetValueOrDefault("sim-sys-1") ?? 42;
        double sys2Pct = _softwareTargets.GetValueOrDefault("sim-sys-2") ?? 38;

        return new HardwareSnapshot
        {
            Timestamp = DateTimeOffset.Now,
            IsSimulated = true,
            StatusNote = StatusMessage,
            Gpu = new GpuSnapshot
            {
                Name = "RTX 4070 (DEMO)",
                IsAvailable = true,
                TemperatureC = gpuTemp,
                HotSpotC = gpuTemp + 11,
                LoadPercent = Math.Round(24 + (slowWave + 1) * 18, 0),
                CoreClockMHz = Math.Round(1020 + (slowWave + 1) * 580, 0),
                MemoryClockMHz = Math.Round(5001.0 + (slowWave > 0.2 ? 5499.0 : -4191.0), 0),
                VoltageMv = Math.Round(910 + (slowWave + 1) * 75, 0),
                PowerWatts = Math.Round(68 + (slowWave + 1) * 52, 0),
                VramUsedGb = Math.Round(3.4 + (slowWave + 1) * 1.6, 1),
                VramTotalGb = 12.0
            },
            Cpu = new CpuSnapshot
            {
                Name = "Desktop CPU (DEMO)",
                IsAvailable = true,
                TemperatureC = cpuTemp,
                LoadPercent = Math.Round(18 + (slowWave + 1) * 20, 0),
                ClockGHz = Math.Round(3.6 + (slowWave + 1) * 0.65, 2),
                PowerWatts = Math.Round(42 + (slowWave + 1) * 26, 0),
                VoltageV = Math.Round(1.12 + wave * 0.04, 3)
            },
            Ram = new RamSnapshot
            {
                IsAvailable = true,
                UsedGb = Math.Round(11.6 + slowWave * 1.8, 1),
                AvailableGb = Math.Round(20.4 - slowWave * 1.8, 1),
                TotalGb = 32.0,
                LoadPercent = Math.Round(((11.6 + slowWave * 1.8) / 32.0) * 100.0, 0),
                SpeedMHz = 5600
            },
            Motherboard = new MotherboardSnapshot
            {
                Name = "ATX Motherboard (DEMO)",
                IsAvailable = true,
                SystemTempC = Math.Round(34 + slowWave * 2, 0),
                VrmTempC = Math.Round(43 + slowWave * 4, 0),
                ChipsetTempC = Math.Round(48 + slowWave * 3, 0),
                NvmeTempC = Math.Round(39 + slowWave * 2, 0),
                StorageTemps =
                [
                    new TempReading { Label = "NVMe 1", ValueC = Math.Round(39 + slowWave * 2, 0) }
                ],
                ExtraTemperatures =
                [
                    new TempReading { Label = "MOS", ValueC = Math.Round(45 + slowWave * 3, 0) }
                ]
            },
            Fans =
            [
                new FanChannelState
                {
                    Id = "sim-gpu-1",
                    Name = "GPU Fan 1",
                    ShortLabel = "GPU 1",
                    Category = FanCategory.Gpu,
                    Index = 1,
                    IsAvailable = true,
                    IsControllable = true,
                    HasRpmSensor = true,
                    HasControlInterface = true,
                    Percent = Math.Round(fan1Pct, 0),
                    Rpm = Math.Round(fan1Pct * 32.0, 0)
                },
                new FanChannelState
                {
                    Id = "sim-gpu-2",
                    Name = "GPU Fan 2",
                    ShortLabel = "GPU 2",
                    Category = FanCategory.Gpu,
                    Index = 2,
                    IsAvailable = true,
                    IsControllable = true,
                    HasRpmSensor = true,
                    HasControlInterface = true,
                    Percent = Math.Round(fan2Pct, 0),
                    Rpm = Math.Round(fan2Pct * 32.2, 0)
                },
                new FanChannelState
                {
                    Id = "sim-gpu-3",
                    Name = "GPU Fan 3",
                    ShortLabel = "GPU 3",
                    Category = FanCategory.Gpu,
                    Index = 3,
                    IsAvailable = false,
                    IsControllable = false,
                    HasRpmSensor = false,
                    HasControlInterface = false,
                    Percent = null,
                    Rpm = null
                },
                new FanChannelState
                {
                    Id = "sim-cpu-1",
                    Name = "CPU Fan",
                    ShortLabel = "CPU",
                    Category = FanCategory.Cpu,
                    Index = 1,
                    IsAvailable = true,
                    IsControllable = true,
                    HasRpmSensor = true,
                    HasControlInterface = true,
                    Percent = Math.Round(cpuFanPct, 0),
                    Rpm = Math.Round(cpuFanPct * 19.5, 0)
                },
                new FanChannelState
                {
                    Id = "sim-sys-1",
                    Name = "Case Front",
                    ShortLabel = "SYS 1",
                    Category = FanCategory.Case,
                    Index = 1,
                    IsAvailable = true,
                    IsControllable = true,
                    HasRpmSensor = true,
                    HasControlInterface = true,
                    Percent = Math.Round(sys1Pct, 0),
                    Rpm = Math.Round(sys1Pct * 17.5, 0)
                },
                new FanChannelState
                {
                    Id = "sim-sys-2",
                    Name = "Case Rear",
                    ShortLabel = "SYS 2",
                    Category = FanCategory.Case,
                    Index = 2,
                    IsAvailable = true,
                    IsControllable = true,
                    HasRpmSensor = true,
                    HasControlInterface = true,
                    Percent = Math.Round(sys2Pct, 0),
                    Rpm = Math.Round(sys2Pct * 17.0, 0)
                },
                new FanChannelState
                {
                    Id = "sim-sys-3",
                    Name = "Case Empty Header",
                    ShortLabel = "SYS 3",
                    Category = FanCategory.Case,
                    Index = 3,
                    IsAvailable = true,
                    IsControllable = true,
                    HasRpmSensor = true,
                    HasControlInterface = true,
                    Percent = 45,
                    Rpm = 0
                }
            ]
        };
    }

    public bool TrySetFanSpeed(string fanId, double percent)
    {
        if (fanId.Equals("sim-gpu-3", StringComparison.OrdinalIgnoreCase))
            return false;

        _softwareTargets[fanId] = Math.Clamp(percent, 0, 100);
        return true;
    }

    public bool TryRestoreFanDefault(string fanId)
    {
        _softwareTargets.Remove(fanId);
        return true;
    }

    public void RestoreAllToDefault()
    {
        _softwareTargets.Clear();
    }

    public void Dispose()
    {
        RestoreAllToDefault();
    }
}
