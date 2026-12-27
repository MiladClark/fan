using System.Windows;
using FanCore.App.Services;
using FanCore.App.ViewModels;
using FanCore.App.Views;
using FanCore.Core.Services;

namespace FanCore.App;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private IHardwareMonitorService? _hardware;
    private MainViewModel? _viewModel;
    private TrayIconService? _trayIcon;
    private MainWindow? _mainWindow;
    private bool _isExiting;
    private bool _cleanedUp;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Local\\FanCoreSingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("FanCore is already running in the system tray.", "FanCore",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Safety net: ALWAYS restore hardware AUTO control on unhandled crashes.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                AppLogger.Error("Unhandled domain exception", ex);
            SafeRestoreHardware();
        };
        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.Error("Unhandled dispatcher exception", args.Exception);
            SafeRestoreHardware();
            MessageBox.Show($"Unexpected error — fans restored to AUTO.\n\n{args.Exception.Message}",
                "FanCore Safety", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        var settingsStore = new SettingsStore();
        var loadedSettings = settingsStore.Load();
        ThemeManager.ApplyTheme(loadedSettings.Theme);

        _hardware = CreateHardwareService(loadedSettings.PreferSimulationMode);

        _trayIcon = new TrayIconService(
            showWindow: ShowMainWindow,
            selectProfile: slot => Dispatcher.Invoke(() => _viewModel?.LoadProfile(slot)),
            applyPreset: preset => Dispatcher.Invoke(() => _viewModel?.ApplyGlobalPreset(preset)),
            restoreAuto: () => Dispatcher.Invoke(() => _viewModel?.RestoreAllAuto()),
            exitApp: () => Dispatcher.Invoke(ExitCompletely));

        _viewModel = new MainViewModel(
            _hardware,
            settingsStore,
            onTrayUpdate: (gpuTemp, cpuTemp, alert) => _trayIcon?.UpdateTelemetry(gpuTemp, cpuTemp, alert),
            onProfilesChanged: (profiles, activeSlot) => _trayIcon?.UpdateProfiles(profiles, activeSlot),
            onLanguageChanged: isPersian => _trayIcon?.UpdateLanguage(isPersian));

        _trayIcon.UpdateProfiles(_viewModel.ProfilesSnapshot, _viewModel.ActiveProfileSlot);
        _trayIcon.UpdateLanguage(_viewModel.IsPersian);

        _mainWindow = new MainWindow(_viewModel, ShouldMinimizeToTray);
        MainWindow = _mainWindow;
        _mainWindow.SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(_mainWindow, ThemeManager.IsDark);

        bool startMinimized = e.Args.Any(a => a.Equals(StartupManager.MinimizedArg, StringComparison.OrdinalIgnoreCase));
        if (startMinimized && loadedSettings.StartMinimizedToTray)
        {
            _viewModel.SetUiVisible(false);
            AppLogger.Info("Started minimized to system tray.");
        }
        else
        {
            _mainWindow.Show();
        }
    }

    private bool ShouldMinimizeToTray() => !_isExiting && (_viewModel?.MinimizeToTrayOnClose ?? true);

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        _viewModel?.SetUiVisible(true);
    }

    private void ExitCompletely()
    {
        _isExiting = true;
        Cleanup();
        Shutdown();
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;

        SafeRestoreHardware();
        _trayIcon?.Dispose();
        _viewModel?.Dispose();
        if (_ownsMutex)
        {
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
            _ownsMutex = false;
        }
        _singleInstanceMutex?.Dispose();
    }

    private void SafeRestoreHardware()
    {
        try
        {
            _hardware?.RestoreAllToDefault();
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"SafeRestoreHardware failed: {ex.Message}");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    private static IHardwareMonitorService CreateHardwareService(bool preferSimulation)
    {
        if (preferSimulation)
            return new SimulationHardwareService("DEMO MODE (Enabled in Settings)");

        try
        {
            return new LibreHardwareService();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to initialize LibreHardwareService, falling back to simulation", ex);
            return new SimulationHardwareService($"DEMO FALLBACK — {ex.Message}");
        }
    }
}
