using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>
/// Finds which colour lies on which: every name of Paint gets a colour of its own, the picture is drawn, and for every text and
/// every icon the name of its colour and the name of the colour behind it are read. The contrast of these pairs is then calculated
/// for all themes from their tables. With the variable EPV_THEMES ("light" or "dark") all pictures of the usual UI tests are looked at.
/// </summary>
internal static class ThemeAudit
{
    /// <summary>A pair of colours that is really used. Limit: 4.5 for texts, 3 for large texts and for icons.</summary>
    public sealed record Pair(string Ink, string Back, double Limit);

    /// <summary>The checks of the tests that expect pale things: other themes do not have them.</summary>
    public static bool On => Mode.Length > 0;

    private static readonly string Mode = Environment.GetEnvironmentVariable("EPV_THEMES") ?? "";
    private static readonly string Part = Environment.GetEnvironmentVariable("EPV_PART") ?? "all";
    public static readonly SortedDictionary<string, (Pair Pair, string Where)> Pairs = [];
    public static readonly SortedDictionary<string, string> Unknown = [];
    private static readonly BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static Type Of(string type) => Application.Current.GetType().Assembly.GetType("EasyPassVault.App." + type)!;
    public static string[] Names => ((IEnumerable<string>)Of("Paint").GetProperty("Names", Any)!.GetValue(null)!).ToArray();
    public static Color ColorOf(string theme, string name) => (Color)Of("Themes").GetMethod("ColorOf", Any)!.Invoke(null, [theme, name])!;
    public static void Apply(string? theme) => Of("Themes").GetMethod("Apply", Any)!.Invoke(null, [theme]);
    private static void Set(string name, Color color) => Of("Paint").GetMethod("Set", Any)!.Invoke(null, [name, color]);

    /// <summary>The way of drawing of a light or a dark theme, but with the usual colours: the checks of the tests still see what they expect.</summary>
    public static void Begin()
    {
        if (Mode.Length == 0) return;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Report(Environment.GetEnvironmentVariable("TEMP")!); // Also after a failure.
        Of("Themes").GetProperty("Current", Any)!.GetSetMethod(true)!.Invoke(null, [ThemeNames.All.First(theme => theme.Id != ThemeNames.Default && theme.IsDark == (Mode == "dark"))]);
        object now = Of("ThemeState").GetProperty("Now", Any)!.GetValue(null)!;
        now.GetType().GetMethod("Refresh", Any)!.Invoke(now, null);
        Of("Themes").GetMethod("PaintControls", Any)!.Invoke(null, null);
    }

    public static void Look(FrameworkElement view, string where) { if (Mode.Length > 0) Check(view, where); }

