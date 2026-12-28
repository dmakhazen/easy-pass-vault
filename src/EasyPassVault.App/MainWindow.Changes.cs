using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The list under "Unsaved changes: N" (changes-2-mockup.html): what was and what is now. It is only for looking, nothing is
// taken back from here. It is built when it is opened and is thrown away when it closes, so no old values stay on screen.
// Passwords are dots of one length until "Show"; keys of one-time codes are never here.
public partial class MainWindow
{
    private enum ChangeTarget { Entry, File, Folder, Code, History }
    private enum ChangeType { New, Edited, Renamed, Moved, Deleted, Purged }

    /// <summary>One edited thing, however many of its fields have changed. The items keep no passwords: they are read on "Show".</summary>
    private sealed record Change(string Key, string Id, ChangeTarget Target, ChangeType Type, string Title, string Folder, IReadOnlyList<ChangedField> Fields) { public override string ToString() => Title; }
    private enum FieldKind { Short, Password, Text, Attachments }
    private sealed record ChangedField(FieldKind Kind, string Label, string Was = "", string Now = "") { public override string ToString() => Label; }

    private const string HiddenPassword = "●●●●●●●●●●";
    private const string Arrow = "\u200E → \u200E"; // Left-to-right marks: next to Arabic words the old value must stay on the left.
    private const int PlacesAtFirst = 3, PlacesAtMost = 200, LinesAtFirst = 12, LinesAtMost = 400, LineLength = 400, MaxComparedText = 3_000_000;

    private static readonly Brush WasInk = Paint.BadInk, NowInk = Paint.AccentInk, QuietInk = Paint.TextMuted, NumberInk = Paint.LineNumber, LineBrush = Paint.Line,
        WasBack = Paint.WasBack, WasLine = Paint.WasText, WasPart = Paint.WasPart, NowBack = Paint.NowBack, NowLine = Paint.NowText, NowPart = Paint.NowPart,
        MovedBack = Paint.MovedBack, SkipBack = Paint.SkipBack, RowLine = Paint.LineItem;

    /// <summary>In which order the things were edited first; the newest are on top of the list.</summary>
    private readonly Dictionary<string, int> changeOrder = [];
    private int changeNumber;
    private IInputElement? changesFocusBefore;
    private bool ChangesOpen => ChangesOverlay.Visibility == Visibility.Visible;

    private void InitChanges() => ChangesList.ItemTemplate = new DataTemplate
    {
        // The rows are built only when they come into view, so a long list opens at once.
        VisualTree = RowFactory(value => value is Change change ? BuildChange(change) : null)
    };

    private static FrameworkElementFactory RowFactory(Func<object, object?> build)
    {
        var factory = new FrameworkElementFactory(typeof(ContentControl));
        factory.SetValue(FocusableProperty, false);
        factory.SetBinding(ContentControl.ContentProperty, new Binding { Converter = new RowBuilder(build) });
        return factory;
    }

    /// <summary>
    /// The names of the rows for screen readers and any other program: only what is seen in the row. Without a name Windows takes the
    /// whole object behind the row, which may hold a password.
    /// </summary>
    private static void NameRows(ItemsControl list, Func<object, string> name) =>
        list.ItemContainerStyle = new Style(list.ItemContainerStyle.TargetType, list.ItemContainerStyle) { Setters = { new Setter(AutomationProperties.NameProperty, new Binding { Converter = new RowBuilder(name) }) } };
    private static string Spoken(params string[] words) => string.Join(", ", words.Where(text => text.Length > 0));

    private sealed class RowBuilder(Func<object, object?> build) : IValueConverter
    {
        public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => build(value);
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    private void TrackChangeOrder()
    {
        var keys = pendingItems.Keys.Select(id => "i" + id).Concat(deletedItems.Keys.Concat(purgedItems.Keys).Concat(returnedItems.Keys).Select(id => "i" + id))
            .Concat(pendingFolders.Keys.Select(id => "f" + id)).Concat(pendingCodes.Keys.Select(id => "c" + id)).Concat(historyForgotten ? ["h"] : []).ToHashSet();
        foreach (string gone in changeOrder.Keys.Where(key => !keys.Contains(key)).ToArray()) changeOrder.Remove(gone);
        foreach (string key in keys) if (!changeOrder.ContainsKey(key)) changeOrder[key] = ++changeNumber;
    }

