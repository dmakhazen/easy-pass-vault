using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The section "Authenticator (OTP)": one-time codes by time. In the wide window it takes the place of the list and the
// editor, in the compact one the place of the list. Adding, renaming and deleting are staged in pendingCodes and written
// by "Save" together with the other edits. Keys and codes never go to the status line, the settings file or a log.
public partial class MainWindow
{
    private const string OtpName = "Authenticator (OTP)";
    private const string OtpSectionId = "otp"; // Folder ids are hexadecimal, so this one is free for the compact folder picker.

    private enum OtpDialogMode { Closed, Add, Rename, ShowKey, Delete, Choose, Found }

    private readonly Dictionary<string, (OtpCode? Code, OtpCode? Original)> pendingCodes = [];
    private List<OtpRow> otpRows = [];
    private bool otpOpen;
    private OtpDialogMode otpDialog;
    private OtpCode? otpDialogCode;
    private OtpInput? otpFound; // Read from a picture, waiting for "Add".
    private OtpRow? otpMenuRow;
    private IInputElement? otpFocusBefore;
    private DispatcherTimer? otpClock, otpCopiedTimer;
    // A field, so the tests can stop the clock.
    private Func<DateTimeOffset> otpNow = () => DateTimeOffset.UtcNow;

    private bool OtpAdding => OtpAddRow.Visibility == Visibility.Visible;

    private OtpChange[] PendingCodeChanges => pendingCodes.Select(pair => new OtpChange(pair.Key, pair.Value.Code)).ToArray();

    /// <summary>The codes as they will be after saving.</summary>
    private List<OtpCode> CurrentCodes(VaultSession vault) =>
        vault.Codes.Select(code => pendingCodes.TryGetValue(code.Id, out var pending) ? pending.Code : code).OfType<OtpCode>()
            .Concat(pendingCodes.Values.Where(pending => pending.Original is null).Select(pending => pending.Code!)).ToList();

    private void OtpSectionClick(object sender, RoutedEventArgs e) => OpenOtpSection();

    private void OpenOtpSection()
    {
        if (session is not { Features.Codes: true } || busy || otpOpen) return;
        CloseHistory();
        updating = true; Search.Clear(); updating = false;
        otpOpen = true;
        folderId = "";
        draft = original = null; // Edits of the open item stay staged, as when another folder is selected.
        RefreshLists(); ShowDraft();
    }

    /// <summary>Leaves the section without touching unsaved codes. The caller refreshes the lists.</summary>
    private void LeaveOtpSection()
    {
        if (!otpOpen) return;
        CloseOtpImport();
        ForgetImported();
        otpOpen = false;
        CloseOtpAdd();
        CloseOtpDialog();
        OtpMenu.IsOpen = false;
        otpMenuRow = null;
        OtpSearch.Clear();
        SetOtpRows([]);
    }

    /// <summary>The vault is closed: nothing of the section stays in memory or on screen, unsaved codes included.</summary>
    private void ClearOtp()
    {
        LeaveOtpSection();
        pendingCodes.Clear();
        otpCopiedTimer?.Stop();
        OtpDeletedText.Text = OtpCount.Text = "";
    }

    private void SetOtpRows(List<OtpRow> rows)
    {
        otpRows = rows;
        OtpList.ItemsSource = rows;
        if (!otpOpen) { otpClock?.Stop(); return; }
        if (otpClock is null)
        {
            otpClock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            otpClock.Tick += (_, _) => UpdateOtpClock();
        }
        otpClock.Start();
        UpdateOtpClock();
    }

    private void UpdateOtpClock()
    {
        var now = otpNow();
        foreach (var row in otpRows) row.Update(now);
        otpFoundRow?.Update(now);
        double left = OtpCode.DefaultPeriod - now.ToUnixTimeMilliseconds() / 1000.0 % OtpCode.DefaultPeriod;
        OtpHeaderPie.LeftPart = left / OtpCode.DefaultPeriod;
        OtpHeaderPie.IsLate = left <= OtpRow.LateSeconds;
        OtpHeaderLeft.Text = OtpRow.SecondsText(left, T, UiCulture);
    }

