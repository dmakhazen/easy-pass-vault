using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>
/// The two fields of a new vault and beside them, in a narrow window under them, what is thought of the password
/// (window-password-final.html). A bad one is only told, nothing is forbidden.
/// </summary>
internal sealed class MasterPasswordView : Grid
{
    private const double NarrowWidth = 640;
    private static readonly (CharacterSets Set, string Name)[] Sets =
        [(CharacterSets.Lower, "строчные a–z"), (CharacterSets.Upper, "заглавные A–Z"), (CharacterSets.Digits, "цифры 0–9"), (CharacterSets.Symbols, "символы !@#")];
    private const string NoPassword = "Введите пароль", Bad = "Ненадёжный пароль", RightForRandom = "Время верно для случайного пароля.", NotYet = "Оценка появится здесь.";
    private static readonly PasswordFault[] Faults = [PasswordFault.CommonWord, PasswordFault.FewCharacters, PasswordFault.WordAndDigits, PasswordFault.OnlyDigits, PasswordFault.Short];

    private readonly PasswordWords words;
    private readonly PasswordBox password, repeat;
    private readonly SecretField first, second;
    private readonly StackPanel fields = new();
    private readonly TextBlock error = new() { Foreground = Paint.BadInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Border panel = new() { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(18, 16, 18, 12) };
    private readonly TextBlock title = new() { FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Border[] bars = [.. Enumerable.Range(0, 5).Select(_ => new Border { Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 0) })];
    private readonly TextBlock time = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock reason = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) };
    private readonly WrapPanel chips = new() { Margin = new Thickness(0, 10, 0, 0) };
    private bool? narrow;

    /// <summary>The question under the fields was pressed: its words are the title of the explanation.</summary>
    public event Action<string>? Asked;
    public event Action? Changed;

    public MasterPasswordView(PasswordWords words, PasswordBox password, PasswordBox repeat)
    {
        (this.words, this.password, this.repeat) = (words, password, repeat);
        string name = words.T("Главный пароль"), again = words.T("Повторите главный пароль");
        (first, second) = (new(words, password, name), new(words, repeat, again));

        fields.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap });
        var generate = new Button { Content = Named("DiceIcon", words.T("Сгенерировать")), ToolTip = words.T("Сгенерировать {0} случайных символов").Replace("{0}", words.Whole(MasterPassword.GeneratedLength)), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(11, 7, 11, 7) };
        AutomationProperties.SetName(generate, words.T("Сгенерировать"));
        generate.Click += (_, _) => { repeat.Clear(); second.Show(false); first.Put(MasterPassword.Generate()); second.Focus(); };
        Generate = generate;
        // The button is second for the keyboard, after the field and its eye.
        var row = new Grid();
        row.ColumnDefinitions.Add(new() { MinWidth = 200 }); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        SetColumn(generate, 1);
        row.Children.Add(first); row.Children.Add(generate);
        fields.Children.Add(row);
        fields.Children.Add(new TextBlock { Text = again, Margin = new Thickness(0, 14, 0, 6), TextWrapping = TextWrapping.Wrap });
        fields.Children.Add(second);
        fields.Children.Add(error);
        var question = Question(words.T("Какой длины пароль стоит сделать?"), text => Asked?.Invoke(text));
        question.Margin = new Thickness(0, 4, 0, 0);
        fields.Children.Add(question);

        var inside = new StackPanel();
        inside.Children.Add(title);
        var scale = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, -4, 12) };
        foreach (var bar in bars) scale.Children.Add(bar);
        foreach (UIElement part in new UIElement[] { scale, time, reason, chips }) inside.Children.Add(part);
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        panel.Child = inside;
        Children.Add(fields); Children.Add(panel);
        inside.SizeChanged += (_, change) => { if (change.WidthChanged) KeepHeight(inside.ActualWidth); };
        SizeChanged += (_, change) => { if (change.WidthChanged) Place(ActualWidth); };

        first.Changed += () => { Judge(); Changed?.Invoke(); };
        second.Changed += () => Changed?.Invoke();
        Place(NarrowWidth);
        Judge();
    }

    public Button Generate { get; }
    public bool IsEmpty => password.SecurePassword.Length == 0;
    public bool IsSame => Compare((one, two) => one.SequenceEqual(two));
    /// <summary>What is typed so far may still become the same password.</summary>
    public bool MayBecomeSame => Compare((one, two) => one.StartsWith(two));
    private delegate bool Pair(ReadOnlySpan<char> first, ReadOnlySpan<char> second);
    private bool Compare(Pair compare) => SecretField.Look(password, one => { var letters = one.ToArray(); try { return SecretField.Look(repeat, two => compare(letters, two)); } finally { Array.Clear(letters); } });
    public void FocusFirst() => first.Focus();
    /// <summary>The fields are cleared by their owner; whoever types again starts with dots.</summary>
    public void Hide() { first.Show(false); second.Show(false); }
    public void Say(string text) { error.Text = text; TextOrder.Look(error); } // The line keeps its size, so nothing else tells of the new words.

    private void Place(double width)
    {
        bool small = width < NarrowWidth;
        if (small == narrow) return;
        narrow = small;
        ColumnDefinitions.Clear(); RowDefinitions.Clear();
        if (small) { RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new() { Height = GridLength.Auto }); }
        else { ColumnDefinitions.Add(new() { Width = new GridLength(452, GridUnitType.Star) }); ColumnDefinitions.Add(new() { Width = new GridLength(372, GridUnitType.Star) }); }
        SetRow(panel, small ? 1 : 0); SetColumn(panel, small ? 0 : 1);
        panel.Margin = small ? new Thickness(0, 14, 0, 0) : new Thickness(28, 0, 0, 0);
    }

    /// <summary>Every line gets the height of the longest words it may have to show, so nothing moves while the user types.</summary>
    private void KeepHeight(double width)
    {
        void Keep(TextBlock line, double wide, IEnumerable<string> texts)
        {
            var probe = new TextBlock { FontFamily = line.FontFamily, FontSize = line.FontSize, FontWeight = line.FontWeight, TextWrapping = TextWrapping.Wrap };
            double most = 0;
            foreach (string text in texts) { probe.Text = text; probe.Measure(new Size(wide, double.PositiveInfinity)); most = Math.Max(most, probe.DesiredSize.Height); }
            line.MinHeight = most;
        }
        Keep(title, width, new[] { NoPassword, Bad, NameOf(MasterLevel.Medium), NameOf(MasterLevel.Good), NameOf(MasterLevel.Excellent) }.Select(words.T));
        Keep(time, width, [words.T("Можно подобрать быстро"), .. new[] { 0, 50, 3000, 80_000, 364 * 86400.0, 999 * MasterPassword.YearSeconds, 999.4e15 * MasterPassword.YearSeconds, 1e300 }.Select(words.Within)]);
        Keep(reason, width, [words.T(NotYet), words.T(RightForRandom), .. Faults.Select(fault => TextOf(fault, MasterPassword.AdvisedLength - 1))]);
        Keep(error, Math.Max(200, fields.ActualWidth), new[] { "Пароли не совпадают.", "Поле не может быть пустым." }.Select(words.T));
        double chipsHeight = 0;
        foreach (bool on in new[] { true, false })
        {
            var probe = new WrapPanel();
            foreach (var (_, name) in Sets) { var chip = Chip(words.Set(name), on); ((TextBlock)chip.Child).FontFamily = title.FontFamily; probe.Children.Add(chip); }
            probe.Measure(new Size(width, double.PositiveInfinity));
            chipsHeight = Math.Max(chipsHeight, probe.DesiredSize.Height);
        }
        chips.MinHeight = chipsHeight;
    }

    private void Judge()
    {
        var now = SecretField.Look(password, MasterPassword.Estimate);
        bool empty = now.Length == 0;
        for (int n = 0; n < bars.Length; n++) bars[n].Background = !empty && n <= (int)now.Level ? BarOf(now.Level) : Paint.StrengthTrack;
        title.Text = words.T(empty ? NoPassword : now.IsBad ? Bad : NameOf(now.Level));
        title.Foreground = empty ? Paint.Text : now.IsBad ? Paint.BadInk : InkOf(now.Level);
        time.Text = empty ? "" : now.IsQuick ? words.T("Можно подобрать быстро") : words.Within(now.Seconds);
        reason.Text = empty ? words.T(NotYet) : now.Fault == PasswordFault.None ? words.T(RightForRandom) : TextOf(now.Fault, now.Length);
        foreach (var line in new[] { title, time, reason }) TextOrder.Look(line);
        chips.Children.Clear();
        foreach (var (set, name) in Sets) chips.Children.Add(Chip(words.Set(name), now.Sets.HasFlag(set)));
        first.IsMarked = !empty && now.IsBad;
        (panel.Background, panel.BorderBrush) = empty || now.Level == MasterLevel.Medium ? (Paint.Panel, Paint.Line) : now.IsBad ? (Paint.BadBack, Paint.BadLine) : (Paint.GoodBack, Paint.GoodLine);
    }

    private string TextOf(PasswordFault fault, int length) => fault switch
    {
        PasswordFault.CommonWord => words.T("В нём популярное слово или ряд клавиш. Такие пробуют первыми."),
        PasswordFault.FewCharacters => words.T("Почти все символы одинаковые."),
        PasswordFault.WordAndDigits => words.T("Обычное слово с цифрами. Такие пароли легко угадать."),
        PasswordFault.OnlyDigits => words.T("Одни цифры. Добавьте буквы и символы."),
        _ => words.T("Всего {0}. Лучше от 12.").Replace("{0}", words.Characters(length))
    };

    private static Border Chip(string name, bool on) => new()
    {
        CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), Padding = new Thickness(9, 1, 9, 2), Margin = new Thickness(0, 0, 6, 5),
        Background = on ? Paint.GoodBack : Paint.Surface, BorderBrush = on ? Paint.GoodLine : Paint.ChipLine,
        Child = new TextBlock { Text = name, FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = on ? Paint.GoodInk : Paint.TextMuted }
    };

    // ----- Shared with the explanation -----

    public static Brush BarOf(MasterLevel level) => level switch { MasterLevel.VeryWeak => Paint.StrengthWeak, MasterLevel.Weak => Paint.StrengthLow, MasterLevel.Medium => Paint.StrengthMedium, MasterLevel.Good => Paint.StrengthGood, _ => Paint.Accent };
    /// <summary>The same for words, dark or light enough to be read.</summary>
    public static Brush InkOf(MasterLevel level) => level switch { MasterLevel.VeryWeak => Paint.BadInk, MasterLevel.Weak or MasterLevel.Medium => Paint.WarnInk, _ => Paint.GoodInk };
    private static string NameOf(MasterLevel level) => level switch { MasterLevel.Medium => "Средний пароль", MasterLevel.Good => "Хороший пароль", _ => "Отличный пароль" };

    private static StackPanel Named(string icon, string name)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new Path { Data = (Geometry)Application.Current.FindResource(icon), Width = 16, Height = 16, Stroke = Paint.Text, StrokeThickness = 1.3, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        return line;
    }

    /// <summary>"?" in a circle and a question after it: a button without a frame.</summary>
    public static Button Question(string text, Action<string> asked)
    {
        var line = new DockPanel();
        line.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderBrush = Paint.AccentInk, BorderThickness = new Thickness(1.4), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = "?", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Paint.AccentInk, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        line.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Paint.AccentInk });
        var button = new Button { Content = line, Style = (Style)Application.Current.FindResource("TextButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => asked(text);
        return button;
    }
}
