using System.Windows;
using System.Windows.Controls;

namespace EasyPassVault.App;

/// <summary>
/// What an empty search field shows (window-search-key.html): the hint on the left and the key of the field on the right. When there is no
/// room for both, the key goes and the hint stays. It never makes the field wider.
/// </summary>
public sealed class HintLine : Panel
{
    private const double Gap = 8;

    protected override Size MeasureOverride(Size room)
    {
        if (InternalChildren.Count != 2) return new();
        UIElement hint = InternalChildren[0], key = InternalChildren[1];
        hint.Measure(new Size(double.PositiveInfinity, room.Height));
        key.Measure(new Size(double.PositiveInfinity, room.Height));
        double wanted = hint.DesiredSize.Width, height = Math.Max(hint.DesiredSize.Height, key.DesiredSize.Height);
        HasRoom = wanted + Gap + key.DesiredSize.Width <= room.Width;
        if (wanted > room.Width) hint.Measure(room); // Shortened with "…".
        return new(0, height);
    }

    /// <summary>Whether the key is seen, if its field wants it.</summary>
    internal bool HasRoom { get; private set; }

    protected override Size ArrangeOverride(Size size)
    {
        if (InternalChildren.Count != 2) return size;
        UIElement hint = InternalChildren[0], key = InternalChildren[1];
        void Put(UIElement part, double left, double width) => part.Arrange(new Rect(left, (size.Height - part.DesiredSize.Height) / 2, width, part.DesiredSize.Height));
        Put(hint, 0, Math.Min(size.Width, hint.DesiredSize.Width));
        Put(key, HasRoom ? size.Width - key.DesiredSize.Width : 0, HasRoom ? key.DesiredSize.Width : 0);
        key.Opacity = HasRoom ? 1 : 0;
        return size;
    }
}
