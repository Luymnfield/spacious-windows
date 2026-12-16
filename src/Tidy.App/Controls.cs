using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Toolula.Tidy.App;

/// <summary>圆环进度 (侧栏的硬盘卡片、监控页): Value 0…1, 中间可以写字</summary>
public sealed class Ring : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Ring),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Ring),
        new FrameworkPropertyMetadata(Brushes.SteelBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(Ring),
        new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(Ring),
        new FrameworkPropertyMetadata(5.5, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(Ring),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(nameof(TextBrush), typeof(Brush), typeof(Ring),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextSizeProperty = DependencyProperty.Register(nameof(TextSize), typeof(double), typeof(Ring),
        new FrameworkPropertyMetadata(10.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush TextBrush { get => (Brush)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public double TextSize { get => (double)GetValue(TextSizeProperty); set => SetValue(TextSizeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        double r = (size - Thickness) / 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
        double v = Math.Clamp(Value, 0, 1);
        if (v > 0.001)
        {
            var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (v >= 0.999) dc.DrawEllipse(null, pen, c, r, r);
            else
            {
                double a = v * 2 * Math.PI;
                var start = new Point(c.X, c.Y - r);
                var end = new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(start, false, false);
                    ctx.ArcTo(end, new Size(r, r), 0, v > 0.5, SweepDirection.Clockwise, true, false);
                }
                g.Freeze();
                dc.DrawGeometry(null, pen, g);
            }
        }
        if (!string.IsNullOrEmpty(Text))
        {
            var ft = new FormattedText(Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                TextSize, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
        }
    }
}

/// <summary>三档的比例条 (主页): 几段颜色, 按大小分宽度</summary>
public sealed class ProportionBar : FrameworkElement
{
    public (double Value, string BrushKey)[] Parts { get; set; } = [];

    public void Update((double, string)[] parts) { Parts = parts; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var track = ThemeManager.Brush("Tidy.Well");
        dc.DrawRoundedRectangle(track, null, new Rect(0, 0, w, h), h / 2, h / 2);
        double total = Parts.Sum(p => Math.Max(0, p.Value));
        if (total <= 0) return;
        var visible = Parts.Where(p => p.Value > 0).ToArray();
        double pad = 1.5, gap = 2, inner = w - pad * 2 - gap * Math.Max(0, visible.Length - 1);
        double x = pad;
        foreach (var (v, key) in visible)
        {
            double pw = Math.Max(4, inner * v / total);
            dc.DrawRoundedRectangle(ThemeManager.Brush(key), null, new Rect(x, pad, Math.Min(pw, w - pad - x), h - pad * 2), 3, 3);
            x += pw + gap;
        }
    }
}

/// <summary>小折线图 (监控页: 最近 2 分钟)</summary>
public sealed class Sparkline : FrameworkElement
{
    public IReadOnlyList<double> Values { get; private set; } = [];
    public string BrushKey { get; set; } = "Tidy.Accent";
    /// <summary>最大值 (0 = 按数据自动)</summary>
    public double Max { get; set; } = 1;

    public void Update(IReadOnlyList<double> values) { Values = values; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0 || Values.Count < 2) return;
        double max = Max > 0 ? Max : Math.Max(1, Values.Max());
        var brush = ThemeManager.Brush(BrushKey);
        var g = new StreamGeometry();
        var fill = new StreamGeometry();
        int n = Values.Count;
        Point P(int i) => new(w * i / (n - 1), h - 1 - (h - 2) * Math.Clamp(Values[i] / max, 0, 1));
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(P(0), false, false);
            for (int i = 1; i < n; i++) ctx.LineTo(P(i), true, true);
        }
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(0, h), true, true);
            for (int i = 0; i < n; i++) ctx.LineTo(P(i), false, false);
            ctx.LineTo(new Point(w, h), false, false);
        }
        var soft = brush.Clone();
        soft.Opacity = 0.12;
        dc.DrawGeometry(soft, null, fill);
        dc.DrawGeometry(null, new Pen(brush, 1.5) { LineJoin = PenLineJoin.Round }, g);
    }
}
