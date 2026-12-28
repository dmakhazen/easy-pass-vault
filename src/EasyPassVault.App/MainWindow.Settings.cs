using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// "Settings" (window-settings-final.html): all choices in one place, also before a vault is opened. Nothing changes until
// "Apply". What makes the vault less safe is asked once more, with what is now and what will be. Deleting the former versions
// is not a setting: it is an edit of the vault that waits for "Save".
public partial class MainWindow
{
    private enum HistoryLimit { None = 0, All = -1 }

    /// <summary>The chosen values. The numbers behind a switched off setting stay as they were.</summary>
    private sealed record Choices(bool History, int Versions, int Attachments, bool Alphabets, bool Keyboard, bool Former, bool FormerEnter, SaveView Save, bool NameVersion,
        bool Copies, int CopyCount, bool Disk, string? Folder, bool Passwords, bool Updates, int AutoClose, int Basket)
    {
        /// <summary>Previous copies are made only with the version in the name. Without it the choice about them stays as it was and waits.</summary>
        public bool Keeps => NameVersion && Copies;

        /// <summary>A number under a setting that is off cannot be changed.</summary>
        public Choices Against(Choices now) => this with
        {
            Versions = History ? Versions : now.Versions, Attachments = History ? Attachments : now.Attachments,
            Copies = NameVersion ? Copies : now.Copies, CopyCount = Keeps ? CopyCount : now.CopyCount, Folder = Disk ? Folder : now.Folder,
            FormerEnter = Former ? FormerEnter : now.FormerEnter
        };
    }

    private const int NarrowSettings = 600;
    private Choices? settingsDraft;
    private bool settingsNarrow;
    private bool settingsLocked; // While the rows are built: those of a feature the open vault does not have.
    private static readonly Brush LockedInk = Paint.LockedInk;
    private IInputElement? settingsFocusBefore;
    private TaskCompletionSource<bool>? settingsLeaving; // Somebody waits for the window to be closed: true when it was.
    private Func<string?> chooseCopyFolder = null!; // A field, so the tests can choose a folder without a window on the screen.

    private bool SettingsOpen => SettingsOverlay.Visibility == Visibility.Visible;
    private Choices SettingsNow => new(layout.KeepHistory, layout.HistoryVersions, layout.HistoryAttachmentMegabytes, layout.SearchBothAlphabets, layout.SearchOtherLayout, layout.SearchFormerVersions, layout.EnterOpensFormerVersions, layout.SaveView,
        layout.VersionInFileName, layout.KeepPastFiles, layout.PastFiles, layout.KeepCopy, layout.CopyFolder, layout.AlwaysShowPasswords, layout.CheckUpdates, layout.AutoCloseMinutes, BasketDays);
    private Choices SettingsNew => settingsDraft!.Against(SettingsNow);
    private bool SettingsChanged => SettingsOpen && SettingsNew != SettingsNow;
    private bool SettingsWait => SettingsChanged || SettingsOpen && SettingsDialogLayer.Visibility == Visibility.Visible;
    private bool SettingsReady => SettingsNew is not { Disk: true, Folder: null };

