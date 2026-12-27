using FanCore.Core.Models;
using FanCore.Core.Services;
using LibreHardwareMonitor.Hardware;

namespace FanCore.App.Services;

public sealed class LibreHardwareService : IHardwareMonitorService
{
    private readonly Computer _computer;
    private Dictionary<string, IControl> _controls = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private DateTimeOffset _lastStorageUpdate = DateTimeOffset.MinValue;
    private readonly List<TempReading> _cachedStorageTemps = new();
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
        RefreshStatusMessage();
    }

    private void RefreshStatusMessage()
    {
        var anyCpuTemp = _computer.Hardware
            .Where(h => h.HardwareType == HardwareType.Cpu)
            .SelectMany(h => h.Sensors)
            .Any(s => s.SensorType == SensorType.Temperature && s.Value.HasValue);

        StatusMessage = anyCpuTemp
            ? "LIVE HARDWARE"
            : "LIVE (CPU sensor needs Admin + PawnIO driver)";

        if (!anyCpuTemp)
            AppLogger.Warn(StatusMessage);
    }

    public void Rescan()
    {
        lock (_sync)
        {
            if (_disposed) return;
            try
            {
                _computer.Close();
                _computer.Open();
                _lastStorageUpdate = DateTimeOffset.MinValue;
                _cachedStorageTemps.Clear();
                _cachedNvmeTempC = null;
                UpdateHardware(_computer, includeStorage: true);
                _lastStorageUpdate = DateTimeOffset.Now;
                RefreshStatusMessage();
                AppLogger.Info("Hardware rescan completed.");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Hardware rescan failed", ex);
            }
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
            try
            {
                UpdateHardware(_computer, pollStorage);
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"Hardware update error: {ex.Message}");
            }

            if (pollStorage)
            {
                _lastStorageUpdate = now;
                _cachedStorageTemps.Clear();
                _cachedNvmeTempC = null;
            }

            // Build into a new dictionary and swap atomically so transient errors never wipe _controls.
            var nextControls = new Dictionary<string, IControl>(StringComparer.OrdinalIgnoreCase);

            var gpuFans = new List<FanChannelState>(6);
            var cpuFans = new List<FanChannelState>(2);
            var caseFans = new List<FanChannelState>(8);
            int gpuIndex = 0;

            foreach (var hw in _computer.Hardware)
            {
                switch (hw.HardwareType)
                {
                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                    case HardwareType.GpuIntel:
                        gpuIndex++;
                        if (!snap.Gpu.IsAvailable)
                            ReadGpu(hw, snap.Gpu, gpuFans, nextControls, gpuIndex);
                        else
                            ReadAdditionalGpuFans(hw, gpuFans, nextControls, gpuIndex);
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
                        ReadMotherboard(hw, snap.Motherboard, cpuFans, caseFans, nextControls);
                        break;

                    case HardwareType.Storage:
                        if (pollStorage || _cachedStorageTemps.Count == 0)
                            ReadStorageTemp(hw, _cachedStorageTemps);
                        break;
                }
            }

            if (_cachedStorageTemps.Count > 0)
            {
                snap.Motherboard.StorageTemps = _cachedStorageTemps
                    .Select(t => new TempReading { Label = t.Label, ValueC = t.ValueC })
                    .ToList();
                _cachedNvmeTempC = _cachedStorageTemps
                    .Where(t => t.ValueC.HasValue)
                    .Select(t => t.ValueC)
                    .Max();
            }
            snap.Motherboard.NvmeTempC = _cachedNvmeTempC;

            if (nextControls.Count > 0 || _controls.Count == 0)
                _controls = nextControls;

            // Consistent ordering: GPU fans, CPU/Pump fans, Case fans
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
            catch (Exception ex)
            {
                AppLogger.Warn($"TrySetFanSpeed({fanId}, {percent:0}) failed: {ex.Message}");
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
            catch (Exception ex)
            {
                AppLogger.Warn($"TryRestoreFanDefault({fanId}) failed: {ex.Message}");
                return false;
            }
        }
    }

    public void RestoreAllToDefault()
    {
        lock (_sync)
        {
            foreach (var (id, control) in _controls)
            {
                try
                {
                    control.SetDefault();
                }
                catch (Exception ex)
                {
                    AppLogger.Warn($"RestoreAllToDefault({id}) failed: {ex.Message}");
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
            catch (Exception ex)
            {
                AppLogger.Warn($"Computer close failed: {ex.Message}");
            }
        }
    }

    private static void ReadGpu(
        IHardware hw,
        GpuSnapshot gpu,
        List<FanChannelState> gpuFans,
        Dictionary<string, IControl> controls,
        int gpuNumber)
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

        ReadAdditionalGpuFans(hw, gpuFans, controls, gpuNumber);
    }

    private static void ReadAdditionalGpuFans(
        IHardware hw,
        List<FanChannelState> gpuFans,
        Dictionary<string, IControl> controls,
        int gpuNumber)
    {
        var rpmSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Fan)
            .OrderBy(s => s.Index)
            .ToList();
        var ctrlSensors = hw.Sensors
            .Where(s => s.SensorType == SensorType.Control)
            .OrderBy(s => s.Index)
            .ToList();
        var ctrlByIndex = ctrlSensors
            .GroupBy(s => s.Index)
            .ToDictionary(g => g.Key, g => g.First());

        var usedControls = new HashSet<ISensor>();
        var count = Math.Max(rpmSensors.Count, ctrlSensors.Count);

        for (int i = 0; i < count; i++)
        {
            var rpm = i < rpmSensors.Count ? rpmSensors[i] : null;
            ISensor? ctrl = null;
            if (rpm is not null && ctrlByIndex.TryGetValue(rpm.Index, out var byIdx) && !usedControls.Contains(byIdx))
                ctrl = byIdx;
            if (ctrl is null && i < ctrlSensors.Count && !usedControls.Contains(ctrlSensors[i]))
                ctrl = ctrlSensors[i];
            if (ctrl is not null)
                usedControls.Add(ctrl);

            var fanId = gpuNumber == 1 ? $"gpu-fan-{i + 1}" : $"gpu{gpuNumber}-fan-{i + 1}";
            var shortLabel = gpuNumber == 1 ? $"GPU {i + 1}" : $"G{gpuNumber} F{i + 1}";
            var hasCtrl = ctrl?.Control is not null;
            var hasRpm = rpm is not null;

            if (hasCtrl)
                controls[fanId] = ctrl!.Control!;

            gpuFans.Add(new FanChannelState
            {
                Id = fanId,
                Name = rpm?.Name ?? ctrl?.Name ?? $"GPU Fan {i + 1}",
                ShortLabel = shortLabel,
                Category = FanCategory.Gpu,
                Index = gpuFans.Count + 1,
                IsAvailable = (rpm?.Value.HasValue ?? false) || (ctrl?.Value.HasValue ?? false) || hasCtrl,
                IsControllable = hasCtrl,
                HasRpmSensor = hasRpm,
                HasControlInterface = hasCtrl,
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

    private static void ReadMotherboard(
        IHardware hw,
        MotherboardSnapshot mobo,
        List<FanChannelState> cpuFans,
        List<FanChannelState> caseFans,
        Dictionary<string, IControl> controls)
    {
        mobo.Name = hw.Name;
        mobo.IsAvailable = true;

        var usedExtraNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sub in hw.SubHardware)
        {
            mobo.SystemTempC ??= PickSensor(sub.Sensors, SensorType.Temperature, "System")
                                 ?? PickSensor(sub.Sensors, SensorType.Temperature, "Temperature #1")
                                 ?? sub.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 120)?.Value;
            mobo.VrmTempC ??= PickSensor(sub.Sensors, SensorType.Temperature, "VRM")
                              ?? PickSensor(sub.Sensors, SensorType.Temperature, "MOS");
            mobo.ChipsetTempC ??= PickSensor(sub.Sensors, SensorType.Temperature, "Chipset")
                                  ?? PickSensor(sub.Sensors, SensorType.Temperature, "PCH");

            // Populate extra valid temperatures (up to 4 extra) for visibility.
            foreach (var tempSensor in sub.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value is > 5 and < 115))
            {
                if (mobo.ExtraTemperatures.Count >= 4) break;
                var n = tempSensor.Name;
                if (n.Contains("System", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Temperature #1", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("VRM", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("MOS", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Chipset", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("PCH", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (usedExtraNames.Add(n))
                {
                    mobo.ExtraTemperatures.Add(new TempReading
                    {
                        Label = n.Replace("Temperature", "TMP", StringComparison.OrdinalIgnoreCase).Trim(),
                        ValueC = Math.Round(tempSensor.Value!.Value, 0)
                    });
                }
            }

            var rpmSensors = sub.Sensors
                .Where(s => s.SensorType == SensorType.Fan)
                .OrderBy(s => s.Index)
                .ToList();
            var ctrlSensors = sub.Sensors
                .Where(s => s.SensorType == SensorType.Control)
                .OrderBy(s => s.Index)
                .ToList();
            var ctrlByIndex = ctrlSensors
                .GroupBy(s => s.Index)
                .ToDictionary(g => g.Key, g => g.First());
            var matchedControls = new HashSet<ISensor>();

            for (int i = 0; i < rpmSensors.Count; i++)
            {
                var rpm = rpmSensors[i];
                ISensor? ctrl = null;

                // 1) Exact index match
                if (ctrlByIndex.TryGetValue(rpm.Index, out var idxMatch) && !matchedControls.Contains(idxMatch))
                {
                    ctrl = idxMatch;
                }
                // 2) Name similarity match (e.g., "Fan #1" <-> "Fan Control #1")
                if (ctrl is null)
                {
                    var normalizedRpm = rpm.Name.Replace(" ", "", StringComparison.OrdinalIgnoreCase);
                    ctrl = ctrlSensors.FirstOrDefault(c =>
                        !matchedControls.Contains(c) &&
                        c.Name.Replace("Control", "", StringComparison.OrdinalIgnoreCase)
                              .Replace(" ", "", StringComparison.OrdinalIgnoreCase)
                              .Equals(normalizedRpm, StringComparison.OrdinalIgnoreCase));
                }
                // 3) Positional fallback when sensor counts match
                if (ctrl is null && rpmSensors.Count == ctrlSensors.Count && i < ctrlSensors.Count && !matchedControls.Contains(ctrlSensors[i]))
                {
                    ctrl = ctrlSensors[i];
                }

                if (ctrl is not null)
                    matchedControls.Add(ctrl);

                var hasCtrl = ctrl?.Control is not null;
                var hasRpmVal = rpm.Value.HasValue && rpm.Value.Value > 0;

                // Skip completely dead headers with null RPM and no control interface.
                if (!hasRpmVal && !hasCtrl && rpm.Value is null) continue;

                var category = ClassifyFan(rpm.Name);
                var safeId = $"mb-{sub.Identifier}-{rpm.Index}".Replace('/', '_');

                if (hasCtrl)
                    controls[safeId] = ctrl!.Control!;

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
                    IsAvailable = hasRpmVal || hasCtrl,
                    IsControllable = hasCtrl,
                    HasRpmSensor = true,
                    HasControlInterface = hasCtrl,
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

    private static void ReadStorageTemp(IHardware hw, List<TempReading> storageTemps)
    {
        var temp = hw.Sensors
            .FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 110)?.Value;
        if (!temp.HasValue) return;

        var label = hw.Name.Length > 14 ? $"NVMe {storageTemps.Count + 1}" : hw.Name;
        storageTemps.Add(new TempReading
        {
            Label = label,
            ValueC = Math.Round(temp.Value, 0)
        });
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
