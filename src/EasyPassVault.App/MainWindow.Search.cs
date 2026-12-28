using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The search field above the list looks through every folder. This part keeps what goes with it: the counter, the marks in
// the open text and the folders above the found items. The rows and the walk with Enter are in MainWindow.Found.cs.
public partial class MainWindow
{
    private const int MaxSearchMarks = 1000;

    private int searchHit;
    private string? searchHitItem; // The item, or the item with the key of the former version, whose match it is.
    private (string Id, string Key, int Hit) lastStop = ("", "", 0);
    private HashSet<string>? foundItems; // Items in the list while a search is on.
    private readonly HashSet<string> expandedBySearch = [];

    private string? otherLayoutQuery; // The corrected query while the typed one finds nothing.

    /// <summary>What the list, the marks and the counter look for.</summary>
    private TextQuery SearchQuery => new(otherLayoutQuery ?? Search.Text.Trim(), layout.SearchBothAlphabets);
    private bool Searching => !string.IsNullOrWhiteSpace(Search.Text);

    /// <summary>The query for the other keyboard layout; null when that setting is off or the query stays the same.</summary>
    private TextQuery? OtherLayoutQuery(string typed) =>
        layout.SearchOtherLayout && TextMatches.InOtherLayout(typed.Trim()) is { } other ? new(other, layout.SearchBothAlphabets) : null;

    /// <summary>Folders from the top level down to <paramref name="id"/>; the vault root only for items lying in it.</summary>
    private List<FolderInfo> FolderPath(string id)
    {
        var path = new List<FolderInfo>();
        while (folderNodes.TryGetValue(id, out var node) && node.Tag is FolderInfo folder)
        {
            path.Insert(0, folder);
            if (folder.ParentId is null) break;
            id = folder.ParentId;
        }
        if (path.Count > 1) path.RemoveAt(0);
        return path;
    }

    /// <summary>
    /// Opens the folders above those with found items, so that every highlighted row is visible. Folders opened this way
    /// are closed again when they are no longer needed, except those above the selected folder.
    /// </summary>
    private void ExpandFoundFolders(IEnumerable<string> found)
    {
        var needed = found.SelectMany(FoldersAbove).ToHashSet();
        foreach (string id in needed)
            if (!folderNodes[id].IsExpanded) { folderNodes[id].IsExpanded = true; expandedBySearch.Add(id); }
        var extra = expandedBySearch.Where(id => !needed.Contains(id)).ToArray();
        var aboveSelected = Searching ? [] : FoldersAbove(folderId).ToHashSet();
        foreach (string id in extra)
        {
            expandedBySearch.Remove(id);
            if (!aboveSelected.Contains(id) && folderNodes.TryGetValue(id, out var node)) node.IsExpanded = false;
        }
    }

    private IEnumerable<string> FoldersAbove(string id)
    {
        while (folderNodes.TryGetValue(id, out var node) && node.Tag is FolderInfo { ParentId: { } parentId })
            yield return id = parentId;
    }

