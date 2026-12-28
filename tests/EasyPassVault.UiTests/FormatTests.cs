using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;

/// <summary>The formats of the vault in the window: the question, the work in v1, the update, the table in "Version" and a file that is newer than the program.</summary>
internal static class FormatTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    public static void Run(Window window, FrameworkElement view, string root, string password)
    {
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Formats: " + message); }
        object? Call(string name, params object?[] args) => window.GetType().GetMethods(Hidden).First(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(window, args);
        object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
        object? Property(string name) => window.GetType().GetProperty(name, Hidden)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
        T Control<T>(string name) => (T)window.FindName(name);
        void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        void Await(Task task) { for (var watch = System.Diagnostics.Stopwatch.StartNew(); !task.IsCompleted && watch.Elapsed.TotalSeconds < 60; Thread.Sleep(10)) Idle(); Assert(task.IsCompleted, "a task did not end"); task.GetAwaiter().GetResult(); Idle(); }
        void Arrange() { int width = (bool)Get("compact")! ? 444 : 1164; for (int i = 0; i < 2; i++) { view.Measure(new Size(width, 721)); view.Arrange(new Rect(0, 0, width, 721)); view.UpdateLayout(); Idle(); } }
        void Capture(string name)
        {
            Arrange(); FontFit.Look(view, "formats " + name, Arrange);
            int width = (bool)Get("compact")! ? 444 : 1164; var bitmap = new RenderTargetBitmap(width, 721, 96, 96, PixelFormats.Pbgra32);
            var back = new DrawingVisual(); using (var draw = back.RenderOpen()) draw.DrawRectangle(window.Background, null, new Rect(0, 0, width, 721)); bitmap.Render(back); bitmap.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(Path.Combine(root, "format-" + name + ".png")); encoder.Save(file);
        }
        IEnumerable<T> Drawn<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is UIElement { Visibility: not Visibility.Visible }) continue;
                if (child is T match) yield return match;
                foreach (var nested in Drawn<T>(child)) yield return nested;
            }
        }
        static string Words(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;
        string Seen(DependencyObject? from = null) { Arrange(); return string.Join("\n", Drawn<TextBlock>(from ?? view).Select(Words).SkipWhile(text => text == "×")); }
        bool Shown(string name) { for (DependencyObject? at = Control<FrameworkElement>(name); at is not null && at != view; at = LogicalTreeHelper.GetParent(at)) if (at is UIElement { Visibility: not Visibility.Visible }) return false; return true; }
        var layer = Control<Grid>("UpdateLayer"); var status = Control<TextBlock>("Status");
        string State() => Get("updateView")!.ToString()!;
        string TextOf(ButtonBase button) => button.Content is TextBlock text ? text.Text : button.Content as string ?? "";
        Button Named(string text, DependencyObject? from = null) { Arrange(); return Drawn<Button>(from ?? layer).First(button => TextOf(button) == text); }
        string[] Buttons() { Arrange(); return Drawn<Button>(layer).Select(TextOf).Where(text => text != "×").Order(StringComparer.Ordinal).ToArray(); }
        void Click(ButtonBase button) { Assert(button.IsEnabled, "a click on a button that is off: " + TextOf(button)); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Idle(); }
        void Until(Func<bool> done, string what) { for (var watch = System.Diagnostics.Stopwatch.StartNew(); !done(); Thread.Sleep(10)) { Idle(); Assert(watch.Elapsed.TotalSeconds < 60, "waited too long for " + what); } Idle(); }
        int Pending() => (int)Property("PendingCount")!;
        VaultSession Vault() => (VaultSession)Get("session")!;
        string Names(string folder) => string.Join(" ", Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // Files made without this program, as KeePass or an early version would leave them. The number: of a format to come.
        static string Id(int n) => n.ToString("X32");
        void Make(string path, bool first, string? number = null)
        {
            VaultItem Entry(int n, VaultSession vault, string title) => new(Id(n), vault.Folders[1].Id, ItemKind.Login, title, "demo@example.com", "Demo-pass-2026", "https://example.com", "вымысел");
            using (var made = TestVault.Create(path, password))
                made.SaveChanges(new() { Items = [Entry(1, made, "Почта Example"), Entry(2, made, "Магазин Demo"), Entry(3, made, "Старый хостинг"), new(Id(4), made.Folders[3].Id, ItemKind.Text, "Домашняя сеть.txt", Text: "# Роутер\nАдрес 192.0.2.1\nРоутер demo")],
                    Codes = first ? [] : [new(Id(5), new(Id(5), "Банк Demo", "demo", OtpKey.Parse("BANKDEMOBANKDEMO")))], Folders = first ? [] : [new(made.Folders[1].Id, new("Личное", made.Folders[0].Id, "orange", "user"))] });
            if (!first) using (var made = VaultSession.Open(path, password)) { made.SaveItem(made.GetItem(Id(1)) with { Password = "Demo-second" }); made.SaveChanges(new() { DeletedItems = [Id(3)] }, new() { Basket = new() }); }
            var db = new PwDatabase { MasterKey = new CompositeKey() }; db.MasterKey.AddUserKey(new KcpPassword(password));
            using (var read = File.OpenRead(path)) new KdbxFile(db).Load(read, KdbxFormat.Default, null);
            if (first)
            {
                void Clean(KeePassLib.Collections.StringDictionaryEx data) { foreach (string key in data.Select(pair => pair.Key).Where(key => key.StartsWith("easy-pass-vault:") && key != "easy-pass-vault:saved-at").ToList()) data.Remove(key); }
                Clean(db.CustomData); foreach (var entry in db.RootGroup.GetEntries(true)) { Clean(entry.CustomData); entry.History.Clear(); }
                var mail = db.RootGroup.GetEntries(true).Single(entry => entry.Uuid.ToHexString() == Id(1)); mail.Expires = true; mail.ExpiryTime = new DateTime(2099, 5, 6, 12, 0, 0, DateTimeKind.Utc); // Set in KeePass.
                mail.CreateBackup(null); mail.Strings.Set("Notes", new ProtectedString(true, "вымысел, изменённый в KeePass"));
            }
            else db.CustomData.Set("easy-pass-vault:format", number!);
            using var write = File.Create(path); new KdbxFile(db).Save(write, db.RootGroup, KdbxFormat.Default, null); db.Close();
        }

        string[] changed = ["layout", "layoutPath", "idleClock", "systemDialogUsed", "closeOtherWindows", "newUpdateClient", "askYesNo", "reportError"];
        var before = changed.ToDictionary(name => name, Get); var errors = new List<string>();
        string settings = Path.Combine(root, "formats-settings.json"); Set("layoutPath", settings); Set("reportError", (Action<string>)errors.Add); Set("askYesNo", (Func<string, string, bool>)((_, _) => true));
        void Layout(Func<WindowLayout, WindowLayout> change) => Set("layout", change((WindowLayout)Get("layout")!));
        void Open(string path) { if (Get("session") is not null) { Call("ClearPending"); Call("CloseUpdate"); Await((Task)Call("LockVault")!); } Await((Task)Call("OpenVault", path, password)!); Arrange(); Assert(errors.Count == 0, "an error: " + string.Join(" ", errors)); }
        const string hiddenInFirst = "OtpSectionButton HistoryButton ExpiryField BasketArea VersionBadge FreshDeleted";
        try
        {
            Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false);
            Set("layout", new WindowLayout { VersionInFileName = true, KeepPastFiles = true, PastFiles = 3, AutoCloseMinutes = 0 });

            // ----- The question -----
            string folder = Directory.CreateDirectory(Path.Combine(root, "first")).FullName, file = Path.Combine(folder, "demo-vault.kdbx"); Make(file, first: true);
            byte[] original = File.ReadAllBytes(file);
            Open(file); string asked = Seen(layer); Capture("1-question");
            Assert(State() == "Format" && asked.StartsWith("Обновить формат хранилища?") && asked.Contains("Файл в формате easy-pass-vault v1. Новый формат: easy-pass-vault v2.") && asked.Contains("demo-vault.kdbx\n") | asked.Contains("demo-vault.kdbx") && asked.Contains("demo-vault_format-v1.kdbx") && asked.Contains("прежний файл, v1") && asked.Contains("формат v2") &&
                asked.Contains("Не изменяйте этот файл в программе 0.27 и старше: прежние версии текстов могут пропасть.") && !asked.Contains("Несохранённые правки"), "the question: " + asked);
            foreach (var feature in VaultFormats.Latest.Added) Assert(asked.Contains(VaultFormats.NameOf(feature)), "the question does not name: " + VaultFormats.NameOf(feature));
            Assert(Buttons().SequenceEqual(new[] { "Не сейчас", "Обновить формат" }), "the buttons: " + string.Join("|", Buttons()));
            Assert(original.AsSpan().SequenceEqual(File.ReadAllBytes(file)) && Names(folder) == "demo-vault.kdbx", "opening touched the files");

            // ----- "Not now": v1 -----
            Click(Named("Не сейчас")); Capture("2-first");
            Assert(State() == "Closed" && status.Text == "Формат не изменён" && WindowLayoutStore.Load(settings).RecentVaults.IsFormatAsked(file), "the refusal is not remembered: " + status.Text);
            string stored = File.ReadAllText(settings); Assert(Regex.Matches(stored, "FormatAsked").Count == 1 && !stored.Contains("Demo-pass"), "the settings file: " + stored);
            void First(string where)
            {
                Arrange(); Assert(Vault().Format.Number == 1 && Shown("FormatButton") && Control<Button>("FormatButton").Content as string == "Обновить формат", where + ": there is no button");
                foreach (string name in hiddenInFirst.Split(' ')) Assert(!Shown(name), $"{where}: {name} is shown in v1");
                Assert(Control<MenuItem>("VersionsMenuItem").Visibility != Visibility.Visible && Control<MenuItem>("ExportMenuItem").Visibility == Visibility.Visible, where + ": the menu of v1");
                Assert(!Regex.IsMatch(Seen(), @"\bv\.\d"), where + ": a number of the vault is shown in v1");
            }
            Call("ShowItem", Id(1)); First("an entry"); Call("ShowItem", Id(4)); First("a file"); Call("SelectFolder", "otp"); Assert(!(bool)Get("otpOpen")!, "the section of codes opens in v1");
            Open(file); Assert(State() == "Closed", "the question comes by itself again"); First("opened again");

            // Edits as in 0.27: into the same file, nothing beside it, deleted at once and for good.
            Call("ShowItem", Id(1)); Control<TextBox>("LoginField").Text = "new-demo@example.com"; Capture("3-first-edits"); First("with an edit");
            Assert(Pending() == 1 && Control<TextBlock>("SaveState").Text.Contains("Не сохранено правок: 1"), "the edit: " + Control<TextBlock>("SaveState").Text);
            Await((Task)Call("SaveChanges", new object?[] { null })!);
            Assert(Pending() == 0 && status.Text == "Сохранено и проверено" && Names(folder) == "demo-vault.kdbx" && Vault().Format.Number == 1 && Vault().Items.Any(item => item.Login == "new-demo@example.com"), $"a save in v1: {status.Text}; {Names(folder)}"); First("after a save");
            Call("ShowItem", Id(3)); Call("DeleteItemClick", window, new RoutedEventArgs()); Assert(Pending() == 1 && !Shown("BasketArea"), "a deletion in v1"); Await((Task)Call("SaveChanges", new object?[] { null })!); Assert(Vault().Items.Count == 3 && Vault().Basket.Count == 0, "the entry was not deleted at once");
            Layout(value => value with { SaveView = SaveView.Steps }); Call("ShowItem", Id(4)); Control<TextBox>("TextField").Text = "# Роутер\nАдрес 192.0.2.2"; Await((Task)Call("SaveChanges", new object?[] { null })!); Assert(Shown("StepsBox") && Seen(Control<FrameworkElement>("StepsBox")) is var steps && steps.Contains("Сохранено: demo-vault.kdbx") && !steps.Contains("v."), "the steps of a save in v1"); Call("CloseSaveSteps"); Layout(value => value with { SaveView = SaveView.Button });

            // The settings: gray and with their values.
            var kept = (WindowLayout)Get("layout")!;
            Call("SettingsClick", window, new RoutedEventArgs()); Capture("4-settings"); var rows = Control<StackPanel>("SettingsRows");
            Assert(Shown("SettingsFormatLine") && Seen(Control<FrameworkElement>("SettingsFormatLine")).Contains("Серые настройки доступны в формате easy-pass-vault v2"), "the line above the settings");
            foreach (var button in Drawn<ToggleButton>(rows).Where(button => button.Tag is string))
            {
                string tag = Regex.Replace((string)button.Tag, @"\d+$", ""); bool locked = tag is "history" or "versions" or "attachments" or "basket" or "name" or "copies" or "count";
                if (tag != "former-enter") Assert(button.IsEnabled != locked, $"the setting «{tag}» is {(button.IsEnabled ? "on" : "off")} in v1");
            }
            Control<ScrollViewer>("SettingsScroll").ScrollToVerticalOffset(330); Capture("5-settings-saving");
            Click(Control<Button>("SettingsFormatButton")); Until(() => State() == "Format", "the question from the settings"); Assert(!Shown("SettingsOverlay") && kept == (WindowLayout)Get("layout")!, "the settings were changed or stay open");
            Call("LeaveUpdate");

            // ----- A failure, then the update with an edit -----
            var writer = typeof(VaultSession).GetField("writer", BindingFlags.NonPublic | BindingFlags.Instance)!; int stage = 0, broken = 1;
            writer.SetValue(Vault(), new AtomicVaultFile(step => { if (step == "after-flush" && ++stage == broken) throw new IOException("full", unchecked((int)0x80070070)); }));
            Call("ShowItem", Id(1)); Control<TextBox>("LoginField").Text = "third-demo@example.com"; Arrange(); byte[] last = File.ReadAllBytes(file);
            Click(Control<Button>("FormatButton")); Assert(Seen(layer).Contains("Несохранённые правки (1) тоже сохранятся."), "the edits are not named"); Capture("6-question-edits");
            Click(Named("Обновить формат")); Until(() => (bool)Property("SaveFailureOpen")!, "the failure of the copy"); string failure = Seen(Control<FrameworkElement>("SaveFailureOverlay")); Capture("7-failure");
            Assert(failure.Contains("Копия прежнего файла не записана. На диске закончилось место.") && failure.Contains("Формат не изменён.") && failure.Contains("demo-vault.kdbx цел") && !Shown("FailureFolder") && Vault().Format.Number == 1 && Pending() == 1 && Names(folder) == "demo-vault.kdbx" && last.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "after a failure of the copy: " + failure);
            broken = stage + 2; Click(Control<Button>("FailureRetry")); Until(() => !(bool)Get("busy")! && (bool)Property("SaveFailureOpen")!, "the failure of the vault");
            Assert(Vault().Format.Number == 1 && Pending() == 1 && Names(folder) == "demo-vault.kdbx demo-vault_format-v1.kdbx" && !Seen(Control<FrameworkElement>("SaveFailureOverlay")).Contains("Копия прежнего"), "after a failure of the vault: " + Names(folder)); First("after two failures");
            Click(Control<Button>("FailureRetry")); Until(() => !(bool)Get("busy")! && Vault().Format.Number == 2, "the update"); Capture("8-updated");
            Assert(status.Text == "Формат обновлён до v2. Прежний файл: demo-vault_format-v1.kdbx" && Pending() == 0 && Names(folder) == "demo-vault.kdbx demo-vault_format-v1.kdbx" && last.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "demo-vault_format-v1.kdbx"))), "after the update: " + status.Text + "; " + Names(folder));
            foreach (string name in new[] { "OtpSectionButton", "HistoryButton", "ExpiryField", "BasketArea", "VersionBadge" }) Assert(Shown(name), name + " did not appear with v2");
            Assert(!Shown("FormatButton") && Control<MenuItem>("VersionsMenuItem").Visibility == Visibility.Visible && Control<TextBox>("ExpiryField").Text == "06.05.2099" && Control<TextBox>("LoginField").Text == "third-demo@example.com", "the date of KeePass is not shown after the update: " + Control<TextBox>("ExpiryField").Text);
            Control<TextBox>("LoginField").Text = "fourth"; Await((Task)Call("SaveChanges", new object?[] { null })!); Assert(Pending() == 0 && Vault().GetItem(Id(1)).Expires == new DateOnly(2099, 5, 6) && Vault().FilePath.EndsWith("_v" + Vault().Version + ".kdbx") && File.Exists(Path.Combine(folder, "demo-vault_format-v1.kdbx")), "the save after the update: " + Names(folder));
            Open(Vault().FilePath); Assert(State() == "Closed", "a v2 is asked about");

            // The answer of one file is not that of another, and closing by the cross or Esc is an answer too.
            string second = Path.Combine(folder, "second.kdbx"); Make(second, first: true); Open(second); Assert(State() == "Format", "no question for another file"); Click(Drawn<Button>(layer).First(button => TextOf(button) == "×")); Open(second); Assert(State() == "Closed", "the cross is no answer");

            // ----- "Version" -----
            using var server = new FakeGitHub(); using var key = FakeRelease.NewKey(); string pem = FakeRelease.PublicOf(key);
            server.Publish(new(0, 1, 0), null, null, null);
            Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(server.Source, pem, TimeSpan.FromSeconds(60)))); Set("updateOffer", null);
            string Table(string name) { Call("AppVersionClick", window, new RoutedEventArgs()); Until(() => State() is "Last" or "Problem", "the version"); Capture(name); return Seen(layer); }
            string table = Table("9-version-first");
            Assert(State() == "Last" && table.StartsWith("Версия\n") && table.Contains("Установлена последняя версия") && table.Contains("Форматы хранилища") && Regex.Matches(table, "открыт сейчас").Count == 1 && VaultFormats.All.All(format => table.Contains(format.Name)) && VaultFormats.All.SelectMany(format => format.Added).All(feature => table.Contains(VaultFormats.NameOf(feature))) &&
                Regex.Matches(table, @"(?m)^нет\r?$").Count == VaultFormats.Latest.Added.Length && Buttons().SequenceEqual(new[] { "Закрыть", "Обновить формат" }), "the table: " + table);
            Click(Named("Обновить формат")); Assert(State() == "Format", "the button in “Version”"); Call("LeaveUpdate");
            Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(new UpdateSource(new Uri("http://127.0.0.1:1/none"), _ => true), pem, TimeSpan.FromSeconds(3)))); Assert(Table("10-version-offline").Contains("Форматы хранилища") && State() == "Problem", "no table without the internet"); Call("LeaveUpdate");
            Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(server.Source, pem, TimeSpan.FromSeconds(60))));
            Await((Task)Call("LockVault")!); Assert(!Table("11-version-none").Contains("открыт сейчас") && Buttons().SequenceEqual(new[] { "Закрыть" }), "the table without a vault"); Call("LeaveUpdate");

            // ----- A file that is newer than the program -----
            string newer = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "newer")).FullName, "demo-vault.kdbx"); Make(newer, first: false, "3"); byte[] foreign = File.ReadAllBytes(newer); string elsewhere = Directory.CreateDirectory(Path.Combine(root, "elsewhere")).FullName;
            Layout(value => value with { KeepCopy = true, CopyFolder = elsewhere, Copies = VaultCopyList.Empty.With(new(newer, elsewhere) { Owed = true }) });
            Open(newer); string told = Seen(layer); Capture("12-newer");
            Assert(State() == "NewerFormat" && told.StartsWith("Формат хранилища новее программы\n") && told.Contains("Файл в формате easy-pass-vault v3. Программа ") && told.Contains(" работает с v1 и v2. Пароли можно посмотреть и скопировать, сохранить изменения нельзя.") && Buttons().SequenceEqual(new[] { "Обновить программу", "Открыть для просмотра" }), "the window about a newer format: " + told);
            Click(Named("Открыть для просмотра")); Assert(status.Text == "Хранилище открыто для просмотра", "the status: " + status.Text);
            Assert(Table("13-version-newer").Contains("Открытый файл в формате easy-pass-vault v3. Для него нужна более новая программа.") && Buttons().SequenceEqual(new[] { "Закрыть" }), "the table with a newer file"); Call("LeaveUpdate");
            Call("ShowItem", Id(1)); Capture("14-newer-entry"); string entry = Seen(Control<FrameworkElement>("OldScroll"));
            Assert(!Shown("Editor") && Shown("OldScroll") && entry.Contains("Почта Example") && entry.Contains("demo@example.com") && entry.Contains("Копировать") && !Shown("BasketActions") && !Shown("OldNote"), "an entry of a newer file: " + entry);
            Click(Drawn<Button>(Control<FrameworkElement>("OldEntry")).First(button => TextOf(button) == "Показать")); Assert(Seen(Control<FrameworkElement>("OldEntry")).Contains("Demo-second"), "the password is not shown");
            Call("ShowItem", Id(4)); Capture("15-newer-file"); Assert(Control<TextBox>("OldText").Text.StartsWith("# Роутер") && Control<TextBox>("OldText").IsReadOnly, "a text of a newer file");
            Control<TextBox>("Search").Text = "роутер"; Arrange(); for (int n = 0; n < 5; n++) Call("StepMatch", 1); Arrange(); Assert(Shown("OldScroll") && !Shown("Editor"), "the search opens the editor"); Control<TextBox>("Search").Text = "";
            Call("SelectFolder", "basket"); Arrange(); Assert(!Shown("BasketClear") && Seen().Contains("Старый хостинг"), "the basket of a newer file"); Call("LoadDraft", Vault(), Id(3)); Call("ShowDraft"); Assert(!Shown("BasketActions"), "an item of the basket can be returned");
            Call("SelectFolder", "otp"); Capture("16-newer-codes"); Assert((bool)Get("otpOpen")! && Vault().Codes.Count == 1 && !Shown("OtpAddButton") && !Shown("OtpImportButton") && !Shown("OtpPlusButton"), "the codes of a newer file");
            // Everything that edits, whatever is on the screen.
            string home = Vault().Folders[1].Id; var history = Vault().GetHistory(Id(1)); Call("SelectFolder", home); Call("ShowItem", Id(1));
            foreach (var (what, way) in new (string, Action)[]
            {
                ("typing", () => { Control<TextBox>("LoginField").Text = "x"; Control<TextBox>("TextField").Text = "y"; }), ("a new entry", () => Call("Add", ItemKind.Login)), ("deleting", () => { Call("ShowItem", Id(1)); Call("DeleteOpenItem"); }),
                ("a folder", () => Call("AddFolder", "x", home)), ("renaming", () => Call("RenameFolder", home, "x")), ("moving a folder", () => Call("MoveFolder", home, Vault().Folders[2].Id)), ("deleting a folder", () => Call("DeleteFolder", Vault().Folders[2].Id)),
                ("a colour", () => { Call("SelectFolder", home); Call("ChooseFolderColor", "blue"); }), ("moving an entry", () => Call("MoveItemDraft", Id(1), Vault().Folders[2].Id)), ("returning", () => Call("ReturnItem", Id(3), null)), ("purging", () => Call("Purge", new List<string> { Id(3) }, "")),
                ("a former version", () => { Call("ShowItem", Id(1)); Call("RestoreVersion", history[0]); }), ("a former field", () => Call("RestoreField", history[0], 'p')), ("the history", () => Call("ForgetHistory")),
                ("a code", () => { Call("SelectFolder", "otp"); Call("OtpAddClick", window, new RoutedEventArgs()); Assert(!Shown("OtpAddRow") && !Shown("OtpOverlay"), "a code can be added"); Call("AddCode", "x", "y", "BANKDEMOBANKDEMO", null); }), ("the import", () => Call("OpenOtpImport"))
            })
            { way(); Idle(); Assert(Pending() == 0 && !Shown("OtpImportOverlay"), $"{what}: an edit of a file that cannot be saved"); }
            Assert(!Control<Button>("SaveButton").IsEnabled && !Shown("AddFolderButton") && !Shown("ListButtons"), "buttons that edit are shown");
            var save = (Task<bool>)Call("SaveChanges", new object?[] { null })!; Await(save); Assert(!save.Result, "the window saved it"); save = (Task<bool>)Call("SaveChanges", elsewhere)!; Await(save); Assert(!save.Result, "the window saved it elsewhere"); Await((Task)Call("UpgradeFormat")!); Await((Task)Call("WriteCopy", Vault(), true, "")!);
            Set("idleClock", (Func<long>)(() => 1_000_000)); Set("systemDialogUsed", (Func<bool>)(() => false)); Set("closeOtherWindows", (Action)(() => { })); Layout(value => value with { AutoCloseMinutes = 15 }); Call("CheckIdle"); Set("idleClock", (Func<long>)(() => 1_000_000 + 16 * 60_000)); Call("CheckIdle");
            Assert(Get("session") is null && Get("hiddenVault") is null, "closing by time keeps a file without edits"); Layout(value => value with { AutoCloseMinutes = 0 });
            Assert(foreign.AsSpan().SequenceEqual(File.ReadAllBytes(newer)) && Names(Path.GetDirectoryName(newer)!) == "demo-vault.kdbx" && Names(elsewhere).Length == 0, "a file was written: " + Names(elsewhere));
            string unreadable = Path.Combine(root, "newer", "unreadable.kdbx"); Make(unreadable, first: false, "три"); Open(unreadable); Assert(State() == "NewerFormat" && Seen(layer).Contains("Номер формата этого файла прочитать не удалось."), "a number that cannot be read"); Call("LeaveUpdate");

            // ----- Every language, wide and narrow -----
            string many = Path.Combine(folder, "many.kdbx"); Make(many, first: true); Open(many); Call("LeaveUpdate"); Call("ShowItem", Id(1)); Control<TextBox>("LoginField").Text = "many@example.com";
            foreach (bool narrow in new[] { false, true })
                for (int language = 0; language < 10; language++)
                {
                    Call("SetLanguage", language); Call("SetCompact", narrow); string name = (narrow ? "narrow-" : "wide-") + language; double width = narrow ? 444 : 1164;
                    void Whole(DependencyObject from, string what)
                    {
                        Arrange();
                        foreach (var block in Drawn<TextBlock>(from).Where(block => block.ActualWidth > 0))
                        {
                            string words = Words(block); var place = block.TransformToAncestor(view).TransformBounds(new Rect(block.RenderSize));
                            Assert(language == 0 || !words.Any(c => c is >= 'А' and <= 'я'), $"{name}, {what}: not translated: {words}");
                            Assert(!words.Contains("{0}") && place.Left >= -0.5 && place.Right <= width + 0.5, $"{name}, {what}: outside of the window: {words}");
                        }
                        foreach (var button in Drawn<Button>(from)) { var place = button.TransformToAncestor(view).TransformBounds(new Rect(button.RenderSize)); Assert(place.Bottom <= 721 && place.Left >= -0.5 && place.Right <= width + 0.5, $"{name}, {what}: a button is outside: {TextOf(button)} {place}"); }
                    }
                    Call("BackToListClick", null, new RoutedEventArgs()); Arrange(); Assert(Shown(narrow ? "FormatStrip" : "FormatButton") && !Shown(narrow ? "FormatButton" : "FormatStrip") && !Shown("OtpSectionButton"), name + ": the button of the format"); Whole(narrow ? Control<FrameworkElement>("FormatStrip") : Control<FrameworkElement>("HeaderBar"), "the header"); Capture(name + "-window");
                    Call("AskForFormat"); Whole(layer, "the question"); Capture(name + "-question"); Call("LeaveUpdate");
                    Call("AppVersionClick", window, new RoutedEventArgs()); Until(() => State() == "Last", "the version"); Whole(layer, "the version"); Capture(name + "-version"); Call("LeaveUpdate");
                    Call("SettingsClick", window, new RoutedEventArgs()); Whole(Control<FrameworkElement>("SettingsFormatLine"), "the settings"); Capture(name + "-settings"); Call("CloseSettings");
                }
            Call("ClearPending"); Open(newer);
            foreach (bool narrow in new[] { false, true })
                for (int language = 0; language < 10; language++) { Call("SetLanguage", language); Call("SetCompact", narrow); Call("ShowUpdate", Get("updateView")); string text = Seen(layer); Assert(language == 0 || !text.Any(c => c is >= 'А' and <= 'я'), $"the newer format in language {language}: {text}"); Capture($"{(narrow ? "narrow" : "wide")}-{language}-newer"); }
            Call("LeaveUpdate"); Call("SetLanguage", 0); Call("SetCompact", false); Await((Task)Call("LockVault")!);
            Console.WriteLine("PASS WPF: formats of the vault (the question, v1, failures, the update, settings, the table, a newer file, 10 languages, narrow window)");
        }
        finally
        {
            Call("CloseUpdate"); foreach (var (name, value) in before) Set(name, value);
            Set("updateOffer", null); Call("ShowUpdateMark"); Set("welcomePath", null); Set("closedAfterMinutes", 0); Call("SetLanguage", 0); Call("UpdateWelcome");
        }
    }
}
