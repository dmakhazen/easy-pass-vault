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

/// <summary>The basket in the window: deleting, returning, deleting for good, the setting and its questions, the narrow window and all languages. Everything in the vault is made up.</summary>
internal static class BasketTests
{
    private const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    public static void Run(Window window, FrameworkElement view, string root)
    {
        object? Get(string name) => window.GetType().GetField(name, All)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, All)!.SetValue(window, value);
        object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, All)!.Invoke(window, args);
        T Control<T>(string name) => (T)window.FindName(name);
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Basket: " + message); }
        void Click(UIElement button) { if (!button.IsEnabled) throw new Exception("Basket: a button that is off was pressed"); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button)); }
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
        void Lay(int width = 1164)
        {
            for (int pass = 0; pass < 2; pass++) { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); view.Measure(new Size(width, 721)); view.Arrange(new Rect(0, 0, width, 721)); view.UpdateLayout(); }
        }
        void Capture(string name, int width = 1164)
        {
            Lay(width); FontFit.Look(view, "basket " + name, () => Lay(width));
            var bitmap = new RenderTargetBitmap(width, 721, 96, 96, PixelFormats.Pbgra32); bitmap.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(root, "basket-" + name + ".png")); encoder.Save(file);
        }
        // Only what is on the screen: a window that was never shown has no IsVisible.
        bool Seen(DependencyObject? element) { for (; element is not null && element != view; element = VisualTreeHelper.GetParent(element)) if (element is UIElement { Visibility: not Visibility.Visible }) return false; return true; }
        string Words(DependencyObject part) => string.Join("|", Inside<TextBlock>(part).Where(Seen).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
        bool Shown(string name) => Seen(Control<FrameworkElement>(name));

        var keptLayout = Get("layout"); var keptPath = Get("layoutPath"); var keptWelcome = Get("welcomePath"); var keptQuestion = Get("askYesNo");
        string settings = Path.Combine(root, "basket-settings.json");
        Set("layoutPath", settings);
        Set("layout", new WindowLayout { KeepPastFiles = false, VersionInFileName = false });
        var questions = new List<string>(); bool answer = true;
        Set("askYesNo", (Func<string, string, bool>)((text, _) => { questions.Add(text); return answer; }));
        const string password = "Fictional-basket-482!";
        var vault = TestVault.Create(Path.Combine(root, "demo-basket.kdbx"), password);
        string top = vault.Folders[0].Id, home = vault.Folders[1].Id, work = vault.Folders[2].Id, notes = vault.Folders[3].Id, finance = new('5', 32);
        int next = 0x100;
        VaultItem Entry(string folder, string title, string login) => new((++next).ToString("X32"), folder, ItemKind.Login, title, login, "made-up-1", "https://example.com");
        vault.SaveChanges(new()
        {
            Folders = [new(home, new("Личное", top, "orange", "user")), new(work, new("Работа", top, "blue", "briefcase")), new(finance, new("Финансы", top, null, "bank"))],
            Items = [new((++next).ToString("X32"), notes, ItemKind.Text, "Домашняя сеть.txt", Text: "# Домашняя сеть\nРоутер: demo-router"), Entry(home, "Магазин Demo", "demo-user"), Entry(home, "Почта Example", "demo@example.com"), Entry(work, "Репозиторий Demo", "dev@example.com"),
                Entry(work, "Старый хостинг", "demo-host"), Entry(finance, "Банк Demo", "demo-user") with { Expires = DateOnly.FromDateTime(DateTime.Today.AddDays(-3)) }]
        });
        string Id(string title) => vault.Items.Concat(vault.Basket.Select(item => item.Item)).First(item => item.Title == title).Id;
        string hosting = Id("Старый хостинг"), bank = Id("Банк Demo"), mail = Id("Почта Example"), shop = Id("Магазин Demo"), net = Id("Домашняя сеть.txt"), repo = Id("Репозиторий Demo");
        vault.SaveChanges(new() { Items = [vault.GetItem(hosting) with { Password = "made-up-2" }] });
        vault.SaveChanges(new() { DeletedItems = [hosting] }, new SaveOptions { Basket = new(30) });
        Set("session", vault); Call("EnterWorkspace");
        var list = Control<ListBox>("ItemList"); var status = Control<TextBlock>("Status");
        int Pending() => (int)window.GetType().GetProperty("PendingCount", All)!.GetValue(window)!;
        string[] Rows() => list.Items.OfType<VaultItem>().Select(item => item.Title).ToArray();
        string Folder() => (string)Get("folderId")!;
        void Open(string id) { list.SelectedItem = list.Items.OfType<VaultItem>().Single(item => item.Id == id); }
        void Delete(string id) { Call("SelectFolder", ""); Open(id); Call("DeleteItemClick", window, new RoutedEventArgs()); }
        // The program takes whole seconds for the time of a save. A second save within the same second looks to it like a clock that was
        // set back, and then nothing is deleted by time. Nobody saves so quickly, but the test does.
        void Save() { while (Get("session") is VaultSession { LastSavedAt: { } saved } && DateTime.UtcNow < saved.UtcDateTime.AddSeconds(1)) Thread.Sleep(20); Await((Task)Call("SaveChanges", new object?[] { null })!); Assert(Pending() == 0, "not saved"); }
        string Count(string name) => Control<TextBlock>(name).Text;
        ((Dictionary<string, TreeViewItem>)Get("folderNodes")!)[top].IsExpanded = true;

        // ----- Deleting: no question, the strip, nothing in the file yet -----
        Lay();
        Assert(Shown("BasketButton") && Count("BasketCount") == "1" && Count("AllFoldersCount") == "5" && !Rows().Contains("Старый хостинг") && !Shown("FreshDeleted"), "the vault opened with one deleted entry");
        Delete(bank);
        Assert(questions.Count == 0 && Pending() == 1 && status.Text == "Удалено: «Банк Demo». Файл хранилища изменится после «Сохранить»" && Get("draft") is null, "deleting asks or tells something else: " + status.Text);
        Capture("deleted");
        Assert(Count("BasketCount") == "2" && Count("AllFoldersCount") == "4" && Shown("FreshDeleted") && Words(Control<Border>("FreshDeleted")).Contains("Удалено: Банк Demo") && vault.Items.Any(item => item.Id == bank), "the strip, the counters, or the file changed too early");
        Control<TextBox>("Search").Text = "demo"; Lay();
        Assert(!Rows().Contains("Банк Demo") && !Rows().Contains("Старый хостинг") && Rows().Length == 4 && Shown("FreshDeleted") && Shown("ListButtons"), "the search finds deleted entries: " + string.Join(", ", Rows()));
        Control<TextBox>("Search").Text = "hosting"; Lay(); Assert(Rows().Length == 0 && list.Items.Count == 0, "the search finds the former version of a deleted entry"); Control<TextBox>("Search").Clear();
        Click(Inside<Button>(Control<StackPanel>("FreshRows")).Single());
        Assert(Pending() == 0 && Folder() == finance && Get("draft") is VaultItem { Title: "Банк Demo" } && status.Text == "«Банк Demo» снова в папке «Финансы»" && Shown("Editor"), "the strip did not take the deletion back: " + status.Text);

        // ----- The basket -----
        Delete(bank); Call("SelectFolder", "basket"); Lay();
        Assert(Rows().Order().SequenceEqual(["Банк Demo", "Старый хостинг"]) && Words(list).Contains("Удалится через 30 дней") && !Words(list).Contains("назад") && Shown("BasketClear") && !Shown("ListButtons") && !Shown("FreshDeleted"), "the list of the basket: " + Words(list));
        Open(hosting); Capture("open");
        Assert(Shown("OldScroll") && !Shown("Editor") && Shown("BasketActions") && !Shown("OldNote") && Words(Control<WrapPanel>("BasketActions")).Contains("Вернуть в «Работа»") && Control<Button>("BasketPurge").Content as string == "Удалить сейчас", "a deleted entry is not shown to look at");
        Assert(Inside<Border>(Control<StackPanel>("OldEntry")).All(border => border.BorderThickness.Left < 2), "a field of a deleted entry is marked as found");
        Assert(!Words(Control<ScrollViewer>("OldScroll")).Contains("made-up") && Control<Button>("OldHistory").IsEnabled && Count("OldHistoryLabel").Contains("История · 1") && !Control<Button>("GeneratePasswordButton").IsEnabled, "the password is open, or the history is not");
        Call("HistoryClick", window, new RoutedEventArgs()); Lay();
        Assert(!Words(Control<DockPanel>("HistoryPage")).Contains("Восстановить") && Words(Control<DockPanel>("HistoryPage")).Contains("Сравнить с текущей") && !Words(Control<DockPanel>("HistoryPage")).Contains("переключится"), "the history of a deleted entry offers to restore"); Capture("history"); Call("CloseHistory");
        Assert(Pending() == 1 && !((System.Collections.IDictionary)Get("pendingItems")!).Contains(hosting), "looking at the basket made an edit");
        Click(Control<Button>("BasketReturn"));
        Assert(Folder() == work && Rows().Contains("Старый хостинг") && Shown("Editor") && Get("draft") is VaultItem { Password: "made-up-2" } && Pending() == 2 && Control<StackPanel>("OldEntry").Children.Count == 0, "Return from the basket");
        // The returned entry is edited: it is still one change. Deleted again before the save it is where it was.
        Control<TextBox>("LoginField").Text = "new-login"; Assert(Pending() == 2, "a returned and edited entry counts twice");
        Call("OpenChanges"); Lay(); string changes = Words(Control<Border>("ChangesBox")); Call("CloseChanges"); Assert(changes.Contains("удалена") && changes.Contains("new-login"), "the list of edits: " + changes);
        Call("DeleteItemClick", window, new RoutedEventArgs()); Assert(Pending() == 1 && (int)Call("BasketNow", vault)!.GetType().GetProperty("Count")!.GetValue(Call("BasketNow", vault))! == 2, "a returned entry deleted again");
        Call("SelectFolder", "basket"); Open(hosting); Click(Control<Button>("BasketReturn")); Call("OpenChanges"); Lay(); changes = Words(Control<Border>("ChangesBox")); Capture("changes"); Call("CloseChanges");
        Assert(changes.Contains("Корзина → Работа"), "the list of edits does not tell about the return: " + changes);
        Save();
        Assert(vault.Items.Any(item => item.Id == hosting && item.FolderId == work) && vault.GetHistory(hosting).Count == 2 && vault.Basket.Single().Item.Id == bank, "the file after returning one and deleting another");
        Lay(); Assert(!Shown("FreshDeleted") && Count("BasketCount") == "1", "the strip stays after the save");

        // ----- For good, with a question -----
        Call("SelectFolder", "basket"); Open(bank); Click(Control<Button>("BasketPurge")); Capture("ask-purge");
        Assert(Shown("AskLayer") && Count("AskTitle") == "Удалить «Банк Demo» сейчас?" && Count("AskText") == "После «Сохранить» вернуть эту запись и прежние версии будет нельзя." && Control<Button>("AskNo").Content as string == "Оставить" && Control<Button>("AskYes").Content as string == "Удалить сейчас", "the question about one");
        Click(Control<Button>("AskNo")); Assert(!Shown("AskLayer") && Pending() == 0, "the safe answer did something");
        Click(Control<Button>("BasketPurge")); Click(Control<Button>("AskYes"));
        Assert(Pending() == 1 && status.Text == "Удалено из корзины: «Банк Demo». Файл хранилища изменится после «Сохранить»" && vault.Basket.Count == 1, "Delete now: " + status.Text);
        Call("OpenChanges"); Lay(); changes = Words(Control<Border>("ChangesBox")); Call("CloseChanges"); Assert(changes.Contains("удалена навсегда") && changes.Contains("Была в папке «Корзина»"), "the list of edits: " + changes);
        Save(); Lay(); Assert(vault.Basket.Count == 0 && Shown("BasketEmpty") && Count("BasketEmpty") == "Корзина пуста." && !Control<Button>("BasketClear").IsEnabled, "an empty basket"); Capture("empty");
        Delete(shop); Delete(mail); Delete(net); Delete(repo); Save(); Delete(hosting); Call("SelectFolder", "basket"); Click(Control<Button>("BasketClear")); Capture("ask-clear");
        Assert(Count("AskTitle") == "Очистить корзину?" && Count("AskText").StartsWith("Удалятся навсегда: «", StringComparison.Ordinal) && Count("AskText").Contains("и ещё 2. После «Сохранить» вернуть их будет нельзя."), "the question about all: " + Count("AskText"));
        Click(Control<Button>("AskNo"));

        // ----- The folder is gone; an item is dropped on a folder -----
        Call("SelectFolder", notes); Call("DeleteFolder", notes); Call("SelectFolder", "basket"); Open(net); Lay();
        Assert(Words(Control<WrapPanel>("BasketActions")).Contains("Вернуть в «Корень хранилища»"), "without its folder an item goes nowhere: " + Words(Control<WrapPanel>("BasketActions")));
        Click(Control<Button>("BasketReturn")); Assert(Folder() == top && status.Text == "«Домашняя сеть.txt» снова в папке «Корень хранилища»", "returning to the root: " + status.Text);
        Call("MoveItemDraft", mail, work); Assert(Folder() == work && Get("draft") is VaultItem { Title: "Почта Example" } dropped && dropped.FolderId == work, "an item of the basket dropped on a folder");
        // A deletion that is not saved yet, and after it the folder is deleted: taking the deletion back brings the folder back too.
        Call("ReturnItem", hosting, null); Call("MoveItemDraft", hosting, home); Save();
        Call("SelectFolder", finance); Assert(vault.Folders.All(folder => folder.Id != notes) && vault.Items.Single(item => item.Id == mail).FolderId == work && vault.Items.Single(item => item.Id == net).FolderId == top && vault.Items.Single(item => item.Id == hosting).FolderId == home, "the places after the save");
        Call("SelectFolder", ""); Delete(hosting); Call("DeleteFolder", home); Click(Inside<Button>(Control<StackPanel>("FreshRows")).First());
        Assert(Folder() == home && Pending() == 0, "taking a deletion back did not bring its folder back");

        // ----- The history of the vault -----
        Delete(hosting); Save(); Call("VaultHistoryClick", window, new RoutedEventArgs()); Lay();
        string history = Words(Control<DockPanel>("HistoryPage"));
        Assert(history.Contains("перемещена в корзину") && history.Contains("возвращена из корзины") && history.Contains("удалена навсегда") && history.Contains("Лежит в корзине вместе с историей."), "the history of the vault: " + history); Capture("vault-history");
        Click(Inside<Button>(Control<StackPanel>("HistoryDetail")).First()); Lay(); Assert(Folder() == "basket" && Get("draft") is VaultItem { Title: "Старый хостинг" }, "the history does not lead to the basket");

        // ----- The setting -----
        FrameworkElement Option(string tag) => Logical<FrameworkElement>(Control<StackPanel>("SettingsRows")).Single(element => element.Tag as string == tag);
        void Choose(string tag) { Call("SettingsClick", window, new RoutedEventArgs()); view.UpdateLayout(); Click(Option(tag)); Click(Control<Button>("SettingsApply")); }
        void Dialog(int button) { Click(Control<WrapPanel>("SettingsDialogButtons").Children.OfType<Button>().Reverse().ElementAt(button)); }
        Call("SettingsClick", window, new RoutedEventArgs()); Lay(); Capture("settings");
        Assert(Words(Control<StackPanel>("SettingsRows")).Contains("Хранить удалённое в корзине|Записи и файлы можно вернуть в течение 30 дней|Нет|7 дней|30 дней|90 дней"), "the setting: " + Words(Control<StackPanel>("SettingsRows"))[..600]);
        Click(Control<Button>("SettingsCancel"));
        Choose("basket1"); Lay(); string question = Words(Control<Border>("SettingsDialog")); Capture("ask-7");
        Assert(question.Contains("Хранить удалённое 7 дней вместо 30?") && question.Contains("Записи и файлы, которые лежат в корзине дольше 7 дней, удалятся после «Сохранить». Вернуть их будет нельзя.") && question.Contains("Оставить 30 дней") && question.Contains("Хранить 7 дней"), "the question about fewer days: " + question);
        Dialog(0); Assert(((WindowLayout)Get("layout")!).BasketDays is null, "the safe answer wrote the setting"); Click(Control<Button>("SettingsCancel"));
        Choose("basket1"); Dialog(1); Click(Control<Button>("SettingsCancel")); Lay();
        Assert(WindowLayoutStore.Load(settings).BasketDays == 7 && Words(list).Contains("Удалится через 7 дней") && Pending() == 0, "seven days: " + Words(list));
        Choose("basket0"); Lay(); question = Words(Control<Border>("SettingsDialog")); Capture("ask-none");
        Assert(question.Contains("Не хранить удалённое?") && question.Contains("Корзина исчезнет, всё из неё удалится после «Сохранить». Вернуть будет нельзя.") && question.Contains("Хранить 7 дней"), "the question about no basket: " + question);
        Dialog(1); Click(Control<Button>("SettingsCancel")); Lay();
        Assert(!Shown("BasketButton") && Folder() == "" && Pending() == 3 && Shown("FreshDeleted") && vault.Basket.Count == 3, "without a basket: " + Pending()); Capture("none");
        Click(Inside<Button>(Control<StackPanel>("FreshRows")).First(button => AutomationProperties.GetName(button).Contains("Старый хостинг"))); Assert(Pending() == 3 && Folder() == home, "something that goes with the setting cannot be returned");
        Choose("basket2"); Click(Control<Button>("SettingsCancel")); Lay(); Assert(Shown("BasketButton") && Count("BasketCount") == "2" && Pending() == 1, "the basket did not come back: " + Count("BasketCount") + " " + Pending());
        // "No": the question is there again, and the deletion is for good.
        Set("layout", ((WindowLayout)Get("layout")!) with { BasketDays = 0 }); Call("RefreshLists"); Lay();
        Assert(Shown("BasketButton"), "what is in the basket is out of sight on a computer with \"No\"");
        questions.Clear(); answer = false; Delete(net); Assert(questions.Count == 1 && Pending() == 1, "without a basket nothing is asked"); answer = true; Delete(net); Save();
        Assert(vault.Basket.Count == 2 && vault.Items.All(item => item.Id != net) && vault.Basket.All(item => item.Item.Id != net), "\"No\" put an entry into the basket, or emptied it");
        Set("layout", ((WindowLayout)Get("layout")!) with { BasketDays = null }); Call("RefreshLists");

        // ----- By time -----
        var days = (Func<string, int, bool>)((id, ago) => { Move(vault, id, ago); return true; });
        days(shop, 29); days(repo, 31); Call("SelectFolder", "basket"); Call("RefreshLists"); Lay();
        Assert(Words(list).Contains("Удалится через 1 день") && Words(list).Contains("Удалится при сохранении") && Pending() == 0 && vault.Basket.Count == 2, "the last days: " + Words(list)); Capture("due");
        Call("SelectFolder", ""); Open(mail); Control<TextBox>("LoginField").Text = "another-login"; Save();
        Assert(vault.Basket.Single().Item.Id == shop && vault.Journal[^1] is { Title: "Репозиторий Demo", Fields: "t" }, "the save did not delete what was due, or deleted more");

        // ----- All languages, the narrow window, many folders -----
        Delete(hosting); int languages = ((Array)window.GetType().GetField("Languages", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!).Length;
        var seen = new HashSet<string>();
        for (int index = 0; index < languages; index++)
        {
            Call("SetLanguage", index); Call("SelectFolder", ""); Lay(); string words = Words(Control<Border>("FreshDeleted")).Replace("Старый хостинг", "") + status.Text;
            Call("SelectFolder", "basket"); Open(hosting); Capture("language-" + index);
            words += Words(Control<StackPanel>("BasketArea")) + Words(Control<WrapPanel>("BasketActions")).Replace("Личное", "") + Words(list).Replace("Старый хостинг", "").Replace("Магазин Demo", "") + Control<Button>("BasketClear").Content;
            Click(Control<Button>("BasketPurge")); Lay(); words += Words(Control<Border>("AskBox")).Replace("Старый хостинг", ""); Click(Control<Button>("AskNo"));
            Click(Control<Button>("BasketClear")); Capture("ask-language-" + index); words += Words(Control<Border>("AskBox")).Replace("Старый хостинг", "").Replace("Магазин Demo", ""); Click(Control<Button>("AskNo"));
            Call("SettingsClick", window, new RoutedEventArgs()); view.UpdateLayout(); Click(Option("basket0")); Click(Control<Button>("SettingsApply")); Lay(); words += Words(Control<Border>("SettingsDialog")); Dialog(0); Click(Control<Button>("SettingsCancel"));
            Assert(seen.Add(words), "the same words twice");
            Assert(index == 0 || !System.Text.RegularExpressions.Regex.Replace(words, "[МС] ?\\|", "").Any(letter => letter is >= 'А' and <= 'я'), "Russian words in language " + index + ": " + words);
            foreach (var button in new[] { "BasketReturn", "BasketPurge", "BasketClear" }.Select(Control<Button>)) Assert(button.ActualWidth <= 480 && button.DesiredSize.Width <= button.ActualWidth + button.Margin.Left + button.Margin.Right + 1, "a button is cut in language " + index);
        }
        Call("SetLanguage", 0); Call("SetCompact", true); Call("BackToListClick", window, new RoutedEventArgs()); Capture("narrow", 444);
        var picker = Control<ComboBox>("CompactFolderPicker"); Assert(((FolderInfo)picker.SelectedItem).Name == "Корзина" && ((FolderInfo)picker.Items[^1]!).Name == "Корзина" && Shown("BasketClear"), "the basket in the narrow window");
        Open(hosting); Capture("narrow-open", 444); Assert(Shown("BasketReturn") && Shown("OldBack"), "a deleted entry in the narrow window");
        Call("BackToListClick", window, new RoutedEventArgs()); Call("SelectFolder", ""); Capture("narrow-strip", 444); Call("SetCompact", false);
        for (int n = 0; n < 24; n++) Call("AddFolder", "Папка " + n, top);
        Capture("many-folders"); var area = Control<StackPanel>("BasketArea"); double bottom = area.TranslatePoint(new Point(0, area.ActualHeight), view).Y;
        Assert(bottom <= Control<Button>("AddFolderButton").TranslatePoint(new Point(), view).Y + 1 && Control<TreeView>("FolderList").ActualHeight > 200, "many folders push the basket out of the window");

        // ----- The one switch, the end -----
        vault.HasBasket = false; Call("SelectFolder", ""); Call("RefreshLists"); Lay(); Assert(!Shown("BasketButton") && Rows().Contains("Магазин Demo"), "switched off, the content of the basket is out of sight"); vault.HasBasket = true;
        Call("ClearPending"); Await((Task)Call("LockVault")!);
        Assert(Control<TextBox>("OldText").Text == "" && Control<StackPanel>("OldEntry").Children.Count == 0 && Control<Button>("BasketReturn").Content is null && Control<TextBlock>("OldFolder").Text == "", "a deleted entry stays in the pane of a closed vault");
        Set("layout", keptLayout); Set("layoutPath", keptPath); Set("welcomePath", keptWelcome); Set("askYesNo", keptQuestion); Call("UpdateWelcome");
        Console.WriteLine("Basket: passed.");
    }

    /// <summary>As if the item had been deleted so many days ago, written into the file as a save would do it.</summary>
    private static void Move(VaultSession vault, string id, int days)
    {
        var database = vault.GetType().GetField("database", All)!;
        Run(vault, database.FieldType, db =>
        {
            object root = db.GetType().GetProperty("RootGroup")!.GetValue(db)!;
            foreach (object entry in (System.Collections.IEnumerable)root.GetType().GetMethod("GetEntries")!.Invoke(root, [true])!)
            {
                object uuid = entry.GetType().GetProperty("Uuid")!.GetValue(entry)!;
                if ((string)uuid.GetType().GetMethod("ToHexString")!.Invoke(uuid, null)! != id) continue;
                object data = entry.GetType().GetProperty("CustomData")!.GetValue(entry)!;
                string[] mark = ((string)data.GetType().GetMethod("Get")!.Invoke(data, ["easy-pass-vault:deleted"])!).Split('|');
                var then = DateTime.UtcNow.AddDays(-days).AddMinutes(-5);
                mark[0] = then.ToString("yyyyMMddHHmmss");
                data.GetType().GetMethod("Set", [typeof(string), typeof(string)])!.Invoke(data, ["easy-pass-vault:deleted", string.Join('|', mark)]);
                entry.GetType().GetProperty("LocationChanged")!.SetValue(entry, then);
            }
        });
    }

    private static void Run(VaultSession vault, Type database, Action<object> change)
    {
        var type = typeof(Action<>).MakeGenericType(database);
        vault.GetType().GetMethod("Commit", All, [type])!.Invoke(vault, [Delegate.CreateDelegate(type, change.Target, change.Method)]);
    }
}
