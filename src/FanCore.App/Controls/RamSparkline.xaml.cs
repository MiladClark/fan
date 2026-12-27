using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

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
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Redraw();
        };
    }

    private static void OnStrokeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RamSparkline spark && e.NewValue is Brush brush)
            spark.TrendLine.Stroke = brush;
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
            return;
        }

        var pts = TrendLine.Points;
        pts.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            var x = (i / (double)(list.Count - 1)) * w;
            var pct = Math.Clamp(list[i], 0, 100);
            var y = h - (pct / 100.0) * h;
            pts.Add(new Point(x, y));
        }
    }
}
