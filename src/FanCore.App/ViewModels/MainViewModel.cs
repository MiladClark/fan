using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using FanCore.App.Services;
using FanCore.Core.Models;
using FanCore.Core.Services;
using Microsoft.Win32;

namespace FanCore.App.ViewModels;

public sealed class HiddenFanEntry
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
}

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int SparklineHistoryCapacity = 40;

    private readonly IHardwareMonitorService _hardware;
    private readonly SettingsStore _settingsStore;
    private readonly FanSafetyController _safety = new();
    private readonly FanPresenceTracker _presence = new();
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly Action<double?, double?, bool>? _onTrayUpdate;
    private readonly Action<IReadOnlyList<FanProfile>, int>? _onProfilesChanged;
    private readonly Action<bool>? _onLanguageChanged;
    private readonly Dictionary<string, (bool Software, double Percent)> _lastSentControl = new(StringComparer.OrdinalIgnoreCase);

    private HardwareSnapshot? _lastSnapshot;
    private string? _testFanId;
    private DateTimeOffset _testUntil;
    private DateTimeOffset _lastTick = DateTimeOffset.Now;
    private bool _isUiVisible = true;
    private bool _isPolling;
    private bool _hasUnsavedChanges;
    private bool _isSuppressingConfigSave;
    private bool _wasFailSafeActive;
    private bool _disposed;

    private AppSettings _settings;

    // GPU telemetry
    private bool _gpuAvailable = true;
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
    private bool _cpuAvailable = true;
    private string _cpuName = "CPU";
    private double? _cpuTempC;
    private double? _cpuLoadPercent;
    private double? _cpuClockGHz;
    private double? _cpuPowerWatts;
    private double? _cpuVoltageV;

    // RAM telemetry
    private bool _ramAvailable = true;
    private double? _ramUsedGb;
    private double? _ramTotalGb;
    private double? _ramLoadPercent;
    private double? _ramSpeedMHz;

    // Motherboard / Storage telemetry
    private bool _moboAvailable = true;
    private string _moboName = "Motherboard";
    private double? _moboTempC;
    private double? _vrmTempC;
    private double? _chipsetTempC;
    private double? _nvmeTempC;

    // UI state
    private string _statusMessage = "READY";
    private string? _driverWarning;
    private bool _isSimulated;
    private bool _isFailSafeActive;
    private int _activeProfileSlot = 1;
    private string _activeGlobalPreset = "Auto";
    private string _activePage = "Dashboard";
    private bool _isSettingsOpen;
    private bool _isAutoTuneOpen;
    private bool _isStartupEnabled;

    // Rename state for Profiles & Sections
    private int _editingProfileSlot;
    private string _profileRenameDraft = string.Empty;
    private string? _editingSectionKey;
    private string _sectionRenameDraft = string.Empty;

    // Auto-Curve generator parameters
    private double _autoIdleTemp = 32;
    private double _autoMaxTemp = 78;
    private double _autoMinSpeed = 30;
    private double _autoMaxSpeed = 90;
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
    public ObservableCollection<HiddenFanEntry> HiddenFans { get; } = new();
    public ObservableCollection<double> RamHistory { get; } = new();
    public ObservableCollection<double> GpuTempHistory { get; } = new();
    public ObservableCollection<double> CpuTempHistory { get; } = new();
    public ObservableCollection<TempReading> ExtraTemperatures { get; } = new();
    public ObservableCollection<TempReading> StorageTemps { get; } = new();

    public Array SensorSources { get; } = Enum.GetValues(typeof(SensorSource));
    public Array FanRoles { get; } = Enum.GetValues(typeof(FanRole));

    public IReadOnlyList<FanProfile> ProfilesSnapshot => _settings.Profiles;

    public bool IsPersian => string.Equals(_settings.Language, "fa", StringComparison.OrdinalIgnoreCase);
    public bool IsDarkTheme => !string.Equals(_settings.Theme, "light", StringComparison.OrdinalIgnoreCase);
    public string ThemeKey => _settings.Theme;
    public FlowDirection UiFlowDirection => IsPersian ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public string ActivePage
    {
        get => _activePage;
        set
        {
            if (SetProperty(ref _activePage, value))
            {
                OnPropertyChanged(nameof(IsDashboardPage));
                OnPropertyChanged(nameof(IsFansPage));
                OnPropertyChanged(nameof(IsSettingsPage));
                if (value == "Settings")
                {
                    _isStartupEnabled = StartupManager.IsEnabled();
                    _settings.StartWithWindows = _isStartupEnabled;
                    OnPropertyChanged(nameof(StartWithWindows));
                }
            }
        }
    }

    public bool IsDashboardPage { get => ActivePage == "Dashboard"; set { if (value) ActivePage = "Dashboard"; } }
    public bool IsFansPage { get => ActivePage == "Fans"; set { if (value) ActivePage = "Fans"; } }
    public bool IsSettingsPage { get => ActivePage == "Settings"; set { if (value) ActivePage = "Settings"; } }

    // Localized crisp labels (EN / FA)
    public string LblNavDashboard => IsPersian ? "داشبورد" : "Dashboard";
    public string LblNavFans => IsPersian ? "فن‌ها" : "Fans";
    public string LblNavSettings => IsPersian ? "تنظیمات" : "Settings";
    public string LblAutoCurve => IsPersian ? "منحنی خودکار" : "AUTO-CURVE";
    public string LblAllAuto => IsPersian ? "همه خودکار" : "ALL AUTO";
    public string LblSettingsTitle => IsPersian ? "تنظیمات و ایمنی" : "SETTINGS & SAFETY";
    public string LblPollRate => IsPersian ? "نرخ به‌روزرسانی" : "POLL RATE";
    public string LblMinToTray => IsPersian ? "بستن پنجره به کنار ساعت (Tray)" : "Minimize to tray on close";
    public string LblStartWithWin => IsPersian ? "اجرای خودکار با ویندوز (Task Scheduler)" : "Start with Windows (Task Scheduler)";
    public string LblStartMinimized => IsPersian ? "شروع مخفی در System Tray" : "Start minimized to tray";
    public string LblAutoSave => IsPersian ? "ذخیره خودکار تغییرات" : "Auto-save profile changes";
    public string LblHideUnavail => IsPersian ? "مخفی کردن فن‌های خاموش / ناموجود" : "Hide off / disconnected fans";
    public string LblIncludeCase => IsPersian ? "شامل کردن فن‌های کیس در پریست‌های بالا" : "Include CASE fans in global presets";
    public string LblDemoMode => IsPersian ? "حالت دمو / شبیه‌ساز (پس از راه‌اندازی مجدد)" : "Demo / simulation mode (restart required)";
    public string LblFailSafe => IsPersian ? "قفل ایمنی ۱۰۰٪ در دمای بحرانی" : "Fail-Safe 100% on critical temp";
    public string LblEnforceMinCpu => IsPersian ? "حداقل سرعت ایمن برای فن CPU" : "Enforce minimum CPU fan %";
    public string LblTurboCeiling => IsPersian ? "سقف سرعت حالت توربو" : "TURBO CEILING";
    public string LblHiddenFans => IsPersian ? "فن‌های مخفی‌شده دستی" : "HIDDEN FANS";
    public string LblRescan => IsPersian ? "اسکن مجدد" : "RESCAN";
    public string LblExport => IsPersian ? "خروجی JSON" : "EXPORT";
    public string LblImport => IsPersian ? "ورودی JSON" : "IMPORT";
    public string LblResetAll => IsPersian ? "بازنشانی" : "RESET";
    public string LblOpenLog => IsPersian ? "لاگ خطاها" : "LOG";
    public string LblSaveTooltip => IsPersian ? "ذخیره پروفایل" : "Save Profile";
    public string LblLoadTooltip => IsPersian ? "بارگذاری پروفایل" : "Load Profile";
    public string LblZeroTooltip => IsPersian ? "خاموش در دمای پایین برای GPU/کیس (CPU ایمن)" : "Zero-RPM on GPU/Case (safe curve on CPU/PUMP)";
    public string LblTurboTooltip => IsPersian ? "سرعت فوری توربو (پیش‌فرض ۹۰٪، در دمای بحرانی ۱۰۰٪)" : "Immediate Turbo speed (default 90%, 100% at critical temp)";
    public string AutoTuneApplyLabel => IsPersian
        ? $"اعمال ({GetPresetTargets().Count} فن)"
        : $"APPLY ({GetPresetTargets().Count} FANS)";

    // Section titles (with Rename support)
    public string GpuSectionTitle => _settings.GetSectionName("gpu", "GPU");
    public string CpuSectionTitle => _settings.GetSectionName("cpu", "CPU");
    public string RamSectionTitle => _settings.GetSectionName("ram", "RAM");
    public string BoardSectionTitle => _settings.GetSectionName("board", "BOARD");

    public bool IsEditingGpuTitle => _editingSectionKey == "gpu";
    public bool IsEditingCpuTitle => _editingSectionKey == "cpu";
    public bool IsEditingRamTitle => _editingSectionKey == "ram";
    public bool IsEditingBoardTitle => _editingSectionKey == "board";

    public string SectionRenameDraft
    {
        get => _sectionRenameDraft;
        set => SetProperty(ref _sectionRenameDraft, value);
    }

    // Profile labels (with Rename support)
    public string Profile1Name => GetProfileDisplayName(1);
    public string Profile2Name => GetProfileDisplayName(2);
    public string Profile3Name => GetProfileDisplayName(3);

    public bool IsEditingProfile1 => _editingProfileSlot == 1;
    public bool IsEditingProfile2 => _editingProfileSlot == 2;
    public bool IsEditingProfile3 => _editingProfileSlot == 3;
    public bool IsEditingAnyProfile => _editingProfileSlot > 0;

    public string ProfileRenameDraft
    {
        get => _profileRenameDraft;
        set => SetProperty(ref _profileRenameDraft, value);
    }

    public bool IncludeCaseFansInGlobalPresets
    {
        get => _settings.IncludeCaseFansInGlobalPresets;
        set
        {
            if (_settings.IncludeCaseFansInGlobalPresets != value)
            {
                _settings.IncludeCaseFansInGlobalPresets = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AutoTuneApplyLabel));
                SaveSettings();
            }
        }
    }

    public bool GpuAvailable { get => _gpuAvailable; set => SetProperty(ref _gpuAvailable, value); }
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

    public bool CpuAvailable { get => _cpuAvailable; set => SetProperty(ref _cpuAvailable, value); }
    public string CpuName { get => _cpuName; set => SetProperty(ref _cpuName, value); }
    public double? CpuTempC { get => _cpuTempC; set => SetProperty(ref _cpuTempC, value); }
    public double? CpuLoadPercent { get => _cpuLoadPercent; set => SetProperty(ref _cpuLoadPercent, value); }
    public double? CpuClockGHz { get => _cpuClockGHz; set => SetProperty(ref _cpuClockGHz, value); }
    public double? CpuPowerWatts { get => _cpuPowerWatts; set => SetProperty(ref _cpuPowerWatts, value); }
    public double? CpuVoltageV { get => _cpuVoltageV; set => SetProperty(ref _cpuVoltageV, value); }

    public bool RamAvailable { get => _ramAvailable; set => SetProperty(ref _ramAvailable, value); }
    public double? RamUsedGb { get => _ramUsedGb; set => SetProperty(ref _ramUsedGb, value); }
    public double? RamTotalGb { get => _ramTotalGb; set => SetProperty(ref _ramTotalGb, value); }
    public double? RamLoadPercent { get => _ramLoadPercent; set => SetProperty(ref _ramLoadPercent, value); }
    public double? RamSpeedMHz { get => _ramSpeedMHz; set => SetProperty(ref _ramSpeedMHz, value); }

    public bool MoboAvailable { get => _moboAvailable; set => SetProperty(ref _moboAvailable, value); }
    public string MoboName { get => _moboName; set => SetProperty(ref _moboName, value); }
    public double? MoboTempC { get => _moboTempC; set => SetProperty(ref _moboTempC, value); }
    public double? VrmTempC { get => _vrmTempC; set => SetProperty(ref _vrmTempC, value); }
    public double? ChipsetTempC { get => _chipsetTempC; set => SetProperty(ref _chipsetTempC, value); }
    public double? NvmeTempC { get => _nvmeTempC; set => SetProperty(ref _nvmeTempC, value); }
    public bool HasExtraTemps => ExtraTemperatures.Count > 0;
    public bool HasHiddenFans => HiddenFans.Count > 0;
    public bool HasNoVisibleFans => VisibleFans.Count == 0;

    public bool GpuFan1Active { get => _gpuFan1Active; set => SetProperty(ref _gpuFan1Active, value); }
    public bool GpuFan2Active { get => _gpuFan2Active; set => SetProperty(ref _gpuFan2Active, value); }
    public bool GpuFan3Active { get => _gpuFan3Active; set => SetProperty(ref _gpuFan3Active, value); }
    public double GpuFan1Rpm { get => _gpuFan1Rpm; set => SetProperty(ref _gpuFan1Rpm, value); }
    public double GpuFan2Rpm { get => _gpuFan2Rpm; set => SetProperty(ref _gpuFan2Rpm, value); }
    public double GpuFan3Rpm { get => _gpuFan3Rpm; set => SetProperty(ref _gpuFan3Rpm, value); }

    public string StatusMessage { get => _statusMessage; set => SetProperty(ref _statusMessage, value); }
    public string? DriverWarning
    {
        get => _driverWarning;
        private set
        {
            if (SetProperty(ref _driverWarning, value))
                OnPropertyChanged(nameof(HasDriverWarning));
        }
    }
    public bool HasDriverWarning => !string.IsNullOrWhiteSpace(_driverWarning);
    public bool IsSimulated { get => _isSimulated; set => SetProperty(ref _isSimulated, value); }
    public bool IsFailSafeActive { get => _isFailSafeActive; set => SetProperty(ref _isFailSafeActive, value); }
    public bool HasUnsavedChanges { get => _hasUnsavedChanges; set => SetProperty(ref _hasUnsavedChanges, value); }

    public string ActiveGlobalPreset
    {
        get => _activeGlobalPreset;
        private set
        {
            if (SetProperty(ref _activeGlobalPreset, value))
            {
                OnPropertyChanged(nameof(IsPresetZero));
                OnPropertyChanged(nameof(IsPresetSilent));
                OnPropertyChanged(nameof(IsPresetBalanced));
                OnPropertyChanged(nameof(IsPresetTurbo));
                OnPropertyChanged(nameof(IsPresetAllAuto));
            }
        }
    }

    public bool IsPresetZero => ActiveGlobalPreset == "ZeroRpm";
    public bool IsPresetSilent => ActiveGlobalPreset == "Silent";
    public bool IsPresetBalanced => ActiveGlobalPreset == "Balanced";
    public bool IsPresetTurbo => ActiveGlobalPreset == "Turbo";
    public bool IsPresetAllAuto => ActiveGlobalPreset == "Auto";

    public bool IsRefresh500 => RefreshIntervalMs == 500;
    public bool IsRefresh1000 => RefreshIntervalMs == 1000;
    public bool IsRefresh2000 => RefreshIntervalMs == 2000;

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

    public bool IsProfile1 { get => ActiveProfileSlot == 1; set { if (value && ActiveProfileSlot != 1) LoadProfile(1); } }
    public bool IsProfile2 { get => ActiveProfileSlot == 2; set { if (value && ActiveProfileSlot != 2) LoadProfile(2); } }
    public bool IsProfile3 { get => ActiveProfileSlot == 3; set { if (value && ActiveProfileSlot != 3) LoadProfile(3); } }

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            if (SetProperty(ref _isSettingsOpen, value) && value)
            {
                // Re-sync real Windows Task Scheduler status whenever Settings opens.
                _isStartupEnabled = StartupManager.IsEnabled();
                _settings.StartWithWindows = _isStartupEnabled;
                OnPropertyChanged(nameof(StartWithWindows));
            }
        }
    }

    public bool IsAutoTuneOpen
    {
        get => _isAutoTuneOpen;
        set
        {
            if (SetProperty(ref _isAutoTuneOpen, value) && value)
            {
                OnPropertyChanged(nameof(AutoTuneApplyLabel));
            }
        }
    }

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
                OnPropertyChanged(nameof(IsRefresh500));
                OnPropertyChanged(nameof(IsRefresh1000));
                OnPropertyChanged(nameof(IsRefresh2000));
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
        get => _isStartupEnabled;
        set
        {
            var result = StartupManager.SetEnabled(value, _settings.StartMinimizedToTray);
            _isStartupEnabled = result.IsEnabled;
            _settings.StartWithWindows = result.IsEnabled;
            OnPropertyChanged();
            SaveSettings();
            StatusMessage = result.Message;
        }
    }

    public bool StartMinimizedToTray
    {
        get => _settings.StartMinimizedToTray;
        set
        {
            if (_settings.StartMinimizedToTray != value)
            {
                _settings.StartMinimizedToTray = value;
                OnPropertyChanged();
                if (_isStartupEnabled)
                {
                    var result = StartupManager.SetEnabled(true, value);
                    StatusMessage = result.Message;
                }
                SaveSettings();
            }
        }
    }

    public bool AutoSaveChanges
    {
        get => _settings.AutoSaveChanges;
        set
        {
            _settings.AutoSaveChanges = value;
            OnPropertyChanged();
            if (value && HasUnsavedChanges)
                SaveActiveProfile();
            else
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

    public bool PreferSimulationMode
    {
        get => _settings.PreferSimulationMode;
        set
        {
            _settings.PreferSimulationMode = value;
            OnPropertyChanged();
            SaveSettings();
            StatusMessage = "Restart FanCore to apply Demo Mode change";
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

    public double TurboSpeedPercent
    {
        get => _settings.TurboSpeedPercent;
        set
        {
            var clamped = Math.Round(Math.Clamp(value, 60, 100), 0);
            if (Math.Abs(_settings.TurboSpeedPercent - clamped) >= 0.5)
            {
                _settings.TurboSpeedPercent = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TurboButtonLabel));
                // Re-scale Auto-Curve max suggestion cleanly and update preset-bound fans
                if (_autoMaxSpeed > clamped) AutoMaxSpeed = clamped;
                foreach (var fan in AllFans.Where(f => f.CanEdit && f.Mode == FanControlMode.Curve &&
                                                       f.Preset is SmartPreset.ZeroRpm or SmartPreset.Silent or SmartPreset.Balanced or SmartPreset.Turbo))
                {
                    fan.ApplyPreset(fan.Preset, clamped, _settings.MinimumCpuFanPercent);
                }
                SaveSettings();
                StatusMessage = $"TURBO BASELINE → {clamped:0}% (presets rescaled)";
            }
        }
    }

    public string TurboButtonLabel => $"TURBO {TurboSpeedPercent:0}%";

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

    // Auto-Curve generator bindings (with mutual bounds validation)
    public double AutoIdleTemp
    {
        get => _autoIdleTemp;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 0), 20, Math.Min(65, _autoMaxTemp - 15));
            SetProperty(ref _autoIdleTemp, clamped);
        }
    }

    public double AutoMaxTemp
    {
        get => _autoMaxTemp;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 0), Math.Max(50, _autoIdleTemp + 15), 95);
            SetProperty(ref _autoMaxTemp, clamped);
        }
    }

    public double AutoMinSpeed
    {
        get => _autoMinSpeed;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 0), 0, Math.Min(70, _autoMaxSpeed - 10));
            SetProperty(ref _autoMinSpeed, clamped);
        }
    }

    public double AutoMaxSpeed
    {
        get => _autoMaxSpeed;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 0), Math.Max(50, _autoMinSpeed + 10), 100);
            SetProperty(ref _autoMaxSpeed, clamped);
        }
    }

    public bool AutoZeroRpm { get => _autoZeroRpm; set => SetProperty(ref _autoZeroRpm, value); }

    public ICommand SaveProfileCommand { get; }
    public ICommand LoadProfileCommand { get; }
    public ICommand ApplyGlobalPresetCommand { get; }
    public ICommand RestoreAllAutoCommand { get; }
    public ICommand ToggleSettingsCommand { get; }
    public ICommand ToggleAutoTuneCommand { get; }
    public ICommand CloseOverlaysCommand { get; }
    public ICommand ApplyAutoTuneCommand { get; }
    public ICommand SetRefreshCommand { get; }
    public ICommand ToggleLanguageCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand RescanHardwareCommand { get; }
    public ICommand ExportSettingsCommand { get; }
    public ICommand ImportSettingsCommand { get; }
    public ICommand ResetAllSettingsCommand { get; }
    public ICommand OpenLogCommand { get; }
    public ICommand ShowDiagnosticsCommand { get; }
    public ICommand OpenPawnIoPageCommand { get; }
    public ICommand UnhideFanCommand { get; }
    public ICommand UnhideAllFansCommand { get; }
    public ICommand BeginProfileRenameCommand { get; }
    public ICommand CommitProfileRenameCommand { get; }
    public ICommand CancelProfileRenameCommand { get; }
    public ICommand BeginSectionRenameCommand { get; }
    public ICommand CommitSectionRenameCommand { get; }
    public ICommand CancelSectionRenameCommand { get; }

    public MainViewModel(
        IHardwareMonitorService hardware,
        SettingsStore settingsStore,
        Action<double?, double?, bool>? onTrayUpdate = null,
        Action<IReadOnlyList<FanProfile>, int>? onProfilesChanged = null,
        Action<bool>? onLanguageChanged = null)
    {
        _hardware = hardware;
        _settingsStore = settingsStore;
        _onTrayUpdate = onTrayUpdate;
        _onProfilesChanged = onProfilesChanged;
        _onLanguageChanged = onLanguageChanged;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _settings = _settingsStore.Load();
        _activeProfileSlot = _settings.ActiveProfileSlot;
        _autoMaxSpeed = Math.Round(_settings.TurboSpeedPercent, 0);
        _isSimulated = _hardware.IsSimulated;
        _statusMessage = _hardware.StatusMessage;
        _driverWarning = _hardware.WarningMessage;
        _isStartupEnabled = StartupManager.IsEnabled();
        _settings.StartWithWindows = _isStartupEnabled;

        SaveProfileCommand = new RelayCommand(SaveActiveProfile);
        LoadProfileCommand = new RelayCommand(() => LoadProfile(ActiveProfileSlot));
        ApplyGlobalPresetCommand = new RelayCommand(param =>
        {
            if (param is string name && Enum.TryParse<SmartPreset>(name, ignoreCase: true, out var preset))
                ApplyGlobalPreset(preset);
        });
        RestoreAllAutoCommand = new RelayCommand(RestoreAllAuto);
        ToggleSettingsCommand = new RelayCommand(() => { IsAutoTuneOpen = false; ActivePage = ActivePage == "Settings" ? "Dashboard" : "Settings"; });
        ToggleAutoTuneCommand = new RelayCommand(() => { IsSettingsOpen = false; IsAutoTuneOpen = !IsAutoTuneOpen; });
        CloseOverlaysCommand = new RelayCommand(() =>
        {
            IsSettingsOpen = false;
            IsAutoTuneOpen = false;
            CancelProfileRename();
            CancelSectionRename();
        });
        ApplyAutoTuneCommand = new RelayCommand(ApplyAutoTuneCurveToAll);
        SetRefreshCommand = new RelayCommand(param =>
        {
            if (param is string ms && int.TryParse(ms, out var parsed))
                RefreshIntervalMs = parsed;
        });
        ToggleLanguageCommand = new RelayCommand(ToggleLanguage);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        RescanHardwareCommand = new RelayCommand(RescanHardware);
        ExportSettingsCommand = new RelayCommand(ExportSettings);
        ImportSettingsCommand = new RelayCommand(ImportSettings);
        ResetAllSettingsCommand = new RelayCommand(ResetAllSettings);
        OpenLogCommand = new RelayCommand(OpenLogFile);
        ShowDiagnosticsCommand = new RelayCommand(ShowDiagnosticsReport);
        OpenPawnIoPageCommand = new RelayCommand(OpenPawnIoPage);
        UnhideFanCommand = new RelayCommand(param =>
        {
            if (param is string fanId) SetFanHidden(fanId, false);
        });
        UnhideAllFansCommand = new RelayCommand(UnhideAllFans);
        BeginProfileRenameCommand = new RelayCommand(param =>
        {
            if (param is string s && int.TryParse(s, out var slot))
                BeginProfileRename(slot);
            else
                BeginProfileRename(ActiveProfileSlot);
        });
        CommitProfileRenameCommand = new RelayCommand(CommitProfileRename);
        CancelProfileRenameCommand = new RelayCommand(CancelProfileRename);
        BeginSectionRenameCommand = new RelayCommand(param =>
        {
            if (param is string key) BeginSectionRename(key);
        });
        CommitSectionRenameCommand = new RelayCommand(CommitSectionRename);
        CancelSectionRenameCommand = new RelayCommand(CancelSectionRename);

        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(_settings.RefreshIntervalMs)
        };
        _timer.Tick += (_, _) => RequestPoll();

        // Synchronous initial read so first frame has real telemetry immediately.
        var initialSnap = _hardware.ReadSnapshot();
        ApplySnapshot(initialSnap, DateTimeOffset.Now, 1.0);
        LoadProfile(ActiveProfileSlot, saveSelection: false);
        _timer.Start();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || _disposed) return;

        _dispatcher.BeginInvoke(() =>
        {
            AppLogger.Info("System resumed from sleep — clearing PWM cache and re-applying curves.");
            _lastSentControl.Clear();
            _safety.ResetState();
            _presence.Reset();
            RequestPoll(force: true);
        });
    }

    private string GetProfileDisplayName(int slot)
    {
        var p = _settings.GetProfile(slot);
        return string.IsNullOrWhiteSpace(p.Name) ? slot.ToString() : p.Name.Trim();
    }

    private void BeginProfileRename(int slot)
    {
        _editingProfileSlot = Math.Clamp(slot, 1, 3);
        ProfileRenameDraft = GetProfileDisplayName(_editingProfileSlot);
        RaiseProfileRenameProps();
    }

    private void CommitProfileRename()
    {
        if (_editingProfileSlot is < 1 or > 3) return;
        var profile = _settings.GetProfile(_editingProfileSlot);
        profile.Name = string.IsNullOrWhiteSpace(ProfileRenameDraft)
            ? _editingProfileSlot.ToString()
            : ProfileRenameDraft.Trim();
        _editingProfileSlot = 0;
        RaiseProfileRenameProps();
        OnPropertyChanged(nameof(Profile1Name));
        OnPropertyChanged(nameof(Profile2Name));
        OnPropertyChanged(nameof(Profile3Name));
        SaveSettings();
        _onProfilesChanged?.Invoke(_settings.Profiles, ActiveProfileSlot);
        StatusMessage = $"PROFILE {profile.Slot} → {profile.Name}";
    }

    private void CancelProfileRename()
    {
        if (_editingProfileSlot == 0) return;
        _editingProfileSlot = 0;
        RaiseProfileRenameProps();
    }

    private void RaiseProfileRenameProps()
    {
        OnPropertyChanged(nameof(IsEditingProfile1));
        OnPropertyChanged(nameof(IsEditingProfile2));
        OnPropertyChanged(nameof(IsEditingProfile3));
        OnPropertyChanged(nameof(IsEditingAnyProfile));
    }

    private void BeginSectionRename(string key)
    {
        _editingSectionKey = key;
        SectionRenameDraft = key switch
        {
            "gpu" => GpuSectionTitle,
            "cpu" => CpuSectionTitle,
            "ram" => RamSectionTitle,
            "board" => BoardSectionTitle,
            _ => key.ToUpperInvariant()
        };
        RaiseSectionRenameProps();
    }

    private void CommitSectionRename()
    {
        if (string.IsNullOrWhiteSpace(_editingSectionKey)) return;
        var key = _editingSectionKey;
        if (string.IsNullOrWhiteSpace(SectionRenameDraft))
            _settings.SectionNames.Remove(key);
        else
            _settings.SectionNames[key] = SectionRenameDraft.Trim();

        _editingSectionKey = null;
        RaiseSectionRenameProps();
        OnPropertyChanged(nameof(GpuSectionTitle));
        OnPropertyChanged(nameof(CpuSectionTitle));
        OnPropertyChanged(nameof(RamSectionTitle));
        OnPropertyChanged(nameof(BoardSectionTitle));
        SaveSettings();
    }

    private void CancelSectionRename()
    {
        if (_editingSectionKey is null) return;
        _editingSectionKey = null;
        RaiseSectionRenameProps();
    }

    private void RaiseSectionRenameProps()
    {
        OnPropertyChanged(nameof(IsEditingGpuTitle));
        OnPropertyChanged(nameof(IsEditingCpuTitle));
        OnPropertyChanged(nameof(IsEditingRamTitle));
        OnPropertyChanged(nameof(IsEditingBoardTitle));
    }

    private void ToggleTheme()
    {
        _settings.Theme = IsDarkTheme ? ThemeManager.LightThemeKey : ThemeManager.DarkThemeKey;
        ThemeManager.ApplyTheme(_settings.Theme, Application.Current?.MainWindow);
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(ThemeKey));
        SaveSettings();
    }

    private void ToggleLanguage()
    {
        _settings.Language = IsPersian ? "en" : "fa";
        OnPropertyChanged(nameof(IsPersian));
        OnPropertyChanged(nameof(UiFlowDirection));
        OnPropertyChanged(nameof(LblNavDashboard));
        OnPropertyChanged(nameof(LblNavFans));
        OnPropertyChanged(nameof(LblNavSettings));
        OnPropertyChanged(nameof(LblAutoCurve));
        OnPropertyChanged(nameof(LblAllAuto));
        OnPropertyChanged(nameof(LblSettingsTitle));
        OnPropertyChanged(nameof(LblPollRate));
        OnPropertyChanged(nameof(LblMinToTray));
        OnPropertyChanged(nameof(LblStartWithWin));
        OnPropertyChanged(nameof(LblStartMinimized));
        OnPropertyChanged(nameof(LblAutoSave));
        OnPropertyChanged(nameof(LblHideUnavail));
        OnPropertyChanged(nameof(LblIncludeCase));
        OnPropertyChanged(nameof(LblDemoMode));
        OnPropertyChanged(nameof(LblFailSafe));
        OnPropertyChanged(nameof(LblEnforceMinCpu));
        OnPropertyChanged(nameof(LblTurboCeiling));
        OnPropertyChanged(nameof(LblHiddenFans));
        OnPropertyChanged(nameof(LblRescan));
        OnPropertyChanged(nameof(LblExport));
        OnPropertyChanged(nameof(LblImport));
        OnPropertyChanged(nameof(LblResetAll));
        OnPropertyChanged(nameof(LblOpenLog));
        OnPropertyChanged(nameof(LblSaveTooltip));
        OnPropertyChanged(nameof(LblLoadTooltip));
        OnPropertyChanged(nameof(LblZeroTooltip));
        OnPropertyChanged(nameof(LblTurboTooltip));
        OnPropertyChanged(nameof(AutoTuneApplyLabel));
        _onLanguageChanged?.Invoke(IsPersian);
        SaveSettings();
    }

    public void LoadProfile(int slot, bool saveSelection = true)
    {
        CancelTestPulse();
        _isSuppressingConfigSave = true;
        try
        {
            ActiveProfileSlot = slot;
            _settings.ActiveProfileSlot = slot;
            var profile = _settings.GetProfile(slot);

            foreach (var fan in AllFans)
            {
                if (_settings.FanDisplayNames.TryGetValue(fan.Id, out var savedName))
                    fan.SetCustomNameSilently(savedName);

                if (profile.Channels.TryGetValue(fan.Id, out var cfg))
                {
                    fan.ApplyConfig(cfg);
                }
                else
                {
                    fan.ApplyConfig(new FanChannelConfig
                    {
                        FanId = fan.Id,
                        Mode = FanControlMode.Auto,
                        Preset = SmartPreset.Balanced,
                        CurvePoints = FanCurveEngine.CreatePresetCurve(
                            SmartPreset.Balanced, fan.EffectiveCategory, _settings.TurboSpeedPercent, _settings.MinimumCpuFanPercent)
                    });
                }
            }
        }
        finally
        {
            _isSuppressingConfigSave = false;
        }

        _safety.ResetState();
        _lastSentControl.Clear();
        HasUnsavedChanges = false;
        UpdateActivePresetIndicator();

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);

        if (saveSelection)
            SaveSettings();

        _onProfilesChanged?.Invoke(_settings.Profiles, ActiveProfileSlot);
        StatusMessage = $"PROFILE {GetProfileDisplayName(slot)} LOADED" + (IsSimulated ? " (DEMO)" : "");
    }

    public void SaveActiveProfile()
    {
        var profile = _settings.GetProfile(ActiveProfileSlot);
        // Non-destructive merge: preserve configs for fans that are temporarily absent/disconnected!
        foreach (var fan in AllFans)
            profile.Channels[fan.Id] = fan.ToConfig();

        _settings.ActiveProfileSlot = ActiveProfileSlot;
        HasUnsavedChanges = false;
        SaveSettings();
        StatusMessage = $"PROFILE {GetProfileDisplayName(ActiveProfileSlot)} SAVED" + (IsSimulated ? " (DEMO)" : "");
    }

    public void SetUiVisible(bool visible)
    {
        if (_isUiVisible == visible) return;
        _isUiVisible = visible;
        if (visible)
            RequestPoll(force: true);
    }

    public void RestoreAllAuto()
    {
        CancelTestPulse();
        _isSuppressingConfigSave = true;
        try
        {
            foreach (var fan in AllFans)
            {
                fan.Mode = FanControlMode.Auto;
                _hardware.TryRestoreFanDefault(fan.Id);
            }
        }
        finally
        {
            _isSuppressingConfigSave = false;
        }

        _hardware.RestoreAllToDefault();
        _lastSentControl.Clear();
        _safety.ResetState();
        UpdateActivePresetIndicator();
        HandleProfileMutation();
        StatusMessage = "ALL FANS → AUTO" + (IsSimulated ? " (DEMO)" : "");
    }

    public void ApplyGlobalPreset(SmartPreset preset)
    {
        CancelTestPulse();
        var targets = GetPresetTargets();
        _isSuppressingConfigSave = true;
        try
        {
            foreach (var fan in targets)
            {
                _safety.ResetFanState(fan.Id);
                _lastSentControl.Remove(fan.Id);
                fan.ApplyPreset(preset, _settings.TurboSpeedPercent, _settings.MinimumCpuFanPercent);
            }
        }
        finally
        {
            _isSuppressingConfigSave = false;
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);

        UpdateActivePresetIndicator();
        HandleProfileMutation();

        var hasCpu = targets.Any(f => f.EffectiveCategory is FanCategory.Cpu or FanCategory.Pump);
        var hasMoboHeaders = AllFans.Any(f => f.IsMotherboardFan && f.IsEffectivelyPresent);
        var names = targets.Count > 0 ? string.Join(", ", targets.Select(f => f.DisplayLabel)) : "NONE";
        var label = preset == SmartPreset.Turbo ? $"TURBO {_settings.TurboSpeedPercent:0}%" : preset.ToString().ToUpperInvariant();
        var hint = hasCpu || targets.Count == 0 || !hasMoboHeaders ? "" : " · Set CPU role on header";
        StatusMessage = $"{label} → {names}{hint}";
    }

    private List<FanChannelViewModel> GetPresetTargets() =>
        AllFans
            .Where(f => f.CanEdit && !f.IsHiddenManually && f.IsEffectivelyPresent &&
                        FanCurveEngine.ShouldApplyGlobalPreset(f.EffectiveCategory, f.Role, _settings.IncludeCaseFansInGlobalPresets))
            .ToList();

    private void ApplyAutoTuneCurveToAll()
    {
        CancelTestPulse();
        var targets = GetPresetTargets();
        _isSuppressingConfigSave = true;
        try
        {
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
        }
        finally
        {
            _isSuppressingConfigSave = false;
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);

        UpdateActivePresetIndicator();
        HandleProfileMutation();
        IsAutoTuneOpen = false;
        StatusMessage = targets.Count > 0
            ? $"AUTO-CURVE → {string.Join(", ", targets.Select(f => f.DisplayLabel))}"
            : "NO TARGET FANS";
    }

    private void OnFanConfigChanged(FanChannelViewModel changed)
    {
        if (_isSuppressingConfigSave) return;

        _safety.ResetFanState(changed.Id);
        _lastSentControl.Remove(changed.Id);

        // If SyncWithGroup is enabled, propagate changes to same-category peers.
        if (changed.SyncWithGroup && changed.Role != FanRole.Fixed)
        {
            _isSuppressingConfigSave = true;
            try
            {
                foreach (var peer in AllFans.Where(f =>
                             f.Id != changed.Id &&
                             f.EffectiveCategory == changed.EffectiveCategory &&
                             f.CanEdit &&
                             f.Role != FanRole.Fixed &&
                             f.SyncWithGroup))
                {
                    peer.ApplyPeerConfigSilently(changed);
                    _safety.ResetFanState(peer.Id);
                    _lastSentControl.Remove(peer.Id);
                    if (peer.Mode == FanControlMode.Auto)
                        _hardware.TryRestoreFanDefault(peer.Id);
                }
            }
            finally
            {
                _isSuppressingConfigSave = false;
            }
        }

        if (changed.Mode == FanControlMode.Auto)
        {
            _hardware.TryRestoreFanDefault(changed.Id);
        }
        else if (_lastSnapshot is not null)
        {
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);
        }

        UpdateActivePresetIndicator();
        HandleProfileMutation();
    }

    private void OnFanRenamed(FanChannelViewModel fan, string? newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
            _settings.FanDisplayNames.Remove(fan.Id);
        else
            _settings.FanDisplayNames[fan.Id] = newName.Trim();

        RebuildHiddenFansList();
        SaveSettings();
        StatusMessage = string.IsNullOrWhiteSpace(newName)
            ? $"NAME RESET → {fan.ShortLabel}"
            : $"RENAMED → {newName.Trim()}";
    }

    private void OnFanHiddenChanged(FanChannelViewModel fan, bool hidden)
        => SetFanHidden(fan.Id, hidden);

    private void SetFanHidden(string fanId, bool hidden)
    {
        if (hidden)
            _settings.HiddenFanIds.Add(fanId);
        else
            _settings.HiddenFanIds.Remove(fanId);

        var vm = AllFans.FirstOrDefault(f => f.Id.Equals(fanId, StringComparison.OrdinalIgnoreCase));
        if (vm is not null)
            vm.IsHiddenManually = hidden;

        RebuildVisibleFans();
        SaveSettings();
        StatusMessage = hidden
            ? $"HIDDEN: {vm?.DisplayLabel ?? fanId} (restore in Settings)"
            : $"SHOWN: {vm?.DisplayLabel ?? fanId}";
    }

    private void UnhideAllFans()
    {
        _settings.HiddenFanIds.Clear();
        foreach (var fan in AllFans)
            fan.IsHiddenManually = false;
        RebuildVisibleFans();
        SaveSettings();
        StatusMessage = "ALL HIDDEN FANS RESTORED";
    }

    private void HandleProfileMutation()
    {
        if (_settings.AutoSaveChanges)
            SaveActiveProfile();
        else
            HasUnsavedChanges = true;
    }

    private void UpdateActivePresetIndicator()
    {
        var targets = GetPresetTargets();
        if (targets.Count == 0)
        {
            ActiveGlobalPreset = "Auto";
            return;
        }

        if (targets.All(f => f.Mode == FanControlMode.Auto))
        {
            ActiveGlobalPreset = "Auto";
            return;
        }

        if (targets.All(f => f.Mode == FanControlMode.Curve))
        {
            var first = targets[0].Preset;
            if (first is SmartPreset.ZeroRpm or SmartPreset.Silent or SmartPreset.Balanced or SmartPreset.Turbo &&
                targets.All(f => f.Preset == first))
            {
                ActiveGlobalPreset = first.ToString();
                return;
            }
        }

        ActiveGlobalPreset = "Custom";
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
        OnPropertyChanged(nameof(AutoTuneApplyLabel));

        if (fan.Role == FanRole.Fixed)
        {
            fan.Mode = FanControlMode.Auto;
            _hardware.TryRestoreFanDefault(fan.Id);
            StatusMessage = $"{fan.DisplayLabel} → FIXED (skipped by presets)";
        }
        else
        {
            StatusMessage = $"{fan.DisplayLabel} ROLE → {fan.Role.ToString().ToUpperInvariant()}";
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);
    }

    private void OnFanTestPulse(FanChannelViewModel fan)
    {
        if (!fan.CanEdit) return;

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

        StatusMessage = $"TEST {_settings.TurboSpeedPercent:0}% → {fan.DisplayLabel} ({fan.Name}) · 3.5s";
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
        _isSuppressingConfigSave = true;
        try
        {
            foreach (var target in AllFans.Where(f =>
                         f.Id != source.Id &&
                         f.EffectiveCategory == source.EffectiveCategory &&
                         f.CanEdit &&
                         f.Role != FanRole.Fixed))
            {
                _safety.ResetFanState(target.Id);
                _lastSentControl.Remove(target.Id);
                target.ApplyPeerConfigSilently(source);
            }
        }
        finally
        {
            _isSuppressingConfigSave = false;
        }

        if (_lastSnapshot is not null)
            ApplyControlPass(_lastSnapshot, 1.0, DateTimeOffset.Now);
        UpdateActivePresetIndicator();
        HandleProfileMutation();
        StatusMessage = $"COPIED {source.DisplayLabel} → GROUP";
    }

    private void RescanHardware()
    {
        StatusMessage = "RESCANNING HARDWARE...";
        Task.Run(() =>
        {
            _hardware.Rescan();
            var snap = _hardware.ReadSnapshot();
            _dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                _presence.Reset();
                _lastSentControl.Clear();
                ApplySnapshot(snap, DateTimeOffset.Now, 1.0);
                LoadProfile(ActiveProfileSlot, saveSelection: false);
                DriverWarning = _hardware.WarningMessage;
                StatusMessage = _hardware.StatusMessage;
            });
        });
    }

    private void ExportSettings()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export FanCore Settings",
            Filter = "JSON Files (*.json)|*.json",
            FileName = $"fancore-backup-{DateTime.Now:yyyyMMdd}.json"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            _settingsStore.ExportTo(_settings, dlg.FileName);
            StatusMessage = "SETTINGS EXPORTED";
        }
        catch (Exception ex)
        {
            AppLogger.Error("Export settings failed", ex);
            StatusMessage = $"EXPORT FAILED: {ex.Message}";
        }
    }

    private void ImportSettings()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import FanCore Settings",
            Filter = "JSON Files (*.json)|*.json"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            _settings = _settingsStore.ImportFrom(dlg.FileName);
            RefreshAllSettingBindings();
            LoadProfile(_settings.ActiveProfileSlot);
            RebuildVisibleFans();
            _onProfilesChanged?.Invoke(_settings.Profiles, ActiveProfileSlot);
            _onLanguageChanged?.Invoke(IsPersian);
            StatusMessage = "SETTINGS IMPORTED";
        }
        catch (Exception ex)
        {
            AppLogger.Error("Import settings failed", ex);
            StatusMessage = $"IMPORT FAILED: {ex.Message}";
        }
    }

    private void ResetAllSettings()
    {
        var confirm = MessageBox.Show(
            IsPersian ? "تمام تنظیمات، نام‌های سفارشی و پروفایل‌ها بازنشانی شوند؟" : "Reset all settings, custom names, and profiles to default?",
            "FanCore",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        CancelTestPulse();
        RestoreAllAuto();
        _settings = SettingsStore.CreateDefaultSettings();
        _settingsStore.Save(_settings);
        _presence.Reset();
        RefreshAllSettingBindings();
        LoadProfile(1);
        RebuildVisibleFans();
        _onProfilesChanged?.Invoke(_settings.Profiles, ActiveProfileSlot);
        _onLanguageChanged?.Invoke(IsPersian);
        StatusMessage = "SETTINGS RESET TO DEFAULTS";
    }

    private void OpenLogFile()
    {
        try
        {
            if (!File.Exists(AppLogger.LogFilePath))
                AppLogger.Info("Log file initialized.");
            Process.Start(new ProcessStartInfo(AppLogger.LogFilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = $"LOG ERROR: {ex.Message}";
        }
    }

    private void ShowDiagnosticsReport()
    {
        try
        {
            var report = _hardware.GetDiagnosticsReport();
            var dir = Path.GetDirectoryName(AppLogger.LogFilePath)!;
            Directory.CreateDirectory(dir);
            var diagPath = Path.Combine(dir, "diagnostics.txt");
            File.WriteAllText(diagPath, report);
            try { Clipboard.SetText(report); } catch { }
            Process.Start(new ProcessStartInfo(diagPath) { UseShellExecute = true });
            StatusMessage = "DIAGNOSTICS SAVED & COPIED";
        }
        catch (Exception ex)
        {
            StatusMessage = $"DIAG ERROR: {ex.Message}";
        }
    }

    private void OpenPawnIoPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://pawnio.eu/") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = $"OPEN LINK ERROR: {ex.Message}";
        }
    }

    private void RefreshAllSettingBindings()
    {
        OnPropertyChanged(nameof(RefreshIntervalMs));
        OnPropertyChanged(nameof(IsRefresh500));
        OnPropertyChanged(nameof(IsRefresh1000));
        OnPropertyChanged(nameof(IsRefresh2000));
        OnPropertyChanged(nameof(MinimizeToTrayOnClose));
        OnPropertyChanged(nameof(StartMinimizedToTray));
        OnPropertyChanged(nameof(AutoSaveChanges));
        OnPropertyChanged(nameof(HideUnavailableFans));
        OnPropertyChanged(nameof(IncludeCaseFansInGlobalPresets));
        OnPropertyChanged(nameof(PreferSimulationMode));
        OnPropertyChanged(nameof(FailSafeEnabled));
        OnPropertyChanged(nameof(CriticalGpuTempC));
        OnPropertyChanged(nameof(CriticalCpuTempC));
        OnPropertyChanged(nameof(GlobalHysteresisC));
        OnPropertyChanged(nameof(GlobalResponseSeconds));
        OnPropertyChanged(nameof(TurboSpeedPercent));
        OnPropertyChanged(nameof(TurboButtonLabel));
        OnPropertyChanged(nameof(EnforceMinimumCpuFanSpeed));
        OnPropertyChanged(nameof(MinimumCpuFanPercent));
        OnPropertyChanged(nameof(Profile1Name));
        OnPropertyChanged(nameof(Profile2Name));
        OnPropertyChanged(nameof(Profile3Name));
        OnPropertyChanged(nameof(GpuSectionTitle));
        OnPropertyChanged(nameof(CpuSectionTitle));
        OnPropertyChanged(nameof(RamSectionTitle));
        OnPropertyChanged(nameof(BoardSectionTitle));
        OnPropertyChanged(nameof(IsPersian));
        OnPropertyChanged(nameof(UiFlowDirection));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(ThemeKey));
        ThemeManager.ApplyTheme(_settings.Theme, Application.Current?.MainWindow);
    }

    private void RequestPoll(bool force = false)
    {
        if (_disposed || (_isPolling && !force)) return;
        _isPolling = true;

        var now = DateTimeOffset.Now;
        var dt = Math.Clamp((now - _lastTick).TotalSeconds, 0.2, 5.0);
        _lastTick = now;

        Task.Run(() =>
        {
            HardwareSnapshot? snap = null;
            try
            {
                snap = _hardware.ReadSnapshot();
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"Background poll error: {ex.Message}");
            }

            _dispatcher.BeginInvoke(() =>
            {
                _isPolling = false;
                if (_disposed || snap is null) return;
                ApplySnapshot(snap, DateTimeOffset.Now, dt);
            });
        });
    }

    private void ApplySnapshot(HardwareSnapshot snap, DateTimeOffset now, double dt)
    {
        _lastSnapshot = snap;
        IsSimulated = snap.IsSimulated;

        if (_isUiVisible)
        {
            GpuAvailable = snap.Gpu.IsAvailable;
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
            AppendHistory(GpuTempHistory, GpuTempC);

            CpuAvailable = snap.Cpu.IsAvailable;
            CpuName = snap.Cpu.Name;
            CpuTempC = RoundOpt(snap.Cpu.TemperatureC);
            CpuLoadPercent = RoundOpt(snap.Cpu.LoadPercent);
            CpuClockGHz = snap.Cpu.ClockGHz.HasValue ? Math.Round(snap.Cpu.ClockGHz.Value, 2) : null;
            CpuPowerWatts = RoundOpt(snap.Cpu.PowerWatts);
            CpuVoltageV = snap.Cpu.VoltageV.HasValue ? Math.Round(snap.Cpu.VoltageV.Value, 2) : null;
            AppendHistory(CpuTempHistory, CpuTempC);

            RamAvailable = snap.Ram.IsAvailable;
            RamUsedGb = snap.Ram.UsedGb.HasValue ? Math.Round(snap.Ram.UsedGb.Value, 1) : null;
            RamTotalGb = snap.Ram.TotalGb.HasValue ? Math.Round(snap.Ram.TotalGb.Value, 0) : null;
            RamLoadPercent = RoundOpt(snap.Ram.LoadPercent);
            RamSpeedMHz = RoundOpt(snap.Ram.SpeedMHz);
            AppendHistory(RamHistory, RamLoadPercent);

            MoboAvailable = snap.Motherboard.IsAvailable;
            MoboName = snap.Motherboard.Name;
            MoboTempC = RoundOpt(snap.Motherboard.SystemTempC);
            VrmTempC = RoundOpt(snap.Motherboard.VrmTempC);
            ChipsetTempC = RoundOpt(snap.Motherboard.ChipsetTempC);
            NvmeTempC = RoundOpt(snap.Motherboard.NvmeTempC);

            SyncTempReadings(ExtraTemperatures, snap.Motherboard.ExtraTemperatures);
            OnPropertyChanged(nameof(HasExtraTemps));
            SyncTempReadings(StorageTemps, snap.Motherboard.StorageTemps);
        }

        // Reconcile fans (add new, update existing, remove completely vanished).
        bool listChanged = false;
        var presentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var state in snap.Fans)
        {
            presentIds.Add(state.Id);
            var existing = AllFans.FirstOrDefault(f => f.Id.Equals(state.Id, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                existing = new FanChannelViewModel(
                    state,
                    OnFanConfigChanged,
                    CopyCurveToGroup,
                    OnFanRoleChanged,
                    OnFanTestPulse,
                    OnFanRenamed,
                    OnFanHiddenChanged,
                    getTurboCeiling: () => _settings.TurboSpeedPercent,
                    getMinCpuFloor: () => _settings.MinimumCpuFanPercent);

                if (_settings.FanRoles.TryGetValue(state.Id, out var savedRole))
                    existing.SetRoleSilently(savedRole);
                if (_settings.FanDisplayNames.TryGetValue(state.Id, out var savedName))
                    existing.SetCustomNameSilently(savedName);
                existing.IsHiddenManually = _settings.HiddenFanIds.Contains(state.Id);

                AllFans.Add(existing);
                listChanged = true;
            }
            else
            {
                existing.UpdateFromState(state);
            }

            // Evaluate multi-signal presence (Active / ZeroRpmIdle / Unavailable).
            var refTemp = FanSafetyController.ResolveTemperature(existing.SensorSource, existing.EffectiveCategory, snap);
            var prevPresence = existing.PresenceState;
            var nextPresence = _presence.Evaluate(state, existing.Mode, existing.Preset, existing.TargetPercent, refTemp);
            if (nextPresence != prevPresence)
            {
                existing.PresenceState = nextPresence;
                listChanged = true;

                if (nextPresence == FanPresenceState.Unavailable && _lastSentControl.Remove(existing.Id))
                    _hardware.TryRestoreFanDefault(existing.Id);
            }
        }

        // Remove fans that no longer exist in hardware snapshot at all.
        var vanished = AllFans.Where(f => !presentIds.Contains(f.Id)).ToList();
        if (vanished.Count > 0)
        {
            foreach (var v in vanished)
            {
                _lastSentControl.Remove(v.Id);
                AllFans.Remove(v);
            }
            _presence.RemoveMissing(presentIds);
            listChanged = true;
        }

        if (listChanged)
        {
            RebuildVisibleFans();
            OnPropertyChanged(nameof(AutoTuneApplyLabel));
        }

        // Expire active TEST pulse cleanly.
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
            var g1 = GpuFans.FirstOrDefault(f => f.Index == 1);
            var g2 = GpuFans.FirstOrDefault(f => f.Index == 2);
            var g3 = GpuFans.FirstOrDefault(f => f.Index == 3);
            GpuFan1Active = g1 is not null && g1.IsEffectivelyPresent;
            GpuFan2Active = g2 is not null && g2.IsEffectivelyPresent;
            GpuFan3Active = g3 is not null && g3.IsEffectivelyPresent;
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
            if (vm is null) continue;

            if (!vm.IsEffectivelyPresent)
            {
                if (_isUiVisible)
                {
                    vm.TargetPercent = null;
                    vm.IsFailSafeActive = false;
                    vm.StatusBadge = "OFF / N/A";
                }
                continue;
            }

            // Active single-fan TEST pulse
            if (_testFanId is not null && now < _testUntil && vm.Id.Equals(_testFanId, StringComparison.OrdinalIgnoreCase) && vm.IsControllable)
            {
                var testPct = _settings.TurboSpeedPercent;
                if (_isUiVisible)
                {
                    vm.TargetPercent = testPct;
                    vm.IsFailSafeActive = false;
                    vm.StatusBadge = $"TEST {testPct:0}%";
                }

                if (!_lastSentControl.TryGetValue(vm.Id, out var prevTest) || !prevTest.Software || Math.Abs(prevTest.Percent - testPct) >= 0.5)
                {
                    if (_hardware.TrySetFanSpeed(vm.Id, testPct))
                        _lastSentControl[vm.Id] = (true, testPct);
                }
                continue;
            }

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
                vm.StatusBadge = vm.IsZeroRpmIdle && !decision.IsFailSafeActive && (decision.TargetPercent is null or <= 0.5)
                    ? "ZERO-RPM"
                    : decision.Reason;
            }

            if (decision.IsFailSafeActive)
                anyFailSafe = true;

            if (vm.IsControllable)
            {
                bool useSoft = decision.UseSoftwareControl && decision.TargetPercent.HasValue;
                double pct = useSoft ? decision.TargetPercent!.Value : -1;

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
        {
            StatusMessage = "FAIL-SAFE 100% — CRITICAL TEMP";
            _wasFailSafeActive = true;
        }
        else if (_wasFailSafeActive)
        {
            _wasFailSafeActive = false;
            StatusMessage = _hardware.StatusMessage;
        }

        return anyFailSafe;
    }

    private static void AppendHistory(ObservableCollection<double> target, double? value)
    {
        if (!value.HasValue) return;
        target.Add(value.Value);
        while (target.Count > SparklineHistoryCapacity)
            target.RemoveAt(0);
    }

    private static void SyncTempReadings(ObservableCollection<TempReading> target, List<TempReading> incoming)
    {
        if (target.Count == incoming.Count)
        {
            bool same = true;
            for (int i = 0; i < incoming.Count; i++)
            {
                if (!string.Equals(target[i].Label, incoming[i].Label, StringComparison.Ordinal) ||
                    target[i].ValueC != incoming[i].ValueC)
                {
                    same = false;
                    break;
                }
            }
            if (same) return;
        }

        target.Clear();
        foreach (var r in incoming)
            target.Add(r);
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

            if (fan.IsHiddenManually) continue;
            if (HideUnavailableFans && !fan.IsEffectivelyPresent) continue;

            VisibleFans.Add(fan);
        }

        RebuildHiddenFansList();
        OnPropertyChanged(nameof(HasNoVisibleFans));
    }

    private void RebuildHiddenFansList()
    {
        HiddenFans.Clear();
        foreach (var id in _settings.HiddenFanIds)
        {
            var vm = AllFans.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            var label = vm?.DisplayLabel
                        ?? (_settings.FanDisplayNames.TryGetValue(id, out var custom) ? custom : id);
            HiddenFans.Add(new HiddenFanEntry { Id = id, Label = label });
        }
        OnPropertyChanged(nameof(HasHiddenFans));
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"SaveSettings failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Stop();
        _hardware.RestoreAllToDefault();
        _hardware.Dispose();
    }
}
