using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using FanCore.App.Controls;
using FanCore.App.ViewModels;

namespace FanCore.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly Func<bool> _shouldMinimizeToTray;
    private readonly List<UniformGrid> _fansGrids = new();

    public MainWindow(MainViewModel viewModel, Func<bool> shouldMinimizeToTray)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _shouldMinimizeToTray = shouldMinimizeToTray;

        IsVisibleChanged += (_, _) => UpdateUiActivity();
        StateChanged += (_, _) =>
        {
            UpdateUiActivity();
            BorderThickness = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        };
        SizeChanged += (_, _) => UpdateFanGridColumns();
        _viewModel.VisibleFans.CollectionChanged += (_, _) => UpdateFanGridColumns();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void UpdateUiActivity()
    {
        bool active = IsVisible && WindowState != WindowState.Minimized;
        _viewModel.SetUiVisible(active);
    }

    private void OnFansGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is UniformGrid ug && !_fansGrids.Contains(ug))
            _fansGrids.Add(ug);
        UpdateFanGridColumns();
    }

    private void UpdateFanGridColumns()
    {
        int count = _viewModel.VisibleFans.Count;
        double width = (ActualWidth > 0 ? ActualWidth : Width) - 220; // subtract sidebar
        int maxCols = width >= 1320 ? 3 : (width >= 760 ? 2 : 1);

        foreach (var grid in _fansGrids)
        {
            grid.Columns = count <= 0 ? 1 : Math.Min(count, maxCols);
            if (count == 1)
            {
                grid.MaxWidth = 580;
                grid.HorizontalAlignment = HorizontalAlignment.Left;
            }
            else
            {
                grid.MaxWidth = double.PositiveInfinity;
                grid.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
        }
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

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _viewModel.CloseOverlaysCommand.Execute(null);
            foreach (var fan in _viewModel.AllFans)
                fan.CancelRenameCommand.Execute(null);
        }
    }

    private void OnOverlayBackdropClick(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender))
            _viewModel.CloseOverlaysCommand.Execute(null);
    }

    private void OnCurveEditorChanged(object? sender, EventArgs e)
    {
        if (sender is FanCurveEditor editor && editor.DataContext is FanChannelViewModel vm)
            vm.ApplyCurveChangedCommand.Execute(null);
    }

    private void OnFanRenameKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb || tb.DataContext is not FanChannelViewModel vm) return;
        if (e.Key == Key.Enter)
        {
            vm.RenameDraft = tb.Text;
            vm.CommitRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelRenameCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnProfileRenameKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if (e.Key == Key.Enter)
        {
            _viewModel.ProfileRenameDraft = tb.Text;
            _viewModel.CommitProfileRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _viewModel.CancelProfileRenameCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnSectionRenameKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if (e.Key == Key.Enter)
        {
            _viewModel.SectionRenameDraft = tb.Text;
            _viewModel.CommitSectionRenameCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _viewModel.CancelSectionRenameCommand.Execute(null);
            e.Handled = true;
        }
    }
}
