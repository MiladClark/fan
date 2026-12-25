using FanCore.Core.Models;
using FanCore.Core.Services;
using LibreHardwareMonitor.Hardware;

namespace FanCore.App.Services;

public sealed class LibreHardwareService : IHardwareMonitorService
{
    private readonly Computer _computer;
    private readonly Dictionary<string, IControl> _controls = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private DateTimeOffset _lastStorageUpdate = DateTimeOffset.MinValue;
    private double? _cachedNvmeTempC;
    private bool _disposed;

    public bool IsSimulated => false;
    public string StatusMessage { get; private set; } = "LIVE HARDWARE";

    public LibreHardwareService()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = false,
            IsStorageEnabled = true
        };

        _computer.Open();
        UpdateHardware(_computer, includeStorage: true);
        _lastStorageUpdate = DateTimeOffset.Now;

        var anyCpuTemp = _computer.Hardware
            .Where(h => h.HardwareType == HardwareType.Cpu)
            .SelectMany(h => h.Sensors)
            .Any(s => s.SensorType == SensorType.Temperature && s.Value.HasValue);

        if (!anyCpuTemp)
        {
            StatusMessage = "LIVE (CPU sensor needs Admin + PawnIO driver)";
        }
    }

    public HardwareSnapshot ReadSnapshot()
    {
        lock (_sync)
        {
            var now = DateTimeOffset.Now;
            var snap = new HardwareSnapshot
            {
                Timestamp = now,
                IsSimulated = false,
                StatusNote = StatusMessage
            };

            if (_disposed) return snap;

            bool pollStorage = (now - _lastStorageUpdate).TotalSeconds >= 30.0;
            UpdateHardware(_computer, pollStorage);
            if (pollStorage)
            {
                _lastStorageUpdate = now;
                _cachedNvmeTempC = null;
            }

            _controls.Clear();

            var gpuFans = new List<FanChannelState>(3);
            var cpuFans = new List<FanChannelState>(2);
            var caseFans = new List<FanChannelState>(6);

            foreach (var hw in _computer.Hardware)
            {
                switch (hw.HardwareType)
                {
                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                    case HardwareType.GpuIntel:
                        if (!snap.Gpu.IsAvailable)
                            ReadGpu(hw, snap.Gpu, gpuFans);
                        break;

                    case HardwareType.Cpu:
                        if (!snap.Cpu.IsAvailable)
                            ReadCpu(hw, snap.Cpu);
                        break;

                    case HardwareType.Memory:
                        // IMPORTANT: LHM 0.9.6 exposes both Virtual Memory and physical Total Memory.
                        if (!hw.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
                            ReadRam(hw, snap.Ram);
                        break;

                    case HardwareType.Motherboard:
                        ReadMotherboard(hw, snap.Motherboard, cpuFans, caseFans);
                        break;

                    case HardwareType.Storage:
                        if (pollStorage || !_cachedNvmeTempC.HasValue)
                        {
                            ReadStorageTemp(hw, snap.Motherboard);
                            if (snap.Motherboard.NvmeTempC.HasValue)
                                _cachedNvmeTempC = snap.Motherboard.NvmeTempC;
                        }
                        else
                        {
                            snap.Motherboard.NvmeTempC = _cachedNvmeTempC;
                        }
                        break;
                }
            }

            // Ensure consistent ordering: GPU 1/2/3, CPU, Case/Pump fans
            snap.Fans.AddRange(gpuFans.OrderBy(f => f.Index));
            snap.Fans.AddRange(cpuFans.OrderBy(f => f.Index));
            snap.Fans.AddRange(caseFans.OrderBy(f => f.Index));

            return snap;
        }
    }

    public bool TrySetFanSpeed(string fanId, double percent)
    {
        lock (_sync)
        {
            if (_disposed || !_controls.TryGetValue(fanId, out var control))
                return false;

            try
            {
                control.SetSoftware((float)Math.Clamp(percent, 0, 100));
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool TryRestoreFanDefault(string fanId)
    {
        lock (_sync)
        {
            if (_disposed || !_controls.TryGetValue(fanId, out var control))
                return false;

            try
            {
                control.SetDefault();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public void RestoreAllToDefault()
    {
        lock (_sync)
        {
            foreach (var control in _controls.Values)
            {
                try
                {
                    control.SetDefault();
                }
                catch
                {
                    // Best-effort safe hardware restore on shutdown.
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            RestoreAllToDefault();
            _disposed = true;
            try
            {
                _computer.Close();
            }
            catch
            {
                // Ignore close errors during teardown.
            }
        }
    }

    private void ReadGpu(IHardware hw, GpuSnapshot gpu, List<FanChannelState> gpuFans)
    {
        gpu.Name = hw.Name;
        gpu.IsAvailable = true;

        gpu.TemperatureC = PickSensor(hw.Sensors, SensorType.Temperature, "GPU Core")
                           ?? hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature)?.Value;
        gpu.HotSpotC = PickSensor(hw.Sensors, SensorType.Temperature, "Hot Spot");
        gpu.LoadPercent = PickSensor(hw.Sensors, SensorType.Load, "GPU Core");
        gpu.CoreClockMHz = PickSensor(hw.Sensors, SensorType.Clock, "GPU Core");
        gpu.MemoryClockMHz = PickSensor(hw.Sensors, SensorType.Clock, "GPU Memory");
        gpu.PowerWatts = PickSensor(hw.Sensors, SensorType.Power, "GPU Package")
                         ?? hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power)?.Value;

        var volt = PickSensor(hw.Sensors, SensorType.Voltage, "GPU Core")
                   ?? hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Voltage)?.Value;
        gpu.VoltageMv = volt.HasValue ? Math.Round(volt.Value * 1000.0, 0) : null;

        var vramUsedMb = PickSensor(hw.Sensors, SensorType.SmallData, "GPU Memory Used");
        var vramTotalMb = PickSensor(hw.Sensors, SensorType.SmallData, "GPU Memory Total");
        gpu.VramUsedGb = vramUsedMb.HasValue ? Math.Round(vramUsedMb.Value / 1024.0, 2) : null;
        gpu.VramTotalGb = vramTotalMb.HasValue ? Math.Round(vramTotalMb.Value / 1024.0, 2) : null;

        // Gather fan RPM sensors and control percentage sensors (match by Index first, then fallback by position)
        var rpmSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Fan)
            .OrderBy(s => s.Index)
            .ToList();
        var ctrlByIndex = hw.Sensors
            .Where(s => s.SensorType == SensorType.Control)
            .GroupBy(s => s.Index)
            .ToDictionary(g => g.Key, g => g.First());
        var ctrlSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Control)
            .OrderBy(s => s.Index)
            .ToList();

        var count = Math.Max(rpmSensors.Count, ctrlSensors.Count);
        for (int i = 0; i < count; i++)
        {
            var rpm = i < rpmSensors.Count ? rpmSensors[i] : null;
            ISensor? ctrl = null;
            if (rpm is not null)
                ctrlByIndex.TryGetValue(rpm.Index, out ctrl);
            if (ctrl is null && i < ctrlSensors.Count)
                ctrl = ctrlSensors[i];

            var fanId = $"gpu-fan-{i + 1}";

            if (ctrl?.Control is not null)
                _controls[fanId] = ctrl.Control;

            gpuFans.Add(new FanChannelState
            {
                Id = fanId,
                Name = rpm?.Name ?? ctrl?.Name ?? $"GPU Fan {i + 1}",
                ShortLabel = $"GPU {i + 1}",
                Category = FanCategory.Gpu,
                Index = i + 1,
                IsAvailable = (rpm?.Value.HasValue ?? false) || (ctrl?.Value.HasValue ?? false) || (ctrl?.Control is not null),
                IsControllable = ctrl?.Control is not null,
                Rpm = rpm?.Value,
                Percent = ctrl?.Value
            });
        }
    }

    private static void ReadCpu(IHardware hw, CpuSnapshot cpu)
    {
        cpu.Name = hw.Name;
        cpu.IsAvailable = true;

        cpu.TemperatureC =
            PickSensor(hw.Sensors, SensorType.Temperature, "Package")
            ?? PickSensor(hw.Sensors, SensorType.Temperature, "Tctl/Tdie")
            ?? PickSensor(hw.Sensors, SensorType.Temperature, "Core Average")
            ?? PickSensor(hw.Sensors, SensorType.Temperature, "Core Max")
            ?? hw.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue)
                         .Select(s => (double?)s.Value)
                         .Max();

        cpu.LoadPercent = PickSensor(hw.Sensors, SensorType.Load, "CPU Total");

        var coreClocks = hw.Sensors
            .Where(s => s.SensorType == SensorType.Clock && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) && s.Value is > 0)
            .Select(s => s.Value!.Value)
            .ToList();
        cpu.ClockGHz = coreClocks.Count > 0 ? Math.Round(coreClocks.Average() / 1000.0, 2) : null;

        cpu.PowerWatts = PickSensor(hw.Sensors, SensorType.Power, "Package")
                         ?? PickSensor(hw.Sensors, SensorType.Power, "CPU Package")
                         ?? hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Value.HasValue)?.Value;

        cpu.VoltageV = PickSensor(hw.Sensors, SensorType.Voltage, "Core")
                       ?? PickSensor(hw.Sensors, SensorType.Voltage, "CPU Core");
    }

    private static void ReadRam(IHardware hw, RamSnapshot ram)
    {
        ram.IsAvailable = true;
        var used = PickSensor(hw.Sensors, SensorType.Data, "Memory Used");
        var avail = PickSensor(hw.Sensors, SensorType.Data, "Memory Available");
        var load = PickSensor(hw.Sensors, SensorType.Load, "Memory");

        ram.UsedGb = used.HasValue ? Math.Round(used.Value, 1) : null;
        ram.AvailableGb = avail.HasValue ? Math.Round(avail.Value, 1) : null;
        ram.TotalGb = used.HasValue && avail.HasValue ? Math.Round(used.Value + avail.Value, 0) : null;
        ram.LoadPercent = load.HasValue
            ? Math.Round(load.Value, 0)
            : (ram.UsedGb.HasValue && ram.TotalGb is > 0 ? Math.Round((ram.UsedGb.Value / ram.TotalGb.Value) * 100.0, 0) : null);

        var speed = hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Clock && s.Value.HasValue)?.Value;
        ram.SpeedMHz = speed.HasValue ? Math.Round(speed.Value, 0) : null;
    }

    private void ReadMotherboard(
        IHardware hw,
        MotherboardSnapshot mobo,
        List<FanChannelState> cpuFans,
        List<FanChannelState> caseFans)
    {
        mobo.Name = hw.Name;
        mobo.IsAvailable = true;

        foreach (var sub in hw.SubHardware)
        {
            mobo.SystemTempC ??= PickSensor(sub.Sensors, SensorType.Temperature, "System")
                                 ?? PickSensor(sub.Sensors, SensorType.Temperature, "Temperature #1")
                                 ?? sub.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 120)?.Value;
            mobo.VrmTempC ??= PickSensor(sub.Sensors, SensorType.Temperature, "VRM");
            mobo.ChipsetTempC ??= PickSensor(sub.Sensors, SensorType.Temperature, "Chipset");

            var rpmSensors = sub.Sensors
                .Where(s => s.SensorType == SensorType.Fan)
                .OrderBy(s => s.Index)
                .ToList();
            var ctrlByIndex = sub.Sensors
                .Where(s => s.SensorType == SensorType.Control)
                .GroupBy(s => s.Index)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var rpm in rpmSensors)
            {
                ctrlByIndex.TryGetValue(rpm.Index, out var ctrl);

                // Ignore completely disconnected motherboard fan headers reporting 0 RPM and no control interface
                var hasSignal = (rpm.Value is > 0) || (ctrl?.Control is not null);
                if (!hasSignal && rpm.Value is null) continue;

                var category = ClassifyFan(rpm.Name);
                var safeId = $"mb-{sub.Identifier}-{rpm.Index}".Replace('/', '_');

                if (ctrl?.Control is not null)
                    _controls[safeId] = ctrl.Control;

                var state = new FanChannelState
                {
                    Id = safeId,
                    Name = rpm.Name,
                    ShortLabel = category switch
                    {
                        FanCategory.Cpu => "CPU",
                        FanCategory.Pump => "PUMP",
                        _ => $"SYS {rpm.Index}"
                    },
                    Category = category,
                    Index = rpm.Index,
                    IsAvailable = (rpm.Value.HasValue && rpm.Value.Value > 0) || (ctrl?.Control is not null),
                    IsControllable = ctrl?.Control is not null,
                    Rpm = rpm.Value,
                    Percent = ctrl?.Value
                };

                if (category is FanCategory.Cpu or FanCategory.Pump)
                    cpuFans.Add(state);
                else
                    caseFans.Add(state);
            }
        }
    }

    private static void ReadStorageTemp(IHardware hw, MotherboardSnapshot mobo)
    {
        if (mobo.NvmeTempC.HasValue) return;
        var temp = hw.Sensors
            .FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 110)?.Value;
        if (temp.HasValue)
            mobo.NvmeTempC = Math.Round(temp.Value, 0);
    }

    private static FanCategory ClassifyFan(string name)
    {
        if (name.Contains("PUMP", StringComparison.OrdinalIgnoreCase) || name.Contains("AIO", StringComparison.OrdinalIgnoreCase))
            return FanCategory.Pump;
        if (name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
            return FanCategory.Cpu;
        return FanCategory.Case;
    }

    private static double? PickSensor(IEnumerable<ISensor> sensors, SensorType type, string nameContains)
    {
        var match = sensors.FirstOrDefault(s =>
            s.SensorType == type &&
            s.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase) &&
            s.Value.HasValue);
        return match?.Value;
    }

    private static void UpdateHardware(Computer computer, bool includeStorage)
    {
        foreach (var hw in computer.Hardware)
        {
            if (hw.HardwareType == HardwareType.Storage && !includeStorage)
                continue;

            hw.Update();
            foreach (var sub in hw.SubHardware)
                sub.Update();
        }
    }
}
