using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>
/// Where the parts meet: the menu and the translations, closing by time with every new window and edit, an update with something
/// that is not finished, the size of a vault with a basket, the switches of format v1. Each part by itself has tests of its own.
/// </summary>
internal static class JointTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private const string Secret = "Secret-Example-774";

    public static void Run(Window window, FrameworkElement view, string root, string password)
    {
        root = Path.Combine(root, "joint"); Directory.CreateDirectory(root);
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Joint: " + message); }
        object? Call(string name, params object?[] args) => window.GetType().GetMethods(Hidden).First(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(window, args);
        object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
        object? Property(string name) => window.GetType().GetProperty(name, Hidden)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
        T Control<T>(string name) => (T)window.FindName(name);
        void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        void Pump(Func<bool> done, string message) { for (var watch = System.Diagnostics.Stopwatch.StartNew(); !done() && watch.Elapsed.TotalSeconds < 60; Thread.Sleep(10)) Idle(); Assert(done(), message); }
        void Await(Task task) { Pump(() => task.IsCompleted, "a task did not end"); task.GetAwaiter().GetResult(); }
        void Arrange(int width = 1164) { for (int i = 0; i < 2; i++) { view.Measure(new Size(width, 721)); view.Arrange(new Rect(0, 0, width, 721)); view.UpdateLayout(); Idle(); } }
        void Capture(string name)
        {
            int width = (bool)Get("compact")! ? 444 : 1164;
            Arrange(width); FontFit.Look(view, "joint " + name, () => Arrange(width));
            var bitmap = new RenderTargetBitmap(width, 721, 96, 96, PixelFormats.Pbgra32);
            var back = new DrawingVisual(); using (var draw = back.RenderOpen()) draw.DrawRectangle(window.Background, null, new Rect(0, 0, width, 721));
            bitmap.Render(back); bitmap.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file);
        }
        IEnumerable<T> Parts<T>(DependencyObject parent) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is T match) yield return match;
                foreach (var nested in Parts<T>(child)) yield return nested;
            }
        }
        static string Words(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;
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
        string Seen(DependencyObject from) => string.Join("\n", Drawn<TextBlock>(from).Select(Words));
        void Click(ButtonBase button) { Assert(button.IsEnabled, "a click on a button that is off"); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Arrange(); }
        bool Shown(string name) => Control<FrameworkElement>(name).Visibility == Visibility.Visible;
        int Pending() => (int)Property("PendingCount")!;
        string UpdateState() => Get("updateView")!.ToString()!;
        string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        long now = 5_000_000; string asked = ""; bool drop = false; var questions = 0; int closed = 0;
        string[] changed = ["idleClock", "closeOtherWindows", "systemDialogUsed", "confirmDropping", "newUpdateClient", "newUpdateInstaller", "programPath", "appVersion", "closeForUpdate", "layout"];
        var before = changed.ToDictionary(name => name, Get);
        Set("idleClock", (Func<long>)(() => now)); Set("closeOtherWindows", (Action)(() => { })); Set("systemDialogUsed", (Func<bool>)(() => false));
        Set("confirmDropping", (Func<string, string, string, string, bool>)((title, message, accept, refuse) => { questions++; asked = $"{title}|{message}|{accept}|{refuse}"; return drop; }));
        void Pass(double seconds) { Call("CheckIdle"); now += (long)(seconds * 1000); Call("CheckIdle"); Arrange(); }
        void LeaveByTime() => Pass(15 * 60);
        void Enter(string path)
        {
            Control<PasswordBox>("RecentPassword").Password = password; Await((Task)Call("OpenRecent")!); Arrange();
            Assert(Get("session") is VaultSession open && open.FilePath == path, "the vault did not open again");
        }
        // Nothing of the vault anywhere in the window, hidden parts too.
        void Clean(string where)
        {
            Assert(Get("session") is null && Get("draft") is null && Pending() == 0, $"{where}: the window still has the vault: open {Get("session") is not null}, entry {Get("draft") is not null}, edits {Pending()}, busy {Get("busy")}, time {Get("idle")!.GetType().GetProperty("State")!.GetValue(Get("idle"))}, mouse {Get("idleMouse")}");
            foreach (var part in Parts<DependencyObject>(view))
            {
                string words = string.Join("\n", part switch { TextBlock block => Words(block), TextBox box => box.Text, _ => "" }, (part as FrameworkElement)?.ToolTip as string, AutomationProperties.GetName(part));
                Assert(!words.Contains(Secret), $"{where}: {(part as FrameworkElement)?.Name} of {part.GetType().Name} still has: {words}");
            }
            foreach (string over in new[] { "SettingsOverlay", "OtpImportOverlay", "OtpOverlay", "AskLayer", "ChangesOverlay", "ExpiryOverlay", "FreshDeleted" }) Assert(!Shown(over), $"{where}: {over} is still there");
            Assert(((Grid)Get("sizeOverlay")!).Visibility != Visibility.Visible, where + ": the size of the vault is still there");
        }

        try
        {
            Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false);

            // ----- Translations and the menu -----
            var rows = ((string)window.GetType().GetField("Catalog", Hidden)!.GetRawConstantValue()!).Split('\n').Select(row => row.TrimEnd('\r').Split('|')).ToArray();
            Assert(rows.All(row => row.Length == 10 && row.All(text => text.Trim().Length > 0)), "a text is not in 10 languages: " + rows.FirstOrDefault(row => row.Length != 10 || row.Any(text => text.Trim().Length == 0))?[0]);
            Assert(rows.Select(row => row[0]).Distinct().Count() == rows.Length, "a Russian text is in the catalog twice");
            string[] waiting = rows.Select(row => row[0]).Where(text => text.EndsWith('…') && !text.EndsWith("totp/…")).ToArray();
            Assert(waiting.Length == 9 && waiting.All(text => text.StartsWith("Откры") || text.StartsWith("Созда") || text.StartsWith("Шифр") || text.StartsWith("Сохран") || text.StartsWith("Чита") || text.StartsWith("Ищу") || text.StartsWith("Счита")), "only what is going on now has “…”: " + string.Join(", ", waiting));

            string path = Path.Combine(root, "joint-vault.kdbx"), mail = NewId(), file = NewId(), old = NewId(), gone = NewId(), stays = NewId(), code = NewId();
            using (var made = TestVault.Create(path, password))
            {
                string first = made.Folders[1].Id;
                made.SaveChanges(new() { Items = [new(mail, first, ItemKind.Login, "Почта " + Secret, "login-" + Secret, "password-" + Secret, "https://example.com"), new(file, made.Folders[2].Id, ItemKind.Text, "Файл " + Secret, Text: "# text-" + Secret),
                    new(old, first, ItemKind.Login, "Возврат " + Secret, "login", "password"), new(gone, first, ItemKind.Login, "Навсегда " + Secret, "login", "password"), new(stays, first, ItemKind.Text, "В корзине " + Secret, Text: "# basket-" + Secret)],
                    Codes = [new(code, new(code, "Код " + Secret, "demo", OtpKey.Parse("DEMODEMODEMODEMO")))] });
                made.SaveChanges(new() { DeletedItems = [old, gone, stays] }, new() { Basket = new() });
            }
            void Start()
            {
                if (Get("session") is not null) { Call("ClearPending"); Await((Task)Call("LockVault")!); }
                Set("layout", new WindowLayout { AutoCloseMinutes = 15, KeepPastFiles = false, VersionInFileName = false }); Set("session", VaultSession.Open(path, password)); Call("EnterWorkspace"); Arrange(); Call("CheckIdle");
            }
            VaultSession Vault() => (VaultSession)Get("session")!;
            Start();
            var menu = Control<ContextMenu>("MainMenu");
            string[] items = menu.Items.OfType<FrameworkElement>().Select(item => item is Separator ? "—" : ((MenuItem)item).Header as string ?? "").ToArray();
            Assert(string.Join("|", items) is var line && line.StartsWith("Экспорт в текст|Версии этого хранилища|—|Настройки|Язык и внешний вид|—|Версия ") && line.EndsWith("|О программе") && !line.Contains('…'), "the menu: " + string.Join("|", items));
            Assert(Parts<System.Windows.Shapes.Path>(Control<Button>("MenuButton")).Count(icon => icon.Data == window.FindResource("GearIcon")) == 1, "the menu button has no gear");
            foreach (var button in Parts<Button>(view)) Assert(button.Content is not string text || !text.EndsWith('…'), "a button with “…”: " + button.Content);

            // ----- Closing by time: every kind of edit and the import that is not saved -----
            string folder = Vault().Folders[1].Id;
            Call("SelectFolder", "basket"); Arrange(); Assert(Seen(view).Contains("Удалится через 30 дней"), "the basket is not shown");
            Call("ReturnItem", old, null); Call("SelectFolder", "basket"); Call("LoadDraft", Vault(), gone); Call("ShowDraft"); Arrange();
            Click(Control<Button>("BasketPurge")); Assert(Shown("AskLayer"), "no question before deleting for good"); Click(Control<Button>("AskYes"));
            Call("ShowItem", file); Call("DeleteOpenItem"); Call("ShowItem", mail); Arrange(); Control<TextBox>("LoginField").Text = "new-" + Secret;
            Call("SelectFolder", folder); Call("ChooseFolderColor", "blue"); Call("ShowItem", mail);
            Call("SelectFolder", "otp"); Assert((bool)Get("otpOpen")!, "the codes are not open");
            Call("OpenOtpImport"); Call("ReadImportText", $"otpauth://totp/Bank:{Secret}?secret=BANKDEMOBANKDEMO&issuer=Bank\notpauth://totp/Shop:{Secret}?secret=SHOPSHOPSHOPSHOP&issuer=Shop"); Arrange();
            object[] Read() => ((System.Collections.IEnumerable)Get("importList")!.GetType().GetProperty("Codes")!.GetValue(Get("importList"))!).Cast<object>().ToArray();
            var leftOut = Get("importLeftOut")!; leftOut.GetType().GetMethod("Add")!.Invoke(leftOut, [Read()[1]]); Call("BuildImportCodes"); Capture("import-before");
            Assert(Pending() == 5 && (bool)Property("ImportWaits")!, $"the test has {Pending()} edits");
            string list = string.Join("\n", ((System.Collections.IEnumerable)Call("ListChanges", Vault())!).Cast<object>().Select(change => change.ToString()));
            byte[] unchanged = File.ReadAllBytes(path);
            Pass(15 * 60 - 30); Assert(Shown("IdleWarning") && Seen(Control<Border>("IdleWarning")).Contains("Хранилище скроется через 30 с"), "the warning over the import"); Capture("import-warning");
            Pass(30); Clean("hidden with an import"); Capture("import-hidden");
            Assert(Get("hiddenVault") is not null && Get("importList") is null && Seen(view).Contains("Несохранённые правки (5) не пропали") && unchanged.AsSpan().SequenceEqual(File.ReadAllBytes(path)) && !Shown("MenuButton"), "the vault was not hidden");
            Enter(path); Capture("import-back");
            Assert(Pending() == 5 && Shown("OtpImportOverlay") && Read().Length == 2 && ((Array)Property("ImportChosen")!).Length == 1, $"after coming back: {Pending()} edits, the import {Shown("OtpImportOverlay")}");
            Assert(list == string.Join("\n", ((System.Collections.IEnumerable)Call("ListChanges", Vault())!).Cast<object>().Select(change => change.ToString())), "the list of edits is another one after coming back");
            int version = Vault().Version;
            Await((Task)Call("SaveImported")!); Arrange();
            var vault = Vault();
            Assert(Pending() == 0 && !Shown("OtpImportOverlay") && vault.Codes.Count == 2 && vault.Items.Any(item => item.Id == old) && vault.GetItem(mail).Login == "new-" + Secret && vault.Basket.Select(item => item.Item.Id).Order().SequenceEqual(new[] { file, stays }.Order())
                && vault.Folders.Single(one => one.Id == folder).Color == "blue" && vault.Version == version + 1, $"not everything was saved: v.{vault.Version} after v.{version}");
            // The history of the vault tells about the colour, the basket and the import.
            Call("VaultHistoryClick", window, new RoutedEventArgs()); Arrange(); Assert(Seen(view).Contains("Показать ещё "), "a long save is not folded"); Call("UnfoldVersion", vault.Version); Arrange(); string history = Seen(view); Capture("history");
            foreach (string words in new[] { "изменён цвет папки", "возвращена из корзины", "перемещён в корзину", "удалена навсегда", "Bank" }) Assert(history.Contains(words), $"the history says nothing about “{words}”: " + history);
            Call("CloseHistory");

            // ----- Closing by time and by hand: the question of the basket, the size, the settings -----
            Start(); Call("SelectFolder", "basket"); Call("LoadDraft", Vault(), stays); Call("ShowDraft"); Arrange(); Click(Control<Button>("BasketPurge")); Capture("basket-question");
            Call("CheckIdle"); LeaveByTime(); Clean("with a question about the basket"); Assert(Get("hiddenVault") is null && Get("askYes") is null, "a question keeps the vault in the memory");
            Enter(path); Assert(Vault().Basket.Any(item => item.Item.Id == stays) && Pending() == 0, "the question was answered by itself");
            Call("SelectFolder", "basket"); Call("LoadDraft", Vault(), stays); Call("ShowDraft"); Control<TextBox>("Search").Text = ""; Call("ShowItem", mail); Control<TextBox>("LoginField").Text = "third-" + Secret; Call("SelectFolder", "basket"); Call("LoadDraft", Vault(), stays); Call("ShowDraft"); Arrange();
            Call("CheckIdle"); LeaveByTime(); Clean("with the basket open"); Enter(path); Assert((string)Get("folderId")! == "basket" && ((VaultItem)Get("draft")!).Id == stays && Shown("BasketActions") && Pending() == 1, "the basket is not open again after coming back"); Call("ClearPending"); Call("RefreshLists"); Call("ShowDraft");

            Call("SettingsClick", window, new RoutedEventArgs()); Await((Task)Call("OpenVaultSize")!); Arrange(); string size = Seen((Grid)Get("sizeOverlay")!); Capture("size");
            Assert(size.Contains("Записи") && size.Contains("Файлы") && size.Contains("Корзина"), "the size does not name the basket: " + size);
            Call("CheckIdle"); LeaveByTime(); Clean("with the size of the vault"); Assert(Get("hiddenVault") is null && Get("counted") is null, "the size keeps the vault in the memory");
            Enter(path); Call("SettingsClick", window, new RoutedEventArgs()); Await((Task)Call("OpenVaultSize")!); Await((Task)Call("LockVault")!); Clean("closed by hand with the size of the vault");

            // A language chosen on the start screen while settings that were not applied wait with the vault.
            Start(); Call("SettingsClick", window, new RoutedEventArgs()); Arrange(); Click(Parts<ToggleButton>(Control<StackPanel>("SettingsRows")).Single(button => button.Tag as string == "updates"));
            Call("CheckIdle"); LeaveByTime(); Assert(Get("hiddenVault") is not null, "the settings were not kept"); Call("PickStartLanguage", 0); Assert((int)Get("language")! == 1, "the language was not chosen");
            Enter(path); object choices = Get("settingsDraft") ?? throw new Exception("Joint: the settings did not come back");
            Assert((int)Get("language")! == 1 && !(bool)choices.GetType().GetProperty("Updates")!.GetValue(choices)!, "the settings bring the former language back");
            Call("CloseSettings"); Call("SetLanguage", 0);

            // ----- An update -----
            using var server = new FakeGitHub(); using var key = FakeRelease.NewKey(); string pem = FakeRelease.PublicOf(key);
            var release = FakeRelease.Make("1.61.0", 200_000, FakeRelease.Note("1.61.0", "Новое"));
            void Publish(int delay) => server.Publish(new(1, 61, 0), release.Bytes, UpdateManifest.Sign(release.Bytes, key), release.Archive, new(200, DelayPerPart: delay));
            string program = Path.Combine(root, "программа", "easy-pass-vault.exe"); Directory.CreateDirectory(Path.GetDirectoryName(program)!); File.WriteAllBytes(program, FakeRelease.ProgramOf("1.59.0", 1000));
            Set("appVersion", new Version(1, 59, 0)); Set("programPath", program); Set("closeForUpdate", (Action)(() => closed++));
            Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(server.Source, pem, TimeSpan.FromSeconds(60))));
            Set("newUpdateInstaller", (Func<string, UpdateInstaller>)(target => new UpdateInstaller(target, null, (_, _) => null)));
            void Offer() { Set("updateOffer", null); Call("AppVersionClick", window, new RoutedEventArgs()); Pump(() => UpdateState() == "Offer", "no offer"); Arrange(); }
            void Install() { closed = questions = 0; asked = ""; Call("InstallUpdate"); }
            void Ended() { Pump(() => !(bool)Get("busy")! && Get("updateCancel") is null, "the update did not end"); Idle(); UpdateInstaller.CleanUp(program, TimeSpan.FromSeconds(60)).Wait(); Call("CloseUpdate"); }
            const string unfinished = "Обновление программы|Введённое, но не добавленное пропадёт.|Обновить|Вернуться";

            // The window goes away with the vault; a download goes on without it and ends with the program started again.
            Publish(0); Start(); Offer(); Call("CheckIdle"); LeaveByTime(); Clean("with an offer of an update"); Assert(UpdateState() == "Closed" && !Shown("UpdateLayer") && Get("hiddenVault") is null, "the offer stays without the vault");
            Publish(150); Start(); Offer(); Install(); Pump(() => (long)Get("updateGot")! > 0, "no download"); Call("CheckIdle"); LeaveByTime(); Clean("during a download");
            Assert(UpdateState() == "Loading" && Shown("UpdateLayer") && closed == 0, "the download stopped with the vault: " + UpdateState()); Capture("update-closed");
            Pump(() => closed == 1, "the update did not end after the vault was closed"); Assert(questions == 0, "asked without a reason: " + asked); Ended();

            // Something typed: asked before the download. "Go back" leaves everything as it was.
            Publish(150); Start(); Call("SelectFolder", "otp"); Call("OtpAddClick", window, new RoutedEventArgs()); Control<TextBox>("OtpAddTitle").Text = "Набрано " + Secret; Offer();
            drop = false; int requests = server.Requests.Count; Install(); Assert(asked == unfinished && UpdateState() == "Closed" && Control<TextBox>("OtpAddTitle").Text == "Набрано " + Secret && server.Requests.Count == requests && closed == 0, "a form was given up without a question: " + asked);
            Offer(); drop = true; Install(); Pump(() => (long)Get("updateGot")! > 0, "no download"); Call("CheckIdle"); LeaveByTime(); Clean("during a download with a form"); Assert(Get("hiddenVault") is not null, "the form is lost");
            Pump(() => closed == 1, "the update did not end"); Assert(questions == 1, "asked twice about one form"); Ended();
            Enter(path); Assert(Control<TextBox>("OtpAddTitle").Text == "Набрано " + Secret, "the form did not come back"); Call("CloseOtpAdd");

            // The same with a text that is typed into the import of codes and not read yet.
            Publish(150); Start(); Call("SelectFolder", "otp"); Call("OpenOtpImport"); Call("ChooseImportWay", Enum.Parse(Get("importWay")!.GetType(), "Text")); Arrange();
            TextBox Box() => Parts<TextBox>(Control<Grid>("OtpImportOverlay")).Single(box => box.Tag as string == "text"); foreach (char letter in "otpauth://" + Secret) Box().AppendText(letter.ToString()); Offer();
            drop = false; requests = server.Requests.Count; Install(); Assert(asked == unfinished && UpdateState() == "Closed" && Box().Text == "otpauth://" + Secret && server.Requests.Count == requests && closed == 0, "a typed text was given up without a question: " + asked); Call("CloseOtpImport");

            // Edits that were hidden during the download: the program does not close over them.
            Publish(150); Start(); Offer(); Install(); Pump(() => (long)Get("updateGot")! > 0, "no download"); drop = false;
            Call("ShowItem", mail); Control<TextBox>("LoginField").Text = "fourth-" + Secret; Call("CheckIdle"); LeaveByTime(); Clean("during a download with an edit");
            Pump(() => questions == 1, "no question about the hidden edits"); Idle(); Assert(asked.StartsWith("Закрыть программу?|Несохранённые правки (1) пропадут.") && closed == 0, "the hidden edits: " + asked);
            Pump(() => !(bool)Get("busy")! && Get("updateCancel") is null, "the refused update did not end"); Assert(UpdateState() == "Closed" && !Shown("UpdateLayer"), "the window of the update stays"); Ended(); Enter(path); Assert(Pending() == 1, "the edit is lost"); Call("ClearPending"); Call("RefreshLists"); Call("ShowDraft");

            // ----- Format v1 -----
            Start(); Vault().Features = VaultFeatures.None; Call("RefreshLists"); Call("SelectFolder", "otp"); Call("OpenOtpImport"); Arrange();
            Assert(!(bool)Get("otpOpen")! && !Shown("OtpImportOverlay") && !Shown("BasketArea"), "v1 has the codes, an import or a basket");
            Call("SettingsClick", window, new RoutedEventArgs()); Arrange(); Assert(Seen(Control<StackPanel>("SettingsRows")).Contains("корзине") && Get("settingsDraft") is not null, "v1 does not show the setting of the basket"); Call("CloseSettings"); // It is grey there: FormatTests.
            Vault().Features = VaultFeatures.All; Call("RefreshLists"); Call("SelectFolder", "otp"); Arrange(); Assert((bool)Get("otpOpen")! && Shown("OtpImportButton") && Shown("BasketArea"), "the switches do not go back");
            Await((Task)Call("LockVault")!); Clean("closed at the end");
            Console.WriteLine("PASS WPF: where the parts meet (menu, translations, closing by time with the import, the basket, the size and an update, format v1)");
        }
        finally
        {
            Set("updateOffer", null); Call("CloseUpdate");
            foreach (var (name, value) in before) Set(name, value);
            Call("ShowUpdateMark"); Set("welcomePath", null); Set("closedAfterMinutes", 0); Call("UpdateWelcome");
        }
    }
}
