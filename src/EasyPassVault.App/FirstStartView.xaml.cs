using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>The first screen without recent files. It only shows and reports what was pressed; the window does the work.</summary>
public partial class FirstStartView : UserControl
{
    private const double SideBySide = 860, CardWidth = 222, SmallestCard = 196, SmallestStackedCard = 176, CardGap = 12;

    private static readonly (StartPictureKind Kind, string Title, string Text)[] Features =
    [
        (StartPictureKind.File, "Всё в одном файле", "Пароли, тексты и вложения зашифрованы"),
        (StartPictureKind.Text, "Записи или текст", "Заполняйте пароли в классической форме или пишите свободным текстом"),
        (StartPictureKind.Folders, "Удобная навигация", "Папки можно вкладывать друг в друга и кастомизировать"),
        (StartPictureKind.Codes, "Коды аутентификатора", "Как в Google Authenticator"),
        (StartPictureKind.History, "История", "Прежние пароли и тексты сохраняются"),
        (StartPictureKind.Search, "Быстрый поиск", "По всем папкам сразу"),
        (StartPictureKind.Generator, "Генератор паролей", "Создаёт случайный пароль"),
        (StartPictureKind.Offline, "Без интернета", "Пароли всегда под рукой и хранятся локально, без интернета"),
        (StartPictureKind.Format, "Проверенный формат шифрования", "KDBX 4, как в KeePass")
    ];

    private readonly List<(StartPicture Picture, TextBlock Title, TextBlock Text)> cards = [];
    private readonly Run formatWords = new();
    private (int Columns, double Width, bool Stacked) placed;

    public FirstStartView()
    {
        InitializeComponent();
        foreach (var (kind, _, _) in Features) AddCard(kind);
        Languages.Picked += index => LanguagePicked?.Invoke(index);
        // In a narrow window the menu button goes away with the entrance instead of lying on the cards.
        Page.ScrollChanged += (_, _) => MenuOnStart.RenderTransform = new TranslateTransform(0, -Page.VerticalOffset);
        Place(1164);
    }

    public event RoutedEventHandler? Create, Open, Menu;
    public event Action<string>? LinkPressed;
    public event Action<int>? LanguagePicked;

    /// <summary>What the menu button is called, and whether it has the dot of a newer version.</summary>
    public void ShowMenu(string name, bool fresh)
    {
        AutomationProperties.SetName(MenuOnStart, name);
        UpdateDot.Visibility = fresh ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Show(Func<string, string> translate, IReadOnlyList<string> languages, int chosen)
    {
        CreateButton.Content = translate("Создать хранилище");
        OpenButton.Content = translate("Открыть хранилище");
        SourceBadge.Content = translate("Исходный код");
        SourceBadge.ToolTip = StartLinks.SourceShown;
        AutomationProperties.SetName(SourceBadge, translate("Исходный код на GitHub"));
        MenuOnStart.ToolTip = translate("Меню");
        Languages.Show(translate("Язык"), languages, chosen);
        string[] words = StartPicture.Words.Select(translate).ToArray();
        for (int i = 0; i < cards.Count; i++)
        {
            cards[i].Title.Text = translate(Features[i].Title);
            if (Features[i].Kind == StartPictureKind.Format) formatWords.Text = translate(Features[i].Text);
            else cards[i].Text.Text = translate(Features[i].Text);
            cards[i].Picture.Show(words);
            // Hindi and Bengali letters are taller than the lines of the mockup; the other languages keep them.
            cards[i].Title.LineStackingStrategy = cards[i].Text.LineStackingStrategy = cards[i].Title.Text.Any(letter => letter is >= '\u0900' and <= '\u09FF')
                ? LineStackingStrategy.MaxHeight : LineStackingStrategy.BlockLineHeight;
        }
    }

    private void AddCard(StartPictureKind kind)
    {
        var picture = new StartPicture { Kind = kind, Height = 106 };
        var title = new TextBlock { FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Paint.Text, LineHeight = 18, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.Wrap };
        var text = new TextBlock { FontSize = 12.5, LineHeight = 16, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.Wrap, Foreground = Paint.TextMuted, Margin = new Thickness(0, 1, 0, 0) };
        if (kind == StartPictureKind.Format)
        {
            var link = new Hyperlink(formatWords) { Foreground = Paint.AccentInk, Cursor = Cursors.Hand, ToolTip = StartLinks.FormatShown };
            link.MouseEnter += (_, _) => link.Foreground = Paint.AccentInkHover;
            link.MouseLeave += (_, _) => link.Foreground = Paint.AccentInk;
            link.Click += (_, _) => LinkPressed?.Invoke(StartLinks.Format);
            text.Inlines.Add(link);
        }
        var inside = new StackPanel();
        inside.Children.Add(new Border { Background = Paint.CardGood, CornerRadius = new CornerRadius(8), Child = picture, Margin = new Thickness(0, 0, 0, 7) });
        inside.Children.Add(title);
        inside.Children.Add(text);
        Cards.Children.Add(new Border { Child = inside, Background = Paint.Surface, BorderBrush = Paint.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 9, 11, 10), MinHeight = 206 });
        cards.Add((picture, title, text));
    }


