using System.Windows;
using FanCore.App.Services;
using FanCore.App.ViewModels;
using FanCore.App.Views;
using FanCore.Core.Services;

namespace FanCore.App;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private IHardwareMonitorService? _hardware;
    private MainViewModel? _viewModel;
    private TrayIconService? _trayIcon;
    private MainWindow? _mainWindow;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, "Local\\FanCoreSingleInstance", out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("FanCore is already running in the system tray.", "FanCore",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // Safety net: ALWAYS restore hardware AUTO control on unhandled crashes.
        AppDomain.CurrentDomain.UnhandledException += (_, _) => SafeRestoreHardware();
        DispatcherUnhandledException += (_, args) =>
        {
            SafeRestoreHardware();
            MessageBox.Show($"Unexpected error — fans restored to AUTO.\n\n{args.Exception.Message}",
                "FanCore Safety", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        var settingsStore = new SettingsStore();
        var loadedSettings = settingsStore.Load();

        _hardware = CreateHardwareService(loadedSettings.PreferSimulationMode);

        _trayIcon = new TrayIconService(
            showWindow: ShowMainWindow,
            selectProfile: slot => Dispatcher.Invoke(() => _viewModel?.LoadProfile(slot)),
            restoreAuto: () => Dispatcher.Invoke(() => _viewModel?.RestoreAllAuto()),
            exitApp: () => Dispatcher.Invoke(ExitCompletely));

        _viewModel = new MainViewModel(
            _hardware,
            settingsStore,
            onTrayUpdate: (gpuTemp, cpuTemp, alert) => _trayIcon?.UpdateTelemetry(gpuTemp, cpuTemp, alert));

        _mainWindow = new MainWindow(_viewModel, ShouldMinimizeToTray);
        MainWindow = _mainWindow;
        _mainWindow.Show();
    }

    private bool ShouldMinimizeToTray() => !_isExiting && (_viewModel?.MinimizeToTrayOnClose ?? true);

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private void ExitCompletely()
    {
        _isExiting = true;
        SafeRestoreHardware();
        _trayIcon?.Dispose();
        _viewModel?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private void SafeRestoreHardware()
    {
        try
        {
            _hardware?.RestoreAllToDefault();
        }
        catch
        {
            // Best-effort safety restore.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SafeRestoreHardware();
        _trayIcon?.Dispose();
        _viewModel?.Dispose();
        _singleInstanceMutex?.Dispose();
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
            return new SimulationHardwareService($"DEMO FALLBACK — {ex.Message}");
        }
    }
}
