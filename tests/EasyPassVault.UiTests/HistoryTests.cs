using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EasyPassVault.Core;

/// <summary>One save is one version: the number in the header and the groups in the history of the vault (window-one-save-version.html).</summary>
internal static class HistoryTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        Groups(ui);
        Mixed(ui);
        ui.Layout = kept;
        ui.Call("UpdateWelcome");
    }

    private static object[] Rows(Ui ui) => ui.Control<ListBox>("HistoryList").Items.Cast<object>().ToArray();
    private static T Of<T>(object row, string name) => (T)row.GetType().GetProperty(name)!.GetValue(row)!;
    private static string Shown(Ui ui) => string.Join(" / ", Rows(ui).Select(row => (Of<bool>(row, "First") ? "v." + Of<int>(row, "Number") + " " : "") + Of<string>(row, "Title") + (Of<int>(row, "More") > 0 ? " +" + Of<int>(row, "More") : "")));
    private static string Drawn(Ui ui, object row) => Ui.Words((DependencyObject)ui.Call("BuildVaultRow", row)!);
    private static void OpenVaultHistory(Ui ui) { if (!(bool)ui.Get("vaultHistoryOpen")!) ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Settle(); }

    private static void Groups(Ui ui)
    {
        var vault = ui.Create("one-save.kdbx"); string home = vault.Folders[1].Id;
        VaultItem Item(string title, ItemKind kind = ItemKind.Login) => new(Ui.NewId(), home, kind, title, kind == ItemKind.Login ? "demo" : "", kind == ItemKind.Login ? "Fictional-1" : "", Text: "текст");
        var mail = Item("Почта Example"); var net = Item("Домашняя сеть.txt", ItemKind.Text); var bank = Item("Банк Demo"); var shop = Item("Магазин Demo"); var router = Item("Роутер.txt", ItemKind.Text); var site = Item("Старый хостинг"); var last = Item("Сервер Demo");
        vault.SaveChanges(new() { Items = [mail, net, bank, shop, router, site, last] }); // v.2: seven things
        vault.SaveItem(bank with { Password = "Fictional-2" });                            // v.3
        ui.Open(vault);
        string Badge() => ((string)ui.Control<Button>("VersionBadge").Content).Replace("\u200E", "");
        ui.Assert(Badge() == "v.3", "The number: " + Badge());

        // Three edits, a new folder and a deletion: +1, whatever their number is.
        ui.Call("AddFolder", "Серверы", vault.Folders[0].Id); ui.Assert(Badge() == "v.3 → v.4", "One edit: " + Badge());
        ui.Call("ShowItem", mail.Id); ui.Control<TextBox>("LoginField").Text = "new@example.com"; ui.Call("ShowItem", net.Id); ui.Control<TextBox>("TextField").Text = "Роутер: demo-router"; ui.Call("ShowItem", site.Id); ui.Call("DeleteOpenItem"); ui.Call("ShowItem", mail.Id);
        ui.Assert(Badge() == "v.3 → v.4" && ui.Control<TextBlock>("SaveState").Text.StartsWith("Не сохранено правок: 4"), "Four edits: " + Badge() + " " + ui.Control<TextBlock>("SaveState").Text); ui.Shot("version-before");
        ui.Call("HistoryClick", null, new RoutedEventArgs()); ui.Assert(Ui.Drawn(ui.Control<ListBox>("HistoryList")).Contains("станет v.4, продолжит v.2") || Of<string>(Rows(ui)[0], "What") == "станет v.4, продолжит v.2", "The unsaved row: " + Of<string>(Rows(ui)[0], "What")); ui.Call("CloseHistory");
        ui.Save(); ui.Assert(Badge() == "v.4" && ui.Status.StartsWith("Сохранено и проверено: v.4"), "After the save: " + Badge() + " " + ui.Status); ui.Shot("version-after");

        // Everything of a save together; the number and the date only once; more than five rows are folded.
        OpenVaultHistory(ui); ui.Shot("history-groups"); var list = ui.Control<ListBox>("HistoryList"); var detail = ui.Control<StackPanel>("HistoryDetail");
        ui.Assert(Shown(ui) == "v.4 Серверы / Почта Example / Домашняя сеть.txt / Старый хостинг / v.3 Банк Demo / v.2 Почта Example / Домашняя сеть.txt / Банк Demo / Магазин Demo +3", "The groups: " + Shown(ui));
        var rows = Rows(ui);
        ui.Assert(Drawn(ui, rows[0]).StartsWith("v.4|Серверы|создана папка|") && Drawn(ui, rows[1]).StartsWith("|Почта Example|изменён логин|") && Ui.Inside<TextBlock>((DependencyObject)ui.Call("BuildVaultRow", rows[1])!).Last().Visibility == Visibility.Hidden && Drawn(ui, rows[8]).EndsWith("Показать ещё 3") && !Of<bool>(rows[0], "Line") && Of<bool>(rows[4], "Line") && Of<bool>(rows[5], "Line") && !Of<bool>(rows[6], "Line"), "The rows: " + string.Join(" # ", rows.Select(row => Drawn(ui, row))));
        list.SelectedItem = rows[1]; ui.Settle(); ui.Assert(Ui.Words(detail).Contains("Почта Example|v.4 · ") && Ui.Words(detail).Contains("demo → new@example.com"), "What changed: " + Ui.Words(detail));

        // "Show 3 more": with the mouse and with the keyboard; the chosen row stays.
        list.SelectedItem = rows[8]; ui.Settle(); var button = Ui.Inside<Button>((DependencyObject)ui.Call("BuildVaultRow", rows[8])!).Single(); ui.Click(button); ui.Settle(); ui.Shot("history-unfolded");
        ui.Assert(Shown(ui).EndsWith("v.2 Почта Example / Домашняя сеть.txt / Банк Demo / Магазин Demo / Роутер.txt / Старый хостинг / Сервер Demo") && Of<string>(list.SelectedItem, "Title") == "Магазин Demo", "Unfolded: " + Shown(ui));
        ui.Call("CloseHistory"); OpenVaultHistory(ui); ui.Assert(Shown(ui).EndsWith("Магазин Demo +3"), "Folded again after closing: " + Shown(ui)); list.SelectedItem = Rows(ui)[8]; var key = new KeyEventArgs(Keyboard.PrimaryDevice, new OffscreenSource(), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent }; ui.Call("HistoryListKeyDown", list, key); ui.Assert(key.Handled && Rows(ui).Length == 12, "Enter on the last row: " + Rows(ui).Length);

        // The search shows every matching row, the number is at the first one that is seen.
        ui.Call("CloseHistory"); OpenVaultHistory(ui); ui.Control<TextBox>("HistorySearch").Text = "demo"; ui.Settle(); ui.Shot("history-groups-search");
        ui.Assert(Shown(ui) == "v.4 Домашняя сеть.txt / v.3 Банк Demo / v.2 Почта Example / Банк Demo / Магазин Demo / Старый хостинг / Сервер Demo" && ui.Control<TextBlock>("HistoryCount").Text == "найдено: 7", "The search: " + Shown(ui) + " " + ui.Control<TextBlock>("HistoryCount").Text); ui.Control<TextBox>("HistorySearch").Clear();

        // Several items have the number 2: each goes back to its own version; the branches do not mix.
        ui.Call("SetCompact", true); ui.Shot("history-groups-compact", 420, 520); ui.Call("SetCompact", false);
        var second = Rows(ui).First(row => Of<string>(row, "Title") == "Домашняя сеть.txt" && Of<int>(row, "Number") == 2); list.SelectedItem = second; ui.Settle(); ui.Click(Ui.Button(detail, "Восстановить")); ui.Assert(ui.Draft is { Title: "Домашняя сеть.txt", Text: "текст" } && ui.Session.GetItem(mail.Id).Login == "new@example.com", "Another item with the same number came back"); ui.Save();
        ui.Assert(Badge() == "v.5" && ui.Session.GetHistory(net.Id)[^1].Key == "2" && ui.Session.GetHistory(mail.Id)[^1].Key == "4", "The versions after the switch"); OpenVaultHistory(ui); ui.Assert(Shown(ui).StartsWith("v.5 Домашняя сеть.txt / v.4 Серверы"), "The switch in the history: " + Shown(ui));

        // A failed save and no edits change nothing; the same order after opening again; the history deleted together with an edit.
        string before = Shown(ui); ui.Call("CloseHistory"); ui.Close(); ui.Open(VaultSession.Open(Path.Combine(ui.Root, "one-save.kdbx"), ui.Password)); OpenVaultHistory(ui); ui.Assert(Shown(ui) == before, "Another order after opening again: " + Shown(ui)); ui.Call("CloseHistory");
        ui.Call("ForgetHistory"); ui.Call("ShowItem", mail.Id); ui.Control<TextBox>("SiteField").Text = "https://example.com"; ui.Assert(Badge() == "v.5 → v.6", "Deleting the history with an edit: " + Badge()); ui.Save(); OpenVaultHistory(ui); ui.Shot("history-forgotten");
        ui.Assert(Shown(ui).StartsWith("v.6 История записей и файлов / Почта Example / v.5 Домашняя сеть.txt"), "After deleting the history: " + Shown(ui)); list.SelectedItem = Rows(ui).First(row => Of<int>(row, "Number") == 2 && Of<string>(row, "Title") == "Почта Example"); ui.Settle(); ui.Assert(Ui.Words(detail).Contains("удалена вместе с остальными прежними версиями"), "A deleted version: " + Ui.Words(detail));
        for (int language = 1; language < 10; language++) { ui.Call("SetLanguage", language); ui.Shot("history-groups-" + language); ui.Assert(!Drawn(ui, Rows(ui).Last()).Contains("Показать"), "Not translated: " + language); } ui.Call("SetLanguage", 0); ui.Close();
    }

    /// <summary>A vault of 1.52, where every changed thing had a number of its own: nothing is joined afterwards.</summary>
    private static void Mixed(Ui ui)
    {
        string file = Path.Combine(ui.Root, "mixed.kdbx"); File.Copy(Path.Combine("tests", "samples", "1.52-full.epvsample"), file);
        var vault = VaultSession.Open(file, "Fictional-sample-password-482!"); int was = vault.Version; var numbers = vault.Journal.Select(line => line.Version).ToArray();
        ui.Assert(numbers.Length > 5 && numbers.Distinct().Count() == numbers.Length, "The sample is not of the former kind");
        ui.Open(vault); foreach (var item in vault.Items.Where(item => item.Kind == ItemKind.Login).Take(2).ToArray()) { ui.Call("ShowItem", item.Id); ui.Control<TextBox>("SiteField").Text = "https://changed.example.com"; }
        ui.Save(); ui.Assert(ui.Session.Version == was + 1, $"v.{was} → v.{ui.Session.Version}"); OpenVaultHistory(ui); ui.Shot("history-mixed");
        var rows = Rows(ui); ui.Assert(Of<int>(rows[0], "Number") == was + 1 && !Of<bool>(rows[1], "First") && Of<int>(rows[1], "Number") == was + 1 && rows.Skip(2).Where(row => Of<int>(row, "Number") > 0).All(row => Of<bool>(row, "First")) && rows.Skip(2).Where(row => Of<int>(row, "Number") > 0 && !Of<bool>(row, "Partly")).Select(row => Of<int>(row, "Number")).Intersect(numbers).Count() == numbers.Length, "The former numbers: " + Shown(ui));
        ui.Call("CloseHistory"); ui.Close();
    }
}
