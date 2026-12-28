using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>
/// Looks at a laid out part of the program in every font of the list and tells what is wrong only there and not in Segoe UI: letters
/// that are cut, texts shortened with "…", texts over each other, empty squares, a made-up bold and places that kept another font.
/// With the variable EPV_FONTS all pictures of the usual UI tests are looked at: "all", or names with commas.
/// </summary>
internal static class FontFit
{
    private const double Slack = 1.5; // A letter may lean out of its place by a point, that is not seen.
    private static readonly string[] Chosen = Environment.GetEnvironmentVariable("EPV_FONTS") is { Length: > 0 } names ? names == "all" ? FontNames.All : names.Split(',') : [];
    public static readonly SortedDictionary<string, SortedSet<string>> Found = [];

    // Letters that come from Windows. A computer may have no font for some of them, then nobody can see them there: such a script is left out
    // and named at the end. With a font for it an empty square is a mistake as before.
    private sealed record Script(string Code, string Name, int First, int Last, int Letter);
    private static readonly Script[] Scripts = [new("hi", "хинди", 0x0900, 0x097F, 0x0939), new("bn", "бенгальского языка", 0x0980, 0x09FF, 0x09AC), new("zh", "китайского языка", 0x4E00, 0x9FFF, 0x4E2D)];
    private static readonly Dictionary<string, bool> installed = [];
    private static readonly HashSet<string> leftOut = [];
    public static bool HasFontFor(string code) => HasFont(Scripts.Single(script => script.Code == code));
    public static bool Quiet; // While the check of this check goes on.

    /// <summary>
    /// Without touching the fonts of Windows: the scripts drawn as empty squares, and those without a font. The variable EPV_WITHOUT_FONTS,
    /// for example "hi,zh", makes the whole run look as on a computer without these fonts.
    /// </summary>
    public static string[] Squares = Environment.GetEnvironmentVariable("EPV_WITHOUT_FONTS")?.Split(',') ?? [], NoFont = Squares;

    private static bool HasFont(Script script)
    {
        if (NoFont.Contains(script.Code)) return false;
        if (!installed.TryGetValue(script.Code, out bool has)) installed[script.Code] = has = Fonts.SystemTypefaces.Any(face => face.TryGetGlyphTypeface(out var letters) && letters.CharacterToGlyphMap.ContainsKey(script.Letter));
        return has;
    }

    /// <summary>Whether all letters of the text that are not of Europe belong to scripts without a font on this computer.</summary>
    private static bool IsLeftOut(string text)
    {
        var scripts = text.Where(letter => letter >= 0x0900).Select(letter => Scripts.FirstOrDefault(script => letter >= script.First && letter <= script.Last)).Distinct().ToArray();
        if (scripts.Length == 0 || scripts.Any(script => script is null || HasFont(script))) return false;
        if (!Quiet) foreach (var script in scripts) if (leftOut.Add(script!.Code)) TestParts.Skip($"нет шрифта для {script.Name}, эти буквы на экране не проверены");
        return true;
    }

    /// <summary>What the program does itself after a change of the font.</summary>
    public static Action? AfterChange;

    /// <summary>For the usual tests: nothing happens without the variable.</summary>
    public static void Look(FrameworkElement view, string where, Action layOut) { ThemeAudit.Look(view, where); ScrollTests.Look(view, where); if (Chosen.Length > 0) Check(view, where, layOut, Chosen); }

    public static void Report(string file)
    {
        if (Chosen.Length == 0) return;
        File.WriteAllLines(file, Found.Select(pair => $"{pair.Value.Count,3} fonts, {pair.Key}\n      {string.Join(", ", pair.Value)}"));
        Console.WriteLine($"Fonts: {Found.Count} problems, see {file}");
    }

    /// <summary>The file of a font; Segoe UI is in Windows.</summary>
    public static GlyphTypeface OwnLetters(string name, string weight = "Regular")
    {
        if (name != FontNames.Default) return new GlyphTypeface(new Uri($"pack://application:,,,/easy-pass-vault;component/Assets/Fonts/{name.Replace(" ", "")}/{weight}.ttf"));
        new Typeface(new FontFamily(name), FontStyles.Normal, weight == "Regular" ? FontWeights.Normal : FontWeights.SemiBold, FontStretches.Normal).TryGetGlyphTypeface(out var own);
        return own;
    }

    public static void Use(string name) => Application.Current.GetType().Assembly.GetType("EasyPassVault.App.UiFonts")!.GetMethod("Apply")!.Invoke(null, [name]);

