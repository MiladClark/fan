using System.Management;
using System.Text;
using FanCore.Core.Models;
using FanCore.Core.Services;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace FanCore.App.Services;

public sealed class LibreHardwareService : IHardwareMonitorService
{
    private readonly Computer _computer;
    private Dictionary<string, IControl> _controls = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private DateTimeOffset _lastStorageUpdate = DateTimeOffset.MinValue;
    private DateTimeOffset _lastWmiFallbackUpdate = DateTimeOffset.MinValue;
    private readonly List<TempReading> _cachedStorageTemps = new();
    private double? _cachedNvmeTempC;
    private double? _cachedWmiRamSpeedMHz;
    private double? _cachedWmiCpuClockGHz;
    private double? _cachedAcpiTempC;
    private string _systemModel = string.Empty;
    private string _boardModel = string.Empty;
    private bool _isKnownOemWorkstation;
    private bool _disposed;

    public bool IsSimulated => false;
    public string StatusMessage { get; private set; } = "LIVE HARDWARE";
    public string? WarningMessage { get; private set; }

    public LibreHardwareService()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsPsuEnabled = true,
            IsStorageEnabled = true
        };

        QuerySystemIdentity();
        _computer.Open();
        UpdateHardware(_computer, includeStorage: true);
        _lastStorageUpdate = DateTimeOffset.Now;
        RefreshWmiFallbacks(force: true);
        RefreshStatusMessage();
    }

    private void QuerySystemIdentity()
    {
        try
        {
            using var csSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
            foreach (ManagementObject obj in csSearcher.Get())
            {
                var mfg = obj["Manufacturer"]?.ToString()?.Trim() ?? string.Empty;
                var model = obj["Model"]?.ToString()?.Trim() ?? string.Empty;
                _systemModel = $"{mfg} {model}".Trim();
                break;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"WMI ComputerSystem query failed: {ex.Message}");
        }

        try
        {
            using var bbSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject obj in bbSearcher.Get())
            {
                var mfg = obj["Manufacturer"]?.ToString()?.Trim() ?? string.Empty;
                var product = obj["Product"]?.ToString()?.Trim() ?? string.Empty;
                _boardModel = $"{mfg} {product}".Trim();
                break;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"WMI BaseBoard query failed: {ex.Message}");
        }

        var combined = $"{_systemModel} {_boardModel}";
        _isKnownOemWorkstation =
            combined.Contains("Dell", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Hewlett", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("HP ", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("ThinkStation", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Supermicro", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Fujitsu", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Precision", StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(_systemModel))
            AppLogger.Info($"System: {_systemModel} | Board: {_boardModel}");
    }

    private void RefreshWmiFallbacks(bool force)
    {
        var now = DateTimeOffset.Now;
        if (!force && (now - _lastWmiFallbackUpdate).TotalSeconds < 10.0)
            return;
        _lastWmiFallbackUpdate = now;

        // RAM Speed fallback (often missing in LHM on Xeon / workstation DDR4 ECC platforms)
        if (!_cachedWmiRamSpeedMHz.HasValue)
        {
            try
            {
                using var memSearcher = new ManagementObjectSearcher("SELECT ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory");
                var speeds = new List<double>();
                foreach (ManagementObject obj in memSearcher.Get())
                {
                    if (double.TryParse(obj["ConfiguredClockSpeed"]?.ToString(), out var cfg) && cfg > 0)
                        speeds.Add(cfg);
                    else if (double.TryParse(obj["Speed"]?.ToString(), out var spd) && spd > 0)
                        speeds.Add(spd);
                }
                if (speeds.Count > 0)
                    _cachedWmiRamSpeedMHz = Math.Round(speeds.Max(), 0);
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"WMI RAM speed query failed: {ex.Message}");
            }
        }

        // CPU Clock fallback (works without PawnIO/MSR driver!)
        try
        {
            using var cpuSearcher = new ManagementObjectSearcher("SELECT CurrentClockSpeed, MaxClockSpeed FROM Win32_Processor");
            var clocks = new List<double>();
            foreach (ManagementObject obj in cpuSearcher.Get())
            {
                if (double.TryParse(obj["CurrentClockSpeed"]?.ToString(), out var cur) && cur > 0)
                    clocks.Add(cur);
                else if (double.TryParse(obj["MaxClockSpeed"]?.ToString(), out var max) && max > 0)
                    clocks.Add(max);
            }
            if (clocks.Count > 0)
                _cachedWmiCpuClockGHz = Math.Round(clocks.Average() / 1000.0, 2);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"WMI CPU clock query failed: {ex.Message}");
        }

        // ACPI thermal zone fallback (sometimes exposed by Dell/HP/Lenovo/BIOS even without PawnIO)
        try
        {
            using var acpiSearcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            double? maxC = null;
            foreach (ManagementObject obj in acpiSearcher.Get())
            {
                if (double.TryParse(obj["CurrentTemperature"]?.ToString(), out var tenthsKelvin) && tenthsKelvin > 2732)
                {
                    var celsius = (tenthsKelvin / 10.0) - 273.15;
                    if (celsius is > 5 and < 120)
                        maxC = maxC.HasValue ? Math.Max(maxC.Value, celsius) : celsius;
                }
            }
            _cachedAcpiTempC = maxC.HasValue ? Math.Round(maxC.Value, 0) : null;
        }
        catch
        {
            _cachedAcpiTempC = null;
        }
    }

    private void RefreshStatusMessage()
    {
        bool pawnInstalled = false;
        string pawnVer = "N/A";
        try
        {
            pawnInstalled = PawnIo.IsInstalled;
            pawnVer = PawnIo.Version?.ToString() ?? "N/A";
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"PawnIo status check failed: {ex.Message}");
        }

        var anyCpuTemp = _computer.Hardware
            .Where(h => h.HardwareType == HardwareType.Cpu)
            .SelectMany(EnumerateAllSensors)
            .Any(s => s.SensorType == SensorType.Temperature && s.Value.HasValue);

        var anyNonGpuFan = _computer.Hardware
            .Where(h => h.HardwareType is not HardwareType.GpuNvidia and not HardwareType.GpuAmd and not HardwareType.GpuIntel)
            .SelectMany(EnumerateAllSensors)
            .Any(s => (s.SensorType == SensorType.Fan && s.Value is > 0) || s.Control is not null);

        AppLogger.Info($"PawnIO installed={pawnInstalled} version={pawnVer} | cpuTemp={anyCpuTemp} | moboFans={anyNonGpuFan}");

        if (!pawnInstalled)
        {
            StatusMessage = "LIMITED (PawnIO driver missing)";
            WarningMessage = "PawnIO driver is not installed — CPU temp/power/VCore and motherboard fans cannot be read.";
        }
        else if (!anyCpuTemp && !anyNonGpuFan)
        {
            StatusMessage = "LIMITED (No board sensors)";
            WarningMessage = _isKnownOemWorkstation
                ? $"PawnIO v{pawnVer} installed, but OEM workstation ({_systemModel}) may use a proprietary EC/BIOS fan controller (or Core Isolation blocks driver)."
                : $"PawnIO v{pawnVer} installed, but no CPU temp or motherboard fan sensors were reported (check Admin / Core Isolation / Diagnostics).";
        }
        else if (!anyNonGpuFan)
        {
            StatusMessage = "LIVE (GPU only — no board fans)";
            WarningMessage = _isKnownOemWorkstation
                ? $"OEM workstation ({_systemModel}) hides motherboard fan headers behind proprietary BIOS/EC control."
                : "No motherboard/controller fan headers were detected (check Diagnostics for hardware tree).";
        }
        else if (!anyCpuTemp)
        {
            StatusMessage = "LIVE (CPU temp unavailable)";
            WarningMessage = "CPU temperature sensor unavailable — check Admin rights and PawnIO status in Diagnostics.";
        }
        else
        {
            StatusMessage = "LIVE HARDWARE";
            WarningMessage = null;
        }

        if (WarningMessage is not null)
            AppLogger.Warn(WarningMessage);
    }

    public string GetDiagnosticsReport()
    {
        lock (_sync)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== FanCore Hardware Diagnostics ===");
            sb.AppendLine($"Time: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"System: {(string.IsNullOrWhiteSpace(_systemModel) ? "Unknown" : _systemModel)}");
            sb.AppendLine($"Board: {(string.IsNullOrWhiteSpace(_boardModel) ? "Unknown" : _boardModel)}");
            sb.AppendLine($"OEM Workstation Hint: {_isKnownOemWorkstation}");

            try
            {
                sb.AppendLine($"PawnIO Installed: {PawnIo.IsInstalled}");
                sb.AppendLine($"PawnIO Version: {PawnIo.Version}");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"PawnIO Check Error: {ex.Message}");
            }

            sb.AppendLine($"WMI Fallbacks: RAM={_cachedWmiRamSpeedMHz?.ToString() ?? "--"} MHz | CPU={_cachedWmiCpuClockGHz?.ToString() ?? "--"} GHz | ACPI={_cachedAcpiTempC?.ToString() ?? "--"}°C");
            sb.AppendLine($"Status: {StatusMessage}");
            if (!string.IsNullOrWhiteSpace(WarningMessage))
                sb.AppendLine($"Warning: {WarningMessage}");
            sb.AppendLine();
            sb.AppendLine("--- Detected Hardware Tree ---");

            foreach (var hw in _computer.Hardware)
                AppendHardwareTree(sb, hw, indent: 0);

            return sb.ToString();
        }
    }

    private static void AppendHardwareTree(StringBuilder sb, IHardware hw, int indent)
    {
        var pad = new string(' ', indent * 2);
        sb.AppendLine($"{pad}[{hw.HardwareType}] {hw.Name} ({hw.Identifier})");
        foreach (var s in hw.Sensors.Where(x => x.SensorType is SensorType.Fan or SensorType.Control or SensorType.Temperature or SensorType.Power or SensorType.Clock))
        {
            sb.AppendLine($"{pad}  - {s.SensorType} #{s.Index} \"{s.Name}\" = {s.Value?.ToString("0.##") ?? "null"} | Ctrl={(s.Control is not null)}");
        }
        foreach (var sub in hw.SubHardware)
            AppendHardwareTree(sb, sub, indent + 1);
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
                RefreshWmiFallbacks(force: true);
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

            var nextControls = new Dictionary<string, IControl>(StringComparer.OrdinalIgnoreCase);

            var gpuFans = new List<FanChannelState>(6);
            var cpuFans = new List<FanChannelState>(2);
            var caseFans = new List<FanChannelState>(10);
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

                    default:
                        // Read fan/control/temp sensors from USB controllers, AIO coolers, EmbeddedControllers, PSUs, etc.!
                        ReadGenericFanDevice(hw, snap.Motherboard, cpuFans, caseFans, nextControls);
                        break;
                }
            }

            // Apply lightweight WMI fallbacks when LHM lacks kernel driver access.
            bool needWmi = !snap.Ram.SpeedMHz.HasValue || !snap.Cpu.ClockGHz.HasValue || !snap.Cpu.TemperatureC.HasValue;
            if (needWmi)
            {
                RefreshWmiFallbacks(force: false);
                snap.Ram.SpeedMHz ??= _cachedWmiRamSpeedMHz;
                snap.Cpu.ClockGHz ??= _cachedWmiCpuClockGHz;
                if (!snap.Motherboard.SystemTempC.HasValue && _cachedAcpiTempC.HasValue)
                    snap.Motherboard.SystemTempC = _cachedAcpiTempC;
            }

            // Avoid misleading "0 W" when CPU power sensor is actually blocked without PawnIO.
            if (snap.Cpu.PowerWatts is 0 && !snap.Cpu.TemperatureC.HasValue)
                snap.Cpu.PowerWatts = null;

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

            if (!string.IsNullOrWhiteSpace(_boardModel) &&
                (string.IsNullOrWhiteSpace(snap.Motherboard.Name) || snap.Motherboard.Name == "Motherboard"))
            {
                snap.Motherboard.Name = _boardModel;
            }

            if (nextControls.Count > 0 || _controls.Count == 0)
                _controls = nextControls;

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

    private static IEnumerable<ISensor> EnumerateAllSensors(IHardware hw)
    {
        foreach (var s in hw.Sensors)
            yield return s;
        foreach (var sub in hw.SubHardware)
            foreach (var s in EnumerateAllSensors(sub))
                yield return s;
    }

    private static IEnumerable<IHardware> EnumerateHardwareRecursive(IHardware hw)
    {
        yield return hw;
        foreach (var sub in hw.SubHardware)
            foreach (var nested in EnumerateHardwareRecursive(sub))
                yield return nested;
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
                         ?? PickSensor(hw.Sensors, SensorType.Power, "Board")
                         ?? PickSensor(hw.Sensors, SensorType.Power, "Power")
                         ?? hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Value.HasValue)?.Value;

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

        // Traverse motherboard itself AND all nested SubHardware recursively.
        foreach (var node in EnumerateHardwareRecursive(hw))
            ReadFanAndTempNode(node, "mb", mobo, cpuFans, caseFans, controls, usedExtraNames);
    }

    private static void ReadGenericFanDevice(
        IHardware hw,
        MotherboardSnapshot mobo,
        List<FanChannelState> cpuFans,
        List<FanChannelState> caseFans,
        Dictionary<string, IControl> controls)
    {
        var usedExtraNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var prefix = hw.HardwareType.ToString().ToLowerInvariant();
        foreach (var node in EnumerateHardwareRecursive(hw))
        {
            if (node.Sensors.Any(s => s.SensorType is SensorType.Fan or SensorType.Control))
                ReadFanAndTempNode(node, prefix, mobo, cpuFans, caseFans, controls, usedExtraNames);
        }
    }

    private static void ReadFanAndTempNode(
        IHardware node,
        string idPrefix,
        MotherboardSnapshot mobo,
        List<FanChannelState> cpuFans,
        List<FanChannelState> caseFans,
        Dictionary<string, IControl> controls,
        HashSet<string> usedExtraNames)
    {
        mobo.SystemTempC ??= PickSensor(node.Sensors, SensorType.Temperature, "System")
                             ?? PickSensor(node.Sensors, SensorType.Temperature, "Temperature #1")
                             ?? node.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 120)?.Value;
        mobo.VrmTempC ??= PickSensor(node.Sensors, SensorType.Temperature, "VRM")
                          ?? PickSensor(node.Sensors, SensorType.Temperature, "MOS");
        mobo.ChipsetTempC ??= PickSensor(node.Sensors, SensorType.Temperature, "Chipset")
                              ?? PickSensor(node.Sensors, SensorType.Temperature, "PCH");

        foreach (var tempSensor in node.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value is > 5 and < 115))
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

        var rpmSensors = node.Sensors
            .Where(s => s.SensorType == SensorType.Fan)
            .OrderBy(s => s.Index)
            .ToList();
        var ctrlSensors = node.Sensors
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

            if (ctrlByIndex.TryGetValue(rpm.Index, out var idxMatch) && !matchedControls.Contains(idxMatch))
                ctrl = idxMatch;

            if (ctrl is null)
            {
                var normalizedRpm = rpm.Name.Replace(" ", "", StringComparison.OrdinalIgnoreCase);
                ctrl = ctrlSensors.FirstOrDefault(c =>
                    !matchedControls.Contains(c) &&
                    c.Name.Replace("Control", "", StringComparison.OrdinalIgnoreCase)
                          .Replace(" ", "", StringComparison.OrdinalIgnoreCase)
                          .Equals(normalizedRpm, StringComparison.OrdinalIgnoreCase));
            }

            if (ctrl is null && rpmSensors.Count == ctrlSensors.Count && i < ctrlSensors.Count && !matchedControls.Contains(ctrlSensors[i]))
                ctrl = ctrlSensors[i];

            if (ctrl is not null)
                matchedControls.Add(ctrl);

            AddFanChannel(node, idPrefix, rpm, ctrl, cpuFans, caseFans, controls);
        }

        // Also include Control-only fan headers (PWM splitters, pumps, or OEM headers without tach wire!)
        foreach (var ctrl in ctrlSensors.Where(c => !matchedControls.Contains(c) && c.Control is not null))
        {
            AddFanChannel(node, idPrefix, rpm: null, ctrl, cpuFans, caseFans, controls);
        }
    }

    private static void AddFanChannel(
        IHardware node,
        string idPrefix,
        ISensor? rpm,
        ISensor? ctrl,
        List<FanChannelState> cpuFans,
        List<FanChannelState> caseFans,
        Dictionary<string, IControl> controls)
    {
        var hasCtrl = ctrl?.Control is not null;
        var hasRpmVal = rpm?.Value is > 0;
        if (!hasRpmVal && !hasCtrl && rpm?.Value is null) return;

        var rawName = rpm?.Name ?? ctrl?.Name ?? $"Fan #{(rpm ?? ctrl)!.Index}";
        var idx = (rpm ?? ctrl)!.Index;
        var category = ClassifyFan(rawName);
        var safeId = $"{idPrefix}-{node.Identifier}-{idx}{(rpm is null ? "-ctrl" : "")}".Replace('/', '_');

        if (hasCtrl)
            controls[safeId] = ctrl!.Control!;

        var shortLabel = category switch
        {
            FanCategory.Cpu => "CPU",
            FanCategory.Pump => "PUMP",
            _ => idPrefix == "mb" ? $"SYS {idx}" : $"{node.HardwareType.ToString()[..Math.Min(3, node.HardwareType.ToString().Length)].ToUpperInvariant()} {idx}"
        };

        var state = new FanChannelState
        {
            Id = safeId,
            Name = $"{rawName} ({node.Name})",
            ShortLabel = shortLabel,
            Category = category,
            Index = idx,
            IsAvailable = hasRpmVal || hasCtrl,
            IsControllable = hasCtrl,
            HasRpmSensor = rpm is not null,
            HasControlInterface = hasCtrl,
            Rpm = rpm?.Value,
            Percent = ctrl?.Value
        };

        if (category is FanCategory.Cpu or FanCategory.Pump)
            cpuFans.Add(state);
        else
            caseFans.Add(state);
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
        if (name.Contains("PUMP", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("AIO", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("W_PUMP", StringComparison.OrdinalIgnoreCase))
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

            UpdateRecursive(hw);
        }
    }

    private static void UpdateRecursive(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware)
            UpdateRecursive(sub);
    }
}
