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

/// <summary>The hints about the master password: the window of a new vault, the question on the start screen, the explanation. Nothing appears on the screen, all passwords are made up.</summary>
internal sealed class MasterPasswordTests(Window window, FrameworkElement view, string root, string password)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception("Master password: " + message); }
    private object? Call(string name, params object?[] args) => window.GetType().GetMethod(name, Hidden)!.Invoke(window, args);
    private object? Get(string name) => window.GetType().GetField(name, Hidden)!.GetValue(window);
    private void Set(string name, object? value) => window.GetType().GetField(name, Hidden)!.SetValue(window, value);
    private T Control<T>(string name) => (T)window.FindName(name);
    private static object? Of(object target, string field) => target.GetType().GetField(field, Hidden)!.GetValue(target);
    private static void Idle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
    private static void Click(ButtonBase button) { Assert(button.IsEnabled, "the button is off: " + AutomationProperties.GetName(button)); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
    private static SolidColorBrush Paint(string name) => (SolidColorBrush)Application.Current.GetType().Assembly.GetType("EasyPassVault.App.Paint")!.GetField(name)!.GetValue(null)!;
    private string T(string text) => (string)window.GetType().GetMethod("T", Hidden, [typeof(string)])!.Invoke(window, [text])!;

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
    private static string Words(DependencyObject parent) => string.Join("|", Inside<TextBlock>(parent).Select(block => new TextRange(block.ContentStart, block.ContentEnd).Text)).Replace("\u200E", "").Replace('\u00A0', ' ').Replace('\u202F', ' ');

    /// <summary>The content of a window laid out without the window.</summary>
    private sealed record Shown(Border Frame, double Width, string Root)
    {
        public void Lay(double height = 2000)
        {
            for (int pass = 0; pass < 3; pass++) { Idle(); Frame.Measure(new Size(Width, height)); Frame.Arrange(new Rect(0, 0, Width, Frame.DesiredSize.Height)); Frame.UpdateLayout(); }
        }
        public void Picture(string name, double height = 2000)
        {
            Lay(height);
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(Frame.ActualWidth), (int)Math.Ceiling(Frame.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(Frame);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(Root, name + ".png")); encoder.Save(file);
        }
        public string Text { get { Lay(); return Words(Frame); } }
    }
    private Shown Show(Window own, double width)
    {
        var content = (FrameworkElement)own.Content; own.Content = null;
        var frame = new Border { Child = content, Background = Paint("Surface") };
        frame.Resources.MergedDictionaries.Add(own.Resources);
        TextElement.SetForeground(frame, Paint("Text")); TextElement.SetFontFamily(frame, own.FontFamily); TextElement.SetFontSize(frame, 14);
        var shown = new Shown(frame, width, root); shown.Lay();
        return shown;
    }

    /// <summary>A window of a new vault with its parts.</summary>
    private sealed record Creation(Window Window, Shown Shown)
    {
        public PasswordBox First => (PasswordBox)Of(Window, "password")!;
        public PasswordBox Second => (PasswordBox)Of(Window, "repeat")!;
        private object View => Of(Window, "creation")!;
        public TextBox Seen(string field) => (TextBox)Of(Of(View, field)!, "visible")!;
        public Button Eye(string field) => (Button)Of(Of(View, field)!, "show")!;
        public string Counter(string field) => ((TextBlock)Of(Of(View, field)!, "counter")!).Text;
        public Button Generate => (Button)View.GetType().GetProperty("Generate")!.GetValue(View)!;
        public Button Ok => Inside<Button>(Shown.Frame).Single(button => button.IsDefault);
        public Button Cancel => Inside<Button>(Shown.Frame).Single(button => button.IsCancel);
        public Button Question => Inside<Button>(Shown.Frame).Single(button => button.HorizontalAlignment == HorizontalAlignment.Left && Words(button).StartsWith('?'));
        public string Title => ((TextBlock)Of(View, "title")!).Text;
        public Brush Back => ((Border)Of(View, "panel")!).Background;
        public FrameworkElement Panel => (FrameworkElement)Of(View, "panel")!;
        public FrameworkElement Fields => (FrameworkElement)Of(View, "fields")!;
        public bool IsMarked => ((UIElement)Of(Of(View, "first")!, "mark")!).Visibility == Visibility.Visible;
        public Brush[] Bars => [.. ((Border[])Of(View, "bars")!).Select(bar => bar.Background)];
        public string Text => Shown.Text;
        /// <summary>"Create" is answered: outside a real window the answer cannot be given, which tells that it was going to be.</summary>
        public bool Accepts() { try { Click(Ok); return false; } catch (InvalidOperationException) { return true; } }
    }

    private Delegate Prompting(Func<object, bool?> show)
    {
        var type = window.GetType().GetField("showPrompt", Hidden)!.FieldType; var argument = System.Linq.Expressions.Expression.Parameter(type.GetGenericArguments()[0]);
        return System.Linq.Expressions.Expression.Lambda(type, System.Linq.Expressions.Expression.Invoke(System.Linq.Expressions.Expression.Constant(show), argument), argument).Compile();
    }
    private string? Create(Func<Creation, bool> use, double width = 872)
    {
        Set("showPrompt", Prompting(prompt => use(new((Window)prompt, Show((Window)prompt, width)))));
        return (string?)Call("Prompt", T("Новое хранилище"), T("Придумайте главный пароль. Восстановить забытый пароль нельзя."), true, true, "", "", null);
    }

    private Window Explain(string question, double main) // As the main window opens it, for a wide or a narrow one.
    {
        var type = window.GetType().Assembly.GetType("EasyPassVault.App.PasswordHelpWindow")!;
        return (Window)type.GetConstructors().Single().Invoke([Call("get_PasswordWords"), T(question), main < 600, (Action<Uri>)(address => ((Action<Uri>)Get("openInBrowser")!)(address))]);
    }

    public void Run()
    {
        string[] changed = ["layout", "showPrompt", "showPasswordHelp", "openInBrowser", "welcomePath"]; var before = changed.ToDictionary(name => name, Get);
        new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle(); Assert(!window.IsVisible, "the window is on the screen"); // Other windows can belong to it.
        var opened = new List<Uri>(); var helps = new List<Window>();
        Set("openInBrowser", (Action<Uri>)opened.Add); Set("showPasswordHelp", (Action<Window>)helps.Add);
        Call("SetLanguage", 0); if ((bool)Get("compact")!) Call("SetCompact", false);
        const string howLong = "Какой длины пароль стоит сделать?", howStrong = "Насколько надёжен мой пароль?";

        // ----- A new vault -----
        string? result = Create(form =>
        {
            Assert(form.Window.Title == "Новое хранилище" && form.Title == "Введите пароль" && form.Counter("first") == "0 символов" && !form.Ok.IsEnabled && form.Text.Contains("Оценка появится здесь.|строчные a–z|заглавные A–Z|цифры 0–9|символы !@#…") && !form.Text.Contains("ирилл") && form.Back == Paint("Panel") && !form.IsMarked && form.Bars.All(bar => bar == Paint("StrengthTrack")), "an empty field: " + form.Text);
            Assert(form.Cancel.IsCancel && form.Ok.IsDefault && new Control[] { form.Eye("first"), form.Generate, form.Eye("second"), form.Question }.All(part => part.Focusable && part.IsTabStop), "the keyboard does not reach a control");
            form.Shown.Picture("create-empty"); double height = form.Shown.Frame.ActualHeight;

            // One reason; bad ones are red, good ones green. The window keeps its height.
            foreach (var (typed, title, text, back, bars) in new[]
            {
                ("Kp7w!x", "Ненадёжный пароль", "Можно подобрать за 34 дня|Всего 6 символов. Лучше от 12.", "BadBack", 2), ("Qwerty123456", "Ненадёжный пароль", "Можно подобрать меньше чем за секунду|Добавьте ещё 10 случайных символов.", "BadBack", 1),
                ("P@ssw0rd2026", "Ненадёжный пароль", "Можно подобрать меньше чем за секунду|Добавьте ещё 10 случайных символов.", "BadBack", 1), ("Vesna-Sochi2026", "Ненадёжный пароль", "Можно подобрать за 5 минут|Добавьте ещё 8 случайных символов.", "BadBack", 1),
                ("aaaaaaaaaaaa", "Ненадёжный пароль", "Можно подобрать меньше чем за секунду|Добавьте ещё 11 случайных символов.", "BadBack", 1), ("kp7Rw2xQ9aaaa", "Средний пароль", "Добавьте ещё 2 случайных символа.", "Panel", 3),
                ("582039174625", "Ненадёжный пароль", "Можно подобрать за 46 дней|Одни цифры. Добавьте буквы и символы.", "BadBack", 2), ("kq", "Ненадёжный пароль", "Можно подобрать меньше чем за секунду|Всего 2 символа. Лучше от 12.", "BadBack", 1),
                ("kp7Rw2xQ9m!", "Средний пароль", "Всего 11 символов. Лучше от 12.", "Panel", 3), ("kqztwxbhdfnr", "Средний пароль", "Можно подобрать за 12 тыс. лет|Время верно для случайного пароля.", "Panel", 3),
                ("kqztwxbhdfnrjt", "Хороший пароль", "Время верно для случайного пароля.", "GoodBack", 4), ("kp7Rw2xQ9m!Tz4", "Отличный пароль", "Можно подобрать за 615 трлн лет|Время верно для случайного пароля.", "GoodBack", 5),
                ("Masha1990!kp7Rw2xQ9m", "Отличный пароль", "Можно подобрать за 6,5 трлн лет|Время верно для случайного пароля.", "GoodBack", 5)
            })
            {
                form.First.Password = typed; string words = form.Text; bool bad = back == "BadBack";
                Assert(form.Title == title && words.Contains(text) && form.Back == Paint(back) && form.IsMarked == bad && form.Bars.Count(bar => bar != Paint("StrengthTrack")) == bars, $"“{typed}”: {words}");
                Assert(Math.Abs(form.Shown.Frame.ActualHeight - height) < 0.5, $"“{typed}” changes the height of the window: {height} → {form.Shown.Frame.ActualHeight}");
                if (typed is "Kp7w!x" or "Vesna-Sochi2026" or "kqztwxbhdfnr" or "Masha1990!kp7Rw2xQ9m" or "kp7Rw2xQ9m!Tz4") form.Shown.Picture("create-" + typed.Length + (bad ? "-bad" : ""));
            }

            // A short and bad password is taken. Nothing but an empty one and another repeated one is not.
            form.First.Password = "kq"; Assert(!form.Ok.IsEnabled && !form.Text.Contains("не совпадают"), "nothing is repeated yet"); form.Second.Password = "k"; Assert(!form.Ok.IsEnabled && !form.Text.Contains("не совпадают"), "half of the same password is called another one");
            form.Second.Password = "kz"; Assert(!form.Ok.IsEnabled && form.Text.Contains("Пароли не совпадают."), "another password"); form.Second.Password = "kq"; Assert(form.Ok.IsEnabled && !form.Text.Contains("не совпадают") && form.Accepts(), "a short password is forbidden");
            form.First.Password = form.Second.Password = "            "; Assert(!form.Accepts() && form.Text.Contains("Поле не может быть пустым."), "only spaces");

            // Showing and hiding; both ways of typing are one password.
            form.First.Password = "Fictional-typed-1"; Click(form.Eye("first")); Assert(form.Seen("first") is { Visibility: Visibility.Visible, Text: "Fictional-typed-1", CanUndo: false } && form.First.Visibility == Visibility.Collapsed && form.Seen("second").Visibility == Visibility.Collapsed && (string)form.Eye("first").ToolTip == "Скрыть пароль", "the eye does not show the password");
            form.Seen("first").Text = "Fictional-typed-22"; Assert(form.First.Password == "Fictional-typed-22" && form.Counter("first") == "18 символов" && !form.Seen("first").CanUndo, "typing into the shown field"); form.Shown.Picture("create-shown");
            Click(form.Eye("first")); Assert(form.Seen("first") is { Visibility: Visibility.Collapsed, Text: "" } && form.First is { Visibility: Visibility.Visible, Password: "Fictional-typed-22" }, "hiding again");

            // Generated: 14 characters, on the screen, the second field is empty and hidden.
            Click(form.Eye("second")); form.Second.Password = "Fictional-typed-22"; Click(form.Generate); string made = form.First.Password;
            Assert(made.Length == 14 && form.Seen("first").Visibility == Visibility.Visible && form.Seen("first").Text == made && form.Second.Password == "" && form.Seen("second").Text == "" && form.Title == "Отличный пароль" && !form.Ok.IsEnabled, "generating: " + form.Title); Click(form.Generate); Assert(form.First.Password != made && form.First.Password.Length == 14, "the same password again");
            form.First.Password = "kp7Rw2xQ9m!Tz4";

            // The explanation lies over this window and changes nothing in it.
            form.Second.Password = "kp7R"; Click(form.Question); Assert(helps.Count == 1 && helps[0].Title == howLong && Words(form.Question).EndsWith(howLong), "the explanation did not open"); var help = Show(helps[0], 744);
            var close = Inside<Button>(help.Frame).Single(button => button.IsCancel); Click(close); Assert(!Inside<Button>(help.Frame).Any(button => button.IsDefault) && form.First.Password == "kp7Rw2xQ9m!Tz4" && form.Second.Password == "kp7R" && form.Seen("first").Text == "kp7Rw2xQ9m!Tz4", "closing the explanation changed the fields"); helps.Clear();

            // Closing by time clears the fields: the shown one too, and dots come back.
            form.Window.GetType().GetMethod("Clear")!.Invoke(form.Window, null); Assert(form.First.Password + form.Second.Password + form.Seen("first").Text + form.Seen("second").Text == "" && form.Seen("first").Visibility == Visibility.Collapsed && form.Title == "Введите пароль" && !form.Ok.IsEnabled && form.Counter("first") == "0 символов", "the fields are not cleared");
            form.First.Password = form.Second.Password = "kp7Rw2xQ9m!T"; Assert(form.Accepts(), "a strong password is not taken"); return true;
        });
        Assert(result == "kp7Rw2xQ9m!T", "the password was not given back");
        // The question for the password of another file has no hints.
        Set("showPrompt", Prompting(prompt => { var shown = Show((Window)prompt, 434); Assert(Of(prompt, "creation") is null && !shown.Text.Contains("символов") && Inside<Button>(shown.Frame).Count() == 2, "hints in the window of opening: " + shown.Text); return false; }));
        Assert(Call("Prompt", T("Открытие хранилища"), T("Введите главный пароль"), true, false, "", "", null) is null, "a refused question");

        // ----- The start screen: only the question -----
        void Lay(double width) { for (int pass = 0; pass < 2; pass++) { Idle(); view.Measure(new Size(width, 721)); view.Arrange(new Rect(0, 0, width, 721)); view.UpdateLayout(); } }
        void Save(string name, double width) { Lay(width); var bitmap = new RenderTargetBitmap((int)width, 721, 96, 96, PixelFormats.Pbgra32); var back = new DrawingVisual(); using (var draw = back.RenderOpen()) draw.DrawRectangle(Paint("Surface"), null, new Rect(0, 0, width, 721)); bitmap.Render(back); bitmap.Render(view); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(Path.Combine(root, name + ".png")); encoder.Save(file); }
        string path = Path.Combine(root, "demo-vault.kdbx"); using (TestVault.Create(path, password)) { }
        var layout = new WindowLayout { RecentVaults = RecentVaultList.Empty.Touch(path, DateTime.UtcNow, 1) }; Set("layout", layout); Set("welcomePath", null); Call("UpdateWelcome"); Lay(1164);
        var question = Control<ContentControl>("RecentQuestion"); var field = Control<PasswordBox>("RecentPassword"); field.Password = "Fictional-typed"; Lay(1164);
        Assert(question.IsVisible || question.Visibility == Visibility.Visible, "no question on the start screen"); Assert(Words(question) == "?|" + howStrong && !Words(Control<Border>("RecentCard")).Contains("символ"), "the card: " + Words(Control<Border>("RecentCard"))); Save("start", 1164);
        Click((Button)question.Content); Assert(helps.Count == 1 && helps[0].Title == howStrong && field.Password == "Fictional-typed" && Get("session") is null, "the question of the start screen"); string strong = Show(helps[0], 744).Text; Assert(strong.StartsWith(howStrong + "|") && !strong.Contains(howLong), "the title: " + strong); helps.Clear();
        Set("layout", new WindowLayout { RecentVaults = RecentVaultList.Empty.Touch(Path.Combine(root, "gone.kdbx"), DateTime.UtcNow) }); Call("UpdateWelcome"); Lay(1164); Assert(question.Visibility == Visibility.Collapsed, "a question about a password without a field for it"); Set("layout", layout); Call("UpdateWelcome");

        // ----- The explanation -----
        var explained = Explain(howLong, 1180); var page = Show(explained, 744); string text = page.Text; page.Picture("help");
        foreach (string part in new[]
        {
            "Тот, кто получит файл хранилища, сможет подбирать пароль сколько угодно. Чем пароль длиннее и случайнее, тем дольше подбор.", "Случайный пароль из генератора|12+ символов|kp7Rw2xQ9m!T|Подбор займёт миллионы лет даже на 10 000 серверных видеокарт.", "1|Попробуйте сами|Среднее время подбора случайного пароля.|8 символов",
            "2|Не придумывайте пароль сами|Время выше верно только для случайного пароля. Придуманные пароли подбирают по словарям и частым схемам, поэтому даже длинный могут найти быстро.", "× Подберут быстро|Masha1990!|—|имя и год|Qwerty123456|—|ряд клавиатуры|P@ssw0rd2026|—|слово с заменой букв", "✓ Надёжно|kp7Rw2xQ9m!T|—|случайный, из генератора",
            "3|Запишите главный пароль|Если вы его забудете, открыть хранилище не сможет никто. Сбросить или восстановить пароль нельзя. Запишите его на бумаге и храните в надёжном месте.",
            "4|Ссылки и документация|Время при создании хранилища посчитано для 100 серверных видеокарт.|Время рассчитано по замеру [1]: одна серверная видеокарта NVIDIA L40S проверяет 1 256 паролей в секунду с теми же настройками Argon2id, что у хранилища: 64 МБ памяти, 3 прохода. Новое оборудование может быть быстрее, поэтому берите пароль с запасом.",
            "1.|2025|Замеры скорости подбора Argon2id|2.|2026|CyberInsider: как Argon2 замедляет подбор на видеокартах|3.||RFC 9106: описание Argon2",
            "Обычный ноутбук|2,6 тыс. лет|1 серверная видеокарта|36 лет|Ферма из 100 видеокарт|130 дней|10 000 видеокарт|1 день|Всего вариантов: 36^8 ≈ 10^12 · 36 символов в наборе"
        }) Assert(text.Contains(part), "not in the explanation: " + part + "\n" + text);
        // The slider and the sets.
        var slider = Inside<Slider>(page.Frame).Single(); var boxes = Inside<CheckBox>(page.Frame).ToArray(); Assert(slider is { Minimum: 4, Maximum: 20, Value: 8, Focusable: true } && boxes.Select(box => box.IsChecked).SequenceEqual([true, false, true, false]), "the calculator at first");
        slider.Value = 21; Assert(slider.Value == 20, "longer than the calculator goes"); foreach (var box in boxes) box.IsChecked = true; text = page.Text; Assert(text.Contains("20 символов") && text.Contains("10^30 лет — дольше возраста Вселенной") && text.Contains("95^20 ≈ 10^39 · 95 символов в наборе"), "twenty characters: " + text); page.Picture("help-strong");
        slider.Value = 4; foreach (var box in boxes.Take(3)) box.IsChecked = false; Assert(page.Text.Contains("4 символа") && page.Text.Contains("33^4"), "only symbols: " + page.Text); boxes[3].IsChecked = false; Assert(page.Text.Contains("Выберите хотя бы один набор символов.") && !page.Text.Contains("Всего вариантов"), "without a set: " + page.Text); boxes[2].IsChecked = true; Assert(page.Text.Contains("меньше секунды"), "four digits: " + page.Text);
        // A browser only by a click.
        Assert(opened.Count == 0, "a page was opened by itself"); foreach (var link in Inside<Button>(page.Frame).Where(button => (button.Tag as string)?.StartsWith("link") == true)) { Assert(link.ToolTip as string is { } address && address.StartsWith("https://"), "the address is not told"); Click(link); }
        Assert(opened.Select(uri => uri.AbsoluteUri).SequenceEqual(["https://gist.github.com/mimi89999/c4230180104de3de4c441953fee22ea3", "https://cyberinsider.com/argon2-algorithm-dramatically-slows-password-cracking-by-high-end-gpus/", "https://www.rfc-editor.org/rfc/rfc9106"]), "the links: " + string.Join(" ", opened)); opened.Clear();
        // On a low screen it scrolls and "Close" stays in sight.
        page.Lay(500); var bottom = Inside<Button>(page.Frame).Single(button => button.IsCancel); Assert(bottom.TranslatePoint(new Point(0, bottom.ActualHeight), page.Frame).Y <= 500 && Inside<ScrollViewer>(page.Frame).First().ScrollableHeight > 100, "a low window"); explained.Close();

        // ----- Every language, wide and narrow: translated, nothing is cut, Arabic from right to left -----
        var problems = new List<string>(); var titles = new HashSet<string>();
        for (int language = 0; language < 10; language++)
        {
            Call("SetLanguage", language);
            void Look(Shown shown, string name)
            {
                shown.Picture($"{name}-language-{language}"); string words = shown.Text;
                if (language > 0) Assert(!words.Any(letter => letter is >= 'а' and <= 'я' or >= 'А' and <= 'Я'), $"not translated, language {language}, {name}: {words}");
                Assert(!words.Contains("{0}") && !words.Contains("{1}") && !words.Contains('*'), $"a mark is left, language {language}, {name}: {words}");
                foreach (var block in Inside<TextBlock>(shown.Frame).Where(block => block.ActualWidth > 0)) { string said = new TextRange(block.ContentStart, block.ContentEnd).Text; Assert((block.FlowDirection == FlowDirection.RightToLeft) == said.Any(letter => letter is >= '\u0600' and <= '\u06FF'), $"language {language}, {name}: the direction of “{said}”"); }
                problems.AddRange(FontFit.Problems(shown.Frame, FontNames.Default).Where(problem => !problem.StartsWith("another font", StringComparison.Ordinal) && !problem.StartsWith("made-up", StringComparison.Ordinal)).Select(problem => $"{language} {name}: {problem}"));
            }
            foreach (var (size, width) in new[] { ("wide", 872.0), ("narrow", 434.0) })
                Create(form =>
                {
                    titles.Add(form.Window.Title); form.Shown.Lay(); double height = form.Shown.Frame.ActualHeight;
                    foreach (string typed in new[] { "", "Kp7w!x", "Qwerty123456", "kp7Rw2xQ9m!Tz4", "Masha1990!kp7Rw2xQ9m" })
                    {
                        form.First.Password = typed; form.Second.Password = typed.Length > 0 ? "zz" : ""; Look(form.Shown, $"create-{size}-{typed.Length}");
                        Assert(Math.Abs(form.Shown.Frame.ActualHeight - height) < 0.5, $"language {language}, {size}: “{typed}” changes the height of the window: {height} → {form.Shown.Frame.ActualHeight}");
                    }
                    Point Place(FrameworkElement part) => part.TranslatePoint(new Point(), form.Shown.Frame);
                    Assert(size == "wide" ? Place(form.Panel).X > Place(form.Fields).X + form.Fields.ActualWidth : Place(form.Panel).Y >= Place(form.Fields).Y + form.Fields.ActualHeight, $"language {language}, {size}: the place of the rating");
                    var button = form.Generate; Assert(button.TranslatePoint(new Point(button.ActualWidth, 0), form.Fields).X <= form.Fields.ActualWidth + 0.5 && form.First.ActualWidth > 190, $"language {language}, {size}: the row of the password does not fit"); return false;
                }, width);
            foreach (var (size, main, width) in new[] { ("wide", 1180.0, 744.0), ("narrow", 460.0, 444.0), ("smallest", 460.0, 364.0) }) { var one = Explain(howStrong, main); titles.Add(one.Title); Look(Show(one, width), "help-" + size); one.Close(); }
            foreach (double width in new[] { 1164.0, 444.0 }) { if ((bool)Get("compact")! != width < 600) Call("SetCompact", width < 600); Lay(width); if (language > 0) Assert(!Words(question).Any(letter => letter is >= 'а' and <= 'я'), "the question of the start screen, language " + language); var link = (Button)question.Content; Assert(link.TranslatePoint(new Point(link.ActualWidth, 0), view).X <= width && link.ActualHeight > 10, "the question leaves the window, language " + language); if (language is 0 or 1 or 5) Save($"start-{width}-language-{language}", width); }
        }
        Call("SetCompact", false);
        Assert(titles.Count == 20 && problems.Count == 0, $"{titles.Count} titles, {problems.Count} places do not fit: " + string.Join("; ", problems.Take(8)));

        // ----- The forms of numbers -----
        const double year = MasterPassword.YearSeconds; string[] codes = ["ru", "en", "zh", "hi", "es", "ar", "fr", "bn", "pt", "id"];
        foreach (var (code, seconds, wanted) in new[]
        {
            ("ru", 0.2, "меньше секунды"), ("ru", 1, "1 секунда"), ("ru", 2, "2 секунды"), ("ru", 11, "11 секунд"), ("ru", 21, "21 секунда"), ("ru", 180, "3 минуты"), ("ru", 5 * 3600, "5 часов"), ("ru", 86400, "1 день"), ("ru", 112 * 86400, "112 дней"),
            ("ru", year, "1 год"), ("ru", 23 * year, "23 года"), ("ru", 111 * year, "111 лет"), ("ru", 1500 * year, "1,5 тыс. лет"), ("ru", 999_990 * year, "1 млн лет"), ("ru", 2.5e9 * year, "2,5 млрд лет"), ("ru", 5e13 * year, "50 трлн лет — дольше возраста Вселенной"), ("ru", 3e24 * year, "10^24 лет — дольше возраста Вселенной"),
            ("en", 60, "1 minute"), ("en", 120, "2 minutes"), ("en", 1.2e6 * year, "1.2 million years"), ("zh", 5000 * year, "5,000 年"), ("zh", 3e4 * year, "3 万年"), ("zh", 2e8 * year, "2 亿年"), ("hi", 3e5 * year, "3 लाख साल"), ("bn", 2e7 * year, "2 কোটি বছর"),
            ("es", 1e6 * year, "1 millón de años"), ("es", 2e6 * year, "2 millones de años"), ("fr", 1.5e6 * year, "1,5 million d’années"), ("fr", 2e6 * year, "2 millions d’années"), ("pt", 1.5e9 * year, "1,5 bilhão de anos"), ("id", 3e6 * year, "3 juta tahun"),
            ("ar", 1, "1 ثانية"), ("ar", 2, "ثانيتان"), ("ar", 5, "5 ثوانٍ"), ("ar", 11, "11 ثانية"), ("ar", 2 * year, "سنتان"), ("ar", 7 * year, "7 سنوات"), ("ar", 100 * year, "100 سنة"), ("ar", 103 * year, "103 سنوات"), ("ar", 100 * 86400, "100 يوم"), ("ar", 12 * 86400, "12 يومًا")
        })
        {
            Call("SetLanguage", Array.IndexOf(codes, code)); object words = Call("get_PasswordWords")!;
            string told = ((string)words.GetType().GetMethod("Time")!.Invoke(words, [seconds])!).Replace("\u200E", "").Replace('\u00A0', ' ').Replace('\u202F', ' '); Assert(told == wanted, $"{code}, {seconds}: “{told}” and not “{wanted}”");
        }
        foreach (var (code, seconds, wanted) in new[] { ("ru", 1, "Можно подобрать за 1 секунду"), ("ru", 21 * 60, "Можно подобрать за 21 минуту"), ("ru", 2 * 3600, "Можно подобрать за 2 часа"), ("ar", 2 * year, "يمكن تخمينها خلال سنتين") })
        { Call("SetLanguage", Array.IndexOf(codes, code)); object words = Call("get_PasswordWords")!; string told = (string)words.GetType().GetMethod("Within")!.Invoke(words, [seconds])!; Assert(told == wanted, $"{code}, {seconds}: “{told}” and not “{wanted}”"); }
        foreach (var (code, count, wanted) in new[] { ("ru", 1, "1 случайный символ"), ("ru", 4, "4 случайных символа"), ("ru", 11, "11 случайных символов"), ("en", 1, "1 random character"), ("ar", 2, "حرفين عشوائيين"), ("ar", 3, "3 أحرف عشوائية") })
        { Call("SetLanguage", Array.IndexOf(codes, code)); object words = Call("get_PasswordWords")!; string told = (string)words.GetType().GetMethod("RandomCharacters")!.Invoke(words, [count])!; Assert(told == wanted, $"{code}, {count}: “{told}” and not “{wanted}”"); }
        foreach (var (code, count, wanted) in new[] { ("ru", 0, "0 символов"), ("ru", 21, "21 символ"), ("ru", 12, "12 символов"), ("ru", 23, "23 символа"), ("en", 1, "1 character"), ("fr", 0, "0 caractère"), ("ar", 1, "1 حرف"), ("ar", 2, "حرفان"), ("ar", 10, "10 أحرف"), ("ar", 12, "12 حرفًا") })
        { Call("SetLanguage", Array.IndexOf(codes, code)); object words = Call("get_PasswordWords")!; string told = (string)words.GetType().GetMethod("Characters")!.Invoke(words, [count])!; Assert(told == wanted, $"{code}, {count}: “{told}” and not “{wanted}”"); }

        // ----- The themes: pictures; the colours are checked by ThemePairs -----
        Call("SetLanguage", 0);
        foreach (var theme in ThemeNames.All)
        {
            ThemeAudit.Apply(theme.Id);
            Create(form => { form.First.Password = "Qwerty123456"; form.Shown.Picture("theme-" + theme.Id + "-create-weak"); form.First.Password = "kp7Rw2xQ9m!Tz4"; Click(form.Eye("first")); form.Shown.Picture("theme-" + theme.Id + "-create"); return false; });
            var one = Explain(howLong, 1180); var shown = Show(one, 744); Inside<Slider>(shown.Frame).Single().Value = 10; shown.Picture("theme-" + theme.Id + "-help"); one.Close();
            if (theme.Id == "nord") Save("theme-nord-start", 1164);
        }
        ThemeAudit.Apply(null);
        field.Clear(); foreach (var (name, value) in before) Set(name, value); Call("UpdateWelcome");
        Assert(opened.Count == 0 && helps.Count == 0, "something was opened by itself");
        Console.WriteLine("PASS master password: a new vault, the question on the start screen, the explanation, 10 languages, wide and narrow, 16 themes");
    }
}
