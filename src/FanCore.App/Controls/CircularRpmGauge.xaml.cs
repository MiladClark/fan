using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FanCore.App.Controls;

public partial class CircularRpmGauge : UserControl
{
    private static readonly SolidColorBrush InkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)));
    private static readonly SolidColorBrush ArcNormalBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)));
    private static readonly SolidColorBrush ArcWarnBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x06)));
    private static readonly SolidColorBrush ArcAlertBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)));
    private static readonly SolidColorBrush AccentBlueBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly SolidColorBrush MutedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)));
    private static readonly EllipseGeometry FullCircleGeometry = Freeze(new EllipseGeometry(new Point(54, 54), 48, 48));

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

    private int _lastRpm = int.MinValue;
    private int _lastPct = int.MinValue;
    private bool _lastAvailable = true;
    private bool _lastAlert;
    private string _lastLabel = string.Empty;

    public double? Rpm { get => (double?)GetValue(RpmProperty); set => SetValue(RpmProperty, value); }
    public double? Percent { get => (double?)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public bool IsAvailable { get => (bool)GetValue(IsAvailableProperty); set => SetValue(IsAvailableProperty, value); }
    public bool IsAlert { get => (bool)GetValue(IsAlertProperty); set => SetValue(IsAlertProperty, value); }

    public CircularRpmGauge()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) UpdateVisual(force: true);
        };
        UpdateVisual(force: true);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CircularRpmGauge gauge && gauge.IsVisible)
            gauge.UpdateVisual(force: false);
    }

    private void UpdateVisual(bool force)
    {
        var label = string.IsNullOrWhiteSpace(Label) ? "FAN" : Label.ToUpperInvariant();
        var rpmRounded = Rpm.HasValue ? (int)Math.Round(Rpm.Value) : int.MinValue;
        var pctRounded = Percent.HasValue ? (int)Math.Clamp(Math.Round(Percent.Value), 0, 100) : int.MinValue;

        if (!force &&
            label == _lastLabel &&
            rpmRounded == _lastRpm &&
            pctRounded == _lastPct &&
            IsAvailable == _lastAvailable &&
            IsAlert == _lastAlert)
        {
            return;
        }

        _lastLabel = label;
        _lastRpm = rpmRounded;
        _lastPct = pctRounded;
        _lastAvailable = IsAvailable;
        _lastAlert = IsAlert;

        LabelText.Text = label;

        if (!IsAvailable)
        {
            RpmText.Text = "N/A";
            RpmText.Foreground = MutedBrush;
            PercentText.Text = "--";
            PercentText.Foreground = MutedBrush;
            ArcPath.Data = null;
            return;
        }

        RpmText.Foreground = InkBrush;
        RpmText.Text = rpmRounded != int.MinValue ? rpmRounded.ToString() : "--";

        var pct = pctRounded != int.MinValue ? pctRounded : 0;
        PercentText.Text = pctRounded != int.MinValue ? $"{pct}%" : "--";

        PercentText.Foreground = IsAlert ? ArcAlertBrush : AccentBlueBrush;
        ArcPath.Stroke = IsAlert ? ArcAlertBrush : (pct >= 85 ? ArcWarnBrush : ArcNormalBrush);
        ArcPath.Data = BuildArcGeometry(center: 54, radius: 48, percent: pct);
    }

    private static Geometry? BuildArcGeometry(double center, double radius, double percent)
    {
        if (percent <= 0.1) return null;
        if (percent >= 99.9) return FullCircleGeometry;

        double startAngleRad = -Math.PI / 2.0;
        double sweepAngleDeg = (percent / 100.0) * 360.0;
        double endAngleRad = startAngleRad + (sweepAngleDeg * Math.PI / 180.0);

        var startPoint = new Point(center + radius * Math.Cos(startAngleRad), center + radius * Math.Sin(startAngleRad));
        var endPoint = new Point(center + radius * Math.Cos(endAngleRad), center + radius * Math.Sin(endAngleRad));

        var segment = new ArcSegment(
            endPoint,
            new Size(radius, radius),
            rotationAngle: 0,
            isLargeArc: sweepAngleDeg > 180.0,
            sweepDirection: SweepDirection.Clockwise,
            isStroked: true);

        var geom = new PathGeometry(new[] { new PathFigure(startPoint, new[] { segment }, closed: false) });
        geom.Freeze();
        return geom;
    }
}
