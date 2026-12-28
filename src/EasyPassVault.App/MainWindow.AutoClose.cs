using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// Closing the vault when the program is not used (window-auto-close.html). Without edits it is closed like "Close vault" does it.
// With edits, or with a form that is not finished, it is hidden: the window is just as empty, and the vault waits with its edits in the memory of the program for the
// master password. Nothing is saved, asked or written to the disk meanwhile.
// Without an open vault there may be something to protect too: the copies on the screen of a damaged file are decrypted and open with one
// click, and a master password may be typed and not sent.
public partial class MainWindow
{
    /// <summary>A vault that is put aside with its unsaved edits, and the place where the user was.</summary>
    private sealed record HiddenVault(VaultSession Session, VaultEdits Edits, UnfinishedForms Forms, string FolderId, string? ItemId, bool Otp);

    private sealed record VaultEdits(KeyValuePair<string, (VaultItem Item, VaultItem? Original)>[] Items, KeyValuePair<string, VaultItem>[] Deleted,
        KeyValuePair<string, (FolderState? State, FolderInfo? Original)>[] Folders, KeyValuePair<string, (OtpCode? Code, OtpCode? Original)>[] Codes,
        KeyValuePair<string, ItemVersion>[] Restored, KeyValuePair<string, VaultItem>[] Values, KeyValuePair<string, int>[] Order, bool HistoryForgotten,
        KeyValuePair<string, string>[] Returned, KeyValuePair<string, VaultItem>[] Purged, string[] PurgedBySetting)
    {
        /// <summary>The same number as PendingCount: an item that was returned from the basket and edited is one edit.</summary>
        public int Count => Items.Length + Deleted.Length + Folders.Length + Codes.Length + (HistoryForgotten ? 1 : 0) + Purged.Length + Returned.Count(item => Items.All(edited => edited.Key != item.Key));
    }

    /// <summary>What was typed or chosen and not added yet. It is not an edit: it is not counted, and only the program closing for good gives it up.</summary>
    /// <param name="CodeRow">The row for adding a code in the table.</param>
    /// <param name="CodeWindow">The window over the section: adding, renaming, a code found in a picture.</param>
    /// <param name="FolderName">What to ask again and the typed name.</param>
    /// <param name="LineDates">The date window: its lines, none for the entry, and the typed date.</param>
    /// <param name="EntryDate">A date in the field of the entry that is not typed to the end.</param>
    /// <param name="Settings">Choices that were not applied.</param>
    /// <param name="Import">Codes that were read and not saved.</param>
    private sealed record UnfinishedForms(CodeFields? CodeRow, CodeWindow? CodeWindow, (Action<string> Ask, string Typed)? FolderName, (IReadOnlyList<int> Lines, string Typed)? LineDates, string? EntryDate, Choices? Settings, ImportForm? Import)
    {
        public bool Any => CodeRow is not null || CodeWindow is not null || FolderName is not null || LineDates is not null || EntryDate is not null || Settings is not null || Import is not null;
    }
    private sealed record CodeFields(string Title, string Login, string Key) { public bool Any => (Title + Login + Key).Length > 0; public override string ToString() => nameof(CodeFields); }
    private sealed record CodeWindow(OtpDialogMode Mode, CodeFields Fields, OtpCode? Code, OtpInput? Found, OtpChoice[] Choices);

    private enum UserInput { Move, Press, WarningButton }

    private const int WarningStaysMilliseconds = 2000;
    // Fields, so the tests can set the time and need no windows.
    private Func<long> idleClock = GetTickCount64;
    private Func<bool> systemDialogUsed = null!;
    private Func<Point?> mousePlace = () => GetCursorPos(out var place) ? new(place.X, place.Y) : null;
    private Action closeOtherWindows = null!;
    private Func<string, string, string, string, bool> confirmDropping = null!;
    private Func<PromptWindow, bool?> showPrompt = window => window.ShowDialog();

    private readonly DispatcherTimer idleTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IdleWatch idle = null!;
    private object? idleWatched; // What the time runs for, see WatchedByTime.
    private static readonly object TypedPassword = new();
    private PromptWindow? openSecret; // A question for a master password: opening a file, creating a vault.
    private Point idleMouse;
    private long? idleMoved; // The mouse was moved during the warning: it stays for a moment, so a click on its button does not land on something else.
    private uint lastSystemInput;
    private HiddenVault? hiddenVault;
    private (PromptWindow Window, Action<string> Again)? openPrompt; // A question for a name, and what asks it once more.
    private int closedAfterMinutes; // For the words on the start screen; 0 when the vault was closed in another way.

