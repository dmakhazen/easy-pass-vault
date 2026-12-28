using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>The steps of the first opening: a picture, a few words, where to set it, and the arrows. It changes no settings.</summary>
internal sealed class IntroductionView : Grid
{
    private const double UsualWidth = 640, NarrowWidth = 560;
    private readonly Introduction about;
    private readonly Func<string, string> T;
    private readonly Func<bool> moves;
    private readonly IntroductionPicture picture = new();
    private readonly Border box, pictureBox;
    private readonly StackPanel words = new();
    private readonly TextBlock title = new() { FontWeight = FontWeights.SemiBold, Foreground = Paint.TextStrong, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock text = new() { FontSize = 15, Foreground = Paint.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ContentControl path = new() { Focusable = false };
    private readonly DockPanel foot = new();
    private readonly TextBlock count = new() { Foreground = Paint.TextMuted, MinWidth = 52, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    private readonly Button skip, previous, next;
    private int step;

    /// <summary>"Skip" or "Done".</summary>
    public event Action? Left;

    public IntroductionView(Introduction about, Func<string, string> translate, Func<bool> moves)
    {
        (this.about, T, this.moves) = (about, translate, moves);
        skip = new Button { Style = (Style)FindResource(typeof(Button)), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Foreground = Paint.TextMuted, MinHeight = 36, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(-10, 0, 0, 0) };
        skip.Click += (_, _) => Left?.Invoke();
        previous = new Button { Content = Arrow("M11,3.5 L5.5,9 L11,14.5", Paint.Text), Width = 44, MinHeight = 36, Padding = new Thickness(0), Margin = new Thickness(0) };
        previous.Click += (_, _) => Go(-1);
        next = new Button { Style = (Style)FindResource("Primary"), MinHeight = 36, Padding = new Thickness(0), Margin = new Thickness(0) };
        next.Click += (_, _) => { if (IsLast) Left?.Invoke(); else Go(1); };
        var arrows = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (UIElement part in new UIElement[] { previous, count, next }) arrows.Children.Add(part);
        DockPanel.SetDock(arrows, Dock.Right);
        DockPanel.SetDock(skip, Dock.Left);
        foot.Children.Add(arrows); foot.Children.Add(skip); foot.Children.Add(new Border());
        // Tab goes on from the main button: "Skip" comes last.
        (next.TabIndex, previous.TabIndex, skip.TabIndex) = (1, 2, 3);

        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        foreach (UIElement part in new UIElement[] { title, text, path }) words.Children.Add(part);
        pictureBox = new Border { Background = Paint.CardGood, Child = picture, CornerRadius = new CornerRadius(10, 10, 0, 0) };
        var inside = new StackPanel();
        inside.Children.Add(pictureBox); inside.Children.Add(words);
        var page = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        page.Children.Add(foot);
        // In a low window the picture and the words scroll and the arrows stay in sight.
        page.Children.Add(new ScrollViewer { Content = inside, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        box = new Border { Child = page, Background = Paint.Popup, CornerRadius = new CornerRadius(10), Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center, MaxWidth = UsualWidth, Effect = Marks.Shadow(48, 16, 0.35) };
        Children.Add(box);
        box.SizeChanged += (_, change) => { if (change.WidthChanged) Place(change.NewSize.Width); };
        Place(UsualWidth);
        ShowTexts();
    }

    private IntroductionStep Now => about.Steps[step];
    private bool IsLast => step == about.Steps.Count - 1;

    public void FocusNext() => next.Focus();

    /// <summary>Not beyond the first and the last step.</summary>
    public void Go(int by)
    {
        int to = step + by;
        if (to < 0 || to >= about.Steps.Count) return;
        step = to;
        ShowStep();
    }

    /// <summary>After a change of the language as well.</summary>
    public void ShowTexts()
    {
        skip.Content = T("Пропустить");
        previous.ToolTip = T("Назад");
        AutomationProperties.SetName(previous, T("Назад"));
        KeepHeight();
        ShowStep();
    }

    private void ShowStep()
    {
        bool focused = previous.IsKeyboardFocused || skip.IsKeyboardFocused;
        var (heading, said, where) = Words(Now);
        title.Text = heading; text.Text = said; path.Content = Way(where);
        AutomationProperties.SetName(box, heading);
        foreach (var line in new[] { title, text }) TextOrder.Look(line);
        picture.Show(Now, about, T, moves());
        count.Text = T("{0} из {1}").Replace("{0}", (step + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("{1}", about.Steps.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        previous.IsEnabled = step > 0;
        skip.Visibility = IsLast ? Visibility.Hidden : Visibility.Visible;
        string name = T(IsLast ? "Готово" : "Дальше");
        next.Content = IsLast ? name : Arrow("M7,3.5 L12.5,9 L7,14.5", Paint.OnAccent);
        next.MinWidth = IsLast ? 96 : 44;
        next.Padding = new Thickness(IsLast ? 12 : 0, 0, IsLast ? 12 : 0, 0);
        next.ToolTip = IsLast ? null : name;
        AutomationProperties.SetName(next, name);
        if (focused && !(previous.IsEnabled && previous.IsKeyboardFocused) && !(skip.IsVisible && skip.IsKeyboardFocused)) next.Focus();
    }

    /// <summary>What a step says and where in the menu it is set.</summary>
    private (string Title, string Text, string[] Path) Words(IntroductionStep step) => step switch
    {
        IntroductionStep.Save => (T("Нажимайте «Сохранить»"), T("Добавили или изменили что-то в хранилище — нажмите «Сохранить» или Ctrl+S. Без этого изменения не запишутся в файл."), []),
        IntroductionStep.Files => (T("Каждое сохранение — новый файл"), T("По умолчанию программа не перезаписывает хранилище, а создаёт новый файл.") + " " + T(about.PastFiles switch
        {
            1 => "Один предыдущий остаётся в той же папке, более старый удаляется.",
            3 => "Три предыдущих остаются в той же папке, самый старый удаляется.",
            _ => "{0} предыдущих остаются в той же папке, самый старый удаляется."
        }).Replace("{0}", about.PastFiles.ToString(System.Globalization.CultureInfo.InvariantCulture)), []),
        IntroductionStep.Copy => (T("Включите копию в облако"), T("Сейчас копия выключена. Выберите для неё папку, которую синхронизирует облако, например Google Drive. Если компьютер или диск сломается, хранилище останется в облаке."), [T("Настройки"), T("Копия")]),
        IntroductionStep.Anywhere => (T("Файл можно хранить где угодно"), T("Пароли видны только в программе, пока хранилище открыто. Сам файл всегда зашифрован: держите его на флешке, в облаке или в чате Telegram. Без главного пароля его никто не откроет, поэтому пароль нужен надёжный."), []),
        IntroductionStep.Ready => (T("Остальное уже настроено"), T(about switch
        {
            { History: true, Basket: true } => "История и корзина включены: прежний пароль и удалённую запись можно вернуть.",
            { History: true } => "История включена: прежний пароль можно вернуть.",
            _ => "Корзина включена: удалённую запись можно вернуть."
        }) + " " + T("Тему и шрифт выберите под себя."), [T("Язык и внешний вид")]),
        _ => (T("Настройте вид под себя"), T("Тему и шрифт можно сменить в любой момент."), [T("Язык и внешний вид")])
    };

    /// <summary>The sign of the menu, then what to press in it.</summary>
    private WrapPanel Way(string[] names)
    {
        var line = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        if (names.Length == 0) return line;
        // In Arabic it is read from the right; the arrows turn round with it.
        if (names[0].Any(letter => letter is >= '\u0600' and <= '\u06FF')) (line.FlowDirection, line.Margin) = (FlowDirection.RightToLeft, new Thickness(-7, 10, 0, 0));
        Border Chip(UIElement inside, Thickness padding) => new() { Child = inside, BorderBrush = Paint.ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Background = Paint.Surface, Padding = padding, Margin = new Thickness(0, 2, 7, 2), MinHeight = 29 };
        line.Children.Add(Chip(new StartIcon { Data = (Geometry)Application.Current.FindResource("GearIcon"), Fill = Paint.Text, Width = 18, Height = 18 }, new Thickness(6, 4, 6, 4)));
        foreach (string name in names)
        {
            // The arrow stays with what it points at when the line is broken.
            var part = new StackPanel { Orientation = Orientation.Horizontal };
            part.Children.Add(new Path { Data = Geometry.Parse("M0,5 H12 M8,1 L12,5 L8,9"), Stroke = Paint.TextMuted, StrokeThickness = 1.4, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            part.Children.Add(Chip(new TextBlock { Text = name, FontSize = 14, Foreground = Paint.Text, VerticalAlignment = VerticalAlignment.Center }, new Thickness(10, 3, 10, 4)));
            line.Children.Add(part);
        }
        return line;
    }

    private static System.Windows.Shapes.Path Arrow(string data, Brush ink) => new() { Data = Geometry.Parse(data), Stroke = ink, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center };

    private void Place(double width)
    {
        bool narrow = width < NarrowWidth;
        double side = narrow ? 18 : 28;
        pictureBox.Height = Math.Round(Math.Min(width, UsualWidth) * 300 / 640);
        title.FontSize = narrow ? 20 : 23;
        words.Margin = new Thickness(side, narrow ? 14 : 22, side, 0);
        foot.Margin = new Thickness(side, 10, side, narrow ? 14 : 20);
        KeepHeight();
    }

    /// <summary>All steps have the height of the longest one, so the arrows stay under the mouse.</summary>
    private void KeepHeight()
    {
        double width = (box.ActualWidth > 0 ? box.ActualWidth : UsualWidth) - words.Margin.Left - words.Margin.Right, most = 0;
        if (width <= 0) return;
        double Height(UIElement part) { part.Measure(new Size(width, double.PositiveInfinity)); return part.DesiredSize.Height; }
        TextBlock Like(TextBlock line, string words) => new() { Text = words, FontFamily = title.FontFamily, FontSize = line.FontSize, FontWeight = line.FontWeight, TextWrapping = TextWrapping.Wrap, Margin = line.Margin };
        foreach (var one in about.Steps) { var (heading, said, where) = Words(one); most = Math.Max(most, Height(Like(title, heading)) + Height(Like(text, said)) + Height(Way(where))); }
        words.MinHeight = most;
    }
}
