using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;

/// <summary>Ctrl+F, names of attachments, the search field above an open item in the compact window, buttons without "…".</summary>
internal static class SearchTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        Words(ui);
        Files(ui);
        Strip(ui);
        Key(ui);
        Large(ui);
        ((SolidColorBrush)ui.Get("oldHeaderBrush")!).BeginAnimation(SolidColorBrush.ColorProperty, null); // Without a screen the flash of the header never ends by itself.
        ui.Layout = kept;
        ui.Call("UpdateWelcome");
    }

    /// <summary>A button says what it does without "…". Only work that is going on has it.</summary>
    private static void Words(Ui ui)
    {
        var labels = (string[][])ui.Window.GetType().GetField("Labels", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        string dots = string.Join(", ", labels.Where(row => row[0].EndsWith('…') && !row[0].EndsWith("otpauth://totp/…")).Select(row => row[0]));
        ui.Assert(dots == "Открытие и проверка целостности…, Создание зашифрованного хранилища…, Шифрование и безопасное сохранение…, Сохранение…, Открываю…, Сохраняю и шифрую…, Читаю файлы…, Ищу QR-код…, Считаем, что занимает место…", "Texts with «…»: " + dots);
        ui.Assert(labels.All(row => row.Length == 10 && row.All(text => !text.Contains("@@"))), "A mark of the catalog would be shown");
        ui.Call("SetLanguage", 1);
        ui.Assert((string)ui.Call("T", "Удалить@@история")! == "Delete" && (string)ui.Call("T", "Удалить")! == "Remove", "Two senses of one word");
        ui.Call("SetLanguage", 0);
        ui.Assert((string)ui.Call("T", "Удалить@@история")! == "Удалить", "The Russian word has a mark");
    }

    private static VaultAttachment Pack(string name, int size = 100) => new(name, AttachmentContent.FromBytes(new byte[size]));
    private static object[] Rows(Ui ui) => ui.Control<ListBox>("ItemList").Items.Cast<object>().ToArray();
    private static string Titles(Ui ui) => string.Join(" / ", Rows(ui).Select(row => row is VaultItem item ? item.Title : row.GetType().Name == "ListHeader" ? "[" + row.GetType().GetProperty("Text")!.GetValue(row) + "]"
        : ((VaultItem)row.GetType().GetProperty("Item")!.GetValue(row)!).Title + " v." + ((FormerFind)row.GetType().GetProperty("Found")!.GetValue(row)!).Number));
    private static void Step(Ui ui, int step = 1) { ui.Call("StepMatch", step); ui.Settle(); }

    private static void Files(Ui ui)
    {
        var vault = ui.Create("search-files.kdbx");
        string home = vault.Folders.Single(folder => folder.DisplayName == "Личное").Id;
        var scan = new VaultItem(Ui.NewId(), home, ItemKind.Login, "Паспорт", "demo") { Text = string.Join("\n", Enumerable.Repeat("строка", 40)), Attachments = [Pack("photo.png"), Pack("Договор аренды 2026.pdf"), Pack("Договор (2).pdf")] };
        var both = new VaultItem(Ui.NewId(), home, ItemKind.Text, "Дом.txt", Text: "Договор лежит в шкафу") { Attachments = [Pack("Договор дома.pdf")] };
        var old = new VaultItem(Ui.NewId(), home, ItemKind.Login, "Работа Example", "worker") { Attachments = [Pack("Договор старый.pdf", 3_000_000), Pack("dogovor.txt")] };
        vault.SaveChanges(new() { Items = [scan, both, old] }); vault.SaveItem(old with { Attachments = [Pack("other.zip")] });
        ui.Open(vault); ui.Shot("files-start");
        var search = ui.Control<TextBox>("Search"); var list = ui.Control<ListBox>("ItemList"); var count = ui.Control<TextBlock>("SearchCount");
        search.Text = "договор"; ui.Shot("files-found");
        ui.Assert(Titles(ui) == "[Найдено · 2] / Дом.txt / Паспорт / [В старых версиях · 1] / Работа Example v.2", "Found by the names of attachments: " + Titles(ui));
        string drawn = Ui.Drawn(list);
        ui.Assert(drawn.Contains("Паспорт|Личное|Договор (2).pdf, Договор аренды 2026.pdf") && drawn.Contains("Договор старый.pdf") && !drawn.Contains("Договор дома.pdf"), "The lines with the names: " + drawn);
        ui.Assert(count.Text == "– / 2", "The counter: " + count.Text);

        // A match only in the names is one stop: the attachments come into sight, the names are marked.
        Step(ui); Step(ui); ui.Settle(); ui.Shot("files-open"); var scroll = ui.Control<ScrollViewer>("EditorScroll");
        ui.Assert(count.Text == "2 / 2" && ui.Draft!.Title == "Паспорт" && scroll.VerticalOffset > 200, $"Enter does not show the attachments: {count.Text} {scroll.VerticalOffset}");
        var marks = ui.Control<ItemsControl>("AttachmentList").ItemsSource.Cast<object>().Select(row => row.GetType().GetProperty("Query")!.GetValue(row)).Distinct().ToArray();
        ui.Assert(marks is [TextQuery { Text: "договор" }], "The names are not marked");
        Step(ui); ui.Assert(count.Text == "1 / 2" && ui.Draft!.Title == "Дом.txt", "After the last one: " + count.Text);

        // The former version: the names, also of the file that was too large to stay; nothing promises to give it back.
        list.SelectedItem = Rows(ui).Last(); ui.Shot("files-old");
        string words = Ui.Words(ui.Control<ScrollViewer>("OldScroll")); ui.Assert(words.Contains("Сейчас вложения: other.zip") && words.Contains("Договор старый.pdf, 2,9 МБ, в истории не хранится"), "The former version: " + words);

        // The other rules of the search work for the names too; the contents and the passwords are not searched.
        ui.Layout = ui.Layout with { SearchBothAlphabets = true, SearchOtherLayout = true };
        foreach (string query in new[] { "dogovor arendy", "ljujdjh fhtyls" }) { search.Text = ""; search.Text = query; ui.Settle(); ui.Assert(Titles(ui).Contains("Паспорт"), $"«{query}»: {Titles(ui)}"); }
        search.Text = "photo.png"; ui.Assert(Titles(ui).StartsWith("[Найдено · 1] / Паспорт"), "The name of a picture: " + Titles(ui)); search.Text = "";
        ui.Assert(Titles(ui) == "Дом.txt / Паспорт / Работа Example" && !Ui.Drawn(list).Contains(".pdf"), "The plain list has names of files: " + Ui.Drawn(list));
        ui.Close();
    }

    private static void Strip(Ui ui)
    {
        var vault = ui.Create("search-strip.kdbx"); string home = vault.Folders[1].Id;
        var net = new VaultItem(Ui.NewId(), home, ItemKind.Text, "Домашняя сеть.txt", Text: "Sample one\nstrокa\nSample two"); var mail = new VaultItem(Ui.NewId(), home, ItemKind.Login, "Почта Example", "sample@example.com", "Fictional-1", "https://example.com");
        var bank = new VaultItem(Ui.NewId(), home, ItemKind.Login, "Банк Demo", "sample-bank"); vault.SaveChanges(new() { Items = [net, mail, bank] }); vault.SaveItem(bank with { Login = "other" });
        ui.Open(vault); ui.Shot("strip-wide");
        var search = ui.Control<TextBox>("Search"); var pane = ui.Control<Border>("ListPane"); var editor = ui.Control<Grid>("EditorPane"); var list = ui.Control<ListBox>("ItemList"); var count = ui.Control<TextBlock>("SearchCount");
        void Visible(bool strip, bool item, string when)
        {
            ui.Settle(); ui.View.UpdateLayout();
            ui.Assert((pane.Visibility == Visibility.Visible) == (strip || !item) && (editor.Visibility == Visibility.Visible) == item && (list.Visibility == Visibility.Visible) == !strip, $"{when}: the field {pane.Visibility}, the item {editor.Visibility}, the list {list.Visibility}");
            if (strip) ui.Assert(pane.ActualHeight is > 30 and < 62 && pane.ActualWidth == editor.ActualWidth && editor.TranslatePoint(new Point(), pane).Y >= pane.ActualHeight - 0.5, $"{when}: the field has the place {pane.ActualWidth}×{pane.ActualHeight}");
        }
        object? Handled() => ui.Call("FocusSearch");

        // The wide window stays as it was.
        ui.Call("ShowItem", mail.Id); ui.Settle(); ui.Assert(Handled() is true && pane.Visibility == Visibility.Visible && list.Visibility == Visibility.Visible, "Ctrl+F in the wide window");
        ui.Call("SetCompact", true);
        ui.Shot("strip-item"); Visible(false, true, "An item without a search");

        // Ctrl+F over an open item: an empty field, which goes away with Esc; nothing typed is lost.
        ui.Control<TextBox>("TextField").Text = "несохранённая правка";
        ui.Assert(Handled() is true, "Ctrl+F"); ui.Shot("strip-asked"); Visible(true, true, "Ctrl+F over an item");
        ui.Assert(ui.Call("LeaveSearchStrip") is true, "Esc"); Visible(false, true, "Esc in the empty field"); ui.Assert(ui.Control<TextBox>("TextField").Text == "несохранённая правка" && ui.Draft!.Text == "несохранённая правка", "The unsaved edit");

        // Typed there: the item stays, whatever is found; Enter goes on from the field.
        Handled(); search.Text = "sample"; Visible(true, true, "A typed query"); ui.Assert(ui.Draft!.Title == "Почта Example" && count.Text == "3 / 3", "The counter over the open item: " + count.Text);
        ui.Shot("strip-query", 420, 520);
        Step(ui); ui.Assert(count.Text == "1 / 3" && ui.Draft!.Title == "Домашняя сеть.txt", "Enter: " + count.Text); Visible(true, true, "After Enter"); Step(ui); ui.Assert(count.Text == "2 / 3", "The next match in the text: " + count.Text); Step(ui, -1); Step(ui, -1); ui.Assert(count.Text == "3 / 3" && ui.Draft!.Title == "Почта Example" && ui.Draft.Text == "несохранённая правка", "Back: " + count.Text);
        search.Text = "Sample two"; ui.Settle(); ui.Assert(ui.Draft!.Title == "Почта Example" && count.Text == "– / 1", "A query without the open item: " + ui.Draft!.Title + " " + count.Text); ui.Shot("strip-other", 420, 520); Step(ui); ui.Assert(ui.Draft!.Title == "Домашняя сеть.txt" && count.Text == "1 / 1", "Enter after another query");
        for (int language = 0; language < 10; language++) { ui.Call("SetLanguage", language); ui.Shot("strip-language-" + language, 420, 520); Visible(true, true, "The language " + language); var close = ui.Control<Button>("ClearSearchButton"); ui.Assert(close.TranslatePoint(new Point(close.ActualWidth, 0), ui.View).X <= 420 && ui.Control<Button>("NextMatchButton").IsVisible == close.IsVisible, "The buttons are outside: " + language); }
        ui.Call("SetLanguage", 0);

        // "←" gives the list back with the same query, a row opens the item under the field again, "×" leaves only the item.
        ui.Call("BackToListClick", null, new RoutedEventArgs()); Visible(false, false, "Back to the list"); ui.Assert(search.Text == "Sample two" && ui.Control<ComboBox>("CompactFolderPicker").Visibility == Visibility.Visible && ui.Control<WrapPanel>("SearchKeys").Visibility == Visibility.Visible, "The list after «←»"); ui.Shot("strip-list", 420, 520);
        search.Text = "sample"; ui.Settle(); list.SelectedItem = Rows(ui).OfType<VaultItem>().Last(); Visible(true, true, "A row was clicked");
        ui.Click(ui.Control<Button>("ClearSearchButton")); Visible(false, true, "«×»"); ui.Assert(search.Text == "" && ui.Draft!.Title == "Почта Example", "The item after «×»");

        // A former version in the narrow window: when the query is changed to one it has not, the present entry comes back.
        ui.Call("BackToListClick", null, new RoutedEventArgs()); search.Text = "sample-bank"; ui.Settle(); list.SelectedItem = Rows(ui).Last(); ui.Shot("strip-old", 420, 520); Visible(true, true, "A former version");
        ui.Assert(ui.Control<ScrollViewer>("OldScroll").Visibility == Visibility.Visible, "The former version is not open"); search.Text = "example.com"; ui.Settle(); ui.Assert(ui.Control<ScrollViewer>("OldScroll").Visibility == Visibility.Collapsed && ui.Draft!.Title == "Банк Demo" && count.Text == "– / 1", "The former version after another query: " + count.Text);
        ui.Call("SetCompact", false); ui.Shot("strip-wide-again"); ui.Assert(list.Visibility == Visibility.Visible && editor.Visibility == Visibility.Visible && Grid.GetRow(editor) == 0 && pane.ActualHeight == editor.ActualHeight && ui.Control<ComboBox>("CompactFolderPicker").Visibility == Visibility.Collapsed, "The wide window after the narrow one"); search.Clear();

        // Ctrl+F elsewhere: the history of the vault and the codes have fields of their own; questions keep it off; Ctrl+K does nothing.
        ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Settle(); ui.Assert(Handled() is true && ui.Control<FrameworkElement>("HistoryPage").Visibility == Visibility.Visible, "Ctrl+F closed the history of the vault");
        ui.Call("CloseHistory"); ui.Call("OpenItemHistory", ui.Session, bank.Id, null); Handled(); ui.Assert(ui.Control<FrameworkElement>("HistoryPage").Visibility == Visibility.Collapsed, "Ctrl+F in the history of an entry");
        ui.Call("SettingsClick", ui.Window, new RoutedEventArgs()); ui.Assert(Handled() is false, "Ctrl+F over the settings"); ui.Shot("apply-off"); var apply = ui.Control<Button>("SettingsApply");
        ui.Assert(!apply.IsEnabled && (ThemeAudit.On || Surface(apply) == Color.FromRgb(0x2F, 0x70, 0x59)), "Nothing to apply, but the button is " + Surface(apply));
        ((System.Windows.Controls.Primitives.ButtonBase)Ui.Inside<FrameworkElement>(ui.Control<StackPanel>("SettingsRows")).Single(element => element.Tag as string == "alphabets")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); ui.Shot("apply-on");
        ui.Assert(apply.IsEnabled && Surface(apply) == Color.FromRgb(0xFF, 0xD2, 0x4A), "Something to apply, but the button is " + Surface(apply));
        ui.Click(ui.Control<Button>("SettingsCancel"));
        ui.Assert((string)search.ToolTip == "Поиск по названию, логину, сайту, тексту и именам вложений (Ctrl+F)", "The hint of the field: " + search.ToolTip);
        ui.Close(); ui.Assert(Handled() is false, "Ctrl+F on the start screen");

        static Color Surface(Button button) => ((SolidColorBrush)((Border)button.Template.FindName("Surface", button)).Background).Color;
    }

    /// <summary>"Ctrl+F" in the three search fields: only while they are empty and without the caret, never on the hint, and the field keeps its size.</summary>
    private static void Key(Ui ui)
    {
        var vault = ui.Create("search-key.kdbx"); string code = Ui.NewId();
        vault.SaveChanges(new() { Items = [new(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, "Почта Example", "demo@example.com", "Demo-pass")], Codes = [new(code, new(code, "Банк Demo", "demo", OtpKey.Parse("BANKDEMOBANKDEMO")))] });
        ui.Open(vault); var focused = (DependencyPropertyKey)typeof(UIElement).GetField("IsKeyboardFocusedPropertyKey", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!; int hidden = 0, seen = 0;
        void Look(string name, string where, bool picture)
        {
            double width = where.Contains("narrow") ? 404 : 1164; void Lay() { for (int n = 0; n < 2; n++) { ui.Settle(); ui.View.Measure(new Size(width, 721)); ui.View.Arrange(new Rect(0, 0, width, 721)); ui.View.UpdateLayout(); } }
            var field = ui.Control<TextBox>(name); Lay(); var line = (FrameworkElement)field.Template.FindName("Empty", field); var hint = (TextBlock)field.Template.FindName("Hint", field); var key = (Border)field.Template.FindName("Key", field); var size = field.RenderSize; string at = $"{name}, {where}";
            Rect Place(FrameworkElement part) => part.TransformToAncestor(field).TransformBounds(new Rect(part.RenderSize));
            bool fits = key.Opacity == 1; if (fits) seen++; else hidden++;
            ui.Assert(line.Visibility == Visibility.Visible && key.Visibility == Visibility.Visible && ((TextBlock)key.Child).Text == "Ctrl+F" && hint.Text == (string)field.Tag && hint.Text.Length > 0 && !line.IsHitTestVisible, at + ": an empty field");
            var free = new TextBlock { Text = hint.Text, FontFamily = hint.FontFamily, FontSize = hint.FontSize }; free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            ui.Assert(!fits || Place(hint).Right + 7.9 <= Place(key).Left && Place(key).Right <= size.Width - 5 && hint.ActualWidth >= free.DesiredSize.Width - .1, $"{at}: the key {Place(key)} is on the hint {Place(hint)}"); ui.Assert(fits || free.DesiredSize.Width + 8 + key.ActualWidth > line.ActualWidth, at + ": the key is gone although there is room");
            ui.Assert(System.Windows.Automation.AutomationProperties.GetAcceleratorKey(field) == "Ctrl+F" && !System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(key.Child).IsControlElement(), at + ": for a screen reader");
            if (picture) ui.Shot($"key-{name}-{where}-1-empty", width, 721);
            field.SetValue(focused, true); Lay(); ui.Assert(line.Visibility == Visibility.Visible && key.Visibility == Visibility.Hidden && field.RenderSize == size, at + ": with the caret"); if (picture) ui.Shot($"key-{name}-{where}-2-caret", width, 721);
            field.Text = "demo"; Lay(); ui.Assert(line.Visibility == Visibility.Collapsed && field.ActualHeight == size.Height, at + ": with a text"); if (picture) ui.Shot($"key-{name}-{where}-3-text", width, 721);
            field.ClearValue(focused); field.Text = ""; Lay(); ui.Assert(key.Visibility == Visibility.Visible && field.RenderSize == size, at + ": empty again");
        }
        foreach (bool narrow in new[] { false, true })
        {
            ui.Call("SetCompact", narrow);
            for (int language = 0; language < 10; language++)
                foreach (string theme in language == 0 ? new[] { "green", "nord" } : ["green"])
                {
                    ThemeAudit.Apply(theme); System.Windows.Documents.TextElement.SetForeground(ui.View, new SolidColorBrush(ThemeAudit.ColorOf(theme, "Text"))); ui.Call("SetLanguage", language); string where = $"{(narrow ? "narrow" : "wide")}-{theme}-{language}"; bool picture = language is 0 or 5;
                    Look("Search", where, picture); ui.Call("OpenOtpSection"); Look("OtpSearch", where, picture); ui.Call("SelectFolder", ""); ui.Call("VaultHistoryClick", ui.Window, new RoutedEventArgs()); Look("HistorySearch", where, picture); ui.Call("CloseHistory");
                }
        }
        ui.Assert(seen > 40 && hidden > 0, $"the key is seen {seen} times and hidden {hidden} times"); ThemeAudit.Apply(null); ui.View.ClearValue(System.Windows.Documents.TextElement.ForegroundProperty); ui.Call("SetLanguage", 0); ui.Call("SetCompact", false); ui.Close();
        Console.WriteLine($"PASS WPF: Ctrl+F in the empty search fields (seen {seen} times, no room {hidden} times)");
    }

    /// <summary>Three thousand entries with attachments: a letter must not be felt.</summary>
    private static void Large(Ui ui)
    {
        var vault = ui.Create("search-large.kdbx"); string home = vault.Folders[1].Id;
        var items = Enumerable.Range(0, 3000).Select(n => new VaultItem(Ui.NewId(), home, ItemKind.Login, "Запись " + n, "user" + n, "Fictional", "https://example.com/" + n, "заметка") { Attachments = [Pack($"документ {n}.pdf", 10), Pack($"скан {n}.png", 10)] }).ToArray();
        vault.SaveChanges(new() { Items = items }); vault.SaveChanges(new() { Items = items.Select(item => item with { Attachments = [Pack("новый.zip", 10)] }).ToArray() });
        ui.Open(vault); ui.Shot("files-large"); Ui.WaitsForSearch = false; var times = new List<string>(); var search = ui.Control<TextBox>("Search");
        foreach (string query in new[] { "д", "до", "док", "документ 29", "скан 2999", "нет такого" })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew(); search.Text = query; ui.View.UpdateLayout(); long typed = watch.ElapsedMilliseconds; ui.Await((Task)ui.Get("formerTask")!); times.Add($"«{query}» {typed} ms, all {watch.ElapsedMilliseconds} ms");
        }
        Console.WriteLine("Names of 6000 attachments: " + string.Join("; ", times)); Ui.WaitsForSearch = true; ui.Close();
    }
}
