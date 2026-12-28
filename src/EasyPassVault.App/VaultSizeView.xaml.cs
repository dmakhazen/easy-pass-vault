using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>One line inside a kind of data or under "also on the disk".</summary>
/// <param name="ItemId">The entry or the file that "Open" shows; null: there is no button.</param>
internal sealed record SizeLine(string Text, string Detail, string Size, string? ItemId = null);

/// <summary>A kind of data: a part of the bar and a row under it.</summary>
internal sealed record SizeRow(SizePart Part, string Name, long Bytes, string Size, string Percent, IReadOnlyList<SizeLine> Lines);

/// <summary>
/// The window "Vault size" (window-vault-size.html). It only shows what it is given and tells what was pressed: counting, words
/// and edits are in MainWindow.VaultSize.cs.
/// </summary>
internal partial class VaultSizeView : UserControl
{
    private const double Narrow = 480;
    // A colour belongs to the kind of data and does not depend on the order.
    private static readonly Dictionary<SizePart, Brush> Colors = new()
    {
        [SizePart.Attachments] = Paint.SizeAttachments, [SizePart.History] = Paint.SizeHistory, [SizePart.Files] = Paint.SizeFiles, [SizePart.Entries] = Paint.SizeEntries, [SizePart.Other] = Paint.SizeOther
    };
    private static readonly Brush Quiet = Paint.TextMuted, Line = Paint.Line, Title = Paint.AccentInk;

    private sealed record Shown(ToggleButton Row, StackPanel Inside, RotateTransform Arrow, Border Segment);
    private readonly Dictionary<SizePart, Shown> shown = [];
    private bool narrow;
    private Button? forget;

    /// <summary>Texts in the language of the interface.</summary>
    public Func<string, string> T { get; set; } = static text => text;
    public event Action? Closed;
    public event Action<string>? ItemChosen;
    /// <summary>Off for a file that is only looked at.</summary>
    public bool CanForget { get; set; } = true;

    /// <summary>"Delete history…" was pressed: the answer is <see cref="Ask"/>.</summary>
    public event Action? ForgetPressed;
    public event Action? ForgetConfirmed;

    public SizePart? Open { get; private set; }
    public bool Asking => Question.Visibility == Visibility.Visible;

    public VaultSizeView() => InitializeComponent();

    /// <summary>The size and the name of the file, before anything is counted.</summary>
    public void Begin(string total, string fileName)
    {
        Heading.Text = T("Размер хранилища");
        AutomationProperties.SetName(Card, Heading.Text);
        AutomationProperties.SetName(CloseButton, T("Закрыть"));
        CloseButton.ToolTip = T("Закрыть");
        Total.Text = total;
        VaultFile.Text = fileName;
        Counting.Text = T("Считаем, что занимает место…");
        CloseQuestion();
        Clear();
        ShowDisk([]);
        ShowNote("");
        Scroll.ScrollToTop();
        CloseButton.Focus();
    }

    /// <summary>Nothing of the vault stays in the window after it is closed.</summary>
    public void Clear()
    {
        shown.Clear();
        forget = null;
        Open = null;
        Bar.Children.Clear();
        Bar.ColumnDefinitions.Clear();
        Rows.Children.Clear();
        Disk.Children.Clear();
        Counting.Visibility = Visibility.Collapsed;
    }

    public void ShowCounting() => Counting.Visibility = Visibility.Visible;