    private void ViewSizeChanged(object sender, SizeChangedEventArgs e) => Place(e.NewSize.Width);

    /// <summary>How many cards stand in a row and how wide they are; in a narrow window they go under the entrance.</summary>
    private void Place(double width)
    {
        bool stacked = width < SideBySide;
        // Side by side the menu button stands in the 50 pixels to the right of the cards.
        double room = stacked ? width - 2 * 16 : width - 392 - 50 - 14;
        double smallest = stacked ? SmallestStackedCard : SmallestCard;
        int columns = Math.Clamp((int)((room + CardGap) / (smallest + CardGap)), 1, 3);
        double card = Math.Floor(Math.Min(stacked && columns == 1 ? room : CardWidth, (room - (columns - 1) * CardGap) / columns));
        if (placed == (columns, card, stacked)) return;
        placed = (columns, card, stacked);

        LeftColumn.Width = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(392);
        RightColumn.Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        TopRow.Height = stacked ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        BottomRow.Height = stacked ? GridLength.Auto : new GridLength(0);
        Grid.SetColumn(CardsScroll, stacked ? 0 : 1);
        Grid.SetRow(CardsScroll, stacked ? 1 : 0);
        Entrance.BorderThickness = stacked ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
        Page.VerticalScrollBarVisibility = stacked ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        EntranceScroll.VerticalScrollBarVisibility = CardsScroll.VerticalScrollBarVisibility = stacked ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Cards.Margin = stacked ? new Thickness(0, 16, 0, 16) : new Thickness(0, 12, 50, 12);

        Cards.ColumnDefinitions.Clear();
        Cards.RowDefinitions.Clear();
        for (int i = 0; i < columns; i++) Cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(card + (i == 0 ? 0 : CardGap)) });
        for (int i = 0; i < Cards.Children.Count; i++)
        {
            var one = (FrameworkElement)Cards.Children[i];
            int column = i % columns, row = i / columns;
            if (column == 0) Cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(one, column);
            Grid.SetRow(one, row);
            one.Margin = new Thickness(column == 0 ? 0 : CardGap, row == 0 ? 0 : CardGap, 0, 0);
        }
    }

    private void CreatePressed(object sender, RoutedEventArgs e) => Create?.Invoke(sender, e);
    private void OpenPressed(object sender, RoutedEventArgs e) => Open?.Invoke(sender, e);
    private void MenuPressed(object sender, RoutedEventArgs e) => Menu?.Invoke(sender, e);
    private void SourcePressed(object sender, RoutedEventArgs e) => LinkPressed?.Invoke(StartLinks.Source);
}

/// <summary>A scroll area that leaves the wheel to the one around it while it has nothing to scroll itself.</summary>
public sealed class QuietScroll : ScrollViewer
{
    public QuietScroll()
    {
        (Focusable, VerticalScrollBarVisibility) = (false, ScrollBarVisibility.Auto);
        SetResourceReference(StyleProperty, typeof(ScrollViewer)); // The common look is only for the very type.
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e) { if (ComputedVerticalScrollBarVisibility == Visibility.Visible) base.OnMouseWheel(e); }
}
