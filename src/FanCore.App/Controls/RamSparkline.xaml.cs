using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FanCore.App.Services;

namespace FanCore.App.Controls;

public partial class RamSparkline : UserControl
{
    public static readonly DependencyProperty ValuesProperty =
        DependencyProperty.Register(nameof(Values), typeof(IEnumerable<double>), typeof(RamSparkline),
            new PropertyMetadata(null, OnValuesChanged));

    public static readonly DependencyProperty StrokeBrushProperty =
        DependencyProperty.Register(nameof(StrokeBrush), typeof(Brush), typeof(RamSparkline),
            new PropertyMetadata(null, OnStrokeChanged));

    public IEnumerable<double>? Values
    {
        get => (IEnumerable<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush? StrokeBrush
    {
        get => (Brush?)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public RamSparkline()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged += OnThemeChanged;
            ApplyStrokeAndFill();
        };
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Redraw();
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyStrokeAndFill();

    private static void OnStrokeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RamSparkline spark)
            spark.ApplyStrokeAndFill();
    }

    private void ApplyStrokeAndFill()
    {
        var stroke = StrokeBrush ?? ThemeManager.GetBrush("AccentBrush", Color.FromRgb(0x3B, 0x82, 0xF6));
        TrendLine.Stroke = stroke;

        if (stroke is SolidColorBrush scb)
        {
            var top = Color.FromArgb(0x38, scb.Color.R, scb.Color.G, scb.Color.B);
            var bottom = Color.FromArgb(0x04, scb.Color.R, scb.Color.G, scb.Color.B);
            var grad = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1));
            grad.Freeze();
            AreaFill.Fill = grad;
        }
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RamSparkline spark) return;

        if (e.OldValue is INotifyCollectionChanged oldCol)
            oldCol.CollectionChanged -= spark.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newCol)
            newCol.CollectionChanged += spark.OnCollectionChanged;

        if (spark.IsVisible)
            spark.Redraw();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (IsVisible) Redraw();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible) Redraw();
    }

    private void Redraw()
    {
        var w = PlotCanvas.ActualWidth;
        var h = PlotCanvas.ActualHeight;
        if (w <= 2 || h <= 2) return;

        MidLine.X1 = 0;
        MidLine.X2 = w;
        MidLine.Y1 = h * 0.5;
        MidLine.Y2 = h * 0.5;

        if (Values is not IList<double> list || list.Count < 2)
        {
            if (TrendLine.Points.Count > 0) TrendLine.Points.Clear();
            if (AreaFill.Points.Count > 0) AreaFill.Points.Clear();
            return;
        }

        var linePts = new PointCollection(list.Count);
        var fillPts = new PointCollection(list.Count + 2) { new Point(0, h) };
        double padTop = 3;
        double plotH = Math.Max(4, h - padTop - 2);

        for (int i = 0; i < list.Count; i++)
        {
            var x = (i / (double)(list.Count - 1)) * w;
            var pct = Math.Clamp(list[i], 0, 100);
            var y = padTop + (1.0 - pct / 100.0) * plotH;
            var pt = new Point(x, y);
            linePts.Add(pt);
            fillPts.Add(pt);
        }

        fillPts.Add(new Point(w, h));
        TrendLine.Points = linePts;
        AreaFill.Points = fillPts;
    }
}
