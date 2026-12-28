using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EasyPassVault.Core;
using Microsoft.Win32;

namespace EasyPassVault.App;

public partial class MainWindow : Window
{
    private VaultSession? session;
    private VaultItem? draft;
    private VaultItem? original;
    private readonly Dictionary<string, (VaultItem Item, VaultItem? Original)> pendingItems = [];
    private string folderId = "";
    /// <param name="Count">The items in the folder; during a search the present ones found there, empty when there are none.</param>
    /// <param name="IsOpen">A search is on and the open item, or its former version, lies here.</param>
    /// <param name="IsDimmed">A search is on and nothing in the folder has the query now.</param>
    private sealed record FolderHeader(string Name, string Count, double Indent, bool IsOpen = false, bool IsDimmed = false, string Icon = FolderLooks.OrdinaryIcon, string Color = FolderLooks.NoColor) { public override string ToString() => Name; }
    private readonly Dictionary<string, TreeViewItem> folderNodes = [];
    private FolderInfo[] displayedFolders = [];
    private bool updating = true;
    private bool busy;
    private bool allowClose;
    private bool closePending;
    private bool Dirty => draft is not null && draft != original;
    private bool NeedsSaveDecision => PendingCount > 0;

    public MainWindow()
    {
        Themes.DressControls();
        InitializeComponent();
        markupView = new TextMarkupView(TextField, TextUnder, TextOver);
        EditorFields.AddHandler(System.Windows.Input.Keyboard.GotKeyboardFocusEvent,
            new System.Windows.Input.KeyboardFocusChangedEventHandler(TrackGeneratorTarget), handledEventsToo: true);
        InitAttachments();
        InitOtpPicture();
        InitOtpImport();
        InitExpiry();
        InitPending();
        InitFolderLook();
        InitSaving();
        InitHistory();
        InitChanges();
        InitSettings();
        InitVaultSize();
        InitCopy();
        InitFound();
        InitStart();
        InitUpdate();
        InitFormats();
        InitAutoClose();
        RestoreWindowLayout();
        InitFont();
        InitLook();
        SetLanguage(Math.Max(0, Array.FindIndex(Languages, item => item.Culture == layout.Language)));
        updating = false;
        PreviewKeyDown += async (_, e) =>
        {
            if (saving) { e.Handled = e.Key != Key.System; return; } // Nothing covers the window, so the keys are stopped here.
            if (busy || AskOpen || Keyboard.Modifiers != ModifierKeys.Control) return;
            if (UpdateOpen) return;
            if (SettingsOpen) // Only its own keys work, and "Close vault", which asks about the settings first.
            {
                if (e.Key == Key.L) { e.Handled = true; await LockVault(); }
                return;
            }
            if (ImportOpen) // The same: the import asks about the codes that were not saved.
            {
                if (e.Key == Key.V && PasteIntoImport()) e.Handled = true;
                if (e.Key == Key.L) { e.Handled = true; await LockVault(); }
                return;
            }
            if (LookOpen && e.Key != Key.L) return; // Nothing under "Language and appearance" gets the keys.
            if (e.Key == Key.S) { e.Handled = true; await SaveChanges(); }
            if (e.Key == Key.L) { e.Handled = true; await LockVault(); }
            if (e.Key == Key.F && FocusSearch()) e.Handled = true;
            if (e.Key == Key.V && otpOpen && PasteIntoOtp()) e.Handled = true;
        };
        Loaded += (_, _) => FocusWelcomePassword();
    }

    private async Task<bool> Run(string message, Action action)
    {
        if (busy) return false;
        busy = true;
        Workspace.IsEnabled = Welcome.IsEnabled = HeaderActions.IsEnabled = false;
        Status.Text = message;
        ShowBusy(message);
        try { await Task.Run(action); return true; }
        catch (VaultException ex) { ShowError(TranslateError(ex.Message)); return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        { ShowError(TranslateError("Операция не выполнена. Проверьте доступ к файлу, свободное место и доступность носителя. Исходное хранилище не перезаписывалось после ошибки чтения.")); return false; }
        catch (Exception)
        { ShowError(TranslateError("Операция не выполнена из-за внутренней ошибки. Черновик оставлен в редакторе. Подробности, содержащие секреты, не записываются в журнал.")); return false; }
        finally
        {
            busy = false;
            ShowBusy(null);
            Workspace.IsEnabled = Welcome.IsEnabled = HeaderActions.IsEnabled = true;
            LockButton.IsEnabled = session is not null;
            UpdateVaultHeader();
        }
    }

    /// <summary>The spinner over the whole window while work runs off the UI thread; null hides it.</summary>
    private void ShowBusy(string? message)
    {
        BusyOverlay.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        BusyText.Text = message ?? "";
        BusyRotation.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, message is null ? null
            : new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9))
                { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
    }

    private void ShowError(string message)
    { ShowBusy(null); Status.Text = T("Операция не выполнена."); reportError(message); }

    private string? Prompt(string title, string label, bool secret = false, bool confirm = false, string initial = "", string untouched = "", Action<string>? again = null)
    {
        var window = new PromptWindow(this, title, label, T, secret, confirm, initial, PasswordWords, OpenPasswordHelp) { Untouched = untouched };
        openPrompt = again is null ? null : (window, again);
        openSecret = secret ? window : null;
        bool? accepted = showPrompt(window);
        openPrompt = null;
        openSecret = null;
        string? value = accepted == true ? window.Value : null;
        window.Clear(); return value;
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "KeePass (*.kdbx)|*.kdbx", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        string? password = Prompt(T("Открытие хранилища"), T("Введите главный пароль"), secret: true);
        if (password is null) return;
        if (!await OpenVault(dialog.FileName, password)) UpdateWelcome();
    }

