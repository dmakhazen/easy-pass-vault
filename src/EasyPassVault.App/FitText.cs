using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EasyPassVault.App;

/// <summary>
/// For words that fit in Segoe UI and are a little too long in a wider font: they are drawn smaller, by a fifth at most, instead of
/// being cut. What would need more is shortened or wrapped as before. In Segoe UI nothing changes.
/// </summary>
public sealed class FitText : Decorator
{
    private const double Least = 0.8;
    private double scale = 1;

    protected override Size MeasureOverride(Size constraint)
    {
        scale = 1;
        if (Child is null) return new();
        if (UiFonts.IsDefault || double.IsInfinity(constraint.Width)) { Child.Measure(constraint); return Child.DesiredSize; }
        Child.Measure(new Size(double.PositiveInfinity, constraint.Height));
        var wanted = Child.DesiredSize;
        if (wanted.Width <= constraint.Width || wanted.Width == 0) return wanted;
        scale = constraint.Width / wanted.Width;
        // Much too long, usually a name given by the user: one small line among the others would not help.
        if (scale < Least) { scale = 1; Child.Measure(constraint); return Child.DesiredSize; }
        Child.Measure(new Size(constraint.Width / scale, constraint.Height));
        // The line stays as high as it was.
        return new(Math.Min(constraint.Width, Child.DesiredSize.Width * scale), wanted.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Child is null) return size;
        Child.RenderTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        double height = scale == 1 ? size.Height : Child.DesiredSize.Height;
        Child.Arrange(new Rect(0, scale == 1 ? 0 : (size.Height - height * scale) / 2, size.Width / scale, height));
        return size;
    }
}
