using System.Windows;
using System.Windows.Media;

namespace EasyPassVault.App;

/// <summary>A small filled circle that shows how much of the period of a one-time code is left.</summary>
public sealed class TimerPie : FrameworkElement
{
    public static readonly DependencyProperty LeftPartProperty = DependencyProperty.Register(nameof(LeftPart), typeof(double),
        typeof(TimerPie), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsLateProperty = DependencyProperty.Register(nameof(IsLate), typeof(bool),
        typeof(TimerPie), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>From 1 at the beginning of the period to 0 at its end.</summary>
    public double LeftPart { get => (double)GetValue(LeftPartProperty); set => SetValue(LeftPartProperty, value); }
    public bool IsLate { get => (bool)GetValue(IsLateProperty); set => SetValue(IsLateProperty, value); }

    private static readonly Brush Track = Paint.TimerTrack, LateTrack = Paint.TimerLateTrack,
        Fill = Paint.AccentMark, LateFill = Paint.LateInk;

    protected override void OnRender(DrawingContext context)
    {
        double radius = Math.Min(ActualWidth, ActualHeight) / 2, left = Math.Clamp(LeftPart, 0, 1);
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var fill = IsLate ? LateFill : Fill;
        context.DrawEllipse(left > 0.999 ? fill : IsLate ? LateTrack : Track, null, center, radius, radius);
        if (left is < 0.001 or > 0.999) return;
        // The filled part ends at twelve o'clock and gets smaller clockwise.
        double angle = (1 - left) * 2 * Math.PI;
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(center, isFilled: true, isClosed: true);
            draw.LineTo(new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)), true, false);
            draw.ArcTo(new Point(center.X, center.Y - radius), new Size(radius, radius), 0, left > 0.5, SweepDirection.Clockwise, true, false);
        }
        shape.Freeze();
        context.DrawGeometry(fill, null, shape);
    }
}