    /// <summary>Opens a vault file; on success it becomes the first of the recent files.</summary>
    private async Task<bool> OpenVault(string path, string password)
    {
        VaultSession? opened = null;
        string? newer = null;
        int known = Math.Max(VaultVersions.Parse(path).Number, layout.RecentVaults.FirstOrDefault(item => RecentVaultList.Same(item.Path, Path.GetFullPath(path)))?.Version ?? 0);
        IReadOnlyList<VaultSession> past = [];
        if (!await Run(T("Открываю…"), () =>
        {
            try { opened = VaultSession.Open(path, password); newer = opened.NewerVersionPath; }
            catch (Exception ex) when (opened is null && VaultSession.MayBeDamaged(ex))
            {
                // Does the password open a past file? Then it is right and this file is damaged. Otherwise the usual message.
                past = VaultSession.OpenPast(path, password, known);
                if (past.Count == 0) throw;
            }
        })) return false;
        if (opened is null) { ShowDamaged(new(Path.GetFullPath(path), known, past)); return true; }
        session = opened; EnterWorkspace();
        if (newer is not null)
            MessageBox.Show(this, T("Это не последняя версия хранилища. В папке есть более новая: {0}.")
                .Replace("{0}", Path.GetFileName(newer)), "easy-pass-vault", MessageBoxButton.OK, MessageBoxImage.Warning);
        TellAboutFormat();
        return true;
    }