    /// <summary>The row above the folders and, while the section is open, everything in it.</summary>
    private void RefreshOtp(VaultSession vault)
    {
        var codes = CurrentCodes(vault);
        OtpCount.Text = codes.Count.ToString(UiCulture);
        OtpSectionButton.Tag = otpOpen ? "Selected" : null;
        OtpSectionName.FontWeight = otpOpen ? FontWeights.SemiBold : FontWeights.Normal;
        if (!otpOpen) return;

        bool searching = !string.IsNullOrWhiteSpace(OtpSearch.Text);
        List<OtpCode> Match(TextQuery query) =>
            codes.Where(code => TextMatches.Contains(code.Title, query) || TextMatches.Contains(code.Login, query)).ToList();
        var found = searching ? Match(new(OtpSearch.Text.Trim(), layout.SearchBothAlphabets)) : codes;
        if (found.Count == 0 && searching && OtherLayoutQuery(OtpSearch.Text) is { } other) found = Match(other);
        var names = VaultSorting.NameComparer(UiCulture);
        SetOtpRows(found.OrderBy(code => code.Title, names).ThenBy(code => code.Login, names)
            .Select(code => new OtpRow(code, T, UiCulture) { IsImported = importedCodes.Contains(code.Id) }).ToList());
        RefreshImported(vault);

        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        bool any = codes.Count > 0;
        OtpSearchBox.Visibility = When(any);
        bool edits = !vault.IsViewOnly;
        OtpAddButton.Visibility = When(any && edits && !compact);
        bool import = vault.Features.Codes && edits;
        OtpImportButton.Visibility = When(any && import && !compact);
        OtpImportCompact.Visibility = When(any && import);
        OtpEmptyImport.Visibility = When(import);
        OtpPlusButton.Visibility = When(any && edits && compact);
        OtpEmptyAdd.Visibility = When(edits);
        OtpTableHeader.Visibility = When(!compact && (any || OtpAdding));
        OtpEmpty.Visibility = When(!any && !OtpAdding);
        OtpNothingFound.Visibility = When(any && found.Count == 0);
        OtpListArea.Margin = compact ? new Thickness(16, 4, 2, 90) : new Thickness(24, 0, 10, 24); // Beside it is the place of the scroll bar.

        var deleted = pendingCodes.Values.Where(pending => pending.Code is null).Select(pending => pending.Original!.Title).ToArray();
        OtpDeletedStrip.Margin = compact ? new Thickness(16, 2, 16, 8) : new Thickness(24, 0, 24, 8);
        OtpDeletedStrip.Visibility = When(deleted.Length > 0);
        OtpDeletedText.Text = T("Удалено, ещё не сохранено: {0}").Replace("{0}", string.Join(", ", deleted));
    }

    /// <summary>The section covers the list and the editor; their own arrangement stays as it was.</summary>
    private void ApplyOtpArea()
    {
        OtpPane.Visibility = otpOpen ? Visibility.Visible : Visibility.Collapsed;
        ItemsArea.Visibility = otpOpen ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyOtpViewMode()
    {
        CloseOtpAdd();
        OtpWideHeader.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        OtpCompactPicker.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        // One search field for both views: in the header of the wide one, under the folder picker of the compact one.
        ((Panel)OtpSearchBox.Parent).Children.Remove(OtpSearchBox);
        if (compact) OtpCompactTop.Children.Add(OtpSearchBox); else OtpWideHeader.Children.Insert(2, OtpSearchBox);
        OtpSearchBox.Margin = compact ? new Thickness(0, 12, 0, 6) : new Thickness(12, 0, 12, 0);
        OtpList.ItemTemplate = (DataTemplate)OtpPane.Resources[compact ? "OtpCompactRow" : "OtpWideRow"];
        if (session is { } vault) RefreshOtp(vault);
    }

    /// <summary>The table header stays above the scrolled rows and is as wide as they are, with or without a scroll bar.</summary>
    private void OtpScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // The text fields of the row for adding scroll too, and their events come here as well.
        if (e.OriginalSource == OtpScroll) OtpTableHeader.Width = e.ViewportWidth;
    }

