using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using EasyPassVault.Core;
using KeePassLib;
using KeePassLib.Keys;
using KeePassLib.Serialization;

/// <summary>Where the formats, the themes and 1.53 meet: a file that is only to look at, format v1, the window "Language and appearance", closing by time.</summary>
internal static class LastSeamTests
{
    private static string Id(int n) => n.ToString("X32");

    public static void Run(Ui ui)
    {
        var kept = ui.Layout; var clock = ui.Get("idleClock"); object? path = ui.Get("layoutPath");
        ui.Set("layoutPath", Path.Combine(ui.Root, "seams.json"));
        LookOnly(ui);
        First(ui);
        Themes(ui);
        Licenses(ui);
        ui.Set("idleClock", clock); ui.Set("layoutPath", path); ui.Layout = kept; ui.Call("SetLanguage", 0); ui.Call("SetCompact", false); ui.Call("UpdateWelcome");
        Console.WriteLine("PASS seams: a file to look at, format v1, language and appearance, closing by time, licenses of the downloads");
    }

    private static bool Shown(Ui ui, string name) { for (DependencyObject? at = ui.Control<FrameworkElement>(name); at is not null && at != ui.View; at = LogicalTreeHelper.GetParent(at)) if (at is UIElement { Visibility: not Visibility.Visible }) return false; return true; }
    private static string View(Ui ui) => ui.Get("updateView")!.ToString()!;
    private static int Pending(Ui ui) => (int)ui.Call("get_PendingCount")!;
    private static void Look(Ui ui, string tag) { ui.Call("LookClick", ui.Window, new RoutedEventArgs()); ui.Click(Ui.Inside<ToggleButton>((StackPanel)ui.Get("lookRows")!).Single(button => button.Tag as string == tag)); ui.Call("CloseLook"); ui.Settle(); }

    /// <summary>A vault with history. The number is put in from outside, as a later program would write it; an empty one takes out everything newer than 0.27.</summary>
    private static string Make(Ui ui, string name, string number)
    {
        string file = Path.Combine(ui.Root, name);
        using (var vault = TestVault.Create(file, ui.Password))
        {
            var a = new VaultItem(Id(1), vault.Folders[1].Id, ItemKind.Login, "Почта Example", "former-login", "Demo-first", "https://example.com", "вымысел");
            vault.SaveItems([a, new(Id(2), a.FolderId, ItemKind.Login, "Магазин Demo", "shop", "Demo-shop", "https://shop.example.com", "два")]); vault.SaveItem(a with { Login = "present-login", Password = "Demo-second" });
        }
        var db = new PwDatabase { MasterKey = new CompositeKey() }; db.MasterKey.AddUserKey(new KcpPassword(ui.Password));
        using (var read = File.OpenRead(file)) new KdbxFile(db).Load(read, KdbxFormat.Default, null);
        if (number.Length > 0) db.CustomData.Set("easy-pass-vault:format", number);
        else
        {
            void Clean(KeePassLib.Collections.StringDictionaryEx data) { foreach (string key in data.Select(pair => pair.Key).Where(key => key.StartsWith("easy-pass-vault:")).ToList()) data.Remove(key); }
            Clean(db.CustomData);
            foreach (var entry in db.RootGroup.GetEntries(true)) { Clean(entry.CustomData); entry.History.Clear(); }
            var dated = db.RootGroup.GetEntries(true).Single(entry => entry.Uuid.ToHexString() == Id(1)); dated.Expires = true; dated.ExpiryTime = new DateTime(2099, 5, 6, 12, 0, 0, DateTimeKind.Utc);
        }
        using (var write = File.Create(file)) new KdbxFile(db).Save(write, db.RootGroup, KdbxFormat.Default, null);
        db.Close();
        return file;
    }

    private static void Open(Ui ui, string file)
    {
        if (ui.Get("session") is not null) { ui.Call("ClearPending"); ui.Await((Task)ui.Call("LockVault")!); }
        ui.Set("session", VaultSession.Open(file, ui.Password)); ui.Call("EnterWorkspace"); ui.Call("TellAboutFormat"); ui.Settle();
    }

    private static void LookOnly(Ui ui)
    {
        string file = Make(ui, "newer.kdbx", "3"); byte[] bytes = File.ReadAllBytes(file);
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false, AlwaysShowPasswords = true, SearchFormerVersions = true, EnterOpensFormerVersions = true }; Open(ui, file);
        ui.Call("LookClick", ui.Window, new RoutedEventArgs()); ui.Assert(!(bool)ui.Call("get_LookOpen")!, "“Language and appearance” opens over the question about the format"); ui.Call("LeaveUpdate");
        string Pane() => Ui.Words(ui.Control<StackPanel>("OldEntry"));
        ui.Call("ShowItem", Id(1)); ui.Shot("seams-look-only"); ui.Assert(Pane().Contains("Demo-second"), "«Всегда» does not show the password of a file to look at: " + Pane());
        ui.Click(Ui.Button(ui.Control<StackPanel>("OldEntry"), "Скрыть")); ui.Assert(!Pane().Contains("Demo-second"), "«Скрыть» does not hide it"); ui.Call("ShowItem", Id(2)); ui.Assert(Pane().Contains("Demo-shop"), "the next entry is hidden too");

