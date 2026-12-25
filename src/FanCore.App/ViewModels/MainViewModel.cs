using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using FanCore.App.Services;
using FanCore.Core.Models;
using FanCore.Core.Services;

namespace FanCore.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int RamHistoryCapacity = 40;

    private readonly IHardwareMonitorService _hardware;
    private readonly SettingsStore _settingsStore;
    private readonly FanSafetyController _safety = new();
    private readonly DispatcherTimer _timer;
    private readonly Action<double?, double?, bool>? _onTrayUpdate;
    private readonly Dictionary<string, (bool Software, double Percent)> _lastSentControl = new(StringComparer.OrdinalIgnoreCase);
    private HardwareSnapshot? _lastSnapshot;
    private string? _testFanId;
    private DateTimeOffset _testUntil;
    private DateTimeOffset _lastTick = DateTimeOffset.Now;
    private bool _isUiVisible = true;
    private bool _disposed;

    private AppSettings _settings;

    // GPU telemetry
    private string _gpuName = "GPU";
    private double? _gpuTempC;
    private double? _gpuHotSpotC;
    private double? _gpuLoadPercent;
    private double? _gpuCoreClockMHz;
    private double? _gpuMemoryClockMHz;
    private double? _gpuVoltageMv;
    private double? _gpuPowerWatts;
    private double? _gpuVramUsedGb;
    private double? _gpuVramTotalGb;
    private double? _gpuVramPercent;

    // CPU telemetry
    private string _cpuName = "CPU";
    private double? _cpuTempC;
    private double? _cpuLoadPercent;
    private double? _cpuClockGHz;
    private double? _cpuPowerWatts;
    private double? _cpuVoltageV;

    // RAM telemetry
    private double? _ramUsedGb;
    private double? _ramTotalGb;
    private double? _ramLoadPercent;
    private double? _ramSpeedMHz;

    // Motherboard / Storage telemetry
    private string _moboName = "Motherboard";
    private double? _moboTempC;
    private double? _vrmTempC;
    private double? _chipsetTempC;
    private double? _nvmeTempC;

    // UI state
    private string _statusMessage = "READY";
    private bool _isSimulated;
    private bool _isFailSafeActive;
    private int _activeProfileSlot = 1;
    private bool _isSettingsOpen;
    private bool _isAutoTuneOpen;

    // Auto-Curve generator parameters
    private double _autoIdleTemp = 32;
    private double _autoMaxTemp = 78;
    private double _autoMinSpeed = 30;
    private double _autoMaxSpeed = 100;
    private bool _autoZeroRpm;

    // GPU array diagram helpers
    private bool _gpuFan1Active;
    private bool _gpuFan2Active;
    private bool _gpuFan3Active;
    private double _gpuFan1Rpm;
    private double _gpuFan2Rpm;
    private double _gpuFan3Rpm;

    public ObservableCollection<FanChannelViewModel> AllFans { get; } = new();
    public ObservableCollection<FanChannelViewModel> VisibleFans { get; } = new();
    public ObservableCollection<FanChannelViewModel> GpuFans { get; } = new();
    public ObservableCollection<FanChannelViewModel> SystemFans { get; } = new();
    public ObservableCollection<double> RamHistory { get; } = new();

    public Array SensorSources { get; } = Enum.GetValues(typeof(SensorSource));
    public Array FanRoles { get; } = Enum.GetValues(typeof(FanRole));

    public bool IncludeCaseFansInGlobalPresets
    {
        get => _settings.IncludeCaseFansInGlobalPresets;
        set { _settings.IncludeCaseFansInGlobalPresets = value; OnPropertyChanged(); SaveSettings(); }
    }

    public string GpuName { get => _gpuName; set => SetProperty(ref _gpuName, value); }
    public double? GpuTempC { get => _gpuTempC; set => SetProperty(ref _gpuTempC, value); }
    public double? GpuHotSpotC { get => _gpuHotSpotC; set => SetProperty(ref _gpuHotSpotC, value); }
    public double? GpuLoadPercent { get => _gpuLoadPercent; set => SetProperty(ref _gpuLoadPercent, value); }
    public double? GpuCoreClockMHz { get => _gpuCoreClockMHz; set => SetProperty(ref _gpuCoreClockMHz, value); }
    public double? GpuMemoryClockMHz { get => _gpuMemoryClockMHz; set => SetProperty(ref _gpuMemoryClockMHz, value); }
    public double? GpuVoltageMv { get => _gpuVoltageMv; set => SetProperty(ref _gpuVoltageMv, value); }
    public double? GpuPowerWatts { get => _gpuPowerWatts; set => SetProperty(ref _gpuPowerWatts, value); }
    public double? GpuVramUsedGb { get => _gpuVramUsedGb; set => SetProperty(ref _gpuVramUsedGb, value); }
    public double? GpuVramTotalGb { get => _gpuVramTotalGb; set => SetProperty(ref _gpuVramTotalGb, value); }
    public double? GpuVramPercent { get => _gpuVramPercent; set => SetProperty(ref _gpuVramPercent, value); }

    public string CpuName { get => _cpuName; set => SetProperty(ref _cpuName, value); }
    public double? CpuTempC { get => _cpuTempC; set => SetProperty(ref _cpuTempC, value); }
    public double? CpuLoadPercent { get => _cpuLoadPercent; set => SetProperty(ref _cpuLoadPercent, value); }
    public double? CpuClockGHz { get => _cpuClockGHz; set => SetProperty(ref _cpuClockGHz, value); }
    public double? CpuPowerWatts { get => _cpuPowerWatts; set => SetProperty(ref _cpuPowerWatts, value); }
    public double? CpuVoltageV { get => _cpuVoltageV; set => SetProperty(ref _cpuVoltageV, value); }

    public double? RamUsedGb { get => _ramUsedGb; set => SetProperty(ref _ramUsedGb, value); }
    public double? RamTotalGb { get => _ramTotalGb; set => SetProperty(ref _ramTotalGb, value); }
    public double? RamLoadPercent { get => _ramLoadPercent; set => SetProperty(ref _ramLoadPercent, value); }
    public double? RamSpeedMHz { get => _ramSpeedMHz; set => SetProperty(ref _ramSpeedMHz, value); }

    public string MoboName { get => _moboName; set => SetProperty(ref _moboName, value); }
    public double? MoboTempC { get => _moboTempC; set => SetProperty(ref _moboTempC, value); }
    public double? VrmTempC { get => _vrmTempC; set => SetProperty(ref _vrmTempC, value); }
    public double? ChipsetTempC { get => _chipsetTempC; set => SetProperty(ref _chipsetTempC, value); }
    public double? NvmeTempC { get => _nvmeTempC; set => SetProperty(ref _nvmeTempC, value); }

    public bool GpuFan1Active { get => _gpuFan1Active; set => SetProperty(ref _gpuFan1Active, value); }
    public bool GpuFan2Active { get => _gpuFan2Active; set => SetProperty(ref _gpuFan2Active, value); }
    public bool GpuFan3Active { get => _gpuFan3Active; set => SetProperty(ref _gpuFan3Active, value); }
    public double GpuFan1Rpm { get => _gpuFan1Rpm; set => SetProperty(ref _gpuFan1Rpm, value); }
    public double GpuFan2Rpm { get => _gpuFan2Rpm; set => SetProperty(ref _gpuFan2Rpm, value); }
    public double GpuFan3Rpm { get => _gpuFan3Rpm; set => SetProperty(ref _gpuFan3Rpm, value); }

    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    public bool IsSimulated { get => _isSimulated; set => SetProperty(ref _isSimulated, value); }
    public bool IsFailSafeActive { get => _isFailSafeActive; set => SetProperty(ref _isFailSafeActive, value); }

    public int ActiveProfileSlot
    {
        get => _activeProfileSlot;
        set
        {
            if (SetProperty(ref _activeProfileSlot, Math.Clamp(value, 1, 3)))
            {
                OnPropertyChanged(nameof(IsProfile1));
                OnPropertyChanged(nameof(IsProfile2));
                OnPropertyChanged(nameof(IsProfile3));
            }
        }
    }

    public bool IsProfile1 { get => ActiveProfileSlot == 1; set { if (value) ActiveProfileSlot = 1; } }
    public bool IsProfile2 { get => ActiveProfileSlot == 2; set { if (value) ActiveProfileSlot = 2; } }
    public bool IsProfile3 { get => ActiveProfileSlot == 3; set { if (value) ActiveProfileSlot = 3; } }

    public bool IsSettingsOpen { get => _isSettingsOpen; set => SetProperty(ref _isSettingsOpen, value); }
    public bool IsAutoTuneOpen { get => _isAutoTuneOpen; set => SetProperty(ref _isAutoTuneOpen, value); }

    // Settings bindings
    public int RefreshIntervalMs
    {
        get => _settings.RefreshIntervalMs;
        set
        {
            var clamped = Math.Clamp(value, 500, 5000);
            if (_settings.RefreshIntervalMs != clamped)
            {
                _settings.RefreshIntervalMs = clamped;
                _timer.Interval = TimeSpan.FromMilliseconds(clamped);
                OnPropertyChanged();
                SaveSettings();
            }
        }
    }

    public bool MinimizeToTrayOnClose
    {
        get => _settings.MinimizeToTrayOnClose;
        set { _settings.MinimizeToTrayOnClose = value; OnPropertyChanged(); SaveSettings(); }
    }

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set
        {
            _settings.StartWithWindows = value;
            StartupManager.SetEnabled(value);
            OnPropertyChanged();
            SaveSettings();
        }
    }

    public bool HideUnavailableFans
    {
        get => _settings.HideUnavailableFans;
        set
        {
            _settings.HideUnavailableFans = value;
            OnPropertyChanged();
            RebuildVisibleFans();
            SaveSettings();
        }
    }

    public bool FailSafeEnabled
    {
        get => _settings.FailSafeEnabled;
        set { _settings.FailSafeEnabled = value; OnPropertyChanged(); SaveSettings(); }
    }

    public double CriticalGpuTempC
    {
        get => _settings.CriticalGpuTempC;
        set { _settings.CriticalGpuTempC = Math.Clamp(value, 70, 100); OnPropertyChanged(); SaveSettings(); }
    }

    public double CriticalCpuTempC
    {
        get => _settings.CriticalCpuTempC;
        set { _settings.CriticalCpuTempC = Math.Clamp(value, 75, 105); OnPropertyChanged(); SaveSettings(); }
    }

    public double GlobalHysteresisC
    {
        get => _settings.GlobalHysteresisC;
        set { _settings.GlobalHysteresisC = Math.Clamp(value, 0, 15); OnPropertyChanged(); SaveSettings(); }
    }

    public double GlobalResponseSeconds
    {
        get => _settings.GlobalResponseSeconds;
        set { _settings.GlobalResponseSeconds = Math.Clamp(value, 0.2, 10.0); OnPropertyChanged(); SaveSettings(); }
    }

    public bool EnforceMinimumCpuFanSpeed
    {
        get => _settings.EnforceMinimumCpuFanSpeed;
        set { _settings.EnforceMinimumCpuFanSpeed = value; OnPropertyChanged(); SaveSettings(); }
    }

    public double MinimumCpuFanPercent
    {
        get => _settings.MinimumCpuFanPercent;
        set { _settings.MinimumCpuFanPercent = Math.Clamp(value, 15, 60); OnPropertyChanged(); SaveSettings(); }
    }

    // Auto-Curve generator bindings
    public double AutoIdleTemp { get => _autoIdleTemp; set => SetProperty(ref _autoIdleTemp, Math.Clamp(value, 20, 65)); }
    public double AutoMaxTemp { get => _autoMaxTemp; set => SetProperty(ref _autoMaxTemp, Math.Clamp(value, 50, 95)); }
    public double AutoMinSpeed { get => _autoMinSpeed; set => SetProperty(ref _autoMinSpeed, Math.Clamp(value, 0, 70)); }
    public double AutoMaxSpeed { get => _autoMaxSpeed; set => SetProperty(ref _autoMaxSpeed, Math.Clamp(value, 50, 100)); }
    public bool AutoZeroRpm { get => _autoZeroRpm; set => SetProperty(ref _autoZeroRpm, value); }

    public ICommand SaveProfileCommand { get; }
    public ICommand LoadProfileCommand { get; }
    public ICommand ApplyGlobalPresetCommand { get; }
    public ICommand RestoreAllAutoCommand { get; }
    public ICommand ToggleSettingsCommand { get; }
    public ICommand ToggleAutoTuneCommand { get; }
    public ICommand ApplyAutoTuneCommand { get; }
    public ICommand SetRefreshCommand { get; }

    public MainViewModel(
        IHardwareMonitorService hardware,
        SettingsStore settingsStore,
        Action<double?, double?, bool>? onTrayUpdate = null)
    {
        _hardware = hardware;
        _settingsStore = settingsStore;
        _onTrayUpdate = onTrayUpdate;
        _settings = _settingsStore.Load();
        _activeProfileSlot = _settings.ActiveProfileSlot;
        _isSimulated = _hardware.IsSimulated;
        _statusMessage = _hardware.StatusMessage;

        SaveProfileCommand = new RelayCommand(SaveActiveProfile);
        LoadProfileCommand = new RelayCommand(() => LoadProfile(ActiveProfileSlot));
        ApplyGlobalPresetCommand = new RelayCommand(param =>
        {
            if (param is string name && Enum.TryParse<SmartPreset>(name, ignoreCase: true, out var preset))
                ApplyGlobalPreset(preset);
        });
        RestoreAllAutoCommand = new RelayCommand(RestoreAllAuto);
        ToggleSettingsCommand = new RelayCommand(() => { IsAutoTuneOpen = false; IsSettingsOpen = !IsSettingsOpen; });
        ToggleAutoTuneCommand = new RelayCommand(() => { IsSettingsOpen = false; IsAutoTuneOpen = !IsAutoTuneOpen; });
        ApplyAutoTuneCommand = new RelayCommand(ApplyAutoTuneCurveToAll);
        SetRefreshCommand = new RelayCommand(param =>
        {
            if (param is string ms && int.TryParse(ms, out var parsed))
                RefreshIntervalMs = parsed;
        });

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(_settings.RefreshIntervalMs)
        };
        _timer.Tick += (_, _) => Tick();

        Tick();
        LoadProfile(ActiveProfileSlot);
        _timer.Start();
    }

    public void LoadProfile(int slot)
    {
        ActiveProfileSlot = slot;
        _settings.ActiveProfileSlot = slot;
        var profile = _settings.GetProfile(slot);

        foreach (var fan in AllFans)
        {
            if (profile.Channels.TryGetValue(fan.Id, out var cfg))
            {
                fan.ApplyConfig(cfg);
            }
            else
            {
                fan.Mode = FanControlMode.Auto;
                fan.Preset = SmartPreset.Balanced;
                fan.CurvePoints = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, fan.Category);
            }
        }

        _safety.ResetState();
        SaveSettings();
        StatusMessage = $"PROFILE {slot} LOADED" + (IsSimulated ? " (DEMO)" : "");
    }

    public void SaveActiveProfile()
    {
        var profile = _settings.GetProfile(ActiveProfileSlot);
        profile.Channels.Clear();
        foreach (var fan in AllFans)
            profile.Channels[fan.Id] = fan.ToConfig();

        _settings.ActiveProfileSlot = ActiveProfileSlot;
        SaveSettings();
        StatusMessage = $"PROFILE {ActiveProfileSlot} SAVED" + (IsSimulated ? " (DEMO)" : "");
    }

    public void SetUiVisible(bool visible)
    {
        if (_isUiVisible == visible) return;
        _isUiVisible = visible;
        if (visible)
        {
            Tick();
        }
        else
        {
            // Gently release idle WPF visual/managed memory once when tucked into the tray.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
        }
    }

    public void RestoreAllAuto()
    {
        CancelTestPulse();
        foreach (var fan in AllFans)
        {
            fan.Mode = FanControlMode.Auto;
            _hardware.TryRestoreFanDefault(fan.Id);
        }
        _hardware.RestoreAllToDefault();
        _lastSentControl.Clear();
        _safety.ResetState();
        StatusMessage = "ALL FANS → AUTO" + (IsSimulated ? " (DEMO)" : "");
    }

    private void ApplyGlobalPreset(SmartPreset preset)
    {
        CancelTestPulse();
        var targets = AllFans
            .Where(f => f.CanEdit && FanCurveEngine.ShouldApplyGlobalPreset(f.EffectiveCategory, f.Role, _settings.IncludeCaseFansInGlobalPresets))
            .ToList();

        foreach (var fan in targets)
        {
            _safety.ResetFanState(fan.Id);
            _lastSentControl.Remove(fan.Id);
            fan.ApplyPreset(preset);
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);

        var hasCpu = targets.Any(f => f.EffectiveCategory is FanCategory.Cpu or FanCategory.Pump);
        var names = targets.Count > 0 ? string.Join(", ", targets.Select(f => f.DisplayLabel)) : "NONE";
        var label = preset == SmartPreset.Turbo ? "TURBO 90%" : preset.ToString().ToUpperInvariant();
        var hint = hasCpu ? "" : " · Set CPU role on header";
        StatusMessage = $"{label} → {names}{hint}";
    }

    private void ApplyAutoTuneCurveToAll()
    {
        CancelTestPulse();
        var targets = AllFans
            .Where(f => f.CanEdit && FanCurveEngine.ShouldApplyGlobalPreset(f.EffectiveCategory, f.Role, _settings.IncludeCaseFansInGlobalPresets))
            .ToList();

        foreach (var fan in targets)
        {
            var isCpuLike = fan.EffectiveCategory is FanCategory.Cpu or FanCategory.Pump;
            var allowZero = AutoZeroRpm && !isCpuLike;
            var minSpd = isCpuLike && _settings.EnforceMinimumCpuFanSpeed
                ? Math.Max(AutoMinSpeed, _settings.MinimumCpuFanPercent)
                : AutoMinSpeed;

            _safety.ResetFanState(fan.Id);
            _lastSentControl.Remove(fan.Id);
            fan.Preset = SmartPreset.Custom;
            fan.Mode = FanControlMode.Curve;
            fan.CurvePoints = FanCurveEngine.GenerateSmoothCurve(
                AutoIdleTemp, AutoMaxTemp, minSpd, AutoMaxSpeed, allowZero);
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);

        IsAutoTuneOpen = false;
        StatusMessage = targets.Count > 0
            ? $"AUTO-CURVE → {string.Join(", ", targets.Select(f => f.DisplayLabel))}"
            : "NO TARGET FANS";
    }

    private void OnFanConfigChanged(FanChannelViewModel changed)
    {
        _safety.ResetFanState(changed.Id);
        _lastSentControl.Remove(changed.Id);
        if (changed.Mode == FanControlMode.Auto)
        {
            _hardware.TryRestoreFanDefault(changed.Id);
        }
        else if (_lastSnapshot is not null)
        {
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);
        }
    }

    private void OnFanRoleChanged(FanChannelViewModel fan)
    {
        if (fan.Role == FanRole.Auto)
            _settings.FanRoles.Remove(fan.Id);
        else
            _settings.FanRoles[fan.Id] = fan.Role;

        _safety.ResetFanState(fan.Id);
        _lastSentControl.Remove(fan.Id);
        SaveSettings();

        if (fan.Role == FanRole.Fixed)
        {
            fan.Mode = FanControlMode.Auto;
            _hardware.TryRestoreFanDefault(fan.Id);
            StatusMessage = $"{fan.ShortLabel} → FIXED (skipped by presets)";
        }
        else
        {
            StatusMessage = $"{fan.ShortLabel} ROLE → {fan.Role.ToString().ToUpperInvariant()}";
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);
    }

    private void OnFanTestPulse(FanChannelViewModel fan)
    {
        if (!fan.CanEdit) return;

        // Clicking TEST on the active fan cancels the pulse immediately.
        if (string.Equals(_testFanId, fan.Id, StringComparison.OrdinalIgnoreCase))
        {
            CancelTestPulse();
            StatusMessage = $"TEST STOPPED: {fan.DisplayLabel}";
            return;
        }

        CancelTestPulse();
        _testFanId = fan.Id;
        _testUntil = DateTimeOffset.Now.AddSeconds(3.5);
        fan.IsTesting = true;
        _lastSentControl.Remove(fan.Id);

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);

        StatusMessage = $"TEST 90% → {fan.DisplayLabel} ({fan.Name}) · 3.5s";
    }

    private void CancelTestPulse()
    {
        if (_testFanId is null) return;
        var prevId = _testFanId;
        _testFanId = null;

        var prev = AllFans.FirstOrDefault(f => f.Id.Equals(prevId, StringComparison.OrdinalIgnoreCase));
        if (prev is not null)
        {
            prev.IsTesting = false;
            _lastSentControl.Remove(prev.Id);
            _safety.ResetFanState(prev.Id);
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);
    }

    private void CopyCurveToGroup(FanChannelViewModel source)
    {
        foreach (var target in AllFans.Where(f => f.Id != source.Id && f.EffectiveCategory == source.EffectiveCategory && f.CanEdit && f.Role != FanRole.Fixed))
        {
            _safety.ResetFanState(target.Id);
            _lastSentControl.Remove(target.Id);
            target.SensorSource = source.SensorSource;
            target.Preset = source.Preset;
            target.Mode = source.Mode;
            target.ManualSpeedPercent = source.ManualSpeedPercent;
            target.CurvePoints = source.CurvePoints.Select(p => p.Clone()).ToList();
        }
        StatusMessage = $"COPIED {source.DisplayLabel} → GROUP";
    }

    private void Tick()
    {
        if (_disposed) return;

        var now = DateTimeOffset.Now;
        var dt = Math.Clamp((now - _lastTick).TotalSeconds, 0.2, 5.0);
        _lastTick = now;

        var snap = _hardware.ReadSnapshot();
        _lastSnapshot = snap;
        IsSimulated = snap.IsSimulated;

        // Only update visual bindings while UI is visible to keep tray RAM/CPU ultra-low.
        if (_isUiVisible)
        {
            // GPU (rounded to avoid needless WPF binding updates on sub-degree jitter)
            GpuName = snap.Gpu.Name;
            GpuTempC = RoundOpt(snap.Gpu.TemperatureC);
            GpuHotSpotC = RoundOpt(snap.Gpu.HotSpotC);
            GpuLoadPercent = RoundOpt(snap.Gpu.LoadPercent);
            GpuCoreClockMHz = RoundOpt(snap.Gpu.CoreClockMHz);
            GpuMemoryClockMHz = RoundOpt(snap.Gpu.MemoryClockMHz);
            GpuVoltageMv = RoundOpt(snap.Gpu.VoltageMv);
            GpuPowerWatts = RoundOpt(snap.Gpu.PowerWatts);
            GpuVramUsedGb = snap.Gpu.VramUsedGb.HasValue ? Math.Round(snap.Gpu.VramUsedGb.Value, 1) : null;
            GpuVramTotalGb = snap.Gpu.VramTotalGb.HasValue ? Math.Round(snap.Gpu.VramTotalGb.Value, 0) : null;
            GpuVramPercent = RoundOpt(snap.Gpu.VramPercent);

            // CPU
            CpuName = snap.Cpu.Name;
            CpuTempC = RoundOpt(snap.Cpu.TemperatureC);
            CpuLoadPercent = RoundOpt(snap.Cpu.LoadPercent);
            CpuClockGHz = snap.Cpu.ClockGHz.HasValue ? Math.Round(snap.Cpu.ClockGHz.Value, 2) : null;
            CpuPowerWatts = RoundOpt(snap.Cpu.PowerWatts);
            CpuVoltageV = snap.Cpu.VoltageV.HasValue ? Math.Round(snap.Cpu.VoltageV.Value, 2) : null;

            // RAM
            RamUsedGb = snap.Ram.UsedGb.HasValue ? Math.Round(snap.Ram.UsedGb.Value, 1) : null;
            RamTotalGb = snap.Ram.TotalGb.HasValue ? Math.Round(snap.Ram.TotalGb.Value, 0) : null;
            RamLoadPercent = RoundOpt(snap.Ram.LoadPercent);
            RamSpeedMHz = RoundOpt(snap.Ram.SpeedMHz);
            if (RamLoadPercent.HasValue)
            {
                RamHistory.Add(RamLoadPercent.Value);
                while (RamHistory.Count > RamHistoryCapacity)
                    RamHistory.RemoveAt(0);
            }

            // Motherboard & Storage
            MoboName = snap.Motherboard.Name;
            MoboTempC = RoundOpt(snap.Motherboard.SystemTempC);
            VrmTempC = RoundOpt(snap.Motherboard.VrmTempC);
            ChipsetTempC = RoundOpt(snap.Motherboard.ChipsetTempC);
            NvmeTempC = RoundOpt(snap.Motherboard.NvmeTempC);
        }

        // Reconcile fans
        bool listChanged = false;
        foreach (var state in snap.Fans)
        {
            var existing = AllFans.FirstOrDefault(f => f.Id.Equals(state.Id, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                existing = new FanChannelViewModel(state, OnFanConfigChanged, CopyCurveToGroup, OnFanRoleChanged, OnFanTestPulse);
                if (_settings.FanRoles.TryGetValue(state.Id, out var savedRole))
                    existing.SetRoleSilently(savedRole);
                AllFans.Add(existing);
                listChanged = true;
            }
            else if (_isUiVisible)
            {
                existing.UpdateFromState(state);
            }
        }

        if (listChanged)
            RebuildVisibleFans();

        // Expire active TEST pulse cleanly
        if (_testFanId is not null && now >= _testUntil)
        {
            var expiredId = _testFanId;
            _testFanId = null;
            var expiredFan = AllFans.FirstOrDefault(f => f.Id.Equals(expiredId, StringComparison.OrdinalIgnoreCase));
            if (expiredFan is not null)
            {
                expiredFan.IsTesting = false;
                _lastSentControl.Remove(expiredFan.Id);
                _safety.ResetFanState(expiredFan.Id);
                StatusMessage = $"TEST DONE: {expiredFan.DisplayLabel}";
            }
        }

        bool anyFailSafe = ApplyControlPass(snap, dt, now);

        if (_isUiVisible)
        {
            // Update GPU 3-slot vector diagram
            var g1 = GpuFans.FirstOrDefault(f => f.Index == 1);
            var g2 = GpuFans.FirstOrDefault(f => f.Index == 2);
            var g3 = GpuFans.FirstOrDefault(f => f.Index == 3);
            GpuFan1Active = g1?.IsAvailable ?? false;
            GpuFan2Active = g2?.IsAvailable ?? false;
            GpuFan3Active = g3?.IsAvailable ?? false;
            GpuFan1Rpm = g1?.Rpm ?? 0;
            GpuFan2Rpm = g2?.Rpm ?? 0;
            GpuFan3Rpm = g3?.Rpm ?? 0;
        }

        _onTrayUpdate?.Invoke(snap.Gpu.TemperatureC, snap.Cpu.TemperatureC, anyFailSafe);
    }

    private bool ApplyControlPass(HardwareSnapshot snap, double dt, DateTimeOffset now)
    {
        bool anyFailSafe = false;
        foreach (var state in snap.Fans)
        {
            var vm = AllFans.FirstOrDefault(f => f.Id.Equals(state.Id, StringComparison.OrdinalIgnoreCase));
            if (vm is null || !vm.IsAvailable) continue;

            // Active single-fan TEST pulse (identify physical header)
            if (_testFanId is not null && now < _testUntil && vm.Id.Equals(_testFanId, StringComparison.OrdinalIgnoreCase) && vm.IsControllable)
            {
                if (_isUiVisible)
                {
                    vm.TargetPercent = FanCurveEngine.TurboSpeedPercent;
                    vm.IsFailSafeActive = false;
                    vm.StatusBadge = "TEST 90%";
                }

                if (!_lastSentControl.TryGetValue(vm.Id, out var prevTest) || !prevTest.Software || Math.Abs(prevTest.Percent - FanCurveEngine.TurboSpeedPercent) >= 0.5)
                {
                    if (_hardware.TrySetFanSpeed(vm.Id, FanCurveEngine.TurboSpeedPercent))
                        _lastSentControl[vm.Id] = (true, FanCurveEngine.TurboSpeedPercent);
                }
                continue;
            }

            // Skip FIXED (constant 12V chassis) headers unless critical Fail-Safe applies
            var decision = _safety.Compute(state, vm.ToConfigForTick(), snap, _settings, dt, categoryOverride: vm.EffectiveCategory);

            if (vm.Role == FanRole.Fixed && !decision.IsFailSafeActive)
            {
                if (_isUiVisible)
                {
                    vm.CurrentTempC = RoundOpt(decision.EffectiveTempC);
                    vm.TargetPercent = null;
                    vm.IsFailSafeActive = false;
                    vm.StatusBadge = "FIXED";
                }
                continue;
            }

            if (_isUiVisible)
            {
                vm.CurrentTempC = RoundOpt(decision.EffectiveTempC);
                vm.TargetPercent = decision.TargetPercent;
                vm.IsFailSafeActive = decision.IsFailSafeActive;
                vm.StatusBadge = decision.Reason;
            }

            if (decision.IsFailSafeActive)
                anyFailSafe = true;

            if (vm.IsControllable)
            {
                bool useSoft = decision.UseSoftwareControl && decision.TargetPercent.HasValue;
                double pct = useSoft ? decision.TargetPercent!.Value : -1;

                // Only write to NVAPI/SuperIO hardware when the command actually changes.
                if (!_lastSentControl.TryGetValue(vm.Id, out var prev) || prev.Software != useSoft || Math.Abs(prev.Percent - pct) >= 0.5)
                {
                    bool ok = useSoft
                        ? _hardware.TrySetFanSpeed(vm.Id, pct)
                        : _hardware.TryRestoreFanDefault(vm.Id);

                    if (ok)
                        _lastSentControl[vm.Id] = (useSoft, pct);
                }
            }
        }

        IsFailSafeActive = anyFailSafe;
        if (anyFailSafe)
            StatusMessage = "FAIL-SAFE 100% — CRITICAL TEMP";

        return anyFailSafe;
    }

    private static double? RoundOpt(double? value) =>
        value.HasValue ? Math.Round(value.Value, 0) : null;

    private void RebuildVisibleFans()
    {
        GpuFans.Clear();
        SystemFans.Clear();
        VisibleFans.Clear();

        foreach (var fan in AllFans)
        {
            if (fan.Category == FanCategory.Gpu)
                GpuFans.Add(fan);
            else
                SystemFans.Add(fan);

            if (!HideUnavailableFans || fan.IsAvailable)
                VisibleFans.Add(fan);
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch
        {
            // Avoid crashing UI loop on transient file locks.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _hardware.RestoreAllToDefault();
        _hardware.Dispose();
    }
}