    public static double Contrast(Color a, Color b)
    {
        static double Part(byte value) { double part = value / 255.0; return part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4); }
        static double Light(Color color) => 0.2126 * Part(color.R) + 0.7152 * Part(color.G) + 0.0722 * Part(color.B);
        double one = Light(a), two = Light(b);
        return (Math.Max(one, two) + 0.05) / (Math.Min(one, two) + 0.05);
    }

    public static Color Over(Color top, Color under) { double part = top.A / 255.0; byte Mix(byte a, byte b) => (byte)Math.Round(a * part + b * (1 - part)); return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B)); }

    /// <summary>"AccentLight over Surface" is a see-through colour on another one, "Text*0.6" a colour that is made pale.</summary>
    public static Color Real(string theme, string name, Color under = default)
    {
        if (name.Split(" over ") is [var top, var low]) return Real(theme, top, Real(theme, low));
        var parts = name.Split('*');
        var color = ColorOf(theme, parts[0]);
        if (parts.Length > 1) color.A = (byte)(color.A * double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
        return color.A == 255 ? color : Over(color, under);
    }

    public static double Contrast(string theme, Pair pair) { var back = Real(theme, pair.Back); return Contrast(Real(theme, pair.Ink, back), back); }

    /// <summary>Draws the view as it is, then as if the mouse were over everything.</summary>
    private static void Check(FrameworkElement view, string where)
    {
        string[] names = Names;
        var probe = new Dictionary<string, Color>();
        var normal = names.ToDictionary(name => name, name => ColorOf(ThemeNames.Default, name));
        for (int n = 0; n < names.Length; n++)
        {
            bool thin = ThemeNames.All.Any(theme => ColorOf(theme.Id, names[n]).A < 255);
            probe[names[n]] = Color.FromArgb(thin ? (byte)128 : (byte)255, (byte)(15 + n % 7 * 37), (byte)(11 + n / 7 % 7 * 37), (byte)(19 + n / 49 * 41));
        }
        foreach (var (name, color) in probe) Set(name, color);
        Of("Themes").GetMethod("PaintControls", Any)!.Invoke(null, null);
        var ink = view.ReadLocalValue(TextElement.ForegroundProperty);
        if (view is not Control) TextElement.SetForeground(view, (Brush)Of("Paint").GetField("Text", Any)!.GetValue(null)!); // As the window gives it: here the content is without it.
        view.UpdateLayout();
        Read(view, where, probe);
        var key = (DependencyPropertyKey)typeof(UIElement).GetField("IsMouseOverPropertyKey", Any)!.GetValue(null)!;
        var all = Visuals(view).OfType<UIElement>().ToArray();
        foreach (var element in all) element.SetValue(key, true);
        view.UpdateLayout();
        Read(view, "mouse over, " + where, probe);
        foreach (var element in all) element.ClearValue(key);
        if (view is not Control) view.SetValue(TextElement.ForegroundProperty, ink);
        foreach (var (name, color) in normal) Set(name, color);
        Of("Themes").GetMethod("PaintControls", Any)!.Invoke(null, null);
        view.UpdateLayout();
    }

    private static void Read(FrameworkElement view, string where, Dictionary<string, Color> probe)
    {
        int width = (int)Math.Ceiling(view.ActualWidth), height = (int)Math.Ceiling(view.ActualHeight);
        if (width == 0 || height == 0) return;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
        var pixels = new uint[width * height]; bitmap.CopyPixels(pixels, width * 4, 0);
        static uint Number(Color color) => 0xFF000000u | (uint)(color.R << 16 | color.G << 8 | color.B);
        var known = new Dictionary<uint, string>();
        foreach (var (name, color) in probe) if (color.A == 255) known[Number(color)] = name;
        string? BackName(uint pixel)
        {
            if (known.TryGetValue(pixel, out var name)) return name;
            foreach (var (top, color) in probe.Where(item => item.Value.A < 255))
                foreach (var (low, under) in probe.Where(item => item.Value.A == 255))
                    if (Near(Over(color, under), pixel, 2)) return known[pixel] = top + " over " + low;
            return null;
        }
        foreach (var visual in Visuals(view))
        {
            var drawing = VisualTreeHelper.GetDrawing(visual);
            if (drawing is null) continue;
            var place = visual == view ? Transform.Identity : visual.TransformToAncestor(view);
            double opacity = 1;
            for (DependencyObject at = visual; at is not null; at = VisualTreeHelper.GetParent(at)) { if (at is UIElement element) opacity *= element.Opacity; if (at == view) break; }
            foreach (var (brush, area, run) in Marks(drawing, visual))
            {
                if (brush is not SolidColorBrush { Color.A: > 0 } solid || area.IsEmpty) continue;
                var box = place.TransformBounds(area);
                if (run is null && (box.Width < 5 || box.Height < 5 || box.Width > 70 || box.Height > 70)) continue;
                int left = Math.Max(0, (int)box.Left - 1), top = Math.Max(0, (int)box.Top - 1), right = Math.Min(width, (int)box.Right + 2), bottom = Math.Min(height, (int)box.Bottom + 2);
                if (right - left < 3 || bottom - top < 3) continue;
                double seen = opacity * solid.Opacity * solid.Color.A / 255;
                var ink = solid.Color; ink.A = 255;
                var counts = new Dictionary<uint, int>();
                for (int y = top; y < bottom; y++) for (int x = left; x < right; x++) { uint pixel = pixels[y * width + x]; counts[pixel] = counts.GetValueOrDefault(pixel) + 1; }
                uint back = counts.Where(item => item.Key != Number(ink)).OrderByDescending(item => item.Value).Select(item => item.Key).FirstOrDefault();
                if (back == 0) continue;
                var behind = Color.FromRgb((byte)(back >> 16), (byte)(back >> 8), (byte)back);
                // Is it seen at all? Then there are points between the colour behind and the colour of the ink.
                var drawn = Over(Color.FromArgb((byte)(255 * seen), ink.R, ink.G, ink.B), behind);
                if (!counts.Keys.Any(pixel => IsBetween(pixel, behind, drawn))) continue;
                string text = run is null ? visual.GetType().Name + " " + NameOf(visual) : string.Concat(run.Characters ?? []);
                string? inkName = probe.Where(item => item.Value.R == ink.R && item.Value.G == ink.G && item.Value.B == ink.B).Select(item => item.Key).FirstOrDefault(), backName = BackName(back);
                string place2 = $"{where}: {Short(text)} in {NameOf(visual)}";
                if (inkName is null) { Unknown.TryAdd($"ink {solid.Color} on {backName ?? "#" + back.ToString("X8")}", place2); continue; }
                double left2 = opacity * solid.Opacity;
                if (left2 < 0.995) inkName += "*" + left2.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                if (backName is null) { Unknown.TryAdd($"{inkName} on #{back:X8}", place2); continue; }
                bool large = run is not null && (run.FontRenderingEmSize >= 24 || run.FontRenderingEmSize >= 18.66 && run.GlyphTypeface.Weight.ToOpenTypeWeight() >= 700);
                var pair = new Pair(inkName, backName, run is null || large ? 3 : 4.5);
                Pairs.TryAdd($"{pair.Ink} | {pair.Back} | {pair.Limit}", (pair, place2));
            }
        }
    }

    private static bool Near(Color color, uint pixel, int by) => Math.Abs(color.R - (int)(pixel >> 16 & 255)) <= by && Math.Abs(color.G - (int)(pixel >> 8 & 255)) <= by && Math.Abs(color.B - (int)(pixel & 255)) <= by;

    private static bool IsBetween(uint pixel, Color from, Color to)
    {
        Vector3 a = new(from.R, from.G, from.B), way = new Vector3(to.R, to.G, to.B) - a, step = new Vector3(pixel >> 16 & 255, pixel >> 8 & 255, pixel & 255) - a;
        double part = way.Dot(way) == 0 ? 0 : step.Dot(way) / way.Dot(way);
        var rest = step - way * part;
        return part is > 0.5 and < 1.1 && Math.Sqrt(rest.Dot(rest)) < 5;
    }

    private readonly record struct Vector3(double X, double Y, double Z)
    {
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3 operator *(Vector3 a, double by) => new(a.X * by, a.Y * by, a.Z * by);
        public double Dot(Vector3 b) => X * b.X + Y * b.Y + Z * b.Z;
    }

    /// <summary>Letters of everything; lines and areas only of icons, not of borders and backgrounds.</summary>
    private static IEnumerable<(Brush? Brush, Rect Area, GlyphRun? Run)> Marks(Drawing drawing, Visual visual)
    {
        bool icon = visual is Shape or not (Border or Control or Panel or TextBlock or Decorator) && visual.GetType().Namespace == "EasyPassVault.App";
        IEnumerable<(Brush?, Rect, GlyphRun?)> Go(Drawing part, Matrix matrix)
        {
            Rect Move(Rect area) { area.Transform(matrix); return area; }
            switch (part)
            {
                case GlyphRunDrawing { GlyphRun: { } run } letters: if (!string.IsNullOrWhiteSpace(string.Concat(run.Characters ?? []))) yield return (letters.ForegroundBrush, Move(letters.Bounds), run); break;
                case GeometryDrawing shape when icon:
                    if (shape.Brush is not null) yield return (shape.Brush, Move(shape.Bounds), null);
                    if (shape.Pen is not null) yield return (shape.Pen.Brush, Move(shape.Bounds), null);
                    break;
                case DrawingGroup group:
                    var inner = group.Transform is { } more ? more.Value * matrix : matrix;
                    foreach (var child in group.Children) foreach (var mark in Go(child, inner)) yield return mark;
                    break;
            }
        }
        return Go(drawing, Matrix.Identity);
    }

    private static string NameOf(DependencyObject? element)
    {
        var path = new List<string>();
        for (; element is not null && path.Count < 3; element = VisualTreeHelper.GetParent(element))
            if (element is FrameworkElement { Name.Length: > 0 } named) path.Add(named.Name); else if (element is Control { Tag: string tag }) path.Add(tag);
        return string.Join(" < ", path);
    }

    private static string Short(string text) { text = text.Replace("\r", "").Replace('\n', ' '); return text.Length > 40 ? text[..40] + "…" : text; }

    private static IEnumerable<Visual> Visuals(DependencyObject parent)
    {
        if (parent is UIElement { Visibility: not Visibility.Visible }) yield break;
        if (parent is Visual self) yield return self;
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(parent); n++) foreach (var visual in Visuals(VisualTreeHelper.GetChild(parent, n))) yield return visual;
    }

    public static IEnumerable<string> Weak(IEnumerable<Pair> pairs) =>
        from pair in pairs from theme in ThemeNames.All where theme.Id != ThemeNames.Default
        let contrast = Contrast(theme.Id, pair) where contrast < pair.Limit
        select $"{theme.Id}: {pair.Ink} on {pair.Back} {contrast:0.00}, must be {pair.Limit}";

    public static void Report(string folder)
    {
        if (Mode.Length == 0) return;
        File.WriteAllLines(System.IO.Path.Combine(folder, $"theme-pairs-{Mode}-{Part}.txt"), Pairs.Select(item => $"{item.Key} | {item.Value.Where}"));
        File.WriteAllLines(System.IO.Path.Combine(folder, $"theme-unknown-{Mode}-{Part}.txt"), Unknown.Select(item => $"{item.Key} | {item.Value}"));
        Console.WriteLine($"Themes: {Pairs.Count} pairs of colours, {Unknown.Count} without a name");
    }
}
