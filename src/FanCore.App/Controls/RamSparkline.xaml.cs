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

    public IEnumerable<double>? Values
    {
        get => (IEnumerable<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public RamSparkline()
    {
        InitializeComponent();
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not RamSparkline spark) return;

        if (e.OldValue is INotifyCollectionChanged oldCol)
            oldCol.CollectionChanged -= spark.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newCol)
            newCol.CollectionChanged += spark.OnCollectionChanged;

        spark.Redraw();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Redraw();
    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        var w = PlotCanvas.ActualWidth;
        var h = PlotCanvas.ActualHeight;
        if (w <= 2 || h <= 2) return;

        MidLine.X1 = 0;
        MidLine.X2 = w;
        MidLine.Y1 = h * 0.5;
        MidLine.Y2 = h * 0.5;

        var list = Values?.ToList();
        if (list is null || list.Count < 2)
        {
            TrendLine.Points.Clear();
            return;
        }

        var pts = new PointCollection(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var x = (i / (double)(list.Count - 1)) * w;
            var pct = Math.Clamp(list[i], 0, 100);
            var y = h - (pct / 100.0) * h;
            pts.Add(new Point(x, y));
        }
        TrendLine.Points = pts;
    }
}
