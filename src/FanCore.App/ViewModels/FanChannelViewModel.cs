using System.Windows.Input;
using FanCore.Core.Models;
using FanCore.Core.Services;

namespace FanCore.App.ViewModels;

public sealed class FanChannelViewModel : ObservableObject
{
    private readonly Action<FanChannelViewModel>? _onConfigChanged;
    private readonly Action<FanChannelViewModel>? _onCopyToGroup;
    private readonly Action<FanChannelViewModel>? _onRoleChanged;
    private readonly Action<FanChannelViewModel>? _onTestPulse;
    private readonly Action<FanChannelViewModel, string?>? _onRenamed;
    private readonly Action<FanChannelViewModel, bool>? _onHiddenChanged;
    private readonly Func<double>? _getTurboCeiling;
    private readonly Func<double>? _getMinCpuFloor;

    private bool _isAvailable;
    private bool _isControllable;
    private bool _hasRpmSensor;
    private bool _hasControlInterface;
    private FanPresenceState _presenceState = FanPresenceState.Active;
    private bool _isHiddenManually;
    private double? _rpm;
    private double? _percent;
    private double? _currentTempC;
    private double? _targetPercent;
    private bool _isFailSafeActive;
    private bool _isTesting;
    private string _statusBadge = "AUTO";

    private string? _customName;
    private bool _isRenaming;
    private string _renameDraft = string.Empty;

    private FanRole _role = FanRole.Auto;
    private FanControlMode _mode = FanControlMode.Auto;
    private double _manualSpeedPercent = 40;
    private SensorSource _sensorSource = SensorSource.Auto;
    private SmartPreset _preset = SmartPreset.Balanced;
    private double? _hysteresisC;
    private double? _responseSeconds;
    private double _minSafePercent;
    private bool _syncWithGroup;
    private List<CurvePoint> _curvePoints = new();

    public string Id { get; }
    public string Name { get; private set; }
    public string ShortLabel { get; private set; }
    public FanCategory Category { get; }
    public int Index { get; }
    public bool IsMotherboardFan => Category != FanCategory.Gpu;

    public string? CustomName
    {
        get => _customName;
        private set
        {
            if (SetProperty(ref _customName, string.IsNullOrWhiteSpace(value) ? null : value.Trim()))
            {
                OnPropertyChanged(nameof(DisplayLabel));
                OnPropertyChanged(nameof(HasCustomName));
            }
        }
    }

    public bool HasCustomName => !string.IsNullOrWhiteSpace(_customName);

    public bool IsRenaming
    {
        get => _isRenaming;
        set => SetProperty(ref _isRenaming, value);
    }

    public string RenameDraft
    {
        get => _renameDraft;
        set => SetProperty(ref _renameDraft, value);
    }

    public FanCategory EffectiveCategory => Role switch
    {
        FanRole.Cpu => FanCategory.Cpu,
        FanRole.Pump => FanCategory.Pump,
        FanRole.Case => FanCategory.Case,
        _ => Category
    };

    public string DisplayLabel => HasCustomName
        ? _customName!
        : Role switch
        {
            FanRole.Cpu => $"CPU · {ShortLabel}",
            FanRole.Pump => $"PUMP · {ShortLabel}",
            FanRole.Fixed => $"FIXED · {ShortLabel}",
            _ => ShortLabel
        };

    public FanPresenceState PresenceState
    {
        get => _presenceState;
        set
        {
            if (SetProperty(ref _presenceState, value))
            {
                OnPropertyChanged(nameof(IsEffectivelyPresent));
                OnPropertyChanged(nameof(IsZeroRpmIdle));
                OnPropertyChanged(nameof(CanEdit));
            }
        }
    }

    public bool IsZeroRpmIdle => PresenceState == FanPresenceState.ZeroRpmIdle;
    public bool IsEffectivelyPresent => PresenceState != FanPresenceState.Unavailable;