    private void ApplyOtpTexts()
    {
        OtpMenuRename.Header = T("Переименовать");
        OtpMenuShowKey.Header = T("Показать ключ");
        OtpMenuRevert.Header = T("Отменить изменения");
        OtpMenuDelete.Header = T("Удалить");
        OtpImportButton.Content = OtpImportCompact.Content = OtpEmptyImport.Content = T("Импорт");
        RefreshImport();
    }

    private void OtpSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (otpOpen && session is { } vault) RefreshOtp(vault);
    }

    private void OtpSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && OtpSearch.Text.Length > 0) { e.Handled = true; OtpSearch.Clear(); }
    }

    // ----- Copying -----

    private void OtpCopyCurrentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OtpRow row }) CopyCode(row, next: false);
    }

    private void OtpCopyNextClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OtpRow row }) CopyCode(row, next: true);
    }

    private void CopyCode(OtpRow row, bool next)
    {
        if (busy || !row.IsReadable) return;
        // "Next" is the code the user saw under that name, even if its period has begun just before the click.
        long nextStep = row.Step + 1;
        UpdateOtpClock();
        if (!TryWriteClipboard(row.Code.Generate(next ? nextStep : row.Step))) return;
        foreach (var other in otpRows) other.MarkCopied(current: !next && other == row, next: next && other == row);
        double wait = next ? row.SecondsUntil(nextStep, otpNow()) : 0;
        Status.Text = wait > 0
            ? T("Следующий код «{0}» скопирован. Он начнёт действовать через {1} с")
                .Replace("{1}", Math.Ceiling(wait).ToString(UiCulture)).Replace("{0}", row.Title)
            : T("Код «{0}» скопирован в буфер обмена").Replace("{0}", row.Title);
        if (otpCopiedTimer is null)
        {
            otpCopiedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) };
            otpCopiedTimer.Tick += (_, _) => UnmarkCopied();
        }
        otpCopiedTimer.Stop();
        otpCopiedTimer.Start();
    }

    private void UnmarkCopied()
    {
        otpCopiedTimer?.Stop();
        foreach (var row in otpRows) row.MarkCopied(false, false);
    }

    // ----- Adding -----

    private void OtpAddClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { IsViewOnly: false } vault || !otpOpen) return;
        if (compact) { OpenOtpDialog(OtpDialogMode.Add, null); return; }
        OtpAddRow.Visibility = Visibility.Visible;
        RefreshOtp(vault);
        OtpScroll.ScrollToHome();
        OtpAddTitle.Focus();
    }

    private void OtpAddCancelClick(object sender, RoutedEventArgs e)
    {
        CloseOtpAdd();
        if (session is { } vault) RefreshOtp(vault);
    }

    private void CloseOtpAdd()
    {
        OtpAddRow.Visibility = Visibility.Collapsed;
        OtpAddTitle.Clear(); OtpAddLogin.Clear(); OtpAddKey.Clear();
        ForgetUndo(OtpAddTitle, OtpAddLogin);
        OtpAddError.Text = "";
    }

    private void OtpAddSubmitClick(object sender, RoutedEventArgs e)
    {
        if (AddCode(OtpAddTitle.Text, OtpAddLogin.Text, OtpAddKey.Text) is { } error) OtpAddError.Text = error;
    }

    private void OtpAddKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; OtpAddCancelClick(sender, e); }
        else if (e.Key == Key.Enter && e.OriginalSource is TextBox) { e.Handled = true; OtpAddSubmitClick(sender, e); }
    }

    // A pasted link fills the empty fields at once, so the user sees what will be added.
    private void OtpAddKeyChanged(object sender, TextChangedEventArgs e) => OtpAddError.Text = ReadOtpLink(OtpAddKey, OtpAddTitle, OtpAddLogin);
    private void OtpDialogKeyChanged(object sender, TextChangedEventArgs e) => OtpDialogError.Text = ReadOtpLink(OtpDialogKey, OtpDialogTitle, OtpDialogLogin);

    private string ReadOtpLink(TextBox key, TextBox title, TextBox login)
    {
        if (!OtpInput.IsLink(key.Text)) return "";
        try
        {
            var input = OtpInput.Parse(key.Text);
            if (string.IsNullOrWhiteSpace(title.Text)) title.Text = input.Title;
            if (string.IsNullOrWhiteSpace(login.Text)) login.Text = input.Login;
            return "";
        }
        catch (VaultException ex) { return TranslateError(ex.Message); }
    }

    /// <summary>Stages a new code. Returns the text of the error, or null when it was added.</summary>
    private string? AddCode(string title, string login, string key, OtpInput? found = null)
    {
        if (busy || session is not { IsViewOnly: false } vault) return "";
        OtpCode added;
        try
        {
            // The title is the first field, so it is asked for first, unless the pasted link has it.
            if (string.IsNullOrWhiteSpace(title) && found is null && !OtpInput.IsLink(key)) throw new VaultException("Напишите название сайта");
            var input = found ?? OtpInput.Parse(key);
            title = string.IsNullOrWhiteSpace(title) ? input.Title : title.Trim();
            login = string.IsNullOrWhiteSpace(login) ? input.Login : login.Trim();
            if (title.Length == 0) throw new VaultException("Напишите название сайта");
            if (KnownCode(input.Key) is { } known) return TellKnown(known);
            added = new(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), title, login, input.Key, input.Digits, input.Period, input.Algorithm);
        }
        catch (VaultException ex) { return TranslateError(ex.Message); }
        pendingCodes[added.Id] = (added, null);
        CloseOtpAdd();
        CloseOtpDialog();
        OtpSearch.Clear();
        CodesEdited(vault, T("Код «{0}» добавлен. Нажмите «Сохранить», чтобы записать его в файл").Replace("{0}", added.Title));
        var row = otpRows.First(row => row.Code == added);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            (OtpList.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement)?.BringIntoView());
        return null;
    }

    /// <summary>The code with the same key, saved or not saved yet; its name and settings do not matter. One that is deleted does not count.</summary>
    private OtpCode? KnownCode(OtpKey key) => session is { } vault ? CurrentCodes(vault).FirstOrDefault(code => code.Key?.Matches(key) == true) : null;
    private string TellKnown(OtpCode known) => T("Этот код уже есть: «{0}». Второй раз он не добавлен").Replace("{0}", known.Title + (known.Login.Length == 0 ? "" : $" ({known.Login})"));

    private void CodesEdited(VaultSession vault, string status)
    {
        RefreshOtp(vault);
        UpdateSaveState();
        Status.Text = status;
    }

    // ----- The "⋯" menu of a row -----

    private void OtpMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OtpRow row } button) OpenOtpMenu(row, button, PlacementMode.Bottom);
    }

    private void OtpMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true; // Opened below for the row under the mouse; the empty space has no menu.
        if (e.OriginalSource is FrameworkElement { DataContext: OtpRow row } source)
            OpenOtpMenu(row, source, e.CursorLeft < 0 ? PlacementMode.Bottom : PlacementMode.MousePoint);
    }

    private void OpenOtpMenu(OtpRow row, UIElement target, PlacementMode placement)
    {
        if (busy) return;
        otpMenuRow = row;
        OtpMenuShowKey.IsEnabled = row.IsReadable;
        // A code that is not in the file yet has nothing to go back to: it can be deleted.
        OtpMenuRevert.Visibility = pendingCodes.TryGetValue(row.Code.Id, out var pending) && pending.Original is not null
            ? Visibility.Visible : Visibility.Collapsed;
        OtpMenu.PlacementTarget = target;
        OtpMenu.Placement = placement;
        OtpMenu.IsOpen = true;
    }

    private void OtpRenameClick(object sender, RoutedEventArgs e) => OpenOtpDialog(OtpDialogMode.Rename, otpMenuRow?.Code);
    private void OtpShowKeyClick(object sender, RoutedEventArgs e) => OpenOtpDialog(OtpDialogMode.ShowKey, otpMenuRow?.Code);
    private void OtpDeleteClick(object sender, RoutedEventArgs e) => OpenOtpDialog(OtpDialogMode.Delete, otpMenuRow?.Code);

    private void OtpRevertClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { } vault || otpMenuRow is not { } row || !pendingCodes.Remove(row.Code.Id)) return;
        CodesEdited(vault, T("Изменения отменены"));
    }

    /// <summary>Brings back the codes deleted since the last save.</summary>
    private void OtpUndeleteClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { } vault) return;
        foreach (string id in pendingCodes.Where(pair => pair.Value.Code is null).Select(pair => pair.Key).ToArray()) pendingCodes.Remove(id);
        CodesEdited(vault, T("Изменения отменены"));
    }

    // ----- The dialog over the window: add (compact view), rename, show the key, delete, codes found in a picture -----

    private void OpenOtpDialog(OtpDialogMode mode, OtpCode? code)
    {
        if (busy || session is null || LookOnly && mode != OtpDialogMode.ShowKey || (code is null && mode is OtpDialogMode.Rename or OtpDialogMode.ShowKey or OtpDialogMode.Delete)) return;
        CloseOtpDialog();
        otpFocusBefore = Keyboard.FocusedElement;
        otpDialog = mode;
        otpDialogCode = code;
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        bool add = mode == OtpDialogMode.Add, rename = mode == OtpDialogMode.Rename, show = mode == OtpDialogMode.ShowKey,
            choose = mode == OtpDialogMode.Choose, found = mode == OtpDialogMode.Found;
        OtpDialogCaption.Text = add ? T("Добавить код") : rename ? T("Переименовать") : choose || found ? T("Код найден")
            : T(show ? "Ключ: {0}" : "Удалить код «{0}»?").Replace("{0}", code!.Title);
        OtpDialogText.Visibility = When(add || choose || mode == OtpDialogMode.Delete);
        OtpDialogDrop.Visibility = When(add);
        OtpDialogReminder.Visibility = When(add || found);
        OtpFoundBox.Visibility = OtpFoundHint.Visibility = When(found);
        OtpChoiceList.Visibility = When(choose);
        OtpDialogMain.Visibility = When(!choose);
        OtpDialogText.Text = add ? T("Сайт показывает ключ рядом с QR-кодом. Вместо ключа подойдёт ссылка otpauth://totp/…")
            : T("Сначала отключите вход по коду на самом сайте. Иначе после удаления вы не сможете туда войти.");
        OtpDialogText.Foreground = add ? (Brush)FindResource("Secondary") : Foreground;
        OtpDialogFields.Visibility = OtpDialogError.Visibility = When(add || rename);
        OtpDialogKeyField.Visibility = When(add);
        OtpDialogWarning.Visibility = OtpDialogKeyBox.Visibility = When(show);
        if (rename) { OtpDialogTitle.Text = code!.Title; OtpDialogLogin.Text = code.Login; ForgetUndo(OtpDialogTitle, OtpDialogLogin); }
        // The key alone is not enough for another program when the settings of the code are not the usual ones.
        bool usual = code is null or { Digits: OtpCode.DefaultDigits, Period: OtpCode.DefaultPeriod, Algorithm: OtpAlgorithm.Sha1 };
        OtpDialogSettings.Visibility = When(show && !usual);
        OtpDialogSettings.Text = !show || usual ? "" : T("{0} · цифр: {1} · период: {2} с")
            .Replace("{0}", code!.Algorithm switch { OtpAlgorithm.Sha256 => "SHA-256", OtpAlgorithm.Sha512 => "SHA-512", _ => "SHA-1" })
            .Replace("{1}", code.Digits.ToString(UiCulture)).Replace("{2}", code.Period.ToString(UiCulture));
        SetOtpKeyShown(false);
        if (!show) OtpDialogSecond.Content = T("Отмена");
        OtpDialogMain.Content = T(add || found ? "Добавить" : rename ? "Готово" : show ? "Закрыть" : "Удалить");
        OtpDialogMain.Style = (Style)FindResource(mode == OtpDialogMode.Delete ? "Danger" : "Primary");
        OtpOverlay.Visibility = Visibility.Visible;
        if (add || rename) { OtpDialogTitle.Focus(); OtpDialogTitle.SelectAll(); } else OtpDialogSecond.Focus();
    }

    private void CloseOtpDialog()
    {
        if (otpDialog == OtpDialogMode.Closed) return;
        otpDialog = OtpDialogMode.Closed;
        otpDialogCode = null;
        otpFound = null;
        otpFoundRow = null;
        OtpFoundBox.DataContext = OtpChoiceList.ItemsSource = null;
        OtpOverlay.Visibility = Visibility.Collapsed;
        OtpDialogTitle.Clear(); OtpDialogLogin.Clear(); OtpDialogKey.Clear();
        ForgetUndo(OtpDialogTitle, OtpDialogLogin);
        OtpDialogError.Text = OtpDialogKeyText.Text = OtpDialogCaption.Text = OtpDialogSettings.Text = "";
        otpFocusBefore?.Focus();
        otpFocusBefore = null;
    }

    private bool OtpKeyShown => OtpDialogKeyText.Text.Any(char.IsLetterOrDigit);

    private void SetOtpKeyShown(bool shown)
    {
        if (otpDialog != OtpDialogMode.ShowKey) return;
        // The dots do not tell the length of the key.
        OtpDialogKeyText.Text = shown ? otpDialogCode!.Key!.ReadText() : "●●●● ●●●● ●●●● ●●●●";
        OtpDialogSecond.Content = T(shown ? "Скрыть" : "Показать");
    }

    private void OtpDialogSecondClick(object sender, RoutedEventArgs e)
    {
        if (otpDialog == OtpDialogMode.ShowKey) SetOtpKeyShown(!OtpKeyShown); else CloseOtpDialog();
    }

    private void OtpDialogMainClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { } vault) return;
        switch (otpDialog)
        {
            case OtpDialogMode.Add:
                if (AddCode(OtpDialogTitle.Text, OtpDialogLogin.Text, OtpDialogKey.Text) is { } error) OtpDialogError.Text = error;
                break;
            case OtpDialogMode.Found:
                if (AddCode(OtpDialogTitle.Text, OtpDialogLogin.Text, "", otpFound) is { } missing) OtpDialogError.Text = missing;
                break;
            case OtpDialogMode.Rename:
                if (string.IsNullOrWhiteSpace(OtpDialogTitle.Text)) { OtpDialogError.Text = T("Напишите название сайта"); break; }
                var before = otpDialogCode!;
                var renamed = before with { Title = OtpDialogTitle.Text.Trim(), Login = OtpDialogLogin.Text.Trim() };
                CloseOtpDialog();
                if (renamed == before) break;
                var original = pendingCodes.TryGetValue(renamed.Id, out var pending) ? pending.Original : before;
                if (original is not null && renamed.Title == original.Title && renamed.Login == original.Login) pendingCodes.Remove(renamed.Id);
                else pendingCodes[renamed.Id] = (renamed, original);
                CodesEdited(vault, T("Название изменено"));
                break;
            case OtpDialogMode.Delete:
                var code = otpDialogCode!;
                CloseOtpDialog();
                // A code that was never saved simply disappears.
                if (!pendingCodes.TryGetValue(code.Id, out var staged)) pendingCodes[code.Id] = (null, code);
                else if (staged.Original is null) pendingCodes.Remove(code.Id);
                else pendingCodes[code.Id] = (null, staged.Original);
                CodesEdited(vault, T("Код «{0}» удалён. До сохранения файл не изменится").Replace("{0}", code.Title));
                break;
            default: CloseOtpDialog(); break;
        }
    }

    private void OtpDialogKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; CloseOtpDialog(); }
        else if (e.Key == Key.Enter && e.OriginalSource is TextBox) { e.Handled = true; OtpDialogMainClick(sender, e); }
    }
}