    /// <summary>Scrolls the tree to the first folder with found items, once its row has been laid out.</summary>
    private void ShowFirstFoundFolder()
    {
        if (!Searching) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var first = displayedFolders.Select(folder => folderNodes[folder.Id])
                .Where(node => node.Header is FolderHeader { IsDimmed: false })
                .MinBy(node => node.TranslatePoint(new Point(), FolderList).Y);
            first?.BringIntoView(new Rect(0, 0, 1, 32)); // Its own row, without the nested folders.
        });
    }

    /// <summary>Scrolls the tree to the yellow folder.</summary>
    private void ShowOpenFolder() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        folderNodes.Values.FirstOrDefault(node => node.Header is FolderHeader { IsOpen: true })?.BringIntoView(new Rect(0, 0, 1, 32)));

    private string FolderPathText(string id) => string.Join(" › ", FolderPath(id).Select(folder => folder.DisplayName));

    private void SearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift) { e.Handled = true; StepMatch(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1); }
        else if (e.Key == Key.Escape && LeaveSearchStrip()) e.Handled = true;
        else if (e.Key == Key.Escape && Search.Text.Length > 0) { e.Handled = true; Search.Clear(); }
    }

    // ----- Ctrl+F, and the search field above the open item in the compact window (one field, it only moves) -----

    /// <summary>Ctrl+F asked for the field while nothing is typed: it goes away again when the caret leaves it empty.</summary>
    private bool searchAsked;
    private bool searchStrip;

    /// <summary>Puts the caret into the search field of what is open and selects what is typed there. False: a question is open, or a view with a search of its own.</summary>
    private bool FocusSearch()
    {
        if (session is null || busy || SettingsOpen || ExpiryOpen || JsonView.IsKeyboardFocusWithin) return false;
        if (new UIElement[] { OtpOverlay, SaveFailureOverlay, BusyOverlay }.Any(overlay => overlay.Visibility == Visibility.Visible)) return false;
        CloseChanges();
        var field = vaultHistoryOpen ? HistorySearch : otpOpen ? OtpSearch : Search;
        if (field == Search)
        {
            CloseHistory();
            searchAsked = compact && draft is not null && !Searching;
            ApplySearchStrip();
        }
        field.Focus();
        field.SelectAll();
        return true;
    }

    /// <summary>
    /// Compact window: the list gives its place to the open item, but while there is a query its search field stays above. The field is
    /// not another one, so the caret, the counter and Enter go on without a break. The rest of the list is hidden.
    /// </summary>
    private void ApplySearchStrip()
    {
        bool open = compact && draft is not null, strip = open && (Searching || searchAsked);
        if (!open || Searching) searchAsked = false;
        ListPane.Visibility = open && !strip ? Visibility.Collapsed : Visibility.Visible;
        if (strip == searchStrip) return;
        searchStrip = strip;
        foreach (UIElement part in ListTop.Children) if (part != SearchLine && part != SearchKeys && part != SearchNoResults && part != CompactFolderPicker)
            if (strip) part.Visibility = Visibility.Collapsed; else part.ClearValue(VisibilityProperty);
        CompactFolderPicker.Visibility = compact && !strip ? Visibility.Visible : Visibility.Collapsed;
        ItemList.Visibility = ListBottom.Visibility = strip ? Visibility.Collapsed : Visibility.Visible;
        ListTop.Margin = strip ? new Thickness(14, 9, 14, 9) : new Thickness(14, 14, 14, 6);
        ListPane.BorderThickness = strip ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
        Grid.SetRowSpan(ListPane, strip ? 1 : 2);
        Grid.SetColumnSpan(ListPane, strip ? 3 : 1);
        Grid.SetRow(EditorPane, strip ? 1 : 0);
        Grid.SetRowSpan(EditorPane, strip ? 1 : 2);
        ShowSearchWords();
        PinOldHeader();
    }

    /// <summary>What stands under the search field: not above an open item, where every line of height counts.</summary>
    private void ShowSearchWords()
    {
        SearchKeys.Visibility = SearchQuery.IsEmpty || searchStrip ? Visibility.Collapsed : Visibility.Visible;
        SearchNoResults.Visibility = Searching && foundNow.Count == 0 && !searchStrip ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"×" and Esc above an open item: the query and the field go away, the item stays open.</summary>
    private bool LeaveSearchStrip()
    {
        if (!searchStrip) return false;
        searchAsked = false;
        if (Search.Text.Length > 0) Search.Clear();
        ApplySearchStrip();
        (OldScroll.Visibility == Visibility.Visible ? OldBack : BackButton).Focus();
        return true;
    }

    private void SearchLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Without a new owner of the keyboard the whole window lost it: the user only looks into another program.
        if (!searchAsked || Search.Text.Length > 0 || e.NewFocus is null) return;
        searchAsked = false;
        ApplySearchStrip();
    }

    // ----- Names of attachments: the contents are never searched -----

    private static IEnumerable<string> FilesWith(VaultItem item, TextQuery query) => item.Attachments.Select(file => file.Name).Where(name => TextMatches.Contains(name, query));

    /// <summary>The attachments to name in the row of the list: only when the query is nowhere else in the item.</summary>
    private static string OnlyInFiles(VaultItem item, TextQuery query) => query.IsEmpty || new[] { item.Title, item.Login, item.Site, item.Text }.Any(text => TextMatches.Contains(text, query)) ? ""
        : string.Join(", ", FilesWith(item, query));

    private TextQuery markedFiles;

    /// <summary>The names in the open item are marked too.</summary>
    private void MarkFiles()
    {
        if (markedFiles == SearchQuery || AttachmentList.ItemsSource is not AttachmentRow[] rows) return;
        markedFiles = SearchQuery;
        AttachmentList.ItemsSource = rows.Select(row => row with { Query = markedFiles }).ToArray();
    }

    /// <summary>The query is only in the name of an attachment: the list of attachments comes into sight.</summary>
    private void ShowFoundFiles()
    {
        if (draft is null) return;
        var (part, scroll) = oldShown is null ? ((FrameworkElement)AttachmentsSection, EditorScroll) : (OldFiles, OldScroll);
        scroll.UpdateLayout();
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + part.TranslatePoint(new Point(), scroll).Y - 12);
    }

    private void NextMatchClick(object sender, RoutedEventArgs e)
    {
        StepMatch(1);
        if (Search.IsVisible) Search.Focus();
    }

    /// <summary>
    /// Keeps the counter, the "next" button, the hint and the marks in the text in step with the query and the open item.
    /// A newly opened item starts from its first match, which is brought to the middle of what is seen.
    /// </summary>
    private void UpdateSearchMarks(bool center)
    {
        var query = SearchQuery;
        string? open = draft is null ? null : draft.Id + "|" + oldShown?.Found.Key;
        if (open != searchHitItem) { searchHitItem = open; searchHit = 0; center = true; }
        string text = oldShown is null ? TextField.Text : OldText.Text;
        int count = draft is null || query.IsEmpty ? 0 : TextMatches.Find(text, query, MaxSearchMarks).Count;
        if (searchHit >= count) searchHit = 0;
        if (oldShown is null && draft is not null && stopsNow.ContainsKey(draft.Id)) stopsNow[draft.Id] = Math.Max(1, count);
        if (draft is not null) lastStop = (draft.Id, oldShown?.Found.Key ?? "", searchHit);
        (oldShown is null ? markupView : oldMarkup)?.SetSearch(query, count == 0 ? -1 : searchHit);
        SearchCountBox.Visibility = NextMatchButton.Visibility = query.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        ShowSearchWords();
        MarkFiles();
        var walk = query.IsEmpty || session is null ? [] : Walk();
        int total = walk.Sum(row => row.Stops), at = Position(walk);
        SearchCount.Text = query.IsEmpty ? "" : total == 0 ? "0" : (at < 0 ? "–" : (at + 1).ToString(UiCulture)) + " / " + total.ToString(UiCulture);
        SearchKeyNext.Text = T("следующее");
        SearchKeyBack.Text = T("предыдущее");
        string hint = T("Следующее совпадение (Enter)");
        NextMatchButton.ToolTip = hint;
        System.Windows.Automation.AutomationProperties.SetName(NextMatchButton, hint);
        if (center && count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, CenterCurrentMatch);
        else if (center && draft is not null && (oldShown is { } old ? old.Found.Field == 'a' : OnlyInFiles(draft, query).Length > 0)) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ShowFoundFiles);
    }

    /// <summary>Scrolls the editor so that the current match is in the middle of what is visible.</summary>
    private void CenterCurrentMatch()
    {
        if (draft is null || jsonView && oldShown is null) return;
        var (view, box, scroll) = oldShown is null ? (markupView, TextField, EditorScroll) : (oldMarkup, OldText, OldScroll);
        view!.Update(); // Line positions are known only after layout.
        if (view.CurrentHit is not { } hit) return;
        double y = box.TranslatePoint(new Point(hit.X, hit.Top + hit.Height / 2), scroll).Y;
        scroll.ScrollToVerticalOffset(scroll.VerticalOffset + y - scroll.ViewportHeight / 2);
    }
}