    // ----- What has changed -----

    private List<Change> ListChanges(VaultSession vault)
    {
        string root = T("Корень хранилища");
        Dictionary<string, string> Names(IReadOnlyList<FolderInfo> folders) => folders.ToDictionary(folder => folder.Id, folder => folder.ParentId is null ? root : folder.Name);
        var before = Names(vault.Folders);
        var after = Names(CurrentFolders(vault));
        string DateText(DateOnly? date) => date is { } day ? Expiry.Format(day) : T("Без срока");
        string Titled(VaultItem item) => string.IsNullOrWhiteSpace(item.Title) ? T(item.DisplayTitle) : item.Title;
        ChangeTarget Target(VaultItem item) => item.Kind == ItemKind.Text ? ChangeTarget.File : ChangeTarget.Entry;
        var changes = new List<Change>();

        foreach (var (item, was) in pendingItems.Values)
        {
            var fields = new List<ChangedField>();
            if (was is not null)
            {
                void Add(string label, string old, string now) { if (old != now) fields.Add(new(FieldKind.Short, T(label), old, now)); }
                Add("Название", was.Title, item.Title);
                Add("Логин", was.Login, item.Login);
                if (was.Password != item.Password) fields.Add(new(FieldKind.Password, T("Пароль")));
                Add("Сайт", was.Site, item.Site);
                Add("Действует до", DateText(was.Expires), DateText(item.Expires));
                if (was.FolderId != item.FolderId) fields.Add(new(FieldKind.Short, T("Папка"), before.GetValueOrDefault(was.FolderId, root), after.GetValueOrDefault(item.FolderId, root)));
                if (was.Text != item.Text)
                {
                    string label = T(item.Kind == ItemKind.Text ? "Текст" : "Заметка");
                    bool lines = was.Text.Contains('\n') || item.Text.Contains('\n') || item.Kind == ItemKind.Text;
                    fields.Add(new(lines ? FieldKind.Text : FieldKind.Short, label, was.Text, item.Text));
                }
                if (!VaultAttachments.Same(was.Attachments, item.Attachments)) fields.Add(new(FieldKind.Attachments, T("Вложения"), Files(was, item), Files(item, was)));
            }
            bool moved = was is not null && was.FolderId != item.FolderId && fields.Count == 1;
            changes.Add(new("i" + item.Id, item.Id, Target(item), was is null ? ChangeType.New : moved ? ChangeType.Moved : ChangeType.Edited, Titled(item), after.GetValueOrDefault(item.FolderId, root), fields));
        }
        foreach (var item in ReturnedNow(vault).Where(item => !pendingItems.ContainsKey(item.Id)))
            changes.Add(new("i" + item.Id, item.Id, Target(item), ChangeType.Moved, Titled(item), after.GetValueOrDefault(item.FolderId, root), [new(FieldKind.Short, T("Папка"), T("Корзина"), after.GetValueOrDefault(item.FolderId, root))]));
        foreach (var item in purgedItems.Values)
            changes.Add(new("i" + item.Id, item.Id, Target(item), ChangeType.Purged, Titled(item), vault.Items.Any(live => live.Id == item.Id) ? before.GetValueOrDefault(item.FolderId, root) : T("Корзина"), []));
        foreach (var item in deletedItems.Values)
            changes.Add(new("i" + item.Id, item.Id, Target(item), ChangeType.Deleted, Titled(item), before.GetValueOrDefault(item.FolderId, root), []));
        foreach (var (id, (state, was)) in pendingFolders)
        {
            var fields = new List<ChangedField>();
            if (state is not null && was is not null)
            {
                if (state.Name != was.DisplayName) fields.Add(new(FieldKind.Short, T("Название"), was.DisplayName, state.Name));
                if (state.ParentId != was.ParentId) fields.Add(new(FieldKind.Short, T("Папка"), before.GetValueOrDefault(was.ParentId ?? "", root), after.GetValueOrDefault(state.ParentId, root)));
                fields.AddRange(LookChanges(vault, was, id));
            }
            var type = was is null ? ChangeType.New : state is null ? ChangeType.Deleted : fields.Count > 1 ? ChangeType.Edited : state.ParentId != was.ParentId ? ChangeType.Moved : state.Name != was.DisplayName ? ChangeType.Renamed : ChangeType.Edited;
            string parent = state is not null ? after.GetValueOrDefault(state.ParentId, root) : before.GetValueOrDefault(was!.ParentId ?? "", root);
            changes.Add(new("f" + id, id, ChangeTarget.Folder, type, state?.Name ?? was!.DisplayName, parent, fields));
        }
        foreach (var (id, (code, was)) in pendingCodes)
        {
            var fields = new List<ChangedField>();
            if (code is not null && was is not null)
            {
                if (code.Title != was.Title) fields.Add(new(FieldKind.Short, T("Название"), was.Title, code.Title));
                if (code.Login != was.Login) fields.Add(new(FieldKind.Short, T("Логин"), was.Login, code.Login));
            }
            changes.Add(new("c" + id, id, ChangeTarget.Code, was is null ? ChangeType.New : code is null ? ChangeType.Deleted : ChangeType.Edited, (code ?? was)!.Title, "", fields));
        }
        if (historyForgotten) changes.Add(new("h", "", ChangeTarget.History, ChangeType.Deleted, T("История записей и файлов"), FormerText(vault.FormerVersions), []));
        return changes.OrderByDescending(change => changeOrder.GetValueOrDefault(change.Key)).ToList();

        // The attachments of one state that the other does not have, one per line.
        string Files(VaultItem item, VaultItem other) => string.Join('\n', item.Attachments.Where(file => !other.Attachments.Any(former => VaultAttachments.Same(former, file)))
            .Select(file => $"{file.Name} ({VersionsWindow.FormatSize(file.Size, T, UiCulture)})"));
    }

