using System.ComponentModel;
using System.Windows;
using FanCore.App.Controls;
using FanCore.App.ViewModels;

namespace FanCore.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly Func<bool> _shouldMinimizeToTray;

    public MainWindow(MainViewModel viewModel, Func<bool> shouldMinimizeToTray)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _shouldMinimizeToTray = shouldMinimizeToTray;

        IsVisibleChanged += (_, _) => UpdateUiActivity();
        StateChanged += (_, _) => UpdateUiActivity();
    }

    private void UpdateUiActivity()
    {
        bool active = IsVisible && WindowState != WindowState.Minimized;
        _viewModel.SetUiVisible(active);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_shouldMinimizeToTray())
        {
            e.Cancel = true;
            Hide();
            _viewModel.SetUiVisible(false);
        }
    }

    private void OnCurveEditorChanged(object? sender, EventArgs e)
    {
        if (sender is FanCurveEditor editor && editor.DataContext is FanChannelViewModel vm)
        {
            vm.ApplyCurveChangedCommand.Execute(null);
        }
    }
}