    private void InitSettings()
    {
        chooseCopyFolder = () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Папка для копии") };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
    }

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        if (busy || SettingsOpen) return;
        CloseChanges(); CloseExpiry(); ShowCopyBox(false); CloseLook();
        settingsFocusBefore = Keyboard.FocusedElement;
        settingsDraft = SettingsNow;
        SettingsOverlay.Visibility = Visibility.Visible;
        SettingsScroll.ScrollToTop();
        PlaceSettings();
        BuildSettings();
        SettingsClose.Focus();
    }

    private void CloseSettings()
    {
        if (!SettingsOpen) return;
        CloseSettingsDialog();
        SettingsOverlay.Visibility = Visibility.Collapsed;
        SettingsRows.Children.Clear();
        settingsDraft = null;
        (settingsFocusBefore ?? MenuButton).Focus();
        settingsFocusBefore = null;
        LeaveWith(true);
    }

    private void LeaveWith(bool left)
    {
        var waiting = settingsLeaving;
        settingsLeaving = null;
        waiting?.TrySetResult(left);
    }

    /// <summary>Closes the window, with the question when something was changed and not applied. False: it stays open.</summary>
    private Task<bool> LeaveSettings()
    {
        if (!SettingsOpen) return Task.FromResult(true);
        CloseVaultSize();
        LeaveWith(false);
        if (!SettingsChanged) { CloseSettings(); return Task.FromResult(true); }
        var waiting = settingsLeaving = new TaskCompletionSource<bool>();
        var apply = DialogButton("Применить", "Primary", () => ApplySettings(close: true));
        apply.IsEnabled = SettingsReady;
        ShowSettingsDialog(T("Применить изменения?"), [], [DialogButton("Вернуться", "Plain", BackToSettings), DialogButton("Не применять", "Plain", CloseSettings), apply],
            focus: SettingsReady ? 2 : 0);
        return waiting.Task;
    }

    private void SettingsCloseClick(object sender, RoutedEventArgs e) => _ = LeaveSettings();
    private void SettingsCancelClick(object sender, RoutedEventArgs e) => CloseSettings();
    private void SettingsApplyClick(object sender, RoutedEventArgs e) => ApplySettings(close: false);

    private void SettingsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || SettingsRows.IsKeyboardFocusWithin && Keyboard.FocusedElement is ComboBoxItem or ComboBox { IsDropDownOpen: true }) return;
        e.Handled = true;
        if (SettingsDialogLayer.Visibility == Visibility.Visible) BackToSettings(); else _ = LeaveSettings();
    }

    private void PlaceSettings()
    {
        if (!SettingsOpen) return;
        double width = Root.ActualWidth;
        SettingsBox.Margin = width < NarrowSettings + 40 ? new Thickness(8) : new Thickness(24, 20, 24, 20);
        bool narrow = width - SettingsBox.Margin.Left - SettingsBox.Margin.Right < NarrowSettings;
        if (narrow == settingsNarrow) return;
        settingsNarrow = narrow;
        BuildSettings();
    }

    /// <summary>After a change of the language, of the vault or of the window.</summary>
    private void RefreshSettings() { if (SettingsOpen) BuildSettings(); }

    private void Choose(Func<Choices, Choices> change)
    {
        if (settingsDraft is null) return;
        settingsDraft = change(settingsDraft);
        BuildSettings();
    }

    // ----- The rows -----

    private void BuildSettings()
    {
        if (settingsDraft is null) return;
        // The rows are built again after every click; the focus goes back to the same control.
        string? focused = SettingsRows.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as FrameworkElement)?.Tag as string : null;
        SettingsRows.Children.Clear();
        var (now, set) = (SettingsNow, SettingsNew);
        bool FormerLeft() => session is { Features.History: true, IsViewOnly: false } && !historyForgotten && session.FormerVersions > 0;

        var history = Section("История", HelpButton());
        settingsLocked = !Features.History;
        Row(history, "Хранить историю записей", set.History ? "Сменили пароль — старый останется в истории записи" : "Старые пароли и тексты не сохраняются", null,
            Switch("history", "Хранить историю записей", set.History, () => Choose(d => d with { History = !d.History })), set.History != now.History);
        if (!set.History && FormerLeft())
        {
            var delete = new Button { Tag = "forget", Content = T("Удалить@@история"), Style = (Style)FindResource("Danger"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0), FontSize = 13 };
            delete.Click += (_, _) => AskToForget();
            Row(history, Plural(session!.FormerVersions, "Накоплено: {0} прежняя версия", "Накоплено: {0} прежние версии", "Накоплено: {0} прежних версий"), "старые пароли остаются в файле хранилища", null, delete, changed: false, bold: true);
        }
        Row(history, "Сколько версий хранить", T("{0} версий каждой записи и каждого файла").Replace("{0}", set.Versions.ToString(UiCulture)), null,
            Segments("versions", "Сколько версий хранить", WindowLayout.HistoryVersionChoices, set.Versions, count => count.ToString(UiCulture), count => Choose(d => d with { Versions = count }), set.History),
            now.History && set.Versions != now.Versions, off: !set.History);
        Row(history, "Хранить историю вложений", set.Attachments == 0 ? "Заменили или удалили файл в записи — старый не останется" : "Заменили или удалили файл в записи — старый останется в истории", AttachmentPicture(set.Attachments),
            Segments("attachments", "Хранить историю вложений", WindowLayout.HistoryAttachmentChoices, set.Attachments, AttachmentName, size => Choose(d => d with { Attachments = size }), set.History), set.Attachments != now.Attachments, off: !set.History);

        Row(history, "Хранить удалённое в корзине", set.Basket > 0 ? T("Записи и файлы можно вернуть в течение {0} дней").Replace("{0}", set.Basket.ToString(UiCulture)) : "После «Сохранить» вернуть записи и файлы нельзя", null,
            Segments("basket", "Хранить удалённое в корзине", WindowLayout.BasketChoices, set.Basket, days => days == 0 ? T("Нет") : T("{0} дней").Replace("{0}", days.ToString(UiCulture)), days => Choose(d => d with { Basket = days })), set.Basket != now.Basket);

        settingsLocked = false;
        var search = Section("Поиск");
        Row(search, "Использовать транслитерацию в поиске", null, AlphabetsPicture(set.Alphabets),
            Switch("alphabets", "Использовать транслитерацию в поиске", set.Alphabets, () => Choose(d => d with { Alphabets = !d.Alphabets })), set.Alphabets != now.Alphabets);
        Row(search, "Исправлять раскладку в поиске", "Забыли переключить язык клавиатуры — запись всё равно найдётся", KeyboardPicture(set.Keyboard),
            Switch("keyboard", "Исправлять раскладку в поиске", set.Keyboard, () => Choose(d => d with { Keyboard = !d.Keyboard })), set.Keyboard != now.Keyboard);

        Row(search, "Искать в старых версиях", "Сменили логин или название — запись найдётся и по старому", FormerPicture(set.Former),
            Switch("former", "Искать в старых версиях", set.Former, () => Choose(d => d with { Former = !d.Former })), set.Former != now.Former);
        Row(search, "Листать старые версии по Enter", "После нынешних записей Enter откроет и старые версии", null,
            Switch("former-enter", "Листать старые версии по Enter", set.FormerEnter, () => Choose(d => d with { FormerEnter = !d.FormerEnter }), set.Former), set.FormerEnter != now.FormerEnter, off: !set.Former);

        var saving = Section("Сохранение");
        Row(saving, "Ход сохранения", "Визуализация при сохранении файла", SavingPicture(set.Save),
            Segments("save", "Ход сохранения", [SaveView.Button, SaveView.Steps], set.Save, view => T(view == SaveView.Button ? "На кнопке" : "В окошке"), view => Choose(d => d with { Save = view })), set.Save != now.Save);
        settingsLocked = !Features.Versions;
        Row(saving, "Версия в имени файла", "Автоматически добавлять номер версии хранилища в имя файла", NamePicture(set.NameVersion),
            Switch("name", "Версия в имени файла", set.NameVersion, () => Choose(d => d with { NameVersion = !d.NameVersion })), set.NameVersion != now.NameVersion);
        Row(saving, "Предыдущие копии хранилища", !set.NameVersion ? "Копии создаются, только когда включена настройка «Версия в имени файла»" : set.Copies ? "Сохранять несколько последних файлов хранилища. Если компьютер выключится во время сохранения или файл испортится, данные останутся в предыдущей копии"
            : "Новые копии не создаются. Если файл испортится, свежей копии не будет", FilesPicture(set.NameVersion, set.Keeps ? set.CopyCount : 0),
            Switch("copies", "Предыдущие копии хранилища", set.Keeps, () => Choose(d => d with { Copies = !d.Copies }), set.NameVersion), set.Copies != now.Copies, waits: !set.NameVersion);
        Row(saving, "Сколько последних копий хранилища держать в виде файлов", null, CountPicture(set.CopyCount),
            Segments("count", "Сколько последних копий хранилища держать в виде файлов", WindowLayout.PastFileChoices, set.CopyCount, count => count.ToString(UiCulture), count => Choose(d => d with { CopyCount = count }), set.Keeps),
            now.Copies && set.CopyCount != now.CopyCount, off: !set.Keeps);

        settingsLocked = false;
        var copy = Section("Копия");
        Row(copy, "Копия на другой носитель", "После каждого сохранения записывать хранилище ещё и на другой диск, флешку или в сетевую папку. Если диск сломается, данные останутся в копии", DiskPicture(set),
            Switch("disk", "Копия на другой носитель", set.Disk, () => Choose(d => d with { Disk = !d.Disk })), set.Disk != now.Disk);
        if (set.Disk) FolderRow(copy, now, set);

        VaultSizeRow();

        var safety = Section("Безопасность");
        Row(safety, "Показывать пароли", set.Passwords ? "Пароль виден сразу, когда вы открываете запись" : "Пароль скрыт точками, пока вы не нажмёте «Показать»", null,
            Segments("passwords", "Показывать пароли", [true, false], set.Passwords, always => T(always ? "Всегда" : "По кнопке"), always => Choose(d => d with { Passwords = always })), set.Passwords != now.Passwords);
        AutoCloseRow(safety, now, set);

        var updates = Section("Обновления");
        Row(updates, "Проверять обновления при запуске", set.Updates ? null : "Проверить можно в меню: нажмите на версию программы", null,
            Switch("updates", "Проверять обновления при запуске", set.Updates, () => Choose(d => d with { Updates = !d.Updates })), set.Updates != now.Updates);

        SettingsApply.IsEnabled = SettingsChanged && SettingsReady;
        if (focused is not null) FindTagged(SettingsRows, focused)?.Focus();
    }

    private static FrameworkElement? FindTagged(DependencyObject parent, string tag)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is FrameworkElement { Focusable: true, IsEnabled: true } element && element.Tag as string == tag) return element;
            if (FindTagged(child, tag) is { } found) return found;
        }
        return null;
    }

    private StackPanel Section(string name, UIElement? help = null)
    {
        var rows = new StackPanel();
        var title = help ?? new TextBlock { Text = T(name), FontWeight = FontWeights.SemiBold, Foreground = NowInk, TextWrapping = TextWrapping.Wrap };
        ((FrameworkElement)title).Margin = settingsNarrow ? new Thickness(11, 7, 8, 1) : new Thickness(0, 9, 8, 0);
        var grid = new Grid();
        if (settingsNarrow) { grid.RowDefinitions.Add(new() { Height = GridLength.Auto }); grid.RowDefinitions.Add(new()); Grid.SetRow(rows, 1); }
        else { grid.ColumnDefinitions.Add(new() { Width = new GridLength(108) }); grid.ColumnDefinitions.Add(new()); Grid.SetColumn(rows, 1); }
        grid.Children.Add(title);
        grid.Children.Add(rows);
        SettingsRows.Children.Add(new Border { Child = grid, BorderBrush = LineBrush, BorderThickness = new Thickness(0, SettingsRows.Children.Count == 0 ? 0 : 1, 0, 0), Padding = settingsNarrow ? new Thickness(8, 3, 0, 5) : new Thickness(16, 3, 2, 3) }); // Beside them is the place of the scroll bar.
        return rows;
    }

    /// <summary>"History" on the left opens the explanation.</summary>
    private Button HelpButton()
    {
        var text = new StackPanel { Orientation = Orientation.Horizontal };
        text.Children.Add(new TextBlock { Text = T("История"), FontWeight = FontWeights.SemiBold, Foreground = NowInk, TextDecorations = TextDecorations.Underline });
        text.Children.Add(new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(9), BorderBrush = Paint.HelpRing, BorderThickness = new Thickness(1), Background = Paint.ControlPlain, Margin = new Thickness(5, 1, 0, 0),
            Child = new TextBlock { Text = "?", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = NowInk, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        var button = new Button { Tag = "help", Style = (Style)FindResource("TextButton"), Content = text, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ToolTip = T("История записей и файлов") };
        AutomationProperties.SetName(button, T("История записей и файлов"));
        button.Click += (_, _) => ShowHistoryHelp();
        return button;
    }

    /// <summary>One setting. A changed one has a coloured line on the left; one that depends on a setting that is off is pale. One that
    /// <paramref name="waits"/> for another is gray too, but its words say why, so they and the picture can be read.</summary>
    private void Row(StackPanel section, string name, string? hint, UIElement? picture, FrameworkElement control, bool changed, bool off = false, bool bold = false, bool waits = false)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // The format of the open vault does not have it: gray, without the picture, and the value stays what it is.
        var title = new TextBlock { Text = T(name), TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        words.Children.Add(title);
        if (hint is not null) words.Children.Add(new TextBlock { Text = T(hint), FontSize = 12.5, Foreground = settingsLocked ? LockedInk : QuietInk, TextWrapping = TextWrapping.Wrap });
        if (settingsLocked) { title.Foreground = LockedInk; control.IsEnabled = false; control.Opacity = Themes.IsDefault ? 0.45 : 1; AddRow(section, words, control, changed: false); return; }
        if (waits) { title.Foreground = LockedInk; if (Themes.IsDefault) control.Opacity = 0.45; }
        if (picture is not null) words.Children.Add(picture);
        AddRow(section, words, control, changed, off);
    }

    private void AddRow(StackPanel section, StackPanel words, FrameworkElement control, bool changed, bool off = false)
    {
        var grid = new Grid { MinHeight = 34 };
        control.VerticalAlignment = VerticalAlignment.Center;
        // In a narrow window a choice of several goes under its words; a switch and a button stay on the right.
        if (settingsNarrow && control is not (ButtonBase or ComboBox))
        {
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto }); grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            control.Margin = new Thickness(0, 5, 0, 3); control.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetRow(control, 1);
        }
        else
        {
            grid.ColumnDefinitions.Add(new()); grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            words.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(control, 1);
        }
        grid.Children.Add(words);
        grid.Children.Add(control);
        Marks.Off(grid, off, 0.5);
        section.Children.Add(new Border { BorderBrush = Paint.LineSoft, BorderThickness = new Thickness(0, section.Children.Count == 0 ? 0 : 1, 0, 0),
            Child = new Border { Child = grid, Tag = changed ? "changed" : null, BorderBrush = changed ? Paint.ChangedLine : Brushes.Transparent, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(8, 4, 0, 5) } });
    }

    private ToggleButton Switch(string tag, string name, bool on, Action click, bool enabled = true)
    {
        var button = new ToggleButton { Tag = tag, Style = (Style)FindResource("Switch"), IsChecked = on, IsEnabled = enabled };
        AutomationProperties.SetName(button, T(name));
        button.Click += (_, _) => click();
        return button;
    }

    private Border Segments<T1>(string tag, string name, IReadOnlyList<T1> values, T1 chosen, Func<T1, string> text, Action<T1> pick, bool enabled = true)
    {
        var parts = new WrapPanel();
        for (int n = 0; n < values.Count; n++)
        {
            var value = values[n];
            var button = new ToggleButton { Tag = tag + n.ToString(CultureInfo.InvariantCulture), Content = text(value), Style = (Style)FindResource("Choice"), FontSize = 13, IsEnabled = enabled, IsChecked = Equals(value, chosen) };
            AutomationProperties.SetName(button, T(name) + ": " + text(value));
            button.Click += (_, _) => pick(value);
            parts.Children.Add(button);
        }
        return new Border { Child = parts, Background = Paint.Track, CornerRadius = new CornerRadius(8), Padding = new Thickness(2), MaxWidth = settingsNarrow ? double.PositiveInfinity : 340 };
    }

    private string AttachmentName(int size) => size switch { (int)HistoryLimit.None => T("Не хранить"), (int)HistoryLimit.All => T("Все"), _ => T("До {0} МБ").Replace("{0}", size.ToString(UiCulture)) };

    private void FolderRow(StackPanel section, Choices now, Choices set)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = T("Папка для копии"), TextWrapping = TextWrapping.Wrap });
        void Line(string text, Brush ink, bool bold = false) => words.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap });
        if (set.Folder is null) Line(T("Выберите папку"), WarningBrush);
        else
        {
            Line(set.Folder, TextBrush, bold: true);
            var last = now.Disk && session is not null ? layout.Copies.Find(session.FilePath, set.Folder) : null;
            Line(last is { Name.Length: > 0 } ? WithNumber(T("Последняя копия: {0}, {1}"), NumberOf(session!, last.Version)).Replace("{1}", When(last.WrittenUtc)) : T("Копия запишется после следующего сохранения"), QuietInk);
            if (VaultDrive() is { } vault && VaultCopying.SameDrive(vault, set.Folder)) Line(T("Это тот же диск, что и у хранилища. Если он сломается, пропадут оба файла"), WarningBrush);
        }
        var choose = new Button { Tag = "folder", Content = T("Выбрать папку"), FontSize = 13, Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(0) };
        choose.Click += (_, _) => { if (VaultCopyList.CleanFolder(chooseCopyFolder()) is { } folder) Choose(d => d with { Folder = folder }); };
        AddRow(section, words, choose, set.Folder != now.Folder);
    }

    /// <summary>The path of the open vault, or of the one on the start screen.</summary>
    private string? VaultDrive() => session?.FilePath ?? WelcomeCardPath;

    // ----- Applying -----

    private void ApplySettings(bool close)
    {
        if (busy || settingsDraft is null || !SettingsReady) return;
        var questions = Important(SettingsNow, SettingsNew);
        if (questions.Count == 0) { CommitSettings(close); return; }
        bool one = questions.Count == 1;
        var body = new List<UIElement>();
        foreach (var question in questions)
        {
            var block = new StackPanel();
            if (!one) block.Children.Add(new TextBlock { Text = question.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5) });
            block.Children.Add(NowAndAfter(question.Now, question.After));
            block.Children.Add(DialogText(question.Text));
            body.Add(body.Count == 0 ? block : new Border { Child = block, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Margin = new Thickness(0, 13, 0, 0) });
        }
        // The safe answer to one question takes only that choice back.
        var safe = one ? DialogButton(questions[0].Keep, "Primary", () => { settingsDraft = questions[0].Undo(settingsDraft); BackToSettings(); }) : DialogButton("Вернуться", "Primary", BackToSettings);
        ShowSettingsDialog(one ? questions[0].Title : T("Применить важные изменения?"), body, [safe, DialogButton(one ? questions[0].Do : "Применить всё", "Danger", () => CommitSettings(close))], focus: 0);
    }

    private void CommitSettings(bool close)
    {
        var (now, set) = (SettingsNow, SettingsNew);
        CloseSettingsDialog();
        layout = layout with
        {
            KeepHistory = set.History, HistoryVersions = set.Versions, HistoryAttachmentMegabytes = set.Attachments, SearchBothAlphabets = set.Alphabets, SearchOtherLayout = set.Keyboard, SearchFormerVersions = set.Former, EnterOpensFormerVersions = set.FormerEnter, SaveView = set.Save,
            VersionInFileName = set.NameVersion, KeepPastFiles = set.Copies, PastFiles = set.CopyCount, KeepCopy = set.Disk, CopyFolder = set.Folder, AlwaysShowPasswords = set.Passwords, CheckUpdates = set.Updates, AutoCloseMinutes = set.AutoClose
        };
        // Only a choice of the user is written: see WindowLayout.BasketDays.
        if (set.Basket != now.Basket) { layout = layout with { BasketDays = set.Basket }; ApplyBasketSetting(); }
        settingsDraft = set;
        WindowLayoutStore.Save(layoutPath, layout);
        if (set.Disk != now.Disk || set.Folder != now.Folder) { copyProblem = null; ShowCopyBox(false); }
        if (set.Save != now.Save) CloseSaveSteps();
        if (set.Passwords != now.Passwords)
        {
            passwordHidden = oldPasswordHidden = false;
            showOldPasswords = oldPasswordShown = set.Passwords;
            if (session is not null) ShowDraft();
        }
        if (session is not null) { RefreshLists(); SettleOld(); if (set.Basket != now.Basket) ShowDraft(); }
        UpdateSearchMarks(center: false);
        UpdateVaultHeader();
        RefreshHistory();
        if (close) CloseSettings(); else { PlaceSettings(); BuildSettings(); if (!SettingsRows.IsKeyboardFocusWithin) SettingsClose.Focus(); }
    }

    private sealed record Question(string Title, string Text, string Keep, string Do, Func<Choices, Choices> Undo, UIElement Now, UIElement After);

    /// <summary>The changes after which less is kept than before.</summary>
    private List<Question> Important(Choices now, Choices set)
    {
        var list = new List<Question>();
        string Numbers(string text, int a, int b) => T(text).Replace("{0}", a.ToString(UiCulture)).Replace("{1}", b.ToString(UiCulture));
        string Number(string text, int n) => T(text).Replace("{0}", n.ToString(UiCulture));
        if (now.History && !set.History)
        {
            int former = session is null || historyForgotten ? 0 : session.FormerVersions;
            list.Add(new(T("Не хранить историю записей?"), T("Когда вы смените пароль или текст, прежний не сохранится.") + (former == 0 ? "" : " " + Plural(former, "{0} накопленная версия останется.", "{0} накопленные версии останутся.", "{0} накопленных версий останутся.")),
                "Оставить историю", "Не хранить", d => d with { History = true, Versions = now.Versions }, HistoryRow(stops: false), HistoryRow(stops: true)));
        }
        else if (now.History && set.Versions < now.Versions)
            list.Add(new(Numbers("Хранить {0} версий вместо {1}?", set.Versions, now.Versions),
                Number("У каждой записи и файла останутся {0} последних версий. Более старые удалятся насовсем, когда вы измените и сохраните эту запись или файл.", set.Versions),
                Number("Оставить {0}", now.Versions), Number("Хранить {0}", set.Versions), d => d with { Versions = now.Versions }, Squares(0, now.Versions), Squares(now.Versions - set.Versions, set.Versions)));
        static long Limit(int size) => size < 0 ? long.MaxValue : size;
        if (set.History && Limit(set.Attachments) < Limit(now.Attachments))
            list.Add(set.Attachments == 0
                ? new(T("Не хранить историю вложений?"), T("Когда вы замените или удалите вложение, прежнее не сохранится. Накопленные останутся."), "Оставить", "Не хранить", d => d with { Attachments = now.Attachments }, LimitRow(now.Attachments), LimitRow(0))
                : new(Number("Хранить историю вложений только до {0} МБ?", set.Attachments), Number("Прежние вложения больше {0} МБ не будут сохраняться. Накопленные останутся.", set.Attachments), "Оставить", Number("Хранить до {0} МБ", set.Attachments),
                    d => d with { Attachments = now.Attachments }, LimitRow(now.Attachments), LimitRow(set.Attachments)));
        if (set.Basket < now.Basket)
        {
            bool others = session is { } vault && BasketNow(vault).Any(item => item.DeletedAt is null);
            list.Add(set.Basket == 0
                ? new(T("Не хранить удалённое?"), T("Корзина исчезнет, всё из неё удалится после «Сохранить». Вернуть будет нельзя.") + (others ? " " + T("Удалённое в другой программе останется.") : ""), Number("Хранить {0} дней", now.Basket), "Не хранить",
                    d => d with { Basket = now.Basket }, BasketRow(now.Basket, now.Basket), BasketRow(now.Basket, 0))
                : new(Numbers("Хранить удалённое {0} дней вместо {1}?", set.Basket, now.Basket), Number("Записи и файлы, которые лежат в корзине дольше {0} дней, удалятся после «Сохранить». Вернуть их будет нельзя.", set.Basket),
                    Number("Оставить {0} дней", now.Basket), Number("Хранить {0} дней", set.Basket), d => d with { Basket = now.Basket }, BasketRow(now.Basket, now.Basket), BasketRow(now.Basket, set.Basket)));
        }
        if (now.Keeps && !set.NameVersion)
            list.Add(new(T("Не добавлять версию в имя файла?"), T("Без версии в имени файла программа не создаёт предыдущие копии. Уже созданные останутся в папке."), "Оставить", "Не добавлять", d => d with { NameVersion = true },
                KeptRow(stops: false), KeptRow(stops: true)));
        else if (now.Keeps && !set.Copies)
            list.Add(new(T("Не хранить предыдущие копии?"), T("Новые копии хранилища рядом не создаются. Уже созданные останутся в папке."), "Оставить", "Не хранить", d => d with { Copies = true, CopyCount = now.CopyCount },
                FilesRow(now.CopyCount, Math.Max(now.CopyCount, 3)), FilesRow(0, Math.Max(now.CopyCount, 3))));
        else if (now.Copies && set.CopyCount < now.CopyCount)
            list.Add(new(Plural(set.CopyCount, "Хранить {0} копию хранилища вместо {1}?", "Хранить {0} копии хранилища вместо {1}?", "Хранить {0} копий хранилища вместо {1}?").Replace("{1}", now.CopyCount.ToString(UiCulture)),
                T(set.CopyCount switch
                {
                    1 => "После следующего сохранения останется одна копия, самая новая.", 2 => "После следующего сохранения останутся две копии, самые новые.",
                    3 => "После следующего сохранения останутся три копии, самые новые.", 5 => "После следующего сохранения останутся пять копий, самые новые.",
                    _ => "После следующего сохранения останутся десять копий, самые новые."
                }) + " " + T("Остальные удалятся насовсем, мимо корзины."),
                Number("Оставить {0}", now.CopyCount), Number("Хранить {0}", set.CopyCount), d => d with { CopyCount = now.CopyCount }, FilesRow(now.CopyCount, Math.Max(now.CopyCount, 3)), FilesRow(set.CopyCount, now.CopyCount)));
        if (now.Disk && !set.Disk)
            list.Add(new(T("Не записывать копию на другой носитель?"), T("Если диск с хранилищем сломается, свежей копии не будет. Уже записанная останется в папке {0}.").Replace("{0}", now.Folder), "Оставить", "Не записывать",
                d => d with { Disk = true, Folder = now.Folder }, DiskRow(after: false), DiskRow(after: true)));
        return list;
    }

    private void AskToForget()
    {
        if (busy || session is null || historyForgotten || session.FormerVersions is not (> 0 and var count)) return;
        ShowSettingsDialog(Plural(count, "Удалить {0} прежнюю версию?", "Удалить {0} прежние версии?", "Удалить {0} прежних версий?"),
            [NowAndAfter(Squares(0, count), Squares(count, 0)), DialogText(T("Это нельзя отменить. Из хранилища они исчезнут, когда вы нажмёте «Сохранить». В предыдущих копиях хранилища старые пароли останутся."))],
            [DialogButton("Оставить", "Primary", BackToSettings), DialogButton("Удалить", "Danger", () => { ForgetHistory(); BackToSettings(); })], focus: 0);
    }

    private string FormerText(int count) => Plural(count, "{0} прежняя версия", "{0} прежние версии", "{0} прежних версий");

    /// <summary>Russian has three forms; the other languages have at most two here, their second and third texts are the same.</summary>
    private string Plural(int n, string one, string few, string many)
    {
        int tens = n % 100, ones = n % 10;
        bool russian = language == 0;
        string text = russian ? ones == 1 && tens != 11 ? one : ones is >= 2 and <= 4 && tens is < 12 or > 14 ? few : many : n == 1 ? one : many;
        return T(text).Replace("{0}", n.ToString(UiCulture));
    }

    /// <summary>How far a copy is behind. It counts versions: a save makes one, but before 1.53 every changed thing made one.</summary>
    private string Older(int versions) => Plural(versions, "старее на {0} версию", "старее на {0} версии", "старее на {0} версий");

    // ----- The small window over the settings -----

    private Button DialogButton(string text, string style, Action click)
    {
        var button = new Button { Content = new TextBlock { Text = T(text), TextWrapping = TextWrapping.Wrap, FontWeight = style == "Plain" ? FontWeights.Normal : FontWeights.SemiBold }, Style = (Style)FindResource(style), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(4, 4, 4, 0), FlowDirection = FlowDirection.LeftToRight };
        AutomationProperties.SetName(button, T(text));
        button.Click += (_, _) => click();
        return button;
    }

    private static TextBlock DialogText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };

    private void ShowSettingsDialog(string title, IEnumerable<UIElement> body, Button[] buttons, int focus)
    {
        CloseSettingsDialog();
        SettingsDialogBody.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        foreach (var part in body) SettingsDialogBody.Children.Add(part);
        // Filled from the right, so in a narrow window the last button stays below on the right.
        for (int n = buttons.Length - 1; n >= 0; n--) { buttons[n].TabIndex = n; SettingsDialogButtons.Children.Add(buttons[n]); }
        AutomationProperties.SetName(SettingsDialog, title);
        SettingsPage.IsEnabled = false;
        SettingsDialogLayer.Visibility = Visibility.Visible;
        SettingsDialogScroll.ScrollToTop();
        buttons[focus].Focus();
    }

    private void CloseSettingsDialog()
    {
        SettingsDialogLayer.Visibility = Visibility.Collapsed;
        SettingsDialogBody.Children.Clear();
        SettingsDialogButtons.Children.Clear();
        SettingsPage.IsEnabled = true;
    }

    private void BackToSettings()
    {
        CloseSettingsDialog();
        LeaveWith(false);
        BuildSettings();
        SettingsClose.Focus();
    }
}
