using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using FanCore.App.Services;
using FanCore.Core.Models;
using FanCore.Core.Services;

namespace FanCore.App.Controls;

public partial class FanCurveEditor : UserControl
{
    private const double PadLeft = 26;
    private const double PadRight = 8;
    private const double PadTop = 8;
    private const double PadBottom = 18;
    private const int MaxPoints = 8;

    private static readonly DoubleCollection CrosshairDash = Freeze(new DoubleCollection { 3, 3 });

    public static readonly DependencyProperty PointsProperty =
        DependencyProperty.Register(nameof(Points), typeof(List<CurvePoint>), typeof(FanCurveEditor),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPointsChanged));

    public static readonly DependencyProperty CurrentTempCProperty =
        DependencyProperty.Register(nameof(CurrentTempC), typeof(double?), typeof(FanCurveEditor),
            new PropertyMetadata(null, OnLiveChanged));

    public static readonly DependencyProperty CurrentSpeedPercentProperty =
        DependencyProperty.Register(nameof(CurrentSpeedPercent), typeof(double?), typeof(FanCurveEditor),
            new PropertyMetadata(null, OnLiveChanged));

    public static readonly DependencyProperty IsEditableProperty =
        DependencyProperty.Register(nameof(IsEditable), typeof(bool), typeof(FanCurveEditor),
            new PropertyMetadata(true, OnStateChanged));

    public static readonly DependencyProperty IsAvailableProperty =
        DependencyProperty.Register(nameof(IsAvailable), typeof(bool), typeof(FanCurveEditor),
            new PropertyMetadata(true, OnStateChanged));

    public static readonly DependencyProperty IsAlertProperty =
        DependencyProperty.Register(nameof(IsAlert), typeof(bool), typeof(FanCurveEditor),
            new PropertyMetadata(false, OnStateChanged));

    public event EventHandler? CurveChanged;

    public List<CurvePoint>? Points { get => (List<CurvePoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public double? CurrentTempC { get => (double?)GetValue(CurrentTempCProperty); set => SetValue(CurrentTempCProperty, value); }
    public double? CurrentSpeedPercent { get => (double?)GetValue(CurrentSpeedPercentProperty); set => SetValue(CurrentSpeedPercentProperty, value); }
    public bool IsEditable { get => (bool)GetValue(IsEditableProperty); set => SetValue(IsEditableProperty, value); }
    public bool IsAvailable { get => (bool)GetValue(IsAvailableProperty); set => SetValue(IsAvailableProperty, value); }
    public bool IsAlert { get => (bool)GetValue(IsAlertProperty); set => SetValue(IsAlertProperty, value); }

    private readonly List<UIElement> _gridElements = new(44);
    private readonly Polygon _fillPolygon = new() { IsHitTestVisible = false };
    private readonly Polyline _curveLine = new() { StrokeThickness = 2.2, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
    private readonly Line _liveCrosshair = new() { StrokeThickness = 1.0, StrokeDashArray = CrosshairDash, Opacity = 0.6, IsHitTestVisible = false };
    private readonly Ellipse _liveHalo = new() { Width = 18, Height = 18, Opacity = 0.25, IsHitTestVisible = false };
    private readonly Ellipse _liveDot = new() { Width = 8, Height = 8, StrokeThickness = 2, IsHitTestVisible = false };
    private readonly Ellipse[] _handles = new Ellipse[MaxPoints];
    private readonly Border _dragTooltip;
    private readonly TextBlock _dragTooltipText;
    private readonly Border _naOverlay;

    private List<CurvePoint> _normalizedPoints = new();
    private List<CurvePoint>? _dragBasePoints;
    private double _lastGridW = -1;
    private double _lastGridH = -1;
    private int _lastSpeedRounded = int.MinValue;
    private int _lastTempRounded = int.MinValue;
    private int _dragIndex = -1;

    public FanCurveEditor()
    {
        InitializeComponent();

        _naOverlay = new Border
        {
            CornerRadius = new CornerRadius(6),
            Visibility = Visibility.Collapsed,
            Child = new TextBlock
            {
                Text = "N/A",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        _dragTooltipText = new TextBlock
        {
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White
        };
        _dragTooltip = new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = _dragTooltipText
        };

        ChartCanvas.Children.Add(_fillPolygon);
        ChartCanvas.Children.Add(_curveLine);
        ChartCanvas.Children.Add(_liveCrosshair);
        ChartCanvas.Children.Add(_liveHalo);
        ChartCanvas.Children.Add(_liveDot);

        for (int i = 0; i < MaxPoints; i++)
        {
            var handle = new Ellipse
            {
                Width = 10,
                Height = 10,
                StrokeThickness = 2,
                Tag = i,
                Visibility = Visibility.Collapsed
            };
            handle.MouseLeftButtonDown += OnNodeMouseLeftDown;
            handle.MouseRightButtonDown += OnNodeMouseRightDown;
            _handles[i] = handle;
            ChartCanvas.Children.Add(handle);
        }

        ChartCanvas.Children.Add(_dragTooltip);
        ChartCanvas.Children.Add(_naOverlay);

        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged += OnThemeChanged;
            RefreshThemeAndVisuals();
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) RefreshThemeAndVisuals();
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        _lastGridW = -1;
        RefreshThemeAndVisuals();
    }

    private void RefreshThemeAndVisuals()
    {
        if (!IsVisible) return;
        UpdateGridIfNeeded();
        UpdateCurveVisual();
        UpdateLiveMarker(force: true);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static void OnPointsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FanCurveEditor editor) return;
        editor._normalizedPoints = FanCurveEngine.Normalize(editor.Points);
        if (!editor.IsVisible) return;
        editor.UpdateCurveVisual();
        editor.UpdateLiveMarker(force: true);
    }

    private static void OnLiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FanCurveEditor editor || !editor.IsVisible) return;
        editor.UpdateLiveMarker(force: false);
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FanCurveEditor editor || !editor.IsVisible) return;
        editor.UpdateCurveVisual();
        editor.UpdateLiveMarker(force: true);
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e) => RefreshThemeAndVisuals();

    private double PlotWidth => Math.Max(10, ChartCanvas.ActualWidth - PadLeft - PadRight);
    private double PlotHeight => Math.Max(10, ChartCanvas.ActualHeight - PadTop - PadBottom);

    private Point ToCanvas(double tempC, double speedPct)
    {
        var tx = (Math.Clamp(tempC, FanCurveEngine.MinTempC, FanCurveEngine.MaxTempC) - FanCurveEngine.MinTempC)
                 / (FanCurveEngine.MaxTempC - FanCurveEngine.MinTempC);
        var sy = Math.Clamp(speedPct, 0, 100) / 100.0;
        return new Point(PadLeft + tx * PlotWidth, PadTop + (1.0 - sy) * PlotHeight);
    }

    private (double tempC, double speedPct) FromCanvas(Point p)
    {
        var tx = Math.Clamp((p.X - PadLeft) / PlotWidth, 0, 1);
        var sy = Math.Clamp(1.0 - (p.Y - PadTop) / PlotHeight, 0, 1);
        var temp = Math.Round(FanCurveEngine.MinTempC + tx * (FanCurveEngine.MaxTempC - FanCurveEngine.MinTempC), 0);
        var speed = Math.Round(sy * 100.0, 0);
        return (temp, speed);
    }

    private void UpdateGridIfNeeded()
    {
        var w = ChartCanvas.ActualWidth;
        var h = ChartCanvas.ActualHeight;
        if (w < 40 || h < 40) return;
        if (Math.Abs(w - _lastGridW) < 0.5 && Math.Abs(h - _lastGridH) < 0.5) return;

        _lastGridW = w;
        _lastGridH = h;

        foreach (var el in _gridElements)
            ChartCanvas.Children.Remove(el);
        _gridElements.Clear();

        var gridBrush = ThemeManager.GetBrush("GraphGridBrush", Color.FromRgb(0x20, 0x26, 0x35));
        var axisBrush = ThemeManager.GetBrush("LineStrongBrush", Color.FromRgb(0x3B, 0x44, 0x5C));
        var labelBrush = ThemeManager.GetBrush("InkMutedBrush", Color.FromRgb(0x64, 0x74, 0x8B));

        int insertAt = 0;
        for (int s = 0; s <= 100; s += 20)
        {
            var py = ToCanvas(10, s).Y;
            var hLine = new Line
            {
                X1 = PadLeft, X2 = PadLeft + PlotWidth,
                Y1 = py, Y2 = py,
                Stroke = s == 0 ? axisBrush : gridBrush,
                StrokeThickness = s == 0 ? 1.1 : 1,
                IsHitTestVisible = false
            };
            _gridElements.Add(hLine);
            ChartCanvas.Children.Insert(insertAt++, hLine);

            var yLabel = new TextBlock { Text = s.ToString(), FontSize = 8.5, Foreground = labelBrush, IsHitTestVisible = false };
            Canvas.SetLeft(yLabel, s == 100 ? 0 : 4);
            Canvas.SetTop(yLabel, py - 5.5);
            _gridElements.Add(yLabel);
            ChartCanvas.Children.Insert(insertAt++, yLabel);
        }

        for (int t = 10; t <= 100; t += 10)
        {
            var px = ToCanvas(t, 0).X;
            var vLine = new Line
            {
                X1 = px, X2 = px,
                Y1 = PadTop, Y2 = PadTop + PlotHeight,
                Stroke = t == 10 ? axisBrush : gridBrush,
                StrokeThickness = t == 10 ? 1.1 : 1,
                IsHitTestVisible = false
            };
            _gridElements.Add(vLine);
            ChartCanvas.Children.Insert(insertAt++, vLine);

            if (t % 20 == 0 || t == 10 || t == 100)
            {
                var xLabel = new TextBlock { Text = $"{t}°", FontSize = 8.5, Foreground = labelBrush, IsHitTestVisible = false };
                Canvas.SetLeft(xLabel, px - (t == 100 ? 12 : 7));
                Canvas.SetTop(xLabel, PadTop + PlotHeight + 3);
                _gridElements.Add(xLabel);
                ChartCanvas.Children.Insert(insertAt++, xLabel);
            }
        }
    }

    private void UpdateCurveVisual()
    {
        if (ChartCanvas.ActualWidth < 40 || ChartCanvas.ActualHeight < 40) return;

        var surfaceBrush = ThemeManager.GetBrush("SurfaceBrush", Color.FromRgb(0x14, 0x18, 0x21));
        var accentBrush = ThemeManager.GetBrush("AccentBrush", Color.FromRgb(0x3B, 0x82, 0xF6));
        var alertBrush = ThemeManager.GetBrush("DangerBrush", Color.FromRgb(0xEF, 0x44, 0x44));
        var mutedBrush = ThemeManager.GetBrush("InkMutedBrush", Color.FromRgb(0x64, 0x74, 0x8B));
        var fillBrush = ThemeManager.GetBrush(IsAlert ? "AlertFillBrush" : "CurveFillBrush", Color.FromArgb(0x36, 0x3B, 0x82, 0xF6));

        if (!IsAvailable)
        {
            _fillPolygon.Visibility = Visibility.Collapsed;
            _curveLine.Visibility = Visibility.Collapsed;
            _liveCrosshair.Visibility = Visibility.Collapsed;
            _liveHalo.Visibility = Visibility.Collapsed;
            _liveDot.Visibility = Visibility.Collapsed;
            _dragTooltip.Visibility = Visibility.Collapsed;
            foreach (var h in _handles) h.Visibility = Visibility.Collapsed;

            _naOverlay.Background = ThemeManager.GetBrush("SurfaceElevatedBrush", Color.FromRgb(0x1B, 0x20, 0x2C));
            if (_naOverlay.Child is TextBlock tb) tb.Foreground = mutedBrush;
            _naOverlay.Width = PlotWidth;
            _naOverlay.Height = PlotHeight;
            Canvas.SetLeft(_naOverlay, PadLeft);
            Canvas.SetTop(_naOverlay, PadTop);
            _naOverlay.Visibility = Visibility.Visible;
            return;
        }

        _naOverlay.Visibility = Visibility.Collapsed;

        var pts = _normalizedPoints;
        if (pts.Count == 0)
        {
            pts = FanCurveEngine.Normalize(Points);
            _normalizedPoints = pts;
        }
        if (pts.Count == 0) return;

        var activeStroke = IsAlert ? alertBrush : accentBrush;
        _curveLine.Stroke = activeStroke;
        _fillPolygon.Fill = fillBrush;
        _liveCrosshair.Stroke = activeStroke;
        _liveHalo.Fill = activeStroke;
        _liveDot.Fill = activeStroke;
        _liveDot.Stroke = surfaceBrush;
        _dragTooltip.Background = activeStroke;

        HintReadout.Text = IsAlert ? "FAIL-SAFE 100%" : (pts.Count >= MaxPoints ? $"MAX {MaxPoints} PTS · RMB -" : "LMB + / RMB -");
        HintReadout.Foreground = IsAlert ? alertBrush : mutedBrush;

        _fillPolygon.Visibility = Visibility.Visible;
        _curveLine.Visibility = Visibility.Visible;

        var leftEdge = ToCanvas(FanCurveEngine.MinTempC, pts[0].SpeedPercent);
        var rightEdge = ToCanvas(FanCurveEngine.MaxTempC, pts[^1].SpeedPercent);
        var bottomLeft = ToCanvas(FanCurveEngine.MinTempC, 0);
        var bottomRight = ToCanvas(FanCurveEngine.MaxTempC, 0);

        var linePoints = new PointCollection(pts.Count + 2) { leftEdge };
        var fillPoints = new PointCollection(pts.Count + 4) { bottomLeft, leftEdge };

        for (int i = 0; i < pts.Count; i++)
        {
            var cp = ToCanvas(pts[i].TempC, pts[i].SpeedPercent);
            linePoints.Add(cp);
            fillPoints.Add(cp);
        }

        linePoints.Add(rightEdge);
        fillPoints.Add(rightEdge);
        fillPoints.Add(bottomRight);

        _curveLine.Points = linePoints;
        _fillPolygon.Points = fillPoints;

        for (int i = 0; i < MaxPoints; i++)
        {
            var handle = _handles[i];
            if (i < pts.Count)
            {
                var p = pts[i];
                var cp = ToCanvas(p.TempC, p.SpeedPercent);
                var isDragging = i == _dragIndex;
                var size = isDragging ? 13 : 10;

                handle.Width = size;
                handle.Height = size;
                handle.Stroke = activeStroke;
                handle.Fill = isDragging ? activeStroke : surfaceBrush;
                handle.Cursor = IsEditable ? Cursors.SizeAll : Cursors.Arrow;
                handle.Visibility = Visibility.Visible;
                Canvas.SetLeft(handle, cp.X - size * 0.5);
                Canvas.SetTop(handle, cp.Y - size * 0.5);

                if (isDragging)
                {
                    _dragTooltipText.Text = $"{p.TempC:0}°C · {p.SpeedPercent:0}%";
                    _dragTooltip.Visibility = Visibility.Visible;
                    var tipX = Math.Clamp(cp.X - 30, PadLeft, PadLeft + PlotWidth - 64);
                    var tipY = cp.Y < PadTop + 26 ? cp.Y + 12 : cp.Y - 24;
                    Canvas.SetLeft(_dragTooltip, tipX);
                    Canvas.SetTop(_dragTooltip, tipY);
                }
            }
            else
            {
                handle.Visibility = Visibility.Collapsed;
            }
        }

        if (_dragIndex < 0)
            _dragTooltip.Visibility = Visibility.Collapsed;
    }

    private void UpdateLiveMarker(bool force)
    {
        var speedRounded = IsAvailable && CurrentSpeedPercent.HasValue ? (int)Math.Round(CurrentSpeedPercent.Value) : int.MinValue;
        var tempRounded = IsAvailable && CurrentTempC.HasValue ? (int)Math.Round(CurrentTempC.Value) : int.MinValue;

        if (!force && speedRounded == _lastSpeedRounded && tempRounded == _lastTempRounded)
            return;

        _lastSpeedRounded = speedRounded;
        _lastTempRounded = tempRounded;

        SpeedReadout.Text = speedRounded != int.MinValue ? $"{speedRounded}%" : "--%";
        TempReadout.Text = tempRounded != int.MinValue ? $"{tempRounded}°C" : "--°C";

        if (!IsAvailable || tempRounded == int.MinValue || _normalizedPoints.Count == 0 || ChartCanvas.ActualWidth < 40)
        {
            _liveCrosshair.Visibility = Visibility.Collapsed;
            _liveHalo.Visibility = Visibility.Collapsed;
            _liveDot.Visibility = Visibility.Collapsed;
            return;
        }

        var liveSpeed = FanCurveEngine.Evaluate(_normalizedPoints, tempRounded);
        var livePt = ToCanvas(tempRounded, liveSpeed);

        _liveCrosshair.X1 = livePt.X;
        _liveCrosshair.X2 = livePt.X;
        _liveCrosshair.Y1 = livePt.Y;
        _liveCrosshair.Y2 = PadTop + PlotHeight;
        _liveCrosshair.Visibility = Visibility.Visible;

        Canvas.SetLeft(_liveHalo, livePt.X - 9);
        Canvas.SetTop(_liveHalo, livePt.Y - 9);
        _liveHalo.Visibility = Visibility.Visible;

        Canvas.SetLeft(_liveDot, livePt.X - 4);
        Canvas.SetTop(_liveDot, livePt.Y - 4);
        _liveDot.Visibility = Visibility.Visible;
    }

    private void OnNodeMouseLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsEditable || !IsAvailable || sender is not Ellipse el || el.Tag is not int idx)
            return;

        _dragIndex = idx;
        _dragBasePoints = _normalizedPoints.Select(p => p.Clone()).ToList();
        ChartCanvas.CaptureMouse();
        UpdateCurveVisual();
        e.Handled = true;
    }

    private void OnNodeMouseRightDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsEditable || !IsAvailable || sender is not Ellipse el || el.Tag is not int idx)
            return;

        var list = FanCurveEngine.Normalize(Points);
        if (list.Count > 2 && idx >= 0 && idx < list.Count)
        {
            list.RemoveAt(idx);
            Points = FanCurveEngine.Normalize(list);
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }

        e.Handled = true;
    }

    private void OnCanvasLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsEditable || !IsAvailable || _dragIndex >= 0)
            return;

        var pos = e.GetPosition(ChartCanvas);
        if (pos.X < PadLeft || pos.X > PadLeft + PlotWidth || pos.Y < PadTop || pos.Y > PadTop + PlotHeight)
            return;

        var list = FanCurveEngine.Normalize(Points);
        if (list.Count >= MaxPoints)
            return;

        var (temp, speed) = FromCanvas(pos);
        list.Add(new CurvePoint(temp, speed));
        Points = FanCurveEngine.Normalize(list);
        CurveChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragIndex < 0 || !IsEditable || e.LeftButton != MouseButtonState.Pressed || _dragBasePoints is null)
            return;

        var list = _dragBasePoints.Select(p => p.Clone()).ToList();
        if (_dragIndex >= list.Count)
        {
            _dragIndex = -1;
            _dragBasePoints = null;
            return;
        }

        var (temp, speed) = FromCanvas(e.GetPosition(ChartCanvas));

        double minT = _dragIndex > 0 ? Math.Min(FanCurveEngine.MaxTempC, list[_dragIndex - 1].TempC + 1) : FanCurveEngine.MinTempC;
        double maxT = _dragIndex < list.Count - 1 ? Math.Max(FanCurveEngine.MinTempC, list[_dragIndex + 1].TempC - 1) : FanCurveEngine.MaxTempC;
        double minS = _dragIndex > 0 ? list[_dragIndex - 1].SpeedPercent : 0;
        double maxS = _dragIndex < list.Count - 1 ? list[_dragIndex + 1].SpeedPercent : 100;

        list[_dragIndex] = new CurvePoint(
            Math.Clamp(temp, Math.Min(minT, maxT), Math.Max(minT, maxT)),
            Math.Clamp(speed, Math.Min(minS, maxS), Math.Max(minS, maxS)));

        _normalizedPoints = list;
        UpdateCurveVisual();
        UpdateLiveMarker(force: true);
    }

    private void OnCanvasMouseUp(object sender, MouseEventArgs e)
    {
        if (_dragIndex >= 0)
        {
            _dragIndex = -1;
            _dragBasePoints = null;
            _dragTooltip.Visibility = Visibility.Collapsed;
            ChartCanvas.ReleaseMouseCapture();
            Points = FanCurveEngine.Normalize(_normalizedPoints);
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
