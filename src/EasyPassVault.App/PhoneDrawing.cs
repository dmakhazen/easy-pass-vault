using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EasyPassVault.App;

/// <summary>
/// Simple drawings of the screens of Google Authenticator during an export, made for this program: lines instead of long texts,
/// a made-up QR code that means nothing. The marks "choose" and "do not choose" are translated, the buttons of the phone are not.
/// </summary>
internal static class PhoneDrawing
{
    private const double Width = 224, Height = 286;
    private static readonly Brush Ink = Paint.PhoneInk, Line = Paint.PhoneLine, Frame = Paint.PhoneFrame, Row = Paint.PhoneRow, Good = Paint.PhoneGood, Bad = Paint.PhoneBad, Blue = Paint.PhoneBlue;


    /// <summary>The screen with the QR code. Marked: where to go from it so that nothing is deleted.</summary>
    public static FrameworkElement Code(Func<string, string> translate, bool marked)
    {
        var canvas = new Canvas { Width = Width, Height = Height };
        Add(canvas, new Border { Width = 132, Height = 278, CornerRadius = new CornerRadius(17), BorderBrush = Paint.PhoneBody, BorderThickness = new Thickness(5), Background = Paint.PhoneScreen }, 46, 4);
        Add(canvas, new Ellipse { Width = 7, Height = 7, Fill = Paint.PhoneBody }, 108.5, 14);
        Arrow(canvas, 63, 29);
        Add(canvas, Text("Scan this QR code", 11.5, FontWeights.SemiBold, 122, TextAlignment.Center), 51, 62);
        foreach (var (left, top, width) in new[] { (66.0, 83.0, 92.0), (75.0, 90.0, 74.0) }) Add(canvas, new Rectangle { Width = width, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Fill = Line }, left, top);
        Add(canvas, new Path { Data = MadeUpCode(), Fill = Ink, Width = 92, Height = 92, Stretch = Stretch.Fill }, 66, 106);
        if (marked)
        {
            Mark(canvas, Good, 54, 24, 26, 20, 2);
            Label(canvas, translate("Выбрать"), Good, 84, 26, 10);
            var close = new Border { Child = Text(translate("Закройте приложение"), 13, FontWeights.SemiBold, double.NaN, TextAlignment.Center, Paint.OnPhone), Background = Good, CornerRadius = new CornerRadius(5), Padding = new Thickness(11, 6, 11, 7), MaxWidth = 216, HorizontalAlignment = HorizontalAlignment.Center };
            Add(canvas, new Grid { Width = Width, Children = { close } }, 0, 226);
        }
        else Button(canvas, "Done", 116, 238, 48);
        return Finish(canvas);
    }

    /// <summary>The question after "Done": to delete the codes from the phone or to keep them.</summary>
    /// <param name="older">The older look: "keep" is ticked already.</param>
    public static FrameworkElement Choice(Func<string, string> translate, bool older)
    {
        var canvas = new Canvas { Width = Width, Height = Height };
        Add(canvas, new Border { Width = Width, Height = Height, CornerRadius = new CornerRadius(12), BorderBrush = Frame, BorderThickness = new Thickness(1), Background = Paint.PhoneScreen }, 0, 0);
        Arrow(canvas, 14, 12.5);
        Add(canvas, Text(older ? "CANCEL" : "Cancel", 10, FontWeights.Normal, 50, TextAlignment.Center), 166, 11);
        Mark(canvas, Good, 5, 7, 26, 21, 2);
        Mark(canvas, Good, 165, 7, 52, 21, 2);
        Label(canvas, translate("Выбрать"), Good, 5, 31, 10);
        Label(canvas, translate("Выбрать"), Good, 217, 31, 10, fromRight: true);
        Add(canvas, Text("Remove your\nexported accounts?", 14.5, FontWeights.SemiBold, 204, older ? TextAlignment.Center : TextAlignment.Left), 10, 58);
        for (int n = 0; n < 3; n++)
        {
            double width = n == 2 ? 120 : 200;
            Add(canvas, new Rectangle { Width = width, Height = 4, RadiusX = 2, RadiusY = 2, Fill = Line }, older ? (Width - width) / 2 : 11, 104 + n * 10);
        }
        Option(older ? "Remove all exported accounts" : "Remove exported accounts", 158, Bad, ticked: !older);
        Option(older ? "Keep all exported accounts" : "Keep exported accounts", 204, Good, ticked: older);
        Label(canvas, translate("Это не выбирать!"), Bad, 212, 141, 10.5, fromRight: true);
        Label(canvas, translate("Выбрать"), Good, 211, 211, 10.5, fromRight: true);
        Button(canvas, "Done", 160, 250, 50);
        return Finish(canvas);

        void Option(string text, double top, Brush mark, bool ticked)
        {
            Add(canvas, new Border { Width = 206, Height = 32, Background = older ? Paint.PhoneScreen : Row, CornerRadius = new CornerRadius(5) }, 9, top);
            Add(canvas, Text(text, 9.5, FontWeights.Normal, 150, TextAlignment.Left), older ? 32 : 17, top + 9);
            if (ticked) Add(canvas, new Path { Data = Geometry.Parse("M0,4 L3.5,7.5 L10,0"), Stroke = Blue, StrokeThickness = 1.6 }, older ? 17 : 196, top + 12);
            Mark(canvas, mark, 8, top - 1, 208, 34, 3);
        }
    }

