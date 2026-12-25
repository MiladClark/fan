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

    private bool _isAvailable;
    private bool _isControllable;
    private double? _rpm;
    private double? _percent;
    private double? _currentTempC;
    private double? _targetPercent;
    private bool _isFailSafeActive;
    private bool _isTesting;
    private string _statusBadge = "AUTO";

    private FanRole _role = FanRole.Auto;
    private FanControlMode _mode = FanControlMode.Auto;
    private double _manualSpeedPercent = 40;
    private SensorSource _sensorSource = SensorSource.Auto;
    private SmartPreset _preset = SmartPreset.Balanced;
    private double _hysteresisC = 3.0;
    private double _responseSeconds = 1.5;
    private List<CurvePoint> _curvePoints = new();

    public string Id { get; }
    public string Name { get; private set; }
    public string ShortLabel { get; private set; }
    public FanCategory Category { get; }
    public int Index { get; }
    public bool IsMotherboardFan => Category != FanCategory.Gpu;

    public FanCategory EffectiveCategory => Role switch
    {
        FanRole.Cpu => FanCategory.Cpu,
        FanRole.Pump => FanCategory.Pump,
        FanRole.Case => FanCategory.Case,
        _ => Category
    };

    public string DisplayLabel => Role switch
    {
        FanRole.Cpu => $"CPU · {ShortLabel}",
        FanRole.Pump => $"PUMP · {ShortLabel}",
        FanRole.Fixed => $"FIXED · {ShortLabel}",
        _ => ShortLabel
    };

    public bool IsAvailable { get => _isAvailable; set { if (SetProperty(ref _isAvailable, value)) OnPropertyChanged(nameof(CanEdit)); } }
    public bool IsControllable { get => _isControllable; set { if (SetProperty(ref _isControllable, value)) OnPropertyChanged(nameof(CanEdit)); } }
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

    public string TargetReadout =>
        IsTesting ? "TGT: 90% (TEST)" :
        Role == FanRole.Fixed ? "FIXED (SKIP)" :
        TargetPercent.HasValue ? $"TGT: {TargetPercent.Value:0}%" : "TGT: AUTO";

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

    public double HysteresisC
    {
        get => _hysteresisC;
        set => SetProperty(ref _hysteresisC, Math.Clamp(value, 0, 15));
    }

    public double ResponseSeconds
    {
        get => _responseSeconds;
        set => SetProperty(ref _responseSeconds, Math.Clamp(value, 0.2, 10.0));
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

    public bool CanEdit => IsAvailable && IsControllable;
    public ICommand ResetDefaultCommand { get; }
    public ICommand CopyToGroupCommand { get; }
    public ICommand TestPulseCommand { get; }
    public ICommand ApplyCurveChangedCommand { get; }

    public FanChannelViewModel(
        FanChannelState state,
        Action<FanChannelViewModel>? onConfigChanged = null,
        Action<FanChannelViewModel>? onCopyToGroup = null,
        Action<FanChannelViewModel>? onRoleChanged = null,
        Action<FanChannelViewModel>? onTestPulse = null)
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
        _curvePoints = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, state.Category);

        UpdateFromState(state);

        ResetDefaultCommand = new RelayCommand(() =>
        {
            Preset = SmartPreset.Balanced;
            CurvePoints = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, EffectiveCategory);
        });

        CopyToGroupCommand = new RelayCommand(() => _onCopyToGroup?.Invoke(this));
        TestPulseCommand = new RelayCommand(() => _onTestPulse?.Invoke(this));
        ApplyCurveChangedCommand = new RelayCommand(() =>
        {
            Preset = SmartPreset.Custom;
            _onConfigChanged?.Invoke(this);
        });
    }

    public void SetRoleSilently(FanRole role)
    {
        _role = role;
        OnPropertyChanged(nameof(Role));
        OnPropertyChanged(nameof(EffectiveCategory));
        OnPropertyChanged(nameof(DisplayLabel));
        OnPropertyChanged(nameof(TargetReadout));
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
        DisplayName = Name,
        Mode = Mode,
        ManualSpeedPercent = ManualSpeedPercent,
        SensorSource = SensorSource,
        Preset = Preset,
        HysteresisC = HysteresisC,
        ResponseSeconds = ResponseSeconds,
        CurvePoints = CurvePoints.Select(p => p.Clone()).ToList()
    };

    /// <summary>
    /// Lightweight config view for periodic safety evaluation without cloning CurvePoints every tick.
    /// </summary>
    public FanChannelConfig ToConfigForTick() => new()
    {
        FanId = Id,
        DisplayName = Name,
        Mode = Mode,
        ManualSpeedPercent = ManualSpeedPercent,
        SensorSource = SensorSource,
        Preset = Preset,
        HysteresisC = HysteresisC,
        ResponseSeconds = ResponseSeconds,
        CurvePoints = _curvePoints
    };

    public void ApplyConfig(FanChannelConfig config)
    {
        _preset = config.Preset;
        _sensorSource = config.SensorSource;
        _manualSpeedPercent = Math.Clamp(config.ManualSpeedPercent, 0, 100);
        _hysteresisC = config.HysteresisC;
        _responseSeconds = config.ResponseSeconds;
        _curvePoints = FanCurveEngine.Normalize(config.CurvePoints);
        _mode = config.Mode;

        OnPropertyChanged(nameof(Preset));
        OnPropertyChanged(nameof(SensorSource));
        OnPropertyChanged(nameof(ManualSpeedPercent));
        OnPropertyChanged(nameof(HysteresisC));
        OnPropertyChanged(nameof(ResponseSeconds));
        OnPropertyChanged(nameof(CurvePoints));
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsAutoMode));
        OnPropertyChanged(nameof(IsManualMode));
        OnPropertyChanged(nameof(IsCurveMode));
    }

    public void ApplyPreset(SmartPreset preset)
    {
        if (!CanEdit) return;
        Preset = preset;
        Mode = FanControlMode.Curve;
        CurvePoints = FanCurveEngine.CreatePresetCurve(preset, EffectiveCategory);
    }
}