    public void ShowNote(string text)
    {
        Note.Text = text;
        NoteBox.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <param name="open">The kind of data that is open at first.</param>
    public void Show(string total, IReadOnlyList<SizeRow> rows, SizePart? open)
    {
        Total.Text = total;
        shown.Clear();
        forget = null;
        Counting.Visibility = Visibility.Collapsed;
        Bar.Children.Clear();
        Bar.ColumnDefinitions.Clear();
        Rows.Children.Clear();
        for (int n = 0; n < rows.Count; n++) AddRow(rows[n], n, rows.Count);
        Place();
        SetOpen(open);
    }

    public void ShowDisk(IReadOnlyList<SizeLine> lines)
    {
        Disk.Children.Clear();
        DiskBox.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Foot.Visibility = lines.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (lines.Count == 0) return;
        Disk.Children.Add(new TextBlock { Text = T("Ещё на диске"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Title, Margin = new Thickness(0, 0, 0, 3) });
        foreach (var line in lines) Disk.Children.Add(BuildLine(line));
    }

    // ----- The bar and the rows -----

    private void AddRow(SizeRow row, int index, int count)
    {
        string all = $"{row.Name}: {row.Size}, {row.Percent}";
        bool last = index == count - 1;
        // Shares of a double: the sizes of files are too large for a star with a minimum width next to a very small one otherwise.
        Bar.ColumnDefinitions.Add(new() { Width = new GridLength(Math.Max(1, row.Bytes), GridUnitType.Star), MinWidth = last ? 4 : 6 });
        var segment = new Border
        {
            Background = Colors[row.Part], Cursor = Cursors.Hand, Margin = new Thickness(0, 0, last ? 0 : 2, 0), CornerRadius = new CornerRadius(index == 0 ? 4 : 0, last ? 4 : 0, last ? 4 : 0, index == 0 ? 4 : 0),
            ToolTip = new ToolTip { Content = all, Style = (Style)FindResource("PartTip"), CustomPopupPlacementCallback = static (tip, target, _) => [new(new Point((target.Width - tip.Width) / 2, -tip.Height - 6), PopupPrimaryAxis.Horizontal)] }
        };
        ToolTipService.SetInitialShowDelay(segment, 0);
        ToolTipService.SetBetweenShowDelay(segment, 0);
        ToolTipService.SetShowDuration(segment, int.MaxValue);
        Grid.SetColumn(segment, index);
        Bar.Children.Add(segment);

        var arrow = new RotateTransform();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto, SharedSizeGroup = "Size" });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto, SharedSizeGroup = "Percent" });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        void Add(int column, FrameworkElement element) { element.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(element, column); grid.Children.Add(element); }
        Add(0, new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = Colors[row.Part] });
        Add(1, new TextBlock { Text = row.Name, TextWrapping = TextWrapping.Wrap });
        Add(2, new TextBlock { Text = row.Size, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right });
        Add(3, new TextBlock { Text = row.Percent, Foreground = Quiet, TextAlignment = TextAlignment.Right });
        Add(4, new Path { Data = Geometry.Parse("M1.5,3 L5,6.5 L8.5,3"), Width = 10, Height = 10, Stroke = Quiet, StrokeThickness = 1.6, RenderTransform = arrow, RenderTransformOrigin = new Point(0.5, 0.5) });
        var button = new ToggleButton { Style = (Style)FindResource("PartRow"), Content = grid };
        AutomationProperties.SetName(button, all);

        var inside = new StackPanel { Visibility = Visibility.Collapsed };
        foreach (var line in row.Lines) inside.Children.Add(BuildLine(line));
        if (row.Part == SizePart.History && CanForget)
        {
            forget = new Button { Content = T("Удалить историю"), Style = (Style)FindResource("Danger"), BorderBrush = Paint.BadLineStrong, FontSize = 13, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            forget.Click += (_, _) => ForgetPressed?.Invoke();
            inside.Children.Add(forget);
        }
        shown.Add(row.Part, new(button, inside, arrow, segment));

        void Toggle() => SetOpen(Open == row.Part ? null : row.Part);
        button.Click += (_, _) => Toggle();
        segment.MouseLeftButtonUp += (_, _) => Toggle();
        // The mouse over a part of the bar or over its row marks the kind of data in both places.
        foreach (UIElement place in new UIElement[] { button, segment })
        {
            place.MouseEnter += (_, _) => Mark(row.Part);
            place.MouseLeave += (_, _) => Mark(null);
        }
        var block = new StackPanel();
        block.Children.Add(button);
        block.Children.Add(inside);
        Rows.Children.Add(new Border { Child = block, BorderBrush = Line, BorderThickness = new Thickness(0, index == 0 ? 0 : 1, 0, 0) });
    }

    private Grid BuildLine(SizeLine line)
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var text = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(new Run(line.Text));
        if (line.Detail.Length > 0) text.Inlines.Add(new Run(" " + line.Detail) { Foreground = Quiet });
        grid.Children.Add(text);
        var size = new TextBlock { Text = line.Size, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(size, 1);
        grid.Children.Add(size);
        if (line.ItemId is not { } id) return grid;
        var open = new Button { Content = T("Открыть"), FontSize = 13, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(open, T("Открыть") + ": " + line.Text);
        open.Click += (_, _) => ItemChosen?.Invoke(id);
        Grid.SetColumn(open, 2);
        grid.Children.Add(open);
        return grid;
    }

    private void SetOpen(SizePart? part)
    {
        Open = part;
        foreach (var (kind, row) in shown)
        {
            bool open = kind == part;
            row.Row.IsChecked = open;
            row.Inside.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            row.Arrow.Angle = open ? 180 : 0;
        }
    }

    private void Mark(SizePart? part)
    {
        foreach (var (kind, row) in shown)
        {
            row.Row.Tag = kind == part ? "On" : null;
            row.Segment.Opacity = part is null || kind == part ? 1 : 0.3;
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (info.WidthChanged) Place();
    }

    /// <summary>The distances in a wide and in a narrow window.</summary>
    private void Place()
    {
        Card.Margin = ActualWidth is > 0 and < 680 ? new Thickness(8) : new Thickness(24, 20, 24, 20);
        narrow = ActualWidth is > 0 and < Narrow;
        double side = narrow ? 12 : 18, gap = narrow ? 7 : 10;
        foreach (var row in shown.Values)
        {
            row.Row.Padding = new Thickness(side - 2, 9, side, 9); // The mark of the focus takes 2 on the left.
            row.Inside.Margin = new Thickness(narrow ? 31 : 40, 0, side, 10);
            var cells = ((Grid)row.Row.Content).Children;
            for (int n = 1; n < cells.Count; n++) ((FrameworkElement)cells[n]).Margin = new Thickness(gap, 0, 0, 0);
            ((FrameworkElement)cells[2]).MinWidth = narrow ? 64 : 78;
            ((FrameworkElement)cells[3]).MinWidth = narrow ? 40 : 48;
        }
    }

    // ----- The question -----

    public void Ask(string title, string text)
    {
        QuestionTitle.Text = title;
        QuestionText.Text = text;
        AutomationProperties.SetName(QuestionBox, title);
        KeepButton.Content = T("Оставить");
        ForgetButton.Content = T("Удалить");
        Question.Visibility = Visibility.Visible;
        KeepButton.Focus();
    }

    private void CloseQuestion() => Question.Visibility = Visibility.Collapsed;

    private void KeepClick(object sender, RoutedEventArgs e) { CloseQuestion(); forget?.Focus(); }
    private void ForgetClick(object sender, RoutedEventArgs e) { CloseQuestion(); ForgetConfirmed?.Invoke(); CloseButton.Focus(); }
    private void CloseClick(object sender, RoutedEventArgs e) => Closed?.Invoke();

    /// <summary>Escape closes the question first, then the window.</summary>
    public void Back() { if (Asking) KeepClick(this, new()); else Closed?.Invoke(); }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Back();
    }
}