    public bool IsHiddenManually
    {
        get => _isHiddenManually;
        set => SetProperty(ref _isHiddenManually, value);
    }

    public bool IsAvailable
    {
        get => _isAvailable;
        set
        {
            if (SetProperty(ref _isAvailable, value))
                OnPropertyChanged(nameof(CanEdit));
        }
    }

    public bool IsControllable
    {
        get => _isControllable;
        set
        {
            if (SetProperty(ref _isControllable, value))
                OnPropertyChanged(nameof(CanEdit));
        }
    }

    public bool HasRpmSensor { get => _hasRpmSensor; private set => SetProperty(ref _hasRpmSensor, value); }
    public bool HasControlInterface { get => _hasControlInterface; private set => SetProperty(ref _hasControlInterface, value); }
    public double? Rpm { get => _rpm; set => SetProperty(ref _rpm, value); }
    public double? Percent { get => _percent; set => SetProperty(ref _percent, value); }
    public double? CurrentTempC { get => _currentTempC; set => SetProperty(ref _currentTempC, value); }

    public double? TargetPercent
    {
        get => _targetPercent;
        set
        {
            if (SetProperty(ref _targetPercent, value))
                OnPropertyChanged(nameof(TargetReadout));
        }
    }

    public string TargetReadout
    {
        get
        {
            var turbo = _getTurboCeiling?.Invoke() ?? FanCurveEngine.TurboSpeedPercent;
            return IsTesting ? $"TGT: {turbo:0}% (TEST)" :
                   Role == FanRole.Fixed ? "FIXED (SKIP)" :
                   IsZeroRpmIdle && TargetPercent is <= 0.5 ? "ZERO-RPM (IDLE)" :
                   TargetPercent.HasValue ? $"TGT: {TargetPercent.Value:0}%" : "TGT: AUTO";
        }
    }

    public bool IsFailSafeActive { get => _isFailSafeActive; set => SetProperty(ref _isFailSafeActive, value); }

    public bool IsTesting
    {
        get => _isTesting;
        set
        {
            if (SetProperty(ref _isTesting, value))
                OnPropertyChanged(nameof(TargetReadout));
        }
    }

    public string StatusBadge { get => _statusBadge; set => SetProperty(ref _statusBadge, value); }

    public FanRole Role
    {
        get => _role;
        set
        {
            if (SetProperty(ref _role, value))
            {
                OnPropertyChanged(nameof(EffectiveCategory));
                OnPropertyChanged(nameof(DisplayLabel));
                OnPropertyChanged(nameof(TargetReadout));
                _onRoleChanged?.Invoke(this);
            }
        }
    }