    private async void CreateClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "KeePass (*.kdbx)|*.kdbx", DefaultExt = ".kdbx", FileName = "Personal.kdbx", OverwritePrompt = false };
        if (dialog.ShowDialog(this) != true) return;
        string path;
        try { path = VaultVersions.FirstPath(dialog.FileName, layout.VersionInFileName); }
        catch (VaultException ex) { ShowError(TranslateError(ex.Message)); return; }
        if (File.Exists(path)) { ShowError(T("Файл уже существует. Выберите другое имя; существующее хранилище не перезаписано.")); return; }
        string? password = Prompt(T("Новое хранилище"), T("Придумайте главный пароль. Восстановить забытый пароль нельзя."), true, true);
        if (password is null) return;
        VaultSession? created = null;
        if (await Run(T("Сохраняю и шифрую…"), () => created = VaultSession.Create(path, password)))
        { session = created; EnterWorkspace(); }
    }

    private void EnterWorkspace()
    {
        folderId = "";
        draft = original = null;
        ForgetFormerSearch();
        ClearOtp();
        CloseDamaged(keep: session);
        CloseHistory();
        Welcome.Visibility = Visibility.Collapsed; Workspace.Visibility = Visibility.Visible; LockButton.IsEnabled = true;
        LockButton.Visibility = Visibility.Visible;
        SaveButton.Visibility = Visibility.Visible;
        ExportMenuItem.Visibility = MenuSeparator.Visibility = GeneratePasswordButton.Visibility = Visibility.Visible;
        ShowFormat();
        welcomePath = null;
        RecentPassword.Clear();
        if (session is not null) RememberRecent(session);
        UpdateVaultHeader();
        StartDayTimer();
        RefreshLists(); ShowDraft(); Status.Text = T("Хранилище открыто");
        ForgetAllUndo();
        WriteOwedCopy();
    }

    private void UpdateVaultHeader()
    {
        string fileName = session is null ? T(damagedVault is null ? "Локальное хранилище" : "Хранилище не открыто") : Path.GetFileName(session.FilePath);
        // The compact header is narrow and the version is in the label; the full path stays in the tooltip.
        if (session is not null && compact && VaultVersions.Parse(session.FilePath) is { Number: > 0 } current)
            fileName = current.BaseName;
        VaultName.Text = fileName;
        VaultName.ToolTip = session?.FilePath;
        latestInFolder = 0;
        try { if (session is not null && (layout.VersionInFileName || session.KnownVersion > 0 || session.DamagedMain is not null)) latestInFolder = VaultVersions.LatestNumber(session.FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        ExportMenuItem.Header = T("Экспорт в текст");
        SaveButton.ToolTip = T("Сохранить и зашифровать") + " (Ctrl+S)";
        LockButton.ToolTip = compact ? T("Закрыть хранилище") + " (Ctrl+L)" : "Ctrl+L";
        UpdateStatusLine();
    }

    // The compact header is narrow: time only for today, date only for earlier days.
    private string ShortTime(DateTime local) => local.ToString(local.Date == DateTime.Today ? "t" : "d", UiCulture);

    /// <summary>The greatest number in the file names of the folder: the next version file continues after it.</summary>
    private int latestInFolder;

    /// <summary>The version the vault gets when the edits are saved.</summary>
    private int NextVersion(VaultSession vault) => VaultVersions.Next(Math.Max(vault.Version, vault.KnownVersion), latestInFolder);

    /// <summary>
    /// Second header line: the last save time, or the number of unsaved edits in amber. Also the version of the vault: a label
    /// after the name, or, in the compact window with unsaved edits, the strip under the header.
    /// </summary>
    private void UpdateStatusLine()
    {
        TrackChangeOrder();
        bool pending = session is not null && NeedsSaveDecision;
        string count = T("Не сохранено правок: {0}").Replace("{0}", PendingCount.ToString(UiCulture)), arrow = ChangesOpen ? " ▴" : " ▾";
        string saved = session?.LastSavedAt is not { } savedAt ? T("Дата сохранения неизвестна")
            : T("Последнее сохранение: {0}").Replace("{0}", savedAt.ToLocalTime().ToString("g", UiCulture));
        string? copy = pending ? null : CopyLabel();
        SaveState.Text = session is null ? "" : pending ? compact ? T("Есть правки") : count
            : compact && session.LastSavedAt is { } last ? T("Сохранено") + " " + ShortTime(last.ToLocalTime().DateTime) : saved;
        // The size of the encrypted file on disk, so a growing vault is noticed early.
        string size = session is null ? "" : " · " + VersionsWindow.FormatSize(session.FileSize, T, UiCulture);
        if (!compact) SaveState.Text += size;
        if (copy is not null && !compact) SaveState.Text = Join(T("Сохранено") + " " + (session!.LastSavedAt is { } at ? at.ToLocalTime().ToString("g", UiCulture) : ""), copy) + size;
        UpdateVaultSpace();
        SaveStateButton.ToolTip = session is null ? null : pending ? count : saved + size;
        bool copyFine = CopyIsWritten || copying;
        SaveState.Foreground = SaveStateArrow.Foreground = (Brush)FindResource(pending || copy is not null && !compact && !copyFine ? "PendingSaveForeground" : "Secondary");
        // With unsaved edits the line is a button that opens their list; the narrow window has a strip of its own for it.
        SaveState.TextDecorations = (pending || copy is not null) && !compact ? TextDecorations.Underline : null;
        SaveState.FontWeight = pending && !compact ? FontWeights.SemiBold : FontWeights.Normal;
        SaveStateArrow.Text = pending && !compact ? arrow : copy is not null && !compact ? CopyBoxOpen ? " ▴" : " ▾" : "";
        SaveStateButton.IsHitTestVisible = SaveStateButton.Focusable = pending || copy is not null;
        System.Windows.Automation.AutomationProperties.SetName(SaveStateButton, pending ? count : SaveState.Text);

        string version = session is null ? "" : NumberOf(session);
        if (pending && version.Length > 0) version += Arrow + VersionName(NextVersion(session!));
        string versionHint = version.Length == 0 ? "" : T(pending ? "Номер версии сейчас и после сохранения" : "Версия хранилища") + ": " + version;
        // The compact window with edits has the version in the strip and leaves the room to the name.
        VersionBadge.Visibility = version.Length > 0 && !(compact && pending) ? Visibility.Visible : Visibility.Collapsed;
        VersionBadge.Content = version;
        VersionBadge.ToolTip = versionHint + "\n" + T("Открыть историю хранилища");
        System.Windows.Automation.AutomationProperties.SetName(VersionBadge, versionHint);
        System.Windows.Automation.AutomationProperties.SetHelpText(VersionBadge, T("Открыть историю хранилища"));
        if (pending)
        {
            VersionBadge.Foreground = (Brush)FindResource("PendingSaveForeground");
            VersionBadge.Background = (Brush)FindResource("PendingSaveBackground");
            VersionBadge.BorderBrush = (Brush)FindResource("PendingSaveBorder");
        }
        else foreach (var property in new[] { ForegroundProperty, BackgroundProperty, BorderBrushProperty }) VersionBadge.ClearValue(property);

        ChangesStrip.Visibility = (pending || copy is not null) && compact ? Visibility.Visible : Visibility.Collapsed;
        foreach (var property in new[] { BackgroundProperty, BorderBrushProperty, ForegroundProperty }) ChangesStrip.ClearValue(property);
        var tone = !pending && copyFine ? (Back: "IntactBackground", Ink: "IntactForeground") : (Back: "PendingSaveBackground", Ink: "PendingSaveForeground");
        ChangesStrip.Background = (Brush)FindResource(tone.Back);
        ChangesStrip.Foreground = (Brush)FindResource(tone.Ink);
        ChangesStrip.BorderBrush = !pending && copyFine ? Paint.GoodLine : (Brush)FindResource("PendingSaveBorder");
        var strip = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        if (copy is not null)
        {
            if (!compact) return;
            string line = Join(SaveState.Text, copy);
            SaveState.Text = T("Сохранено"); // The time is in the strip.
            strip.Inlines.Add(new System.Windows.Documents.Run(line + (CopyBoxOpen ? " ▴" : " ▾")) { FontWeight = FontWeights.SemiBold });
            ChangesStrip.Content = strip;
            System.Windows.Automation.AutomationProperties.SetName(ChangesStrip, line);
            return;
        }
        if (version.Length > 0) strip.Inlines.Add(new System.Windows.Documents.Run(version + "   ") { FontWeight = FontWeights.Bold });
        strip.Inlines.Add(new System.Windows.Documents.Run(count + arrow) { FontWeight = FontWeights.SemiBold });
        ChangesStrip.Content = strip;
        System.Windows.Automation.AutomationProperties.SetName(ChangesStrip, versionHint.Length > 0 ? versionHint + ". " + count : count);
    }

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is null) return;
        string title = T("Экспорт в текст");
        string warning = T("Экспорт включает все сохранённые записи и пароли в открытом виде. Продолжить?");
        if (session.Codes.Count > 0) warning = T("Ключи Authenticator (OTP) в экспорт не попадут, только названия и логины.") + "\n\n" + warning;
        if (MessageBox.Show(this, warning,
            title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes || session is null) return;

        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = "TXT (*.txt)|*.txt",
            DefaultExt = ".txt",
            FileName = Path.GetFileNameWithoutExtension(session.FilePath) + "-export.txt",
            OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != true || session is null) return; // The vault may have been closed meanwhile.
        if (File.Exists(dialog.FileName))
        {
            ShowError(T("Файл уже существует. Выберите другое имя; существующее хранилище не перезаписано."));
            return;
        }
        if (await Run(title, () => session.ExportText(dialog.FileName)))
            Status.Text = T("Экспорт завершён");
    }

    private void RefreshLists()
    {
        if (session is null) return;
        updating = true;
        try
        {
            // Display order only: the vault itself keeps its own order and is not touched by sorting.
            var vaultFolders = VaultSorting.SortFolders(CurrentFolders(session), layout.FolderSort, UiCulture).ToArray();
            vaultFolders[0] = vaultFolders[0] with { Name = T("Корень хранилища") };
            var basket = BasketNow(session);
            if (BasketOpen && !KeepsDeleted && basket.Count == 0) folderId = "";
            RefreshFolderTree(vaultFolders);
            RefreshBasket(session, basket);
            FolderInfo[] pickerFolders = [new("", T("Все папки")), .. vaultFolders];
            if (Features.Codes) pickerFolders = [new(OtpSectionId, OtpName) { ShownIcon = FolderGlyph.CodesIcon }, .. pickerFolders];
            if (BasketArea.Visibility == Visibility.Visible) pickerFolders = [.. pickerFolders, new(BasketId, T("Корзина")) { ShownIcon = FolderGlyph.BasketIcon, ShownColor = "gray" }];
            CompactFolderPicker.ItemsSource = OtpFolderPicker.ItemsSource = pickerFolders;
            CompactFolderPicker.SelectedItem = OtpFolderPicker.SelectedItem = pickerFolders.First(f => f.Id == (otpOpen ? OtpSectionId : folderId));
            RefreshOtp(session);
            ItemFolder.ItemsSource = vaultFolders;
            if (draft is not null) ItemFolder.SelectedItem = vaultFolders.FirstOrDefault(f => f.Id == draft.FolderId);
            var visibleItems = GetVisibleItems(session);
            // A query looks through every folder: the selected one applies only to the plain list.
            bool searching = Searching;
            List<VaultItem> Match(TextQuery wanted) => visibleItems.Where(x => (searching || folderId.Length == 0 || x.FolderId == folderId) &&
                (TextMatches.Contains(x.Title, wanted) || TextMatches.Contains(x.Login, wanted) || TextMatches.Contains(x.Site, wanted) || TextMatches.Contains(x.Text, wanted) || FilesWith(x, wanted).Any())).ToList();
            otherLayoutQuery = null;
            var matches = Match(SearchQuery);
            TextQuery? other = searching && matches.Count == 0 ? OtherLayoutQuery(Search.Text) : null;
            if (other is { } corrected && (Match(corrected) is { Count: > 0 } found ? found : formerCorrected is { } known && known == (Search.Text.Trim(), corrected.Text) ? [] : null) is { } instead)
            {
                otherLayoutQuery = corrected.Text;
                matches = instead;
                other = null;
            }
            if (searching) FindFormer(session, SearchQuery, other); else ForgetFormerSearch();
            if (BasketOpen && !searching) matches = basket.Select(item => item.Item).ToList();
            foundNow = VaultSorting.SortItems(matches, itemSort, UiCulture, TitleOf);
            ShowRows(visibleItems);
            ShowFormat();
            Marks.Dim(AllFoldersButton, searching); // The rows of the tree fade one by one: see FolderHeader.
            UpdateFolderActions();
        }
        finally { updating = false; }
    }

    private VaultItem[] GetVisibleItems(VaultSession vault) =>
        vault.Items.Where(item => !deletedItems.ContainsKey(item.Id) && !purgedItems.ContainsKey(item.Id)).Select(item => pendingItems.TryGetValue(item.Id, out var pending)
            ? pending.Item.WithoutPassword()
            : item).Concat(ReturnedNow(vault)).Concat(pendingItems.Values.Where(pending => pending.Original is null)
                .Select(pending => pending.Item.WithoutPassword())).ToArray();

    private void RefreshFolderCounts(IReadOnlyList<VaultItem> items)
    {
        var counts = items.GroupBy(item => item.FolderId).ToDictionary(group => group.Key, group => group.Count());
        var found = foundItems is null ? null : items.Where(item => foundItems.Contains(item.Id))
            .GroupBy(item => item.FolderId).ToDictionary(group => group.Key, group => group.Count());
        // Only the folder of what is open is yellow: of a present item or of a former version, if it is among the found.
        string open = found is not null && OpenRow is not null && draft is not null ? draft.FolderId : "";
        ExpandFoundFolders((found?.Keys ?? Enumerable.Empty<string>()).Concat(open.Length > 0 ? [open] : []));
        foreach (var (id, node) in folderNodes)
        {
            var folder = (FolderInfo)node.Tag;
            int depth = 0;
            for (var parent = folder.ParentId; parent is not null; parent = ((FolderInfo)folderNodes[parent].Tag).ParentId) depth++;
            int here = (found ?? counts).GetValueOrDefault(id);
            var header = new FolderHeader(folder.DisplayName, here == 0 && found is not null ? "" : here.ToString(UiCulture), depth * 16,
                IsOpen: id == open, IsDimmed: found is not null && here == 0 && id != open, folder.ShownIcon, folder.ShownColor);
            if (!header.Equals(node.Header)) { node.Header = header; AutomationProperties.SetName(node, folder.DisplayName); }
        }
        AllFoldersCount.Text = found is null ? items.Count.ToString(UiCulture) : "";
    }

    private void RefreshFolderTree(FolderInfo[] vaultFolders)
    {
        if (!KeepTree(vaultFolders))
        {
            var expanded = folderNodes.Where(pair => pair.Value.IsExpanded).Select(pair => pair.Key).ToHashSet();
            folderNodes.Clear();
            FolderList.Items.Clear();
            foreach (var folder in vaultFolders)
            {
                var node = new TreeViewItem
                {
                    Tag = folder,
                    IsExpanded = (folder.ParentId is null && displayedFolders.Length == 0) || expanded.Contains(folder.Id)
                };
                if (folder.ParentId is not null)
                    folderNodes[folder.ParentId].Items.Add(node);
                else
                    FolderList.Items.Add(node);
                folderNodes.Add(folder.Id, node);
            }
            displayedFolders = vaultFolders;
        }

        if (!folderNodes.ContainsKey(folderId) && !BasketOpen) folderId = "";
        bool all = folderId.Length == 0 && !otpOpen && !Searching;
        AllFoldersButton.Tag = all ? "Selected" : null;
        AllFoldersName.FontWeight = all ? FontWeights.SemiBold : FontWeights.Normal;
        // A search looks through every folder, so no row is selected meanwhile: only the folders with found items stand
        // out, and a click on any of them, the former selected one too, opens it.
        if (folderId.Length == 0 || BasketOpen || Searching)
        {
            if (FolderList.SelectedItem is TreeViewItem node) node.IsSelected = false;
            return;
        }
        var selected = folderNodes[folderId];
        if (selected.IsSelected) return;
        var folderInfo = (FolderInfo)selected.Tag;
        while (folderInfo.ParentId is { } parentId)
        {
            var parent = folderNodes[parentId];
            parent.IsExpanded = true;
            folderInfo = (FolderInfo)parent.Tag;
        }
        selected.IsSelected = true;
    }

    private void ShowDraft()
    {
        updating = true;
        try
        {
            // Whatever opens another item closes the former version.
            if (oldShown is { } old && old.Item.Id != draft?.Id) DropOld();
            bool deleted = ReadingOpen;
            if (!deleted) HideDeleted();
            ApplyAreas();
            OldScroll.Visibility = oldShown is null && !deleted ? Visibility.Collapsed : Visibility.Visible;
            Editor.Visibility = draft is null || oldShown is not null || deleted ? Visibility.Collapsed : Visibility.Visible;
            EmptyEditor.Visibility = draft is null ? Visibility.Visible : Visibility.Collapsed;
            // Clear controls even when collapsing the editor.
            TitleField.Text = draft?.Title ?? ""; LoginField.Text = draft?.Login ?? "";
            PasswordField.Password = draft?.Password ?? "";
            if (draft?.Id != undoOwner) passwordHidden = false;
            PlacePassword(layout.AlwaysShowPasswords && !passwordHidden && draft is { Kind: ItemKind.Login });
            SiteField.Text = draft?.Site ?? ""; TextField.Text = draft?.Text ?? "";
            ItemFolder.SelectedItem = ItemFolder.ItemsSource?.Cast<FolderInfo>().FirstOrDefault(f => f.Id == draft?.FolderId);
            UpdateSaveState();
            ShowAttachments();
            jsonView = false; UpdateTextView();
            ShowOld();
            CloseExpiry();
            ShowEntryDate();
            if (draft?.Id != undoOwner) { ForgetEditorUndo(); undoOwner = draft?.Id; EditorScroll.ScrollToTop(); }
            if (draft is null) return;
            LoginFields.Visibility = draft.Kind == ItemKind.Login ? Visibility.Visible : Visibility.Collapsed;
            PlaceTextTools();
        }
        finally { updating = false; UpdateSearchMarks(center: false); }
    }

    /// <summary>
    /// A field keeps its former texts for Ctrl+Z, also those that the program put there: another entry, a closed vault, a shown password.
    /// Taking them back would write foreign text into the open item, so they are forgotten whenever the content is not the same item any more.
    /// </summary>
    private static void ForgetUndo(params TextBox[] boxes)
    {
        foreach (var box in boxes.Where(box => box.IsUndoEnabled)) { box.IsUndoEnabled = false; box.IsUndoEnabled = true; }
    }

    /// <summary>The item the fields keep the former texts of.</summary>
    private string? undoOwner;

    private void ForgetEditorUndo() => ForgetUndo(TitleField, LoginField, VisiblePassword, SiteField, ExpiryField, TextField);

    /// <summary>Nothing of a vault stays behind Ctrl+Z in a field when it is closed.</summary>
    private void ForgetAllUndo()
    {
        ForgetEditorUndo();
        JsonView.Query.Clear();
        ForgetUndo(Search, HistorySearch, OtpSearch, OtpAddTitle, OtpAddLogin, OtpDialogTitle, OtpDialogLogin, ExpiryInput, JsonView.Query);
    }

    private void UpdateSaveState()
    {
        SaveButton.IsEnabled = NeedsSaveDecision;
        UpdateStatusLine();
        UpdateHistoryState();
        MarkChangedFields();
        UpdateCopyState();
        UpdateTitleHint();
        ShowExpiry();
        if (draft is null) return;
    }

    private void FieldChanged(object sender, TextChangedEventArgs e) => ReadDraft();
    private void PasswordChanged(object sender, RoutedEventArgs e) => ReadDraft();
    private void ItemFolderChanged(object sender, SelectionChangedEventArgs e) => ReadDraft();
    private void VisiblePasswordChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || VisiblePassword.Visibility != Visibility.Visible) return;
        updating = true; PasswordField.Password = VisiblePassword.Text; updating = false; ReadDraft();
    }
    private void ReadDraft()
    {
        if (updating || busy || draft is null || session is not { } vault) return;
        string previousFolder = draft.FolderId;
        var previousDate = Expiry.Nearest(draft);
        int previousDates = ExpiryMarks.Of(draft).Count;
        bool wasPending = pendingItems.ContainsKey(draft.Id);
        draft = draft with { Title = TitleField.Text, Login = LoginField.Text, Password = PasswordField.Password,
            Site = SiteField.Text, Text = TextField.Text, FolderId = (ItemFolder.SelectedItem as FolderInfo)?.Id ?? draft.FolderId };
        TrackDraft();
        if (draft.FolderId != previousFolder || (original is null && wasPending != pendingItems.ContainsKey(draft.Id)))
            RefreshFolderCounts(GetVisibleItems(vault));
        // The row of the list shows the nearest date and the number of dates in a file.
        if (Expiry.Nearest(draft) != previousDate || ExpiryMarks.Of(draft).Count != previousDates) RefreshLists();
        UpdateSaveState();
        UpdateFolderActions();
        UpdateTextView();
        UpdateSearchMarks(center: false);
    }

    private void TrackDraft()
    {
        if (draft is null || LookOnly) return;
        // The same files that came back from the history are no edit.
        if (original is not null && draft.Attachments.Count > 0 && draft.Attachments != original.Attachments && VaultAttachments.Same(draft.Attachments, original.Attachments)) draft = draft with { Attachments = original.Attachments };
        if (Dirty && (original is not null || draft.HasContent))
            pendingItems[draft.Id] = (draft, original);
        else
            pendingItems.Remove(draft.Id);
    }

    private async Task<bool> MayLeave()
    {
        if (busy || !await LeaveSettings() || !await LeaveOtpImport()) return false;
        if (!NeedsSaveDecision) return true;
        var answer = MessageBox.Show(this, T("Да — сохранить. Нет — отбросить. Отмена — остаться."), T("Сохранить изменения?"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && await SaveChanges());
    }

    private void FolderChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (updating || session is null || e.NewValue is not TreeViewItem { Tag: FolderInfo folder }) return;
        SelectFolder(folder.Id);
    }

    private void AllFoldersClick(object sender, RoutedEventArgs e) => SelectFolder("");

    private void SelectFolder(string id)
    {
        CloseHistory();
        if (id == OtpSectionId) { OpenOtpSection(); return; }
        if (session is null || busy || (id == folderId && !Searching && !otpOpen)) return;
        LeaveOtpSection();
        // Choosing a folder leaves the search: the list shows that folder again.
        if (Searching) { updating = true; Search.Clear(); updating = false; }
        folderId = id;
        draft = original = null;
        RefreshLists(); ShowDraft();
    }
    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        bool active = !string.IsNullOrWhiteSpace(Search.Text);
        ClearSearchButton.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (active)
        {
            Search.Background = (Brush)FindResource("ActiveSearchBackground");
            Search.BorderBrush = (Brush)FindResource("Green");
        }
        else
        {
            Search.ClearValue(BackgroundProperty);
            Search.ClearValue(BorderBrushProperty);
            SearchNoResults.Visibility = SearchLayoutHint.Visibility = Visibility.Collapsed;
        }
        otherLayoutQuery = null; // RefreshLists finds it again for the new text.
        searchHit = 0;
        lastStop = ("", "", 0);
        stopsOld.Clear();
        if (!updating && !busy)
        {
            RefreshLists();
            SettleOld(); // Without a query, or when the open former version has not the new one, the present item comes back.
            ShowOld(); // The marks follow the query.
            ShowFirstFoundFolder();
        }
        UpdateSearchMarks(center: true);
        ApplySearchStrip();
    }
    private void ClearSearchClick(object sender, RoutedEventArgs e)
    {
        if (LeaveSearchStrip()) return;
        Search.Clear();
        Search.Focus();
    }
    private void ItemChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || busy || session is null) return;
        if (ItemList.SelectedItem is OldFind find) { OpenOld(find); return; }
        if (ItemList.SelectedItem is not VaultItem item || item.Id == draft?.Id && oldShown is null) return;
        DropOld();
        LoadDraft(session, item.Id);
        RefreshLists(); ShowDraft();
    }

    private void LoadDraft(VaultSession vault, string itemId)
    {
        if (pendingItems.TryGetValue(itemId, out var pending))
            (draft, original) = pending;
        else
        {
            draft = original = vault.GetItem(itemId);
            oldPasswordShown = false;
            // An item of the basket is shown with the folder it goes back to.
            if (returnedItems.TryGetValue(itemId, out string? back)) draft = original = draft with { FolderId = back };
            else if ((deletedItems.GetValueOrDefault(itemId) ?? vault.Basket.FirstOrDefault(item => item.Item.Id == itemId)?.Item) is { } gone) draft = original = draft with { FolderId = ReturnFolder(vault, gone).Id };
        }
    }
    private void Add(ItemKind kind)
    {
        if (session is null || busy || LookOnly) return;
        CloseHistory();
        LeaveOtpSection();
        original = null;
        string targetFolder = folderId.Length > 0 && !BasketOpen ? folderId : CurrentFolders(session).Skip(1).FirstOrDefault()?.Id ?? CurrentFolders(session)[0].Id;
        draft = new(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), targetFolder, kind, "");
        updating = true; Search.Clear(); updating = false; RefreshLists(); ShowDraft(); TitleField.Focus();
    }
    private void AddLoginClick(object sender, RoutedEventArgs e) => Add(ItemKind.Login);
    private void AddTextClick(object sender, RoutedEventArgs e) => Add(ItemKind.Text);
    private async void SaveClick(object sender, RoutedEventArgs e) => await SaveChanges();
    private void RevertClick(object sender, RoutedEventArgs e)
    {
        if (draft is not null) pendingItems.Remove(draft.Id);
        draft = original;
        bool folderBack = draft is not null && RestoreFolder(draft.FolderId);
        RefreshLists();
        ShowDraft();
        Status.Text = T(folderBack ? "Изменения отменены. Удалённая папка этого элемента тоже вернулась" : "Изменения отменены");
    }
    private void ShowPasswordClick(object sender, RoutedEventArgs e)
    {
        updating = true;
        passwordHidden = VisiblePassword.Visibility == Visibility.Visible;
        PlacePassword(!passwordHidden);
        updating = false;
        ForgetUndo(VisiblePassword); // Otherwise Ctrl+Z gives back the empty field and the password is gone.
        MarkChangedFields();
    }

    /// <summary>"Hide" was pressed: it counts until another entry is opened, also when passwords are always shown.</summary>
    private bool passwordHidden;

    private void PlacePassword(bool show)
    {
        if (!show) VisiblePassword.Clear(); else if (VisiblePassword.Text != PasswordField.Password) VisiblePassword.Text = PasswordField.Password;
        VisiblePassword.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PasswordField.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ShowPassword.Content = show ? T("Скрыть") : T("Показать");
    }

    private void DeleteItemClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is null || draft is null) return;
        // What can be returned is deleted at once. The question stays for what cannot: an item that was never saved, or no basket.
        if (KeepsDeleted && original is not null || askYesNo(T("Удалить выбранный элемент?"), T("Удалить элемент"))) DeleteOpenItem();
    }
    private void AddFolderClick(object sender, RoutedEventArgs e)
    {
        AskNewFolder("");
    }
    private void AskNewFolder(string typed)
    {
        if (session is null || busy) return;
        if (Prompt(T("Новая папка"), T("Название папки"), initial: typed, again: AskNewFolder) is { } name) AddFolder(name, folderId.Length == 0 || BasketOpen ? displayedFolders[0].Id : folderId);
    }
    private void RenameFolderClick(object sender, RoutedEventArgs e)
    {
        // The root is always shown as "Vault root": renaming it would change nothing on screen.
        if (session is null || folderId.Length == 0 || BasketOpen || folderId == displayedFolders[0].Id || busy) return;
        AskFolderRename(displayedFolders.First(f => f.Id == folderId).DisplayName);
    }
    private void AskFolderRename(string typed)
    {
        if (session is null || busy || displayedFolders.FirstOrDefault(f => f.Id == folderId) is not { } folder) return;
        if (Prompt(T("Переименовать"), T("Новое название"), initial: typed, untouched: folder.DisplayName, again: AskFolderRename) is { } name) RenameFolder(folderId, name);
    }
    /// <summary>Why the selected folder cannot be deleted right now, or null when it can.</summary>
    private string? FolderDeleteBlocker() =>
        session is null || folderId.Length == 0 || BasketOpen ? "Выберите папку в дереве."
        : folderId == displayedFolders[0].Id ? "Корневую папку удалить нельзя."
        // Empty as it will be after saving: moved and deleted items do not count any more, new ones do.
        : LookOnly ? "Хранилище открыто для просмотра"
        : displayedFolders.Any(folder => folder.ParentId == folderId) || GetVisibleItems(session).Any(item => item.FolderId == folderId)
            ? "В папке есть элементы или подпапки. Поиск и фильтры могут скрывать элементы."
        : null;

    /// <summary>Keeps the folder menu in step with the selected folder: what can be renamed and deleted.</summary>
    private void UpdateFolderActions()
    {
        string? reason = FolderDeleteBlocker();
        FolderMenuDelete.IsEnabled = reason is null;
        FolderMenuDelete.ToolTip = reason is null ? null : T(reason);
        FolderMenuAdd.IsEnabled = !LookOnly && session is not null && folderId.Length > 0 && !BasketOpen;
        UpdateFolderLook();
        FolderMenuRename.IsEnabled = !LookOnly && session is not null && folderId.Length > 0 && !BasketOpen && folderId != displayedFolders[0].Id;
    }

    private void OpenFolderMenu(UIElement target, PlacementMode placement)
    {
        if (busy || session is null || folderId.Length == 0) return;
        UpdateFolderActions();
        FolderMenu.PlacementTarget = target;
        FolderMenu.Placement = placement;
        MarkFolderMenu(target);
        FolderMenu.IsOpen = true;
    }

    /// <summary>Right click (or the menu key) on a folder: select it first, then show its menu.</summary>
    private void FolderMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true; // The menu is opened below, never by WPF itself: empty space of the tree has no menu.
        bool keyboard = e.CursorLeft < 0 && e.CursorTop < 0;
        TreeViewItem? node = FolderList.SelectedItem as TreeViewItem;
        if (!keyboard)
        {
            var source = e.OriginalSource as DependencyObject;
            while (source is not null and not TreeViewItem)
                source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
            node = source as TreeViewItem;
        }
        if (busy || node?.Tag is not FolderInfo folder) return;
        if (!node.IsSelected) node.IsSelected = true;
        if (folderId != folder.Id) return;
        if (keyboard) OpenFolderMenu(node, PlacementMode.Bottom); else OpenFolderMenu(FolderList, PlacementMode.MousePoint);
    }

    private void FolderMoreClick(object sender, RoutedEventArgs e) => OpenFolderMenu((UIElement)sender, PlacementMode.Right);

    private void FolderTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (busy || session is null || folderId.Length == 0 || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.F2) { e.Handled = true; RenameFolderClick(sender, e); }
        else if (e.Key == Key.Delete) { e.Handled = true; DeleteFolderClick(sender, e); }
    }

    private void DeleteFolderClick(object sender, RoutedEventArgs e)
    {
        if (session is null || busy) return;
        // The same checks for the menu item and for the Delete key; the key explains why nothing happened.
        if (FolderDeleteBlocker() is { } reason) { Status.Text = T(reason); return; }
        if (askYesNo(T("Удалить пустую папку?"), T("Удалить папку"))) DeleteFolder(folderId);
    }
    private async Task<bool> LockVault()
    {
        if (session is null) return true;
        if (!await MayLeave()) return false;
        closedAfterMinutes = 0;
        LeaveVault();
        return true;
    }

    /// <summary>Nothing of the vault stays on the screen, in the fields and in the lists. A hidden one is only put aside, with its edits.</summary>
    private void LeaveVault(bool hide = false)
    {
        if (session is null) return;
        foreach (var menu in new[] { MainMenu, FolderMenu, TextMenu, OtpMenu }) menu.IsOpen = false;
        MarkupHelp.IsOpen = false;
        LeaveUpdateOverVault();
        CloseLook();
        ClearBasket();
        CloseVaultSize();
        CloseOtpImport();
        CloseExpiry();
        CloseHistory();
        dayTimer?.Stop();
        ClearOtp();
        CloseAttachmentWindows();
        if (!hide) session.Dispose();
        session = null; draft = original = null;
        DropOld();
        ForgetFormerSearch();
        foundNow = []; foundOld = [];
        CloseChanges();
        ClearPending();
        ClearSaving();
        ClearCopy();
        updating = true;
        FolderList.Items.Clear();
        folderNodes.Clear();
        foundItems = null; expandedBySearch.Clear();
        displayedFolders = [];
        ItemList.ItemsSource = ItemFolder.ItemsSource = CompactFolderPicker.ItemsSource = OtpFolderPicker.ItemsSource = null;
        Search.Clear();
        updating = false;
        ShowDraft(); ForgetAllUndo(); Workspace.Visibility = Visibility.Collapsed; Welcome.Visibility = Visibility.Visible;
        ShowFormat();
        VaultName.Text = T("Локальное хранилище"); VaultName.ToolTip = null; LockButton.IsEnabled = false;
        LockButton.Visibility = Visibility.Collapsed;
        SaveButton.Visibility = Visibility.Collapsed;
        ExportMenuItem.Visibility = VersionsMenuItem.Visibility = MenuSeparator.Visibility =
            GeneratePasswordButton.Visibility = Visibility.Collapsed;
        UpdateVaultHeader();
        UpdateWelcome();
        FocusWelcomePassword();
        Status.Text = T("Хранилище закрыто");
    }
    private async void LockClick(object sender, RoutedEventArgs e) => await LockVault();
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (allowClose) { RememberWindowLayout(); return; }
        if (busy)
        {
            e.Cancel = true;
            Status.Text = T("Дождитесь завершения операции.");
            return;
        }
        if (!closePending && !NeedsSaveDecision && !SettingsWait && !ImportWaits && hiddenVault is null && !copying) { RememberWindowLayout(); return; }

        e.Cancel = true;
        if (closePending) return;
        closePending = true;
        try
        {
            // Let WPF finish the canceled close before showing a dialog or calling Close again.
            await System.Windows.Threading.Dispatcher.Yield();
            if (!MayDropHidden() || !await MayLeave()) return;
            await FinishCopy();
            allowClose = true;
            Close();
        }
        finally { closePending = false; }
    }

    protected override void OnClosed(EventArgs e)
    {
        EndAutoClose();
        dayTimer?.Stop();
        ClearOtp();
        importCleanup.Wait(TimeSpan.FromSeconds(3)); // The libraries for the camera are deleted before the program ends.
        session?.Dispose();
        session = null;
        draft = original = null;
        CloseChanges();
        ClearPending();
        ClearSaving();
        copyCancel?.Cancel();
        updateCancel?.Cancel();
        ClearCopy();
        CloseDamaged();
        SaveWindowLayout();
        base.OnClosed(e);
    }
}
