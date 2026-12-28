using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>A line of the list that is not an item: "Found · 2", "In former versions · 3".</summary>
internal sealed record ListHeader(string Text, bool Old) { public override string ToString() => Text; }

/// <summary>A row of "In former versions": the item as it is now and the version that has the query.</summary>
internal sealed record OldFind(VaultItem Item, FormerFind Found);

// What the search has found (window-search-full.html): the rows of the list, first the present items, then those that have the
// query only in a former version; the walk through them with Enter; the view of a former version in the place of the editor.
// Looking at a former version changes nothing: the present item stays open behind it with its unsaved edits.
public partial class MainWindow
{
    private static Color OldHeaderColor => Paint.ListBack.Color;
    private static Color OldHeaderFlash => Paint.HitFlash.Color;
    private readonly SolidColorBrush oldHeaderBrush = new(OldHeaderColor); // Shared by the header in the list and the pinned one: both flash.
    private DispatcherTimer? oldFlashEnd;
    private Func<bool> animateFlash = static () => SystemParameters.ClientAreaAnimation; // "Animation effects" of Windows; a field for the tests.

    private ItemSort itemSort; // Until the program is closed; at the start it comes from the settings.
    private IReadOnlyList<VaultItem> foundNow = [];
    private IReadOnlyList<OldFind> foundOld = [];
    /// <summary>For every present item found: how many stops Enter makes there, one for each match in its text, at least one.</summary>
    private readonly Dictionary<string, int> stopsNow = [];

    // The search through former versions. The texts are read once and dropped with the end of the search.
    private FormerSearch? formerTexts;
    private TextQuery? formerQuery; // What formerHits are for; null: nothing is known.
    private IReadOnlyList<FormerFind> formerHits = [];
    private bool formerRunning;
    private CancellationTokenSource? formerCancel;
    private Task formerTask = Task.CompletedTask;
    private (string Typed, string Other)? formerCorrected; // Only former versions have the query typed in the other keyboard layout.

    private OldFind? oldShown; // The former version in the place of the editor.
    private ItemVersion? oldVersion;
    private bool oldPasswordShown, oldPasswordHidden; // Hidden: with "Hide", until another entry is opened.
    private string? oldPasswordOf;
    private TextMarkupView? oldMarkup;