    private static FrameworkElement Finish(Canvas canvas)
    {
        canvas.FlowDirection = FlowDirection.LeftToRight;
        canvas.IsHitTestVisible = false;
        // A picture of another screen: its places are fixed, so it does not follow the font of the interface.
        canvas.Tag = "picture";
        TextElement.SetFontFamily(canvas, UiFonts.Of(null));
        return new Grid { Width = Width, Height = Height, FlowDirection = FlowDirection.LeftToRight, Children = { canvas } };
    }

    private static void Add(Canvas canvas, UIElement part, double left, double top) { Canvas.SetLeft(part, left); Canvas.SetTop(part, top); canvas.Children.Add(part); }

    private static TextBlock Text(string text, double size, FontWeight weight, double width, TextAlignment alignment, Brush? ink = null) =>
        new() { Text = text, FontSize = size, FontWeight = weight, Width = width, TextAlignment = alignment, Foreground = ink ?? Ink, TextWrapping = TextWrapping.Wrap };

    private static void Arrow(Canvas canvas, double left, double top) => Add(canvas, new Path { Data = Geometry.Parse("M6,0 L0,5 L6,10"), Stroke = Ink, StrokeThickness = 1.6 }, left, top);

    private static void Button(Canvas canvas, string text, double left, double top, double width) =>
        Add(canvas, new Border { Width = width, Height = 23, CornerRadius = new CornerRadius(11), Background = Blue, Child = new TextBlock { Text = text, FontSize = 10, Foreground = Paint.OnPhone, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }, left, top);

    private static void Mark(Canvas canvas, Brush color, double left, double top, double width, double height, double line) =>
        Add(canvas, new Border { Width = width, Height = height, BorderBrush = color, BorderThickness = new Thickness(line), CornerRadius = new CornerRadius(6) }, left, top);

    private static void Label(Canvas canvas, string text, Brush color, double edge, double top, double size, bool fromRight = false)
    {
        var label = new Border { Background = color, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2), Child = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = Paint.OnPhone } };
        if (fromRight) Canvas.SetRight(label, Width - edge); else Canvas.SetLeft(label, edge);
        Canvas.SetTop(label, top);
        canvas.Children.Add(label);
    }

    /// <summary>Three corner squares and random points: it looks like a QR code and cannot be read.</summary>
    private static Geometry MadeUpCode()
    {
        const int size = 25;
        var code = new GeometryGroup { FillRule = FillRule.Nonzero };
        void Cell(double x, double y, double width, double height) => code.Children.Add(new RectangleGeometry(new Rect(x, y, width, height)));
        foreach (var (x, y) in new[] { (0, 0), (size - 7, 0), (0, size - 7) })
        {
            Cell(x, y, 7, 1); Cell(x, y + 6, 7, 1); Cell(x, y + 1, 1, 5); Cell(x + 6, y + 1, 1, 5);
            Cell(x + 2, y + 2, 3, 3);
        }
        int random = 7;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                random = (random * 1103 + 12345) % 65536;
                if (x < 8 && y < 8 || x > 16 && y < 8 || x < 8 && y > 16) continue;
                if (random % 100 < 47) Cell(x, y, 1, 1);
            }
        code.Freeze();
        return code;
    }
}
