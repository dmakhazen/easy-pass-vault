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

// The history of an entry or a file, and of the whole vault (window-history-final.html). Both take the place of the list and
// the editor. The versions are read when the page opens and thrown away when it closes: old passwords are in them.
// Returning a version is an edit like any other: it waits for "Save".
public partial class MainWindow
{
    /// <summary>A version returned before saving. Unchanged, it becomes the current one again and no new version appears.</summary>
    private readonly Dictionary<string, ItemVersion> restoredVersions = [];

    private string? historyId; // The item whose history is open.
    private bool vaultHistoryOpen;
    private IReadOnlyList<ItemVersion> versions = [];
    private Dictionary<string, IReadOnlyList<ItemVersion>> allVersions = [];
    private string pickedVersion = "";
    private bool compareVersions = true, showOldPasswords, fillingHistory;
    private string? passwordsOf; // The entry whose passwords "Show" and "Hide" are about.
    private readonly HashSet<int> openedRuns = [];
    private bool HistoryOpen => HistoryPage.Visibility == Visibility.Visible;

    /// <summary>A row of the tree. Version: null for the edit that is not saved yet.</summary>
    private sealed record TreeRow(ItemVersion? Version, string Name, string What, string Date, string Hint, IReadOnlyList<(string Text, bool Quiet, bool Yellow)> Labels, VersionLanes Lanes, double Width)
    {
        /// <summary>Only what is seen in the row: the version behind it holds a password.</summary>
        public override string ToString() => Spoken([Name, What, Date, .. Labels.Select(label => label.Text)]);
    }
    /// <summary>A row of the history of the vault: one action, or a version saved before there was a journal.</summary>
    private sealed record VaultRow(string Key, int Number, DateTime At, string Id, string Title, string What, JournalEntry? Entry, ItemVersion? Version, ItemVersion? Was, IReadOnlyList<(string Field, string Line)> Hits)
    {
        public override string ToString() => Title;
        /// <summary>Everything of one save stands together: the number and the date are only in the first row.</summary>
        public bool First { get; init; } = true;
        /// <summary>A thin line above: another save begins.</summary>
        public bool Line { get; init; }
        /// <summary>How many rows of this save are folded under this one.</summary>
        public int More { get; init; }
        /// <summary>The journal does not reach back to this save any more: only what is left of its items is seen.</summary>
        public bool Partly { get; init; }
    }
    private const int RowsInVersion = 5; // More than so many rows: the first four and "Show N more".
    private readonly HashSet<int> openedVersions = [];

    private HistoryOptions HistorySettings => new() { Keep = layout.KeepHistory, Versions = layout.HistoryVersions, AttachmentBytes = layout.HistoryAttachmentMegabytes < 0 ? HistoryOptions.Everything : layout.HistoryAttachmentMegabytes * 1024L * 1024 };
    private bool IsSmall(long size) => HistorySettings.AttachmentBytes > 0 && size <= HistorySettings.AttachmentBytes;

    private void InitHistory()
    {
        NameRows(HistoryList, value => value is VaultRow row ? Spoken(row.Number > 0 ? VersionName(row.Number) : "", row.Title, row.What, When(row.At), row.More > 0 ? MoreRows(row) : "") : value is TreeRow ? value.ToString()! : "");
        HistoryList.ItemTemplate = new DataTemplate { VisualTree = RowFactory(value => value switch { TreeRow row => BuildTreeRow(row), VaultRow row => BuildVaultRow(row), _ => null }) };
    }

    // ----- Opening and closing -----

