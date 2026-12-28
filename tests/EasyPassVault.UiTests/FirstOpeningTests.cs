using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;
using Expression = System.Linq.Expressions.Expression;

/// <summary>Making a vault: the folder, the name, the password. Then what is told when a vault is opened for the first time. Nothing appears on the screen, everything is made up.</summary>
internal sealed class FirstOpeningTests(Window window, FrameworkElement view, string root, string password)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception("First opening: " + message); }
    private object? Call(string name, params object?[] args) => window.GetType().GetMethods(Hidden).First(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(window, args);
    private object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    private void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    private T Control<T>(string name) => (T)window.FindName(name);
    private static object? Of(object target, string field) => target.GetType().GetField(field, Hidden)!.GetValue(target);
    private static object? Its(object target, string property) => target.GetType().GetProperty(property, Hidden)!.GetValue(target);
    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    private static void Until(Func<bool> done, string what) { for (var watch = System.Diagnostics.Stopwatch.StartNew(); !done(); Thread.Sleep(5)) { Idle(); Assert(watch.Elapsed.TotalSeconds < 60, "waited too long for " + what); } Idle(); }
    private static void Await(Task task) { Until(() => task.IsCompleted, "a task"); task.GetAwaiter().GetResult(); Idle(); }
    private static void Click(ButtonBase button) { Assert(button.IsEnabled, "the button is off: " + AutomationProperties.GetName(button) + button.Content); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Idle(); }
    private static SolidColorBrush Paint(string name) => (SolidColorBrush)Application.Current.GetType().Assembly.GetType("EasyPassVault.App.Paint")!.GetField(name)!.GetValue(null)!;
    private WindowLayout Layout { get => (WindowLayout)Get("layout")!; set => Set("layout", value); }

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
    private static string Words(DependencyObject parent) => string.Join("|", Inside<TextBlock>(parent).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "");
    private Delegate Answer(string field, Func<object, object?> show)
    {
        var type = window.GetType().GetField(field, Hidden)!.FieldType; var invoke = type.GetMethod("Invoke")!; var argument = Expression.Parameter(invoke.GetParameters()[0].ParameterType);
        var call = Expression.Invoke(Expression.Constant(show), argument);
        return Expression.Lambda(type, invoke.ReturnType == typeof(void) ? call : Expression.Convert(call, invoke.ReturnType), argument).Compile();
    }
    private static string Files(string folder) => string.Join(" ", Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    /// <summary>Forbids adding files to the folder until the answer is disposed.</summary>
    private sealed class Closed : IDisposable
    {
        private readonly DirectoryInfo directory; private readonly DirectorySecurity rights; private readonly FileSystemAccessRule rule = new(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        public Closed(string path) { directory = new(path); rights = directory.GetAccessControl(); rights.AddAccessRule(rule); directory.SetAccessControl(rights); }
        public void Dispose() { rights.RemoveAccessRule(rule); directory.SetAccessControl(rights); }
    }

    private static void Save(Visual visual, double width, double height, string file)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32); var back = new DrawingVisual();
        using (var draw = back.RenderOpen()) draw.DrawRectangle(Paint("Surface"), null, new Rect(0, 0, width, height));
        bitmap.Render(back); bitmap.Render(visual); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(file); encoder.Save(stream);
    }

    /// <summary>The window with the folder and the name, laid out without the window.</summary>
    private sealed class Place
    {
        public readonly Window Own; private readonly Border frame; private readonly double width; private readonly string root;
        public Place(Window own, double width, string root)
        {
            (Own, this.width, this.root) = (own, width, root); var content = (FrameworkElement)own.Content; own.Content = null;
            frame = new Border { Child = content, Background = Paint("Surface") }; TextElement.SetForeground(frame, Paint("Text")); TextElement.SetFontFamily(frame, own.FontFamily); TextElement.SetFontSize(frame, 14); Ready();
        }
        public void Ready() { Until(() => Of(Own, "read") is NewVaultFolder read && read.Path == Folder, "the folder"); Lay(); }
        public void Lay() { for (int pass = 0; pass < 3; pass++) { Idle(); frame.Measure(new Size(width, 2000)); frame.Arrange(new Rect(0, 0, width, frame.DesiredSize.Height)); frame.UpdateLayout(); } }
        public string Folder => (string)Its(Own, "ChosenFolder")!;
        public string ShownFolder => ((TextBlock)Of(Own, "shownFolder")!).Text;
        public TextBox Name => (TextBox)Of(Own, "name")!;
        public string Error => ((TextBlock)Of(Own, "error")!).Text.Replace("\u200E", "");
        public Button Next => (Button)Of(Own, "next")!;
        public Button Other => (Button)Of(Own, "other")!;
        public Button Cancel => Inside<Button>(frame).Single(button => button.IsCancel);
        public double Height { get { Lay(); return frame.ActualHeight; } }
        public string Text { get { Lay(); return Words(frame); } }
        public FrameworkElement Frame => frame;
        public string Drawn => string.Join(" ", new[] { "folder", "name", "versions", "next", "off", "later" }.Select(part => Of(Of(Own, "picture")!, part)));
        public void Picture(string file) { Lay(); Save(frame, frame.ActualWidth, frame.ActualHeight, Path.Combine(root, file + ".png")); }
        public void GoOn() { Click(Next); Until(() => (bool)Of(Own, "closed")! || !Next.IsEnabled && Error.Length > 0, "“Next”"); }
    }

    // ----- What is told -----

    private object? Told => Get("introduction");
    private Button Part(string field) => (Button)Of(Told!, field)!;
    private void Lay(double width = 1164, double height = 721) { for (int pass = 0; pass < 3; pass++) { Idle(); view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); } }
    private void Shot(string name, double width = 1164, double height = 721) { Lay(width, height); Save(view, width, height, Path.Combine(root, name + ".png")); }
    private string Text(double width = 1164) { Lay(width); return Words((StackPanel)Of(Told!, "words")!) + "|" + ((TextBlock)Of(Told!, "count")!).Text; }
    private bool Press(Key key)
    {
        var pressed = new KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, new OffscreenSource(), 0, key) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
        bool taken = (bool)Call("IntroductionKey", pressed)!; Idle(); return taken;
    }
    private void Open(string path) { if (Get("session") is not null) Leave(); Await((Task)Call("OpenVault", path, password)!); }
    private void Leave() { Call("ClearPending"); Call("CloseUpdate"); Await((Task)Call("LockVault")!); }

    /// <summary>A file as 0.27 or KeePass would leave it, or one of a format to come.</summary>
    private void Remake(string path, bool former)
    {
        var db = new PwDatabase { MasterKey = new CompositeKey() }; db.MasterKey.AddUserKey(new KcpPassword(password));
        using (var read = File.OpenRead(path)) new KdbxFile(db).Load(read, KdbxFormat.Default, null);
        if (former) foreach (string key in db.CustomData.Select(pair => pair.Key).Where(key => key.StartsWith("easy-pass-vault:") && key != "easy-pass-vault:saved-at").ToList()) db.CustomData.Remove(key);
        else db.CustomData.Set("easy-pass-vault:format", "9");
        using var write = File.Create(path); new KdbxFile(db).Save(write, db.RootGroup, KdbxFormat.Default, null); db.Close();
    }

    public void Run()
    {
        string[] changed = ["layout", "layoutPath", "showPrompt", "showNewVault", "chooseVaultFolder", "documentsFolder", "folderNames", "introduces", "picturesMove", "reportError", "welcomePath", "idleClock", "systemDialogUsed", "closeOtherWindows", "tellNewer"];
        var before = changed.ToDictionary(name => name, Get); var errors = new List<string>();
        new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle(); Assert(!window.IsVisible, "the window is on the screen");
        string settings = Path.Combine(root, "settings.json"); Set("layoutPath", settings); Set("introduces", true); Set("reportError", (Action<string>)errors.Add); Set("welcomePath", null);
        Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false);
        try { Create(errors); Tell(); Exceptions(); ByTime(); Languages(); Assert(errors.Count == 0, "errors: " + string.Join(" ", errors)); }
        finally { if (Get("session") is not null) Leave(); foreach (var (name, value) in before) Set(name, value); Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false); Call("UpdateWelcome"); Themes("green"); }
        Console.WriteLine("PASS WPF: a new vault (folder, name, mistakes, \"Back\") and its first opening (steps, settings, formats, once, by time, 10 languages, narrow window)");
    }

    private void Themes(string id) => window.GetType().Assembly.GetType("EasyPassVault.App.Themes")!.GetMethod("Apply")!.Invoke(null, [id]);

    private void Create(List<string> errors)
    {
        string documents = Directory.CreateDirectory(Path.Combine(root, "Documents")).FullName, stick = Directory.CreateDirectory(Path.Combine(root, "Stick")).FullName, locked = Directory.CreateDirectory(Path.Combine(root, "Locked")).FullName;
        string taken = Path.Combine(stick, "Personal.kdbx"); File.WriteAllText(taken, "not a vault, made up"); var shows = new List<Func<Place, object?>>(); var asks = new List<Func<Window, bool?>>(); int shown = 0, asked = 0; double width = 640; string? choice = null;
        Set("documentsFolder", documents); Set("folderNames", (Func<string, string[]>)(path => path == documents ? ["Документы"] : path == stick ? ["Флешка (E:)"] : [path]));
        Set("chooseVaultFolder", (Func<Window, string, string?>)((_, _) => choice)); Layout = new WindowLayout();
        Set("showNewVault", Answer("showNewVault", own => shows[shown++](new Place((Window)own, width, root)))); Set("showPrompt", Answer("showPrompt", own => asks[asked++]((Window)own)));
        PasswordBox Field(Window prompt, string name) => (PasswordBox)Of(prompt, name)!;
        void Type(Window prompt) { Field(prompt, "password").Password = password; Field(prompt, "repeat").Password = password; }
        void Try() { shown = asked = 0; Await((Task)Call("CreateVault")!); Assert(shown == shows.Count && asked == asks.Count, $"windows shown: {shown} of {shows.Count}, {asked} of {asks.Count}"); shows.Clear(); asks.Clear(); }

        // The proposal, and every mistake as soon as it is made. The window keeps its height.
        shows.Add(place =>
        {
            Assert(place.Own.Title == "Новое хранилище" && place.Folder == documents && place.ShownFolder == "Документы" && place.Name.Text == "Personal" && place.Error == "" && place.Next.IsEnabled && place.Next.IsDefault && place.Text.Contains("Где хранить файл с паролями?|Все пароли лежат в одном зашифрованном файле. В эту же папку программа будет добавлять новые файлы после каждого сохранения.|Папка|Выбрать другую папку|Документы|Название хранилища") && place.Drawn == "Документы Personal True 2 False потом", "the proposal: " + place.Text + " " + place.Drawn);
            place.Picture("create-where"); double height = place.Height;
            foreach (var (typed, error) in new[] { ("", "Введите название."), ("a/b", "В названии нельзя: \\ / : * ? \" < > |"), ("nul", "Windows не разрешает такое название. Введите другое."), ("Личное", "") })
            { place.Name.Text = typed; Assert(place.Error == error && place.Next.IsEnabled == (error == "") && place.Height == height, $"“{typed}”: {place.Error}, {place.Height} instead of {height}"); }
            choice = null; Click(place.Other); Assert(place.Folder == documents, "a refused choice of the folder");
            choice = stick; Click(place.Other); place.Ready(); Assert(place.ShownFolder == "Флешка (E:)" && place.Name.Text == "Личное" && place.Error == "" && place.Drawn == "Флешка (E:) Личное True 2 False потом", "another folder: " + place.Drawn);
            place.Name.Text = "personal"; Assert(place.Error == "В этой папке уже есть хранилище с таким названием." && !place.Next.IsEnabled, "a name that is taken: " + place.Error); place.Picture("create-taken");
            using (new Closed(locked)) { choice = locked; Click(place.Other); place.Ready(); Assert(place.Error == "В эту папку нельзя записать файл. Выберите другую." && !place.Next.IsEnabled && place.Height == height, "a folder that cannot be written to: " + place.Error); place.Picture("create-no-access"); }
            choice = Path.Combine(root, "Gone"); Click(place.Other); place.Ready(); Assert(place.Error == "Папка не найдена. Выберите другую.", "a folder that is not there: " + place.Error);
            Click(place.Cancel); return null;
        });
        Try(); Assert(Get("session") is null && Files(documents) == "" && Files(stick) == "Personal.kdbx", "“Cancel” has written something");

        // "Back" keeps the folder and the name, not the password. What goes wrong while the password is thought of is told in the first window, and then the password is kept.
        Closed? closed = null; string plan = Path.Combine(stick, "Семья_v1.kdbx");
        shows.Add(place => { choice = stick; Click(place.Other); place.Ready(); place.Name.Text = "Семья"; place.GoOn(); return null; });
        asks.Add(prompt => { Assert((string)((Button)Of(prompt, "cancel")!).Content == "Назад", "no “Back”"); Type(prompt); Click((Button)Of(prompt, "cancel")!); return false; });
        shows.Add(place => { Assert(place.Folder == stick && place.Name.Text == "Семья" && place.Error == "" && Get("keptPassword") is null, "after “Back”"); place.GoOn(); return null; });
        asks.Add(prompt => { Assert(Field(prompt, "password").Password == "", "the password has outlived “Back”"); Type(prompt); File.WriteAllText(plan, "came meanwhile"); return true; });
        shows.Add(place => { Assert(place.Error == "В этой папке уже есть хранилище с таким названием." && place.Folder == stick && place.Name.Text == "Семья" && (string)Get("keptPassword")! == password, "a file that came meanwhile: " + place.Error); choice = locked; Click(place.Other); place.Ready(); place.GoOn(); return null; });
        asks.Add(prompt => { Assert(Field(prompt, "password").Password == password && Field(prompt, "repeat").Password == password && Get("keptPassword") is null, "the typed password is lost"); closed = new Closed(locked); return true; });
        shows.Add(place => { Assert(place.Error == "В эту папку нельзя записать файл. Выберите другую." && place.Folder == locked && place.Name.Text == "Семья", "a folder that was closed meanwhile: " + place.Error); closed!.Dispose(); Call("ForgetTypedPassword"); Assert(Get("keptPassword") is null, "closing by time leaves the password"); choice = documents; Click(place.Other); place.Ready(); place.GoOn(); return null; });
        asks.Add(prompt => { Assert(Field(prompt, "password").Password == "", "a password that was cleared by time is back"); Type(prompt); return true; });
        Try(); Assert(errors.Count == 0, string.Join(" ", errors));
        var made = (VaultSession)Get("session")!; Assert(made.FilePath == Path.Combine(documents, "Семья_v1.kdbx") && Files(documents) == "Семья_v1.kdbx" && Files(locked) == "" && File.ReadAllText(plan) == "came meanwhile" && File.ReadAllText(taken) == "not a vault, made up", "the vault is not where it was wanted, or a file of somebody else was changed");
        Assert(Told is not null && Get("keptPassword") is null && Text().StartsWith("Нажимайте «Сохранить»|") && Layout.IsIntroduced(made.Folders[0].Id), "nothing is told about the new vault"); Leave();

        // Without the version in the name, and without previous files: what would be by default, and what is instead. A narrow window, the dark theme, Arabic.
        const string added = "В эту же папку программа будет добавлять новые файлы", off = "После каждого сохранения новый файл заменяет прежний. По умолчанию программа хранит прежние файлы как копии, сейчас это выключено в настройках.", none = "По умолчанию программа после каждого сохранения добавляет новый файл, а прежние хранит как копии. Сейчас это выключено в настройках.";
        foreach (var (layout, drawn, text) in new[] { (new WindowLayout { VersionInFileName = false }, "False 2 True копии, выключены", none), (new WindowLayout { KeepPastFiles = false }, "True 2 True по умолчанию, выключено", off), (new WindowLayout { PastFiles = 1 }, "True 1 False потом", added) })
        {
            Layout = layout; shows.Add(place => { Assert(place.Drawn == "Документы Personal " + drawn && new[] { added, off, none }.All(one => place.Text.Contains(one) == (one == text)), "other settings: " + place.Drawn + " " + place.Text); place.Picture("create-where-" + drawn[..6].Replace(' ', '-')); Click(place.Cancel); return null; }); Try();
        }
        Layout = new WindowLayout(); width = 434; shows.Add(place => { place.Picture("create-where-narrow"); Click(place.Cancel); return null; }); Try(); width = 640;
        Themes("nord"); shows.Add(place => { place.Picture("create-where-dark"); Click(place.Cancel); return null; }); Try(); Themes("green");
        asks.Clear(); shows.Add(place => { place.GoOn(); return null; }); asks.Add(prompt => { var inside = (FrameworkElement)prompt.Content; prompt.Content = null; var frame = new Border { Child = inside, Background = Paint("Surface") }; TextElement.SetFontFamily(frame, prompt.FontFamily); TextElement.SetFontSize(frame, 14); Type(prompt); for (int n = 0; n < 3; n++) { frame.Measure(new Size(872, 2000)); frame.Arrange(new Rect(0, 0, 872, frame.DesiredSize.Height)); frame.UpdateLayout(); Idle(); } Save(frame, 872, frame.ActualHeight, Path.Combine(root, "create-password.png")); return false; }); Try();
        var problems = new List<string>();
        for (int language = 0; language < 10; language++)
            foreach (double wide in new[] { 640.0, 434 })
            {
                Call("SetLanguage", language); width = wide;
                foreach (var other in new[] { new WindowLayout { VersionInFileName = false }, new WindowLayout { KeepPastFiles = false } })
                {
                    Layout = other; shows.Add(place => { place.Lay(); Languages(place.Frame, language, $"create {language} {wide}, turned off", problems, "Personal|Документы"); if (language is 5 or 8) place.Picture($"create-off-{(other.KeepPastFiles ? "version" : "copies")}-{language}-{wide}"); Click(place.Cancel); return null; }); Try();
                }
                Layout = new WindowLayout(); shows.Add(place =>
                {
                    double height = place.Height; Languages(place.Frame, language, $"create {language} {wide}", problems, "Personal|Документы"); if (language == 5) place.Picture("create-where-arabic" + (wide < 600 ? "-narrow" : ""));
                    foreach (string typed in new[] { "", "a:b", "con" }) { place.Name.Text = typed; Assert(place.Height == height && place.Error.Length > 0, $"the height in the language {language}, {wide}"); Languages(place.Frame, language, $"create {language} {wide} “{typed}”", problems, "Personal|Документы"); }
                    Click(place.Cancel); return null;
                }); Try();
            }
        Call("SetLanguage", 0); Assert(problems.Count == 0, string.Join("\n", problems));
    }

    private void Tell()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "Told")).FullName, path = Path.Combine(folder, "demo-vault_v1.kdbx"); using (var vault = TestVault.Create(path, password)) { } byte[] bytes = File.ReadAllBytes(path);
        Layout = new WindowLayout(); File.Delete(settings()); Open(path); Assert(Told is not null && Control<Grid>("IntroductionLayer").Visibility == Visibility.Visible, "nothing is told");
        string number = ((VaultSession)Get("session")!).Folders[0].Id; Assert(WindowLayoutStore.Load(settings()).IntroducedVaults == number, "the mark is not written when the window is shown");

        // Five steps, the arrows, the keys. The card keeps its height.
        string[] titles = ["Нажимайте «Сохранить»", "Каждое сохранение — новый файл", "Включите копию в облако", "Файл можно хранить где угодно", "Остальное уже настроено"]; double height = 0; string Title() => ((TextBlock)Of(Told!, "title")!).Text;
        for (int n = 0; n < 5; n++)
        {
            string text = Text(); double now = ((FrameworkElement)Of(Told!, "box")!).ActualHeight; if (n == 0) height = now;
            Assert(Title() == titles[n] && text.EndsWith($"|{n + 1} из 5") && now == height && Part("previous").IsEnabled == n > 0 && Part("skip").Visibility == (n == 4 ? Visibility.Hidden : Visibility.Visible) && AutomationProperties.GetName(Part("next")) == (n == 4 ? "Готово" : "Дальше") && AutomationProperties.GetName(Part("previous")) == "Назад", $"step {n + 1}: {text}, {now} of {height}");
            Shot("step-" + (n + 1)); if (n == 1) Assert(text.Contains("Три предыдущих остаются в той же папке, самый старый удаляется."), text); if (n == 2) Assert(text.Contains("|Настройки|Копия|"), text); if (n == 4) Assert(text.Contains("История и корзина включены") && text.Contains("|Язык и внешний вид"), text);
            if (n % 2 == 0 && n < 4) Assert(Press(Key.Right), "→"); else if (n < 4) Click(Part("next"));
        }
        Assert(Press(Key.Right) && Told is not null && Title() == titles[4], "→ closes the last step"); Assert(Press(Key.Left) && Title() == titles[3], "←"); Click(Part("previous")); Assert(Title() == titles[2], "the arrow back"); for (int n = 0; n < 4; n++) Press(Key.Left); Assert(Title() == titles[0], "before the first step");
        Assert(!Press(Key.S) && !Press(Key.Enter) && Title() == titles[0], "another key does something"); while (Title() != titles[4]) Press(Key.Right); Click(Part("next")); Assert(Told is null && Control<Grid>("IntroductionLayer") is { Visibility: Visibility.Collapsed, Children.Count: 0 } && Get("session") is not null, "“Done”");

        // Once, whatever ended it. The file is the same and alone.
        Open(path); Assert(Told is null, "told twice"); foreach (string way in new[] { "skip", "Esc" }) { Layout = new WindowLayout(); Open(path); if (way == "skip") Click(Part("skip")); else Assert(Press(Key.Escape), "Esc"); Assert(Told is null, way); Open(path); Assert(Told is null, "told again after " + way); }
        Set("layoutPath", Path.Combine(root, "no such folder", "settings.json")); Layout = new WindowLayout(); Open(path); Assert(Told is not null && Layout.IsIntroduced(number), "settings that cannot be written stand in the way"); Press(Key.Escape); Set("layoutPath", settings());
        Assert(File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes) && Files(folder) == "demo-vault_v1.kdbx" && !(bool)window.GetType().GetProperty("NeedsSaveDecision", Hidden)!.GetValue(window)!, "the first opening has changed the vault");

        // Only what is on is told of: in the words and on the pictures.
        string[] Steps(WindowLayout layout) { Layout = layout; Open(path); var all = new List<string>(); for (int n = 0; ; n++) { all.Add(Text()); string at = Title(); Press(Key.Right); if (Title() == at) break; } return [.. all]; }
        string[] steps = Steps(new WindowLayout { PastFiles = 10, KeepHistory = false, KeepCopy = true, CopyFolder = Path.Combine(root, "Stick") });
        Assert(steps.Length == 4 && steps[1].Contains("10 предыдущих остаются") && steps[1].Contains("2 из 4") && steps[3].Contains("|Корзина включена: удалённую запись можно вернуть. Тему и шрифт выберите под себя.|") && !steps.Any(text => text.Contains("облако") || text.Contains("История")), "other settings: " + string.Join("\n", steps)); Shot("settings-no-history"); Press(Key.Left); Press(Key.Left); Shot("settings-10-files"); Assert((int)Its(Of(Told!, "picture")!, "Saves")! == 4, "the picture for ten previous files is not the one for three");
        steps = Steps(new WindowLayout { VersionInFileName = false, BasketDays = 0 }); Assert(steps.Length == 4 && !steps.Any(text => text.Contains("новый файл") || text.Contains("орзин")) && steps[3].Contains("|История включена: прежний пароль можно вернуть."), "no versions in the name: " + string.Join("\n", steps));
        steps = Steps(new WindowLayout { PastFiles = 1, KeepHistory = false, BasketDays = 0 }); Assert(steps.Length == 5 && steps[1].Contains("Один предыдущий остаётся в той же папке, более старый удаляется.") && steps[4].StartsWith("Настройте вид под себя|"), "one file: " + string.Join("\n", steps)); Press(Key.Left); Press(Key.Left); Press(Key.Left); Shot("settings-1-file");

        // Moving pictures: from the beginning to the end, then they stand. With the movement off in Windows they are finished at once.
        var picture = (FrameworkElement)Of(Told!, "picture")!; var moment = (DependencyProperty)picture.GetType().GetField("MomentProperty")!.GetValue(null)!; bool Moves() => DependencyPropertyHelper.GetValueSource(picture, moment).IsAnimated; Assert(!Moves(), "a picture moves"); bool move = true; Set("picturesMove", (Func<bool>)(() => move)); Layout = new WindowLayout(); Open(path); picture = (FrameworkElement)Of(Told!, "picture")!; Assert(Moves(), "a picture does not move"); move = false; Press(Key.Right); Assert(!Moves(), "the next picture moves");
        foreach (double at in new[] { 0, 1.2, 3.0, 4.3 }) { picture.SetValue(moment, at); Shot($"moment-files-{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}"); }
        Press(Key.Right); foreach (double at in new[] { .9, 2.0 }) { picture.SetValue(moment, at); Shot($"moment-copy-{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}"); }

        // A small window: everything is reached. The dark theme, the narrow window.
        TextElement.SetForeground(view, Paint("Text")); foreach (string theme in new[] { "nord", "gruvbox" }) { Layout = new WindowLayout { Theme = theme }; Themes(theme); Open(path); for (int n = 0; n < 5; n++) { Shot($"dark-{theme}-{n + 1}"); Press(Key.Right); } } Themes("green"); view.ClearValue(TextElement.ForegroundProperty);
        Layout = new WindowLayout(); Call("SetCompact", true); Open(path); for (int n = 0; n < 5; n++) { Shot($"narrow-{n + 1}", 444); Press(Key.Right); }
        Lay(404, 481); var box = (FrameworkElement)Of(Told!, "box")!; var place = Part("next").TransformToAncestor(view).TransformBounds(new Rect(Part("next").RenderSize)); Assert(box.ActualHeight <= 481 - 24 && place.Bottom <= 481 && place.Right <= 404 && place.Top >= 0, "the smallest window: " + place); Shot("smallest", 404, 481); Call("SetCompact", false); Lay(); Press(Key.Escape);
        string settings() => Path.Combine(root, "settings.json");
    }

    private void Exceptions()
    {
        // The former format: first the question, then four steps; after an update five. Refused, it is not told of again.
        string folder = Directory.CreateDirectory(Path.Combine(root, "Former")).FullName, former = Path.Combine(folder, "demo-old.kdbx"); using (TestVault.Create(former, password)) { } Remake(former, former: true); byte[] bytes = File.ReadAllBytes(former);
        string[] Steps() { var all = new List<string>(); for (int n = 0; n < 6; n++) { string text = Text(); if (all.LastOrDefault() == text) break; all.Add(text); Press(Key.Right); } return [.. all.Select(text => text.Split('|')[0])]; }
        Layout = new WindowLayout(); Open(former); Assert(Get("updateView")!.ToString() == "Format" && Told is null && Layout.IntroducedVaults == "", "told over the question about the format"); Call("LeaveUpdate"); Assert(Told is not null && Text().Contains("1 из 4"), "nothing after “Not now”");
        for (int n = 0; n < 4; n++) { Shot("former-" + (n + 1)); if (n < 3) Press(Key.Right); } for (int n = 0; n < 3; n++) Press(Key.Left); Assert(Steps().SequenceEqual(["Нажимайте «Сохранить»", "Включите копию в облако", "Файл можно хранить где угодно", "Настройте вид под себя"]), "the steps of the former format");
        Assert(File.ReadAllBytes(former).AsSpan().SequenceEqual(bytes) && Files(folder) == "demo-old.kdbx", "the file of the former format was changed"); Open(former); Assert(Told is null && Get("updateView")!.ToString() == "Closed", "told twice");
        Layout = new WindowLayout(); Open(former); Await((Task)Call("UpgradeFormat")!); Assert(!((VaultSession)Get("session")!).CanUpgrade && Told is not null && Text().Contains("1 из 5"), "nothing after the update"); Leave();

        // Not told and not marked: a newer format, a former version while a later one is there, a copy instead of a damaged file, a kept original.
        void Quiet(string what, Action open) { Layout = new WindowLayout { RecentVaults = RecentVaultList.Empty }; open(); Assert(Get("session") is not null && Told is null && Layout.IntroducedVaults == "", what + " is told of or marked"); }
        string newer = Path.Combine(folder, "demo-newer.kdbx"); using (TestVault.Create(newer, password)) { } Remake(newer, former: false); Quiet("a newer format", () => { Open(newer); Call("LeaveUpdate"); }); Leave();
        string kept = Directory.GetFiles(folder, "demo-old_format-v1.kdbx").Single(); Quiet("the file before the update", () => { Open(kept); Call("LeaveUpdate"); }); Leave();
        string series = Directory.CreateDirectory(Path.Combine(root, "Series")).FullName, first = Path.Combine(series, "demo_v1.kdbx"), last; using (var vault = TestVault.Create(first, password)) { for (int n = 0; n < 2; n++) vault.SaveChanges(new() { Items = [new((n + 1).ToString("X32"), vault.Folders[1].Id, ItemKind.Login, "Demo " + n)] }, new SaveOptions { VersionInName = true, PastFiles = 3 }); last = vault.FilePath; }
        string? later = null; Set("tellNewer", (Action<string>)(name => later = name)); Quiet("a former version", () => Open(first)); Assert(later == Path.GetFileName(last), "no warning about the later version: " + later); Leave();
        byte[] whole = File.ReadAllBytes(last), damaged = [.. whole]; damaged[^300] ^= 1; File.WriteAllBytes(last, damaged); Layout = new WindowLayout(); Await((Task)Call("OpenVault", last, password)!); Assert(Told is null && Get("damagedVault") is { }, "told over a damaged file"); var past = ((IEnumerable<VaultSession>)Its(Get("damagedVault")!, "Past")!).First();
        Quiet("a copy instead of a damaged file", () => Call("OpenPastVersion", past)); Leave(); File.WriteAllBytes(last, whole);
    }

    private void ByTime()
    {
        string path = Path.Combine(root, "Told", "demo-vault_v1.kdbx"); long now = 1_000_000; Set("idleClock", (Func<long>)(() => now)); Set("systemDialogUsed", (Func<bool>)(() => false)); Set("closeOtherWindows", (Action)(() => { }));
        Layout = new WindowLayout { AutoCloseMinutes = 15 }; Open(path); Assert(Told is not null, "nothing to close"); Call("CheckIdle"); now += 15 * 60_000 - 20_000; Call("CheckIdle"); Shot("by-time-warning"); Assert(Control<Border>("IdleWarning").Visibility == Visibility.Visible && Told is not null, "no warning over the first opening");
        now += 20_000; Call("CheckIdle"); Assert(Get("session") is null && Get("hiddenVault") is null && Told is null && Control<Grid>("IntroductionLayer").Visibility == Visibility.Collapsed && Control<TextBlock>("Status").Text == "Хранилище закрыто", "closing by time leaves the first opening"); Open(path); Assert(Told is null, "told again after closing by time"); Leave();
    }

    private void Languages()
    {
        string path = Path.Combine(root, "Told", "demo-vault_v1.kdbx"); var problems = new List<string>(); string[] names = ["ru", "en", "zh", "hi", "es", "ar", "fr", "bn", "pt", "id"];
        foreach (bool narrow in new[] { false, true })
        {
            Call("SetCompact", narrow); double width = narrow ? 444 : 1164; Layout = new WindowLayout { Compact = narrow, PastFiles = 5 }; Open(path); var card = (FrameworkElement)Told!;
            for (int language = 0; language < 10; language++)
            {
                Call("SetLanguage", language); while (Part("previous").IsEnabled) Press(Key.Left); double height = 0;
                for (int n = 0; n < 5; n++)
                {
                    Lay(width); double now = ((FrameworkElement)Of(card, "box")!).ActualHeight; if (n == 0) height = now; Assert(now == height, $"{names[language]}, step {n + 1}: the card changes its height"); Languages(card, language, $"{names[language]} {width} step {n + 1}", problems, "Google Drive");
                    if (language == 5 || language is 1 or 7 && !narrow) Shot($"{names[language]}-{(narrow ? "narrow-" : "")}{n + 1}", width); Press(Key.Right);
                }
            }
            Press(Key.Escape); Call("SetLanguage", 0);
        }
        Call("SetCompact", false); File.WriteAllLines(Path.Combine(root, "languages.txt"), problems); Assert(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>No Russian words elsewhere, Arabic from right to left, nothing cut.</summary>
    private static void Languages(FrameworkElement part, int language, string where, List<string> problems, string allowed)
    {
        foreach (var block in Inside<TextBlock>(part).Where(block => block.ActualWidth > 0 && block.Text.Length > 0))
        {
            if (language != 0 && !allowed.Split('|').Contains(block.Text) && block.Text.Any(letter => letter is >= 'А' and <= 'я')) problems.Add($"{where}: Russian: {block.Text}");
            bool arabic = block.Text.Any(letter => letter is >= '\u0600' and <= '\u06FF'); if (arabic != (block.FlowDirection == FlowDirection.RightToLeft)) problems.Add($"{where}: the direction of “{block.Text}”");
        }
        problems.AddRange(FontFit.Problems(part, FontNames.Default).Where(problem => !problem.StartsWith("another font", StringComparison.Ordinal) && !problem.StartsWith("made-up", StringComparison.Ordinal)).Select(problem => where + ": " + problem));
    }
}