    private void InitAutoClose()
    {
        idle = new(() => idleClock());
        systemDialogUsed = IsSystemDialogUsed;
        closeOtherWindows = CloseOtherWindows;
        confirmDropping = (title, message, accept, refuse) => new ConfirmWindow(title, message, accept, T, refuse) { Owner = this }.ShowDialog() == true;
        idleTimer.Tick += (_, _) => CheckIdle();
        idleTimer.Start();
        InputManager.Current.PreProcessInput += OnUserInput; // Every window of the program, the generator and the previews too.
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnWindowMessage);
    }

    /// <summary>The program closes: a hidden vault goes with it.</summary>
    private void EndAutoClose()
    {
        idleTimer.Stop();
        InputManager.Current.PreProcessInput -= OnUserInput;
        hiddenVault?.Session.Dispose();
        hiddenVault = null;
    }

    // ----- The time -----

    private void CheckIdle()
    {
        object? watched = WatchedByTime;
        int minutes = watched is null ? 0 : layout.AutoCloseMinutes;
        if (!ReferenceEquals(watched, idleWatched) || minutes != idle.Minutes) { idleWatched = watched; idle.Minutes = minutes; idle.Restart(); }
        if (minutes > 0 && systemDialogUsed()) idle.Use();
        // Saving, reading a file and the like are finished first. A copy on another disk goes on by itself, as after "Close vault".
        if (idle.State == IdleState.Over && !busy)
        {
            if (session is not null) CloseByTime(); else if (damagedVault is not null) CloseDamagedByTime(); else ForgetTypedPassword();
        }
        ShowIdleWarning();
    }

    /// <summary>The open vault, the decrypted copies of a damaged one, or a master password that is typed and not sent; null: nothing to protect.</summary>
    private object? WatchedByTime => session ?? damagedVault ?? (RecentPassword.SecurePassword.Length > 0 || openSecret is { HasSecret: true } || keptPassword is not null ? TypedPassword : null);

    /// <summary>False when the input comes too late and must not reach the window: its vault is about to be closed.</summary>
    private bool UseProgram(UserInput input)
    {
        if (idle.State == IdleState.Off) return true;
        bool warned = IdleWarning.Visibility == Visibility.Visible;
        if (!idle.Use()) return false;
        if (warned && input == UserInput.Move) idleMoved = idleClock();
        else if (warned && input == UserInput.Press) { idleMoved = null; ShowIdleWarning(); }
        return true;
    }

    private void OnUserInput(object sender, PreProcessInputEventArgs e)
    {
        UserInput input;
        switch (e.StagingItem.Input)
        {
            case MouseButtonEventArgs or MouseWheelEventArgs: input = IdleWarning.IsMouseOver ? UserInput.WarningButton : UserInput.Press; break;
            case MouseEventArgs:
                // WPF repeats the last movement when something moves under a mouse that stands still, for example the timer of a code.
                if (mousePlace() is not { } place || place == idleMouse) return;
                idleMouse = place;
                input = UserInput.Move;
                break;
            case KeyEventArgs key when key.RoutedEvent != Keyboard.PreviewKeyDownEvent && key.RoutedEvent != Keyboard.KeyDownEvent: return;
            case KeyEventArgs or TextCompositionEventArgs or TouchEventArgs: input = UserInput.Press; break;
            default: return;
        }
        if (UseProgram(input) || busy) return;
        e.Cancel();
        Dispatcher.BeginInvoke(DispatcherPriority.Send, CheckIdle);
    }

    private nint OnWindowMessage(nint window, int message, nint what, nint data, ref bool handled)
    {
        const int powerBroadcast = 0x0218;
        if (message == powerBroadcast) Dispatcher.BeginInvoke(DispatcherPriority.Send, CheckIdle); // The computer woke up: do not wait for the timer.
        return 0;
    }

    private void ShowIdleWarning()
    {
        bool counting = idle.State == IdleState.Warning && !busy && !ReferenceEquals(idleWatched, TypedPassword); // A field is cleared without a word: nothing is lost.
        if (counting) idleMoved = null;
        bool stays = idleMoved is { } moved && idle.State == IdleState.InUse && idleClock() - moved < WarningStaysMilliseconds;
        IdleWarning.Visibility = counting || stays ? Visibility.Visible : Visibility.Collapsed;
        if (!counting) { if (!stays) idleMoved = null; return; }
        bool edits = PendingCount > 0 || TakeForms().Any;
        IdleText.Inlines.Clear();
        string[] parts = T(edits ? "Хранилище скроется через {0}" : "Хранилище закроется через {0}").Split("{0}");
        IdleText.Inlines.AddRange(new Inline[] { new Run(parts[0]), new Bold(new Run(T("{0} с").Replace("{0}", idle.SecondsLeft.ToString(UiCulture)))), new Run(parts[^1]) });
        IdleStay.Content = T(edits ? "Не скрывать" : "Не закрывать");
    }

    private void IdleStayClick(object sender, RoutedEventArgs e)
    {
        if (!idle.Use()) { CheckIdle(); return; }
        idleMoved = null;
        ShowIdleWarning();
        Status.Text = session is null ? "" : T("Хранилище открыто");
    }

    // ----- Closing and hiding -----

    /// <summary>As "Another password" on that screen, with the words of a vault closed by time: only the password opens the copies again.</summary>
    private void CloseDamagedByTime()
    {
        closedAfterMinutes = layout.AutoCloseMinutes;
        RecentPassword.Clear();
        DamagedPasswordClick(this, new RoutedEventArgs());
        (idleWatched, idle.Minutes) = (null, 0);
        Status.Text = T("Хранилище закрыто");
    }

    private void ForgetTypedPassword()
    {
        RecentPassword.Clear();
        openSecret?.Clear(); // The window stays: whoever comes back types the password again.
        keptPassword = null;
        (idleWatched, idle.Minutes) = (null, 0);
    }

    private void CloseByTime()
    {
        if (session is not { } vault || busy) return;
        var edits = TakeEdits();
        var forms = TakeForms(); // Before the windows are closed.
        bool hide = PendingCount > 0 || forms.Any;
        if (edits.Count != PendingCount) return; // A new kind of edit that is not kept here yet would be lost: rather an open vault.
        closedAfterMinutes = layout.AutoCloseMinutes;
        // Windows over this one first. Whoever waits for their answer goes on later and finds no vault here.
        closeOtherWindows();
        LeaveWith(false); LeaveImportWith(false); // "Close vault" may be waiting for the settings or the import: it is answered with "stay", otherwise it would ask about the edits.
        CloseVaultSize();
        CloseSettings();
        if (hide) hiddenVault = new(vault, edits, forms, folderId, draft?.Id, otpOpen);
        welcomePath = System.IO.Path.GetFullPath(vault.FilePath);
        RecentPassword.Clear();
        LeaveVault(hide);
        ForgetTyped(Root);
        idleWatched = null;
        idle.Minutes = 0;
        if (hide) Status.Text = T("Хранилище скрыто");
    }

    private VaultEdits TakeEdits() => new([.. pendingItems], [.. deletedItems], [.. pendingFolders], [.. pendingCodes], [.. restoredVersions], [.. returnedValues], [.. changeOrder], historyForgotten,
        [.. returnedItems], [.. purgedItems], [.. purgedBySetting]);

    private UnfinishedForms TakeForms()
    {
        static string Date(DateOnly? date) => date is { } day ? Expiry.Format(day) : "";
        var row = new CodeFields(OtpAddTitle.Text, OtpAddLogin.Text, OtpAddKey.Text);
        var fields = new CodeFields(OtpDialogTitle.Text, OtpDialogLogin.Text, OtpDialogKey.Text);
        bool window = otpDialog switch
        {
            OtpDialogMode.Add => fields.Any, OtpDialogMode.Rename => otpDialogCode is { } code && (fields.Title != code.Title || fields.Login != code.Login),
            OtpDialogMode.Found or OtpDialogMode.Choose => true, _ => false
        };
        string text = TextField.Text, former = ExpiryOpen ? Date(expiryLines.Count == 0 ? draft?.Expires : expiryLines.Select(line => ExpiryMarks.At(text, line)?.Date).FirstOrDefault(date => date is not null)) : "";
        return new(OtpAdding && row.Any ? row : null,
            window ? new(otpDialog, fields, otpDialogCode, otpFound, OtpChoiceList.ItemsSource as OtpChoice[] ?? []) : null,
            openPrompt is { } prompt && prompt.Window.Value != prompt.Window.Untouched ? (prompt.Again, prompt.Window.Value) : null,
            ExpiryOpen && ExpiryInput.Text != former ? (expiryLines, ExpiryInput.Text) : null,
            draft is { Kind: ItemKind.Login } && oldShown is null && ExpiryField.Text != Date(draft.Expires) && !Expiry.TryParse(ExpiryField.Text, out _) ? ExpiryField.Text : null,
            SettingsChanged ? settingsDraft : null, TakeImportForm());
    }

    /// <summary>The forms come back where they were. Those that need the measures of the window or wait for an answer come after it is drawn.</summary>
    private void ReturnForms(UnfinishedForms forms)
    {
        if (forms.CodeRow is { } row)
        {
            OtpAddClick(this, new RoutedEventArgs());
            (OtpAddTitle.Text, OtpAddLogin.Text, OtpAddKey.Text) = (row.Title, row.Login, row.Key);
        }
        if (forms.CodeWindow is { } window)
        {
            if (window.Mode == OtpDialogMode.Found) ShowFoundCode(window.Found!); else OpenOtpDialog(window.Mode, window.Code);
            (OtpDialogTitle.Text, OtpDialogLogin.Text, OtpDialogKey.Text) = (window.Fields.Title, window.Fields.Login, window.Fields.Key);
            if (window.Mode == OtpDialogMode.Choose) ShowOtpChoices(window.Choices);
        }
        if (forms.Import is { } import) ReturnImportForm(import);
        if (forms.EntryDate is { } date) { ExpiryField.Focus(); ExpiryField.Text = date; ExpiryField.CaretIndex = date.Length; }
        if (forms.Settings is { } choices)
        {
            SettingsClick(this, new RoutedEventArgs());
            Choose(_ => choices);
        }
        if (forms.LineDates is null && forms.FolderName is null) return;
        var vault = session;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (session != vault || busy) return;
            if (forms.LineDates is { } dates)
            {
                if (dates.Lines.Count == 0) ExpiryCalendarClick(this, new RoutedEventArgs()); else OpenLineExpiry(dates.Lines);
                if (ExpiryOpen) { ExpiryInput.Text = dates.Typed; ExpiryInput.CaretIndex = dates.Typed.Length; }
            }
            if (forms.FolderName is { } name) name.Ask(name.Typed);
        });
    }

    /// <summary>Ctrl+Z must not bring back what was in the fields of the closed vault.</summary>
    private static void ForgetTyped(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is TextBox { IsUndoEnabled: true } box) { box.IsUndoEnabled = false; box.IsUndoEnabled = true; }
            ForgetTyped(child);
        }
    }

    /// <summary>"Continue" on the start screen: the vault comes back as it was, with the edits, when the master password is right.</summary>
    private async Task<bool> ResumeVault(string password)
    {
        if (busy || hiddenVault is not { } hidden) return false;
        bool right = false;
        if (!await Run(T("Открываю…"), () => right = hidden.Session.IsMasterPassword(password))) return false;
        if (!right)
        {
            ShowError(T("Неверный главный пароль"));
            FocusWelcomePassword();
            return false;
        }
        hiddenVault = null;
        closedAfterMinutes = 0;
        ShowClosedByTime(); // The menu and the other buttons come back.
        session = hidden.Session;
        EnterWorkspace();
        var edits = hidden.Edits;
        foreach (var (id, item) in edits.Items) pendingItems[id] = item;
        foreach (var (id, item) in edits.Deleted) deletedItems[id] = item;
        foreach (var (id, folder) in edits.Folders) pendingFolders[id] = folder;
        foreach (var (id, code) in edits.Codes) pendingCodes[id] = code;
        foreach (var (id, version) in edits.Restored) restoredVersions[id] = version;
        foreach (var (id, values) in edits.Values) returnedValues[id] = values; // They are no edits of the user: see OwnEdits.
        foreach (var (id, number) in edits.Order) changeOrder[id] = number;
        historyForgotten = edits.HistoryForgotten;
        foreach (var (id, folder) in edits.Returned) returnedItems[id] = folder;
        foreach (var (id, item) in edits.Purged) purgedItems[id] = item;
        purgedBySetting.UnionWith(edits.PurgedBySetting);
        folderId = hidden.FolderId;
        if (hidden.ItemId is { } open && (pendingItems.ContainsKey(open) || GetVisibleItems(session).Concat(BasketNow(session).Select(item => item.Item)).Any(item => item.Id == open))) LoadDraft(session, open);
        RefreshLists();
        ShowDraft();
        if (hidden.Otp) OpenOtpSection();
        UpdateVaultHeader();
        UpdateSaveState();
        Status.Text = T(edits.Count > 0 ? "Хранилище открыто. Правки ещё не сохранены" : "Хранилище открыто");
        ReturnForms(hidden.Forms);
        return true;
    }

    /// <summary>The program is being closed with a hidden vault. Saving needs the password, so the only question is whether to give up the edits and what was typed.</summary>
    private bool MayDropHidden() => hiddenVault is not { } hidden || confirmDropping(T("Закрыть программу?"),
        hidden.Edits.Count == 0 ? T("Введённое, но не добавленное пропадёт.")
            : T("Несохранённые правки ({0}) пропадут. Чтобы их сохранить, вернитесь и введите главный пароль.").Replace("{0}", hidden.Edits.Count.ToString(UiCulture)),
        T("Закрыть без сохранения"), T("Вернуться"));

    /// <summary>The start screen after closing by time. While a vault is hidden, only it can be opened.</summary>
    private void ShowClosedByTime()
    {
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        bool hidden = hiddenVault is not null;
        ClosedNote.Visibility = When(closedAfterMinutes > 0);
        ClosedNoteText.Text = closedAfterMinutes == 0 ? ""
            : T(hidden ? "Хранилище скрыто: вы не пользовались программой {0}" : "Хранилище закрыто: вы не пользовались программой {0}").Replace("{0}", IdleTimeName(closedAfterMinutes));
        RecentEdits.Visibility = When(hidden && hiddenVault!.Edits.Count > 0);
        RecentEdits.Text = hidden ? T("Несохранённые правки ({0}) не пропали").Replace("{0}", hiddenVault!.Edits.Count.ToString(UiCulture)) : "";
        RecentOpenText.Text = T(hidden ? "Продолжить" : "Открыть");
        WelcomeButtons.Visibility = MenuButton.Visibility = When(!hidden);
        OtherRecentList.Visibility = When(!hidden);
        if (!hidden) return;
        OtherRecentTitle.Visibility = RecentLatestBadge.Visibility = RecentRemoveButton.Visibility = Visibility.Collapsed;
        // The edits are here even when the file is not, for example on a flash drive that was taken out.
        RecentPasswordRow.Visibility = Visibility.Visible;
        RecentName.Foreground = TextBrush;
        RecentInfo.Foreground = (System.Windows.Media.Brush)FindResource("Secondary");
        RecentInfo.Text = System.IO.Path.GetDirectoryName(hiddenVault!.Session.FilePath);
        RecentCard.BorderBrush = (System.Windows.Media.Brush)FindResource("Green");
    }

    // ----- The setting -----

    private string IdleTimeName(int minutes) => T(minutes switch { 15 => "15 минут", 60 => "1 час", 480 => "8 часов", 1440 => "24 часа", _ => "Нет" });

    private void AutoCloseRow(StackPanel section, Choices now, Choices set)
    {
        const string name = "Закрывать хранилище, если вы не пользуетесь программой";
        string? hint = set.AutoClose == 0 ? null : T("Через {0} понадобится снова ввести главный пароль").Replace("{0}", IdleTimeName(set.AutoClose));
        Row(section, name, hint, null, Segments("idle", name, IdleWatch.Choices, set.AutoClose, IdleTimeName, minutes => Choose(d => d with { AutoClose = minutes })), set.AutoClose != now.AutoClose);
    }

    // ----- Windows -----

    /// <summary>Previews of attachments, the generator, questions. A dialog of Windows gets "Cancel", or "No" when it has no other way out.</summary>
    private void CloseOtherWindows()
    {
        const int command = 0x0111, ok = 1, cancel = 2, no = 7;
        foreach (nint dialog in SystemDialogs()) PostMessage(dialog, command, GetDlgItem(dialog, cancel) != 0 ? cancel : GetDlgItem(dialog, no) != 0 ? no : ok, 0);
        foreach (var window in OwnedWindows.Cast<Window>().ToArray()) window.Close();
    }

    /// <summary>WPF does not see the mouse and the keys in the dialogs of Windows, so while one is open the last input is asked for.</summary>
    private bool IsSystemDialogUsed()
    {
        if (SystemDialogs().Count == 0) return false;
        var last = new LastInput { Size = Marshal.SizeOf<LastInput>() };
        if (!GetLastInputInfo(ref last) || last.Time == lastSystemInput) return false;
        lastSystemInput = last.Time;
        GetWindowThreadProcessId(GetForegroundWindow(), out int process);
        return process == Environment.ProcessId;
    }

    private static List<nint> SystemDialogs()
    {
        var found = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            var name = new StringBuilder(16);
            if (IsWindowVisible(window) && GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "#32770") found.Add(window);
            return true;
        }, 0);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)] private struct ScreenPoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public int Size; public uint Time; }
    private delegate bool WindowFound(nint window, nint data);

    /// <summary>Milliseconds since Windows started, the time of sleep included.</summary>
    [DllImport("kernel32.dll")] private static extern long GetTickCount64();
    [DllImport("kernel32.dll")] private static extern int GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint place);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput last);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(int thread, WindowFound found, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern nint GetDlgItem(nint window, int id);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, int message, nint what, nint data);
}
