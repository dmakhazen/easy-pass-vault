using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;

/// <summary>Mistakes found by the check of the storage in 1.52: crashes, an attachment replaced by one of the same size, an emptied entry;
/// and by the check of the finished 1.62: names of rows that told passwords, "Opening…" that stayed, a code added twice.</summary>
internal static class FixesTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        Spoken(ui);
        Calendar(ui);
        Contents(ui);
        Emptied(ui);
        Windows(ui);
        Large(ui);
        SameCode(ui);
        ui.Layout = kept;
        ui.Call("UpdateWelcome");
    }

    private static void Calendar(Ui ui)
    {
        var vault = ui.Create("fix-calendar.kdbx"); var entry = new VaultItem(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, "Никогда", "demo") { Expires = new(9999, 12, 31) }; vault.SaveItem(entry);
        ui.Open(vault); ui.Call("ShowItem", entry.Id); ui.Settle(); ui.Click(ui.Control<Button>("ExpiryCalendar")); ui.Shot("fix-calendar");
        var days = ui.Control<Panel>("ExpiryDays").Children.OfType<Button>().ToArray(); ui.Assert(days.Count(day => day.Visibility == Visibility.Visible) is >= 31 and < 42 && days.Where(day => day.Visibility == Visibility.Visible).Any(day => (DateOnly)day.Tag == new DateOnly(9999, 12, 31)), "The days of December 9999");
        foreach (int step in new[] { 1, 1, -1, 1 }) ui.Call("MoveMonth", step); ui.Call("SetLanguage", 1); ui.Call("SetLanguage", 0); ui.Call("CloseExpiry"); ui.Assert(ui.Draft!.Expires == new DateOnly(9999, 12, 31), "The date changed");
        ui.Set("expiryMonth", new DateOnly(1, 1, 1)); ui.Call("ShowMonth"); ui.Call("MoveMonth", -1); // As far back as it goes.
        ui.Set("expiryMonth", new DateOnly(2030, 5, 1)); ui.Call("ShowMonth"); ui.Assert(days.All(day => day.Visibility == Visibility.Visible), "An ordinary month misses days"); ui.Close();
    }

    private static void Contents(Ui ui)
    {
        var vault = ui.Create("fix-contents.kdbx"); static VaultAttachment Key(params byte[] bytes) => new("key.bin", AttachmentContent.FromBytes(bytes));
        var entry = new VaultItem(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, "Ключ") { Attachments = [Key(1, 2, 3)] }; vault.SaveItem(entry); vault.SaveItem(entry with { Attachments = [Key(4, 5, 6)] });
        ui.Open(vault); ui.Call("ShowItem", entry.Id); ui.Settle(); var detail = ui.Control<StackPanel>("HistoryDetail");
        ItemVersion First() => ui.Session.GetHistory(entry.Id).OrderBy(version => version.Number).First(); byte[] Now() => ui.Draft!.Attachments.Single().Content.ReadBytes();
        ui.Call("OpenItemHistory", ui.Session, entry.Id, First().Key); ui.Shot("fix-contents"); ui.Assert(Ui.Button(detail, "Восстановить").IsEnabled && Ui.Words(detail).Contains("key.bin → key.bin (другое содержимое)"), "A replaced file is no difference: " + Ui.Words(detail));
        ui.Click(Ui.Button(detail, "Восстановить")); ui.Assert(Now().SequenceEqual(new byte[] { 1, 2, 3 }), "The former file did not come back"); ui.Call("ChangesClick", ui.Window, new RoutedEventArgs()); ui.Settle(); ui.Assert(Ui.Drawn(ui.Control<Border>("ChangesBox")).Contains("убрано: key.bin") && Ui.Drawn(ui.Control<Border>("ChangesBox")).Contains("добавлено: key.bin"), "The list of edits: " + Ui.Drawn(ui.Control<Border>("ChangesBox"))); ui.Call("CloseChanges");

        // The same file once more is no edit, whichever object it comes from.
        ui.Call("SetAttachments", (object)new[] { Key(4, 5, 6) }); ui.Assert(!ui.Control<Button>("SaveButton").IsEnabled && ui.Get("pendingItems") is System.Collections.ICollection { Count: 0 }, "The same contents are called an edit"); ui.Call("SetAttachments", (object)new[] { Key(9, 9, 9) }); ui.Assert(ui.Control<Button>("SaveButton").IsEnabled, "Other contents of the same length are not an edit");
        ui.Call("OpenItemHistory", ui.Session, entry.Id, First().Key); ui.Assert(!Ui.Button(detail, "Восстановить").IsEnabled && Ui.Words(detail).Contains("Не сохранено: вложения."), "An unsaved replaced file does not stop the restore: " + Ui.Words(detail)); ui.Call("CloseHistory");
        ui.Save(); ui.Assert(ui.Session.GetHistory(entry.Id).Count == 3 && ui.Session.Journal[^1].Fields == "a", "The replaced file made no version"); ui.Close();
    }

    private static void Emptied(Ui ui)
    {
        var vault = ui.Create("fix-empty.kdbx"); VaultItem[] items = [.. new[] { "Важная", "Пустая" }.Select(title => new VaultItem(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, title, "demo", "Fictional", "https://example.com", "заметка"))]; vault.SaveItems(items);
        ui.Open(vault); ui.Call("ShowItem", items[1].Id); ui.Settle(); foreach (string field in new[] { "TitleField", "LoginField", "SiteField", "TextField" }) ui.Control<TextBox>(field).Text = ""; ui.Control<PasswordBox>("PasswordField").Password = "";
        ui.Call("ShowItem", items[0].Id); ui.Control<TextBox>("TextField").Text = "важная правка"; ui.Control<TextBox>("Search").Text = "важ"; var task = (Task<bool>)ui.Call("SaveChanges", [null])!; ui.Await(task); ui.Shot("fix-empty");
        ui.Assert(!task.Result && ui.Control<TextBlock>("FailureReason").Text == "Заполните хотя бы одно поле." && ui.Draft!.Id == items[1].Id && ((System.Collections.ICollection)ui.Get("pendingItems")!).Count == 2, "The emptied entry is not opened: " + ui.Draft!.Title + " " + ui.Control<TextBlock>("FailureReason").Text);
        ui.Call("CloseSaveFailure"); ui.Control<TextBox>("TitleField").Text = "Снова есть"; ui.Save(); ui.Assert(ui.Session.GetItem(items[0].Id).Text == "важная правка" && ui.Session.GetItem(items[1].Id).Title == "Снова есть", "Saving after that"); ui.Close();
    }

    private static void Windows(Ui ui)
    {
        var vault = ui.Create("fix-windows.kdbx"); static VaultAttachment Text(string name, string text) => new(name, AttachmentContent.FromBytes(System.Text.Encoding.UTF8.GetBytes(text)));
        // Half of a surrogate pair in JSON: the text is shown as it is.
        string half = "{\"a\":\"\\ud83d\"}"; foreach (string broken in new[] { half, "{\"a\":\"\ud83d\"}" }) ui.Assert(TextPreview.FromText(broken, json: true) is { Warning: TextPreviewWarning.InvalidJson, ErrorLine: null } shown && shown.Text == broken, "Half of a pair");
        var entry = new VaultItem(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, "С файлами") { Attachments = [Text("a.txt", "вымышленный текст"), Text("half.json", half)] }; vault.SaveItem(entry); ui.Open(vault); ui.Call("ShowItem", entry.Id); ui.Settle();
        var before = ui.Get("showAttachmentWindow"); var opened = new List<Window>(); int closed = 0; ui.Set("showAttachmentWindow", (Action<Window>)(window => { opened.Add(window); window.Closed += (_, _) => closed++; }));
        foreach (var row in ui.Control<ItemsControl>("AttachmentList").ItemsSource.Cast<object>().ToArray()) { ui.Call("PreviewAttachmentClick", new Button { DataContext = row }, new RoutedEventArgs()); System.Threading.SpinWait.SpinUntil(() => { ui.Settle(); return !(bool)ui.Get("busy")!; }, 60_000); ui.Settle(); }
        ui.Assert(opened.Count == 2, "The windows with attachments: " + opened.Count); ui.Assert(ui.Status == "Хранилище открыто", "The status line after a preview: " + ui.Status); opened[0].Close(); ui.Assert(closed == 1 && ((System.Collections.ICollection)ui.Get("attachmentWindows")!).Count == 1, "A window closed by the user is remembered");
        ui.Close(); ui.Assert(closed == 2 && ((System.Collections.ICollection)ui.Get("attachmentWindows")!).Count == 0, "A window with an attachment stays after the vault was closed"); ui.Set("showAttachmentWindow", before);
    }

    private static void Large(Ui ui)
    {
        var vault = ui.Create("fix-large.kdbx"); var items = Enumerable.Range(0, 3000).Select(n => new VaultItem(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, "Запись " + n, "user" + n)).ToArray(); vault.SaveItems(items); for (int n = 0; n < 2; n++) vault.SaveItems(items.Where((_, k) => k % 10 == 0).Select(item => item with { Login = item.Login + n }).ToArray());
        ui.Open(vault); ui.Shot("fix-large"); var effort = new Effort(); ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Settle(); ui.View.UpdateLayout(); bool quick = effort.Under(1200); Console.WriteLine($"The history of a vault with 3000 entries opens in {effort}"); ui.Assert(quick, "The history of a large vault opens slowly"); ui.Call("CloseHistory"); ui.Close();
    }

    /// <summary>
    /// What any program of the same user reads through UI Automation, as a screen reader does. On every screen with a list: no hidden
    /// password, no key of a code, no text of a note in the name of a row, and no name made of a whole record.
    /// </summary>
    private static void Spoken(Ui ui)
    {
        const string now = "Fictional-pass-now", old = "Fictional-pass-old", note = "Fictional note line", key = "JBSWY3DPEHPK3PXP";
        var vault = ui.Create("fix-spoken.kdbx"); string home = vault.Folders[1].Id; var wrong = new SortedSet<string>(); var rows = new HashSet<string>(); int read = 0;
        var mail = new VaultItem(Ui.NewId(), home, ItemKind.Login, "Почта Example", "demo@example.com", old, "https://example.com", note) { Attachments = [new("a.txt", AttachmentContent.FromBytes("demo"u8.ToArray()))], Expires = DateOnly.FromDateTime(DateTime.Today) };
        var file = new VaultItem(Ui.NewId(), home, ItemKind.Text, "Сеть.txt", Text: note); var gone = mail with { Id = Ui.NewId(), Title = "Удалённая", Attachments = [] };
        var input = OtpInput.Parse($"otpauth://totp/Example:demo?secret={key}&issuer=Example"); var code = new OtpCode(Ui.NewId(), "Example", "demo", input.Key);
        vault.SaveChanges(new() { Items = [mail, file, gone], Codes = [new(code.Id, code)] }); vault.SaveChanges(new() { Items = [mail with { Password = now, Login = "new@example.com" }], DeletedItems = [gone.Id] }, new SaveOptions { Basket = new() });

        void Look(DependencyObject from, string where)
        {
            void Say(AutomationPeer peer)
            {
                read++; string kind = peer.GetClassName() + "/" + peer.GetAutomationId(); bool words = peer.GetAutomationControlType() == AutomationControlType.Text;
                foreach (string name in new[] { peer.GetName(), peer.GetHelpText(), peer.GetItemStatus() }.Where(name => name.Length > 0))
                    if (new[] { now, old, key, "JBSW Y3DP" }.Any(name.Contains) || name.Contains(note) && !words || System.Text.RegularExpressions.Regex.IsMatch(name, @"\w+ \{ ?\w* ?=|EasyPassVault\.|^System\.|^(VaultItem|Otp\w+|\w+Row|Change|FolderInfo|FolderHeader|OldFind|ListHeader)$"))
                        wrong.Add($"{where}: {kind}: {(name.Length > 90 ? name[..90] : name)}{(name.Contains(now) || name.Contains(old) ? " … A PASSWORD" : name.Contains(note) ? " … A NOTE" : "")}");
                if (peer.GetClassName() is "ListBoxItem" or "TreeViewItem" or "ItemsControlItem") rows.Add(peer.GetName());
                string value = ""; try { value = (peer.GetPattern(PatternInterface.Value) as IValueProvider)?.Value ?? ""; } catch (InvalidOperationException) { } // A password field does not tell.
                if (new[] { now, old, key }.Any(value.Contains) || System.Text.RegularExpressions.Regex.IsMatch(value, @"\w+ \{ ?\w* ?=")) wrong.Add($"{where}: the value of {kind}");
                if (value.Length > 0 && peer.IsPassword()) wrong.Add($"{where}: a password field tells its value: {kind}");
                peer.ResetChildrenCache(); foreach (var child in peer.GetChildren() ?? []) Say(child);
            }
            if (from is UIElement { Visibility: not Visibility.Visible }) return;
            if (from is UIElement element && UIElementAutomationPeer.CreatePeerForElement(element) is { } own) { Say(own); return; }
            for (int n = 0; n < VisualTreeHelper.GetChildrenCount(from); n++) Look(VisualTreeHelper.GetChild(from, n), where);
        }
        void Screen(string where) { ui.Shot("fix-spoken-" + where); ui.Settle(); ui.View.UpdateLayout(); Look(ui.View, where); }
        void Wait(object? task) { ui.Await((Task)task!); ui.Settle(); }
        var none = new RoutedEventArgs();

        ui.Layout = ui.Layout with { KeepHistory = true, SearchFormerVersions = true, RecentVaults = RecentVaultList.Empty.Touch(vault.FilePath, DateTime.UtcNow).Touch(Path.Combine(ui.Root, "other.kdbx"), DateTime.UtcNow) };
        ui.Call("UpdateWelcome"); ui.Control<PasswordBox>("RecentPassword").Password = now; Screen("start"); ui.Control<PasswordBox>("RecentPassword").Clear();
        ui.Open(vault); ui.Call("ShowItem", mail.Id); Screen("entry"); ui.Call("ShowPasswordClick", null, none); ui.Assert(ui.Control<TextBox>("VisiblePassword").Text == now, "The password is not shown"); ui.Call("ShowPasswordClick", null, none); Screen("password-hidden-again");
        ui.Control<ComboBox>("ItemFolder").IsDropDownOpen = false; ui.Call("SetCompact", true); Screen("compact"); ui.Call("SelectFolder", home); Screen("compact-folder"); ui.Call("SetCompact", false); ui.Call("SelectFolder", "");
        ui.Call("ShowItem", mail.Id); ui.Call("HistoryClick", null, none); Screen("history-of-entry"); ui.Call("CloseHistory"); ui.Call("ShowItem", file.Id); ui.Control<TextBox>("TextField").Text = "другой текст"; ui.Call("HistoryClick", null, none); Screen("history-of-file"); ui.Call("CloseHistory");
        ui.Call("VaultHistoryClick", null, none); Screen("history-of-vault"); ui.Control<TextBox>("HistorySearch").Text = "demo@"; Screen("history-search"); ui.Call("CloseHistory");
        ui.Call("ShowItem", mail.Id); ui.Control<PasswordBox>("PasswordField").Password = now + "-2"; ui.Call("ChangesClick", ui.Window, none); Screen("changes"); ui.Call("CloseChanges"); ui.Call("ClearPending"); ui.Call("ShowItem", mail.Id);
        ui.Control<TextBox>("Search").Text = "demo@"; ui.Settle(); Screen("search"); var list = ui.Control<ListBox>("ItemList"); list.SelectedItem = list.Items.Cast<object>().Last(); Screen("former-version"); ui.Control<TextBox>("Search").Clear();
        ui.Call("SelectFolder", "basket"); Screen("basket"); list.SelectedIndex = 0; Screen("basket-entry"); ui.Call("SelectFolder", "");
        ui.Call("OtpSectionClick", null, none); Screen("codes"); ui.Call("SetCompact", true); Screen("codes-compact"); ui.Call("SetCompact", false); ui.Call("OpenOtpDialog", ((object)ui.Get("otpDialog")!).GetType().GetEnumValues().Cast<object>().Single(mode => mode.ToString() == "ShowKey"), code); Screen("key-hidden"); ui.Call("CloseOtpDialog");
        Wait(ui.Call("ReadOtpPicture", (Func<QrFindings>)(() => new([input, OtpInput.Parse("otpauth://totp/Second:demo?secret=GEZDGNBVGY3TQOJQ&issuer=Second")], null)))); Screen("codes-found"); ui.Call("CloseOtpDialog");
        ui.Call("OtpImportClick", null, none); ui.Call("ReadImportText", $"otpauth://totp/Third:demo?secret=MFRGGZDFMZTWQ2LK&issuer=Third\notpauth://totp/Example:demo?secret={key}&issuer=Example"); Screen("import"); ui.Set("importList", null); ui.Call("CloseOtpImport"); ui.Call("SelectFolder", "");
        ui.Call("SettingsClick", ui.Window, none); Screen("settings"); ui.Call("CloseSettings"); ui.Call("LookClick", ui.Window, none); Screen("look"); ui.Call("CloseLook");
        var versions = (Window)ui.Call("CreateVersionsWindow", vault)!; var page = (FrameworkElement)versions.Content; versions.Content = null; page.Measure(new Size(600, 700)); page.Arrange(new Rect(0, 0, 600, 700)); page.UpdateLayout(); Look(page, "versions"); versions.Close();
        ui.Close();
        ui.Assert(read > 800, "Too little was read: " + read);
        // The rows say what is seen in them.
        foreach (string wanted in new[] { "Почта Example, new@example.com, ", "Сеть.txt", "Личное", "a.txt, Документ", "Example (demo)", "v.3, ", "v.3, Почта Example, ", "В старых версиях · 1", "Почта Example · Старая версия v.2 от ", "Удалённая, " })
            ui.Assert(rows.Any(name => name.StartsWith(wanted, StringComparison.Ordinal)), $"No row says “{wanted}”: " + string.Join(" | ", rows));
        ui.Assert(wrong.Count == 0, $"{wrong.Count} names tell too much:\n" + string.Join("\n", wrong));
        // A log or a message must not get them either.
        foreach (object record in new object[] { mail, new BasketItem(mail, null, 1), new ItemVersion("1", 1, "", default, true, "", mail, []), new FormerFind("1", "1", 1, default, 'n', note), new DiffLine(1, note), input, code })
            ui.Assert(!new[] { old, note, key, "demo@example.com" }.Any(record.ToString()!.Contains), "A record prints its contents: " + record.GetType().Name);
    }

    /// <summary>One key is added once, however it comes; the code that is there stays as it is.</summary>
    private static void SameCode(Ui ui)
    {
        const string key = "JBSWY3DPEHPK3PXP", other = "GEZDGNBVGY3TQOJQ"; var vault = ui.Create("fix-codes.kdbx"); static OtpInput Link(string name, string key) => OtpInput.Parse($"otpauth://totp/{name}:demo?secret={key}&issuer={name}");
        var saved = new OtpCode(Ui.NewId(), "Example", "demo", Link("Example", key).Key); vault.SaveChanges(new() { Codes = [new(saved.Id, saved)] }); ui.Open(vault); ui.Call("OtpSectionClick", null, new RoutedEventArgs());
        var pending = (System.Collections.IDictionary)ui.Get("pendingCodes")!; var main = ui.Control<Button>("OtpDialogMain"); var error = ui.Control<TextBlock>("OtpDialogError");
        void Picture(params OtpInput[] codes) { ui.Await((Task)ui.Call("ReadOtpPicture", (Func<QrFindings>)(() => new(codes, null)))!); ui.Settle(); }
        void Refused(string name, string how) { ui.Settle(); ui.Assert(main.Visibility != Visibility.Visible && error.Visibility == Visibility.Visible && error.Text == $"Этот код уже есть: «{name}». Второй раз он не добавлен" && pending.Count == 0, how + ": " + error.Text); ui.Call("CloseOtpDialog"); }
        // A picture: the same key under another name, against a saved code; then against one that is not saved yet.
        Picture(Link("Example", key)); ui.Shot("fix-code-twice"); Refused("Example (demo)", "The same picture"); Picture(Link("Another", key.ToLowerInvariant())); Refused("Example (demo)", "The same key under another name");
        // By hand and as a link.
        foreach (string typed in new[] { "jbsw y3dp ehpk 3pxp", $"otpauth://totp/X:y?secret={key}&digits=8" }) ui.Assert((string?)ui.Call("AddCode", "Новый", "", typed, null) == "Этот код уже есть: «Example (demo)». Второй раз он не добавлен" && pending.Count == 0, "Typed: " + typed);
        ui.Assert(ui.Call("AddCode", "Второй", "", other, null) is null && pending.Count == 1, "A new key is refused"); ui.Assert((string?)ui.Call("AddCode", "Третий", "", other, null) == "Этот код уже есть: «Второй». Второй раз он не добавлен" && pending.Count == 1, "An unsaved code is added twice");
        // Several in one picture: those that are here are told and cannot be chosen.
        Picture(Link("Example", key), Link("New", "MFRGGZDFMZTWQ2LK")); ui.View.UpdateLayout(); ui.Shot("fix-code-choice"); var choices = ui.Control<ItemsControl>("OtpChoiceList"); string drawn = Ui.Drawn(choices); ui.Assert(drawn.Contains("Example (demo) · Уже есть") && !drawn.Contains("New (demo) · Уже есть"), "The choice: " + drawn);
        var buttons = new List<Button>(); void Walk(DependencyObject at) { if (at is Button button) buttons.Add(button); for (int n = 0; n < VisualTreeHelper.GetChildrenCount(at); n++) Walk(VisualTreeHelper.GetChild(at, n)); } Walk(choices); ui.Assert(buttons.Select(button => button.IsEnabled).SequenceEqual([false, true]), "A code that is here can be chosen");
        ui.Click(buttons[1]); ui.Settle(); ui.Assert(main.Visibility == Visibility.Visible && main.IsEnabled && error.Visibility != Visibility.Visible, "A new code after a refused one"); ui.Click(main); ui.Assert(pending.Count == 2, "The new code was not added");
        ui.Save(); ui.Assert(ui.Session.Codes.Count == 3 && ui.Session.Codes.Single(code => code.Id == saved.Id) is { Title: "Example", Login: "demo" } && ui.Session.Codes.Select(code => code.Key!.ReadText()).Distinct().Count() == 3, "The saved codes"); ui.Close();
    }
}
