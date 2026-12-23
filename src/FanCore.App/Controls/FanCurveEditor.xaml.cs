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

    private static readonly SolidColorBrush GridLineBrush = new(Color.FromRgb(0xEC, 0xEE, 0xF2));
    private static readonly SolidColorBrush AxisBrush = new(Color.FromRgb(0x18, 0x18, 0x1B));
    private static readonly SolidColorBrush LabelBrush = new(Color.FromRgb(0x9C, 0xA3, 0xAF));
    private static readonly SolidColorBrush CurveStrokeBrush = new(Color.FromRgb(0x18, 0x18, 0x1B));
    private static readonly SolidColorBrush CurveFillBrush = new(Color.FromArgb(0x12, 0x18, 0x18, 0x1B));
    private static readonly SolidColorBrush LiveDotBrush = new(Color.FromRgb(0x25, 0x63, 0xEB));
    private static readonly SolidColorBrush DisabledOverlayBrush = new(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));

    public static readonly DependencyProperty PointsProperty =
        DependencyProperty.Register(nameof(Points), typeof(List<CurvePoint>), typeof(FanCurveEditor),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnDataChanged));

    public static readonly DependencyProperty CurrentTempCProperty =
        DependencyProperty.Register(nameof(CurrentTempC), typeof(double?), typeof(FanCurveEditor),
            new PropertyMetadata(null, OnDataChanged));

    public static readonly DependencyProperty CurrentSpeedPercentProperty =
        DependencyProperty.Register(nameof(CurrentSpeedPercent), typeof(double?), typeof(FanCurveEditor),
            new PropertyMetadata(null, OnDataChanged));

    public static readonly DependencyProperty IsEditableProperty =
        DependencyProperty.Register(nameof(IsEditable), typeof(bool), typeof(FanCurveEditor),
            new PropertyMetadata(true, OnDataChanged));

    public static readonly DependencyProperty IsAvailableProperty =
        DependencyProperty.Register(nameof(IsAvailable), typeof(bool), typeof(FanCurveEditor),
            new PropertyMetadata(true, OnDataChanged));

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

    private int _dragIndex = -1;

    public FanCurveEditor()
    {
        InitializeComponent();
    }

    private static void OnDataChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FanCurveEditor editor)
            editor.Redraw();
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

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

    private void Redraw()
    {
        ChartCanvas.Children.Clear();

        SpeedReadout.Text = IsAvailable && CurrentSpeedPercent.HasValue ? $"{Math.Round(CurrentSpeedPercent.Value):0}%" : "--%";
        TempReadout.Text = IsAvailable && CurrentTempC.HasValue ? $"{Math.Round(CurrentTempC.Value):0}°C" : "--°C";

        if (ChartCanvas.ActualWidth < 40 || ChartCanvas.ActualHeight < 40)
            return;

        // Grid lines 10..100
        for (int v = 10; v <= 100; v += 10)
        {
            var py = ToCanvas(10, v).Y;
            var hLine = new Line
            {
                X1 = PadLeft,
                X2 = PadLeft + PlotWidth,
                Y1 = py,
                Y2 = py,
                Stroke = v == 10 ? AxisBrush : GridLineBrush,
                StrokeThickness = v == 10 ? 0.75 : 1
            };
            ChartCanvas.Children.Add(hLine);

            if (v % 20 == 0 || v == 10 || v == 100)
            {
                var yLabel = new TextBlock
                {
                    Text = v.ToString(),
                    FontSize = 8,
                    Foreground = LabelBrush
                };
                Canvas.SetLeft(yLabel, 2);
                Canvas.SetTop(yLabel, py - 5);
                ChartCanvas.Children.Add(yLabel);
            }

            var px = ToCanvas(v, 0).X;
            var vLine = new Line
            {
                X1 = px,
                X2 = px,
                Y1 = PadTop,
                Y2 = PadTop + PlotHeight,
                Stroke = v == 10 ? AxisBrush : GridLineBrush,
                StrokeThickness = v == 10 ? 0.75 : 1
            };
            ChartCanvas.Children.Add(vLine);

            if (v % 20 == 0 || v == 10 || v == 100)
            {
                var xLabel = new TextBlock
                {
                    Text = v.ToString(),
                    FontSize = 8,
                    Foreground = LabelBrush
                };
                Canvas.SetLeft(xLabel, px - (v == 100 ? 9 : 6));
                Canvas.SetTop(xLabel, PadTop + PlotHeight + 3);
                ChartCanvas.Children.Add(xLabel);
            }
        }

        if (!IsAvailable)
        {
            var overlay = new Border
            {
                Width = PlotWidth,
                Height = PlotHeight,
                Background = DisabledOverlayBrush,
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
            Canvas.SetLeft(overlay, PadLeft);
            Canvas.SetTop(overlay, PadTop);
            ChartCanvas.Children.Add(overlay);
            return;
        }

        var pts = FanCurveEngine.Normalize(Points);
        if (pts.Count == 0) return;

        // Subtle area polygon under curve (extending flat to left/right bounds)
        var leftEdge = ToCanvas(FanCurveEngine.MinTempC, pts[0].SpeedPercent);
        var rightEdge = ToCanvas(FanCurveEngine.MaxTempC, pts[^1].SpeedPercent);
        var bottomLeft = ToCanvas(FanCurveEngine.MinTempC, 0);
        var bottomRight = ToCanvas(FanCurveEngine.MaxTempC, 0);

        var linePoints = new PointCollection { leftEdge };
        var fillPoints = new PointCollection { bottomLeft, leftEdge };

        foreach (var p in pts)
        {
            var cp = ToCanvas(p.TempC, p.SpeedPercent);
            linePoints.Add(cp);
            fillPoints.Add(cp);
        }

        linePoints.Add(rightEdge);
        fillPoints.Add(rightEdge);
        fillPoints.Add(bottomRight);

        ChartCanvas.Children.Add(new Polygon
        {
            Points = fillPoints,
            Fill = CurveFillBrush,
            IsHitTestVisible = false
        });

        ChartCanvas.Children.Add(new Polyline
        {
            Points = linePoints,
            Stroke = CurveStrokeBrush,
            StrokeThickness = 1.75,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        });

        // Live operating point marker on curve
        if (CurrentTempC.HasValue)
        {
            var liveSpeed = FanCurveEngine.Evaluate(pts, CurrentTempC.Value);
            var livePt = ToCanvas(CurrentTempC.Value, liveSpeed);

            // Hairline vertical & horizontal crosshairs
            ChartCanvas.Children.Add(new Line
            {
                X1 = livePt.X,
                X2 = livePt.X,
                Y1 = livePt.Y,
                Y2 = PadTop + PlotHeight,
                Stroke = LiveDotBrush,
                StrokeThickness = 0.8,
                StrokeDashArray = new DoubleCollection { 2, 2 },
                Opacity = 0.55,
                IsHitTestVisible = false
            });

            var liveHalo = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = new SolidColorBrush(Color.FromArgb(0x24, 0x25, 0x63, 0xEB)),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(liveHalo, livePt.X - 7);
            Canvas.SetTop(liveHalo, livePt.Y - 7);
            ChartCanvas.Children.Add(liveHalo);

            var liveDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = LiveDotBrush,
                Stroke = Brushes.White,
                StrokeThickness = 1.5,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(liveDot, livePt.X - 3.5);
            Canvas.SetTop(liveDot, livePt.Y - 3.5);
            ChartCanvas.Children.Add(liveDot);
        }

        // Control node handles
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            var cp = ToCanvas(p.TempC, p.SpeedPercent);
            var isDragging = i == _dragIndex;

            var handle = new Ellipse
            {
                Width = isDragging ? 11 : 9,
                Height = isDragging ? 11 : 9,
                Fill = isDragging ? CurveStrokeBrush : Brushes.White,
                Stroke = CurveStrokeBrush,
                StrokeThickness = 1.75,
                Tag = i,
                Cursor = IsEditable ? Cursors.SizeAll : Cursors.Arrow,
                ToolTip = $"{p.TempC:0}°C → {p.SpeedPercent:0}%"
            };

            if (IsEditable)
            {
                handle.MouseLeftButtonDown += OnNodeMouseLeftDown;
                handle.MouseRightButtonDown += OnNodeMouseRightDown;
            }

            Canvas.SetLeft(handle, cp.X - (isDragging ? 5.5 : 4.5));
            Canvas.SetTop(handle, cp.Y - (isDragging ? 5.5 : 4.5));
            ChartCanvas.Children.Add(handle);
        }
    }

    private void OnNodeMouseLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsEditable || !IsAvailable || sender is not Ellipse el || el.Tag is not int idx)
            return;

        _dragIndex = idx;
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
        if (_dragIndex < 0 || !IsEditable || e.LeftButton != MouseButtonState.Pressed)
            return;

        var list = FanCurveEngine.Normalize(Points);
        if (_dragIndex >= list.Count)
        {
            _dragIndex = -1;
            return;
        }

        var (temp, speed) = FromCanvas(e.GetPosition(ChartCanvas));
        list[_dragIndex] = new CurvePoint(temp, speed);

        // Keep monotonicity while dragging for clean predictable curve feedback
        for (int i = _dragIndex + 1; i < list.Count; i++)
        {
            if (list[i].TempC < list[_dragIndex].TempC + 1)
                list[i].TempC = Math.Min(100, list[_dragIndex].TempC + 1);
            if (list[i].SpeedPercent < list[_dragIndex].SpeedPercent)
                list[i].SpeedPercent = list[_dragIndex].SpeedPercent;
        }
        for (int i = _dragIndex - 1; i >= 0; i--)
        {
            if (list[i].TempC > list[_dragIndex].TempC - 1)
                list[i].TempC = Math.Max(10, list[_dragIndex].TempC - 1);
            if (list[i].SpeedPercent > list[_dragIndex].SpeedPercent)
                list[i].SpeedPercent = list[_dragIndex].SpeedPercent;
        }

        Points = list;
        Redraw();
    }

    private void OnCanvasMouseUp(object sender, MouseEventArgs e)
    {
        if (_dragIndex >= 0)
        {
            _dragIndex = -1;
            ChartCanvas.ReleaseMouseCapture();
            Points = FanCurveEngine.Normalize(Points);
            CurveChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
