using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace EasyPassVault.App;

/// <summary>A picture drawn with the colours of the theme in units of its own and fitted into the element with its proportions kept.</summary>
public abstract class DrawnPicture : FrameworkElement
{
    private static readonly Dictionary<string, Geometry> Shapes = [];
    private DrawingContext to = null!; // Only while OnRender runs.

    /// <summary>The size of the picture as it is drawn.</summary>
    protected abstract Size Units { get; }
    protected abstract void Draw();

    /// <summary>The words are written in the font of the interface: another one draws them again.</summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == TextElement.FontFamilyProperty) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var (width, height) = (Units.Width, Units.Height);
        double scale = Math.Min(ActualWidth / width, ActualHeight / height);
        if (!(scale > 0)) return;
        to = drawing;
        At((ActualWidth - width * scale) / 2, (ActualHeight - height * scale) / 2, scale, Draw);
        to = null!;
    }

    // ----- Parts -----

    /// <summary>The icon of the program: the vector of Assets/VaultIcon.xaml in its square of 256 units.</summary>
    protected void ProgramFile()
    {
        Fill("M54,10 H164 L226,72 V222 Q226,246 202,246 H54 Q30,246 30,222 V34 Q30,10 54,10 Z", Paint.BrandGreen);
        Fill("M164,10 V58 Q164,72 178,72 H226 Z", Paint.BrandPaper);
        Fill("M92,150 V130 C92,108 108,96 130,96 C152,96 168,108 168,130 V150 H153 V130 C153,117 144,111 130,111 C116,111 107,117 107,130 V150 Z", Paint.BrandGold);
        Fill("M92,142 H168 Q182,142 182,156 V206 Q182,220 168,220 H92 Q78,220 78,206 V156 Q78,142 92,142 Z", Paint.BrandGold);
        Fill("M135,178 L140,199 H120 L125,178 A11,11 0 1 1 135,178 Z", Paint.BrandGreen);
    }

    /// <summary>The same without the empty border, by its left upper corner and its width.</summary>
    protected void ProgramFile(double x, double y, double width) => At(x - 30 * width / 196, y - 10 * width / 196, width / 196, ProgramFile);

    protected void Folder(double x, double y, Brush color) => At(x, y, 1, () => Fill("M0,3 a3,3 0 0 1 3,-3 h6 l3,3 h9 a3,3 0 0 1 3,3 v11 a3,3 0 0 1 -3,3 H3 a3,3 0 0 1 -3,-3 z", color));
    protected void Dots(double x, double y, int count, Brush color, double step, double radius) { for (int i = 0; i < count; i++) Circle(x + i * step, y, radius, color); }
    protected void Bar(double x, double y, double width, double height, Brush color) => Box(x, y, width, height, height / 2, color, null);

    // ----- Drawing -----

    protected void At(double x, double y, double scale, Action draw) => Under(new MatrixTransform(scale, 0, 0, scale, x, y), draw);

    protected void Under(Transform transform, Action draw)
    {
        to.PushTransform(transform);
        draw();
        to.Pop();
    }

    protected void Pale(double opacity, Action draw)
    {
        if (opacity <= 0) return;
        to.PushOpacity(Math.Min(1, opacity));
        draw();
        to.Pop();
    }

    protected void Box(double x, double y, double width, double height, double radius, Brush fill, Brush? line, double thickness = 1) =>
        to.DrawRoundedRectangle(fill, line is null ? null : new Pen(line, thickness), new Rect(x, y, width, height), radius, radius);
    protected void Circle(double x, double y, double radius, Brush fill, Brush? line = null, double thickness = 1) => to.DrawEllipse(fill, line is null ? null : new Pen(line, thickness), new Point(x, y), radius, radius);
    protected void Fill(string data, Brush fill, Brush? line = null, double thickness = 1) => to.DrawGeometry(fill, line is null ? null : new Pen(line, thickness) { LineJoin = PenLineJoin.Round }, Shape(data));

    /// <param name="dash">The length of the dashes and of the gaps between them; 0 for a whole line.</param>
    protected void Stroke(string data, Brush line, double thickness, bool round = true, double dash = 0)
    {
        var cap = round ? PenLineCap.Round : PenLineCap.Flat;
        to.DrawGeometry(null, new Pen(line, thickness) { DashStyle = dash > 0 ? new DashStyle([dash / thickness], 0) : DashStyles.Solid, DashCap = PenLineCap.Flat, StartLineCap = cap, EndLineCap = cap, LineJoin = round ? PenLineJoin.Round : PenLineJoin.Miter }, Shape(data));
    }

    /// <summary>The same shapes are drawn again in every frame of a moving picture.</summary>
    private static Geometry Shape(string data)
    {
        if (Shapes.TryGetValue(data, out var known)) return known;
        var shape = Geometry.Parse(data);
        shape.Freeze();
        if (Shapes.Count < 500) Shapes[data] = shape;
        return shape;
    }

    protected enum Side { Left, Middle, Right }

    /// <summary>Text on a baseline. Returns its width.</summary>
    /// <param name="side">Which side of the text is at <paramref name="x"/>.</param>
    /// <param name="within">Longer words are written smaller, so that they take no more room.</param>
    protected double Write(double x, double baseline, string text, double size, bool bold = false, Brush? color = null, Side side = Side.Left, string? font = null, double within = 0)
    {
        var shown = Written(text, size, bold, color, font);
        if (within > 0 && shown.Width > within) shown = Written(text, size * within / shown.Width, bold, color, font);
        double width = shown.WidthIncludingTrailingWhitespace, room = Units.Width - 4 - x;
        if (side == Side.Left && within == 0 && width > room) { shown.MaxTextWidth = room; shown.MaxLineCount = 1; shown.Trimming = TextTrimming.CharacterEllipsis; }
        double left = side switch { Side.Middle => x - width / 2, Side.Right => x - width, _ => x };
        // Such a text is given the place of its right end, but with a width of the lines that of their left one.
        if (IsFromRight(text) && shown.MaxTextWidth == 0) left += width;
        to.DrawText(shown, new Point(left, baseline - shown.Baseline));
        return width;
    }

    /// <summary>Words on several lines, to the right of <paramref name="x"/> and with <paramref name="y"/> in the middle. A long word makes all of them smaller.</summary>
    protected void WriteLines(double x, double y, string text, double size, double within)
    {
        var shown = Written(text, size, false, null, null);
        if (shown.MinWidth > within) shown = Written(text, size * within / shown.MinWidth * .99, false, null, null);
        shown.MaxTextWidth = within;
        // Lines read from the right end at the right side of their width: the room left over there is taken back.
        to.DrawText(shown, new Point(IsFromRight(text) ? x - (within - shown.Width) : x, y - shown.Height / 2));
    }

    /// <summary>Words with Arabic letters are read from the right, also when a Latin word or a number stands among them.</summary>
    private static bool IsFromRight(string text) => text.Any(letter => letter is >= '\u0600' and <= '\u06FF');

    protected double WidthOf(string text, double size, bool bold = false) => Written(text, size, bold, null, null).WidthIncludingTrailingWhitespace;

    private FormattedText Written(string text, double size, bool bold, Brush? color, string? font)
    {
        FormattedText In(FontFamily family, double height) => new(text, CultureInfo.InvariantCulture, IsFromRight(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), height, color ?? Paint.DrawDark, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var own = font is null ? TextElement.GetFontFamily(this) : new FontFamily(font);
        var shown = In(own, size);
        // The picture is drawn for Segoe UI: in a wider font the words are a little smaller and take the same place.
        if (font is null && !UiFonts.IsDefault && In(UiFonts.Of(null), size).Width is var place && shown.Width > place) shown = In(own, size * place / shown.Width);
        return shown;
    }
}
