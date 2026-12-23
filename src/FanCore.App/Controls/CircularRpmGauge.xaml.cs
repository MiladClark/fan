using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FanCore.App.Controls;

public partial class CircularRpmGauge : UserControl
{
    public static readonly DependencyProperty RpmProperty =
        DependencyProperty.Register(nameof(Rpm), typeof(double?), typeof(CircularRpmGauge),
            new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty PercentProperty =
        DependencyProperty.Register(nameof(Percent), typeof(double?), typeof(CircularRpmGauge),
            new PropertyMetadata(null, OnVisualChanged));

    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(CircularRpmGauge),
            new PropertyMetadata("FAN", OnVisualChanged));

    public static readonly DependencyProperty IsAvailableProperty =
        DependencyProperty.Register(nameof(IsAvailable), typeof(bool), typeof(CircularRpmGauge),
            new PropertyMetadata(true, OnVisualChanged));

    public static readonly DependencyProperty IsAlertProperty =
        DependencyProperty.Register(nameof(IsAlert), typeof(bool), typeof(CircularRpmGauge),
            new PropertyMetadata(false, OnVisualChanged));

    public double? Rpm
    {
        get => (double?)GetValue(RpmProperty);
        set => SetValue(RpmProperty, value);
    }

    public double? Percent
    {
        get => (double?)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool IsAvailable
    {
        get => (bool)GetValue(IsAvailableProperty);
        set => SetValue(IsAvailableProperty, value);
    }

    public bool IsAlert
    {
        get => (bool)GetValue(IsAlertProperty);
        set => SetValue(IsAlertProperty, value);
    }

    public CircularRpmGauge()
    {
        InitializeComponent();
        UpdateVisual();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CircularRpmGauge gauge)
            gauge.UpdateVisual();
    }

    private void UpdateVisual()
    {
        LabelText.Text = string.IsNullOrWhiteSpace(Label) ? "FAN" : Label.ToUpperInvariant();

        if (!IsAvailable)
        {
            RpmText.Text = "N/A";
            RpmText.Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
            PercentText.Text = "--";
            PercentText.Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));
            ArcPath.Data = null;
            return;
        }

        RpmText.Foreground = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
        RpmText.Text = Rpm.HasValue ? $"{Math.Round(Rpm.Value):0}" : "--";

        var pct = Math.Clamp(Percent ?? 0, 0, 100);
        PercentText.Text = Percent.HasValue ? $"{Math.Round(pct):0}%" : "--";

        var strokeColor = IsAlert
            ? Color.FromRgb(0xDC, 0x26, 0x26)
            : pct >= 85
                ? Color.FromRgb(0xD9, 0x77, 0x06)
                : Color.FromRgb(0x18, 0x18, 0x1B);

        PercentText.Foreground = new SolidColorBrush(IsAlert ? Color.FromRgb(0xDC, 0x26, 0x26) : Color.FromRgb(0x25, 0x63, 0xEB));
        ArcPath.Stroke = new SolidColorBrush(strokeColor);
        ArcPath.Data = BuildArcGeometry(center: 54, radius: 48, percent: pct);
    }

    private static Geometry? BuildArcGeometry(double center, double radius, double percent)
    {
        if (percent <= 0.1)
            return null;

        if (percent >= 99.9)
            return new EllipseGeometry(new Point(center, center), radius, radius);

        double startAngleRad = -Math.PI / 2.0; // 12 o'clock
        double sweepAngleDeg = (percent / 100.0) * 360.0;
        double endAngleRad = startAngleRad + (sweepAngleDeg * Math.PI / 180.0);

        var startPoint = new Point(
            center + radius * Math.Cos(startAngleRad),
            center + radius * Math.Sin(startAngleRad));
        var endPoint = new Point(
            center + radius * Math.Cos(endAngleRad),
            center + radius * Math.Sin(endAngleRad));

        var segment = new ArcSegment(
            endPoint,
            new Size(radius, radius),
            rotationAngle: 0,
            isLargeArc: sweepAngleDeg > 180.0,
            sweepDirection: SweepDirection.Clockwise,
            isStroked: true);

        var figure = new PathFigure(startPoint, new[] { segment }, closed: false);
        return new PathGeometry(new[] { figure });
    }
}
