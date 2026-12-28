using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyPassVault.Core;

/// <summary>
/// The windows "Update the program" and "About", the line of the menu, the red dot and the setting. The window is never shown, the
/// server is on this computer, the key lives in memory and nothing new is started.
/// </summary>
internal static class UpdateUiTests
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private const long Mock = 59L * 1024 * 1024;

    public static void Run(Window window, FrameworkElement view, string root)
    {
        root = Path.Combine(root, "update"); Directory.CreateDirectory(root);
        object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
        object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
        void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
        T Control<T>(string name) => (T)window.FindName(name);
        void Assert(bool condition, string message) { if (!condition) throw new Exception("Update window: " + message); }
        void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        void Until(Func<bool> done, string what)
        {
            for (var watch = System.Diagnostics.Stopwatch.StartNew(); !done(); Thread.Sleep(10)) { Idle(); if (watch.Elapsed.TotalSeconds > 90) throw new Exception($"Update window: waited too long for {what}; {Get("updateView")}, {Get("updateProblem")}, busy {Get("busy")}: {string.Join(" | ", Words())}"); }
        }
        var layer = Control<Grid>("UpdateLayer");
        TextElement.SetForeground(view, window.Foreground); // Also given by the window.
        IEnumerable<T> Parts<T>(DependencyObject parent) where T : DependencyObject
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is T match) yield return match;
                foreach (var nested in Parts<T>(child)) yield return nested;
            }
        }
        string[] Words(DependencyObject? parent = null) => Parts<TextBlock>(parent ?? layer).Where(text => text.Text.Length > 0).Select(text => text.Text).ToArray();
        string[] Buttons() => Parts<Button>(layer).Select(button => button.Content is TextBlock text ? text.Text : (string)button.Content).Where(text => text != "×").ToArray();
        Button Find(string text) => Parts<Button>(layer).Single(button => (button.Content is TextBlock words ? words.Text : button.Content as string) == text);
        void Press(string text) { var button = Find(text); Assert(button.IsEnabled, "disabled: " + text); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Idle(); }
        string State() => Get("updateView")!.ToString()!;
        void Save(RenderTargetBitmap bitmap, string name) { var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file); }
        void Shot(string name, int width = 1240, int height = 700)
        {
            Idle();
            void Lay() { for (int pass = 0; pass < 2; pass++) { view.Measure(new Size(width, height)); view.Arrange(new Rect(0, 0, width, height)); view.UpdateLayout(); } }
            Lay(); FontFit.Look(view, "update " + name, Lay);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            // The colour of the window itself, which is not here.
            var back = new DrawingVisual(); using (var draw = back.RenderOpen()) draw.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
            bitmap.Render(back); bitmap.Render(view); Save(bitmap, name);
            // Nothing may stick out of the small window, and its buttons are seen whole.
            if (layer.Visibility != Visibility.Visible) return;
            foreach (var button in Parts<Button>(layer).Where(button => button.ActualWidth > 0 && button.Style == window.FindResource("Primary")))
            { var at = button.TransformToAncestor(view).TransformBounds(new Rect(button.RenderSize)); Assert(at.Left >= 0 && at.Top >= 0 && at.Right <= width && at.Bottom <= height, $"{name}: a button is outside: {at}"); }
        }
        void Menu(string name)
        {
            var menu = Control<ContextMenu>("MainMenu");
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); menu.Arrange(new Rect(menu.DesiredSize)); menu.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(menu); Save(bitmap, name);
        }
        void Version() => Call("AppVersionClick", window, new RoutedEventArgs());
        void Language(int index) => Call("SetLanguage", index);
        void Show(string viewName) => Call("ShowUpdate", Enum.Parse(window.GetType().GetNestedType("UpdateView", BindingFlags.NonPublic)!, viewName));
        void Expect(string view, string[] words, string[] buttons)
        {
            Assert(State() == view && layer.Visibility == Visibility.Visible, $"{State()} instead of {view}");
            foreach (string text in words) Assert(Words().Contains(text), $"{view}: no text «{text}» among: {string.Join(" | ", Words())}");
            Assert(Buttons().SequenceEqual(buttons.Reverse()), $"{view}: other buttons: {string.Join(" | ", Buttons())}");
        }

        var before = (Layout: (WindowLayout)Get("layout")!, Client: Get("newUpdateClient"), Installer: Get("newUpdateInstaller"), Program: Get("programPath"), Version: Get("appVersion"), Close: Get("closeForUpdate"), Browser: Get("openInBrowser"));
        using var server = new FakeGitHub();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pem = key.ExportSubjectPublicKeyInfoPem();
        var opened = new List<string>();
        Set("openInBrowser", (Action<Uri>)(address => opened.Add(address.AbsoluteUri)));
        Set("appVersion", new Version(1, 59, 0));
        Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(server.Source, pem, TimeSpan.FromSeconds(60))));
        Language(0);
        try
        {
            // ----- The menu -----
            var names = Control<ContextMenu>("MainMenu").Items.OfType<object>().Select(item => item is Separator line ? "—" : ((MenuItem)item).Header as string).ToArray();
            Assert(string.Join("|", names[^6..]) == "—|Настройки|Язык и внешний вид|—|Версия 1.59|О программе" && Control<FrameworkElement>("UpdateDot").Visibility != Visibility.Visible, "the menu: " + string.Join("|", names));

            // ----- Check with a question, through the server -----
            VersionNotes[] notes = [FakeRelease.Note("1.61.0", "Пароли из браузера можно загрузить из файла"), FakeRelease.Note("1.60.0", "Десять тем оформления", "Язык, тема и вид окна собраны в одном месте"), FakeRelease.Note("1.59.0", "Уже установлено")];
            var release = FakeRelease.Make("1.61.0", 200_000, notes);
            byte[] manifest = release.Bytes, signature = UpdateManifest.Sign(manifest, key);
            server.Publish(new(1, 61, 0), manifest, signature, release.Archive);
            server.Pages["/fictional/vault/releases/latest"] = server.Pages["/fictional/vault/releases/latest"] with { Location = server.Address + "/fictional/vault/releases/tag/v1.59.0" };
            Version();
            Expect("Checking", ["Обновление программы", "Проверяем обновления", "Сейчас установлена версия 1.59"], ["Отмена"]); Shot("check");
            Until(() => State() != "Checking", "the answer");
            Expect("Last", ["Версия", "Версия 1.59", "Установлена последняя версия", "Форматы хранилища"], ["Закрыть"]);
            Assert(Parts<StackPanel>(layer).Count(part => part.Tag as string == "version-extra") == 1, "no room for the table of formats");
            Shot("last"); Press("Закрыть"); Assert(State() == "Closed" && layer.Visibility == Visibility.Collapsed, "the window did not close");

            // Cancelled: a late answer opens nothing.
            Version(); Press("Отмена"); Thread.Sleep(300); Idle(); Assert(State() == "Closed", "a cancelled check opened the window again");

            // No connection.
            Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(new UpdateSource(new Uri("http://127.0.0.1:1/none"), _ => true), pem, TimeSpan.FromSeconds(3))));
            Version(); Until(() => State() != "Checking", "a failure");
            Expect("Problem", ["Нет связи с интернетом", "Проверить обновления не удалось. Программа и хранилище не изменились."], ["Закрыть", "Повторить"]); Shot("net");
            Set("newUpdateClient", (Func<UpdateClient>)(() => new UpdateClient(server.Source, pem, TimeSpan.FromSeconds(60))));
            server.Publish(new(1, 61, 0), manifest, signature, release.Archive);
            Press("Повторить"); Until(() => State() != "Checking", "the second answer");
            Expect("Offer", ["Есть версия 1.61", "Сейчас установлена 1.59. Программа скачает новую версию и перезапустится. Хранилище не изменится.", "1.61", "1.60", "Десять тем оформления"], ["Не сейчас", "Обновить · 1 МБ"]);
            Assert(!Words().Contains("Уже установлено"), "changes of the installed version are shown as new"); Press("Не сейчас");
            Assert(Control<FrameworkElement>("UpdateDot").Visibility == Visibility.Visible, "no red dot"); int asked = server.Requests.Count;
            Version(); Expect("Offer", [], ["Не сейчас", "Обновить · 1 МБ"]); Assert(server.Requests.Count == asked, "a known version is asked for again"); Press("Не сейчас");

            // At the start: only the dot, and no failure is shown. With the setting off nothing is asked.
            void Start(params string[] arguments) => Call("StartUpdates", [arguments]);
            string program = Path.Combine(root, "программа", "easy-pass-vault.exe"); Directory.CreateDirectory(Path.GetDirectoryName(program)!);
            byte[] former = FakeRelease.ProgramOf("1.59.0", 100_000); File.WriteAllBytes(program, former);
            Set("programPath", program);
            Set("updateOffer", null); Call("ShowUpdateMark");
            Set("layout", ((WindowLayout)Get("layout")!) with { CheckUpdates = false }); asked = server.Requests.Count;
            Start(); Thread.Sleep(300); Idle(); Assert(server.Requests.Count == asked && Get("updateOffer") is null, "asked GitHub although the setting is off");
            Set("layout", ((WindowLayout)Get("layout")!) with { CheckUpdates = true });
            Start(); Until(() => Get("updateOffer") is not null, "the check at the start"); Idle(); Assert(State() == "Closed" && Control<FrameworkElement>("UpdateDot").Visibility == Visibility.Visible, "the check at the start");
            server.Publish(new(1, 61, 0), manifest, null, release.Archive); Set("updateOffer", null); Call("ShowUpdateMark"); asked = server.Requests.Count;
            Start(); Until(() => server.Requests.Count >= asked + 4, "the check of a release without a signature"); Thread.Sleep(200); Idle(); Assert(State() == "Closed" && Get("updateOffer") is null && Control<FrameworkElement>("UpdateDot").Visibility != Visibility.Visible, "a release without a signature is offered");
            Version(); Until(() => State() != "Checking", "the refusal"); Expect("Problem", ["У новой версии нет подписи автора"], ["Закрыть"]); Shot("problem-not-signed"); Press("Закрыть");
            server.Publish(new(1, 61, 0), manifest, signature, release.Archive);

            // Without a key: only the page.
            pem = ""; Version(); Until(() => State() != "Checking", "the version without a key");
            Expect("Offer", ["Есть версия 1.61"], ["Не сейчас", "Открыть страницу выпуска"]); Shot("offer-page"); Press("Открыть страницу выпуска");
            Assert(State() == "Closed" && opened.Single().EndsWith("/releases/tag/v1.61.0", StringComparison.Ordinal), "the page of the release"); opened.Clear();
            pem = key.ExportSubjectPublicKeyInfoPem(); Set("updateOffer", null);

            // ----- Pictures like the mockup: an offer of 59 MB over an open vault -----
            const string password = "Fictional-update-password-482!";
            string file = Path.Combine(root, "demo-vault.kdbx");
            using (var made = TestVault.Create(file, password))
            {
                string home = made.Folders[1].Id;
                made.SaveItem(new VaultItem(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), home, ItemKind.Login, "Магазин Demo", "demo-user", "Demo-pass-2026", "https://shop.example.com"));
                made.SaveItem(new VaultItem(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), home, ItemKind.Login, "Почта Example", "demo@example.com", "Demo-pass-2026", "https://example.com"));
            }
            var vault = VaultSession.Open(file, password);
            Set("session", vault); Call("EnterWorkspace"); Call("LoadDraft", vault, vault.Items.Single(item => item.Title == "Почта Example").Id); Call("RefreshLists"); Call("ShowDraft");
            var offer = new UpdateOffer(new(1, 61, 0), server.Source.Page(new(1, 61, 0)), release.Manifest with { Size = Mock });
            Set("updateOffer", offer); Call("ShowUpdateMark"); Idle();
            Menu("menu-new"); Shot("menu-button");
            Version(); Expect("Offer", [], ["Не сейчас", "Обновить · 59 МБ"]); Shot("have"); Shot("have-compact", 444, 700); Press("Не сейчас");
            Control<TextBox>("LoginField").Text = "demo2@example.com"; Idle();
            Version(); Expect("Offer", ["Сейчас установлена 1.59. Программа скачает новую версию и перезапустится. Несохранённые правки (1) сначала сохранятся."], ["Не сейчас", "Сохранить и обновить · 59 МБ"]); Shot("have-edits"); Press("Не сейчас");
            Set("updateGot", 24L * 1024 * 1024); Show("Loading"); Expect("Loading", ["Скачиваем версию 1.61", "24 из 59 МБ"], ["Отмена"]); Shot("load");
            Show("Installing"); Expect("Installing", ["Проверяем и устанавливаем", "Программа сейчас перезапустится"], ["Отмена"]); Shot("install");
            Assert(Parts<Button>(layer).All(button => !button.IsEnabled), "the replacement can be cancelled"); Call("LeaveUpdate"); Assert(State() == "Installing", "Esc closes the window during the replacement"); Call("CloseUpdate");

            // ----- The whole way: the edits are saved, the file is downloaded and checked, the new program is asked to finish -----
            var started = new List<string>(); int closed = 0;
            Set("closeForUpdate", (Action)(() => closed++));
            Set("newUpdateInstaller", (Func<string, UpdateInstaller>)(path => new UpdateInstaller(path, null, (exe, arguments) => { lock (started) started.Add(arguments[0]); return null; })));
            Set("updateOffer", null); Version(); Until(() => State() != "Checking", "the offer"); int version = vault.Version;
            Press("Сохранить и обновить · 1 МБ"); Until(() => closed == 1 && !(bool)Get("busy")!, "the update");
            Assert(vault.Version == version + 1 && vault.Items.Any(item => item.Login == "demo2@example.com") && string.Join(" ", started) == "--verify-startup --finish-update", $"the order of the update: v.{vault.Version}, {string.Join(" ", started)}");
            Assert(File.ReadAllBytes(program).AsSpan().SequenceEqual(former) && File.Exists(Path.Combine(UpdateInstaller.FolderOf(program), "easy-pass-vault.exe")), "the running program was changed");
            Until(() => { UpdateInstaller.CleanUp(program, TimeSpan.Zero).Wait(); return !Directory.Exists(UpdateInstaller.FolderOf(program)); }, "the cleaning"); Call("CloseUpdate");

            // Edits that cannot be saved: no update, and the reason of the save is on the screen.
            Control<TextBox>("LoginField").Text = "demo3@example.com"; Idle(); started.Clear(); closed = 0;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Set("busy", true); Call("InstallUpdate"); Assert(started.Count == 0, "an update while something else is going on"); Set("busy", false);
            }
            Call("ClearPending"); Call("LoadDraft", vault, vault.Items.First().Id); Call("RefreshLists"); Call("ShowDraft");

            // Cancelled while downloading, then a replaced archive: the program is as it was and nothing is left.
            void Untouched(string what) { Until(() => !Directory.Exists(UpdateInstaller.FolderOf(program)), what); Assert(File.ReadAllBytes(program).AsSpan().SequenceEqual(former) && started.Count == 0 && closed == 0 && !(bool)Get("busy")!, what); }
            server.Publish(new(1, 61, 0), manifest, signature, release.Archive, new(200, DelayPerPart: 300));
            Version(); Press("Обновить · 1 МБ"); Until(() => (long)Get("updateGot")! > 0, "the first bytes"); Press("Отмена"); Assert(State() == "Closed", "cancel"); Untouched("a cancelled download");
            byte[] replaced = release.Archive.ToArray(); replaced[^40] ^= 1;
            server.Publish(new(1, 61, 0), manifest, signature, replaced);
            Version(); Press("Обновить · 1 МБ"); Until(() => State() == "Problem", "the refusal of a replaced file"); Expect("Problem", ["Скачанный файл не прошёл проверку", "Это не тот файл, который подписал автор. Он удалён. Программа и хранилище не изменились."], ["Закрыть", "Повторить"]); Shot("problem-replaced"); Press("Закрыть"); Untouched("a replaced file");
            server.Publish(new(1, 61, 0), manifest, signature, release.Archive, new(200, CutAfter: 100_000));
            Version(); Press("Обновить · 1 МБ"); Until(() => State() == "Problem", "a broken download"); Expect("Problem", ["Загрузка прервалась", "Связь с интернетом пропала. Программа и хранилище не изменились."], ["Закрыть", "Повторить"]); Shot("problem-broken"); Press("Закрыть"); Untouched("a broken download");

            // ----- "About" -----
            Call("AboutClick", window, new RoutedEventArgs());
            Expect("About", ["О программе", "Easy Pass Vault", "Версия 1.59", "dmakhazen", "GNU GPL версии 3 или новее. Программа распространяется без каких-либо гарантий."], Buttons().Reverse().ToArray()); Shot("about"); Shot("about-compact", 444, 700);
            Press("Исходный код версии 1.59 на GitHub"); Assert(opened.Single() == "https://github.com/dmakhazen/easy-pass-vault/tree/v1.59.0", "the source code of this version"); opened.Clear();
            Press("Чужой код в программе и его лицензии"); Assert(Parts<TextBox>(layer).Single().Text.StartsWith("# Сторонние компоненты", StringComparison.Ordinal), "the third-party notices"); Shot("about-licenses"); Press("Назад");
            foreach (var (link, begins) in new[] { ("Текст лицензии", "GNU GENERAL PUBLIC LICENSE"), ("KeePassLib · GNU GPL 2", "GNU GENERAL PUBLIC LICENSE"), (".NET · MIT", "The MIT License"), (".NET · чужой код", ".NET Runtime uses third-party"), ("ASP.NET Core · чужой код", "uses third-party"), (".NET Library License", "MICROSOFT"), ("Название и значок программы", "Easy Pass Vault") })
            { Press(link); string text = Parts<TextBox>(layer).Single().Text; Assert(text[..Math.Min(text.Length, 700)].Contains(begins, StringComparison.OrdinalIgnoreCase), $"{link}: {text[..Math.Min(text.Length, 200)]}"); Press("Назад"); }
            Press("Закрыть");

            // ----- The setting -----
            Call("SettingsClick", window, new RoutedEventArgs()); Idle();
            var rows = Control<StackPanel>("SettingsRows");
            ToggleButton Switch() => Parts<ToggleButton>(rows).Single(part => part.Tag as string == "updates");
            Assert(Switch().IsChecked == true && Words(rows).Contains("Проверять обновления при запуске") && !Words(rows).Contains("Проверить можно в меню: нажмите на версию программы"), "the setting is on at first");
            Switch().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Idle();
            Assert(Switch().IsChecked == false && Words(rows).Contains("Проверить можно в меню: нажмите на версию программы"), "the setting off"); Control<ScrollViewer>("SettingsScroll").ScrollToEnd(); Shot("settings");
            Call("ApplySettings", true); Assert(!WindowLayoutStore.Load((string)Get("layoutPath")!).CheckUpdates && !((WindowLayout)Get("layout")!).CheckUpdates, "the setting was not kept");
            Set("layout", ((WindowLayout)Get("layout")!) with { CheckUpdates = true });

            // ----- After the restart: a new program with the line above the card -----
            var leaving = (Task)Call("LockVault")!; Until(() => leaving.IsCompleted, "closing the vault");
            Set("updateOffer", null); Set("appVersion", new Version(1, 61, 0)); Language(0);
            var own = Get("ownNotes"); Set("ownNotes", ReleaseNotes.Parse("[]"));
            Start(UpdateInstaller.UpdatedArgument, "1.59.0"); Idle();
            Assert(!Words(Control<Border>("UpdatedLine")).Contains("Что нового"), "an empty list of changes is offered");
            Set("ownNotes", notes); Start(UpdateInstaller.UpdatedArgument, "1.59.0"); Idle();
            Assert(Words(Control<Border>("UpdatedLine")).Contains("Программа обновлена до версии 1.61") && Control<Border>("UpdatedLine").Visibility == Visibility.Visible, "the line after an update"); Shot("updated");
            Parts<Button>(Control<Border>("UpdatedLine")).Single().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Expect("News", ["Что нового", "1.61", "1.60", "Десять тем оформления"], ["Закрыть"]); Shot("news"); Press("Закрыть");
            Set("ownNotes", own);
            foreach (string[] wrong in new string[][] { ["--updated-from", "9.9.0"], ["--updated-from", "x"], ["--updated-from"], ["--update-failed", "Nonsense"], ["--update-failed", "777"], ["something"] })
            { Set("updatedFrom", null); Call("ShowUpdated"); Start(wrong); Idle(); Assert(Control<Border>("UpdatedLine").Visibility != Visibility.Visible && State() == "Closed", "a wrong argument was taken: " + string.Join(" ", wrong)); }
            Set("appVersion", new Version(1, 59, 0)); Start(UpdateInstaller.FailedArgument, "WontStart"); Idle();
            Expect("Problem", ["Новая версия не запустилась", "Осталась прежняя версия 1.59. Хранилище не изменилось."], ["Закрыть", "Открыть страницу выпуска"]); Shot("problem-wont-start"); Call("LeaveUpdate");

            // ----- Ten languages: every text of every window is translated -----
            int count = ((Array)Get("Languages")!).Length; Assert(count == 10, "languages");
            Set("updateOffer", offer);
            for (int language = 1; language < count; language++)
            {
                Language(language);
                void Translated(string what, IEnumerable<string> texts)
                { foreach (string text in texts) { Assert(!Regex.IsMatch(text, @"\p{IsCyrillic}|\{\d"), $"language {language}, {what}: «{text}»"); } }
                foreach (string name in new[] { "Checking", "Last", "Offer", "Loading", "Installing", "News" }) { Show(name); Translated(name, Words()); }
                foreach (var problem in Enum.GetValues<UpdateProblem>()) { Set("updateNeeded", problem == UpdateProblem.NoSpace ? 400L << 20 : 0L); Call("ShowUpdateProblem", problem); Translated(problem.ToString(), Words()); Shot($"language-{language}-problem", 444, 700); File.Delete(Path.Combine(root, $"language-{language}-problem.png")); }
                Show("Offer"); Shot($"language-{language}-have"); Shot($"language-{language}-have-compact", 444, 700);
                Call("CloseUpdate"); Call("ShowAbout", [null]); Translated("About", Words()); Shot($"language-{language}-about"); Shot($"language-{language}-about-compact", 444, 700); Call("CloseUpdate");
                Translated("menu", [.. Words(Control<MenuItem>("AppVersionItem")), (string)Control<MenuItem>("AboutMenuItem").Header, System.Windows.Automation.AutomationProperties.GetName(Control<Button>("MenuButton"))]);
            }
            Language(0);
            // Every problem has a text of its own, except the ones that mean the same to the user.
            var seen = new HashSet<string>();
            foreach (var problem in Enum.GetValues<UpdateProblem>()) { Set("updateNeeded", 0L); Call("ShowUpdateProblem", problem); seen.Add(Parts<TextBlock>(layer).Single(text => text.FontSize == 18).Text); }
            Assert(seen.Count >= 11, "the problems are not told apart: " + string.Join(" | ", seen)); Call("CloseUpdate");
            Console.WriteLine("PASS WPF update: menu, check, offer, download, replacement, refusals, About, setting, 10 languages");
        }
        finally
        {
            view.ClearValue(TextElement.ForegroundProperty);
            Call("CloseUpdate"); Set("updateOffer", null); Set("updatedFrom", null); Call("ShowUpdated");
            Set("newUpdateClient", before.Client); Set("newUpdateInstaller", before.Installer); Set("programPath", before.Program); Set("appVersion", before.Version); Set("closeForUpdate", before.Close); Set("openInBrowser", before.Browser);
            Set("layout", before.Layout); WindowLayoutStore.Save((string)Get("layoutPath")!, before.Layout); Set("welcomePath", null); Language(0); Call("UpdateWelcome");
        }
    }
}
