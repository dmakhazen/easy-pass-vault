using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>The themes: contrast, the change while everything is open, the window "Language and appearance", pictures of the main screens.</summary>
internal sealed class ThemeTests(Window window, FrameworkElement view, string root, string password)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception("Themes: " + message); }
    private object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
    private object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    private void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    private T Control<T>(string name) => (T)window.FindName(name);
    private static string NewId() => Convert.ToHexString(Guid.NewGuid().ToByteArray());
    private static SolidColorBrush Brush(string name) => (SolidColorBrush)Application.Current.GetType().Assembly.GetType("EasyPassVault.App.Paint")!.GetField(name)!.GetValue(null)!;
    private static Color Own(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private void Lay(double width, double height)
    {
        TextElement.SetForeground(view, Brush("Text")); // As the window gives it: here the content is without it.
        for (int pass = 0; pass < 2; pass++) { Idle(); view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); }
    }

    private void Save(string name)
    {
        var back = new DrawingVisual(); // The window behind its content.
        using (var draw = back.RenderOpen()) draw.DrawRectangle(Brush("Surface"), null, new Rect(0, 0, view.ActualWidth, view.ActualHeight));
        var bitmap = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(back); bitmap.Render(view);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file);
    }

    private static IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in Inside<T>(child)) yield return nested;
        }
    }

    private StackPanel Rows => (StackPanel)Get("lookRows")!;
    private bool IsOpen => ((UIElement)Get("lookOverlay")!).Visibility == Visibility.Visible;
    private T Tagged<T>(string tag) where T : FrameworkElement => Inside<T>(Rows).Single(element => element.Tag as string == tag);
    private void Open() => Call("LookClick", window, new RoutedEventArgs());
    private static void Press(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private WindowLayout Written => WindowLayoutStore.Load((string)Get("layoutPath")!);

    public void Run()
    {
        // ----- Contrast of everything that is read on something, in every theme -----
        var pairs = ThemePairs.All.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(" | ")).Select(part => new ThemeAudit.Pair(part[0], part[1], double.Parse(part[2], CultureInfo.InvariantCulture))).ToArray();
        Assert(pairs.Length > 150 && Math.Abs(ThemeAudit.Contrast(Colors.White, Colors.Black) - 21) < 0.01 && Math.Abs(ThemeAudit.Contrast(Color.FromRgb(0x76, 0x76, 0x76), Colors.White) - 4.54) < 0.01, "the calculation");
        string[] weak = ThemeAudit.Weak(pairs).ToArray();
        Assert(weak.Length == 0, $"{weak.Length} pairs cannot be read well: " + string.Join("; ", weak.Take(10)));
        // The default theme keeps its colours; what is below the limit there is written to a file and does not fail.
        File.WriteAllLines(Path.Combine(root, "default-below-limit.txt"), pairs.Select(pair => (pair, Contrast: ThemeAudit.Contrast(ThemeNames.Default, pair))).Where(item => item.Contrast < item.pair.Limit).Select(item => $"{item.pair.Ink} on {item.pair.Back}: {item.Contrast:0.00}, limit {item.pair.Limit}"));

        // ----- Without a vault: the item of the menu, the window, each choice acts and is written at once -----
        var before = Get("layout"); object? pathBefore = Get("layoutPath");
        Set("layoutPath", Path.Combine(root, "settings.json")); Set("layout", new WindowLayout()); Call("SetLanguage", 0); Call("SetCompact", false);
        Assert(Get("session") is null, "a vault is open");
        var menu = Control<ContextMenu>("MainMenu").Items.OfType<MenuItem>().ToList();
        int place = menu.FindIndex(item => item.Header as string == "Язык и внешний вид");
        Assert(place > 0 && menu[place - 1].Header as string == "Настройки" && menu[place].IsEnabled && menu[place].Visibility == Visibility.Visible, "the item of the menu");
        Open(); Lay(1164, 900);
        Assert(IsOpen && Words(Rows).StartsWith("Язык|Тема|Светлые|Светлая зелёная|Catppuccin Latte") && Words(Rows).Contains("|Тёмные|Nord|") && Words(Rows).Contains("|Шрифт|") && Words(Rows).Contains("|Вид окна|") && Words(Rows).Contains("|Сортировка по умолчанию"), "the window: " + Words(Rows));
        Save("look-green"); ThemeAudit.Look(view, "look");
        Assert(Inside<FrameworkElement>(Rows).Where(part => part.GetType().Name == "StartIcon").Select(icon => icon.GetType().GetProperty("Data")!.GetValue(icon)).ToArray() is [Geometry], "the language has no globe");
        string[] names = ThemeAudit.Names;
        var held = (Usual: Own("ContextMenuBackground"), Line: ((LinearGradientBrush)Application.Current.FindResource("ComboBoxBorderBrush")).GradientStops.Select(stop => stop.Color).ToArray(), Text: Brush("Text"));
        foreach (var theme in ThemeNames.All.Reverse())
        {
            Choice(theme.Id).IsChecked = true;
            Assert(Written.Theme == theme.Id && names.All(name => Brush(name).Color == ThemeAudit.ColorOf(theme.Id, name)) && ReferenceEquals(held.Text, Brush("Text")), "the choice does not act or is not remembered at once: " + theme.Id);
            bool usual = theme.Id == ThemeNames.Default;
            Assert(Own("ContextMenuBackground") == (usual ? held.Usual : Brush("Popup").Color) && Own("ToolTipForeground") is var tip && (usual || tip == Brush("Text").Color) &&
                ((LinearGradientBrush)Application.Current.FindResource("ComboBoxBorderBrush")).GradientStops.Select(stop => stop.Color).SequenceEqual(usual ? held.Line : held.Line.Select(_ => Brush("FieldLine").Color)), "menus and lists keep the colours of another theme: " + theme.Id);
            Assert(((SolidColorBrush)window.Foreground).Color is var ink && (usual || ink == Brush("Text").Color), "the window writes in another colour: " + theme.Id + " " + window.Foreground);
        }
        // The arrows go round in a circle.
        var picker = Inside<UserControl>(Rows).Single(part => part.GetType().Name == "ThemePicker");
        void Move(string from, int step) => picker.GetType().GetMethod("Move", Hidden)!.Invoke(picker, [from, step]);
        Move(ThemeNames.Default, -1); Assert(Written.Theme == ThemeNames.All[^1].Id, "left from the first one"); Move(ThemeNames.All[^1].Id, 1); Assert(Written.Theme == ThemeNames.Default, "right from the last one");
        // The next start takes what was written, an unknown name means the default theme.
        ThemeAudit.Apply("nord"); Assert(Brush("Surface").Color == ThemeAudit.ColorOf("nord", "Surface"), "nord"); ThemeAudit.Apply("no-such-theme"); Assert(Brush("Surface").Color == ThemeAudit.ColorOf(ThemeNames.Default, "Surface"), "an unknown theme");

        Tagged<ComboBox>("look-language").SelectedIndex = 1;
        Assert(Written.Language == "en" && Words(Rows).StartsWith("Language|") && IsOpen, "the language does not act at once: " + Words(Rows));
        Tagged<ComboBox>("look-language").SelectedIndex = 0;
        Press(Tagged<ToggleButton>("look-view0")); Assert((bool)Get("compact")! && Written.Compact && IsOpen, "the narrow view"); Press(Tagged<ToggleButton>("look-view1")); Assert(!(bool)Get("compact")! && !Written.Compact, "the wide view");
        Press(Tagged<ToggleButton>("look-sort1")); Assert((ItemSort)Get("itemSort")! == ItemSort.ModifiedNewest && Written.DefaultItemSort == ItemSort.ModifiedNewest, "the order"); Press(Tagged<ToggleButton>("look-sort0"));
        var esc = new KeyEventArgs(Keyboard.PrimaryDevice, new OffscreenSource(), 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        ((UIElement)Get("lookOverlay")!).RaiseEvent(esc); Assert(!IsOpen && Rows.Children.Count == 0, "Escape does not close");
        // The settings have no more of what has moved.
        Call("SettingsClick", window, new RoutedEventArgs()); string settings = Words(Control<StackPanel>("SettingsRows"));
        Assert(!settings.Contains("Вид окна") && !settings.Contains("Сортировка по умолчанию") && !settings.Contains("|Язык|"), "the settings still have it: " + settings); Open(); Assert(!IsOpen, "the window opens over the settings"); Call("CloseSettings");

        // ----- Every language, wide, narrow and low: nothing is cut -----
        var titles = new HashSet<string>(); var wrong = new List<string>();
        for (int index = 0; index < 10; index++)
        {
            Call("SetLanguage", index); titles.Add((string)menu[place].Header);
            foreach (var (compact, width, height) in new[] { (false, 1164, 900), (true, 444, 721), (true, (int)WindowLayout.MinCompactWidth, (int)WindowLayout.MinHeight) })
            {
                Call("SetCompact", compact); Open(); Lay(width, height); Lay(width, height); if (height > 700) Save($"look-language-{index}-{width}");
                var box = (Border)Get("lookBox")!; var corner = box.TranslatePoint(new Point(box.ActualWidth, box.ActualHeight), view); var start = box.TranslatePoint(new Point(), view);
                if (start.X < 0 || start.Y < 0 || corner.X > width || corner.Y > height) wrong.Add($"language {index}, {width}×{height}: the window is outside: {start} {corner}");
                wrong.AddRange(FontFit.Problems(view, FontNames.Default).Where(problem => problem.Contains("lookRows") || Inside<TextBlock>(Rows).Any(text => text.Text.Length > 3 && problem.Contains($"“{text.Text}”"))).Where(problem => !problem.StartsWith("another font", StringComparison.Ordinal)).Select(problem => $"language {index}, {width}×{height}: {problem}"));
                Call("CloseLook");
            }
        }
        Assert(titles.Count == 10 && wrong.Count == 0, $"{titles.Count} titles, {wrong.Count} places do not fit: " + string.Join("; ", wrong.Take(8)));
        Call("SetLanguage", 0); Call("SetCompact", false);

        // ----- Pictures of the main screens in every theme; the theme is changed while they are open -----
        WindowLayout sample = new() { KeepPastFiles = false, VersionInFileName = false };
        Set("layout", sample);
        string path = Path.Combine(root, "demo-vault.kdbx");
        using (var vault = TestVault.Create(path, password))
        {
            string home = vault.Folders[1].Id, mail = NewId(), file = NewId();
            var item = new VaultItem(mail, home, ItemKind.Login, "Почта Example", "demo@example.com", "Fictional-0Oo-1lI-5S", "https://example.com", "Резервные коды — в ящике стола") { Expires = DateOnly.FromDateTime(DateTime.Today).AddDays(5) };
            vault.SaveItems([item, new(file, vault.Folders[2].Id, ItemKind.Text, "Домашняя сеть.txt", Text: "# Роутер\nАдрес 192.0.2.1\n---\nПароль гостевой сети: Fictional-guest"), new(NewId(), home, ItemKind.Login, "Магазин Demo", "shop@example.com", "Fictional-shop")]);
            vault.SaveItem(item with { Password = "Fictional-second", Text = "Резервные коды — в сейфе" }); vault.SaveItem(item with { Password = "Fictional-third", Login = "new@example.com", Text = "Резервные коды — в сейфе" });
            Set("session", vault); Call("EnterWorkspace"); Call("SelectFolder", home);
            All("main", () => { Call("ShowItem", mail); Control<TextBox>("LoginField").Text = "edited@example.com"; }, () => Call("ClearPending"));
            All("text", () => { Call("SelectFolder", vault.Folders[2].Id); Call("ShowItem", file); Control<TextBox>("Search").Text = "сети"; }, () => Control<TextBox>("Search").Clear());
            All("settings", () => Call("SettingsClick", window, new RoutedEventArgs()), () => Call("CloseSettings"), again: true);
            All("history", () => { Call("SelectFolder", home); Call("ShowItem", mail); Call("OpenItemHistory", vault, mail, null); }, () => Call("CloseHistory"));
            All("look", Open, () => Call("CloseLook"), 900, true);
            Call("LockVault");
        }
        Set("layout", new WindowLayout()); Call("UpdateWelcome");
        All("start", () => { }, () => { });
        Set("layoutPath", pathBefore); Set("layout", before); ThemeAudit.Apply(null);
        Console.WriteLine($"PASS themes: 16 themes, {pairs.Length} pairs of colours can be read in each, live change of everything, the window “Language and appearance” in 10 languages");

        // Again: what is shown as switched off is built for the theme, and the theme cannot be changed while the settings are open.
        void All(string name, Action open, Action close, int height = 721, bool again = false)
        {
            open(); ThemeAudit.Apply(null); Lay(1164, height); Idle(); Lay(1164, height); Save($"{name}-green-before");
            foreach (var theme in ThemeNames.All.Skip(1).Append(ThemeNames.All[0]))
            {
                Set("layout", (WindowLayout)Get("layout")! with { Theme = theme.Id }); ThemeAudit.Apply(theme.Id); if (again) { close(); open(); }
                Lay(1164, height); Idle(); Lay(1164, height); Save($"{name}-{theme.Id}");
            }
            Assert(File.ReadAllBytes(Path.Combine(root, name + "-green-before.png")).SequenceEqual(File.ReadAllBytes(Path.Combine(root, name + "-green.png"))), $"after all themes the default one is not as it was: {name}");
            close();
        }
    }

    private RadioButton Choice(string theme) => Inside<RadioButton>(Rows).Single(choice => choice.GroupName == "UiTheme" && choice.Tag as string == theme);
    private static string Words(DependencyObject part) => string.Join("|", Inside<TextBlock>(part).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text).Where(text => text.Length > 0));
}
