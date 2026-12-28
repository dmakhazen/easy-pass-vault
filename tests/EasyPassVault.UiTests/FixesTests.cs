using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using EasyPassVault.Core;

/// <summary>Mistakes found by the check of the storage in 1.52: crashes, an attachment replaced by one of the same size, an emptied entry.</summary>
internal static class FixesTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        Calendar(ui);
        Contents(ui);
        Emptied(ui);
        Windows(ui);
        Large(ui);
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
        ui.Assert(opened.Count == 2, "The windows with attachments: " + opened.Count); opened[0].Close(); ui.Assert(closed == 1 && ((System.Collections.ICollection)ui.Get("attachmentWindows")!).Count == 1, "A window closed by the user is remembered");
        ui.Close(); ui.Assert(closed == 2 && ((System.Collections.ICollection)ui.Get("attachmentWindows")!).Count == 0, "A window with an attachment stays after the vault was closed"); ui.Set("showAttachmentWindow", before);
    }

    private static void Large(Ui ui)
    {
        var vault = ui.Create("fix-large.kdbx"); var items = Enumerable.Range(0, 3000).Select(n => new VaultItem(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, "Запись " + n, "user" + n)).ToArray(); vault.SaveItems(items); for (int n = 0; n < 2; n++) vault.SaveItems(items.Where((_, k) => k % 10 == 0).Select(item => item with { Login = item.Login + n }).ToArray());
        ui.Open(vault); ui.Shot("fix-large"); var effort = new Effort(); ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Settle(); ui.View.UpdateLayout(); bool quick = effort.Under(1200); Console.WriteLine($"The history of a vault with 3000 entries opens in {effort}"); ui.Assert(quick, "The history of a large vault opens slowly"); ui.Call("CloseHistory"); ui.Close();
    }
}
