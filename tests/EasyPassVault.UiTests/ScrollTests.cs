using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>
/// Scroll bars have a place of their own and never lie on what they scroll. <see cref="Look"/> looks at every picture of the other checks too.
/// Everything in the vault is made up.
/// </summary>
internal sealed class ScrollTests(Window window, FrameworkElement view, string root, string password)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception("Scroll bars: " + message); }
    private object? Call(string name, params object?[] args) => window.GetType().GetMethods(Hidden).First(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(window, args);
    private object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    private void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    private T Control<T>(string name) => (T)window.FindName(name);
    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    private static void Await(Task task) { for (var watch = System.Diagnostics.Stopwatch.StartNew(); !task.IsCompleted && watch.Elapsed.TotalSeconds < 60; Thread.Sleep(5)) Idle(); task.GetAwaiter().GetResult(); Idle(); }
    private static void Lay(FrameworkElement part, double width, double height) { for (int pass = 0; pass < 3; pass++) { Idle(); part.Measure(new Size(width, height)); part.Arrange(new Rect(0, 0, width, height)); part.UpdateLayout(); } }

    private static IEnumerable<T1> Inside<T1>(DependencyObject parent) where T1 : DependencyObject
    {
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(parent); n++)
        {
            var child = VisualTreeHelper.GetChild(parent, n);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T1 match) yield return match;
            foreach (var nested in Inside<T1>(child)) yield return nested;
        }
    }
    private static Rect Place(FrameworkElement element, Visual within) => element.TransformToAncestor(within).TransformBounds(new Rect(element.RenderSize));

    /// <summary>The names of what has a bar in the picture. A bar on its content, out of the window or without its look is a mistake.</summary>
    public static HashSet<string> Look(FrameworkElement view, string where)
    {
        var names = new HashSet<string>();
        foreach (var scroll in Inside<ScrollViewer>(view))
        {
            string name = (scroll.TemplatedParent as FrameworkElement ?? scroll).Name;
            var content = Place(Inside<ScrollContentPresenter>(scroll).First(part => ReferenceEquals(part.TemplatedParent, scroll)), view);
            foreach (var bar in Inside<ScrollBar>(scroll).Where(bar => ReferenceEquals(bar.TemplatedParent, scroll)))
            {
                var place = Place(bar, view); bool down = bar.Orientation == Orientation.Vertical;
                Assert((down ? place.Width : place.Height) == 14 && !(Rect.Intersect(place, content) is { Width: > .1, Height: > .1 }), $"{where}, “{name}”: the bar {place} is on the content {content}");
                if (bar.Track?.Thumb is not { ActualHeight: > 0, ActualWidth: > 0 } thumb) continue;
                var shape = Inside<Border>(thumb).Single(); var drawn = Place(shape, bar);
                Assert((down ? drawn.Width : drawn.Height) == 6 && Math.Abs(14 - (down ? drawn.Right : drawn.Bottom) - 5) < .1 && (down ? drawn.Height : drawn.Width) >= 34, $"{where}, “{name}”: the thumb {drawn}");
                names.Add(name);
            }
        }
        return names;
    }

    public void Run()
    {
        string[] changed = ["layout", "layoutPath"]; var before = changed.ToDictionary(name => name, Get); static string Id(int n) => n.ToString("X32"); string path = Path.Combine(root, "demo-scroll.kdbx");
        using (var made = TestVault.Create(path, password))
        {
            made.SaveChanges(new()
            {
                Folders = [.. Enumerable.Range(1, 24).Select(n => new FolderChange(Id(900 + n), new("Выдуманная папка " + n, made.Folders[0].Id)))], Codes = [.. Enumerable.Range(1, 30).Select(n => new OtpChange(Id(700 + n), new(Id(700 + n), "Demo " + n, "demo", OtpKey.Parse("BANKDEMOBANKDEMO"))))],
                Items = [.. Enumerable.Range(1, 150).Select(n => new VaultItem(Id(n), Id(901 + n % 3), ItemKind.Login, "Demo " + n, "demo@example.com", "Demo-pass", "https://example.com", "вымысел")), new(Id(500), Id(901), ItemKind.Text, "demo.txt", Text: string.Join("\n", Enumerable.Range(1, 90).Select(n => "Выдуманная строка " + n)))]
            });
            for (int n = 0; n < 30; n++) made.SaveChanges(new() { Items = [made.GetItem(Id(1)) with { Login = "demo-" + n }] });
        }
        Set("layoutPath", Path.Combine(root, "settings.json")); Set("layout", new WindowLayout()); Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false);
        void Seen(string where, double width, double height, string wanted) { Lay(view, width, height); var names = Look(view, where); Assert(wanted.Split(' ').All(names.Contains), $"{where}: nothing to scroll in {string.Join(" ", wanted.Split(' ').Except(names))}"); }
        try
        {
            Await((Task)Call("OpenVault", path, password)!);
            foreach (var (theme, language) in new[] { ("green", 0), ("nord", 0), ("green", 5) })
            {
                ThemeAudit.Apply(theme); Call("SetLanguage", language);
                foreach (bool narrow in new[] { false, true })
                {
                    if ((bool)Get("compact")! != narrow) Call("SetCompact", narrow); var (width, height) = narrow ? (404.0, 481.0) : (1164, 721); string where = $"{theme} {language} {width}";
                    Call("SelectFolder", ""); Call("BackToListClick", window, new RoutedEventArgs()); Seen(where, width, height, narrow ? "ItemList" : "ItemList FolderList"); Call("ShowItem", Id(500)); Seen(where + " text", width, height, "EditorScroll");
                    Call("SettingsClick", window, new RoutedEventArgs()); Seen(where + " settings", width, height, "SettingsScroll"); Call("CloseSettings");
                    Call("VaultHistoryClick", window, new RoutedEventArgs()); Seen(where + " history", width, height, "HistoryList"); Call("CloseHistory"); Call("OpenOtpSection"); Seen(where + " codes", width, height, "OtpScroll");
                }
                Call("SetCompact", false); Call("SelectFolder", "");
            }
            ThemeAudit.Apply(null); Call("SetLanguage", 0);

            // Every theme has a colour of its own, in the default one too it is seen on every back; an open window gets it at once. The folders in all themes on one picture.
            var pairs = ThemePairs.All.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(" | ")).Where(part => part[0] == "ScrollThumb").Select(part => part[1]).ToArray(); var used = new HashSet<Color>();
            Lay(view, 1164, 721); var tree = Inside<ScrollBar>(Control<TreeView>("FolderList")).First(); var shapeOf = Inside<Border>(tree.Track.Thumb).Single(); var dragged = (DependencyPropertyKey)typeof(Thumb).GetField("IsDraggingPropertyKey", Hidden)!.GetValue(null)!; var pane = Control<Border>("FoldersPane");
            var sheet = new DrawingVisual(); using (var draw = sheet.RenderOpen())
                for (int n = 0; n < ThemeNames.All.Length; n++)
                {
                    string id = ThemeNames.All[n].Id; ThemeAudit.Apply(id); Color rest = ((SolidColorBrush)shapeOf.Background).Color; Assert(used.Add(rest), id + " has the colour of another theme");
                    for (int state = 0; state < 2; state++)
                    {
                        if (state == 1) tree.Track.Thumb.SetValue(dragged, true); Lay(view, 1164, 721); Color shown = ((SolidColorBrush)shapeOf.Background).Color; Assert(shapeOf.ActualWidth == 6 + 2 * state, $"{id}: the width {shapeOf.ActualWidth}");
                        foreach (string back in pairs) { double now = ThemeAudit.Contrast(shown, ThemeAudit.ColorOf(id, back)), calm = ThemeAudit.Contrast(rest, ThemeAudit.ColorOf(id, back)); Assert(now >= 3 && (state == 0 || now > calm), $"{id}: {now:0.00} on {back}"); }
                        var picture = new RenderTargetBitmap(220, 420, 96, 96, PixelFormats.Pbgra32); TextElement.SetForeground(view, new SolidColorBrush(ThemeAudit.ColorOf(id, "Text"))); view.UpdateLayout(); var part = new DrawingVisual(); using (var one = part.RenderOpen()) one.DrawRectangle(new VisualBrush(pane) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, 220, pane.ActualHeight)); picture.Render(part);
                        var place = new Point(n % 8 * 450 + state * 222, n / 8 * 450); draw.DrawImage(picture, new Rect(place.X, place.Y + 24, 220, 420)); if (state == 0) draw.DrawText(new FormattedText(id, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 15, Brushes.Black, 1), new Point(place.X + 4, place.Y + 2));
                    }
                    tree.Track.Thumb.ClearValue(dragged);
                }
            var all = new RenderTargetBitmap(3600, 900, 96, 96, PixelFormats.Pbgra32); var white = new DrawingVisual(); using (var draw = white.RenderOpen()) draw.DrawRectangle(Brushes.White, null, new Rect(0, 0, 3600, 900)); all.Render(white); all.Render(sheet); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(all)); using (var file = File.Create(Path.Combine(root, "themes.png"))) encoder.Save(file);
            ThemeAudit.Apply(null);

            // The smallest panel of folders: the numbers and "⋯" are whole.
            Control<ColumnDefinition>("FoldersColumn").Width = new GridLength(WindowLayout.MinFoldersWidth); var folders = Control<TreeView>("FolderList"); var node = ((Dictionary<string, TreeViewItem>)Get("folderNodes")!)[Id(901)]; node.IsSelected = true; Seen("the smallest panel", 1164, 721, "FolderList");
            var scroll = Inside<ScrollViewer>(folders).First(); var room = Place(Inside<ScrollContentPresenter>(scroll).First(), view);
            var parts = Inside<FrameworkElement>(folders).Where(part => part.Name is "FolderCount" or "FolderMore").ToArray(); Assert(parts.Count(part => part.Name == "FolderMore") == 1 && parts.Length > 10 && parts.All(part => Place(part, view).Right <= room.Right && part.ActualWidth >= part.DesiredSize.Width - part.Margin.Left - part.Margin.Right - .1), "a number or “⋯” is cut");
            Control<ColumnDefinition>("FoldersColumn").Width = new GridLength(220);

            // With the bar and without it the lists have the same width; elsewhere there is no empty place without a bar.
            Lay(view, 1164, 721); double wide = scroll.ViewportWidth; Assert(scroll.ComputedVerticalScrollBarVisibility == Visibility.Visible, "no bar"); Lay(view, 1164, 2000); Assert(scroll.ComputedVerticalScrollBarVisibility == Visibility.Collapsed && scroll.ViewportWidth == wide, $"the folders move: {wide}, {scroll.ViewportWidth}");
            var plain = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { Height = 300 } }; Lay(plain, 200, 400); Assert(plain.ViewportWidth == 200, "an empty place without a bar"); Lay(plain, 200, 100); Assert(plain.ViewportWidth == 186, "no place for the bar"); Look(plain, "alone");
            // A press beside the thumb turns a page, dragging moves; a long list makes only the rows that are seen.
            var bar = Inside<ScrollBar>(plain).First(); ScrollBar.PageDownCommand.Execute(null, bar); Lay(plain, 200, 100); Assert(plain.VerticalOffset == 100, "a page: " + plain.VerticalOffset);
            bar.Track.Thumb.RaiseEvent(new DragStartedEventArgs(0, 0)); bar.Track.Thumb.RaiseEvent(new DragDeltaEventArgs(0, 1000)); bar.Track.Thumb.RaiseEvent(new DragCompletedEventArgs(0, 1000, false)); Lay(plain, 200, 100); Assert(plain.VerticalOffset == 200, "dragging: " + plain.VerticalOffset);
            Call("BackToListClick", window, new RoutedEventArgs()); Lay(view, 1164, 721); int rows = Inside<ListBoxItem>(Control<ListBox>("ItemList")).Count(); Assert(rows is > 5 and < 40 && Control<ListBox>("ItemList").Items.Count > 40, $"the list makes {rows} rows");
        }
        finally { ThemeAudit.Apply(null); Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false); if (Get("session") is not null) Await((Task)Call("LockVault")!); foreach (var (name, value) in before) Set(name, value); view.ClearValue(TextElement.ForegroundProperty); }
        Console.WriteLine("PASS WPF: scroll bars beside the content (light, dark, Arabic, narrow, the smallest folders, a page, dragging)");
    }
}