    private void HistoryClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { } vault || draft is null || original is null) return;
        OpenItemHistory(vault, draft.Id, null);
    }

    private void VaultHistoryClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { } vault) return;
        if (vaultHistoryOpen) { CloseHistory(); return; }
        CloseHistory();
        vaultHistoryOpen = true;
        allVersions = AllVersions(vault);
        updating = true; HistorySearch.Clear(); updating = false;
        ShowHistoryPage();
        FillVaultRows();
    }

    private void OpenItemHistory(VaultSession vault, string id, string? key)
    {
        CloseHistory();
        historyId = id;
        ReadVersions(vault);
        compareVersions = true;
        // The last former version is what one usually looks for.
        pickedVersion = key ?? versions.LastOrDefault(version => !version.IsCurrent)?.Key ?? versions[^1].Key;
        ShowHistoryPage();
        FillTree();
    }

    /// <summary>Without the former versions when they are deleted among the unsaved edits.</summary>
    private IReadOnlyList<ItemVersion> VersionsOf(VaultSession vault, string id) => historyForgotten ? vault.GetHistory(id).Where(version => version.IsCurrent).ToList() : vault.GetHistory(id);

    private Dictionary<string, IReadOnlyList<ItemVersion>> AllVersions(VaultSession vault) => vault.GetHistories().ToDictionary(pair => pair.Key,
        pair => historyForgotten ? pair.Value.Where(version => version.IsCurrent).ToList() : pair.Value);

    /// <summary>In the order in which they were made, wherever the current one is.</summary>
    private void ReadVersions(VaultSession vault) => versions = VersionsOf(vault, historyId!).Select((version, index) => (version, index)).OrderBy(x => x.version.SavedAt).ThenBy(x => x.version.Number).ThenBy(x => x.index).Select(x => x.version).ToList();

    private void ShowHistoryPage()
    {
        CloseChanges(); CloseExpiry();
        (showOldPasswords, passwordsOf) = (layout.AlwaysShowPasswords, historyId);
        HistoryPage.Visibility = Visibility.Visible;
        Workspace.Visibility = Visibility.Collapsed;
        HistorySearch.Visibility = vaultHistoryOpen ? Visibility.Visible : Visibility.Collapsed;
        PlaceHistory();
        Dispatcher.BeginInvoke(FocusHistoryRow, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void FocusHistoryRow()
    {
        if (!HistoryOpen || HistorySearch.IsKeyboardFocused) return;
        if (HistoryList.SelectedItem is { } row) { HistoryList.ScrollIntoView(row); (HistoryList.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus(); }
    }

    /// <summary>Side by side; in the compact window the list is above.</summary>
    private void PlaceHistory()
    {
        HistoryLeftColumn.Width = compact ? new GridLength(1, GridUnitType.Star) : new GridLength(vaultHistoryOpen ? 470 : 400);
        HistoryRightColumn.Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        HistoryTopRow.Height = compact ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        HistoryBottomRow.Height = compact ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        HistoryList.MaxHeight = compact ? 200 : double.PositiveInfinity;
        Grid.SetRow(HistoryRight, compact ? 1 : 0);
        Grid.SetColumn(HistoryRight, compact ? 0 : 1);
        HistoryLeft.BorderThickness = compact ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
        HistorySearch.Width = compact ? 170 : 240;
    }

    private void CloseHistory()
    {
        if (!HistoryOpen) return;
        historyId = null;
        vaultHistoryOpen = false;
        versions = [];
        allVersions = [];
        showOldPasswords = false;
        openedRuns.Clear();
        openedVersions.Clear();
        fillingHistory = true;
        HistoryList.ItemsSource = null;
        updating = true; HistorySearch.Clear(); updating = false;
        fillingHistory = false;
        HistoryDetail.Children.Clear();
        HistoryTitle.Text = HistoryCount.Text = HistoryNotice.Text = "";
        HistoryNotice.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Collapsed;
        if (session is not null) Workspace.Visibility = Visibility.Visible;
    }

    /// <summary>After a save, a change of the language or of the view.</summary>
    private void RefreshHistory()
    {
        if (!HistoryOpen || session is not { } vault) return;
        PlaceHistory();
        if (historyId is not null)
        {
            if (!vault.Items.Any(item => item.Id == historyId) && !IsDeleted(historyId)) { CloseHistory(); return; }
            ReadVersions(vault);
            if (versions.All(version => version.Key != pickedVersion)) pickedVersion = versions.LastOrDefault(version => !version.IsCurrent)?.Key ?? versions[^1].Key;
            FillTree();
        }
        else
        {
            allVersions = AllVersions(vault);
            FillVaultRows();
        }
    }

    private void HistoryBackClick(object sender, RoutedEventArgs e)
    {
        bool item = historyId is not null;
        CloseHistory();
        if (item) HistoryButton.Focus(); else VersionBadge.Focus();
    }

    private void HistoryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (HistorySearch.IsKeyboardFocused && HistorySearch.Text.Length > 0) HistorySearch.Clear(); else HistoryBackClick(sender, e);
    }

    private void HistoryPicked(object sender, SelectionChangedEventArgs e)
    {
        if (fillingHistory) return;
        openedRuns.Clear();
        // "Hide" counts until another entry is chosen; without the setting every version starts hidden.
        string? of = historyId ?? (HistoryList.SelectedItem as VaultRow)?.Id;
        if (!layout.AlwaysShowPasswords || of != passwordsOf) (showOldPasswords, passwordsOf) = (layout.AlwaysShowPasswords, of);
        switch (HistoryList.SelectedItem)
        {
            case TreeRow { Version: { } version }: pickedVersion = version.Key; ShowVersion(); break;
            case TreeRow: ShowVersion(); break;
            case VaultRow row: pickedVersion = row.Key; ShowAction(row); break;
        }
    }

    // ----- Words -----

    private string KeyName(string key) => int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? VersionName(number)
        : DateTime.TryParseExact(key.TrimStart('d').Split('#')[0], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at.ToLocalTime().ToString("d", UiCulture) : "?";
    private string NameOf(ItemVersion version) => version.Number > 0 ? VersionName(version.Number) : KeyName(version.Key);
    private string When(DateTime at) => at.ToLocalTime().ToString("g", UiCulture);
    private string DayOf(DateTime at) => at.ToLocalTime().ToString(at.ToLocalTime().Year == DateTime.Today.Year ? UiCulture.DateTimeFormat.MonthDayPattern.Contains("MMMM") ? "dd.MM" : "M" : "d", UiCulture);

    private string FieldName(char field, bool file) => T(field switch
    {
        't' => "Название", 'l' => "Логин", 'p' => "Пароль", 'u' => "Сайт", 'e' => "Действует до", 'a' => "Вложения", 'f' => "Папка", _ => file ? "Текст" : "Заметка"
    });

    /// <summary>"changed password", "changed: login, note", "moved to the folder “Work”".</summary>
    private string EditedText(string fields, bool file, string folder) => fields switch
    {
        "t" => T("изменено название"), "l" => T("изменён логин"), "p" => T("изменён пароль"), "u" => T("изменён сайт"), "e" => T("изменён срок"), "a" => T("изменены вложения"),
        "n" => T(file ? "изменён текст" : "изменена заметка"), "f" => T("перенос в папку «{0}»").Replace("{0}", folder.Length == 0 ? T("Корень хранилища") : folder),
        "" => T("без изменений"), _ => T("изменены: {0}").Replace("{0}", string.Join(", ", fields.Select(field => FieldName(field, file).ToLower(UiCulture))))
    };

    private string ActionText(JournalEntry entry)
    {
        if (BasketActionText(entry) is { } basket) return basket;
        bool file = entry.Target == JournalTarget.File;
        return (entry.Target, entry.Action) switch
        {
            (JournalTarget.History, _) => T("удалены прежние версии: {0}").Replace("{0}", entry.WasKey),
            (JournalTarget.Folder, JournalAction.Created) => T("создана папка"), (JournalTarget.Folder, JournalAction.Deleted) => T("удалена папка"),
            (JournalTarget.Folder, _) => FolderActionText(entry),
            (JournalTarget.Code, JournalAction.Created) => T("создан код"), (JournalTarget.Code, JournalAction.Deleted) => T("удалён код"), (JournalTarget.Code, _) => T("изменён код"),
            (_, JournalAction.Created) => T(file ? "создан файл" : "создана запись"), (_, JournalAction.Deleted) => T(file ? "удалён файл" : "удалена запись"),
            (_, JournalAction.Switched) => T(file ? "переключён на {0}" : "переключена на {0}").Replace("{0}", KeyName(entry.VersionKey)),
            _ => EditedText(entry.Fields, file, entry.Folder)
        };
    }

    private static string Flat(string text) => text.ReplaceLineEndings("\n");

    /// <summary>The fields in which two states differ. Attachments too large for the history do not count.</summary>
    private string DifferentFields(VaultItem was, VaultItem now, bool folder = true)
    {
        string fields = "";
        if (was.Title != now.Title) fields += 't';
        if (was.Login != now.Login) fields += 'l';
        if (was.Password != now.Password) fields += 'p';
        if (was.Site != now.Site) fields += 'u';
        if (was.Expires != now.Expires) fields += 'e';
        if (Flat(was.Text) != Flat(now.Text)) fields += 'n';
        List<VaultAttachment> Small(VaultItem item) => item.Attachments.Where(file => IsSmall(file.Size)).ToList();
        if (!VaultAttachments.Same(Small(was), Small(now))) fields += 'a';
        if (folder && was.FolderId != now.FolderId) fields += 'f';
        return fields;
    }

    // ----- Returning a version -----

    /// <summary>A returned version that nobody has changed since: saving switches back to it.</summary>
    private bool WillSwitch(string id) => restoredVersions.TryGetValue(id, out var version) && version.Item is { } item && pendingItems.TryGetValue(id, out var pending) &&
        pending.Original?.FolderId == pending.Item.FolderId && DifferentFields(item, pending.Item, folder: false).Length == 0;

    private void RestoreVersion(ItemVersion version)
    {
        if (busy || session is null || LookOnly || draft is null || original is null || version.Item is not { } item) return;
        bool file = draft.Kind == ItemKind.Text;
        if (!version.IsCurrent && OwnEdits(draft.Id) is { Length: > 0 } own) { Status.Text = BlockedText(draft.Id, own); return; }
        CloseHistory();
        if (version.IsCurrent)
        {
            RevertClick(this, new RoutedEventArgs());
            Status.Text = T("Правка убрана. В полях то же, что в файле хранилища");
            return;
        }
        var (files, words) = WithLarge(item);
        draft = draft with { Title = item.Title, Login = item.Login, Password = item.Password, Site = item.Site, Text = item.Text, Expires = item.Expires, Attachments = files };
        restoredVersions[draft.Id] = version;
        returnedValues[draft.Id] = draft;
        TrackDraft();
        RefreshLists();
        ShowDraft();
        ForgetEditorUndo();
        Status.Text = T(file ? "Прежний текст возвращён, но ещё не сохранён" : "Прежние значения возвращены, но ещё не сохранены") + words;
    }

    /// <summary>
    /// Attachments of the version, and the present ones that are too large to have been kept in the history. The words are for the
    /// status line when a present one had to give up its name.
    /// </summary>
    private (IReadOnlyList<VaultAttachment> Files, string Words) WithLarge(VaultItem version)
    {
        var (files, renamed) = VaultAttachments.WithPresent(version.Attachments, draft!.Attachments.Where(file => !IsSmall(file.Size)));
        return (files, renamed.Count == 0 ? "" : ". " + T("Нынешние вложения с такими же именами оставлены, их новые имена: {0}").Replace("{0}", string.Join(", ", renamed)));
    }

    // ----- Unsaved edits stop a restore: they are in no version yet, so the returned values would destroy them -----

    /// <summary>What the history put into the fields: equal values there are no edit of the user. The fields it did not touch are as in the file.</summary>
    private readonly Dictionary<string, VaultItem> returnedValues = [];

    /// <summary>The fields of the item which the user changed by hand and did not save. The folder does not count: a restore never touches it.</summary>
    private string OwnEdits(string id)
    {
        if (!pendingItems.TryGetValue(id, out var pending) || pending.Original is not { } saved) return "";
        var now = pending.Item;
        var back = returnedValues.GetValueOrDefault(id, saved);
        bool Own(Func<VaultItem, object?> value) => !Equals(value(now), value(saved)) && !Equals(value(now), value(back));
        bool ownFiles = !VaultAttachments.Same(now.Attachments, saved.Attachments) && !VaultAttachments.Same(now.Attachments, back.Attachments);
        return (Own(item => item.Title) ? "t" : "") + (Own(item => item.Login) ? "l" : "") + (Own(item => item.Password) ? "p" : "") + (Own(item => item.Site) ? "u" : "")
            + (Own(item => item.Expires) ? "e" : "") + (Own(item => Flat(item.Text)) ? "n" : "") + (ownFiles ? "a" : "");
    }

    private string BlockedText(string id, string fields)
    {
        bool file = pendingItems[id].Item.Kind == ItemKind.Text;
        return T("Не сохранено: {0}. Сначала сохраните или отмените правки.").Replace("{0}", string.Join(", ", fields.Select(field => (field == 'e' ? T("Срок") : FieldName(field, file)).ToLower(UiCulture))));
    }

    /// <summary>Why "Restore" is off, and the way to turn it on. Null when nothing stops it.</summary>
    private Border? BlockedNote(string id)
    {
        if (OwnEdits(id) is not { Length: > 0 } fields) return null;
        var drop = new Button { Content = T("Отменить правки"), Style = (Style)FindResource("Plain"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        drop.Click += (_, _) => DropEdits(id);
        var line = new DockPanel();
        DockPanel.SetDock(drop, Dock.Right);
        line.Children.Add(drop);
        line.Children.Add(new TextBlock { Text = BlockedText(id, fields), FontSize = 13, Foreground = WarningBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return new Border { Child = line, Background = (Brush)FindResource("PendingSaveBackground"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7, 9, 7), Margin = new Thickness(0, 0, 0, 9) };
    }

    private void Block(Button restore, bool blocked)
    {
        if (!blocked) return;
        restore.IsEnabled = false;
        restore.ToolTip = T("Сначала сохраните или отмените правки");
        ToolTipService.SetShowOnDisabled(restore, true);
    }

    /// <summary>The edits of this one item go away, whether it is open or not; those of the others stay.</summary>
    private void DropEdits(string id)
    {
        if (busy || !pendingItems.TryGetValue(id, out var pending) || pending.Original is not { } saved) return;
        returnedValues.Remove(id);
        restoredVersions.Remove(id);
        if (draft?.Id == id) RevertClick(this, new RoutedEventArgs());
        else
        {
            pendingItems.Remove(id);
            RestoreFolder(saved.FolderId);
            RefreshLists();
            UpdateSaveState();
        }
        RefreshHistory();
        if (HistoryOpen) Dispatcher.BeginInvoke(FocusHistoryRow, System.Windows.Threading.DispatcherPriority.Input);
        Status.Text = T("Правки отменены. В полях то же, что в файле хранилища");
    }

    private void RestoreField(ItemVersion version, char field)
    {
        if (busy || LookOnly || draft is null || original is null || version.Item is not { } item) return;
        if (OwnEdits(draft.Id) is { Length: > 0 } own) { Status.Text = BlockedText(draft.Id, own); return; }
        var (files, words) = field == 'a' ? WithLarge(item) : ([], "");
        VaultItem With(VaultItem to) => field switch
        {
            't' => to with { Title = item.Title }, 'l' => to with { Login = item.Login }, 'p' => to with { Password = item.Password }, 'u' => to with { Site = item.Site },
            'e' => to with { Expires = item.Expires }, 'a' => to with { Attachments = files }, _ => to with { Text = item.Text }
        };
        returnedValues[draft.Id] = With(returnedValues.GetValueOrDefault(draft.Id, original));
        draft = With(draft);
        TrackDraft();
        RefreshLists();
        ShowDraft();
        ForgetEditorUndo();
        FillTree();
        Status.Text = T("{0}: возвращено значение из {1}. Нажмите «Сохранить», чтобы записать в файл").Replace("{1}", NameOf(version)).Replace("{0}", FieldName(field, draft.Kind == ItemKind.Text)) + words;
    }

    /// <summary>Under the header of the item: what the next save will do with a returned version. Also the "History" button.</summary>
    private void UpdateHistoryState()
    {
        foreach (string id in restoredVersions.Keys.Where(id => !pendingItems.ContainsKey(id)).ToArray()) restoredVersions.Remove(id);
        foreach (string id in returnedValues.Keys.Where(id => !pendingItems.ContainsKey(id)).ToArray()) returnedValues.Remove(id);
        ShowOldBlock();
        int count = draft is null || original is null || session is null || historyForgotten ? 0 : session.HistoryCount(draft.Id);
        HistoryButton.IsEnabled = count > 0 || original is not null && Dirty;
        HistoryLabel.Text = " " + (historyNameShown ? T("История · {0}") : "· {0}").Replace("{0}", count.ToString(UiCulture));
        bool returned = draft is not null && restoredVersions.ContainsKey(draft.Id);
        RestoredNote.Visibility = returned ? Visibility.Visible : Visibility.Collapsed;
        RestoredHead.Text = RestoredTail.Text = "";
        if (!returned || session is null) return;
        var version = restoredVersions[draft!.Id];
        bool file = draft.Kind == ItemKind.Text, switches = WillSwitch(draft.Id);
        RestoredHead.Text = T(switches ? file ? "Возвращён текст из {0}." : "Возвращены значения из {0}." : file ? "Текст из {0} изменён." : "Значения из {0} изменены.").Replace("{0}", NameOf(version));
        RestoredTail.Text = T(switches ? file ? "Нажмите «Сохранить»: файл переключится на {0}, новой версии не будет." : "Нажмите «Сохранить»: запись переключится на {0}, новой версии не будет."
            : "Нажмите «Сохранить»: появится новая версия {0}, она пойдёт веткой от {1}.").Replace("{1}", NameOf(version)).Replace("{0}", switches ? NameOf(version) : VersionName(NextVersion(session)));
    }

    /// <summary>A changed field is yellow and has under it what is in the file now. The text of a file is only marked by its frame: the history compares it.</summary>
    private void MarkChangedFields()
    {
        bool entry = draft is { Kind: ItemKind.Login } && original is not null;
        void Mark(System.Windows.Controls.Control[] fields, TextBlock line, bool changed, string was)
        {
            foreach (var field in fields)
                if (changed) { field.BorderBrush = (Brush)FindResource("PendingSaveBorder"); if (field != TextField) field.Background = Paint.WarnFieldBack; }
                else { field.ClearValue(BorderBrushProperty); if (field != TextField) field.ClearValue(BackgroundProperty); }
            line.Visibility = changed && entry ? Visibility.Visible : Visibility.Collapsed;
            line.Text = changed && entry ? T("Сейчас в файле хранилища: {0}").Replace("{0}", was.Length == 0 ? T("пусто") : Shorten(was.ReplaceLineEndings(" "), 300)) : "";
        }
        string fields = entry ? DifferentFields(original!, draft!, folder: false) : "";
        Mark([LoginField], WasLogin, fields.Contains('l'), original?.Login ?? "");
        Mark([PasswordField, VisiblePassword], WasPassword, fields.Contains('p'), original?.Password.Length > 0 ? layout.AlwaysShowPasswords && !passwordHidden ? original.Password : HiddenPassword : "");
        Mark([SiteField], WasSite, fields.Contains('u'), original?.Site ?? "");
        Mark([ExpiryField], WasExpiry, fields.Contains('e'), DateText(original?.Expires));
        Mark([TextField], WasNote, original is not null && draft is not null && Flat(original.Text) != Flat(draft.Text), original?.Text ?? "");
    }

    // ----- The tree -----

    private void FillTree()
    {
        if (historyId is null || draft is null || session is not { } vault) return;
        bool file = draft.Kind == ItemKind.Text, dirty = Dirty, switches = WillSwitch(draft.Id);
        HistoryTitle.Text = T("История: {0}").Replace("{0}", string.IsNullOrWhiteSpace(original?.Title) ? T(draft.DisplayTitle) : original.Title);
        HistoryCount.Text = T("прежних версий: {0} из {1}").Replace("{0}", (versions.Count - 1).ToString(UiCulture)).Replace("{1}", Math.Max(layout.HistoryVersions, versions.Count - 1).ToString(UiCulture));
        var current = versions.Single(version => version.IsCurrent);
        string basis = restoredVersions.TryGetValue(draft.Id, out var returned) ? returned.Key : current.Key;
        var known = versions.Select(version => version.Key).ToHashSet();
        var journal = vault.Journal.Where(entry => entry.Id == historyId && entry.Action != JournalAction.Switched).GroupBy(entry => entry.VersionKey).ToDictionary(group => group.Key, group => group.Last());

        // Newest first; the edit that is not saved yet is on top. Up: the row the line goes to.
        var nodes = new List<TreeNode>();
        if (dirty && !switches) nodes.Add(new(null, basis, false));
        for (int n = versions.Count - 1; n >= 0; n--)
        {
            var version = versions[n];
            bool cut = version.ParentKey.Length > 0 && !known.Contains(version.ParentKey);
            // The parent is deleted: the line goes on to the nearest older version that is left.
            string up = version.ParentKey.Length > 0 && !cut ? version.ParentKey : n > 0 ? versions[n - 1].Key : "";
            nodes.Add(new(version, up, cut));
        }
        var index = nodes.Select((node, row) => (node, row)).Where(x => x.node.Version is not null).ToDictionary(x => x.node.Version!.Key, x => x.row);
        int Parent(int row) => index.TryGetValue(nodes[row].Up, out int up) ? up : -1;
        // Lane 0 is the branch that the next save continues.
        for (int row = dirty && !switches ? 0 : index[switches ? basis : current.Key]; row >= 0 && nodes[row].Lane < 0; row = Parent(row)) { nodes[row].Lane = 0; nodes[row].Hot = true; }
        var taken = new List<List<(int From, int To)>> { new() };
        for (int row = 0; row < nodes.Count; row++)
        {
            if (nodes[row].Lane >= 0) continue;
            int end = row;
            while (end >= 0 && nodes[end].Lane < 0) end = Parent(end);
            int last = end < 0 ? nodes.Count : end, lane = 1;
            while (lane < taken.Count && taken[lane].Any(span => row < span.To && last > span.From)) lane++;
            if (lane == taken.Count) taken.Add([]);
            taken[lane].Add((row, last));
            for (int next = row; next >= 0 && nodes[next].Lane < 0; next = Parent(next)) nodes[next].Lane = lane;
        }
        var lines = nodes.Select(_ => new List<LaneLine>()).ToArray();
        for (int row = 0; row < nodes.Count; row++)
        {
            if (Parent(row) is not (>= 0 and var up)) continue;
            var node = nodes[row];
            bool dashed = node.Cut || node.Version is null;
            lines[row].Add(new(node.Lane, node.Lane, LanePart.Below, node.Hot, dashed));
            for (int between = row + 1; between < up; between++) lines[between].Add(new(node.Lane, node.Lane, LanePart.Through, node.Hot, dashed));
            lines[up].Add(new(node.Lane, nodes[up].Lane, LanePart.Above, node.Hot, dashed));
        }
        double width = VersionLanes.WidthOf(nodes.Max(node => node.Lane) + 1);

        var rows = nodes.Select((node, row) =>
        {
            var labels = new List<(string, bool, bool)>();
            var lanes = new VersionLanes { Lines = lines[row], Lane = node.Lane, Hot = node.Hot, Draft = node.Version is null, Current = node.Version?.IsCurrent == true };
            if (node.Version is not { } version)
                return new TreeRow(null, T("Не сохранено"), T("станет {0}, продолжит {1}").Replace("{0}", VersionName(NextVersion(vault))).Replace("{1}", KeyName(basis)), "", "", labels, lanes, width);
            if (version.IsCurrent) labels.Add((T(dirty ? "в файле" : "сейчас"), false, false));
            if (switches && version.Key == basis) labels.Add((T("станет текущей"), false, true));
            bool fork = !node.Cut && version.ParentKey.Length > 0 && nodes.Skip(row + 1).Any(older => older.Version is not null && older.Up == node.Up);
            if (node.Cut || fork) labels.Add((T(node.Cut ? "от {0}, она удалена" : "от {0}").Replace("{0}", KeyName(version.ParentKey)), true, false));
            var parent = versions.FirstOrDefault(other => other.Key == version.ParentKey);
            string what = version.Number == 0 ? T("версия без номера") : journal.TryGetValue(version.Key, out var entry) ? ActionText(entry)
                : parent?.Item is { } was && version.Item is { } now ? EditedText(DifferentFields(was, now), file, version.Folder ?? "") : version.ParentKey.Length == 0 ? T(file ? "создан файл" : "создана запись") : "";
            return new TreeRow(version, NameOf(version), what, version.Number == 0 ? "" : DayOf(version.SavedAt), what + ", " + When(version.SavedAt), labels, lanes, width);
        }).ToList();
        fillingHistory = true;
        HistoryList.ItemsSource = rows;
        HistoryList.SelectedItem = rows.FirstOrDefault(row => row.Version?.Key == pickedVersion);
        fillingHistory = false;
        ShowVersion();
    }

    private sealed class TreeNode(ItemVersion? version, string up, bool cut)
    {
        public ItemVersion? Version { get; } = version;
        public string Up { get; } = up;
        public bool Cut { get; } = cut;
        public int Lane { get; set; } = -1;
        public bool Hot { get; set; }
    }

    private static Border Pill(string text, Brush back, Brush ink) => new()
    {
        Background = back, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 12, Foreground = ink }
    };

    private DockPanel BuildTreeRow(TreeRow row)
    {
        var panel = new DockPanel { Height = 30, ToolTip = row.Hint.Length > 0 ? row.Hint : null };
        row.Lanes.Width = row.Width;
        // The same drawing element cannot be in two rows when the list builds a row again.
        (VisualTreeHelper.GetParent(row.Lanes) as Panel)?.Children.Remove(row.Lanes);
        DockPanel.SetDock(row.Lanes, Dock.Left);
        panel.Children.Add(row.Lanes);
        var date = new TextBlock { Text = row.Date, FontSize = 12, Foreground = QuietInk, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0) };
        DockPanel.SetDock(date, Dock.Right);
        panel.Children.Add(date);
        foreach (var (text, quiet, yellow) in row.Labels.AsEnumerable().Reverse())
        {
            var pill = Pill(text, yellow ? ToneBacks[1] : quiet ? MovedBack : ToneBacks[0], yellow ? ToneInks[1] : quiet ? QuietInk : ToneInks[0]);
            DockPanel.SetDock(pill, Dock.Right);
            panel.Children.Add(pill);
        }
        var name = new TextBlock { Text = row.Name, FontWeight = FontWeights.SemiBold, Foreground = row.Version is null ? WarningBrush : TextBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
        DockPanel.SetDock(name, Dock.Left);
        panel.Children.Add(name);
        panel.Children.Add(new FitText { VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = row.What, Foreground = QuietInk, TextTrimming = TextTrimming.CharacterEllipsis } });
        return panel;
    }

    // ----- One version -----

    private void ShowVersion()
    {
        HistoryDetail.Children.Clear();
        if (draft is null || original is null || versions.FirstOrDefault(version => version.Key == pickedVersion) is not { } version) return;
        bool file = draft.Kind == ItemKind.Text, dirty = Dirty, plain = version.IsCurrent && !dirty;
        if (version.Item is not { } item)
        {
            Say(HistoryDetail, T("Эту версию восстановить нельзя: хранились только её отличия, а текста, с которым они сравнивались, больше нет. Нынешний текст цел."), WarningBrush);
            return;
        }
        string path = session is { } vault ? CurrentFolders(vault).First(folder => folder.Id == draft.FolderId) is { ParentId: not null } folder ? folder.Name : "" : "";
        string different = DifferentFields(item, draft, folder: false) + (version.Folder is { } then && then != path ? "f" : "");
        bool can = version.IsCurrent ? dirty : different.Any(field => field != 'f');
        var blocked = version.IsCurrent ? null : BlockedNote(draft.Id);
        if (plain) Say(HistoryDetail, T("Это текущая версия."), QuietInk);
        else
        {
            var bar = new DockPanel { LastChildFill = false };
            var restore = new Button { Style = (Style)FindResource("Primary"), Content = T("Восстановить"), Padding = new Thickness(13, 6, 13, 6), Margin = new Thickness(8, 0, 0, 0), IsEnabled = can, VerticalAlignment = VerticalAlignment.Center };
            restore.Click += (_, _) => RestoreVersion(version);
            Block(restore, blocked is not null);
            DockPanel.SetDock(restore, Dock.Right);
            if (!ReadingOpen) bar.Children.Add(restore); // A deleted item is returned first.
            var segments = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (bool compare in new[] { true, false })
            {
                var segment = new Button { Style = (Style)FindResource(compare == compareVersions ? "SegmentActive" : "Segment"), Content = compare ? T("Сравнить с текущей") : T("Что было в {0}").Replace("{0}", NameOf(version)) };
                segment.Click += (_, _) => { compareVersions = compare; ShowVersion(); };
                segments.Children.Add(segment);
            }
            bar.Children.Add(new FitText { Child = new Border { Background = Paint.Track, CornerRadius = new CornerRadius(8), Padding = new Thickness(3), Child = segments } });
            HistoryDetail.Children.Add(bar);
            if (blocked is not null) { blocked.Margin = new Thickness(0, 8, 0, 9); HistoryDetail.Children.Add(blocked); }
            else if (!ReadingOpen || !can) Say(HistoryDetail, !can ? T("Эта версия не отличается от текущей.") : version.IsCurrent ? T("В полях снова будет то, что лежит в файле хранилища. Несохранённая правка исчезнет.")
                : T(file ? "Файл переключится на {0}. Новая версия появится, только если вы что-то измените." : "Запись переключится на {0}. Новая версия появится, только если вы что-то измените.").Replace("{0}", NameOf(version)), QuietInk, 8);
        }
        if (plain || !compareVersions)
        {
            foreach (char field in file ? "tnaf" : "tlpuenaf") ShowFieldOf(version, item, field, file, marked: !plain && different.Contains(field));
            return;
        }
        Legend(version.IsCurrent ? T("в файле хранилища") : T("было в {0}").Replace("{0}", NameOf(version)), T(dirty ? "сейчас в полях" : "сейчас"));
        foreach (char field in different) ShowPair(field, file, item, draft, version.Folder ?? "", path, version.IsCurrent || field == 'f' || ReadingOpen ? null : () => RestoreField(version, field), blocked is not null);
        if (version.Skipped.Count > 0) AttachmentLines(HistoryDetail, [], version.Skipped);
    }

    private static TextBlock Say(StackPanel place, string text, Brush ink, double top = 0)
    {
        var line = new TextBlock { Text = text, Foreground = ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 8) };
        place.Children.Add(line);
        return line;
    }

    private void Legend(string was, string now, string? lead = null)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        if (lead is not null) line.Children.Add(new TextBlock { Text = lead + " ", FontSize = 13, Foreground = QuietInk });
        foreach (var (text, back, edge) in new[] { (was, WasBack, WasPart), (now, NowBack, NowPart) })
        {
            line.Children.Add(new Border { Width = 12, Height = 12, Background = back, BorderBrush = edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = QuietInk, Margin = new Thickness(0, 0, 14, 0) });
        }
        HistoryDetail.Children.Add(line);
    }

    /// <summary>Label, value and the actions of one field, with a line above.</summary>
    private void FieldLine(string label, UIElement value, bool marked, params Button[] actions)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(compact ? 84 : 104) });
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var name = new TextBlock { FontSize = 13, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        name.Inlines.Add(new Run(label));
        if (marked) name.Inlines.Add(new Run(" ●") { Foreground = WarningBrush, FontSize = 9 });
        grid.Children.Add(name);
        ((FrameworkElement)value).VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var action in actions) { action.Margin = new Thickness(12, 0, 0, 0); action.VerticalAlignment = VerticalAlignment.Center; buttons.Children.Add(action); }
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);
        HistoryDetail.Children.Add(new Border { Child = grid, BorderBrush = RowLine, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 7, 0, 7), MinHeight = 36 });
    }

    private Button PasswordToggle(Action again)
    {
        var toggle = LinkButton(showOldPasswords ? "Скрыть" : "Показать", () => { showOldPasswords = !showOldPasswords; again(); });
        AutomationProperties.SetName(toggle, T(showOldPasswords ? "Скрыть" : "Показать") + ": " + T("Пароль"));
        return toggle;
    }

    private Button CopyOld(CopyField field, VaultItem item)
    {
        string name = T(field == CopyField.Login ? "Скопировать логин" : "Скопировать пароль");
        var button = new Button { Style = (Style)FindResource("Mini"), Width = 28, Height = 28, Padding = new Thickness(0), ToolTip = name, Content = new System.Windows.Shapes.Path { Data = (Geometry)FindResource("CopyIcon"), Width = 16, Height = 16, StrokeThickness = 1.5, Stroke = TextBrush } };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => Copy(field, item);
        return button;
    }

    private string DateText(DateOnly? date) => date is { } day ? Expiry.Format(day) : T("Без срока");

    private void ShowFieldOf(ItemVersion version, VaultItem item, char field, bool file, bool marked)
    {
        TextBlock Value(string text) => new() { Text = text.Length == 0 ? T("пусто") : Shorten(text, 5000), Foreground = text.Length == 0 ? QuietInk : TextBrush, TextWrapping = TextWrapping.Wrap };
        string label = FieldName(field, file);
        switch (field)
        {
            case 'n' when file:
                HistoryDetail.Children.Add(new TextBlock { Text = label + (marked ? " ●" : ""), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) });
                HistoryDetail.Children.Add(PaintedText(item.Text));
                break;
            case 't': FieldLine(label, Value(item.Title), marked); break;
            case 'l': FieldLine(label, Value(item.Login), marked, item.Login.Length > 0 ? [CopyOld(CopyField.Login, item)] : []); break;
            case 'p': FieldLine(label, Value(item.Password.Length == 0 || showOldPasswords ? item.Password : HiddenPassword), marked, item.Password.Length > 0 ? [PasswordToggle(ShowVersion), CopyOld(CopyField.Password, item)] : []); break;
            case 'u': FieldLine(label, Value(item.Site), marked); break;
            case 'e': FieldLine(label, Value(DateText(item.Expires)), marked); break;
            case 'n': FieldLine(label, Value(item.Text), marked); break;
            case 'f': FieldLine(label, Value(version.Folder is null ? "" : version.Folder.Length == 0 ? T("Корень хранилища") : version.Folder), marked); break;
            case 'a':
                var files = new StackPanel();
                AttachmentLines(files, item.Attachments, version.Skipped);
                FieldLine(label, files.Children.Count == 0 ? Value("") : files, marked);
                break;
        }
    }

    private void AttachmentLines(StackPanel place, IReadOnlyList<VaultAttachment> kept, IReadOnlyList<SkippedAttachment> skipped, TextQuery query = default)
    {
        void Line(string name, long size, bool lost)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 2, 0, 2) };
            foreach (var part in MarkQuery(name, query).Inlines.ToList()) { part.FontWeight = FontWeights.SemiBold; line.Inlines.Add(part); }
            line.Inlines.Add(new Run(", " + VersionsWindow.FormatSize(size, T, UiCulture)));
            if (lost) line.Inlines.Add(new Run(", " + T("в истории не хранится")) { Foreground = WarningBrush });
            place.Children.Add(line);
        }
        foreach (var file in kept) Line(file.Name, file.Size, false);
        foreach (var file in skipped) Line(file.Name, file.Size, true);
    }

    /// <summary>A former text as the editor shows it, with its headings and dates, only for reading.</summary>
    private Grid PaintedText(string text)
    {
        var box = new TextBox { IsReadOnly = true, UndoLimit = 0, Text = text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Top, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var under = new MarkupLayer();
        var over = new MarkupLayer();
        new TextMarkupView(box, under, over).SetDates(DescribeDate);
        var host = new Grid();
        host.Children.Add(under);
        host.Children.Add(box);
        host.Children.Add(over);
        return host;
    }

    private void ShowPair(char field, bool file, VaultItem was, VaultItem now, string wasFolder, string nowFolder, Action? restore, bool blocked = false)
    {
        string label = FieldName(field, file);
        var actions = new List<Button>();
        if (field == 'p') actions.Add(PasswordToggle(() => { if (vaultHistoryOpen) HistoryRowAgain(); else ShowVersion(); }));
        if (restore is not null) { var back = LinkButton("Вернуть", restore); AutomationProperties.SetName(back, T("Вернуть") + ": " + label); Block(back, blocked); if (blocked) { if (Themes.IsDefault) back.Opacity = 0.45; else ((TextBlock)back.Content).Foreground = Paint.DisabledInk; } actions.Add(back); }
        if (field == 'n' && (file || was.Text.Contains('\n') || now.Text.Contains('\n')))
        {
            HistoryDetail.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 4) });
            HistoryDetail.Children.Add(WholeDiff(was.Text, now.Text));
            if (!file) foreach (var action in actions) { action.Margin = new Thickness(0, 6, 0, 6); HistoryDetail.Children.Add(action); }
            return;
        }
        // The same name on both sides needs a word about why it is there twice.
        string Files(VaultItem item, VaultItem? other = null) => string.Join(", ", item.Attachments.Where(attachment => IsSmall(attachment.Size)).Select(attachment =>
            attachment.Name + (other?.Attachments.Any(former => former.Name == attachment.Name && !former.Content.SameAs(attachment.Content)) == true ? " (" + T("другое содержимое") + ")" : "")));
        string Folder(string path) => path.Length == 0 ? T("Корень хранилища") : path;
        var (old, present) = field switch
        {
            't' => (was.Title, now.Title), 'l' => (was.Login, now.Login), 'u' => (was.Site, now.Site), 'e' => (DateText(was.Expires), DateText(now.Expires)), 'a' => (Files(was), Files(now, was)),
            'f' => (Folder(wasFolder), Folder(nowFolder)), 'n' => (was.Text, now.Text),
            _ => showOldPasswords ? (was.Password, now.Password) : (was.Password.Length == 0 ? "" : HiddenPassword, now.Password.Length == 0 ? "" : HiddenPassword)
        };
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
        Run before = Was(Shorten(old, 2000)), after = Now(Shorten(present, 2000));
        if (field == 'p' && !showOldPasswords) before.TextDecorations = null;
        line.Inlines.AddRange(new Inline[] { before, new Run(Arrow), after });
        FieldLine(label, line, false, [.. actions]);
    }

    /// <summary>The whole text with the changed lines marked; long pieces without changes are folded.</summary>
    private Border WholeDiff(string was, string now)
    {
        var lines = new StackPanel();
        var frame = new Border { BorderBrush = LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = lines, Margin = new Thickness(0, 0, 0, 8) };
        if (was.Length + now.Length > MaxComparedText) { Say(lines, T("Текст слишком длинный, чтобы показать отличия"), QuietInk); return frame; }
        string[] present = now.Length == 0 ? [] : Flat(now).Split('\n');
        var places = TextDiff.Compare(was, now);
        int at = 0, left = LinesAtMost; // Lines that may still be shown.
        void More() => lines.Children.Add(new Border { Background = SkipBack, Padding = new Thickness(10, 1, 8, 1), Child = new TextBlock { Text = "…", FontSize = 12, Foreground = QuietInk } });
        void Same(int from, int to, int run)
        {
            int first = run == 0 ? 0 : 1, last = to == present.Length ? 0 : 1, hidden = to - from - first - last;
            if (hidden < 3 || openedRuns.Contains(run))
            {
                for (int n = from; n < to; n++) { if (left-- <= 0) { More(); return; } lines.Children.Add(SameLine(n + 1, present[n])); }
                return;
            }
            for (int n = from; n < from + first; n++, left--) lines.Children.Add(SameLine(n + 1, present[n]));
            var open = LinkButton("", () => { openedRuns.Add(run); if (vaultHistoryOpen) HistoryRowAgain(); else ShowVersion(); });
            ((TextBlock)open.Content).Text = T("Показать строк без изменений: {0}").Replace("{0}", hidden.ToString(UiCulture));
            lines.Children.Add(new Border { Background = SkipBack, Padding = new Thickness(10, 3, 8, 3), Child = open });
            for (int n = to - last; n < to; n++, left--) lines.Children.Add(SameLine(n + 1, present[n]));
        }
        for (int index = 0; index < places.Count && left > 0; index++)
        {
            var place = places[index];
            // Where the place begins in the new text: at its new lines, or after the lines that stayed before the removed ones.
            int start = place.Now.Count > 0 ? place.Now[0].Number - 1 : place.Was[0].Number - 1 + places.Take(index).Sum(before => before.Now.Count - before.Was.Count);
            if (start > at) Same(at, start, index);
            var parts = place.Was.Zip(place.Now, (a, b) => TextDiff.Inside(a.Text, b.Text)).ToList();
            foreach (bool old in new[] { true, false })
            {
                var side = old ? place.Was : place.Now;
                for (int n = 0; n < side.Count && left-- > 0; n++)
                    lines.Children.Add(TextLine(side[n], old, n < parts.Count && (old ? parts[n].WasLength : parts[n].NowLength) is var length && length < side[n].Text.Length ? (parts[n].Start, length) : null));
            }
            at = start + place.Now.Count;
        }
        if (left <= 0) More(); else if (at < present.Length) Same(at, present.Length, places.Count);
        return frame;
    }

    private static Border SameLine(int number, string text)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Auto), MinWidth = 26 });
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(14) });
        grid.ColumnDefinitions.Add(new());
        grid.Children.Add(new TextBlock { Text = number.ToString(CultureInfo.InvariantCulture), FontSize = 12, Foreground = NumberInk, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 6, 0) });
        var line = new TextBlock { Text = Shorten(text, LineLength), FontSize = 13, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(line, 2);
        grid.Children.Add(line);
        return new Border { Padding = new Thickness(4, 2, 8, 2), Child = grid };
    }

    // ----- The history of the vault -----

    private string VaultQuery => HistorySearch.Text.Trim();
    private void HistorySearchChanged(object sender, TextChangedEventArgs e) { if (!updating && vaultHistoryOpen) FillVaultRows(); }
    private void HistoryRowAgain() { if (HistoryList.SelectedItem is VaultRow row) ShowAction(row); }

    private void FillVaultRows()
    {
        if (!vaultHistoryOpen || session is not { } vault) return;
        var query = new TextQuery(VaultQuery, layout.SearchBothAlphabets);
        var rows = new List<VaultRow>();
        var journal = vault.Journal;
        ItemVersion? Find(string id, string key) => key.Length > 0 && allVersions.TryGetValue(id, out var own) ? own.FirstOrDefault(version => version.Key == key) : null;
        for (int n = 0; n < journal.Count; n++)
        {
            var entry = journal[n];
            rows.Add(new(string.Join('|', "j", entry.Version.ToString(CultureInfo.InvariantCulture), entry.Target, entry.Action, entry.Id), entry.Version, entry.At, entry.Id, entry.Target == JournalTarget.History ? T("История записей и файлов") : entry.Title, ActionText(entry), entry, Find(entry.Id, entry.VersionKey), Find(entry.Id, entry.WasKey), []));
        }
        // Versions from before the journal or from another program: without a number, with their date.
        var written = journal.Where(entry => entry.VersionKey.Length > 0).Select(entry => (entry.Id, entry.VersionKey)).ToHashSet();
        foreach (var (id, own) in allVersions)
            foreach (var version in own.Where(version => !written.Contains((id, version.Key))))
                rows.Add(new("v" + id + version.Key, version.Number, version.SavedAt, id, version.Item?.Title ?? own[^1].Item?.Title ?? "", version.Number == 0 ? T("версия без номера") : WhatChanged(version, own), null, version, null, []) { Partly = version.Number > 0 });
        if (VaultQuery.Length > 0)
            rows = rows.Select(row => row with { Hits = HitsOf(row, query) }).Where(row => row.Hits.Count > 0 || TextMatches.Contains(row.Title, query)).ToList();
        // The order inside one save is that of the journal: the sorting keeps it, so it is the same after opening again.
        rows = rows.OrderByDescending(row => row.At).ThenByDescending(row => row.Number).ToList();
        int all = rows.Count;
        rows = Grouped(rows);
        HistoryTitle.Text = T("История хранилища");
        HistoryCount.Text = VaultQuery.Length == 0 ? "" : T("найдено: {0}").Replace("{0}", all.ToString(UiCulture));
        string[] unsaved = pendingItems.Values.Select(pending => string.IsNullOrWhiteSpace(pending.Item.Title) ? T(pending.Item.DisplayTitle) : pending.Item.Title).ToArray();
        HistoryNotice.Visibility = unsaved.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryNotice.Text = T("Ещё не сохранено: {0}").Replace("{0}", string.Join(", ", unsaved.Take(5)) + (unsaved.Length > 5 ? "…" : ""));
        fillingHistory = true;
        HistoryList.ItemsSource = rows;
        HistoryList.SelectedItem = rows.FirstOrDefault(row => row.Key == pickedVersion) ?? rows.FirstOrDefault();
        fillingHistory = false;
        HistoryRight.ScrollToTop();
        if (HistoryList.SelectedItem is VaultRow picked) ShowAction(picked);
        else { HistoryDetail.Children.Clear(); Say(HistoryDetail, T(VaultQuery.Length > 0 ? "Ничего не найдено" : "Сюда попадёт каждое сохранение: что изменилось и когда."), QuietInk); }
    }

    /// <summary>One save is one group. A long one is folded, but not while a search is on and not when the chosen row is inside.</summary>
    private List<VaultRow> Grouped(List<VaultRow> rows)
    {
        var list = new List<VaultRow>();
        for (int from = 0, to; from < rows.Count; from = to)
        {
            for (to = from + 1; to < rows.Count && rows[from].Number > 0 && rows[to].Number == rows[from].Number && rows[to].At == rows[from].At;) to++;
            var group = rows.GetRange(from, to - from);
            bool partly = group.All(row => row.Partly), folded = group.Count > RowsInVersion && VaultQuery.Length == 0 && !openedVersions.Contains(group[0].Number) && !group.Skip(RowsInVersion - 1).Any(row => row.Key == pickedVersion);
            int shown = folded ? RowsInVersion - 1 : group.Count;
            for (int n = 0; n < shown; n++)
                list.Add(group[n] with { First = n == 0, Line = n == 0 && list.Count > 0, More = folded && n == shown - 1 ? group.Count - shown : 0, Partly = partly && n == shown - 1 });
        }
        return list;
    }

    /// <summary>What a version changed, when the journal does not tell it any more.</summary>
    private string WhatChanged(ItemVersion version, IReadOnlyList<ItemVersion> own)
    {
        bool file = version.Item?.Kind == ItemKind.Text;
        return version.ParentKey.Length == 0 ? T(file ? "создан файл" : "создана запись")
            : own.FirstOrDefault(other => other.Key == version.ParentKey)?.Item is { } was && version.Item is { } now ? EditedText(DifferentFields(was, now), file, version.Folder ?? "") : "";
    }

    private void UnfoldVersion(int number)
    {
        if (!openedVersions.Add(number)) return;
        var scroll = FindScroll(HistoryList);
        double at = scroll?.VerticalOffset ?? 0;
        FillVaultRows();
        HistoryList.UpdateLayout();
        scroll?.ScrollToVerticalOffset(at);
        FocusHistoryRow();
    }

    private void HistoryListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Right) || HistoryList.SelectedItem is not VaultRow { More: > 0 } row) return;
        e.Handled = true;
        UnfoldVersion(row.Number);
    }

    /// <summary>Where the query is in this version. Passwords are never looked at.</summary>
    private List<(string Field, string Line)> HitsOf(VaultRow row, TextQuery query)
    {
        var hits = new List<(string, string)>();
        if (row.Version?.Item is not { } item) return hits;
        bool file = item.Kind == ItemKind.Text;
        foreach (var (field, text) in new[] { ('l', item.Login), ('u', item.Site), ('f', row.Version.Folder ?? ""), ('n', item.Text) })
            if (TextMatches.Contains(text, query)) hits.Add((FieldName(field, file), text.Split('\n').FirstOrDefault(line => TextMatches.Contains(line, query))?.Trim() ?? ""));
        return hits;
    }

    /// <summary>The text with the matches of the search marked; of a long line the piece around the first one.</summary>
    private TextBlock Marked(string text, Brush ink, bool bold = false)
    {
        var block = new TextBlock { Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        var query = new TextQuery(VaultQuery, layout.SearchBothAlphabets);
        var matches = VaultQuery.Length == 0 ? [] : TextMatches.Find(text, query, 20);
        if (matches.Count == 0) { block.Text = Shorten(text, 1000); return block; }
        int at = matches[0].Start > 12 && !bold ? matches[0].Start - 6 : 0;
        if (at > 0) { if (char.IsLowSurrogate(text[at])) at--; block.Inlines.Add(new Run("…")); }
        foreach (var match in matches)
        {
            block.Inlines.Add(new Run(text[at..match.Start]));
            block.Inlines.Add(Marks.Found(text.Substring(match.Start, match.Length)));
            at = match.Start + match.Length;
        }
        block.Inlines.Add(new Run(Shorten(text[at..], 1000)));
        return block;
    }

    private string MoreRows(VaultRow row) => T("Показать ещё {0}").Replace("{0}", row.More.ToString(UiCulture));

    private FrameworkElement BuildVaultRow(VaultRow row)
    {
        var grid = new Grid { Height = 30, Margin = new Thickness(10, 0, 10, 0), ToolTip = row.What + ", " + When(row.At) };
        foreach (var width in new[] { new GridLength(52), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), GridLength.Auto }) grid.ColumnDefinitions.Add(new() { Width = width });
        var hit = row.Hits.Count > 0 ? Marked(row.Hits[0].Line, QuietInk) : new TextBlock { Text = row.What, Foreground = QuietInk, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var title = Marked(row.Title.Length == 0 ? "—" : row.Title, TextBrush, bold: true);
        title.Margin = hit.Margin = new Thickness(0, 0, 10, 0);
        var cells = new FrameworkElement[] { new TextBlock { Text = !row.First ? "" : row.Number > 0 ? VersionName(row.Number) : "—", Foreground = NowInk, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }, title, new FitText { Child = hit, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = DayOf(row.At), Visibility = row.First ? Visibility.Visible : Visibility.Hidden, FontSize = 12, Foreground = QuietInk, VerticalAlignment = VerticalAlignment.Center } };
        for (int n = 0; n < cells.Length; n++) { Grid.SetColumn(cells[n], n); grid.Children.Add(cells[n]); }
        if (row is { Line: false, More: 0, Partly: false }) return grid;
        var whole = new StackPanel();
        if (row.Line) whole.Children.Add(new Border { Height = 1, Background = LineBrush, Margin = new Thickness(2, 3, 2, 3) });
        whole.Children.Add(grid);
        if (row.More > 0)
        {
            var open = LinkButton("", () => UnfoldVersion(row.Number));
            ((TextBlock)open.Content).Text = MoreRows(row);
            open.Margin = new Thickness(62, 2, 10, 6);
            whole.Children.Add(open);
        }
        if (row.Partly) whole.Children.Add(new TextBlock { Text = T("Видны не все правки этой версии"), FontSize = 12, Foreground = WarningBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(62, 1, 10, 6) });
        return whole;
    }

    private void ShowAction(VaultRow row)
    {
        HistoryDetail.Children.Clear();
        var entry = row.Entry;
        bool deleted = entry?.Action == JournalAction.Deleted, item = entry is null || entry.Target is JournalTarget.Entry or JournalTarget.File, exists = item && !deletedItems.ContainsKey(row.Id) && !purgedItems.ContainsKey(row.Id) && allVersions.ContainsKey(row.Id);
        bool inBasket = item && !purgedItems.ContainsKey(row.Id) && IsDeleted(row.Id) && (KeepsDeleted || !deletedItems.ContainsKey(row.Id));
        // The line about the last deletion of something that still lies in the basket leads there.
        if (deleted && inBasket && entry!.Fields == JournalEntry.ToBasket) deleted = false; else if (inBasket && entry?.Action == JournalAction.Deleted) inBasket = false;
        exists |= inBasket;
        var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 10) };
        if (exists && !deleted)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var open = new Button { Content = T("Открыть"), Style = (Style)FindResource("Plain"), Padding = new Thickness(12, 6, 12, 6) };
            open.Click += (_, _) => { CloseHistory(); if (inBasket) ShowInBasket(row.Id); else ShowItem(row.Id); };
            actions.Children.Add(open);
            if (!inBasket && !LookOnly && row.Version is { IsCurrent: false, Item: not null } former)
            {
                var restore = new Button { Content = T("Восстановить"), Style = (Style)FindResource("Primary"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
                restore.Click += (_, _) => { CloseHistory(); ShowItem(row.Id); RestoreVersion(former); };
                if (BlockedNote(row.Id) is { } blocked) { Block(restore, true); HistoryDetail.Children.Add(blocked); }
                actions.Children.Add(restore);
            }
            DockPanel.SetDock(actions, Dock.Right);
            head.Children.Add(actions);
        }
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = row.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock { Text = Join(row.Number > 0 ? VersionName(row.Number) : "", When(row.At), row.What), FontSize = 13, Foreground = QuietInk, TextWrapping = TextWrapping.Wrap });
        head.Children.Add(words);
        HistoryDetail.Children.Add(head);
        if (!item) return;
        if (inBasket && entry?.Fields == JournalEntry.ToBasket) { Say(HistoryDetail, T("Лежит в корзине вместе с историей."), QuietInk); return; }
        if (entry is { Action: JournalAction.Moved, WasKey: JournalEntry.FromBasket } && allVersions.ContainsKey(row.Id)) return;
        if (deleted || !allVersions.ContainsKey(row.Id)) { Say(HistoryDetail, T("Удалено вместе с историей. Прежнее содержимое можно найти в предыдущей копии хранилища, если она ещё лежит в папке."), QuietInk); return; }
        if (row.Version is null && (historyForgotten || session!.Journal.Any(line => line.Target == JournalTarget.History && line.Version > row.Number))) { Say(HistoryDetail, T("Эта версия удалена вместе с остальными прежними версиями."), QuietInk); return; }
        if (row.Version is not { } version) { Say(HistoryDetail, T("Эта версия уже удалена: хранится прежних версий: {0}.").Replace("{0}", layout.HistoryVersions.ToString(UiCulture)), QuietInk); return; }
        if (version.Item is not { } now) { Say(HistoryDetail, T("Эту версию восстановить нельзя: хранились только её отличия, а текста, с которым они сравнивались, больше нет. Нынешний текст цел."), WarningBrush); return; }
        bool file = now.Kind == ItemKind.Text;
        if (entry?.Action == JournalAction.Switched)
        {
            var scheme = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var (label, key, to) in new[] { ("была", entry.WasKey, false), ("стала", entry.VersionKey, true) })
            {
                if (to) scheme.Children.Add(new TextBlock { Text = "→", FontSize = 18, Foreground = QuietInk, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) });
                var box = new StackPanel();
                box.Children.Add(new TextBlock { Text = T(label), FontSize = 12, Foreground = QuietInk, TextAlignment = TextAlignment.Center });
                box.Children.Add(new TextBlock { Text = KeyName(key), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center });
                scheme.Children.Add(new Border { Child = box, Background = to ? ToneBacks[0] : Paint.Surface, BorderBrush = to ? NowInk : LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(13, 4, 13, 4) });
            }
            scheme.Children.Add(new TextBlock { Text = T("Вернули старую версию. Новая не создана."), TextWrapping = TextWrapping.Wrap, MaxWidth = 210, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) });
            HistoryDetail.Children.Add(new Border { Child = scheme, Background = Paint.Field, BorderBrush = LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(13, 9, 13, 9), Margin = new Thickness(0, 0, 0, 10) });
        }
        foreach (var (field, line) in row.Hits)
        {
            var found = new DockPanel();
            var label = new TextBlock { Text = T("Найдено"), FontSize = 13, Foreground = QuietInk, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(label, Dock.Left);
            found.Children.Add(label);
            var name = new TextBlock { Text = field + ": " };
            DockPanel.SetDock(name, Dock.Left);
            found.Children.Add(name);
            found.Children.Add(Marked(line, TextBrush));
            HistoryDetail.Children.Add(new Border { Child = found, Background = Paint.WarnFound, Padding = new Thickness(8, 4, 8, 4) });
        }
        if (row.Was?.Item is { } was)
        {
            Legend(T("убрано"), T("появилось"), T("Что изменилось:"));
            string fields = DifferentFields(was, now, folder: false) + (row.Was.Folder is { } a && version.Folder is { } b && a != b ? "f" : "");
            foreach (char field in fields) ShowPair(field, file, was, now, row.Was.Folder ?? "", version.Folder ?? "", null);
        }
        else foreach (char field in file ? "n" : "lpuena")
            if (field switch { 'l' => now.Login.Length, 'p' => now.Password.Length, 'u' => now.Site.Length, 'n' => now.Text.Length, 'e' => now.Expires is null ? 0 : 1, _ => now.Attachments.Count + version.Skipped.Count } > 0)
                ShowFieldOf(version, now, field, file, marked: false);
    }
}
