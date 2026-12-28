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

/// <summary>Closing and hiding the vault by time: the clock is set by the test, nothing waits and nothing is on the screen.</summary>
internal static class AutoCloseTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint what, nint data);
    private const string Secret = "Secret-Example-774", Edited = "Edited-Example-551";

    public static void Run(Window window, FrameworkElement view, string root, string password)
    {
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Closing by time: " + message); }
        object? Call(string name, params object?[] args) => window.GetType().GetMethods(Hidden).First(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(window, args);
        object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
        object? Property(string name) => window.GetType().GetProperty(name, Hidden)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
        T Control<T>(string name) => (T)window.FindName(name);
        void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        void Pump(Func<bool> done, string message) { for (var limit = DateTime.UtcNow.AddSeconds(60); !done() && DateTime.UtcNow < limit; Thread.Sleep(10)) Idle(); Assert(done(), message); }
        void Await(Task task) { Pump(() => task.IsCompleted, "a task did not end"); task.GetAwaiter().GetResult(); }
        IEnumerable<T> Parts<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is UIElement { Visibility: not Visibility.Visible }) continue;
                if (child is T match) yield return match;
                foreach (var nested in Parts<T>(child)) yield return nested;
            }
        }
        // Every element once. In a hidden part WPF keeps the drawings of removed rows until it is shown again: there only the elements themselves count.
        List<DependencyObject> All(DependencyObject from)
        {
            var found = new HashSet<DependencyObject>(); var next = new Stack<(DependencyObject Part, bool Seen)>([(from, true)]);
            while (next.TryPop(out var one))
            {
                var (part, seen) = one;
                if (!found.Add(part)) continue;
                seen &= part is not UIElement { Visibility: not Visibility.Visible };
                foreach (var child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>()) next.Push((child, seen));
                if (!seen || part is not Visual) continue;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(part); i++) next.Push((VisualTreeHelper.GetChild(part, i), true));
            }
            return [.. found];
        }
        static string Words(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;
        string Seen(DependencyObject? from = null) => string.Join("\n", Parts<TextBlock>(from ?? view).Select(Words));
        int width = 1000, height = 640;
        void Arrange() { for (int i = 0; i < 2; i++) { view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); Idle(); } }
        void Capture(string name)
        {
            Arrange(); FontFit.Look(view, "auto " + name, Arrange);
            int scale = char.IsDigit(name[0]) ? 2 : 1;
            var bitmap = new RenderTargetBitmap(width * scale, height * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32); var back = new DrawingVisual(); using (var draw = back.RenderOpen()) draw.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xFA, 0xFB, 0xF8)), null, new Rect(0, 0, width, height)); bitmap.Render(back); bitmap.Render(view);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(root, "auto-" + name + ".png")); encoder.Save(file);
        }
        void Click(ButtonBase button) { Assert(button.IsEnabled, "a click on a disabled button"); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Arrange(); }
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

        long now = 1_000_000; int others = 0; bool dialogUsed = false; bool? drop = null; string asked = ""; var errors = new List<string>();
        Set("idleClock", (Func<long>)(() => now)); Set("closeOtherWindows", (Action)(() => others++)); Set("systemDialogUsed", (Func<bool>)(() => dialogUsed));
        Set("confirmDropping", (Func<string, string, string, string, bool>)((title, message, accept, refuse) => { asked = $"{title}|{message}|{accept}|{refuse}"; return drop!.Value; }));
        var before = Get("reportError"); Set("reportError", (Action<string>)errors.Add);
        void Pass(double seconds) { Call("CheckIdle"); now += (long)(seconds * 1000); Call("CheckIdle"); }
        var kinds = window.GetType().GetNestedType("UserInput", BindingFlags.NonPublic)!;
        bool Use(string kind) => (bool)Call("UseProgram", Enum.Parse(kinds, kind))!;
        var warning = Control<Border>("IdleWarning"); var note = Control<Border>("ClosedNote"); var status = Control<TextBlock>("Status"); var typed = Control<PasswordBox>("RecentPassword");
        bool Warned() => warning.Visibility == Visibility.Visible;
        void Quarter(int minutes = 15) { Set("layout", ((WindowLayout)Get("layout")!) with { AutoCloseMinutes = minutes }); Call("CheckIdle"); }

        string path = Path.Combine(root, "demo-vault.kdbx"), mail = NewId(), notes = NewId();
        VaultSession New()
        {
            File.Delete(path);
            var made = TestVault.Create(path, password);
            made.SaveChanges(new() { Items = [new(mail, made.Folders[1].Id, ItemKind.Login, "Почта " + Secret, "login-" + Secret, "password-" + Secret, "https://example.com/" + Secret, "note-" + Secret),
                new(notes, made.Folders[2].Id, ItemKind.Text, "Файл " + Secret, Text: "# text-" + Secret + "\nвторая строка")], Codes = [NewCode()] });
            return made;
        }
        OtpChange NewCode() { string id = NewId(); return new(id, new(id, "Код " + Secret, "code-" + Secret, OtpKey.Parse("DEMODEMODEMODEMO"))); }
        void Start(VaultSession vault) { Set("layout", new WindowLayout { VersionInFileName = false }); Set("session", vault); Call("EnterWorkspace"); if ((bool)Get("compact")!) Call("SetCompact", false); Quarter(); Arrange(); }
        // Everything that could show or give back something of the vault: texts, tooltips, names, hidden parts too, and Ctrl+Z in every field.
        void Clean(string where)
        {
            Arrange();
            foreach (var part in All(view))
            {
                string words = string.Join("\n", part switch { TextBlock block => Words(block), TextBox box => box.Text, PasswordBox box => box.Password, _ => "" }, (part as FrameworkElement)?.ToolTip as string, System.Windows.Automation.AutomationProperties.GetName(part));
                Assert(!words.Contains(Secret) && !words.Contains(Edited) && !words.Contains("GEZD"), $"{where}: {(part as FrameworkElement)?.Name ?? part.GetType().Name} still has: {words}");
                if (part is TextBoxBase field) Assert(!field.CanUndo && !field.CanRedo, $"{where}: Ctrl+Z works in {field.Name}");
            }
            Assert(Get("session") is null && Get("draft") is null && Get("original") is null && (int)Property("PendingCount")! == 0 && Get("oldShown") is null, where + ": the window still has the vault");
        }

        Call("SetLanguage", 0);
        var first = New(); Start(first);
        // Off by default: nothing happens after years.
        Quarter(0); now += 1L << 40; Call("CheckIdle"); Assert(!Warned() && Get("session") == first && Use("Move"), "it works though it is turned off");

        // 1. The warning: 30 seconds before, counted down, taken back with the button, a key or the mouse.
        Quarter(); Call("ShowItem", mail); Pass(15 * 60 - 31); Assert(!Warned(), "warned too early");
        Pass(1); Capture("1-warning"); Assert(Warned() && Seen(warning).Contains("Хранилище закроется через 30 с") && Seen(warning).Contains("Не закрывать"), "the warning: " + Seen(warning));
        Pass(18); Assert(Seen(warning).Contains("12 с"), "the seconds do not run");
        Click(Control<Button>("IdleStay")); Assert(!Warned() && Get("session") == first && status.Text == "Хранилище открыто", "the button does not keep the vault open");
        Pass(15 * 60 - 10); Assert(Warned() && Use("Press") && !Warned(), "a key does not take the warning back");
        Pass(15 * 60 - 10); Use("Move"); Pass(1); Assert(Warned(), "the warning runs away from the mouse"); Use("WarningButton"); Assert(Warned(), "the button runs away from the click"); Pass(2.1); Assert(!Warned() && Get("session") == first, "the warning stays though the mouse was moved");
        Pass(14 * 60); Use("Move"); Pass(14 * 60); Assert(Get("session") == first && !Warned(), "moving the mouse is not a use");
        dialogUsed = true; Use("Move"); for (int i = 0; i < 12; i++) Pass(300); Assert(Get("session") == first, "using a dialog of Windows is not a use"); dialogUsed = false;

        // 2. Without edits: closed as with "Close vault", everything is gone.
        Control<TextBox>("TextField").AppendText("x"); Control<TextBox>("TextField").Undo(); Call("RevertClick", window, new RoutedEventArgs());
        Click(Control<Button>("ShowPassword")); Control<TextBox>("Search").Text = Secret[..6]; Arrange(); Assert(Seen().Contains(Secret), "the test shows no secret");
        byte[] file = File.ReadAllBytes(path);
        Pass(15 * 60); Capture("2-closed"); Clean("closed");
        Assert(note.Visibility == Visibility.Visible && Seen(note) == "Хранилище закрыто: вы не пользовались программой 15 минут" && Control<Grid>("Welcome").Visibility == Visibility.Visible && Control<UniformGrid>("WelcomeButtons").Visibility == Visibility.Visible && Control<TextBlock>("RecentName").Text == "demo-vault.kdbx" &&
            Control<TextBlock>("RecentOpenText").Text == "Открыть" && status.Text == "Хранилище закрыто" && Get("hiddenVault") is null && others == 1, "after closing: " + Seen());
        try { _ = first.Items; throw new Exception("open"); } catch (ObjectDisposedException) { }
        typed.Password = password; Await((Task)Call("OpenRecent")!); Assert(Get("session") is not null, "the vault does not open again");
        Await((Task)Call("LockVault")!); Arrange(); Assert(note.Visibility == Visibility.Collapsed, "closed by hand, and the start screen speaks about the time");

        // 3. With edits: hidden, nothing is saved, asked or lost. All kinds of edits.
        var second = New(); Start(second); string[] temporary = Directory.GetFileSystemEntries(root); file = File.ReadAllBytes(path);
        Call("ShowItem", mail); Arrange(); Control<PasswordBox>("PasswordField").Password = "password-" + Edited; Control<TextBox>("LoginField").Text = "login-" + Edited;
        Call("AddFolder", "Папка " + Edited, second.Folders[0].Id); Call("ShowItem", notes); Arrange(); Control<TextBox>("TextField").Text += "\n" + Edited;
        Call("AddTextClick", window, new RoutedEventArgs()); Arrange(); Control<TextBox>("TitleField").Text = "Новый " + Edited; string added = ((VaultItem)Get("draft")!).Id;
        var codes = (System.Collections.IDictionary)Get("pendingCodes")!; var code = second.Codes[0]; codes[code.Id] = ((OtpCode?, OtpCode?))(code with { Title = "Код " + Edited }, code); Call("UpdateSaveState"); Call("ShowItem", mail); Arrange();
        string Changes() => string.Join("\n", ((System.Collections.IEnumerable)Call("ListChanges", second)!).Cast<object>().Select(change => change.ToString()));
        int count = (int)Property("PendingCount")!; string changes = Changes(); Assert(count == 5, "the test has other edits: " + count);
        Pass(15 * 60 - 20); Capture("3-warning-edits"); Assert(Seen(warning).Contains("Хранилище скроется через 20 с") && Seen(warning).Contains("Не скрывать"), "the warning with edits: " + Seen(warning));
        Pass(20); Capture("4-hidden"); Clean("hidden");
        Assert(Seen(note) == "Хранилище скрыто: вы не пользовались программой 15 минут" && Control<TextBlock>("RecentEdits") is { Visibility: Visibility.Visible, Text: "Несохранённые правки (5) не пропали" } && Control<TextBlock>("RecentOpenText").Text == "Продолжить" &&
            Control<UniformGrid>("WelcomeButtons").Visibility == Visibility.Collapsed && Control<Button>("MenuButton").Visibility == Visibility.Collapsed && Control<TextBlock>("RecentInfo").Text == root && errors.Count == 0 && asked == "", "the hidden vault: " + Seen());
        Assert(File.ReadAllBytes(path).SequenceEqual(file) && Directory.GetFileSystemEntries(root).Except(temporary).All(name => name.EndsWith(".png") || name.EndsWith(WindowLayout.FileName)), "hiding wrote something to the disk: " + string.Join(", ", Directory.GetFileSystemEntries(root).Except(temporary)));
        Pass(1e6); Assert(Get("hiddenVault") is not null, "a hidden vault does not stay");
        // Keys and buttons of the open vault do nothing now; a wrong password neither.
        Await((Task)Call("SaveChanges", new object?[] { null })!); Await((Task)Call("LockVault")!); Assert(Get("hiddenVault") is not null && File.ReadAllBytes(path).SequenceEqual(file), "saving or closing reached the hidden vault");
        File.Move(path, path + ".away"); Call("UpdateWelcome"); Arrange(); Assert(Control<DockPanel>("RecentPasswordRow").Visibility == Visibility.Visible, "without the file the edits cannot be reached");
        typed.Password = password + "x"; Await((Task)Call("OpenRecent")!); Assert(errors is ["Неверный главный пароль"] && Get("session") is null && typed.Password == "" && Get("hiddenVault") is not null, "a wrong password: " + string.Join(", ", errors));
        typed.Password = ""; Await((Task)Call("OpenRecent")!); Assert(Get("session") is null, "an empty password opens the vault");
        typed.Password = password; Await((Task)Call("OpenRecent")!); Capture("5-resumed"); File.Move(path + ".away", path);
        Assert(Get("session") == second && Get("hiddenVault") is null && (int)Property("PendingCount")! == count && Changes() == changes && status.Text == "Хранилище открыто. Правки ещё не сохранены", "the edits did not come back: " + Changes());
        Assert(((VaultItem)Get("draft")!).Id == mail && Control<PasswordBox>("PasswordField").Password == "password-" + Edited && Control<TextBox>("LoginField").Text == "login-" + Edited && Control<PasswordBox>("PasswordField").Visibility == Visibility.Visible && Control<Button>("MenuButton").Visibility == Visibility.Visible, "the open entry did not come back: " + Control<TextBox>("LoginField").Text + " " + Control<PasswordBox>("PasswordField").Visibility + " " + Control<Button>("MenuButton").Visibility + " " + (Get("draft") as VaultItem)?.Title);
        Await((Task)Call("SaveChanges", new object?[] { null })!);
        using (var check = VaultSession.Open(path, password)) Assert(check.GetItem(mail).Password == "password-" + Edited && check.GetItem(notes).Text.EndsWith(Edited) && check.GetItem(added).Title == "Новый " + Edited && check.Folders.Any(folder => folder.Name == "Папка " + Edited) && check.Codes[0].Title == "Код " + Edited, "the edits were not saved after coming back");

        // Deleted things, returned to the section with the codes; twice in a row.
        Call("ShowItem", notes); Call("DeleteOpenItem"); Call("OpenOtpSection"); Arrange();
        for (int round = 0; round < 2; round++)
        {
            Pass(15 * 60); Clean("hidden again"); Assert((int)hiddenEdits() == 1, "the deleted file is not among the edits"); typed.Password = password; Await((Task)Call("OpenRecent")!); Arrange();
            Assert((bool)Get("otpOpen")! && (int)Property("PendingCount")! == 1 && ((System.Collections.IDictionary)Get("deletedItems")!).Contains(notes), "the section with the codes or the deleted file did not come back");
        }
        object hiddenEdits() { object hidden = Get("hiddenVault")!, edits = hidden.GetType().GetProperty("Edits")!.GetValue(hidden)!; return edits.GetType().GetProperty("Count")!.GetValue(edits)!; }

        // Closing the program with a hidden vault asks; "go back" keeps everything.
        Pass(15 * 60); drop = false; var closing = new System.ComponentModel.CancelEventArgs(); Call("OnClosing", window, closing); Pump(() => !(bool)Get("closePending")!, "the question did not end");
        Assert(closing.Cancel && asked == "Закрыть программу?|Несохранённые правки (1) пропадут. Чтобы их сохранить, вернитесь и введите главный пароль.|Закрыть без сохранения|Вернуться" && Get("hiddenVault") is not null && !(bool)Get("allowClose")!, "closing the program: " + asked);
        typed.Password = password; Await((Task)Call("OpenRecent")!); Call("LeaveOtpSection"); ((System.Collections.IDictionary)Get("deletedItems")!).Clear(); Call("RefreshLists"); Call("UpdateSaveState");

        // The computer slept: at waking up the vault is closed at once, and the first key does not reach it.
        Call("ShowItem", mail); Pass(60); now += 9 * 3600_000L; Assert(!Use("Press") && !Use("Move"), "the first key after a sleep keeps the vault open"); Call("CheckIdle"); Clean("after a sleep"); Assert(!Warned(), "a warning after a sleep");
        var third = VaultSession.Open(path, password); Start(third);
        // While something works the vault stays, and is closed right after it.
        Set("busy", true); Pass(3600); Assert(Get("session") == third && !Warned(), "the vault was closed in the middle of an operation"); Set("busy", false); Pass(1); Clean("after an operation");

        // Open windows, the settings with an unanswered question, the history, a former version, a typed code.
        var fourth = VaultSession.Open(path, password); Start(fourth); Call("ShowItem", mail); others = 0;
        Call("SettingsClick", window, new RoutedEventArgs()); Arrange(); var rows = Control<StackPanel>("SettingsRows");
        ToggleButton Choice(int index) => Parts<ToggleButton>(rows).First(button => Equals(button.Tag, "idle" + index));
        Click(Choice(2)); Choice(2).BringIntoView(); Arrange(); Capture("6-settings-hour"); Assert(Seen(rows).Contains("Безопасность") && Seen(rows).Contains("Через 1 час понадобится снова ввести главный пароль"), "the setting: " + Seen(rows));
        var leaving = (Task<bool>)Call("LockVault")!; Arrange(); Assert(!leaving.IsCompleted, "the settings do not ask");
        Pass(15 * 60); Clean("with the settings open"); Await(leaving); Assert(!leaving.Result && others == 1 && Control<Grid>("SettingsOverlay").Visibility == Visibility.Collapsed && ((WindowLayout)Get("layout")!).AutoCloseMinutes == 15, "the settings stay open or were applied");
        typed.Password = password; Await((Task)Call("OpenRecent")!); Arrange(); Assert(Get("session") == fourth && Choice(2).IsChecked == true && ((WindowLayout)Get("layout")!).AutoCloseMinutes == 15, "the choices that were not applied did not come back"); Call("CloseSettings"); Await((Task)Call("LockVault")!);
        Start(VaultSession.Open(path, password)); Call("ShowItem", mail); Click(Control<Button>("HistoryButton")); Arrange(); Pass(15 * 60); Clean("with the history open");

        // Forms that are not finished: the vault is hidden for them too, they are seen nowhere and come back with the password.
        var fifth = VaultSession.Open(path, password); Start(fifth); file = File.ReadAllBytes(path); OtpCode code5 = fifth.Codes[0]; string key = "GEZDGNBVGY3TQOJQ";
        void Form(string what, Action fill, Func<bool> back)
        {
            fill(); Arrange(); Assert(back(), what + ": the test did not fill the form"); Pass(15 * 60 - 10); Assert(Seen(warning).Contains("Хранилище скроется"), what + ": the warning speaks about closing"); Pass(10); Clean(what);
            Assert(Get("hiddenVault") is not null && (int)hiddenEdits() == 0 && Seen(note).StartsWith("Хранилище скрыто") && Control<TextBlock>("RecentEdits").Visibility == Visibility.Collapsed && window.Title == "easy-pass-vault" && File.ReadAllBytes(path).SequenceEqual(file), what + ": it was closed, counted as an edit or shown");
            typed.Password = password + "?"; Await((Task)Call("OpenRecent")!); Assert(Get("hiddenVault") is not null && Get("session") is null, what + ": a wrong password"); Clean(what + ", wrong password");
            drop = false; Call("OnClosing", window, new System.ComponentModel.CancelEventArgs()); Pump(() => !(bool)Get("closePending")!, "the question did not end"); Assert(asked == "Закрыть программу?|Введённое, но не добавленное пропадёт.|Закрыть без сохранения|Вернуться", what + ": the question: " + asked);
            typed.Password = password; Await((Task)Call("OpenRecent")!); Arrange(); Assert(Get("session") == fifth && back() && (int)Property("PendingCount")! == 0 && status.Text == "Хранилище открыто", what + ": the form did not come back");
        }
        string Text(string name) => Control<TextBox>(name).Text;
        Call("OpenOtpSection"); Arrange();
        Form("the row for a code", () => { Click(Control<Button>("OtpAddButton")); Control<TextBox>("OtpAddTitle").Text = Edited; Control<TextBox>("OtpAddKey").Text = key; }, () => (bool)Property("OtpAdding")! && Text("OtpAddTitle") == Edited && Text("OtpAddKey") == key);
        Capture("7-form-back"); Click(Control<Button>("OtpAddCancel"));
        var modes = window.GetType().GetNestedType("OtpDialogMode", BindingFlags.NonPublic)!; object Mode(string name) => Enum.Parse(modes, name);
        Form("renaming a code", () => { Call("OpenOtpDialog", Mode("Rename"), code5); Control<TextBox>("OtpDialogTitle").Text = Edited; }, () => Equals(Get("otpDialog"), Mode("Rename")) && Text("OtpDialogTitle") == Edited && Text("OtpDialogLogin") == code5.Login); Call("CloseOtpDialog");
        var foundCode = OtpInput.Parse($"otpauth://totp/{Edited}:a@example.com?secret={key}");
        Form("a code from a picture", () => Call("ShowFoundCode", foundCode), () => Equals(Get("otpDialog"), Mode("Found")) && ReferenceEquals(Get("otpFound"), foundCode)); Call("CloseOtpDialog");
        Call("SetCompact", true); Form("the window for a code", () => { Call("OpenOtpDialog", Mode("Add"), null); Control<TextBox>("OtpDialogLogin").Text = Edited; Control<TextBox>("OtpDialogKey").Text = "GEZD"; }, () => Equals(Get("otpDialog"), Mode("Add")) && Text("OtpDialogLogin") == Edited && Text("OtpDialogKey") == "GEZD"); Call("CloseOtpDialog"); Call("SetCompact", false);
        // An empty form is no reason to hide.
        Call("LeaveOtpSection"); Call("ShowItem", mail); Arrange();
        Form("a date that is not typed to the end", () => Control<TextBox>("ExpiryField").Text = "31.12.2", () => Text("ExpiryField") == "31.12.2"); Call("ShowEntryDate");
        bool DateWindow(string date) => Control<Canvas>("ExpiryOverlay").Visibility == Visibility.Visible && Text("ExpiryInput") == date;
        Form("the date window of an entry", () => { Call("ExpiryCalendarClick", window, new RoutedEventArgs()); Control<TextBox>("ExpiryInput").Text = "05.06.2031"; }, () => DateWindow("05.06.2031")); Call("CloseExpiry");
        Call("ShowItem", notes is var none && fifth.Items.Any(item => item.Id == none) ? none : added); Arrange(); Control<TextBox>("TextField").Text = "строка один\nстрока два"; Await((Task)Call("SaveChanges", new object?[] { null })!); file = File.ReadAllBytes(path);
        Form("the date window of a line", () => { Call("OpenLineExpiry", new int[] { 12 }); Control<TextBox>("ExpiryInput").Text = "07.08.20"; }, () => DateWindow("07.08.20") && ((IReadOnlyList<int>)Get("expiryLines")!).SequenceEqual([12])); Call("CloseExpiry");
        Call("OpenOtpSection"); Arrange(); Click(Control<Button>("OtpAddButton")); Pass(15 * 60); Clean("with an empty form"); Assert(Get("hiddenVault") is null && Seen(note).StartsWith("Хранилище закрыто"), "an empty form keeps the vault in the memory");

        // Applying the setting: from that moment, and off again.
        Start(VaultSession.Open(path, password)); Quarter(0); Call("SettingsClick", window, new RoutedEventArgs()); Arrange(); Assert(!Seen(rows).Contains("понадобится снова"), "the hint is shown though it is off"); Choice(0).BringIntoView(); Arrange(); Capture("6-settings-off");
        Click(Choice(1)); Capture("6-settings-quarter"); Click(Control<Button>("SettingsApply")); now += 14 * 60_000; Call("CheckIdle"); Assert(((WindowLayout)Get("layout")!).AutoCloseMinutes == 15 && Get("session") is not null, "applying the setting"); Call("CloseSettings");
        Pass(15 * 60); Clean("after applying the setting");

        // The same through WPF itself: keys and the mouse as they come to the program, and the messages of Windows to its window, which is never shown.
        var real = VaultSession.Open(path, password); Start(real); Call("ShowItem", mail); Arrange();
        var source = new OffscreenSource { RootVisual = view }; Point? mouse = new(10, 10); Set("mousePlace", (Func<Point?>)(() => mouse));
        void Key(Key key, RoutedEvent what) { InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = what }); Idle(); }
        void Move() { InputManager.Current.ProcessInput(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.PreviewMouseMoveEvent }); Idle(); }
        Pass(0); Move(); Pass(14 * 60); Move(); Pass(50); Assert(Warned(), "a mouse that stands still counts as a use"); mouse = new(11, 10); Move(); Pass(5); Assert(!Warned() && Get("session") == real, "moving the mouse is not seen");
        Pass(14 * 60); Key(System.Windows.Input.Key.F24, Keyboard.PreviewKeyUpEvent); Pass(40); Assert(Warned(), "a released key counts as a use"); Key(System.Windows.Input.Key.F24, Keyboard.PreviewKeyDownEvent); Assert(!Warned(), "a key is not seen");
        now += 20 * 60_000; Key(System.Windows.Input.Key.F24, Keyboard.PreviewKeyDownEvent); Pump(() => Get("session") is null, "a key after the time does not close the vault"); Clean("after a late key");

        var shownBefore = Get("shown"); nint handle = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle(); Assert(!window.IsVisible, "the window is on the screen");
        Start(VaultSession.Open(path, password)); int closed = 0; var preview = new Window { Owner = window }; preview.Closed += (_, _) => closed++;
        Set("closeOtherWindows", (Action)(() => Call("CloseOtherWindows"))); now += 16 * 60_000;
        SendMessage(handle, 0x0218, 7, 0); Pump(() => Get("session") is null, "waking up does not close the vault"); Assert(closed == 1 && window.OwnedWindows.Count == 0, "the preview of an attachment stays open"); Clean("after waking up");
        // The question for the name of a folder: the typed name is asked for again. A name that was not touched is no reason to hide.
        var sixth = VaultSession.Open(path, password); Start(sixth); var questions = new List<string>(); string? answer = "Папка " + Edited; bool during = true; Func<Window, bool?> show = question =>
        {
            var field = (TextBox)question.GetType().GetField("text", Hidden)!.GetValue(question)!; questions.Add(field.Text); if (answer is not null) field.Text = answer;
            if (during) { Pass(15 * 60); return null; }
            return true;
        };
        var showPrompt = window.GetType().GetField("showPrompt", Hidden)!; var argument = System.Linq.Expressions.Expression.Parameter(showPrompt.FieldType.GetGenericArguments()[0]);
        showPrompt.SetValue(window, System.Linq.Expressions.Expression.Lambda(showPrompt.FieldType, System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(show), argument), argument).Compile());
        Call("AddFolderClick", window, new RoutedEventArgs()); Clean("with the name of a new folder"); Assert(Get("hiddenVault") is not null && (int)hiddenEdits() == 0, "a typed name does not hide the vault");
        during = false; answer = null; typed.Password = password; Await((Task)Call("OpenRecent")!); Pump(() => questions.Count == 2, "the name is not asked for again"); Arrange();
        Assert(questions[1] == "Папка " + Edited && (int)Property("PendingCount")! == 1, "the typed name did not come back: " + string.Join("|", questions));
        string folder6 = sixth.Folders[1].Id; Call("ClearPending"); Call("RefreshLists"); Call("SelectFolder", folder6); during = true; answer = Edited; questions.Clear(); Call("RenameFolderClick", window, new RoutedEventArgs()); Clean("with another name of a folder");
        during = false; answer = null; typed.Password = password; Await((Task)Call("OpenRecent")!); Pump(() => questions.Count == 2, "the other name is not asked for again"); Assert(questions[1] == Edited && ((System.Collections.IDictionary)Get("pendingFolders")!).Contains(folder6), "the other name did not come back");
        Call("ClearPending"); Call("RefreshLists"); during = true; Call("RenameFolderClick", window, new RoutedEventArgs()); Clean("with an untouched name"); Assert(Get("hiddenVault") is null, "an untouched name keeps the vault in the memory");
        Set("shown", shownBefore);

        // 8. No vault is open, but there is something to protect: decrypted copies on the screen of a damaged file, a typed password.
        Await((Task)Call("LockVault")!); Set("welcomePath", null); string own = Path.Combine(root, "damaged"); Directory.CreateDirectory(own); string broken = Path.Combine(own, "demo-damaged.kdbx");
        using (var made = TestVault.Create(broken, password)) for (int n = 0; n < 2; n++) made.SaveChanges(new() { Items = [new(mail, made.Folders[1].Id, ItemKind.Login, "Почта " + Secret, "login-" + n + Secret)] }, new SaveOptions { PastFiles = 3 });
        byte[] whole = File.ReadAllBytes(broken), bad = [.. whole]; bad[^300] ^= 1; File.WriteAllBytes(broken, bad);
        VaultSession[] Copies() => Get("damagedVault") is { } shown ? [.. (IEnumerable<VaultSession>)shown.GetType().GetProperty("Past")!.GetValue(shown)!] : [];
        void OpenDamaged(string what) { Await((Task)Call("OpenVault", broken, password)!); Call("CheckIdle"); Arrange(); Assert(Get("session") is null && Copies().Length > 0 && Control<ScrollViewer>("DamagedPane").Visibility == Visibility.Visible, what + ": the screen with the copies is not open"); }
        bool Gone(VaultSession copy) { try { _ = copy.Items; return false; } catch (ObjectDisposedException) { return true; } }
        void ClosedCopies(VaultSession[] copies, string what)
        {
            Clean(what); Assert(Get("damagedVault") is null && copies.All(Gone), what + ": the copies stay decrypted"); Assert(Control<ScrollViewer>("DamagedPane").Visibility == Visibility.Collapsed && Control<StackPanel>("DamagedRows").Children.Count == 0, what + ": the screen stays");
            Assert(Control<Grid>("Welcome").Visibility == Visibility.Visible && Control<DockPanel>("RecentPasswordRow").Visibility == Visibility.Visible && Control<TextBlock>("RecentName").Text == "demo-damaged.kdbx" && typed.Password == "" && Seen(note) == "Хранилище закрыто: вы не пользовались программой 15 минут" && status.Text == "Хранилище закрыто" && !Warned(), what + ": the start screen: " + Seen());
        }
        // Turned off: nothing happens. Turned on: the warning, the button, the end.
        Set("layout", new WindowLayout { VersionInFileName = false }); OpenDamaged("turned off"); Pass(3 * 24 * 3600.0); Assert(Copies().Length > 0 && !Warned(), "the setting is off, and the screen was closed");
        Quarter(); Pass(15 * 60 - 31); Assert(!Warned(), "the copies: warned too early"); Pass(1); Capture("8-damaged-warning"); Assert(Warned() && Seen(warning).Contains("Хранилище закроется через 30 с") && Seen(warning).Contains("Не закрывать"), "the copies: the warning: " + Seen(warning));
        Click(Control<Button>("IdleStay")); Assert(!Warned() && Copies().Length > 0 && status.Text == "", "the copies: the button: " + status.Text); Pass(14 * 60); Use("Press"); Pass(14 * 60); Assert(Copies().Length > 0, "the copies: a key is not a use");
        var copies = Copies(); Pass(60); Capture("8-damaged-closed"); ClosedCopies(copies, "the damaged file");
        // Only the password opens them again; then the time runs anew, for the chosen copy as for any vault.
        OpenDamaged("again"); Pass(14 * 60); Call("OpenPastVersion", Copies()[0]); Pass(14 * 60); Assert(Get("session") is not null, "the time of the screen went on for the opened copy"); Pass(60); Clean("the opened copy"); Assert(Get("hiddenVault") is null, "the opened copy was not closed");
        // The computer slept: a click does not reach the copies. Something is running: it ends first.
        OpenDamaged("sleep"); copies = Copies(); now += 8 * 3600_000L; Assert(!Use("Press"), "a late click opens a copy"); Call("CheckIdle"); ClosedCopies(copies, "after a sleep");
        OpenDamaged("busy"); copies = Copies(); Set("busy", true); Pass(20 * 60); Assert(Copies().Length > 0 && !Warned(), "closed in the middle of an operation"); Set("busy", false); Call("CheckIdle"); ClosedCopies(copies, "after an operation");
        // Closed by hand: no words about the time.
        OpenDamaged("by hand"); copies = Copies(); Click(Control<Button>("DamagedPassword")); Assert(copies.All(Gone) && note.Visibility == Visibility.Collapsed, "closed by hand, and the start screen speaks about the time");
        // A save that was interrupted: the same screen with the two whole parts of the file.
        string part = broken + "." + Guid.NewGuid().ToString("N") + ".tmp"; File.WriteAllBytes(part, whole); File.Move(Directory.GetFiles(own, "*_v2.kdbx").Single(), part + ".old.tmp"); File.Delete(broken);
        OpenDamaged("an interrupted save"); Assert(Seen().Contains("Сохранение файла demo-damaged.kdbx прервалось"), "not the screen of an interrupted save: " + Seen()); copies = Copies(); string[] parts = Directory.GetFiles(own).Order().ToArray(); Pass(15 * 60 - 20); Assert(Warned(), "an interrupted save: no warning"); Pass(20); ClosedCopies(copies, "an interrupted save"); Assert(parts.SequenceEqual(Directory.GetFiles(own).Order()), "closing by time changed the files");

        // A master password that is typed and not sent: cleared without a word, also over a hidden vault, which stays.
        Set("welcomePath", path); Call("UpdateWelcome"); Quarter(0); typed.Password = "Typed-" + Secret; Pass(3 * 24 * 3600.0); Assert(typed.Password.Length > 0, "the setting is off, and the password was cleared");
        Quarter(); Pass(14 * 60); Use("Press"); Pass(15 * 60 - 10); Assert(typed.Password.Length > 0 && !Warned(), "a typed password: cleared too early, or with a warning"); Pass(10); Assert(typed.Password == "" && Control<TextBlock>("RecentPasswordHint").Visibility == Visibility.Visible, "a typed password stays"); Clean("a typed password");
        typed.Password = "Typed-" + Secret; Call("CheckIdle"); now += 8 * 3600_000L; Assert(!Use("Press"), "Enter after a sleep sends the password"); Call("CheckIdle"); Assert(typed.Password == "", "a typed password stays after a sleep");
        Start(VaultSession.Open(path, password)); Call("ShowItem", mail); Arrange(); Control<TextBox>("LoginField").Text = Edited; Pass(15 * 60); var kept = Get("hiddenVault"); Assert(kept is not null, "not hidden"); typed.Password = "Typed-" + Secret; Pass(15 * 60); Assert(typed.Password == "" && ReferenceEquals(Get("hiddenVault"), kept), "a password typed over a hidden vault"); typed.Password = password; Await((Task)Call("OpenRecent")!); Assert(((VaultItem)Get("draft")!).Login == Edited, "the hidden vault is lost"); Call("ClearPending"); Await((Task)Call("LockVault")!);
        // The windows that ask for a password: opening a file and creating a vault. The fields are cleared, the window stays.
        foreach (bool creating in new[] { false, true })
        {
            int shows = 0;
            bool? Typing(object prompt)
            {
                shows++; PasswordBox Field(string name) => (PasswordBox)prompt.GetType().GetField(name, Hidden)!.GetValue(prompt)!; string both = "Typed-" + Secret;
                Field("password").Password = both; if (creating) Field("repeat").Password = both; Quarter(0); Pass(3 * 24 * 3600.0); Assert(Field("password").Password == both, "the setting is off, and the window was cleared");
                Quarter(); Pass(15 * 60 - 1); Assert(Field("password").Password == both && !Warned(), "the window: cleared too early, or with a warning"); Pass(1); Assert(Field("password").Password == "" && Field("repeat").Password == "", "a password stays in the window");
                Field("password").Password = both; Pass(60); Assert(Field("password").Password == both, "a password typed again is cleared at once"); return true;
            }
            var typing = (Func<object, bool?>)Typing; showPrompt.SetValue(window, System.Linq.Expressions.Expression.Lambda(showPrompt.FieldType, System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(typing), argument), argument).Compile());
            Assert((string?)Call("Prompt", "Хранилище", "Пароль", true, creating, "", "", null) == "Typed-" + Secret && shows == 1 && Get("openSecret") is null, "the window for a password does not give it back"); Call("CheckIdle"); Assert((int)Get("idle")!.GetType().GetProperty("Minutes")!.GetValue(Get("idle"))! == 0, "the time runs with nothing to protect");
        }
        Set("closedAfterMinutes", 0); Call("UpdateWelcome");

        // 9. A text typed into the import of codes and not read yet is an unfinished form.
        const string link = "otpauth://totp/Shop:" + Secret + "?secret=GEZDGNBVGY3TQOJQ"; string? lost = null;
        TextBox Box() => Parts<TextBox>(Control<Grid>("OtpImportOverlay")).Single(box => box.Tag as string == "text");
        bool Importing() => Control<Grid>("OtpImportOverlay").Visibility == Visibility.Visible;
        Button Tagged(string tag) => Parts<Button>(Control<Grid>("OtpImportOverlay")).Single(button => button.Tag as string == tag);
        void Way(string way) { Call("ChooseImportWay", Enum.Parse(Get("importWay")!.GetType(), way)); Arrange(); }
        void Type(string text) { foreach (char letter in text) Box().AppendText(letter.ToString()); Arrange(); } // As by hand: a longer piece at once is a pasted text, and it is read.
        void Import(string text) { if (Get("session") is null) Start(VaultSession.Open(path, password)); Call("SelectFolder", "otp"); if (!Importing()) Call("OpenOtpImport"); Way("Text"); Type(text); }
        int Codes() => ((Array)Property("ImportChosen")!).Length;
        Import(link); Assert(Box().Text == link && Codes() == 0, "the test has no unread text"); Pass(15 * 60 - 30); Assert(Seen(warning).Contains("Хранилище скроется через 30 с"), "the import: the warning: " + Seen(warning)); Capture("9-import-warning");
        Pass(30); Capture("9-import-hidden"); Clean("hidden with a typed text"); Assert(Get("hiddenVault") is not null && Get("importText") as string == "" && note.Visibility == Visibility.Visible, "a typed text does not hide the vault");
        // Closing the program over it asks; with the password the window comes back with the same text, and the text can be finished.
        drop = false; asked = ""; Assert(!(bool)Call("MayDropHidden")! && asked == "Закрыть программу?|Введённое, но не добавленное пропадёт.|Закрыть без сохранения|Вернуться", "the question about the hidden text: " + asked);
        typed.Password = password; Await((Task)Call("OpenRecent")!); Arrange(); Capture("9-import-back"); Assert(Importing() && Box().Text == link && Box().CaretIndex == link.Length && !Box().CanUndo && Codes() == 0 && Get("hiddenVault") is null, "the typed text did not come back");
        // The window is drawn anew: another size, another language, another way and back, a warning about something else. Nothing typed is lost.
        Call("RefreshImport"); Arrange(); Assert(Box().Text == link, "lost with the size of the window"); Call("SetLanguage", 1); Arrange(); Assert(Box().Text == link, "lost with the language"); Call("SetLanguage", 0); Way("Picture"); Way("Text"); Assert(Box().Text == link, "lost with another way"); Call("ShowImportError", "Не удалось прочитать файл"); Arrange(); Assert(Box().Text == link, "lost with a file that cannot be read");
        // The cross, Esc and closing the vault or the program ask the same; "Go back" keeps the text.
        const string question = "Введённое, но не добавленное пропадёт.";
        foreach (string from in new[] { "LeaveOtpImport", "MayLeave", "LockVault" })
        {
            var answer9 = (Task)Call(from)!; Arrange(); string words = Seen(Control<Grid>("OtpImportOverlay")); if (from == "LeaveOtpImport") Capture("9-import-question");
            Assert(!answer9.IsCompleted && words.Contains("Закрыть без сохранения?") && words.Contains(question) && !words.Contains("Прочитанные коды"), from + ": no question about the typed text: " + words);
            Click(Tagged("back")); Pump(() => answer9.IsCompleted, from + " waits"); Assert(Importing() && Box().Text == link && Get("session") is not null, from + ": going back loses the text");
        }
        // An open question does not stand in the way of the time.
        lost = null; var closing9 = (Task)Call("LockVault")!; Arrange(); Pass(15 * 60); Pump(() => closing9.IsCompleted, "closing the vault still waits"); Clean("with a question about the text"); Assert(Get("hiddenVault") is not null, "a question about the text loses it"); typed.Password = password; Await((Task)Call("OpenRecent")!); Arrange(); Assert(Box().Text == link, "the text is lost with the question");
        // Read codes and a typed text: both are named, both come back.
        Call("ReadImportText", "otpauth://totp/Bank:" + Secret + "?secret=BANKDEMOBANKDEMO&issuer=Bank"); Arrange(); Assert(Codes() == 1 && Box().Text == link, "a text pasted past the field takes the typed one away"); _ = Call("LeaveOtpImport"); Arrange(); lost = Seen(Control<Grid>("OtpImportOverlay")); Assert(lost.Contains(question) && lost.Contains("Прочитанные коды (1) в хранилище не попадут."), "the question about both: " + lost); Capture("9-import-both"); Click(Tagged("back"));
        Pass(15 * 60); Clean("hidden with codes and a text"); typed.Password = password; Await((Task)Call("OpenRecent")!); Arrange(); Assert(Codes() == 1 && Box().Text == link, "codes and a text did not come back together");
        // The text is finished after the return: it is read, and then it is gone from the field and from the memory of the window.
        Type("\n\n"); Pump(() => Codes() == 2, "the finished text is not read"); Arrange(); Assert(Box().Text == "" && Get("importText") as string == "", "a read text stays in the field");
        _ = Call("LeaveOtpImport"); Arrange(); Click(Tagged("leave")); Assert(!Importing(), "the import does not close");
        // Another way is chosen: the text still counts. Given up: nothing of it is left.
        Import(link); Way("Picture"); _ = Call("LeaveOtpImport"); Arrange(); Assert(Seen(Control<Grid>("OtpImportOverlay")).Contains(question), "the text is forgotten with another way"); Click(Tagged("leave")); Assert(!Importing() && Get("importText") as string == "", "the text given up stays"); Import(""); Assert(Box().Text == "", "the text given up comes back");
        // Spaces, empty lines and the hint of the field are not a text.
        Type("  \n \n"); Assert(!(bool)Property("ImportWaits")!, "spaces are a text"); Await((Task)Call("LeaveOtpImport")!); Assert(!Importing(), "asked about spaces"); Import(" "); Pass(15 * 60); Clean("with spaces"); Assert(Get("hiddenVault") is null, "spaces keep the vault in the memory");
        Import(""); Pass(15 * 60); Assert(Get("session") is null && Get("hiddenVault") is null, "an empty field keeps the vault in the memory");
        // Turned off: the text stays where it is.
        Import(link); Quarter(0); Pass(3 * 24 * 3600.0); Assert(Get("session") is not null && Box().Text == link, "the setting is off"); Call("CloseOtpImport"); Await((Task)Call("LockVault")!); Set("closedAfterMinutes", 0); Call("UpdateWelcome");

        // Every language, wide and narrow: closed, hidden, both warnings, the setting.
        Start(VaultSession.Open(path, password));
        foreach (bool narrow in new[] { false, true })
            for (int language = 0; language < 10; language++)
            {
                string name = (narrow ? "narrow-" : "wide-") + language;
                (width, height) = narrow ? (420, 520) : (950, 640);
                void Whole(DependencyObject from, string what)
                {
                    Arrange();
                    // The buttons of the languages have their own names in every language.
                    var languages = Parts<UserControl>(from).Where(part => part.GetType().Name == "LanguagePicker").SelectMany(Parts<TextBlock>).ToHashSet();
                    foreach (var block in Parts<TextBlock>(from).Where(block => block.ActualWidth > 0 && !languages.Contains(block)))
                    {
                        string words = Words(block); var place = block.TransformToAncestor(view).TransformBounds(new Rect(block.RenderSize));
                        Assert(language == 0 || !words.Any(c => c is >= 'А' and <= 'я') || words.Contains("Example"), $"{name} {what}: not translated: {words}");
                        Assert(place.Left >= -0.5 && place.Right <= width + 0.5 && place.Bottom <= height + 0.5, $"{name} {what}: outside of the window: {words}");
                    }
                }
                Call("SetLanguage", language); Call("SetCompact", narrow); (width, height) = narrow ? (420, 520) : (950, 640);
                Quarter(480); Pass(480 * 60 - 30); Whole(warning, "warning"); Capture(name + "-warning"); Use("Press");
                Quarter(); Call("ShowItem", mail); Arrange(); Control<TextBox>("LoginField").Text = "login-" + Edited + language + narrow;
                Pass(15 * 60 - 30); Whole(warning, "warning with edits"); Capture(name + "-warning-edits"); Pass(30); Whole(Control<Grid>("Welcome"), "hidden"); Capture(name + "-hidden");
                // The other start screen without opening the vault again: that takes a second each time.
                var aside = Get("hiddenVault"); Set("hiddenVault", null); Set("closedAfterMinutes", 480); Call("UpdateWelcome"); Whole(Control<Grid>("Welcome"), "closed"); Capture(name + "-closed"); Set("hiddenVault", aside); Call("UpdateWelcome");
                typed.Password = password; Await((Task)Call("OpenRecent")!); Call("SettingsClick", window, new RoutedEventArgs()); Arrange(); Click(Choice(4)); Choice(4).BringIntoView(); Arrange(); Capture(name + "-settings");
                foreach (var button in Parts<ToggleButton>(rows).Where(button => (button.Tag as string)?.StartsWith("idle") == true)) Assert(button.TranslatePoint(new Point(button.ActualWidth, 0), view).X <= width, name + ": a choice of the setting is outside");
                Call("CloseSettings"); Call("ClearPending"); Call("ShowItem", mail); Call("UpdateSaveState");
            }
        Await((Task)Call("LockVault")!);
        Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false);
        Set("layout", new WindowLayout { VersionInFileName = false }); Call("CheckIdle"); Set("reportError", before);
        Console.WriteLine("PASS WPF: closing by time (warning, closed, hidden with edits, wrong password, sleep, operations, settings, copies of a damaged file, typed passwords, a text in the import, 10 languages, narrow window)");
    }
}
