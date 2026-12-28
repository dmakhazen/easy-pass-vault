using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>Colours and icons of folders in the window: the menu, the tree, the search, the narrow window, unsaved edits and the history. Everything in the vault is made up.</summary>
internal static class FolderLookTests
{
    private const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    public static void Run(Window window, FrameworkElement view, string root)
    {
        object? Get(string name) => window.GetType().GetField(name, All)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, All)!.SetValue(window, value);
        object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, All)!.Invoke(window, args);
        T Control<T>(string name) => (T)window.FindName(name);
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Folder looks: " + message); }
        void Click(UIElement button) => button.RaiseEvent(new RoutedEventArgs(button is MenuItem ? MenuItem.ClickEvent : ButtonBase.ClickEvent, button));
        void Await(Task task)
        {
            if (!task.IsCompleted)
            {
                var frame = new DispatcherFrame(); var dispatcher = Dispatcher.CurrentDispatcher;
                task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
            }
            task.GetAwaiter().GetResult();
        }
        IEnumerable<T> Inside<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) yield return match;
                foreach (var nested in Inside<T>(child)) yield return nested;
            }
        }
        IEnumerable<T> Logical<T>(DependencyObject parent) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is T match) yield return match;
                foreach (var nested in Logical<T>(child)) yield return nested;
            }
        }
        void Write(Visual visual, string name, double width, double height)
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(root, "folders-" + name + ".png")); encoder.Save(file);
        }
        void Lay(int width = 1164)
        {
            for (int pass = 0; pass < 2; pass++) { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); view.Measure(new Size(width, 721)); view.Arrange(new Rect(0, 0, width, 721)); view.UpdateLayout(); }
        }
        void Capture(string name, int width = 1164) { Lay(width); FontFit.Look(view, "folders " + name, () => Lay(width)); Write(view, name, width, 721); }
        var menu = Control<ContextMenu>("FolderMenu");
        Size LayMenu() { menu.InvalidateMeasure(); menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); menu.Arrange(new Rect(menu.DesiredSize)); menu.UpdateLayout(); return menu.RenderSize; }
        void CaptureMenu(string name) { var size = LayMenu(); FontFit.Look(menu, "folder menu " + name, () => LayMenu()); Write(menu, name, size.Width, size.Height); }
        string Word(object glyph, string name) => (string)glyph.GetType().GetProperty(name)!.GetValue(glyph)!;
        string LookOf(object glyph) => Word(glyph, "Color") + "/" + Word(glyph, "Icon");
        bool IsGlyph(object element) => element.GetType().Name == "FolderGlyph";
        Color Brush(string name) => ((SolidColorBrush)view.FindResource("Folder." + name)).Color;

        var keptLayout = Get("layout"); var keptPath = Get("layoutPath"); var keptWelcome = Get("welcomePath");
        Set("layoutPath", Path.Combine(root, "folders-settings.json"));
        Set("layout", new WindowLayout { KeepPastFiles = false, VersionInFileName = false });
        const string password = "Fictional-folders-482!";
        string file = Path.Combine(root, "demo-folders.kdbx");
        var vault = TestVault.Create(file, password);
        string top = vault.Folders[0].Id;
        string Known(string name) => vault.Folders.Single(folder => folder.DisplayName == name).Id;
        string home = Known("Личное"), work = Known("Работа"), notes = Known("Заметки");
        string house = new('1', 32), docs = new('2', 32), servers = new('3', 32), mail = new('4', 32), finance = new('5', 32);
        int next = 0;
        VaultItem Entry(string folder, string title, string login) => new((++next).ToString("X32"), folder, ItemKind.Login, title, login, "made-up", "https://example.com");
        VaultItem Text(string folder, string title, string text) => new((++next).ToString("X32"), folder, ItemKind.Text, title, Text: text);
        vault.SaveChanges(new()
        {
            Folders = [new(house, new("Дом", home)), new(docs, new("Документы", home)), new(servers, new("Серверы", work)), new(mail, new("Почта", work)), new(finance, new("Финансы", top))],
            Items = [Text(notes, "Домашняя сеть.txt", "# Домашняя сеть\nРоутер: demo-router"), Entry(home, "Магазин Demo", "demo-user"), Entry(home, "Почта Example", "demo@example.com"), Text(house, "Роутер.txt", "# Роутер\nМодель: Demo Router 7"),
                Text(docs, "Страховка.txt", "# Страховка\nДоговор № 000-111"), Entry(work, "Репозиторий Demo", "dev@example.com"), Entry(servers, "Сервер Demo", "demo-admin"), Entry(mail, "Рабочая почта", "work@example.com"), Entry(finance, "Банк Demo", "demo-user")]
        });
        Set("session", vault);
        Call("EnterWorkspace");
        var nodes = (Dictionary<string, TreeViewItem>)Get("folderNodes")!;
        FolderInfo Shown(string id) => (FolderInfo)nodes[id].Tag;
        foreach (string id in new[] { top, home, work }) nodes[id].IsExpanded = true;
        int Pending() => (int)window.GetType().GetProperty("PendingCount", All)!.GetValue(window)!;
        var status = Control<TextBlock>("Status");
        var colors = (Dictionary<string, ToggleButton>)Get("folderColorChoices")!;
        var icons = (Dictionary<string, ToggleButton>)Get("folderIconChoices")!;
        var remove = (MenuItem)Get("folderColorOff")!; var above = (MenuItem)Get("folderColorAbove")!;
        var parts = (FrameworkElement[])Get("folderLookParts")!;
        FrameworkElement RowGlyph(string id) => Inside<FrameworkElement>(nodes[id]).First(IsGlyph);

        // From the list of its folder, so the folder stays selected.
        void OpenMail() { var items = Control<ListBox>("ItemList"); items.SelectedItem = items.Items.OfType<VaultItem>().Single(item => item.Title == "Почта Example"); }

        // ----- The menu: the choice is an unsaved edit, the open item stays open -----
        Call("SelectFolder", home);
        OpenMail();
        Lay();
        Assert(colors.Count == 7 && icons.Count == 31 && parts.All(part => part.Visibility == Visibility.Visible || part == above) && above.Visibility == Visibility.Collapsed && !remove.IsEnabled && icons["folder"].IsChecked == true && colors.Values.All(choice => choice.IsChecked == false), "the menu of an ordinary folder: " + string.Join(" ", colors.Count, icons.Count, string.Join(",", parts.Select(part => part.Visibility)), remove.IsEnabled, icons["folder"].IsChecked, Get("folderId"), home));
        var treeBefore = nodes[home];
        Click(colors["orange"]);
        Assert(Pending() == 1 && Shown(home).ShownColor == "orange" && Shown(house).ShownColor == "orange" && status.Text == "Папка «Личное»: оранжевый цвет", "a color was not staged: " + status.Text);
        Assert(ReferenceEquals(treeBefore, nodes[home]) && nodes[home].IsSelected && Get("draft") is VaultItem { Title: "Почта Example" } && Control<DockPanel>("Editor").Visibility == Visibility.Visible, "choosing a color built the tree again or closed the open entry");
        Assert(colors["orange"].IsChecked == true && remove.IsEnabled && VaultSession.Open(file, password) is { } onDisk && onDisk.Folders.All(folder => folder.Color is null), "the menu did not follow, or the file changed before Save");
        Click(colors["orange"]);
        Assert(colors["orange"].IsChecked == true && Pending() == 1, "a second click switched the color off");
        Click(icons["user"]);
        Assert(Pending() == 1 && status.Text == "Папка «Личное»: значок «Личное»" && icons["user"].IsChecked == true && icons["folder"].IsChecked == false, "an icon was not staged: " + status.Text);
        Lay();
        Assert(LookOf(RowGlyph(home)) == "orange/user" && LookOf(RowGlyph(house)) == "orange/folder" && LookOf(Control<FrameworkElement>("ItemFolderIcon")) == "orange/user", "the tree or the editor does not show the look");
        // Taking the edits back leaves nothing to save.
        Click(remove); Assert(status.Text == "Папка «Личное»: без цвета" && Pending() == 1, "Remove color: " + status.Text);
        Click(icons["folder"]); Assert(Pending() == 0 && !Control<Button>("SaveButton").IsEnabled, "a look that came back is still an edit");

        void Look(string id, string? color, string? icon) { Call("SelectFolder", id); if (color is not null) Click(colors[color]); if (icon is not null) Click(icons[icon]); }
        Look(home, "orange", "user"); Look(house, null, "house"); Look(docs, null, "identification-card"); Look(work, "blue", "briefcase"); Look(servers, null, "hard-drives"); Look(mail, "violet", "envelope-simple"); Look(finance, null, "bank");
        Assert(Pending() == 7, "seven folders are not seven edits");
        // A nested folder: the color of the one above, its own, none, and back.
        Call("SelectFolder", servers);
        Assert(above.Visibility == Visibility.Visible && (string)above.Header == "Как у папки «Работа»" && !above.IsEnabled && colors["blue"].IsChecked == true && remove.IsEnabled, "a nested folder with the inherited color");
        CaptureMenu("menu-nested");
        Click(remove); Assert(Shown(servers) is { Color: "none", ShownColor: "none" } && above.IsEnabled && !remove.IsEnabled, "a nested folder cannot be without a color");
        Click(colors["red"]); Assert(Shown(servers).ShownColor == "red" && above.IsEnabled, "a nested folder has no color of its own");
        Click(above); Assert(Shown(servers) is { Color: null, ShownColor: "blue" } && status.Text == "Папка «Серверы»: цвет как у папки «Работа»", "the color of the folder above did not return: " + status.Text);
        // The root has no look.
        Call("SelectFolder", top);
        Assert(parts.All(part => part.Visibility == Visibility.Collapsed), "the root can be colored"); CaptureMenu("menu-root");
        Call("SelectFolder", home); OpenMail(); Lay();
        // The menu stands to the right of "⋯", which keeps its spot; another program theme would only change the brushes.
        var more = Inside<Button>(nodes[home]).First(button => button.Content as string == "⋯");
        Assert(more.Visibility == Visibility.Visible && more.Tag is null, "no menu button in the selected row");
        Call("MarkFolderMenu", more); Assert(more.Tag as string == "Open" && menu.HorizontalOffset == 9, "the button is not marked while the menu is open");
        Capture("wide"); CaptureMenu("menu"); more.Tag = null;
        Assert(((SolidColorBrush)RowGlyph(home).GetType().GetProperty("Fill")!.GetValue(RowGlyph(home))!).Color == Brush("orange"), "the color does not come from the resources");
        foreach (var (word, choice) in icons) Assert(AutomationProperties.GetName(choice).Length > 0 && LookOf(choice.Content) == "orange/" + word, "the icon in the menu: " + word);

        // ----- The list of unsaved edits, saving, the history -----
        Call("OpenChanges"); Lay();
        string changes = string.Join("|", Inside<TextBlock>(Control<Border>("ChangesBox")).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
        Assert(changes.Contains("Цвет|без цвета → Оранжевый") && changes.Contains("Значок|Папка → Личное") && changes.Contains("изменена"), "the list of edits: " + changes);
        Capture("changes"); Call("CloseChanges");
        Await((Task)Call("SaveChanges", new object?[] { null })!);
        Assert(Pending() == 0 && vault.Folders.Single(folder => folder.Id == home) is { Color: "orange", Icon: "user" } && vault.Folders.Single(folder => folder.Id == servers) is { Color: null, Icon: "hard-drives" }, "Save did not write the looks");
        Look(servers, "red", null); Click(icons["star"]);
        Call("OpenChanges"); Lay(); changes = string.Join("|", Inside<TextBlock>(Control<Border>("ChangesBox")).Select(block => new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
        Assert(changes.Contains("как у папки «Работа» → Красный") && changes.Contains("Серверы → Избранное"), "the list of edits of a nested folder: " + changes); Call("CloseChanges");
        Click(above); Click(icons["hard-drives"]); Assert(Pending() == 0, "the edits of a nested folder did not go away");
        string Action(string fields, JournalAction action) => (string)Call("ActionText", new JournalEntry(1, DateTime.UtcNow, JournalTarget.Folder, action, home, "Личное", fields))!;
        Assert(Action("c", JournalAction.Edited) == "изменён цвет папки" && Action("ci", JournalAction.Edited) == "изменены цвет и значок" && Action("i", JournalAction.Moved) == "папка перемещена, изменён значок папки" && Action("", JournalAction.Renamed) == "папка переименована", "the words of the history");
        Call("VaultHistoryClick", window, new RoutedEventArgs()); Capture("history"); Call("CloseHistory");

        // ----- Moving: the look goes along, an inherited color follows the new place -----
        Call("SelectFolder", home);
        Call("MoveFolder", house, work); Assert(Shown(house) is { ShownColor: "blue", ShownIcon: "house", Color: null }, "a moved folder kept the color of the former place");
        Call("MoveFolder", mail, home); Assert(Shown(mail) is { ShownColor: "violet", ShownIcon: "envelope-simple" }, "a moved folder lost its own color");
        Call("RenameFolder", mail, "Письма"); Assert(Shown(mail) is { ShownColor: "violet", ShownIcon: "envelope-simple", DisplayName: "Письма" }, "a renamed folder lost its look");
        // The row that is dragged and dropped on is found by its folder.
        Lay(); var header = Inside<Border>(nodes[docs]).First(border => border.AllowDrop); Assert(header.Tag is FolderInfo { Id: var tagged } && tagged == docs, "the row lost its folder for dragging");
        Look(docs, "green", null); Lay(); Assert(Inside<Border>(nodes[docs]).First(border => border.AllowDrop).Tag is FolderInfo { Color: "green" }, "dragging sees the former look"); Click(above);
        Call("MoveFolder", house, home); Call("MoveFolder", mail, work); Call("RenameFolder", mail, "Почта"); Assert(Pending() == 0, "folders moved back are still edits: " + Pending());

        // ----- Search -----
        Call("SelectFolder", home); OpenMail();
        Control<TextBox>("Search").Text = "demo"; Lay();
        var list = Control<ListBox>("ItemList");
        var second = Inside<FrameworkElement>(list).Where(element => IsGlyph(element) && element.IsArrangeValid && element.Visibility == Visibility.Visible && element.ActualWidth > 0).Select(LookOf).ToArray();
        Assert(second.Contains("orange/user") && second.Contains("orange/house") && second.Contains("none/bank") && second.Contains("blue/hard-drives"), "the found items do not show their folders: " + string.Join(" ", second));
        Capture("search");
        Control<TextBox>("Search").Clear(); Lay();

        // ----- An unknown word is an ordinary folder and stays; the one switch turns everything off -----
        vault.SaveChanges(new() { Folders = [new(finance, new("Финансы", top, "turquoise", "rocket"))] });
        Call("SelectFolder", finance); Call("RefreshLists"); Lay();
        Assert(LookOf(RowGlyph(finance)) == "none/folder" && Shown(finance).Color == "turquoise", "an unknown look is not shown as an ordinary folder");
        Call("RenameFolder", finance, "Деньги"); Await((Task)Call("SaveChanges", new object?[] { null })!);
        Assert(vault.Folders.Single(folder => folder.Id == finance) is { DisplayName: "Деньги", Color: "turquoise", Icon: "rocket" }, "renaming in the window lost an unknown look");
        vault.HasFolderLooks = false; Call("RefreshLists"); Lay(); Call("SelectFolder", home);
        Assert(parts.All(part => part.Visibility == Visibility.Collapsed) && LookOf(RowGlyph(home)) == "none/folder", "switched off, looks are still offered or shown");
        Click(colors["red"]); Assert(Pending() == 0, "switched off, a color is an edit");
        vault.HasFolderLooks = true; Call("RefreshLists"); Look(finance, null, "folder"); Look(finance, null, "bank");

        // ----- All languages, the narrow window -----
        Call("SelectFolder", servers);
        int languages = ((Array)window.GetType().GetField("Languages", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Length;
        var seen = new HashSet<string>();
        for (int index = 0; index < languages; index++)
        {
            Call("SetLanguage", index);
            var size = LayMenu();
            string words = string.Join("|", icons.Values.Concat(colors.Values).Select(AutomationProperties.GetName).Concat(Logical<TextBlock>(menu).Select(block => block.Text)).Append((string)remove.Header).Append(((string)above.Header).Replace("Работа", "")));
            Assert(seen.Add(words) && (index == 0 || !words.Any(letter => letter is >= 'А' and <= 'я')), "words of the menu in language " + index + ": " + words);
            Assert(icons.Values.Select(AutomationProperties.GetName).Distinct().Count() == 31 && colors.Values.Select(AutomationProperties.GetName).Distinct().Count() == 7, "two choices with one name in language " + index);
            Assert(size.Width < 340 && icons["paw-print"].TranslatePoint(new Point(30, 0), menu).X <= size.Width && colors["gray"].TranslatePoint(new Point(30, 0), menu).X <= size.Width, "the menu does not fit in language " + index + ": " + size);
            CaptureMenu("menu-language-" + index);
            Click(colors["pink"]); Assert(index == 0 || !status.Text.Replace("Серверы", "").Any(letter => letter is >= 'А' and <= 'я'), "the status line: " + status.Text); Click(above); Click(icons["star"]); Click(icons["hard-drives"]);
        }
        Call("SetLanguage", 0);
        Call("SetCompact", true); Call("BackToListClick", window, new RoutedEventArgs()); Lay(444);
        var picker = Control<ComboBox>("CompactFolderPicker");
        Assert(Inside<FrameworkElement>(picker).Any(element => IsGlyph(element) && LookOf(element) == "blue/hard-drives"), "the chosen folder of the narrow window has no icon");
        Capture("narrow", 444);
        // The opened list of the folders is a window of its own; its rows are drawn here as it draws them.
        var rows = new StackPanel { Background = Brushes.White, Width = 412 };
        foreach (FolderInfo folder in picker.Items) rows.Children.Add(new ContentPresenter { Content = folder, ContentTemplate = picker.ItemTemplate, Margin = new Thickness(10, 6, 10, 6) });
        rows.Resources.MergedDictionaries.Add(window.Resources);
        rows.Measure(new Size(412, double.PositiveInfinity)); rows.Arrange(new Rect(rows.DesiredSize)); rows.UpdateLayout(); Write(rows, "narrow-list", 412, rows.ActualHeight);
        var narrow = Inside<FrameworkElement>(rows).Where(IsGlyph).Select(LookOf).ToArray();
        Assert(narrow[0] == "none/codes" && narrow[1] == "none/folder" && narrow.Contains("orange/house") && narrow.Contains("violet/envelope-simple"), "the list of folders of the narrow window: " + string.Join(" ", narrow));
        Call("SetCompact", false); Lay();

        ((System.Collections.IDictionary)Get("pendingFolders")!).Clear();
        Await((Task)Call("LockVault")!);
        Set("layout", keptLayout); Set("layoutPath", keptPath); Set("welcomePath", keptWelcome);
        Call("UpdateWelcome");
        Console.WriteLine("Folder looks: passed.");
    }
}