        // The window chooses its look as ever, and no button that edits comes back with it.
        foreach (string tag in new[] { "look-view0", "look-view1", "look-sort1", "look-sort0" })
        {
            Look(ui, tag); ui.Assert(!Shown(ui, "ListButtons") && !Shown(ui, "AddFolderButton") && !Shown(ui, "FormatButton") && !Shown(ui, "FormatStrip"), "after " + tag + " a button that edits is shown");
        }
        ThemeAudit.Apply("nord"); TextElement.SetForeground(ui.View, ui.Window.Foreground); ui.Shot("seams-look-only-nord"); ThemeAudit.Apply(null); ui.View.ClearValue(TextElement.ForegroundProperty);

        // Search: Ctrl+F, the narrow window, a match in a former version.
        var search = ui.Control<TextBox>("Search"); ui.Call("SetCompact", true); ui.Call("ShowItem", Id(1)); ui.Settle();
        ui.Assert(ui.Call("FocusSearch") is true && Shown(ui, "Search"), "Ctrl+F in a file to look at"); search.Text = "former-login"; ui.Settle();
        for (var limit = DateTime.UtcNow.AddSeconds(60); ui.Get("oldShown") is null && DateTime.UtcNow < limit;) { Thread.Sleep(50); ui.Settle(); ui.Call("StepMatch", 1); ui.Settle(); }
        ui.Shot("seams-look-only-former", 444, 721); ui.Assert(ui.Get("oldShown") is not null && !Shown(ui, "OldRestore"), "a former version is not found, or can be restored");
        ui.Call("OldRestoreClick", ui.Window, new RoutedEventArgs()); search.Clear(); ui.Call("SetCompact", false); ui.Settle();
        ui.Call("ShowItem", Id(1)); ui.Call("HistoryClick", null, new RoutedEventArgs()); ui.Settle(); ui.Shot("seams-look-only-history");
        ui.Assert(!Ui.Inside<Button>(ui.Control<StackPanel>("HistoryDetail")).Select(button => button.Content is TextBlock text ? text.Text : button.Content as string).Any(text => text is "Вернуть" or "Восстановить" or "Отменить правки"), "the history offers an edit"); ui.Call("CloseHistory");
        ui.Call("DropEdits", Id(1)); ui.Assert(Pending(ui) == 0 && bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "a file to look at has an edit");
    }

    private static void First(Ui ui)
    {
        string file = Make(ui, "first.kdbx", ""); long time = 1_000_000; ui.Set("idleClock", (Func<long>)(() => time)); ui.Set("systemDialogUsed", (Func<bool>)(() => false));
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false, AutoCloseMinutes = 15 };
        // Closing by time while the question is on the screen: it is no answer, so the question comes again.
        Open(ui, file); ui.Assert(View(ui) == "Format", "no question"); ui.Call("CheckIdle"); time += 16 * 60_000; ui.Call("CheckIdle"); ui.Settle(); ui.Shot("seams-closed");
        ui.Assert(ui.Get("session") is null && ui.Get("hiddenVault") is null && View(ui) == "Closed" && !Shown(ui, "FormatButton") && !Shown(ui, "FormatStrip"), "closing by time leaves the question about the format");
        Open(ui, file); ui.Assert(View(ui) == "Format", "the closing was taken for an answer"); ui.Call("LeaveUpdate");
        // With an edit, and the window of the appearance open: the edit waits, the window goes away.
        ui.Call("ShowItem", Id(1)); ui.Control<TextBox>("LoginField").Text = "edited-login"; ui.Call("LookClick", ui.Window, new RoutedEventArgs()); ui.Assert((bool)ui.Call("get_LookOpen")!, "the window does not open with a v1");
        ui.Call("CheckIdle"); time += 16 * 60_000; ui.Call("CheckIdle"); ui.Settle(); ui.Assert(ui.Get("session") is null && ui.Get("hiddenVault") is not null && !(bool)ui.Call("get_LookOpen")!, "closing by time with “Language and appearance”");
        var back = (Task<bool>)ui.Call("ResumeVault", ui.Password)!; ui.Await(back); ui.Settle(); ui.Assert(back.Result && ui.Control<TextBox>("LoginField").Text == "edited-login" && Pending(ui) == 1 && Shown(ui, "FormatButton"), "the edit or the button did not come back");
        Look(ui, "look-view0"); ui.Assert(Shown(ui, "FormatStrip") && !Shown(ui, "FormatButton"), "the narrow window has no button for the format"); ui.Shot("seams-first-narrow", 444, 721);
        Look(ui, "look-view1"); ui.Assert(!Shown(ui, "FormatStrip") && Shown(ui, "FormatButton"), "the wide window has no button for the format");
        // Ctrl+Z: only what was typed into this field for this item, before the update and after it.
        ui.Call("ShowItem", Id(2)); ui.Settle(); foreach (string field in new[] { "TitleField", "LoginField", "SiteField", "TextField" }) ui.Assert(!ui.Control<TextBox>(field).CanUndo, "Ctrl+Z of another entry in " + field);
        ui.Call("ShowItem", Id(1)); ui.Await((Task)ui.Call("UpgradeFormat")!); ui.Settle();
        ui.Assert(ui.Session.Format.Number == 2 && ui.Control<TextBox>("ExpiryField").Text == "06.05.2099" && !ui.Control<TextBox>("ExpiryField").CanUndo && Pending(ui) == 0, "after the update Ctrl+Z takes the date out: " + ui.Control<TextBox>("ExpiryField").Text);
        ui.Await((Task)ui.Call("LockVault")!);
    }

    /// <summary>The windows about the formats in every theme: the question, the gray settings, the table with the open format, the header with the button, the newer file.</summary>
    private static void Themes(Ui ui)
    {
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false }; string file = Make(ui, "themes.kdbx", ""), newer = Make(ui, "themes-newer.kdbx", "3");
        void Each(string name, Action open, Action close)
        {
            foreach (var theme in ThemeNames.All)
            {
                ThemeAudit.Apply(theme.Id); ui.Window.UpdateLayout(); TextElement.SetForeground(ui.View, theme.Id == ThemeNames.Default ? System.Windows.Media.Brushes.Black : ui.Window.Foreground);
                open(); ui.Shot("formats/" + name + "-" + theme.Id, 1164, 721); close();
            }
            ThemeAudit.Apply(null); ui.View.ClearValue(TextElement.ForegroundProperty);
        }
        Directory.CreateDirectory(Path.Combine(ui.Root, "formats"));
        Open(ui, file); ui.Call("LeaveUpdate"); ui.Call("ShowItem", Id(1));
        Each("question", () => ui.Call("AskForFormat"), () => ui.Call("LeaveUpdate"));
        Each("header", () => { }, () => { });
        Each("settings", () => ui.Call("SettingsClick", ui.Window, new RoutedEventArgs()), () => ui.Call("CloseSettings"));
        Each("table", () => ui.Call("ShowUpdate", Enum.Parse(ui.Get("updateView")!.GetType(), "Last")), () => ui.Call("LeaveUpdate"));
        Open(ui, newer); ui.Call("LeaveUpdate"); Each("newer", () => ui.Call("ShowUpdate", Enum.Parse(ui.Get("updateView")!.GetType(), "NewerFormat")), () => ui.Call("LeaveUpdate"));
        ui.Await((Task)ui.Call("LockVault")!);
    }

    private static void Licenses(Ui ui)
    {
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false }; Open(ui, Path.Combine(ui.Root, "first.kdbx")); ui.Call("SelectFolder", "otp"); ui.Call("OpenOtpImport"); ui.Settle();
        var opened = new List<Uri>(); var kept = ui.Get("openInBrowser"); ui.Set("openInBrowser", (Action<Uri>)opened.Add);
        foreach (var way in new[] { "MicrosoftCamera", "OpenCvCamera" })
        {
            ui.Set("importWay", Enum.Parse(ui.Get("importWay")!.GetType(), way)); ui.Call("BuildImportCentre"); ui.Settle(); ui.Shot("seams-license-" + way);
            var link = Links(ui.Control<FrameworkElement>("OtpImportOverlay")).Single(link => link.Tag as string == "license"); ui.Assert(new TextRange(link.ContentStart, link.ContentEnd).Text == "Лицензия", "the word of the link"); link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        }
        ui.Assert(opened.Select(uri => uri.AbsoluteUri).SequenceEqual(["https://aka.ms/WinSDKLicenseURL", "https://github.com/opencv/opencv/blob/4.14.0/LICENSE"]), "the links to the licenses: " + string.Join(", ", opened));
        ui.Set("openInBrowser", kept); ui.Call("CloseOtpImport"); ui.Await((Task)ui.Call("LockVault")!);
    }

    private static IEnumerable<Hyperlink> Links(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>()) { if (child is Hyperlink link) yield return link; foreach (var nested in Links(child)) yield return nested; }
    }
}