    private void InitFound()
    {
        var words = (ItemTitleConverter)Resources["ItemTitleConverter"];
        NameRows(ItemList, value => value switch
        {
            // As the row shows it: the title, the second line, the found attachment, the date that is near.
            VaultItem item => Spoken([.. new[] { null, "sub", "file", "expiry" }.Select(part => (string)words.Convert(item, typeof(string), part!, UiCulture)!)]),
            OldFind find => OldRowName(find), ListHeader header => header.Text, _ => ""
        });
        ItemList.ItemTemplateSelector = new RowTemplates((DataTemplate)ItemList.Resources["ItemRow"],
            new DataTemplate { VisualTree = RowFactory(value => value switch { ListHeader header => BuildHeader(header), OldFind find => BuildOldRow(find), _ => null }) });
        ItemList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => PinOldHeader()));
        OldPinned.Background = oldHeaderBrush;
        oldMarkup = new TextMarkupView(OldText, OldUnder, OldOver);
    }

    private sealed class RowTemplates(DataTemplate item, DataTemplate other) : DataTemplateSelector
    {
        public override DataTemplate SelectTemplate(object item1, DependencyObject container) => item1 is VaultItem ? item : other;
    }

    private static readonly Brush[] BadgeBrushes = [Paint.Badge1, Paint.Badge2, Paint.Badge3];

    /// <summary>
    /// Opens an item in the main window: all folders, no search, the item selected.
    /// Edits of the item that was open stay staged, exactly as when another row of the list is clicked.
    /// </summary>
    private void ShowItem(string id)
    {
        if (busy || session is not { } vault) return;
        CloseHistory();
        if (!GetVisibleItems(vault).Any(item => item.Id == id)) return;
        updating = true;
        Search.Clear();
        updating = false;
        LeaveOtpSection();
        folderId = "";
        LoadDraft(vault, id);
        RefreshLists();
        ShowDraft();
        if (ItemList.SelectedItem is { } selected) ItemList.ScrollIntoView(selected);
    }

    // ----- Former versions -----

    /// <summary>The vault was saved, closed or opened, or the history was deleted: the texts are read again when they are needed.</summary>
    private void ForgetFormerSearch()
    {
        formerCancel?.Cancel();
        formerRunning = false;
        formerTexts = null;
        formerQuery = null;
        formerHits = [];
        formerCorrected = null;
    }

    /// <summary>
    /// Finds out what former versions have the query. A short search ends at once; a long one goes on in the background and
    /// adds its rows when it is done. The answer is kept while the query is the same.
    /// </summary>
    /// <param name="other">The query in the other keyboard layout, tried when nothing has the typed one.</param>
    private void FindFormer(VaultSession vault, TextQuery query, TextQuery? other)
    {
        if (!layout.SearchFormerVersions || historyForgotten || !vault.Features.History || query.IsEmpty || vault.FormerVersions == 0) { ForgetFormerSearch(); return; }
        if (formerQuery == query) return;
        formerCancel?.Cancel();
        formerQuery = query;
        formerHits = [];
        formerTexts ??= vault.SearchFormer();
        var texts = formerTexts;
        var run = texts.Find(query);
        var second = other is { } corrected ? texts.Find(corrected) : null;
        formerRunning = true;
        if (Go(TimeSpan.FromMilliseconds(15), default)) { Done(); return; }
        var cancel = formerCancel = new CancellationTokenSource();
        formerTask = Wait();

        bool Go(TimeSpan? time, CancellationToken token) => run.Continue(time, token) && (run.Found.Count > 0 || second is null || second.Continue(time, token));

        async Task Wait()
        {
            try { await Task.Run(() => Go(null, cancel.Token)); }
            catch (OperationCanceledException) { return; }
            if (cancel.IsCancellationRequested || !ReferenceEquals(texts, formerTexts)) return;
            Done();
            if (session is not { } now) return;
            ShowRows(GetVisibleItems(now));
            SettleOld();
            UpdateSearchMarks(center: false);
        }

        void Done()
        {
            formerRunning = false;
            formerHits = run.Found;
            if (run.Found.Count > 0 || second is not { Found.Count: > 0 }) return;
            formerHits = second.Found;
            formerCorrected = (query.Text!, other!.Value.Text!);
            formerQuery = other;
            otherLayoutQuery = other.Value.Text;
        }
    }

    // ----- The rows -----

    /// <summary>What the words in the rows depend on, apart from the items.</summary>
    private (TextQuery Query, int Language, bool Searching, DateOnly Today, FolderInfo[] Folders, string Basket) rowsLook;

    private string TitleOf(VaultItem item) => string.IsNullOrWhiteSpace(item.Title) ? T(item.DisplayTitle) : item.Title;

    /// <summary>Fills the list from <see cref="foundNow"/> and <see cref="formerHits"/>, and colours the folders after it.</summary>
    private void ShowRows(IReadOnlyList<VaultItem> visible)
    {
        bool was = updating;
        updating = true;
        try
        {
            bool searching = Searching;
            var query = SearchQuery;
            var now = foundNow.Select(item => item.Id).ToHashSet();
            foundItems = searching ? now : null;
            var byId = searching && formerHits.Count > 0 ? visible.ToDictionary(item => item.Id) : [];
            var hits = formerHits.Where(hit => !now.Contains(hit.Id) && byId.ContainsKey(hit.Id)).ToDictionary(hit => hit.Id);
            foundOld = !searching || hits.Count == 0 ? [] : VaultSorting.SortItems(hits.Keys.Select(id => byId[id]), itemSort, UiCulture, TitleOf).Select(item => new OldFind(item, hits[item.Id])).ToList();
            stopsNow.Clear();
            if (searching) foreach (var item in foundNow) stopsNow[item.Id] = Math.Max(1, TextMatches.Find(item.Text, query, MaxSearchMarks).Count);

            ShowSearchWords();
            SearchLayoutHint.Visibility = otherLayoutQuery is null ? Visibility.Collapsed : Visibility.Visible;
            SearchLayoutHint.Text = otherLayoutQuery is null ? "" : T("По запросу «{0}» ничего нет. Показано для «{1}».").Replace("{1}", otherLayoutQuery).Replace("{0}", Search.Text.Trim());
            var rowTexts = (ItemTitleConverter)Resources["ItemTitleConverter"];
            rowTexts.SearchPath = searching ? item => FolderPathText(item.FolderId) : null;
            // The lines are made here once: the words of a row depend on the clock and on the settings.
            var lines = BasketOpen && !searching && session is { } vault ? BasketNow(vault).ToDictionary(item => item.Item.Id, item => BasketLine(vault, item)) : null;
            rowTexts.Note = lines is null ? null : item => lines.GetValueOrDefault(item.Id, "");
            string basketLook = lines is null ? "" : string.Join("|", lines.Values.Order(StringComparer.Ordinal)) + " ";
            rowTexts.FolderOf = item => folderNodes.TryGetValue(item.FolderId, out var node) ? node.Tag as FolderInfo : null;
            rowTexts.SearchQuery = query;
            var files = searching ? foundNow.Where(item => item.Attachments.Count > 0).ToDictionary(item => item.Id, item => OnlyInFiles(item, query)) : [];
            rowTexts.FoundFiles = item => files.GetValueOrDefault(item.Id, "");
            var rows = new List<object>();
            if (searching && foundNow.Count > 0) rows.Add(new ListHeader(T("Найдено · {0}").Replace("{0}", foundNow.Count.ToString(UiCulture)), Old: false));
            rows.AddRange(foundNow);
            string old = T("В старых версиях · {0}").Replace("{0}", foundOld.Count.ToString(UiCulture));
            if (foundOld.Count > 0) { rows.Add(new ListHeader(old, Old: true)); rows.AddRange(foundOld); }
            OldPinnedText.Text = old;
            // The same rows with the same words stay as they are: the list keeps its place while Enter goes through it.
            var look = (query, language, searching, todayNow(), displayedFolders, basketLook);
            if (ItemList.ItemsSource is not List<object> shown || look != rowsLook || !shown.SequenceEqual(rows)) ItemList.ItemsSource = rows;
            rowsLook = look;
            SelectOpenRow();
            RefreshFolderCounts(visible);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, PinOldHeader);
        }
        finally { updating = was; }
    }

    private object? OpenRow => oldShown is { } old ? foundOld.FirstOrDefault(find => find.Item.Id == old.Item.Id && find.Found.Key == old.Found.Key) : foundNow.FirstOrDefault(item => item.Id == draft?.Id);

    private void SelectOpenRow()
    {
        bool was = updating;
        updating = true;
        ItemList.SelectedItem = OpenRow;
        updating = was;
    }

    private static Brush BadgeOf(int index) => BadgeBrushes[index % BadgeBrushes.Length];
    private static readonly Brush[] BadgeInks = [Paint.BadgeInk1, Paint.BadgeInk2, Paint.BadgeInk3];

    private Border BuildHeader(ListHeader header) => new()
    {
        Background = header.Old ? oldHeaderBrush : Brushes.Transparent, BorderBrush = LineBrush, BorderThickness = new Thickness(0, header.Old ? 1 : 0, 0, 0),
        Padding = new Thickness(14, header.Old ? 9 : 5, 14, 5), Margin = new Thickness(0, header.Old ? 5 : 0, 0, 0),
        Child = new TextBlock { Text = header.Text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = header.Old ? WarningBrush : NowInk, TextTrimming = TextTrimming.CharacterEllipsis }
    };

    private Grid BuildOldRow(OldFind find)
    {
        string title = TitleOf(find.Item), version = KeyName(find.Found.Key), where = FieldLabel(find);
        var row = new Grid();
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new() { Width = width });
        int badge = foundNow.Count + Math.Max(0, foundOld.ToList().IndexOf(find));
        row.Children.Add(new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Background = BadgeOf(badge),
            Child = new TextBlock { Text = System.Globalization.StringInfo.GetNextTextElement(title.TrimStart()).ToUpper(UiCulture), Foreground = BadgeInks[badge % BadgeInks.Length], FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var line = MarkQuery(find.Found.Line, SearchQuery, near: true);
        line.FontSize = 12; line.Foreground = QuietInk; line.TextTrimming = TextTrimming.CharacterEllipsis; line.Margin = new Thickness(0, 2, 0, 0);
        if (find.Found.Field == 'a') line.Inlines.InsertBefore(line.Inlines.FirstInline, new InlineUIContainer(new System.Windows.Shapes.Path
            { Data = (Geometry)FindResource("ClipIcon"), Width = 12, Height = 12, Stretch = Stretch.Uniform, StrokeThickness = 1.3, Stroke = Paint.TextSegment, Margin = new Thickness(0, 0, 5, 0) }) { BaselineAlignment = BaselineAlignment.Center });
        else if (where.Length > 0) line.Inlines.InsertBefore(line.Inlines.FirstInline, new Run(where + ": "));
        words.Children.Add(line);
        Grid.SetColumn(words, 1);
        row.Children.Add(words);
        var pill = new Border { Background = (Brush)FindResource("PendingSaveBackground"), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = version, FontSize = 12, Foreground = WarningBrush } };
        Grid.SetColumn(pill, 2);
        row.Children.Add(pill);
        return row;
    }

    /// <summary>The line itself is seen in the row, but it may be of a text, so only its place is said.</summary>
    private string OldRowName(OldFind find) => Join(TitleOf(find.Item), T("Старая версия {0} от {1}.").Replace("{0}", KeyName(find.Found.Key)).Replace("{1}", DateOf(find)), FieldLabel(find));

    /// <summary>"login", "title"; empty for the text of a file, where the line says it all.</summary>
    private string FieldLabel(OldFind find) => find.Found.Field == 'n' && find.Item.Kind == ItemKind.Text ? "" : FieldName(find.Found.Field, file: false).ToLower(UiCulture);
    private string DateOf(OldFind find) => find.Found.SavedAt.ToLocalTime().ToString("d", UiCulture);

    /// <summary>A text with the matches yellow, the strong one orange.</summary>
    /// <param name="near">Of a long line only the piece around the first match.</param>
    private static TextBlock MarkQuery(string text, TextQuery query, bool near = false, bool strong = false)
    {
        var block = new TextBlock();
        var matches = TextMatches.Find(text, query, 50);
        int at = near && matches.Count > 0 && matches[0].Start > 24 ? matches[0].Start - 12 : 0;
        if (at > 0) { if (char.IsLowSurrogate(text[at])) at--; block.Inlines.Add(new Run("…")); }
        foreach (var match in matches)
        {
            block.Inlines.Add(new Run(text[at..match.Start]));
            block.Inlines.Add(Marks.Found(text.Substring(match.Start, match.Length), strong && match.Start == matches[0].Start ? CurrentMark : null));
            at = match.End;
        }
        block.Inlines.Add(new Run(near ? Shorten(text[at..], 300) : text[at..]));
        return block;
    }

    private static readonly Brush CurrentMark = Paint.HitCurrent;

    // ----- The header of former versions stays in sight -----

    /// <summary>While its own place is below what is seen, the header is at the bottom of the list.</summary>
    private void PinOldHeader()
    {
        if (searchStrip || ItemList.ItemsSource is not List<object> rows) { OldPinned.Visibility = Visibility.Collapsed; return; }
        int index = foundOld.Count == 0 ? -1 : rows.FindIndex(row => row is ListHeader { Old: true });
        bool below = false;
        if (index >= 0 && ListScroll is { } scroll && index >= scroll.VerticalOffset)
            below = ItemList.ItemContainerGenerator.ContainerFromIndex(index) is not ListBoxItem { ActualHeight: > 0 } container ||
                container.TranslatePoint(new Point(0, container.ActualHeight), ItemList).Y > ItemList.ActualHeight + 0.5;
        OldPinned.Visibility = below ? Visibility.Visible : Visibility.Collapsed;
    }

    private ScrollViewer? listScroll;
    private ScrollViewer? ListScroll => listScroll ??= FindScroll(ItemList);

    private static ScrollViewer? FindScroll(DependencyObject parent)
    {
        for (int n = 0; n < VisualTreeHelper.GetChildrenCount(parent); n++)
            if (VisualTreeHelper.GetChild(parent, n) is var child && (child as ScrollViewer ?? FindScroll(child)) is { } found) return found;
        return null;
    }

    /// <summary>Scrolls the list just enough to see the whole row. The list scrolls by rows, the last one in sight may be cut.</summary>
    private void KeepInSight(int index)
    {
        ItemList.UpdateLayout();
        if (index < 0 || ListScroll is not { ViewportHeight: > 2 } scroll) return;
        double last = scroll.VerticalOffset + scroll.ViewportHeight - 2;
        if (index <= scroll.VerticalOffset) scroll.ScrollToVerticalOffset(index - 1); // With the header above the first row.
        else if (index > last) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + index - last);
    }

    /// <summary>All the present items are passed: the header flashes twice, less than a second; without animations it is coloured for a moment.</summary>
    private void FlashOldHeader()
    {
        oldFlashEnd?.Stop();
        oldHeaderBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        if (animateFlash())
        {
            oldHeaderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(OldHeaderColor, OldHeaderFlash, TimeSpan.FromMilliseconds(210)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2), FillBehavior = FillBehavior.Stop });
            return;
        }
        oldHeaderBrush.Color = OldHeaderFlash;
        oldFlashEnd = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        oldFlashEnd.Tick += (_, _) => { oldFlashEnd?.Stop(); oldHeaderBrush.Color = OldHeaderColor; };
        oldFlashEnd.Start();
    }

    // ----- Enter and Shift+Enter -----

    /// <summary>The rows Enter goes through and the number of stops in each.</summary>
    private List<(object Row, int Stops)> Walk()
    {
        var walk = foundNow.Select(item => ((object)item, stopsNow.GetValueOrDefault(item.Id, 1))).ToList();
        if (layout.EnterOpensFormerVersions)
            foreach (var find in foundOld)
                walk.Add((find, find.Found.Key == oldShown?.Found.Key && find.Item.Id == oldShown.Item.Id ? Math.Max(1, TextMatches.Find(OldText.Text, SearchQuery, MaxSearchMarks).Count) : StopsOf(find)));
        return walk;
    }

    private readonly Dictionary<FormerFind, int> stopsOld = new(ReferenceEqualityComparer.Instance);

    private int StopsOf(OldFind find)
    {
        if (stopsOld.TryGetValue(find.Found, out int stops)) return stops;
        return stopsOld[find.Found] = Math.Max(1, formerTexts?.CountInText(find.Found, SearchQuery, MaxSearchMarks) ?? 0);
    }

    /// <summary>The place in the walk, from 0; -1 when what is open is not in it. In the narrow window the list has no open item: then the last one counts.</summary>
    private int Position(List<(object Row, int Stops)> walk)
    {
        var (id, key, hit) = draft is null ? lastStop : (draft.Id, oldShown?.Found.Key ?? "", searchHit);
        int before = 0;
        foreach (var (row, stops) in walk)
        {
            if (row is VaultItem item ? key.Length == 0 && item.Id == id : row is OldFind find && find.Item.Id == id && find.Found.Key == key) return before + Math.Min(hit, stops - 1);
            before += stops;
        }
        return -1;
    }

    /// <summary>The next or the previous match: every match in a text, then the next found row, in a circle. The caret stays in the search field.</summary>
    private void StepMatch(int step)
    {
        if (busy || session is null || !Searching) return;
        var walk = Walk();
        int total = walk.Sum(row => row.Stops), at = Position(walk);
        if (!layout.EnterOpensFormerVersions && foundOld.Count > 0 && (total == 0 || at >= 0 && at + step >= total)) FlashOldHeader();
        if (total == 0) return;
        int next = at < 0 ? step < 0 ? total - 1 : 0 : (at + step + total) % total;
        int row = 0;
        for (; next >= walk[row].Stops; row++) next -= walk[row].Stops;
        if (jsonView) SetJsonView(false); // The matches are marked in the plain text only.
        if (!ReferenceEquals(walk[row].Row, OpenRow)) ItemList.SelectedItem = walk[row].Row; // Opens it as a click does.
        searchHit = next;
        UpdateSearchMarks(center: true);
        KeepInSight(ItemList.SelectedIndex);
        ShowOpenFolder();
    }

    // ----- A former version in the place of the editor -----

    private void OpenOld(OldFind find)
    {
        if (busy || session is not { } vault || find == oldShown) return;
        if (vault.GetHistory(find.Item.Id).FirstOrDefault(version => version.Key == find.Found.Key && !version.IsCurrent) is not { Item: not null } version) return;
        LoadDraft(vault, find.Item.Id); // The present item, with its unsaved edits, is behind the former version.
        (oldShown, oldVersion, oldPasswordShown) = (find, version, layout.AlwaysShowPasswords && !(oldPasswordHidden && find.Item.Id == oldPasswordOf));
        if (find.Item.Id != oldPasswordOf) (oldPasswordOf, oldPasswordHidden) = (find.Item.Id, false);
        OldScroll.ScrollToTop();
        RefreshLists();
        ShowDraft();
        Status.Text = T("Открыта старая версия {0}. Файл хранилища не меняется").Replace("{0}", KeyName(find.Found.Key));
    }

    /// <summary>Forgets the former version; the caller shows what comes instead.</summary>
    private void DropOld()
    {
        oldShown = null;
        oldVersion = null;
        OldEntry.Children.Clear();
        OldFiles.Children.Clear();
        OldNoteText.Inlines.Clear();
        OldText.Clear();
        OldTitle.Text = OldFolder.Text = "";
        OldTitle.ToolTip = OldFolder.ToolTip = null;
        OldScroll.Visibility = Visibility.Collapsed;
    }

    /// <summary>The open former version is not among the found ones any more: the present item is shown.</summary>
    private void SettleOld()
    {
        if (oldShown is null || formerRunning || OpenRow is not null) return;
        ShowPresent();
    }

    private void ShowPresent()
    {
        DropOld();
        RefreshLists();
        ShowDraft();
        Status.Text = T("Хранилище открыто");
    }

    private void OldPresentClick(object sender, RoutedEventArgs e) { if (!busy && oldShown is not null) ShowPresent(); }

    private void OldRestoreClick(object sender, RoutedEventArgs e)
    {
        if (busy || LookOnly || draft is null || oldVersion is not { } version || OwnEdits(draft.Id).Length > 0) return;
        DropOld();
        RestoreVersion(version);
    }

    /// <summary>Unsaved edits of the present item stop "Restore" here as in the history.</summary>
    private void ShowOldBlock()
    {
        OldBlocked.Children.Clear();
        OldRestore.IsEnabled = true;
        OldRestore.ToolTip = null;
        if (oldShown is null || draft is null || BlockedNote(draft.Id) is not { } note) return;
        note.Margin = new Thickness(0, 6, 0, 2);
        OldBlocked.Children.Add(note);
        Block(OldRestore, true);
    }

    /// <summary>Builds the pane: the fields of the version, only to look at and to copy.</summary>
    private void ShowOld()
    {
        if (ReadingOpen && session is { } own) { ShowDeleted(own, draft!); return; }
        if (oldShown is not { } find || oldVersion?.Item is not { } item || draft is null) return;
        var query = SearchQuery;
        char field = find.Found.Field;
        bool file = item.Kind == ItemKind.Text, inText = TextMatches.Contains(item.Text, query);
        string present = field switch { 't' => draft.Title, 'l' => draft.Login, 'u' => draft.Site, 'a' => string.Join(", ", draft.Attachments.Select(file => file.Name)), _ => draft.Text };

        OldTitle.Inlines.Clear();
        OldTitle.Inlines.AddRange(MarkQuery(TitleOf(item), query, strong: field == 't' && !inText).Inlines.ToList());
        OldTitle.ToolTip = TitleOf(item);
        OldFolder.Text = (ItemFolder.SelectedItem as FolderInfo)?.Name ?? "";
        OldFolder.ToolTip = OldFolder.Text;
        OldHistoryLabel.Text = " " + T("История · {0}").Replace("{0}", (session?.HistoryCount(draft.Id) ?? 0).ToString(UiCulture));
        OldNoteText.Inlines.Clear();
        OldNoteText.Inlines.Add(new Run(T("Старая версия {0} от {1}.").Replace("{0}", KeyName(find.Found.Key)).Replace("{1}", DateOf(find)) + " ") { FontWeight = FontWeights.SemiBold });
        if (file && field == 'n') OldNoteText.Inlines.Add(new Run(T("Сейчас в файле этой строки нет.")));
        else
        {
            string[] now = T("Сейчас {0}: {1}").Replace("{0}", FieldName(field, file: false).ToLower(UiCulture)).Split("{1}");
            string value = present.Trim().Length == 0 ? T("пусто") : Shorten(present.ReplaceLineEndings(" "), 300);
            OldNoteText.Inlines.AddRange(new Inline[] { new Run(now[0]), new Run(value) { FontWeight = FontWeights.SemiBold }, new Run(now[^1]) });
        }
        OldPresent.Content = T(file ? "Нынешний файл" : "Нынешняя запись");
        OldRestore.Content = T("Восстановить");
        ShowOldBlock();
        ShowOldFields(item, field, oldVersion.Skipped);
    }

    /// <summary>The fields, the text and the attachments, only to look at and to copy.</summary>
    /// <param name="field">The letter of the field the search has found; "-": none.</param>
    private void ShowOldFields(VaultItem item, char field, IReadOnlyList<SkippedAttachment> skipped)
    {
        var query = SearchQuery;
        bool file = item.Kind == ItemKind.Text, inText = TextMatches.Contains(item.Text, query);
        OldEntry.Children.Clear();
        if (!file)
        {
            OldField("Логин", item.Login, 'l', CopyOldField(CopyField.Login, item));
            var toggle = new Button { Content = T(oldPasswordShown ? "Скрыть" : "Показать"), Style = (Style)FindResource("FieldAction") };
            toggle.Click += (_, _) => { oldPasswordHidden = oldPasswordShown; oldPasswordShown = !oldPasswordShown; ShowOld(); };
            OldField("Пароль", item.Password.Length == 0 || oldPasswordShown ? item.Password : HiddenPassword, ' ', toggle, CopyOldField(CopyField.Password, item));
            bool web = SiteAddress.TryGetWebUri(item.Site, out var uri);
            var open = new Button { Content = T("Открыть"), Style = (Style)FindResource("FieldAction"), IsEnabled = web };
            open.Click += (_, _) => OpenSite(uri);
            OldField("Сайт", item.Site, 'u', open, CopyOldField(CopyField.Site, item));
            var label = new TextBlock { Text = T("Действует до"), Style = (Style)FindResource("FieldLabel"), Margin = new Thickness(0, 14, 0, 4) };
            OldEntry.Children.Add(label);
            OldEntry.Children.Add(OldBox(new TextBlock { Text = item.Expires is { } day ? Expiry.Format(day) : T("дд.мм.гггг"), Foreground = item.Expires is null ? Paint.TextHint : TextBrush }, found: false, width: 112));
            OldEntry.Children.Add(new TextBlock { Text = T("Заметка"), Style = (Style)FindResource("FieldLabel"), Margin = new Thickness(0, 14, 0, 4) });
        }
        if (OldText.Text != item.Text) OldText.Text = item.Text;
        OldText.MinHeight = file ? MinFileTextHeight : MinNoteHeight;
        OldTextHost.Margin = new Thickness(0, file ? 8 : 0, 0, 0);
        AutomationProperties.SetName(OldText, T(file ? "Содержимое файла" : "Заметка"));
        oldMarkup!.SetDates(file && item.Title.Trim().EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? null : DescribeDate);
        OldFiles.Children.Clear();
        int files = item.Attachments.Count + skipped.Count;
        OldFiles.Children.Add(new TextBlock { Text = T("Вложения · {0}").Replace("{0}", files.ToString(UiCulture)), FontSize = 16, FontWeight = FontWeights.SemiBold });
        AttachmentLines(OldFiles, item.Attachments, skipped, query);
        PlaceOldNote();

        void OldField(string name, string value, char letter, params Button[] actions)
        {
            OldEntry.Children.Add(new TextBlock { Text = T(name), Style = (Style)FindResource("FieldLabel"), Margin = new Thickness(0, letter == 'l' ? 8 : 14, 0, 4) });
            var line = new DockPanel();
            foreach (var action in actions.Reverse()) { DockPanel.SetDock(action, Dock.Right); line.Children.Add(action); }
            var text = letter == ' ' ? new TextBlock { Text = value } : MarkQuery(value, query, strong: letter == field && !inText);
            if (letter == ' ' && oldPasswordShown) text.FontFamily = new FontFamily("Consolas");
            text.TextWrapping = TextWrapping.Wrap;
            line.Children.Add(OldBox(text, letter == field));
            OldEntry.Children.Add(line);
        }

        Border OldBox(TextBlock text, bool found, double width = double.NaN)
        {
            text.VerticalAlignment = VerticalAlignment.Center;
            return new Border { Child = text, MinHeight = 36, Width = width, HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left, Background = Paint.Field, BorderBrush = found ? Paint.ChangedLine : Paint.FieldLine,
                BorderThickness = new Thickness(found ? 2 : 1), CornerRadius = new CornerRadius(6), Padding = found ? new Thickness(9, 6, 9, 6) : new Thickness(10, 7, 10, 7) };
        }

        Button CopyOldField(CopyField what, VaultItem from)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var button = new Button { Content = content, Style = (Style)FindResource(what == CopyField.Password ? "FieldActionPrimary" : "FieldAction"), IsEnabled = (what switch { CopyField.Login => from.Login, CopyField.Password => from.Password, _ => from.Site }).Length > 0 };
            content.Children.Add(new System.Windows.Shapes.Path { Data = (Geometry)FindResource("CopyIcon"), Width = 16, Height = 16, StrokeThickness = 1.5, Stroke = what == CopyField.Password ? Paint.OnAccent : TextBrush, VerticalAlignment = VerticalAlignment.Center });
            content.Children.Add(new TextBlock { Text = T("Копировать"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            AutomationProperties.SetName(button, T(what switch { CopyField.Login => "Скопировать логин", CopyField.Password => "Скопировать пароль", _ => "Скопировать адрес" }));
            button.Click += (_, _) => Copy(what, from);
            return button;
        }
    }

    private void OldFieldsSizeChanged(object sender, SizeChangedEventArgs e) { if (e.WidthChanged) PlaceOldNote(); }

    /// <summary>The two buttons are to the right of the words when both have room, otherwise under them.</summary>
    private void PlaceOldNote()
    {
        OldNoteButtons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool beside = OldFields.ActualWidth - 24 - OldNoteButtons.DesiredSize.Width >= 230;
        DockPanel.SetDock(OldNoteButtons, beside ? Dock.Right : Dock.Bottom);
        OldNoteButtons.HorizontalAlignment = beside ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        OldNoteButtons.Margin = beside ? new Thickness(10, 0, 0, 0) : new Thickness(0, 8, 0, 0);
    }
}
