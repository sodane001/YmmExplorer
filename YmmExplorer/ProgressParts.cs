using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace YmmExplorer;

/// <summary>true の時に隠す</summary>
public sealed class HiddenWhenTrueConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => System.Windows.Data.Binding.DoNothing;
}

/// <summary>割合(0〜100)を、角の丸い棒で描く</summary>
public sealed class ProgressMeter : FrameworkElement
{
    static FrameworkPropertyMetadata Render(object? v) => new(v, FrameworkPropertyMetadataOptions.AffectsRender);

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ProgressMeter), Render(0.0));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(ProgressMeter), Render(Brushes.DeepSkyBlue));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(ProgressMeter), Render(null));
    public static readonly DependencyProperty IsVerticalProperty = DependencyProperty.Register(nameof(IsVertical), typeof(bool), typeof(ProgressMeter), Render(false));
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(nameof(Radius), typeof(double), typeof(ProgressMeter), Render(3.0));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    /// <summary>下から上へ伸びる棒にする</summary>
    public bool IsVertical { get => (bool)GetValue(IsVerticalProperty); set => SetValue(IsVerticalProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, v = Math.Clamp(Value, 0, 100) / 100;
        if (w <= 0 || h <= 0) return;
        var all = new Rect(0, 0, w, h);
        double r = Math.Min(Radius, Math.Min(w, h) / 2);
        if (IsVertical)
        {
            // 上の角だけ丸くする(下は基準の線にそろえる)
            dc.PushClip(new RectangleGeometry(all));
            if (v > 0) dc.DrawRoundedRectangle(Fill, null, new Rect(0, h * (1 - v), w, h * v + r), r, r);
            dc.Pop();
            return;
        }
        // 角の丸みの外へはみ出さないように、全体の形で切り抜いてから塗る
        dc.PushClip(new RectangleGeometry(all, r, r));
        if (Track != null) dc.DrawRectangle(Track, null, all);
        if (v > 0) dc.DrawRoundedRectangle(Fill, null, new Rect(-r, 0, w * v + r, h), r, r);
        dc.Pop();
    }
}

/// <summary>割合(0〜100)を、輪で描く(上から時計回り)</summary>
public sealed class ProgressRing : FrameworkElement
{
    static FrameworkPropertyMetadata Render(object? v) => new(v, FrameworkPropertyMetadataOptions.AffectsRender);

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ProgressRing), Render(0.0));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(ProgressRing), Render(Brushes.DeepSkyBlue));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Brush), typeof(ProgressRing), Render(Brushes.DimGray));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(ProgressRing), Render(10.0));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight), r = (size - Thickness) / 2, v = Math.Clamp(Value, 0, 100) / 100;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);
        if (v <= 0) return;
        var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (v >= 1) { dc.DrawEllipse(null, pen, c, r, r); return; }
        double a = v * Math.PI * 2;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(c.X, c.Y - r), false, false);
            x.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, v > 0.5, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>子を、比重に合わせた幅で横に並べる(工程の帯)</summary>
public sealed class ProgressWeightPanel : Panel
{
    public static readonly DependencyProperty WeightProperty = DependencyProperty.RegisterAttached(
        "Weight", typeof(int), typeof(ProgressWeightPanel), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static int GetWeight(DependencyObject d) => (int)d.GetValue(WeightProperty);
    public static void SetWeight(DependencyObject d, int value) => d.SetValue(WeightProperty, value);

    const double Gap = 2;

    /// <summary>比重 1 あたりの幅</summary>
    double Unit(double width)
    {
        int total = InternalChildren.Cast<UIElement>().Sum(GetWeight);
        return total == 0 ? 0 : Math.Max(0, width - Gap * (InternalChildren.Count - 1)) / total;
    }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 0 : available.Width, h = 0, unit = Unit(w);
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(unit * GetWeight(c), available.Height));
            h = Math.Max(h, c.DesiredSize.Height);
        }
        return new Size(w, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0, unit = Unit(final.Width);
        foreach (UIElement c in InternalChildren)
        {
            double w = unit * GetWeight(c);
            c.Arrange(new Rect(x, 0, w, final.Height));
            x += w + Gap;
        }
        return final;
    }
}
