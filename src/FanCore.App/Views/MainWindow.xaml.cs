using System.ComponentModel;
using System.Windows;
using FanCore.App.Controls;
using FanCore.App.ViewModels;

namespace FanCore.App.Views;

public partial class MainWindow : Window
{
    private readonly Func<bool> _shouldMinimizeToTray;

    public MainWindow(MainViewModel viewModel, Func<bool> shouldMinimizeToTray)
    {
        InitializeComponent();
        DataContext = viewModel;
        _shouldMinimizeToTray = shouldMinimizeToTray;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_shouldMinimizeToTray())
        {
            e.Cancel = true;
            Hide();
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
