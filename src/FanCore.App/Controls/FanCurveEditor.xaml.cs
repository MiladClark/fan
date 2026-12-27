using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using FanCore.Core.Models;
using FanCore.Core.Services;

namespace FanCore.App.Controls;

public partial class FanCurveEditor : UserControl
{
    private const double PadLeft = 24;
    private const double PadRight = 8;
    private const double PadTop = 6;
    private const double PadBottom = 18;
    private const int MaxPoints = 8;

    private static readonly SolidColorBrush GridLineBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEC, 0xEE, 0xF2)));
    private static readonly SolidColorBrush AxisBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)));
    private static readonly SolidColorBrush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)));
    private static readonly SolidColorBrush CurveStrokeBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1B)));
    private static readonly SolidColorBrush CurveFillBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x12, 0x18, 0x18, 0x1B)));
    private static readonly SolidColorBrush LiveDotBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly SolidColorBrush LiveHaloBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x24, 0x25, 0x63, 0xEB)));
    private static readonly SolidColorBrush AlertStrokeBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)));
    private static readonly SolidColorBrush AlertFillBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x18, 0xDC, 0x26, 0x26)));
    private static readonly SolidColorBrush DisabledOverlayBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)));
    private static readonly DoubleCollection CrosshairDash = Freeze(new DoubleCollection { 2, 2 });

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

    public List<CurvePoint>? Points
    {
        get => (List<CurvePoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double? CurrentTempC
    {
        get => (double?)GetValue(CurrentTempCProperty);
        set => SetValue(CurrentTempCProperty, value);
    }

    public double? CurrentSpeedPercent
    {
        get => (double?)GetValue(CurrentSpeedPercentProperty);
        set => SetValue(CurrentSpeedPercentProperty, value);
    }

    public bool IsEditable
    {
        get => (bool)GetValue(IsEditableProperty);
        set => SetValue(IsEditableProperty, value);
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

    // Persistent reusable WPF visual elements (zero Children.Clear churn per tick!)
    private readonly List<UIElement> _gridElements = new(44);
    private readonly Polygon _fillPolygon = new() { Fill = CurveFillBrush, IsHitTestVisible = false };
    private readonly Polyline _curveLine = new() { Stroke = CurveStrokeBrush, StrokeThickness = 1.75, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
    private readonly Line _liveCrosshair = new() { Stroke = LiveDotBrush, StrokeThickness = 0.8, StrokeDashArray = CrosshairDash, Opacity = 0.55, IsHitTestVisible = false };
    private readonly Ellipse _liveHalo = new() { Width = 14, Height = 14, Fill = LiveHaloBrush, IsHitTestVisible = false };
    private readonly Ellipse _liveDot = new() { Width = 7, Height = 7, Fill = LiveDotBrush, Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false };
    private readonly Ellipse[] _handles = new Ellipse[MaxPoints];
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
            Background = DisabledOverlayBrush,
            Visibility = Visibility.Collapsed,
            Child = new TextBlock
            {
                Text = "N/A",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = LabelBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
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
                Width = 9,
                Height = 9,
                Fill = Brushes.White,
                Stroke = CurveStrokeBrush,
                StrokeThickness = 1.75,
                Tag = i,
                Visibility = Visibility.Collapsed
            };
            handle.MouseLeftButtonDown += OnNodeMouseLeftDown;
            handle.MouseRightButtonDown += OnNodeMouseRightDown;
            _handles[i] = handle;
            ChartCanvas.Children.Add(handle);
        }

        ChartCanvas.Children.Add(_naOverlay);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                UpdateGridIfNeeded();
                UpdateCurveVisual();
                UpdateLiveMarker(force: true);
            }
        };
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

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsVisible) return;
        UpdateGridIfNeeded();
        UpdateCurveVisual();
        UpdateLiveMarker(force: true);
    }

    private double PlotWidth => Math.Max(10, ChartCanvas.ActualWidth - PadLeft - PadRight);
    private double PlotHeight => Math.Max(10, ChartCanvas.ActualHeight - PadTop - PadBottom);

    private Point ToCanvas(double tempC, double speedPct)
    {
        var tx = (Math.Clamp(tempC, FanCurveEngine.MinTempC, FanCurveEngine.MaxTempC) - FanCurveEngine.MinTempC)
                 / (FanCurveEngine.MaxTempC - FanCurveEngine.MinTempC);
        var sy = Math.Clamp(speedPct, 0, 100) / 100.0;

        return new Point(
            PadLeft + tx * PlotWidth,
            PadTop + (1.0 - sy) * PlotHeight);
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

        int insertAt = 0;
        // Horizontal speed % gridlines from 0% to 100% (fixes missing 0-10% Zero-RPM region)
        for (int s = 0; s <= 100; s += 10)
        {
            var py = ToCanvas(10, s).Y;
            var hLine = new Line
            {
                X1 = PadLeft,
                X2 = PadLeft + PlotWidth,
                Y1 = py,
                Y2 = py,
                Stroke = s == 0 ? AxisBrush : GridLineBrush,
                StrokeThickness = s == 0 ? 0.9 : 1,
                IsHitTestVisible = false
            };
            _gridElements.Add(hLine);
            ChartCanvas.Children.Insert(insertAt++, hLine);

            if (s % 20 == 0)
            {
                var yLabel = new TextBlock { Text = s.ToString(), FontSize = 8.5, Foreground = LabelBrush, IsHitTestVisible = false };
                Canvas.SetLeft(yLabel, s == 100 ? 0 : 4);
                Canvas.SetTop(yLabel, py - 5.5);
                _gridElements.Add(yLabel);
                ChartCanvas.Children.Insert(insertAt++, yLabel);
            }
        }

        // Vertical temperature °C gridlines from 10°C to 100°C
        for (int t = 10; t <= 100; t += 10)
        {
            var px = ToCanvas(t, 0).X;
            var vLine = new Line
            {
                X1 = px,
                X2 = px,
                Y1 = PadTop,
                Y2 = PadTop + PlotHeight,
                Stroke = t == 10 ? AxisBrush : GridLineBrush,
                StrokeThickness = t == 10 ? 0.9 : 1,
                IsHitTestVisible = false
            };
            _gridElements.Add(vLine);
            ChartCanvas.Children.Insert(insertAt++, vLine);

            if (t % 20 == 0 || t == 10 || t == 100)
            {
                var xLabel = new TextBlock { Text = t.ToString(), FontSize = 8.5, Foreground = LabelBrush, IsHitTestVisible = false };
                Canvas.SetLeft(xLabel, px - (t == 100 ? 10 : 6));
                Canvas.SetTop(xLabel, PadTop + PlotHeight + 3);
                _gridElements.Add(xLabel);
                ChartCanvas.Children.Insert(insertAt++, xLabel);
            }
        }
    }

    private void UpdateCurveVisual()
    {
        if (ChartCanvas.ActualWidth < 40 || ChartCanvas.ActualHeight < 40) return;

        if (!IsAvailable)
        {
            _fillPolygon.Visibility = Visibility.Collapsed;
            _curveLine.Visibility = Visibility.Collapsed;
            _liveCrosshair.Visibility = Visibility.Collapsed;
            _liveHalo.Visibility = Visibility.Collapsed;
            _liveDot.Visibility = Visibility.Collapsed;
            foreach (var h in _handles) h.Visibility = Visibility.Collapsed;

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

        _curveLine.Stroke = IsAlert ? AlertStrokeBrush : CurveStrokeBrush;
        _fillPolygon.Fill = IsAlert ? AlertFillBrush : CurveFillBrush;
        HintReadout.Text = IsAlert ? "FAIL-SAFE 100%" : (pts.Count >= MaxPoints ? $"MAX {MaxPoints} PTS · RMB -" : "LMB + / RMB -");
        HintReadout.Foreground = IsAlert ? AlertStrokeBrush : LabelBrush;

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
                var size = isDragging ? 11 : 9;

                handle.Width = size;
                handle.Height = size;
                handle.Fill = isDragging ? CurveStrokeBrush : Brushes.White;
                handle.Cursor = IsEditable ? Cursors.SizeAll : Cursors.Arrow;
                handle.Visibility = Visibility.Visible;
                Canvas.SetLeft(handle, cp.X - size * 0.5);
                Canvas.SetTop(handle, cp.Y - size * 0.5);
            }
            else
            {
                handle.Visibility = Visibility.Collapsed;
            }
        }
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

        Canvas.SetLeft(_liveHalo, livePt.X - 7);
        Canvas.SetTop(_liveHalo, livePt.Y - 7);
        _liveHalo.Visibility = Visibility.Visible;

        Canvas.SetLeft(_liveDot, livePt.X - 3.5);
        Canvas.SetTop(_liveDot, livePt.Y - 3.5);
        _liveDot.Visibility = Visibility.Visible;
    }

    private void OnNodeMouseLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsEditable || !IsAvailable || sender is not Ellipse el || el.Tag is not int idx)
            return;

        _dragIndex = idx;
        _dragBasePoints = _normalizedPoints.Select(p => p.Clone()).ToList();
        ChartCanvas.CaptureMouse();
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

        // Clamp non-destructively inside neighboring points so releasing/re-dragging never wrecks other nodes.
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
            ChartCanvas.ReleaseMouseCapture();
            Points = FanCurveEngine.Normalize(_normalizedPoints);
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}

