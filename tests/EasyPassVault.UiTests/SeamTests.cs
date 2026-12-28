using System.IO;
using System.Windows;
using System.Windows.Controls;
using EasyPassVault.Core;

/// <summary>Where 1.53 meets the parts made beside it: the basket, closing by time, the import, colours of folders.</summary>
internal static class SeamTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        Passwords(ui);
        Hidden(ui);
        Search(ui);
        ui.Layout = kept;
        ui.Call("UpdateWelcome");
    }

    private static VaultItem Login(VaultSession vault, string title, string password) => new(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, title, "sample-user", password, "https://example.com");
    private static bool Shown(Ui ui, string name) => ui.Control<UIElement>(name).Visibility == Visibility.Visible;

    /// <summary>"Show passwords" reaches the deleted ones; "Show" for one of them never opens another.</summary>
    private static void Passwords(Ui ui)
    {
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        var vault = ui.Create("seam-passwords.kdbx"); var a = Login(vault, "Первая", "Fictional-a"); var b = Login(vault, "Вторая", "Fictional-b"); var c = Login(vault, "Третья", "Fictional-c"); vault.SaveItems([a, b, c]); vault.SaveItem(a with { Password = "Fictional-a2" }); vault.SaveChanges(new() { DeletedItems = [a.Id, b.Id] }, new SaveOptions { Basket = new() });
        ui.Assert(vault.Basket.Count == 2 && vault.Journal.Count(line => line.Version == vault.Version) == 2, "The basket of the test"); ui.Open(vault); ui.Shot("seam-start");
        string Pane() => Ui.Words(ui.Control<StackPanel>("OldEntry")); void Open(string id) { ui.Call("SelectFolder", "basket"); ui.Call("LoadDraft", ui.Session, id); ui.Call("ShowDraft"); ui.Settle(); }
        Open(a.Id); ui.Shot("seam-basket"); ui.Assert(!Pane().Contains("Fictional-a2"), "A deleted password is shown without being asked"); ui.Click(Ui.Button(ui.Control<StackPanel>("OldEntry"), "Показать")); ui.Assert(Pane().Contains("Fictional-a2"), "«Показать» in the basket"); Open(b.Id); ui.Assert(!Pane().Contains("Fictional-b"), "«Показать» of one deleted entry shows another"); ui.Call("ShowItem", c.Id); Open(a.Id); ui.Assert(!Pane().Contains("Fictional-a2"), "The password is still shown after another entry");
        ui.Layout = ui.Layout with { AlwaysShowPasswords = true }; ui.Call("ShowItem", c.Id); Open(a.Id); ui.Assert(Pane().Contains("Fictional-a2"), "«Всегда» does not reach the basket"); ui.Click(Ui.Button(ui.Control<StackPanel>("OldEntry"), "Скрыть")); ui.Assert(!Pane().Contains("Fictional-a2"), "«Скрыть» in the basket"); Open(b.Id); ui.Assert(Pane().Contains("Fictional-b"), "The next deleted entry");

        // The history of a deleted entry: to look at, not to restore; its unsaved neighbours stop nothing.
        Open(a.Id); ui.Call("HistoryClick", null, new RoutedEventArgs()); ui.Shot("seam-basket-history"); var detail = ui.Control<StackPanel>("HistoryDetail"); ui.Assert(!Ui.Inside<Button>(detail).Any(button => button.Content is "Восстановить" or TextBlock { Text: "Вернуть" }), "A deleted entry can be restored from its history"); ui.Call("CloseHistory");
        // Returned and then edited: one edit, one version, and the history goes on.
        ui.Call("ReturnItem", a.Id, null); ui.Call("ShowItem", a.Id); ui.Control<TextBox>("LoginField").Text = "edited"; int was = ui.Session.Version; ui.Save(); ui.Assert(ui.Session.Version == was + 1 && ui.Session.GetHistory(a.Id)[^1] is { IsCurrent: true } now && now.Number == was + 1 && ui.Session.GetHistory(a.Id).Count == 3 && ui.Session.GetItem(a.Id).Login == "edited", "An entry returned from the basket and edited: " + string.Join(" ", ui.Session.GetHistory(a.Id).Select(version => version.Key))); ui.Close();
    }

    /// <summary>A vault hidden by time keeps what the history gave back: it still does not count as an edit of the user.</summary>
    private static void Hidden(Ui ui)
    {
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false, AutoCloseMinutes = 15 }; long time = 1_000_000; var clock = ui.Get("idleClock"); ui.Set("idleClock", (Func<long>)(() => time));
        var vault = ui.Create("seam-hidden.kdbx"); var a = Login(vault, "Первая", "Fictional-1"); vault.SaveItem(a); vault.SaveItem(a with { Password = "Fictional-2" }); vault.SaveItem(a with { Password = "Fictional-3", Login = "third" }); ui.Open(vault); ui.Call("CheckIdle"); ui.Call("ShowItem", a.Id); ui.Settle();
        ItemVersion Version(int number) => ui.Session.GetHistory(a.Id).Single(version => version.Number == number);
        ui.Call("RestoreField", Version(2), 'p'); ui.Assert(ui.Draft!.Password == "Fictional-1", "The field did not come back"); time += 16 * 60_000; ui.Call("CheckIdle"); ui.Settle(); ui.Assert(ui.Get("session") is null && ui.Get("hiddenVault") is not null, "The vault was not hidden"); foreach (string name in new[] { "LoginField", "SiteField", "TextField", "VisiblePassword", "Search" }) ui.Assert(ui.Control<TextBox>(name) is { Text: "", CanUndo: false }, name + " keeps a text of the hidden vault");
        var back = (Task<bool>)ui.Call("ResumeVault", ui.Password)!; ui.Await(back); ui.Assert(back.Result && ui.Draft is { Password: "Fictional-1", Login: "third" } && !ui.Control<TextBox>("LoginField").CanUndo, "The vault did not come back as it was");
        ui.Call("OpenItemHistory", ui.Session, a.Id, "3"); ui.Settle(); ui.Assert(Ui.Button(ui.Control<StackPanel>("HistoryDetail"), "Восстановить").IsEnabled, "A returned value became an edit of the user while the vault was hidden"); ui.Call("CloseHistory");
        ui.Control<TextBox>("LoginField").Text = "typed"; ui.Call("OpenItemHistory", ui.Session, a.Id, "3"); ui.Settle(); ui.Assert(!Ui.Button(ui.Control<StackPanel>("HistoryDetail"), "Восстановить").IsEnabled, "An edit of the user does not stop the restore"); ui.Close(); ui.Set("idleClock", clock);
    }

    private static void Search(Ui ui)
    {
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        var vault = ui.Create("seam-search.kdbx"); static VaultAttachment Pack(string name) => new(name, AttachmentContent.FromBytes(new byte[10])); string top = vault.Folders[1].Id; var a = Login(vault, "Паспорт", "Fictional-1") with { Attachments = [Pack("договор.pdf")] }; var b = Login(vault, "Удалённая", "Fictional-2") with { Attachments = [Pack("договор старый.pdf")] };
        vault.SaveChanges(new() { Items = [a, b], Folders = [new(top, new(vault.Folders[1].DisplayName, vault.Folders[0].Id) { Color = "red" })] }); vault.SaveChanges(new() { DeletedItems = [b.Id] }, new SaveOptions { Basket = new() }); ui.Open(vault); ui.Shot("seam-search-start"); var search = ui.Control<TextBox>("Search"); var list = ui.Control<ListBox>("ItemList");
        search.Text = "договор"; ui.Shot("seam-search"); string drawn = Ui.Drawn(list); ui.Assert(drawn.Contains("договор.pdf") && !drawn.Contains("Удалённая"), "The names of attachments and the basket: " + drawn);
        // The narrow window: the field stays over a found entry, not over a deleted one; Esc and "×" find the way from both.
        ui.Call("SetCompact", true); ui.Call("BackToListClick", null, new RoutedEventArgs()); search.Text = "договор"; ui.Settle(); ui.Call("StepMatch", 1); ui.Shot("seam-strip", 420, 520); ui.Assert(Shown(ui, "ListPane") && Shown(ui, "EditorPane") && !Shown(ui, "ItemList"), "The field over a found entry"); ui.Call("LeaveSearchStrip");
        ui.Call("BackToListClick", null, new RoutedEventArgs()); ui.Call("SelectFolder", "basket"); ui.Shot("seam-basket-list", 420, 520); list.SelectedItem = list.Items.OfType<VaultItem>().Single(); ui.Shot("seam-basket-open", 420, 520); ui.Assert(!Shown(ui, "ListPane") && Shown(ui, "BasketActions") && Shown(ui, "OldBack"), "A deleted entry in the narrow window");
        ui.Assert(ui.Call("FocusSearch") is true && Shown(ui, "ListPane"), "Ctrl+F over a deleted entry"); ui.Shot("seam-basket-find", 420, 520); ui.Assert(ui.Call("LeaveSearchStrip") is true && !Shown(ui, "ListPane") && Shown(ui, "BasketActions"), "Esc over a deleted entry"); ui.Call("BackToListClick", null, new RoutedEventArgs()); ui.Call("SelectFolder", ""); ui.Call("SetCompact", false); ui.Close();
    }
}
