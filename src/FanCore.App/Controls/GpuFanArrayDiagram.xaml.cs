using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FanCore.App.Controls;

public partial class GpuFanArrayDiagram : UserControl
{
    private static readonly SolidColorBrush ActiveBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)));
    private static readonly SolidColorBrush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly SolidColorBrush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD1, 0xD5, 0xDB)));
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

    public bool Fan1Active { get => (bool)GetValue(Fan1ActiveProperty); set => SetValue(Fan1ActiveProperty, value); }
    public bool Fan2Active { get => (bool)GetValue(Fan2ActiveProperty); set => SetValue(Fan2ActiveProperty, value); }
    public bool Fan3Active { get => (bool)GetValue(Fan3ActiveProperty); set => SetValue(Fan3ActiveProperty, value); }
    public double Fan1Rpm { get => (double)GetValue(Fan1RpmProperty); set => SetValue(Fan1RpmProperty, value); }
    public double Fan2Rpm { get => (double)GetValue(Fan2RpmProperty); set => SetValue(Fan2RpmProperty, value); }
    public double Fan3Rpm { get => (double)GetValue(Fan3RpmProperty); set => SetValue(Fan3RpmProperty, value); }

    public GpuFanArrayDiagram()
    {
        InitializeComponent();
        Refresh();
    }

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
        ApplySlot(Slot1Ring, Slot1Icon, null, Fan1Rotate, Fan1Active, Fan1Rpm);
        ApplySlot(Slot2Ring, Slot2Icon, null, Fan2Rotate, Fan2Active, Fan2Rpm);
        ApplySlot(Slot3Ring, Slot3Icon, Slot3Na, Fan3Rotate, Fan3Active, Fan3Rpm);
    }

    private static void ApplySlot(
        System.Windows.Shapes.Ellipse ring,
        System.Windows.Shapes.Path icon,
        TextBlock? naText,
        RotateTransform rotate,
        bool active,
        double rpm)
    {
        if (!active)
        {
            ring.Stroke = MutedBrush;
            ring.StrokeDashArray = DashedStroke;
            icon.Stroke = MutedBrush;
            if (naText is not null) naText.Visibility = Visibility.Visible;
            return;
        }

        ring.StrokeDashArray = null;
        var brush = rpm > 50 ? AccentBrush : ActiveBrush;
        ring.Stroke = brush;
        icon.Stroke = brush;
        if (naText is not null) naText.Visibility = Visibility.Collapsed;

        if (rpm > 50)
            rotate.Angle = (rotate.Angle + Math.Clamp(rpm / 65.0, 8, 42)) % 360.0;
    }
}
