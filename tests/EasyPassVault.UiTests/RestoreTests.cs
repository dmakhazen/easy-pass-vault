using System.IO;
using System.Windows;
using System.Windows.Controls;
using EasyPassVault.Core;

/// <summary>Nothing the user typed or attached is lost: Ctrl+Z after another entry, a restore over unsaved edits, two attachments of one name.</summary>
internal static class RestoreTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        Undo(ui);
        Blocked(ui);
        Files(ui);
        ui.Layout = kept;
        ui.Call("UpdateWelcome");
    }

    private static VaultItem Login(VaultSession vault, string title, string mark) =>
        new(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, title, "login-" + mark, "Fictional-" + mark, $"https://{mark}.example.com", "заметка " + mark);

    private static void Undo(Ui ui)
    {
        string[] fields = ["TitleField", "LoginField", "SiteField", "TextField", "ExpiryField", "VisiblePassword"];
        TextBox Box(string name) => ui.Control<TextBox>(name);
        void Nothing(string when) { foreach (string name in fields) ui.Assert(!Box(name).CanUndo && !Box(name).CanRedo, $"Ctrl+Z in {name} {when}"); }
        var vault = ui.Create("restore-undo.kdbx");
        var a = Login(vault, "А Example", "a") with { Expires = new(2030, 1, 2) };
        var b = Login(vault, "Б Example", "b") with { Expires = new(2031, 3, 4) };
        vault.SaveChanges(new() { Items = [a, b] });
        ui.Open(vault); ui.Shot("restore-start");

        // The fields have to be laid out: a text box keeps former texts only then.
        ui.Call("ShowItem", a.Id); ui.Shot("restore-a"); Nothing("after the entry was opened");
        Box("LoginField").Text = "typed"; ui.Assert(Box("LoginField").CanUndo, "Ctrl+Z does not work at all");
        ui.Call("ShowItem", b.Id); ui.Settle(); Nothing("after another entry was opened");
        ui.Assert(!Box("LoginField").Undo() && !Box("LoginField").Redo() && Box("LoginField").Text == "login-b" && ui.Draft!.Login == "login-b", "The login of another entry came");

        // Inside one entry it works as before, also after a change of the language and of the view.
        ui.Call("ShowItem", a.Id); ui.Settle(); Box("TextField").Text = "первая правка";
        ui.Call("SetLanguage", 1); ui.Call("SetLanguage", 0); ui.Call("SetCompact", true); ui.Call("SetCompact", false); ui.Settle();
        ui.Assert(Box("TextField").Undo() && Box("TextField").Text == "заметка a" && Box("TextField").Redo() && Box("TextField").Text == "первая правка", "Undo inside one entry: " + Box("TextField").Text);

        // A shown password: Ctrl+Z used to empty it.
        var show = ui.Control<Button>("ShowPassword");
        ui.Click(show); ui.Settle(); ui.Assert(Box("VisiblePassword") is { Text: "Fictional-a", CanUndo: false }, "Ctrl+Z empties the shown password");
        Box("VisiblePassword").Text = "Fictional-new"; ui.Assert(Box("VisiblePassword").Undo() && ui.Draft!.Password == "Fictional-a", "The typed password cannot be taken back");
        ui.Click(show); ui.Click(show); ui.Assert(!Box("VisiblePassword").CanUndo && Box("VisiblePassword").Text == "Fictional-a", "The password after hiding and showing again"); ui.Click(show);

        // Codes and the search: nothing of the closed vault stays, also in a vault with the same entries.
        foreach (string name in new[] { "Search", "OtpSearch", "HistorySearch" }) { Box(name).Text = "demo " + name; Box(name).Clear(); }
        ui.Close();
        foreach (string name in fields.Concat(["Search", "OtpSearch", "HistorySearch", "OtpAddTitle", "OtpAddLogin", "OtpDialogTitle", "OtpDialogLogin", "ExpiryInput"]))
            ui.Assert(!Box(name).CanUndo && !Box(name).CanRedo && Box(name).Text == "", $"{name} keeps a text of the closed vault: «{Box(name).Text}»");
        ui.Open(VaultSession.Open(Path.Combine(ui.Root, "restore-undo.kdbx"), ui.Password)); ui.Call("ShowItem", a.Id); ui.Settle(); Nothing("after the vault was opened again");
        ui.Close();
    }

    private static void Blocked(Ui ui)
    {
        var vault = ui.Create("restore-blocked.kdbx"); // v.1
        string work = vault.Folders.Single(folder => folder.DisplayName == "Работа").Id;
        var mail = Login(vault, "Почта Example", "one"); vault.SaveItem(mail);                            // v.2
        var second = mail with { Login = "login-two", Password = "Fictional-two" }; vault.SaveItem(second); // v.3
        var third = second with { Text = "третья" }; vault.SaveItem(third);                                 // v.4
        var bank = Login(vault, "Банк Demo", "bank"); vault.SaveItem(bank);                                 // v.5
        ui.Open(vault);
        var detail = ui.Control<StackPanel>("HistoryDetail");
        ItemVersion Version(int number) => ui.Session.GetHistory(mail.Id).Single(version => version.Number == number);
        void OpenHistory(int number) { ui.Call("OpenItemHistory", ui.Session, mail.Id, number.ToString()); ui.Settle(); }
        Button Restore() => Ui.Button(detail, "Восстановить");
        IEnumerable<Button> Back() => Ui.Inside<Button>(detail).Where(button => button.Content is TextBlock { Text: "Вернуть" });
        const string Say = "Сначала сохраните или отмените правки.";

        // An own edit stops the whole version and every field; the words name the fields.
        ui.Call("ShowItem", mail.Id); ui.Settle(); ui.Control<PasswordBox>("PasswordField").Password = "Fictional-typed"; ui.Control<TextBox>("SiteField").Text = "https://typed.example.com";
        OpenHistory(2); ui.Shot("restore-blocked");
        ui.Assert(!Restore().IsEnabled && Back().Count() >= 2 && Back().All(button => !button.IsEnabled) && Ui.Words(detail).Contains("Не сохранено: пароль, сайт. " + Say) && Restore().ToolTip is "Сначала сохраните или отмените правки", "Not stopped: " + Ui.Words(detail));
        ui.Call("SetCompact", true); ui.Shot("restore-blocked-compact"); ui.Call("SetCompact", false);
        ui.Call("RestoreVersion", Version(2)); ui.Assert(ui.Draft!.Password == "Fictional-typed" && ui.Status.Contains("Не сохранено"), "A restore replaced an unsaved password");
        ui.Call("RestoreField", Version(2), 'l'); ui.Assert(ui.Draft!.Login == "login-two", "A field was returned over unsaved edits");
        for (int language = 1; language < 10; language++) { ui.Call("SetLanguage", language); ui.Shot("restore-blocked-" + language); ui.Assert(!Ui.Words(detail).Contains("Не сохранено") && !Ui.Words(detail).Contains("{0}"), "Not translated: " + language); }
        ui.Call("SetLanguage", 0); ui.Settle();

        // The version that is in the file stays available: it only gives up the edit.
        OpenHistory(4); ui.Assert(Restore().IsEnabled && !Ui.Words(detail).Contains(Say), "The version of the file is stopped: " + Ui.Words(detail));

        // The history of the vault: the same words; another entry is not stopped, and its edits survive "Отменить правки".
        ui.Call("CloseHistory"); ui.Call("ShowItem", bank.Id); ui.Settle(); ui.Control<TextBox>("LoginField").Text = "bank-typed";
        ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Settle();
        var list = ui.Control<ListBox>("HistoryList");
        void Pick(string id, int number) { list.SelectedItem = list.Items.Cast<object>().Single(row => row.GetType().GetProperty("Version")!.GetValue(row) is ItemVersion version && version.Number == number && (string)row.GetType().GetProperty("Id")!.GetValue(row)! == id); ui.Settle(); }
        Pick(mail.Id, 2); ui.Shot("restore-blocked-vault");
        ui.Assert(!Restore().IsEnabled && Ui.Words(detail).Contains("Не сохранено: пароль, сайт. " + Say), "Not stopped in the history of the vault: " + Ui.Words(detail));
        ui.Click(Ui.Button(detail, "Отменить правки"));
        ui.Assert(ui.Status == "Правки отменены. В полях то же, что в файле хранилища" && Restore().IsEnabled && !Ui.Words(detail).Contains(Say) && ui.Draft is { Login: "bank-typed" }, "After the edits were given up: " + ui.Status);
        ui.Assert(((System.Collections.IDictionary)ui.Get("pendingItems")!).Count == 1, "The edit of another entry went away too");
        ui.Click(Restore()); ui.Settle(); ui.Assert(ui.Draft is { Login: "login-one", Password: "Fictional-one", Site: "https://one.example.com" }, "Not restored");

        // Returned values are not an edit: another version or another field may come next, until something is typed over them.
        OpenHistory(3); ui.Assert(Restore().IsEnabled, "Returned values stop the next restore"); ui.Click(Restore()); ui.Settle(); ui.Assert(ui.Draft is { Login: "login-two", Text: "заметка one" }, "The second restore");
        ui.Call("RevertClick", null, new RoutedEventArgs()); OpenHistory(2);
        ui.Call("RestoreField", Version(2), 'l'); ui.Call("RestoreField", Version(2), 'p'); ui.Assert(ui.Draft is { Login: "login-one", Password: "Fictional-one", Text: "третья" }, "Two fields one after another");
        ui.Assert(!ui.Control<TextBox>("LoginField").CanUndo, "Ctrl+Z after a restore");
        ui.Call("CloseHistory"); ui.Control<TextBox>("LoginField").Text = "typed-over"; OpenHistory(3); ui.Assert(!Restore().IsEnabled && Ui.Words(detail).Contains("Не сохранено: логин. "), "A typed value over a returned one: " + Ui.Words(detail));
        ui.Click(Ui.Button(detail, "Отменить правки")); ui.Assert(ui.Draft == ui.Session.GetItem(mail.Id) with { Attachments = ui.Draft!.Attachments }, "The entry is not as in the file");

        // Another folder is not in the way and stays; an attachment is.
        ui.Call("CloseHistory"); ui.Control<ComboBox>("ItemFolder").SelectedItem = ui.Control<ComboBox>("ItemFolder").Items.Cast<FolderInfo>().Single(folder => folder.Id == work);
        OpenHistory(2); ui.Assert(Restore().IsEnabled, "A move stops the restore"); ui.Click(Restore()); ui.Settle(); ui.Assert(ui.Draft!.FolderId == work && ui.Draft.Login == "login-one", "The move is lost");
        ui.Call("RevertClick", null, new RoutedEventArgs());
        string added = Path.Combine(ui.Root, "added.txt"); File.WriteAllText(added, "вымышленный файл"); ui.Await((Task)ui.Call("AddAttachmentFiles", (object)new[] { added })!); ui.Settle();
        ui.Assert(ui.Draft!.Attachments.Count == 1, "The attachment was not added"); OpenHistory(2); ui.Assert(!Restore().IsEnabled && Ui.Words(detail).Contains("Не сохранено: вложения. "), "A new attachment does not stop the restore: " + Ui.Words(detail));

        // After "Save" the edit is a version itself, so nothing is in the way.
        ui.Save(); ui.Settle(); OpenHistory(2); ui.Assert(Restore().IsEnabled, "Stopped after saving: " + Ui.Words(detail)); ui.Call("CloseHistory");

        // A former version found by the search.
        ui.Control<TextBox>("Search").Text = "login-one"; ui.Settle();
        var found = ui.Control<ListBox>("ItemList"); System.Threading.SpinWait.SpinUntil(() => { ui.Settle(); return found.Items.Cast<object>().Any(row => row.GetType().Name == "OldFind"); }, 60_000);
        ui.Call("ShowItem", mail.Id); ui.Settle(); ui.Control<TextBox>("TextField").Text = "правка в заметке"; ui.Control<TextBox>("Search").Text = "login-one";
        System.Threading.SpinWait.SpinUntil(() => { ui.Settle(); return found.Items.Cast<object>().Any(row => row.GetType().Name == "OldFind"); }, 60_000);
        found.SelectedItem = found.Items.Cast<object>().First(row => row.GetType().Name == "OldFind"); ui.Shot("restore-blocked-found");
        var blocked = ui.Control<StackPanel>("OldBlocked"); var restore = ui.Control<Button>("OldRestore");
        ui.Assert(!restore.IsEnabled && Ui.Words(blocked).Contains("Не сохранено: заметка. " + Say), "Not stopped in the found version: " + Ui.Words(blocked));
        ui.Call("SetCompact", true); ui.Shot("restore-blocked-found-compact"); ui.Call("SetCompact", false);
        ui.Click(Ui.Button(blocked, "Отменить правки")); ui.Settle(); ui.Assert(restore.IsEnabled && blocked.Children.Count == 0 && ui.Control<ScrollViewer>("OldScroll").Visibility == Visibility.Visible, "The found version after the edits were given up");
        ui.Click(restore); ui.Assert(ui.Draft!.Login == "login-one", "The found version was not restored");
        ui.Close();
    }

    private static void Files(Ui ui)
    {
        var vault = ui.Create("restore-files.kdbx");
        static VaultAttachment Made(string name, int size, byte fill) { var bytes = new byte[size]; Array.Fill(bytes, fill); return new(name, AttachmentContent.FromBytes(bytes)); }
        var item = Login(vault, "Договор Example", "doc") with { Attachments = [Made("doc.pdf", 500_000, 1)] };
        vault.SaveItem(item); vault.SaveItem(item with { Attachments = [Made("doc.pdf", 3_000_000, 2)] });
        string Sizes(VaultItem of) => string.Join(" ", of.Attachments.Select(file => file.Name + "=" + file.Size));
        ItemVersion First() => ui.Session.GetHistory(item.Id).Where(version => !version.IsCurrent).OrderBy(version => version.Number).First();
        const string Both = "doc (2).pdf=3000000 doc.pdf=500000";
        ui.Open(vault);
        foreach (string way in new[] { "entry", "field", "vault", "found" })
        {
            ui.Call("ShowItem", item.Id); ui.Settle();
            switch (way)
            {
                case "entry": ui.Call("OpenItemHistory", ui.Session, item.Id, First().Key); ui.Click(Ui.Button(ui.Control<StackPanel>("HistoryDetail"), "Восстановить")); break;
                case "field": ui.Call("OpenItemHistory", ui.Session, item.Id, First().Key); ui.Call("RestoreField", First(), 'a'); ui.Call("CloseHistory"); break;
                case "vault":
                    ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Settle(); var list = ui.Control<ListBox>("HistoryList");
                    list.SelectedItem = list.Items.Cast<object>().Single(row => row.GetType().GetProperty("Version")!.GetValue(row) is ItemVersion version && version.Key == First().Key); ui.Settle(); ui.Click(Ui.Button(ui.Control<StackPanel>("HistoryDetail"), "Восстановить")); break;
                default: ui.Set("oldVersion", First()); ui.Call("OldRestoreClick", null, new RoutedEventArgs()); break;
            }
            ui.Assert(Sizes(ui.Draft!) == Both && ui.Status.EndsWith("Нынешние вложения с такими же именами оставлены, их новые имена: doc (2).pdf"), $"A present attachment is lost ({way}): {Sizes(ui.Draft!)} {ui.Status}");
            if (way == "entry") ui.Shot("restore-both-files");
            if (way != "found") ui.Call("RevertClick", null, new RoutedEventArgs());
        }
        ui.Save(); ui.Assert(Sizes(ui.Session.GetItem(item.Id)) == Both, "After saving: " + Sizes(ui.Session.GetItem(item.Id)));
        ui.Close();
        using (var again = VaultSession.Open(Path.Combine(ui.Root, "restore-files.kdbx"), ui.Password)) ui.Assert(Sizes(again.GetItem(item.Id)) == Both, "In the file: " + Sizes(again.GetItem(item.Id)));
    }
}
