using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>The start screen: without recent files and with them, in all languages and widths. Files and paths are made up.</summary>
internal static class StartTests
{
    private const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    public static void Run(Window window, FrameworkElement view, string root)
    {
        object? Get(string name) => window.GetType().GetField(name, All)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, All)!.SetValue(window, value);
        object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, All)!.Invoke(window, args);
        T Control<T>(string name) => (T)window.FindName(name);
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Start screen: " + message); }
        void Click(ButtonBase button) { if (button is ToggleButton toggle) toggle.IsChecked = !(toggle.IsChecked ?? false); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button)); }
        IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) yield return match;
                foreach (var nested in Inside<T>(child)) yield return nested;
            }
        }
        void Lay(double width, double height)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            for (int pass = 0; pass < 2; pass++) { view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); }
        }
        void Capture(string name, int width = 1164, int height = 721)
        {
            Lay(width, height); FontFit.Look(view, "start " + name, () => Lay(width, height));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(view);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(root, "start-" + name + ".png"));
            encoder.Save(file);
        }
        // A window that was never on the screen has no IsVisible; a hidden parent is looked for instead.
        bool Shown(DependencyObject? element) { for (; element is not null && element != view; element = VisualTreeHelper.GetParent(element)) if (element is UIElement { Visibility: not Visibility.Visible }) return false; return true; }
        Rect Place(FrameworkElement element) => element.TransformToAncestor(view).TransformBounds(new Rect(element.RenderSize));
        // Nothing is cut on the right and no two buttons lie on each other; a text that is not allowed to shorten itself fits.
        void Fits(string where, DependencyObject part, double width)
        {
            foreach (var element in Inside<FrameworkElement>(part).Where(element => element is TextBlock or ButtonBase { TemplatedParent: null } && element.ActualWidth > 0 && Shown(element)))
            {
                var place = Place(element);
                Assert(place.Left >= -.5 && place.Right <= width + .5, $"{where}: out of the window: {(element as TextBlock)?.Text ?? element.Name} {place}");
                if (element is TextBlock { TextTrimming: TextTrimming.None } text)
                {
                    var shown = new TextBlock { Text = new TextRange(text.ContentStart, text.ContentEnd).Text, FontSize = text.FontSize, FontWeight = text.FontWeight, FontFamily = text.FontFamily, TextWrapping = text.TextWrapping };
                    shown.Measure(new Size(text.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : text.ActualWidth + .5, double.PositiveInfinity));
                    Assert(shown.DesiredSize.Width <= text.ActualWidth + 1, $"{where}: cut: {text.Text}");
                }
            }
        }

        var keptLayout = Get("layout"); var keptPath = Get("layoutPath"); var keptSort = Get("itemSort"); var keptBrowser = Get("openInBrowser");
        string settings = Path.Combine(root, "start-settings.json");
        Set("layoutPath", settings);
        string[] cultures = ((Array)window.GetType().GetField("Languages", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Cast<object>()
            .Select(item => (string)item.GetType().GetProperty("Culture")!.GetValue(item)!).ToArray();
        string[] shownOrder = ["en", "ru", "zh-CN", "hi", "es", "ar", "fr", "bn", "pt-BR", "id"];
        int Language() => (int)Get("language")!;
        void Restore() { Call("RestoreWindowLayout"); Call("SetLanguage", Math.Max(0, Array.IndexOf(cultures, ((WindowLayout)Get("layout")!).Language))); }

        // ----- The language of the first start -----
        Restore();
        Assert(cultures[Language()] == "en" && Control<TextBlock>("Status").Text.StartsWith("Version ", StringComparison.Ordinal), "the very first start is not in English");
        Assert(!File.Exists(settings), "a settings file appeared before anything was chosen");
        var view1 = Control<UserControl>("WelcomeIntro");
        T Part<T>(string name) => (T)view1.FindName(name);
        Lay(1164, 721);
        ToggleButton[] LanguageButtons(DependencyObject part) => Inside<ToggleButton>(part).Where(button => button.Content is string).ToArray();
        var buttons = LanguageButtons(view1);
        Assert(buttons.Length == 10 && buttons.Select(button => button.IsChecked == true).ToArray() is { } first && first[0] && first.Count(on => on) == 1, "not ten languages, or English is not the marked one");
        // Closing without a choice writes the file; the next start stays English.
        Assert(WindowLayoutStore.Save(settings, (WindowLayout)Get("layout")!), "settings not written");
        Restore();
        Assert(cultures[Language()] == "en", "the second start of a new user is not in English");
        // Somebody who already uses the program: a file without a language, and a file that cannot be read.
        foreach (string content in (string[])["{ \"Compact\": false }", "not a settings file"])
        {
            File.WriteAllText(settings, content);
            Restore();
            Assert(cultures[Language()] == "ru", "a settings file without a language does not mean Russian: " + content);
        }

        // ----- Without recent files -----
        Assert(Control<Border>("HeaderBar").Visibility == Visibility.Collapsed && Control<Button>("SourceLink").Visibility == Visibility.Collapsed, "the first screen has the header or the link of the other one");
        var seen = new HashSet<string>();
        for (int i = 0; i < 10; i++)
        {
            Click(buttons[i]);
            Assert(cultures[Language()] == shownOrder[i] && WindowLayoutStore.Load(settings).Language == shownOrder[i], "the pressed language is not used or not remembered at once: " + shownOrder[i]);
            Assert(buttons.Select(button => button.IsChecked == true).SequenceEqual(Enumerable.Range(0, 10).Select(index => index == i)), "the mark did not move to " + shownOrder[i]);
            Capture("first-" + shownOrder[i]);
            Fits("first " + shownOrder[i], view1, 1164);
            string texts = string.Join("|", Inside<TextBlock>(view1).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text));
            Assert(seen.Add(texts), "two languages with the same texts");
            Assert(shownOrder[i] == "ru" || !texts.Replace("Русский", "").Any(letter => letter is >= 'А' and <= 'я'), "Russian words in " + shownOrder[i]);
            Assert(Part<ScrollViewer>("CardsScroll").ScrollableHeight == 0 && Part<ScrollViewer>("EntranceScroll").ScrollableHeight == 0, "the usual window has to be scrolled in " + shownOrder[i]);
            Capture("first-narrow-" + shownOrder[i], 444);
            Fits("first narrow " + shownOrder[i], view1, 444);
        }
        // Pressing the chosen language again leaves it chosen.
        Click(buttons[9]);
        Assert(buttons[9].IsChecked == true && cultures[Language()] == "id", "the chosen language can be switched off");
        Click(buttons[1]);
        Assert(Part<Button>("CreateButton").Content as string == "Создать хранилище" && Part<Button>("OpenButton").Content as string == "Открыть хранилище" &&
            Part<Button>("SourceBadge").Content as string == "Исходный код" && AutomationProperties.GetName(Part<Button>("SourceBadge")) == "Исходный код на GitHub", "the Russian words are not those of the mockup");

        Grid cards = Part<Grid>("Cards");
        foreach (var (width, height, columns) in ((int, int, int)[])[(1164, 721, 3), (1500, 950, 3), (1100, 721, 3), (934, 601, 2), (444, 721, 2), (404, 481, 2)])
        {
            Capture($"first-{width}x{height}", width, height);
            Assert(cards.ColumnDefinitions.Count == columns, $"{width}: {cards.ColumnDefinitions.Count} cards in a row");
            Fits($"first {width}", view1, width);
            var menu = Place(Part<Button>("MenuOnStart"));
            Assert(menu.Width == 36 && Math.Abs(width - 16 - menu.Right) < 1, "the menu button moved");
            Assert(width < 860 || cards.Children.Cast<FrameworkElement>().All(card => !Place(card).IntersectsWith(menu)), $"{width}: the menu button covers a card");
            var scroll = Part<ScrollViewer>(width < 860 ? "Page" : "CardsScroll");
            if (scroll.ScrollableHeight > 0) { scroll.ScrollToEnd(); view.UpdateLayout(); Assert(width >= 860 || Place(Part<Button>("MenuOnStart")).Bottom < 0, "the menu button lies on the cards"); Assert(Place((FrameworkElement)cards.Children[8]).Bottom <= height - 20, $"{width}: the last card cannot be reached"); Capture($"first-{width}x{height}-end", width, height); scroll.ScrollToTop(); }
        }

        // ----- Links: only these two, without anything added -----
        var opened = new List<string>();
        Set("openInBrowser", (Action<Uri>)(address => opened.Add(address.OriginalString)));
        Click(Part<Button>("SourceBadge"));
        var link = Inside<TextBlock>(cards).SelectMany(block => block.Inlines.OfType<Hyperlink>()).Single();
        link.DoClick();
        Assert(opened.SequenceEqual(["https://github.com/dmakhazen/easy-pass-vault", "https://keepass.info/help/kb/kdbx.html"]), "the links open: " + string.Join(" ", opened));

        // The mark of GitHub: white or black, in its proportions, and a quarter of its size free around it.
        void Mark(Button link, Color ink, FrameworkElement ground)
        {
            var mark = Inside<FrameworkElement>(link).Single(element => element.GetType().Name == "StartIcon");
            object? Of(string name) => mark.GetType().GetProperty(name)!.GetValue(mark);
            var outline = ((Geometry)Of("Data")!).Bounds;
            Assert(Of("Units") is Size { Width: 98, Height: 96 } && Math.Abs(outline.Width - 98) < .1 && Math.Abs(outline.Height - 95) < 1 && ((SolidColorBrush)Of("Fill")!).Color == ink, "the mark of GitHub was changed");
            Rect place = Place(mark), around = Place(ground), words = Place(Inside<TextBlock>(link).First());
            double free = mark.ActualWidth / 4;
            Assert(place.Top - around.Top >= free && around.Bottom - place.Bottom >= free && place.Left - around.Left >= free && words.Left - place.Right >= free, $"too little room around the mark of GitHub: {place} in {around}, words {words}");
        }
        Lay(1164, 721);
        Mark(Part<Button>("SourceBadge"), Colors.White, Inside<Border>(Part<Button>("SourceBadge")).First());

        // ----- With recent files -----
        string folder = Path.Combine(root, "demo"), deep = Path.Combine(root, "demo", "Очень длинное название папки с семейными документами и паролями", "Архив за прошлые годы");
        Directory.CreateDirectory(deep);
        string Make(string directory, string name) { string path = Path.Combine(directory, name); File.WriteAllBytes(path, []); return path; }
        var now = new DateTime(2026, 12, 27, 15, 27, 0, DateTimeKind.Utc);
        string main = Make(folder, "demo-vault.kdbx"), family = Make(folder, "demo-family.kdbx"), work = Make(folder, "demo-work_v3.kdbx"), gone = Path.Combine(folder, "demo-old.kdbx");
        Make(folder, "demo-work_v5.kdbx");
        string longName = Make(deep, "Семейное хранилище паролей и важных текстов со всеми подробностями за две тысячи двадцать шестой год.kdbx");
        void Recent(params string[] paths)
        {
            Set("layout", (WindowLayout)Get("layout")! with { RecentVaults = RecentVaultList.From(paths.Select((path, i) => new RecentVault(path, now.AddDays(-i)))) });
            Set("welcomePath", null);
            Call("UpdateWelcome");
        }
        Recent(main, family, work, gone);
        Lay(1164, 721);
        var recents = Control<ScrollViewer>("WelcomeRecent");
        Assert(view1.Visibility == Visibility.Collapsed && recents.Visibility == Visibility.Visible && Control<Border>("HeaderBar").Visibility == Visibility.Visible &&
            Control<Button>("SourceLink").Visibility == Visibility.Visible && Control<Button>("SourceLink").Content as string == "Исходный код на GitHub" &&
            Control<Button>("MenuButton").Content is FrameworkElement, "the screen with recent files lacks its header, its gear or its link");
        Mark(Control<Button>("SourceLink"), Colors.Black, (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(Control<Button>("SourceLink"))));
        Click(Control<Button>("SourceLink"));
        Assert(opened.Count == 3 && opened[2] == opened[0], "the link in the bottom line opens something else");
        var picks = LanguageButtons(Control<FrameworkElement>("WelcomeLanguages"));
        for (int i = 0; i < 10; i++)
        {
            Click(picks[i]);
            Assert(cultures[Language()] == shownOrder[i] && WindowLayoutStore.Load(settings).Language == shownOrder[i] && picks[i].IsChecked == true, "the second screen does not change the language: " + shownOrder[i]);
            Capture("recent-" + shownOrder[i]);
            Fits("recent " + shownOrder[i], recents, 1164);
            Assert(recents.ScrollableHeight == 0, "four files do not fit in " + shownOrder[i]);
            Capture("recent-narrow-" + shownOrder[i], 444);
            Fits("recent narrow " + shownOrder[i], recents, 444);
        }
        // A password typed before the language was changed stays.
        Control<PasswordBox>("RecentPassword").Password = "made-up-words";
        Click(picks[0]); Click(picks[1]);
        Assert(Control<PasswordBox>("RecentPassword").Password == "made-up-words", "changing the language cleared the password");
        Control<PasswordBox>("RecentPassword").Clear();

        Recent(longName, main, family, work, gone);
        Capture("recent-five");
        Assert(Control<ItemsControl>("OtherRecentList").Items.Count == 4 && recents.ScrollableHeight == 0, "five files do not fit into the usual window");
        Fits("five", recents, 1164);
        Capture("recent-five-934x601", 934, 601);
        Capture("recent-five-444", 444);
        Fits("five narrow", recents, 444);
        Recent(gone, longName);
        Capture("recent-missing");
        Assert(Control<Button>("RecentRemoveButton").Visibility == Visibility.Visible && Control<DockPanel>("RecentPasswordRow").Visibility == Visibility.Collapsed, "a missing file lost its button");
        Recent(work, main);
        Capture("recent-newer");
        Assert(Control<TextBlock>("RecentInfo").Text.StartsWith("есть версия новее", StringComparison.Ordinal), "the mark of a newer version is gone");
        Recent(main);
        Capture("recent-one");
        // The last file leaves the list: back to the first screen.
        Recent(gone);
        Click(Control<Button>("RecentRemoveButton"));
        Assert(view1.Visibility == Visibility.Visible && recents.Visibility == Visibility.Collapsed, "an empty list does not bring the first screen back");

        Set("layout", keptLayout); Set("layoutPath", keptPath); Set("itemSort", keptSort); Set("openInBrowser", keptBrowser);
        Call("SetLanguage", 0);
        Console.WriteLine("Start screen: passed.");
    }
}