    // ----- The panel -----

    private void ChangesClick(object sender, RoutedEventArgs e)
    {
        if (PendingCount == 0) { ShowCopyBox(!CopyBoxOpen); return; } // The same line then tells about the copy.
        if (ChangesOpen) CloseChanges(); else OpenChanges();
    }

    private void OpenChanges()
    {
        if (busy || session is not { } vault || PendingCount == 0) return;
        var changes = ListChanges(vault);
        ChangesTitle.Text = T("Попадёт в файл после сохранения: {0}").Replace("{0}", changes.Count.ToString(UiCulture));
        string Part(string text, params ChangeType[] types) => changes.Count(change => types.Contains(change.Type)) is > 0 and var count ? T(text).Replace("{0}", count.ToString(UiCulture)) : "";
        ChangesSummary.Text = string.Join(", ", new[] { Part("изменено {0}", ChangeType.Edited, ChangeType.Renamed), Part("новых {0}", ChangeType.New), Part("перемещено {0}", ChangeType.Moved), Part("удалено {0}", ChangeType.Deleted, ChangeType.Purged) }
            .Where(part => part.Length > 0));
        ChangesList.ItemsSource = changes;
        changesFocusBefore = Keyboard.FocusedElement;
        ChangesOverlay.Visibility = Visibility.Visible;
        PlaceChanges();
        UpdateStatusLine(); // The arrow turns.
        ChangesClose.Focus();
    }

    private void PlaceChanges()
    {
        if (!ChangesOpen) return;
        double left = compact ? 8 : 56, top = compact ? HeaderBar.ActualHeight + ChangesStrip.ActualHeight + 4 : 52;
        Canvas.SetLeft(ChangesBox, left);
        Canvas.SetTop(ChangesBox, top);
        ChangesBox.Width = Math.Max(200, compact ? Root.ActualWidth - 16 : Math.Min(640, Root.ActualWidth - left - 10));
        ChangesBox.MaxHeight = Math.Max(200, Root.ActualHeight - top - 36);
    }

    private void RootSizeChanged(object sender, SizeChangedEventArgs e) { PlaceChanges(); PlaceSettings(); PlaceImport(); PlaceCopyBox(); }

    private void CloseChanges()
    {
        if (!ChangesOpen) return;
        ChangesOverlay.Visibility = Visibility.Collapsed;
        ChangesList.ItemsSource = null;
        ChangesTitle.Text = ChangesSummary.Text = "";
        UpdateStatusLine();
        changesFocusBefore?.Focus();
        changesFocusBefore = null;
    }

