using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>The font of the interface: the list to choose from, its files, the settings, and the main screens in every font.</summary>
internal sealed class FontTests(Window window, FrameworkElement view, string root, string password)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception("Fonts: " + message); }
    private object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
    private object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    private void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    private static FontFamily Current => (FontFamily)Application.Current.Resources["UiFont"];
    private static string NewId() => Convert.ToHexString(Guid.NewGuid().ToByteArray());

    /// <summary>The content of the window is without its window here, so a changed resource does not reach it.</summary>
    private static void Lay(FrameworkElement element, double width, double height)
    {
        TextElement.SetFontFamily(element, Current);
        for (int pass = 0; pass < 2; pass++) { element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, double.IsInfinity(height) ? element.DesiredSize.Height : height)); element.UpdateLayout(); }
    }

    private void Save(FrameworkElement element, string name)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file);
    }

    public void Run()
    {
        // ----- The settings -----
        Assert(FontNames.All.Length == 21 && FontNames.All[0] == "Segoe UI" && FontNames.All.Distinct().Count() == 21 && new WindowLayout().Font == "Segoe UI", "the list");
        var screen = new WindowLayout.Area(0, 0, 1920, 1080);
        foreach (string? unknown in new[] { "Comic Sans MS", "", "golos text", null }) Assert((new WindowLayout() with { Font = unknown! }).Normalize(screen).Font == "Segoe UI", "an unknown font is taken: " + unknown);
        Assert(FontNames.All.All(name => (new WindowLayout() with { Font = name }).Normalize(screen).Font == name), "a known font is not kept");

        // ----- The files: every name is there, with a real bold, and unknown letters come from Windows -----
        foreach (string name in FontNames.All)
        {
            FontFit.Use(name);
            foreach (var weight in new[] { FontWeights.Normal, FontWeights.SemiBold, FontWeights.Bold })
            {
                var text = new TextBlock { Text = "Почта Example 0Oo № «»", FontFamily = Current, FontWeight = weight, FontSize = 100 };
                text.Measure(new Size(9999, 9999)); text.Arrange(new Rect(text.DesiredSize));
                Assert(FontFit.Runs(VisualTreeHelper.GetDrawing(text)).Where(run => run.Characters.Any(letter => letter != '№')).All(run => run.GlyphTypeface is var glyphs && glyphs.Win32FamilyNames.Values.First().StartsWith(name, StringComparison.Ordinal) &&
                    glyphs.StyleSimulations == StyleSimulations.None && (weight == FontWeights.Normal ? glyphs.Weight == FontWeights.Normal : glyphs.Weight.ToOpenTypeWeight() >= 600)), $"{name} {weight} is not from its own file");
                Assert(Math.Abs(text.ActualHeight - 133) < 0.5, $"a line of {name} is {text.ActualHeight / 100} high");
            }
        }
        FontFit.Use("Segoe UI");
        // Empty squares are a mistake when Windows has a font for the script, and are left out when it has none. Both are played here.
        var (squares, noFont) = (FontFit.Squares, FontFit.NoFont); FontFit.Quiet = true;
        foreach (var (code, word) in new[] { ("hi", "हिन्दी"), ("bn", "বাংলা"), ("zh", "银行") })
        {
            var text = new TextBlock { Text = word, FontFamily = Current, FontSize = 14 }; text.Measure(new Size(999, 99)); text.Arrange(new Rect(text.DesiredSize));
            bool Bad() => FontFit.Problems(text, "Segoe UI").Any(problem => problem.StartsWith("empty square", StringComparison.Ordinal));
            (FontFit.Squares, FontFit.NoFont) = ([code], ["none"]); if (FontFit.HasFontFor(code)) Assert(Bad(), "an empty square is not seen although there is a font: " + word);
            (FontFit.Squares, FontFit.NoFont) = ([code], [code]); Assert(!Bad(), "a script without a font is a mistake: " + word);
            (FontFit.Squares, FontFit.NoFont) = ([code], [code == "hi" ? "bn" : "hi"]); if (FontFit.HasFontFor(code)) Assert(Bad(), "a missing font of another script hides an empty square: " + word);
        }
        (FontFit.Squares, FontFit.NoFont) = (squares, noFont); FontFit.Quiet = false;
        // Outside the window a menu and a tooltip would have the font of Windows.
        foreach (Control popup in new Control[] { new ToolTip { Content = "Подсказка" }, new ContextMenu { Items = { new MenuItem { Header = "Меню" } } } })
        {
            FontFit.Use("Literata");
            popup.RaiseEvent(new RoutedEventArgs(popup is ToolTip ? ToolTip.OpenedEvent : ContextMenu.OpenedEvent));
            Assert(popup.FontFamily == Current, popup.GetType().Name + " keeps the font of Windows");
        }
        FontFit.Use("Segoe UI");

        // ----- The choice -----
        var before = (WindowLayout)Get("layout")!;
        Set("layout", before with { Font = "Segoe UI" });
        var picker = (UserControl)Call("CreateFontPicker")!;
        // The frame of the window "Language and appearance", which is not made yet: 436 wide with 16 on the sides.
        var frame = new Border { Child = picker, Background = Brushes.White, Padding = new Thickness(16, 10, 16, 10) };
        RadioButton Choice(string name) => ((Panel)picker.FindName("Choices")).Children.OfType<RadioButton>().Single(choice => (string)choice.Tag == name);
        string Selected() => (string)picker.GetType().GetProperty("Selected")!.GetValue(picker)!;
        Assert(((Panel)picker.FindName("Choices")).Children.OfType<RadioButton>().Select(choice => ((TextBlock)choice.Content).Text).SequenceEqual(FontNames.All) && Selected() == "Segoe UI", "the order of the list");
        Assert(((TextBlock)picker.FindName("Heading")).Text == "Шрифт" && ((TextBlock)picker.FindName("SimilarName")).Text == "Похожие знаки" && string.Concat(((Panel)picker.FindName("Similar")).Children.OfType<TextBlock>().Select(block => block.Text)) == "0Oo 1lI 5S 8B", "the texts");
        Lay(frame, 436, double.PositiveInfinity); Save(frame, "font-picker-1-segoe");
        Choice("Literata").IsChecked = true;
        Assert(Current.Source.Contains("#Literata") && WindowLayoutStore.Load((string)Get("layoutPath")!).Font == "Literata" && Selected() == "Literata", "the choice does not act or is not remembered at once");
        Lay(frame, 436, double.PositiveInfinity); Save(frame, "font-picker-2-literata");
        Assert(Choice("Golos Text").FontFamily.Source.Contains("#Golos Text"), "a name lost its own font");
        // The arrows go round in a circle.
        void Move(string from, int step) => picker.GetType().GetMethod("Move", Hidden)!.Invoke(picker, [from, step]);
        Move("Segoe UI", -1); Assert(Selected() == "JetBrains Mono" && Current.Source.Contains("#JetBrains Mono"), "left from the first one");
        Lay(frame, 436, double.PositiveInfinity); Save(frame, "font-picker-3-jetbrains");
        Move("JetBrains Mono", 1); Assert(Selected() == "Segoe UI" && Current.Source == "Segoe UI" && ((WindowLayout)Get("layout")!).Font == "Segoe UI", "right from the last one");
        // What the full check has found on the other screens is put back below.
        var elsewhere = FontFit.Found.ToArray();
        FontFit.Found.Clear();
        foreach (int width in new[] { 436, 380 }) FontFit.Check(frame, "font picker " + width, () => Lay(frame, width, double.PositiveInfinity), FontNames.All);
        // Each name selected: the bold one is wider.
        foreach (string name in FontNames.All)
        {
            Choice(name).IsChecked = true; Lay(frame, 436, double.PositiveInfinity);
            var text = (TextBlock)Choice(name).Content; text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); double wanted = text.DesiredSize.Width;
            text.InvalidateMeasure(); Lay(frame, 436, double.PositiveInfinity);
            Assert(wanted <= text.ActualWidth + 0.5 || text.HorizontalAlignment != HorizontalAlignment.Stretch, $"the selected name {name} does not fit: {wanted} into {text.ActualWidth}");
        }
        Choice("Segoe UI").IsChecked = true;
        var words = new HashSet<string>();
        for (int index = 0; index < 10; index++)
        {
            Call("SetLanguage", index);
            var other = (UserControl)Call("CreateFontPicker")!;
            words.Add(((TextBlock)other.FindName("Heading")).Text + "|" + ((TextBlock)other.FindName("SimilarName")).Text);
        }
        Call("SetLanguage", 0);
        Assert(words.Count == 10, "the words are not in every language");

        // ----- The main screens in every font -----
        // As the window opens, and the narrowest it can be.
        void Look(string where)
        {
            foreach (int width in (bool)Get("compact")! ? new[] { 444, 420 } : [1164, 950]) FontFit.Check(view, $"{where}, {width}", () => Lay(view, width, 721), FontNames.All);
        }
        foreach (bool compact in new[] { true, false }) { Call("SetCompact", compact); Look("start screen"); }
        string path = Path.Combine(root, "fonts-demo.kdbx");
        using (var vault = TestVault.Create(path, password))
        {
            string home = vault.Folders[1].Id, mail = NewId(), file = NewId();
            var item = new VaultItem(mail, home, ItemKind.Login, "Почта Example", "demo@example.com", "Fictional-0Oo-1lI-5S", "https://example.com", "Договор № 000-111, оплата до 5 числа → ● 银行 मेल مرحبا মেইল") { Expires = new DateOnly(2027, 1, 10) };
            vault.SaveItems([item, new(file, vault.Folders[3].Id, ItemKind.Text, "Домашняя сеть.txt", Text: "# Роутер\nАдрес 192.0.2.1\n---\nСтрока с датой [до\u00A010.01.2027]\n银行 मेल مرحبا মেইল")]);
            vault.SaveItem(item with { Password = "Fictional-changed" });
            Set("session", vault); Call("EnterWorkspace");
            foreach (bool compact in new[] { false, true })
            {
                Call("SetCompact", compact);
                Look("list"); Call("ShowItem", mail); Look("entry"); Call("ShowItem", file); Look("text file");
                Call("OpenItemHistory", vault, mail, null); Look("history"); Call("CloseHistory");
                Call("SettingsClick", window, new RoutedEventArgs()); Look("settings"); Call("CloseSettings");
                Call("BackToListClick", null, new RoutedEventArgs());
            }
            foreach (string name in FontNames.All)
            {
                Call("SetFont", name); Call("SetCompact", false); Call("ShowItem", mail);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                // Twice: what is drawn over the note is drawn again after the new width.
                Lay(view, 1164, 721); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); Lay(view, 1164, 721);
                Save(view, "font-" + name.Replace(" ", ""));
            }
            Call("SetFont", "Segoe UI");
            Call("LockVault");
        }
        Set("layout", before);
        FontFit.Use("Segoe UI");
        if (FontFit.Found.Count > 0) { File.WriteAllLines(Path.Combine(root, "fonts-main.txt"), FontFit.Found.Select(pair => pair.Key + " | " + string.Join(", ", pair.Value))); }
        Assert(FontFit.Found.Count == 0, $"{FontFit.Found.Count} problems, the first: " + FontFit.Found.Select(pair => pair.Key + " " + string.Join(", ", pair.Value)).FirstOrDefault());
        foreach (var (problem, fonts) in elsewhere) FontFit.Found.Add(problem, fonts);
        Console.WriteLine("PASS fonts: 21 names, real bold, menus and tooltips, the choice and its memory, main screens without cut texts and empty squares");
    }
}