    public FanControlMode Mode
    {
        get => _mode;
        set
        {
            if (SetProperty(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsAutoMode));
                OnPropertyChanged(nameof(IsManualMode));
                OnPropertyChanged(nameof(IsCurveMode));
                _onConfigChanged?.Invoke(this);
            }
        }
    }

    public bool IsAutoMode
    {
        get => Mode == FanControlMode.Auto;
        set { if (value) Mode = FanControlMode.Auto; }
    }

    public bool IsManualMode
    {
        get => Mode == FanControlMode.Manual;
        set { if (value) Mode = FanControlMode.Manual; }
    }

    public bool IsCurveMode
    {
        get => Mode == FanControlMode.Curve;
        set { if (value) Mode = FanControlMode.Curve; }
    }

    public double ManualSpeedPercent
    {
        get => _manualSpeedPercent;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 0, 100), 0);
            if (SetProperty(ref _manualSpeedPercent, clamped))
                _onConfigChanged?.Invoke(this);
        }
    }

    public SensorSource SensorSource
    {
        get => _sensorSource;
        set
        {
            if (SetProperty(ref _sensorSource, value))
                _onConfigChanged?.Invoke(this);
        }
    }

    public SmartPreset Preset
    {
        get => _preset;
        set => SetProperty(ref _preset, value);
    }

    public double? HysteresisC
    {
        get => _hysteresisC;
        set
        {
            double? clamped = value.HasValue ? Math.Clamp(value.Value, 0, 15) : null;
            if (SetProperty(ref _hysteresisC, clamped))
                _onConfigChanged?.Invoke(this);
        }
    }

    public double? ResponseSeconds
    {
        get => _responseSeconds;
        set
        {
            double? clamped = value.HasValue ? Math.Clamp(value.Value, 0.2, 10.0) : null;
            if (SetProperty(ref _responseSeconds, clamped))
                _onConfigChanged?.Invoke(this);
        }
    }

    public double MinSafePercent
    {
        get => _minSafePercent;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 0), 0, 100);
            if (SetProperty(ref _minSafePercent, clamped))
                _onConfigChanged?.Invoke(this);
        }
    }

    public bool SyncWithGroup
    {
        get => _syncWithGroup;
        set
        {
            if (SetProperty(ref _syncWithGroup, value))
                _onConfigChanged?.Invoke(this);
        }
    }

    public List<CurvePoint> CurvePoints
    {
        get => _curvePoints;
        set
        {
            if (SetProperty(ref _curvePoints, FanCurveEngine.Normalize(value)))
                _onConfigChanged?.Invoke(this);
        }
    }

    public bool CanEdit => (IsAvailable || IsZeroRpmIdle) && IsControllable;

    public ICommand ResetDefaultCommand { get; }
    public ICommand CopyToGroupCommand { get; }
    public ICommand TestPulseCommand { get; }
    public ICommand ApplyCurveChangedCommand { get; }
    public ICommand BeginRenameCommand { get; }
    public ICommand CommitRenameCommand { get; }
    public ICommand CancelRenameCommand { get; }
    public ICommand ResetNameCommand { get; }
    public ICommand HideFanCommand { get; }

    public FanChannelViewModel(
        FanChannelState state,
        Action<FanChannelViewModel>? onConfigChanged = null,
        Action<FanChannelViewModel>? onCopyToGroup = null,
        Action<FanChannelViewModel>? onRoleChanged = null,
        Action<FanChannelViewModel>? onTestPulse = null,
        Action<FanChannelViewModel, string?>? onRenamed = null,
        Action<FanChannelViewModel, bool>? onHiddenChanged = null,
        Func<double>? getTurboCeiling = null,
        Func<double>? getMinCpuFloor = null)
    {
        Id = state.Id;
        Name = state.Name;
        ShortLabel = state.ShortLabel;
        Category = state.Category;
        Index = state.Index;
        _onConfigChanged = onConfigChanged;
        _onCopyToGroup = onCopyToGroup;
        _onRoleChanged = onRoleChanged;
        _onTestPulse = onTestPulse;
        _onRenamed = onRenamed;
        _onHiddenChanged = onHiddenChanged;
        _getTurboCeiling = getTurboCeiling;
        _getMinCpuFloor = getMinCpuFloor;

        var turbo = _getTurboCeiling?.Invoke() ?? FanCurveEngine.TurboSpeedPercent;
        var minCpu = _getMinCpuFloor?.Invoke() ?? 25.0;
        _curvePoints = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, state.Category, turbo, minCpu);

        UpdateFromState(state);

        ResetDefaultCommand = new RelayCommand(() =>
        {
            var t = _getTurboCeiling?.Invoke() ?? FanCurveEngine.TurboSpeedPercent;
            var mc = _getMinCpuFloor?.Invoke() ?? 25.0;
            Preset = SmartPreset.Balanced;
            _mode = FanControlMode.Curve;
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(IsAutoMode));
            OnPropertyChanged(nameof(IsManualMode));
            OnPropertyChanged(nameof(IsCurveMode));
            CurvePoints = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, EffectiveCategory, t, mc);
        });

        CopyToGroupCommand = new RelayCommand(() => _onCopyToGroup?.Invoke(this));
        TestPulseCommand = new RelayCommand(() => _onTestPulse?.Invoke(this));
        ApplyCurveChangedCommand = new RelayCommand(() =>
        {
            var t = _getTurboCeiling?.Invoke() ?? FanCurveEngine.TurboSpeedPercent;
            var mc = _getMinCpuFloor?.Invoke() ?? 25.0;
            Preset = FanCurveEngine.DetectMatchingPreset(CurvePoints, EffectiveCategory, t, mc);
            // Automatically activate Curve mode when the user directly edits the curve graph.
            if (Mode != FanControlMode.Curve)
            {
                _mode = FanControlMode.Curve;
                OnPropertyChanged(nameof(Mode));
                OnPropertyChanged(nameof(IsAutoMode));
                OnPropertyChanged(nameof(IsManualMode));
                OnPropertyChanged(nameof(IsCurveMode));
            }
            _onConfigChanged?.Invoke(this);
        });

        BeginRenameCommand = new RelayCommand(() =>
        {
            RenameDraft = HasCustomName ? _customName! : DisplayLabel;
            IsRenaming = true;
        });
        CommitRenameCommand = new RelayCommand(() =>
        {
            var cleaned = string.IsNullOrWhiteSpace(RenameDraft) ? null : RenameDraft.Trim();
            CustomName = cleaned;
            IsRenaming = false;
            _onRenamed?.Invoke(this, cleaned);
        });
        CancelRenameCommand = new RelayCommand(() => IsRenaming = false);
        ResetNameCommand = new RelayCommand(() =>
        {
            CustomName = null;
            IsRenaming = false;
            _onRenamed?.Invoke(this, null);
        });
        HideFanCommand = new RelayCommand(() => _onHiddenChanged?.Invoke(this, true));
    }

    public void SetCustomNameSilently(string? customName)
    {
        _customName = string.IsNullOrWhiteSpace(customName) ? null : customName.Trim();
        OnPropertyChanged(nameof(CustomName));
        OnPropertyChanged(nameof(DisplayLabel));
        OnPropertyChanged(nameof(HasCustomName));
    }

    public void SetRoleSilently(FanRole role)
    {
        _role = role;
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(EffectiveCategory));
        OnPropertyChanged(nameof(DisplayLabel));
        OnPropertyChanged(nameof(TargetReadout));
    }

    public void ApplyPeerConfigSilently(FanChannelViewModel source)
    {
        _sensorSource = source.SensorSource;
        _preset = source.Preset;
        _mode = source.Mode;
        _manualSpeedPercent = source.ManualSpeedPercent;
        _hysteresisC = source.HysteresisC;
        _responseSeconds = source.ResponseSeconds;
        _curvePoints = source.CurvePoints.Select(p => p.Clone()).ToList();

        OnPropertyChanged(nameof(SensorSource));
        OnPropertyChanged(nameof(Preset));
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsAutoMode));
        OnPropertyChanged(nameof(IsManualMode));
        OnPropertyChanged(nameof(IsCurveMode));
        OnPropertyChanged(nameof(ManualSpeedPercent));
        OnPropertyChanged(nameof(HysteresisC));
        OnPropertyChanged(nameof(ResponseSeconds));
        OnPropertyChanged(nameof(CurvePoints));
    }

    public void UpdateFromState(FanChannelState state)
    {
        var oldCanEdit = CanEdit;
        if (!string.Equals(Name, state.Name, StringComparison.Ordinal))
        {
            Name = state.Name;
            OnPropertyChanged(nameof(Name));
        }
        if (!string.Equals(ShortLabel, state.ShortLabel, StringComparison.Ordinal))
        {
            ShortLabel = state.ShortLabel;
            OnPropertyChanged(nameof(ShortLabel));
            OnPropertyChanged(nameof(DisplayLabel));
        }
        HasRpmSensor = state.HasRpmSensor;
        HasControlInterface = state.HasControlInterface;
        IsAvailable = state.IsAvailable;
        IsControllable = state.IsControllable;
        Rpm = state.Rpm.HasValue ? Math.Round(state.Rpm.Value, 0) : null;
        Percent = state.Percent.HasValue ? Math.Round(state.Percent.Value, 0) : null;
        if (oldCanEdit != CanEdit)
            OnPropertyChanged(nameof(CanEdit));
    }

    public FanChannelConfig ToConfig() => new()
    {
        FanId = Id,
        DisplayName = _customName ?? string.Empty,
        Mode = Mode,
        ManualSpeedPercent = ManualSpeedPercent,
        SensorSource = SensorSource,
        Preset = Preset,
        HysteresisC = HysteresisC,
        ResponseSeconds = ResponseSeconds,
        MinSafePercent = MinSafePercent,
        SyncWithGroup = SyncWithGroup,
        CurvePoints = CurvePoints.Select(p => p.Clone()).ToList()
    };

    /// <summary>
    /// Lightweight config view for periodic safety evaluation without cloning CurvePoints every tick.
    /// </summary>
    public FanChannelConfig ToConfigForTick() => new()
    {
        FanId = Id,
        DisplayName = _customName ?? string.Empty,
        Mode = Mode,
        ManualSpeedPercent = ManualSpeedPercent,
        SensorSource = SensorSource,
        Preset = Preset,
        HysteresisC = HysteresisC,
        ResponseSeconds = ResponseSeconds,
        MinSafePercent = MinSafePercent,
        SyncWithGroup = SyncWithGroup,
        CurvePoints = _curvePoints
    };

    public void ApplyConfig(FanChannelConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.DisplayName) && string.IsNullOrWhiteSpace(_customName))
        {
            _customName = config.DisplayName.Trim();
            OnPropertyChanged(nameof(CustomName));
            OnPropertyChanged(nameof(DisplayLabel));
            OnPropertyChanged(nameof(HasCustomName));
        }

        _preset = config.Preset;
        _sensorSource = config.SensorSource;
        _manualSpeedPercent = Math.Clamp(config.ManualSpeedPercent, 0, 100);
        _hysteresisC = config.HysteresisC;
        _responseSeconds = config.ResponseSeconds;
        _minSafePercent = Math.Clamp(config.MinSafePercent, 0, 100);
        _syncWithGroup = config.SyncWithGroup;
        _curvePoints = FanCurveEngine.Normalize(config.CurvePoints);
        _mode = config.Mode;

        OnPropertyChanged(nameof(Preset));
        OnPropertyChanged(nameof(SensorSource));
        OnPropertyChanged(nameof(ManualSpeedPercent));
        OnPropertyChanged(nameof(HysteresisC));
        OnPropertyChanged(nameof(ResponseSeconds));
        OnPropertyChanged(nameof(MinSafePercent));
        OnPropertyChanged(nameof(SyncWithGroup));
        OnPropertyChanged(nameof(CurvePoints));
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsAutoMode));
        OnPropertyChanged(nameof(IsManualMode));
        OnPropertyChanged(nameof(IsCurveMode));
    }

    public void ApplyPreset(SmartPreset preset, double turboCeilingPercent, double minCpuSafePercent)
    {
        if (!CanEdit) return;
        _preset = preset;
        _mode = FanControlMode.Curve;
        _curvePoints = FanCurveEngine.CreatePresetCurve(preset, EffectiveCategory, turboCeilingPercent, minCpuSafePercent);

        OnPropertyChanged(nameof(Preset));
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsAutoMode));
        OnPropertyChanged(nameof(IsManualMode));
        OnPropertyChanged(nameof(IsCurveMode));
        OnPropertyChanged(nameof(CurvePoints));
        _onConfigChanged?.Invoke(this);
    }
}