    private void ChangesCloseClick(object sender, RoutedEventArgs e) => CloseChanges();

    private void ChangesBackdropDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ChangesOverlay)) { e.Handled = true; CloseChanges(); }
    }

    private void ChangesKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; CloseChanges(); }
    }

    private void GoToChange(Change change)
    {
        CloseChanges();
        switch (change.Target)
        {
            case ChangeTarget.Folder: SelectFolder(change.Id); break;
            case ChangeTarget.Code: OpenOtpSection(); break;
            default: ShowItem(change.Id); break;
        }
    }

    // ----- One row -----

    private (string Name, Brush Back, Brush Ink) TypeOf(Change change)
    {
        string name = change.Target switch
        {
            ChangeTarget.Folder => change.Type switch { ChangeType.New => "новая папка", ChangeType.Renamed => "переименована", ChangeType.Moved => "перемещена", ChangeType.Deleted => "удалена", _ => "изменена" },
            ChangeTarget.Entry or ChangeTarget.History => change.Type switch { ChangeType.New => "новая", ChangeType.Moved => "перемещена", ChangeType.Deleted => "удалена", ChangeType.Purged => "удалена навсегда", _ => "изменена" },
            _ => change.Type switch { ChangeType.New => "новый", ChangeType.Moved => "перемещён", ChangeType.Deleted => "удалён", ChangeType.Purged => "удалён навсегда", _ => "изменён" }
        };
        return change.Type switch
        {
            ChangeType.New => (T(name), ToneBacks[0], ToneInks[0]), ChangeType.Moved => (T(name), MovedBack, QuietInk),
            ChangeType.Deleted or ChangeType.Purged => (T(name), ToneBacks[2], ToneInks[2]), _ => (T(name), ToneBacks[1], ToneInks[1])
        };
    }

    private FrameworkElement BuildChange(Change change)
    {
        var row = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
        var head = new DockPanel { LastChildFill = false };
        if (change.Target == ChangeTarget.Folder)
            head.Children.Add(GlyphOf(change.Id));
        if (change.Target == ChangeTarget.Code)
            head.Children.Add(new System.Windows.Shapes.Path { Style = (Style)FindResource("OtpIconPath"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        var (typeName, back, ink) = TypeOf(change);
        var pill = new Border { Background = back, CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = typeName, FontSize = 12, Foreground = ink } };
        var title = new TextBlock { Text = change.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        // The label keeps its place next to a title of any length.
        pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        title.MaxWidth = Math.Max(80, ChangesBox.Width - 32 - 20 - pill.DesiredSize.Width - (change.Target is ChangeTarget.Folder or ChangeTarget.Code ? 24 : 0));
        if (change.Type is ChangeType.Deleted or ChangeType.Purged) { title.ToolTip = change.Title; head.Children.Add(title); }
        else
        {
            var open = new Button { Style = (Style)FindResource("TextButton"), Content = title, ToolTip = change.Title };
            AutomationProperties.SetName(open, T("Открыть") + ": " + change.Title);
            open.Click += (_, _) => GoToChange(change);
            head.Children.Add(open);
        }
        head.Children.Add(pill);
        row.Children.Add(head);

        if (change.Folder.Length > 0 && change.Type is ChangeType.New or ChangeType.Deleted or ChangeType.Purged && change.Target != ChangeTarget.Code)
        {
            bool file = change.Target == ChangeTarget.File;
            string text = change.Target == ChangeTarget.History ? "{0}" : change.Type == ChangeType.New ? file ? "Будет добавлен в папку «{0}»" : "Будет добавлена в папку «{0}»" : file ? "Был в папке «{0}»" : "Была в папке «{0}»";
            row.Children.Add(new TextBlock { Text = T(text).Replace("{0}", change.Folder), Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        }
        foreach (var field in change.Fields)
        {
            var line = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            line.ColumnDefinitions.Add(new() { Width = new GridLength(82 * UiFonts.Wider) });
            line.ColumnDefinitions.Add(new());
            line.Children.Add(new TextBlock { Text = field.Label, FontSize = 12, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 8, 0) });
            var value = new StackPanel();
            Grid.SetColumn(value, 1);
            line.Children.Add(value);
            switch (field.Kind)
            {
                case FieldKind.Password: ShowPasswords(value, change.Id, layout.AlwaysShowPasswords); break;
                case FieldKind.Text: ShowText(value, field, all: false); break;
                case FieldKind.Attachments: ShowFiles(value, field); break;
                default: ShowShort(value, field, all: false); break;
            }
            row.Children.Add(line);
        }
        return new Border { Child = row, BorderBrush = RowLine, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    private Button LinkButton(string text, Action click)
    {
        var button = new Button { Style = (Style)FindResource("TextButton"), Foreground = NowInk, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Left, Content = new TextBlock { Text = T(text), TextDecorations = TextDecorations.Underline } };
        button.Click += (_, _) => click();
        return button;
    }

    private Run Was(string text) => text.Length == 0 ? new Run(T("пусто")) { Foreground = QuietInk } : new Run(text) { Foreground = WasInk, TextDecorations = TextDecorations.Strikethrough };
    private Run Now(string text) => text.Length == 0 ? new Run(T("пусто")) { Foreground = QuietInk } : new Run(text) { Foreground = NowInk, FontWeight = FontWeights.SemiBold };
    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)] + "…";

    /// <summary>"old → new" in one line, or one under the other when they are long.</summary>
    private void ShowShort(StackPanel place, ChangedField field, bool all)
    {
        place.Children.Clear();
        int length = field.Was.Length + field.Now.Length;
        string was = Shorten(field.Was, all ? 5000 : 400), now = Shorten(field.Now, all ? 5000 : 400);
        if (length <= (compact ? 32 : 56))
        {
            var one = new TextBlock { TextWrapping = TextWrapping.Wrap };
            one.Inlines.AddRange(new Inline[] { Was(was), new Run(Arrow), Now(now) });
            place.Children.Add(one);
            return;
        }
        double height = length > 150 && !all ? 40 : double.PositiveInfinity; // Two lines each.
        var first = new TextBlock(Was(was)) { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = height };
        var second = new TextBlock { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = height };
        second.Inlines.AddRange(new Inline[] { new Run("→ "), Now(now) });
        place.Children.Add(first);
        place.Children.Add(second);
        if (length > 150) place.Children.Add(LinkButton(all ? "Свернуть" : "Показать полностью", () => ShowShort(place, field, !all)));
    }

    private void ShowPasswords(StackPanel place, string id, bool shown)
    {
        place.Children.Clear();
        if (!pendingItems.TryGetValue(id, out var pending) || pending.Original is not { } original) return;
        // Dots instead of the values: their number is always the same and does not tell the length.
        Run Value(string password, bool old)
        {
            if (password.Length == 0) return new Run(T("пусто")) { Foreground = QuietInk };
            var run = old ? Was(shown ? password : HiddenPassword) : Now(shown ? password : HiddenPassword);
            if (shown) run.FontFamily = new FontFamily("Consolas"); else run.TextDecorations = null;
            return run;
        }
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        text.Inlines.AddRange(new Inline[] { Value(original.Password, true), new Run(Arrow), Value(pending.Item.Password, false), new Run("   ") });
        var toggle = LinkButton(shown ? "Скрыть" : "Показать", () => ShowPasswords(place, id, !shown));
        AutomationProperties.SetName(toggle, T(shown ? "Скрыть" : "Показать") + ": " + T("Пароль"));
        text.Inlines.Add(new InlineUIContainer(toggle) { BaselineAlignment = BaselineAlignment.TextBottom });
        place.Children.Add(text);
    }

    private void ShowFiles(StackPanel place, ChangedField field)
    {
        foreach (string name in field.Was.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            place.Children.Add(new TextBlock(new Run("− " + T("убрано: {0}").Replace("{0}", name)) { Foreground = WasInk }) { TextWrapping = TextWrapping.Wrap });
        foreach (string name in field.Now.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            place.Children.Add(new TextBlock(new Run("+ " + T("добавлено: {0}").Replace("{0}", name)) { Foreground = NowInk }) { TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>Only the changed lines with their numbers; the changed part of a line is marked.</summary>
    private void ShowText(StackPanel place, ChangedField field, bool all)
    {
        place.Children.Clear();
        if (field.Was.Length + field.Now.Length > MaxComparedText)
        {
            place.Children.Add(new TextBlock { Text = T("Текст слишком длинный, чтобы показать отличия"), Foreground = QuietInk, TextWrapping = TextWrapping.Wrap });
            return;
        }
        var places = TextDiff.Compare(field.Was, field.Now);
        var lines = new StackPanel();
        int left = all ? LinesAtMost : LinesAtFirst;
        bool cut = false;
        foreach (var (diff, index) in places.Take(all ? PlacesAtMost : PlacesAtFirst).Select((diff, index) => (diff, index)))
        {
            if (left <= 0) { cut = true; break; }
            if (index > 0) lines.Children.Add(new Border { Background = SkipBack, Padding = new Thickness(10, 1, 8, 1), Child = new TextBlock { Text = "…", FontSize = 12, Foreground = QuietInk } });
            var parts = diff.Was.Zip(diff.Now, (was, now) => TextDiff.Inside(was.Text, now.Text)).ToList();
            void Add(IReadOnlyList<DiffLine> side, bool old)
            {
                for (int n = 0; n < side.Count; n++)
                {
                    if (left-- <= 0) { cut = true; return; }
                    // A pair of lines: only what differs is marked, unless the whole lines do.
                    (int Start, int Length)? part = n < parts.Count && (old ? parts[n].WasLength : parts[n].NowLength) is var length && length < side[n].Text.Length ? (parts[n].Start, length) : null;
                    lines.Children.Add(TextLine(side[n], old, part));
                }
            }
            Add(diff.Was, true);
            Add(diff.Now, false);
        }
        if (cut || (all && places.Count > PlacesAtMost)) lines.Children.Add(new Border { Background = SkipBack, Padding = new Thickness(10, 1, 8, 1), Child = new TextBlock { Text = "…", FontSize = 12, Foreground = QuietInk } });
        place.Children.Add(new Border { BorderBrush = LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = lines });
        if (places.Count <= PlacesAtFirst && !cut && !all) return;
        var link = LinkButton("Свернуть", () => ShowText(place, field, !all));
        if (!all) ((TextBlock)link.Content).Text = T("Показать все изменённые места: {0}").Replace("{0}", places.Count.ToString(UiCulture));
        link.Margin = new Thickness(0, 6, 0, 0);
        place.Children.Add(link);
    }

    private Border TextLine(DiffLine line, bool old, (int Start, int Length)? part)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Auto), MinWidth = 26 });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new());
        grid.Children.Add(new TextBlock { Text = line.Number.ToString(CultureInfo.InvariantCulture), FontSize = 12, Foreground = NumberInk, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 6, 0) });
        var sign = new TextBlock { Text = old ? "−" : "+", FontSize = 13, Foreground = old ? WasLine : NowLine };
        Grid.SetColumn(sign, 1);
        grid.Children.Add(sign);
        var text = new TextBlock { FontSize = 13, Foreground = old ? WasLine : NowLine, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(text, 2);
        if (line.Text.Length == 0) text.Inlines.Add(new Run(T("пустая строка")) { FontStyle = FontStyles.Italic });
        else if (part is { } changed)
        {
            // Of a very long line the piece around the change is shown.
            int from = changed.Start > 120 && line.Text.Length > LineLength ? changed.Start - 60 : 0;
            if (from > 0) { if (char.IsLowSurrogate(line.Text[from])) from--; text.Inlines.Add(new Run("…")); }
            text.Inlines.Add(new Run(line.Text[from..changed.Start]));
            text.Inlines.Add(new Run(Shorten(line.Text.Substring(changed.Start, changed.Length), LineLength)) { Background = old ? WasPart : NowPart });
            text.Inlines.Add(new Run(Shorten(line.Text[(changed.Start + changed.Length)..], LineLength)));
        }
        else text.Inlines.Add(new Run(Shorten(line.Text, LineLength)));
        grid.Children.Add(text);
        return new Border { Background = old ? WasBack : NowBack, Padding = new Thickness(4, 2, 8, 2), Child = grid };
    }
}
