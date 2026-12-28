using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>
/// "Which length should the password have?" (password-strength-mockup.html): the explanation with a calculator. It knows nothing
/// about the password of the user. A website is opened only by a click on a link.
/// </summary>
internal sealed class PasswordHelpWindow : Window
{
    private const double NarrowWidth = 600;
    private const string Example = "kp7Rw2xQ9m!T";
    private static readonly (string Name, double Rate)[] Attackers =
        [("Обычный ноутбук", MasterPassword.Laptop), ("1 серверная видеокарта", MasterPassword.Card), ("Ферма из 100 видеокарт", MasterPassword.Farm), ("10 000 видеокарт", MasterPassword.LargeFarm)];
    private static readonly (string Name, string Address, string Year)[] Sources =
    [
        ("Замеры скорости подбора Argon2id", "https://gist.github.com/mimi89999/c4230180104de3de4c441953fee22ea3", "2025"),
        ("CyberInsider: как Argon2 замедляет подбор на видеокартах", "https://cyberinsider.com/argon2-algorithm-dramatically-slows-password-cracking-by-high-end-gpus/", "2026"),
        ("RFC 9106: описание Argon2", "https://www.rfc-editor.org/rfc/rfc9106", "")
    ];

    private readonly PasswordWords words;
    private readonly Action<Uri> open;
    private readonly Slider length = new() { Minimum = 4, Maximum = 20, Value = 8, IsSnapToTickEnabled = true, TickFrequency = 1, SmallChange = 1, LargeChange = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock lengthText = new() { FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Paint.AccentInk, TextAlignment = TextAlignment.Right, MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };
    private readonly (CheckBox Box, CharacterSets Set)[] sets;
    private readonly StackPanel attackers = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock variants = new() { FontSize = 12, Foreground = Paint.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Grid examples = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly Border bad, good;
    private bool? narrow;

    /// <remarks>The caller sets <see cref="Window.Owner"/> before showing it.</remarks>
    /// <param name="question">The words that were pressed.</param>
    public PasswordHelpWindow(PasswordWords words, string question, bool narrow, Action<Uri> open)
    {
        (this.words, this.open) = (words, open);
        Title = question;
        Width = narrow ? 460 : 760; MinWidth = 380; MinHeight = 360; SizeToContent = SizeToContent.Height; MaxHeight = SystemParameters.WorkArea.Height * 0.92;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = Paint.Surface; Foreground = Paint.Text; UiFonts.Follow(this); FontSize = 14;
        GeneratorWindow.UseAccent(Resources);

        var body = new StackPanel { Margin = new Thickness(24, 14, 24, 20) };
        body.Children.Add(Answer());

        var self = Section(body, "1", "Попробуйте сами");
        self.Children.Add(Small(T("Среднее время подбора случайного пароля.")));
        var top = new DockPanel();
        DockPanel.SetDock(lengthText, Dock.Right);
        lengthText.Margin = new Thickness(14, 0, 0, 0);
        AutomationProperties.SetName(length, T("Длина"));
        top.Children.Add(lengthText); top.Children.Add(length);
        var choices = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        sets = [.. new[] { ("строчные a–z", CharacterSets.Lower, true), ("заглавные A–Z", CharacterSets.Upper, false), ("цифры 0–9", CharacterSets.Digits, true), ("символы !@#", CharacterSets.Symbols, false) }.Select(one =>
        {
            var box = new CheckBox { IsChecked = one.Item3, Content = new TextBlock { Text = words.Set(one.Item1) }, MinWidth = 0, Margin = new Thickness(0, 2, 18, 2), VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(box, words.Set(one.Item1));
            box.Checked += (_, _) => Calculate(); box.Unchecked += (_, _) => Calculate();
            choices.Children.Add(box);
            return (box, one.Item2);
        })];
        var calculator = new StackPanel();
        foreach (UIElement part in new UIElement[] { top, choices, attackers, variants }) calculator.Children.Add(part);
        self.Children.Add(new Border { Child = calculator, Background = Paint.Panel, BorderBrush = Paint.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 8, 0, 0) });

        var own = Section(body, "2", "Не придумывайте пароль сами");
        own.Children.Add(Paragraph(T("Время выше верно только для случайного пароля. Придуманные пароли подбирают по словарям и частым схемам, поэтому даже длинный могут найти быстро.")));
        bad = Examples("×", "Подберут быстро", Paint.BadBack, Paint.BadLine, Paint.BadInk, ("Masha1990!", "имя и год"), ("Qwerty123456", "ряд клавиатуры"), ("P@ssw0rd2026", "слово с заменой букв"));
        good = Examples("✓", "Надёжно", Paint.GoodBack, Paint.GoodLine, Paint.GoodInk, (Example, "случайный, из генератора"));
        examples.Children.Add(bad); examples.Children.Add(good);
        own.Children.Add(examples);

        var write = Section(body, "3", "Запишите главный пароль");
        write.Children.Add(new Border { Background = Paint.WarnBack, BorderBrush = Paint.WarnLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 6, 0, 0),
            Child = new TextBlock { Text = T("Если вы его забудете, открыть хранилище не сможет никто. Сбросить или восстановить пароль нельзя. Запишите его на бумаге и храните в надёжном месте."), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Paint.WarnInk } });

        var documents = Section(body, "4", "Ссылки и документация");
        documents.Children.Add(Paragraph(T("Время при создании хранилища посчитано для 100 серверных видеокарт.")));
        documents.Children.Add(Paragraph(T("Время рассчитано по замеру [1]: одна серверная видеокарта NVIDIA L40S проверяет 1 256 паролей в секунду с теми же настройками Argon2id, что у хранилища: 64 МБ памяти, 3 прохода. Новое оборудование может быть быстрее, поэтому берите пароль с запасом.")));
        for (int n = 0; n < Sources.Length; n++) documents.Children.Add(Source(n + 1, Sources[n]));

        var head = new StackPanel { Margin = new Thickness(24, 16, 24, 12) };
        head.Children.Add(new TextBlock { Text = question, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Paint.AccentInk, TextWrapping = TextWrapping.Wrap });
        head.Children.Add(new TextBlock { Text = T("Тот, кто получит файл хранилища, сможет подбирать пароль сколько угодно. Чем пароль длиннее и случайнее, тем дольше подбор."), FontSize = 13, Foreground = Paint.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        // Esc closes this window only: the one behind it waits.
        var close = new Button { Content = T("Закрыть"), IsCancel = true, Margin = new Thickness(0), Padding = new Thickness(16, 7, 16, 7), HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FocusVisualStyle = null };
        var page = new DockPanel();
        var above = new Border { Child = head, BorderBrush = Paint.LineSoft, BorderThickness = new Thickness(0, 0, 0, 1) };
        var below = new Border { Child = close, BorderBrush = Paint.LineSoft, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(24, 10, 24, 12) };
        DockPanel.SetDock(above, Dock.Top); DockPanel.SetDock(below, Dock.Bottom);
        page.Children.Add(above); page.Children.Add(below); page.Children.Add(scroll);
        page.SizeChanged += (_, _) => Place(page.ActualWidth);
        Content = page;
        Loaded += (_, _) => scroll.Focus(); // The arrows scroll at once, Tab goes to the slider.

        length.ValueChanged += (_, _) => Calculate();
        Place(Width);
    }

    /// <summary>"10 000" is not torn apart at the end of a line.</summary>
    private string T(string text) => Regex.Replace(words.T(text), "(?<=[0-9]) (?=[0-9]{3})", "\u00A0");

    /// <summary>In a narrow window the bar of an attacker is under its words, and the two lists of examples one under the other.</summary>
    private void Place(double width)
    {
        bool small = width < NarrowWidth;
        if (small == narrow) return;
        narrow = small;
        examples.ColumnDefinitions.Clear(); examples.RowDefinitions.Clear();
        if (small) { examples.RowDefinitions.Add(new() { Height = GridLength.Auto }); examples.RowDefinitions.Add(new() { Height = GridLength.Auto }); }
        else { examples.ColumnDefinitions.Add(new()); examples.ColumnDefinitions.Add(new()); }
        Grid.SetRow(good, small ? 1 : 0); Grid.SetColumn(good, small ? 0 : 1);
        good.Margin = small ? new Thickness(0, 8, 0, 0) : new Thickness(5, 0, 0, 0);
        bad.Margin = small ? new Thickness(0) : new Thickness(0, 0, 5, 0);
        Calculate();
    }

    // ----- The calculator -----

    private void Calculate()
    {
        int count = (int)Math.Round(length.Value);
        lengthText.Text = words.Characters(count);
        attackers.Children.Clear();
        var chosen = sets.Where(one => one.Box.IsChecked == true).Aggregate(CharacterSets.None, (all, one) => all | one.Set);
        int pool = MasterPassword.PoolOf(chosen);
        if (pool == 0) { attackers.Children.Add(Small(T("Выберите хотя бы один набор символов."))); variants.Text = ""; return; }
        double log10 = MasterPassword.Log10Of(count, pool);
        foreach (var (name, rate) in Attackers) attackers.Children.Add(Attacker(T(name), MasterPassword.Seconds(log10, rate)));
        variants.Text = T("Всего вариантов: {0} ≈ {1} · {2} в наборе").Replace("{0}", PasswordWords.Variants(pool, count)).Replace("{1}", PasswordWords.Power(log10)).Replace("{2}", words.Characters(pool));
    }

    private Grid Attacker(string name, double seconds)
    {
        var level = MasterPassword.LevelOf(seconds);
        // From an hour to a million million years, each step ten times longer.
        double part = Math.Clamp((Math.Log10(Math.Max(seconds, 1)) - 3.5) / (19.5 - 3.5), 0.02, 1);
        var bar = new Grid { Height = 12, VerticalAlignment = VerticalAlignment.Center };
        bar.ColumnDefinitions.Add(new() { Width = new GridLength(part, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new() { Width = new GridLength(1 - part, GridUnitType.Star) });
        var track = new Border { Background = Paint.Surface, BorderBrush = Paint.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
        Grid.SetColumnSpan(track, 2);
        bar.Children.Add(track);
        bar.Children.Add(new Border { Background = MasterPasswordView.BarOf(level), CornerRadius = new CornerRadius(6), MinWidth = 8 });
        var who = new TextBlock { Text = name, FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var time = new TextBlock { Text = words.Time(seconds), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = MasterPasswordView.InkOf(level), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        if (narrow == true)
        {
            row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new());
            row.RowDefinitions.Add(new() { Height = GridLength.Auto }); row.RowDefinitions.Add(new() { Height = GridLength.Auto });
            Grid.SetColumn(time, 1); Grid.SetRow(bar, 1); Grid.SetColumnSpan(bar, 2);
            bar.Margin = new Thickness(0, 3, 0, 0);
        }
        else
        {
            row.ColumnDefinitions.Add(new() { Width = new GridLength(175) }); row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new() { Width = new GridLength(190) });
            Grid.SetColumn(bar, 1); Grid.SetColumn(time, 2);
            bar.Margin = new Thickness(8, 0, 10, 0);
        }
        row.Children.Add(who); row.Children.Add(bar); row.Children.Add(time);
        return row;
    }

    // ----- The parts -----

    private Border Answer()
    {
        var card = new StackPanel();
        card.Children.Add(Small(T("Случайный пароль из генератора")));
        card.Children.Add(new TextBlock { Text = T("12+ символов"), FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Paint.AccentInk, TextWrapping = TextWrapping.Wrap });
        card.Children.Add(Code(Example, new Thickness(0, 4, 0, 0)));
        var inside = new StackPanel();
        inside.Children.Add(new Border { Child = card, Background = Paint.Surface, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 10) });
        var note = new TextBlock { FontSize = 13, Foreground = Paint.GoodInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        note.Inlines.AddRange(PasswordWords.Bold(T("Подбор займёт *миллионы лет* даже на 10 000 серверных видеокарт.")));
        inside.Children.Add(note);
        return new() { Child = inside, Background = Paint.GoodBack, BorderBrush = Paint.GoodLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12) };
    }

    private StackPanel Section(StackPanel body, string number, string name)
    {
        var head = new DockPanel();
        head.Children.Add(new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Paint.Accent, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = number, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Paint.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        head.Children.Add(new TextBlock { Text = T(name), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var section = new StackPanel();
        section.Children.Add(head);
        body.Children.Add(new Border { Child = section, BorderBrush = Paint.LineSoft, BorderThickness = new Thickness(0, body.Children.Count == 1 ? 0 : 1, 0, 0), Padding = new Thickness(0, 14, 0, 14) });
        return section;
    }

    private static TextBlock Paragraph(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
    private static TextBlock Small(string text) => new() { Text = text, FontSize = 12, Foreground = Paint.TextMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private static Border Code(string text, Thickness margin) => new() { Background = Paint.Track, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1), Margin = margin, HorizontalAlignment = HorizontalAlignment.Left,
        Child = new TextBlock { Text = text, FontFamily = new FontFamily("Consolas, Courier New"), FontSize = 13, Foreground = Paint.Text } };

    private Border Examples(string sign, string name, Brush back, Brush line, Brush ink, params (string Password, string Why)[] rows)
    {
        var list = new StackPanel();
        list.Children.Add(new TextBlock { Text = sign + " " + T(name), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        foreach (var (password, why) in rows)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(Code(password, new Thickness(0, 0, 7, 0)));
            // The dash is on its own: in Arabic it would stand on the other side of the words.
            var reason = new DockPanel();
            reason.Children.Add(new TextBlock { Text = "—", FontSize = 13, Margin = new Thickness(0, 0, 5, 0) });
            reason.Children.Add(new TextBlock { Text = T(why), FontSize = 13, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(reason);
            list.Children.Add(row);
        }
        return new() { Child = list, Background = back, BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 10) };
    }

    private DockPanel Source(int number, (string Name, string Address, string Year) source)
    {
        var link = new Button { Content = new TextBlock { Text = T(source.Name), FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = Paint.AccentInk, TextDecorations = TextDecorations.Underline }, Style = (Style)FindResource("TextButton"), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = source.Address, Tag = "link" + number };
        AutomationProperties.SetName(link, T(source.Name));
        AutomationProperties.SetHelpText(link, source.Address);
        link.Click += (_, _) => open(new Uri(source.Address));
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        var year = new TextBlock { Text = source.Year, FontSize = 13, Foreground = Paint.TextMuted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 0, 1) };
        DockPanel.SetDock(year, Dock.Right);
        row.Children.Add(new TextBlock { Text = number + ".", FontSize = 13, Foreground = Paint.TextMuted, Width = 22 });
        row.Children.Add(year);
        row.Children.Add(link);
        return row;
    }
}
