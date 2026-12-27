using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FanCore.App.Services;

namespace FanCore.App.Controls;

public partial class GpuFanArrayDiagram : UserControl
{
    private static readonly DoubleCollection DashedStroke = Freeze(new DoubleCollection { 2, 2 });

    public static readonly DependencyProperty Fan1ActiveProperty =
        DependencyProperty.Register(nameof(Fan1Active), typeof(bool), typeof(GpuFanArrayDiagram), new PropertyMetadata(true, OnChanged));
    public static readonly DependencyProperty Fan2ActiveProperty =
        DependencyProperty.Register(nameof(Fan2Active), typeof(bool), typeof(GpuFanArrayDiagram), new PropertyMetadata(true, OnChanged));
    public static readonly DependencyProperty Fan3ActiveProperty =
        DependencyProperty.Register(nameof(Fan3Active), typeof(bool), typeof(GpuFanArrayDiagram), new PropertyMetadata(false, OnChanged));
    public static readonly DependencyProperty Fan1RpmProperty =
        DependencyProperty.Register(nameof(Fan1Rpm), typeof(double), typeof(GpuFanArrayDiagram), new PropertyMetadata(0.0, OnChanged));
    public static readonly DependencyProperty Fan2RpmProperty =
        DependencyProperty.Register(nameof(Fan2Rpm), typeof(double), typeof(GpuFanArrayDiagram), new PropertyMetadata(0.0, OnChanged));
    public static readonly DependencyProperty Fan3RpmProperty =
        DependencyProperty.Register(nameof(Fan3Rpm), typeof(double), typeof(GpuFanArrayDiagram), new PropertyMetadata(0.0, OnChanged));
    public static readonly DependencyProperty HideUnavailableProperty =
        DependencyProperty.Register(nameof(HideUnavailable), typeof(bool), typeof(GpuFanArrayDiagram), new PropertyMetadata(true, OnChanged));

    public bool Fan1Active { get => (bool)GetValue(Fan1ActiveProperty); set => SetValue(Fan1ActiveProperty, value); }
    public bool Fan2Active { get => (bool)GetValue(Fan2ActiveProperty); set => SetValue(Fan2ActiveProperty, value); }
    public bool Fan3Active { get => (bool)GetValue(Fan3ActiveProperty); set => SetValue(Fan3ActiveProperty, value); }
    public double Fan1Rpm { get => (double)GetValue(Fan1RpmProperty); set => SetValue(Fan1RpmProperty, value); }
    public double Fan2Rpm { get => (double)GetValue(Fan2RpmProperty); set => SetValue(Fan2RpmProperty, value); }
    public double Fan3Rpm { get => (double)GetValue(Fan3RpmProperty); set => SetValue(Fan3RpmProperty, value); }
    public bool HideUnavailable { get => (bool)GetValue(HideUnavailableProperty); set => SetValue(HideUnavailableProperty, value); }

    public GpuFanArrayDiagram()
    {
        InitializeComponent();
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        Refresh();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Refresh();

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GpuFanArrayDiagram diagram && diagram.IsVisible)
            diagram.Refresh();
    }

    private void Refresh()
    {
        var activeCount = (Fan1Active ? 1 : 0) + (Fan2Active ? 1 : 0) + (Fan3Active ? 1 : 0);

        if (HideUnavailable)
        {
            Slot1Container.Visibility = Fan1Active ? Visibility.Visible : Visibility.Collapsed;
            Slot2Container.Visibility = Fan2Active ? Visibility.Visible : Visibility.Collapsed;
            Slot3Container.Visibility = Fan3Active ? Visibility.Visible : Visibility.Collapsed;

            double[] slotsX = activeCount switch
            {
                1 => [79],
                2 => [48, 110],
                _ => [24, 79, 134]
            };

            int pos = 0;
            if (Fan1Active) Canvas.SetLeft(Slot1Container, slotsX[pos++]);
            if (Fan2Active) Canvas.SetLeft(Slot2Container, slotsX[pos++]);
            if (Fan3Active) Canvas.SetLeft(Slot3Container, slotsX[pos]);
        }
        else
        {
            Slot1Container.Visibility = Visibility.Visible;
            Slot2Container.Visibility = Visibility.Visible;
            Slot3Container.Visibility = Visibility.Visible;
            Canvas.SetLeft(Slot1Container, 24);
            Canvas.SetLeft(Slot2Container, 79);
            Canvas.SetLeft(Slot3Container, 134);
        }

        var activeBrush = ThemeManager.GetBrush("InkSecondaryBrush", Color.FromRgb(0x94, 0xA3, 0xB8));
        var accentBrush = ThemeManager.GetBrush("AccentBrush", Color.FromRgb(0x3B, 0x82, 0xF6));
        var mutedBrush = ThemeManager.GetBrush("LineStrongBrush", Color.FromRgb(0x3B, 0x44, 0x5C));

        ApplySlot(Slot1Ring, Slot1Icon, Slot1Na, Fan1Rotate, Fan1Active, Fan1Rpm, activeBrush, accentBrush, mutedBrush);
        ApplySlot(Slot2Ring, Slot2Icon, Slot2Na, Fan2Rotate, Fan2Active, Fan2Rpm, activeBrush, accentBrush, mutedBrush);
        ApplySlot(Slot3Ring, Slot3Icon, Slot3Na, Fan3Rotate, Fan3Active, Fan3Rpm, activeBrush, accentBrush, mutedBrush);
    }

    private static void ApplySlot(
        System.Windows.Shapes.Ellipse ring,
        System.Windows.Shapes.Path icon,
        TextBlock naText,
        RotateTransform rotate,
        bool active,
        double rpm,
        Brush activeBrush,
        Brush accentBrush,
        Brush mutedBrush)
    {
        if (!active)
        {
            ring.Stroke = mutedBrush;
            ring.StrokeDashArray = DashedStroke;
            icon.Stroke = mutedBrush;
            naText.Visibility = Visibility.Visible;
            return;
        }

        ring.StrokeDashArray = null;
        var brush = rpm > 50 ? accentBrush : activeBrush;
        ring.Stroke = brush;
        icon.Stroke = brush;
        naText.Visibility = Visibility.Collapsed;

        if (rpm > 50)
            rotate.Angle = (rotate.Angle + Math.Clamp(rpm / 65.0, 8, 42)) % 360.0;
    }
}