    /// <summary>Puts what is found into <see cref="Found"/>; Segoe UI is back afterwards.</summary>
    public static void Check(FrameworkElement view, string where, Action layOut, IEnumerable<string> fonts)
    {
        // The content of the window is without its window in the tests, so a changed resource does not reach it.
        void Lay() { TextElement.SetFontFamily(view, (FontFamily)Application.Current.Resources["UiFont"]); layOut(); AfterChange?.Invoke(); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Loaded); view.UpdateLayout(); }
        Use(FontNames.Default); Lay();
        var usual = Problems(view, FontNames.Default).Select(Kind).ToHashSet();
        foreach (string name in fonts.Where(name => name != FontNames.Default))
        {
            Use(name); Lay();
            foreach (string found in Problems(view, name).Where(problem => !usual.Contains(Kind(problem))))
            {
                string problem = Kind(found);
                string key = $"{problem}  [{where}]";
                if (!Found.TryGetValue(key, out var list)) Found[key] = list = [];
                list.Add(name + found[problem.Length..]);
            }
        }
        if (usual.Any(problem => problem.StartsWith("empty square", StringComparison.Ordinal)))
            foreach (string problem in usual.Where(problem => problem.StartsWith("empty square", StringComparison.Ordinal))) Found.TryAdd($"{problem}  [{where}]", [FontNames.Default]);
        Use(FontNames.Default); Lay();
    }

    /// <summary>Without the size of the cut at the end: it differs from font to font.</summary>
    private static string Kind(string problem) => problem.Split('\t')[0];

    internal static IEnumerable<string> Problems(FrameworkElement view, string font)
    {
        var own = OwnLetters(font);
        var texts = new List<(TextBlock Block, Rect Ink)>();
        foreach (var visual in Visuals(view))
        {
            if (visual is UIElement { IsVisible: false } && !IsShown(visual, view)) continue;
            foreach (var run in Runs(VisualTreeHelper.GetDrawing(visual)))
            {
                string text = run.Characters is { } characters ? string.Concat(characters) : "";
                if ((run.GlyphIndices.Contains((ushort)0) || Squares.Length > 0 && Scripts.Any(script => Squares.Contains(script.Code) && text.Any(letter => letter >= script.First && letter <= script.Last))) &&
                    text.Any(letter => !char.IsControl(letter) && !char.IsWhiteSpace(letter) && letter is not ('\u200E' or '\u200F' or '\u200B')) && !IsLeftOut(text))
                    yield return $"empty square: “{Short(text)}”";
                string family = run.GlyphTypeface.Win32FamilyNames.Values.First();
                if (family.StartsWith("Consolas", StringComparison.Ordinal) || family.StartsWith("Courier", StringComparison.Ordinal)) continue;
                if ((run.GlyphTypeface.StyleSimulations & StyleSimulations.BoldSimulation) != 0 && family.StartsWith(font, StringComparison.Ordinal)) yield return $"made-up bold: “{Short(text)}”";
                if (!family.StartsWith(font, StringComparison.Ordinal) && text.Any(letter => char.IsAsciiLetterOrDigit(letter) && own.CharacterToGlyphMap.ContainsKey(letter)) && !KeepsOwnFont(visual))
                    yield return $"another font, {family}: “{Short(text)}”";
            }
            switch (visual)
            {
                case TextBlock block when block.ActualWidth > 0 && VisualTreeHelper.GetContentBounds(block) is { IsEmpty: false } ink:
                    texts.Add((block, ink));
                    if (Cut(block, ink, view) is { } cut) yield return $"{cut.What}: {Name(block)}\t {cut.By:0.0}";
                    if (block.TextTrimming != TextTrimming.None && Shortened(block)) yield return $"shortened: {Name(block)}";
                    break;
                case TextBoxBase { AcceptsReturn: false } or PasswordBox:
                    if (Inside<ScrollViewer>((DependencyObject)visual) is { } host && host.ExtentHeight > host.ViewportHeight + Slack) yield return $"cut in height: field {Name((FrameworkElement)visual)}\t {host.ExtentHeight - host.ViewportHeight:0.0}";
                    break;
            }
        }
        // Two texts of one row or one card that run into each other.
        for (int a = 0; a < texts.Count; a++)
            for (int b = a + 1; b < Math.Min(texts.Count, a + 12); b++)
            {
                if (Common(texts[a].Block, texts[b].Block, 5) is not { } both) continue;
                var one = Place(texts[a].Block, texts[a].Ink, both); var two = Place(texts[b].Block, texts[b].Ink, both);
                one.Intersect(two);
                if (!one.IsEmpty && one is { Width: > 1.5, Height: > 1.5 }) yield return $"over each other: {Name(texts[a].Block)} and {Name(texts[b].Block)}";
            }
    }

    /// <summary>Names of fonts in the list of fonts are written in their own ones.</summary>
    private static bool KeepsOwnFont(DependencyObject visual) { for (var at = visual; at is not null; at = VisualTreeHelper.GetParent(at)) if (at is RadioButton { GroupName: "UiFont" } or Canvas { Tag: "picture" }) return true; return false; }

    private static bool IsShown(DependencyObject visual, FrameworkElement view)
    { for (var at = visual; at is not null && at != view; at = VisualTreeHelper.GetParent(at)) if (at is UIElement { Visibility: not Visibility.Visible }) return false; return true; }

    private static Rect Place(Visual visual, Rect area, Visual to) => visual.TransformToAncestor(to).TransformBounds(area);

    /// <summary>The letters against everything around them that cuts: only what can be scrolled may be outside.</summary>
    private static (string What, double By)? Cut(TextBlock block, Rect ink, FrameworkElement view)
    {
        bool scrollsDown = false, scrollsAside = false;
        for (DependencyObject at = block; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is not FrameworkElement element) continue;
            Rect? area = LayoutInformation.GetLayoutClip(element)?.Bounds;
            if (element is ScrollContentPresenter presenter)
            {
                scrollsDown |= presenter.ScrollOwner is null || presenter.ScrollOwner.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;
                scrollsAside |= presenter.ScrollOwner?.HorizontalScrollBarVisibility is ScrollBarVisibility.Auto or ScrollBarVisibility.Visible or ScrollBarVisibility.Hidden;
                area = new Rect(element.RenderSize);
            }
            else if (element.ClipToBounds || element == view) { var bounds = new Rect(element.RenderSize); if (area is { } both) bounds.Intersect(both); area = bounds; }
            if (area is { IsEmpty: false } clip)
            {
                var place = element == block ? ink : Place(block, ink, element);
                double down = Math.Max(clip.Top - place.Top, place.Bottom - clip.Bottom), aside = Math.Max(clip.Left - place.Left, place.Right - clip.Right);
                if (!scrollsDown && down > Slack) return ("cut in height", down);
                if (!scrollsAside && aside > Slack) return ("cut in width", aside);
            }
            if (element == view) break;
        }
        return null;
    }

    private static bool Shortened(TextBlock block)
    {
        string text = new TextRange(block.ContentStart, block.ContentEnd).Text;
        if (text.Length == 0 || block.TextWrapping != TextWrapping.NoWrap) return false;
        // The glyphs that are drawn, together: a shortened text has less letters than the text itself.
        int drawn = Runs(VisualTreeHelper.GetDrawing(block)).Sum(run => run.Characters?.Count ?? 0);
        return drawn < text.TrimEnd().Length;
    }

    private static string Name(FrameworkElement element)
    {
        string text = element is TextBlock block ? new TextRange(block.ContentStart, block.ContentEnd).Text : "";
        var path = new List<string>();
        for (DependencyObject? at = element; at is not null && path.Count < 2; at = VisualTreeHelper.GetParent(at)) if (at is FrameworkElement { Name.Length: > 0 } named) path.Add(named.Name);
        return $"“{Short(text)}” in {string.Join(" < ", path)}";
    }

    private static string Short(string text) { text = text.Replace("\r", "").Replace('\n', '⏎'); return text.Length > 50 ? text[..50] + "…" : text; }

    private static Visual? Common(DependencyObject a, DependencyObject b, int levels)
    {
        var above = new List<DependencyObject>();
        for (var at = VisualTreeHelper.GetParent(a); at is not null && above.Count < levels; at = VisualTreeHelper.GetParent(at)) above.Add(at);
        int n = 0;
        for (var at = VisualTreeHelper.GetParent(b); at is not null && n++ < levels; at = VisualTreeHelper.GetParent(at)) if (above.Contains(at)) return at as Visual;
        return null;
    }

    private static T? Inside<T>(DependencyObject parent) where T : DependencyObject => Visuals(parent).OfType<T>().FirstOrDefault();

    private static IEnumerable<Visual> Visuals(DependencyObject parent)
    {
        if (parent is UIElement { Visibility: not Visibility.Visible }) yield break;
        if (parent is Visual self) yield return self;
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(parent); n++) foreach (var visual in Visuals(VisualTreeHelper.GetChild(parent, n))) yield return visual;
    }

    public static IEnumerable<GlyphRun> Runs(Drawing? drawing) => drawing switch
    {
        GlyphRunDrawing { GlyphRun: { } run } => [run],
        DrawingGroup group => group.Children.SelectMany(Runs),
        _ => []
    };
}