/// <summary>A <see cref="TextBlock"/> text with the search query marked yellow: titles in the list of items.</summary>
public static class SearchHighlight
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(SearchHighlight), new PropertyMetadata("", Changed));
    public static readonly DependencyProperty QueryProperty = DependencyProperty.RegisterAttached(
        "Query", typeof(TextQuery), typeof(SearchHighlight), new PropertyMetadata(default(TextQuery), Changed));

    public static string GetText(DependencyObject target) => (string)target.GetValue(TextProperty);
    public static void SetText(DependencyObject target, string value) => target.SetValue(TextProperty, value);
    public static TextQuery GetQuery(DependencyObject target) => (TextQuery)target.GetValue(QueryProperty);
    public static void SetQuery(DependencyObject target, TextQuery value) => target.SetValue(QueryProperty, value);

    private static void Changed(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not TextBlock block) return;
        string text = GetText(block) ?? "";
        var query = GetQuery(block);
        block.Inlines.Clear();
        int position = 0;
        foreach (var match in TextMatches.Find(text, query, 50))
        {
            if (match.Start > position) block.Inlines.Add(new Run(text[position..match.Start]));
            block.Inlines.Add(Marks.Found(text.Substring(match.Start, match.Length)));
            position = match.End;
        }
        if (position < text.Length) block.Inlines.Add(new Run(text[position..]));
    }
}
