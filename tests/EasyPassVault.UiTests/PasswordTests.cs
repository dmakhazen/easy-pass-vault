using System.IO;
using System.Windows;
using System.Windows.Controls;
using EasyPassVault.Core;

/// <summary>"Show passwords: always / on click" in the settings.</summary>
internal static class PasswordTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        ui.Assert(!new WindowLayout().AlwaysShowPasswords, "Passwords are shown without being asked");
        var vault = ui.Create("passwords.kdbx"); string home = vault.Folders[1].Id;
        var mail = new VaultItem(Ui.NewId(), home, ItemKind.Login, "Почта Example", "sample@example.com", "Fictional-old"); var bank = new VaultItem(Ui.NewId(), home, ItemKind.Login, "Банк Demo", "bank", "Fictional-bank");
        vault.SaveChanges(new() { Items = [mail, bank, new(Ui.NewId(), home, ItemKind.Text, "Файл.txt", Text: "текст")] }); vault.SaveItem(mail with { Password = "Fictional-now", Login = "new@example.com" }); vault.SaveItem(bank with { Password = "Fictional-bank-2" });
        ui.Open(vault);
        var visible = ui.Control<TextBox>("VisiblePassword"); var hidden = ui.Control<PasswordBox>("PasswordField"); var toggle = ui.Control<Button>("ShowPassword"); var detail = ui.Control<StackPanel>("HistoryDetail");
        void Now(bool shown, string password, string when) { ui.Settle(); ui.Assert((visible.Visibility == Visibility.Visible) == shown && (hidden.Visibility == Visibility.Visible) == !shown && hidden.Password == password && visible.Text == (shown ? password : "") && (string)toggle.Content == (shown ? "Скрыть" : "Показать"), $"{when}: shown {visible.Visibility}, «{toggle.Content}»"); }
        void Choose(string tag) { ui.Call("SettingsClick", ui.Window, new RoutedEventArgs()); ui.Settle(); var row = Ui.Inside<System.Windows.Controls.Primitives.ButtonBase>(ui.Control<StackPanel>("SettingsRows")).Single(button => button.Tag as string == tag); row.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }

        // On click, as always.
        ui.Call("ShowItem", mail.Id); Now(false, "Fictional-now", "By default"); ui.Click(toggle); Now(true, "Fictional-now", "«Показать»"); ui.Call("ShowItem", bank.Id); Now(false, "Fictional-bank-2", "Another entry");

        // Always: at once, without a question; "Hide" counts until another entry.
        Choose("passwords0"); ui.Shot("passwords-settings"); string words = Ui.Words(ui.Control<StackPanel>("SettingsRows")); ui.Assert(words.Contains("Безопасность|") && words.Contains("Показывать пароли|Пароль виден сразу, когда вы открываете запись"), "The setting: " + words);
        ui.Click(ui.Control<Button>("SettingsApply")); ui.Assert(ui.Layout.AlwaysShowPasswords && ui.Control<Grid>("SettingsDialogLayer").Visibility == Visibility.Collapsed, "Not applied, or a question was asked"); ui.Click(ui.Control<Button>("SettingsCancel"));
        Now(true, "Fictional-bank-2", "The open entry after the setting"); ui.Call("ShowItem", mail.Id); Now(true, "Fictional-now", "Another entry"); ui.Shot("passwords-always");
        ui.Click(toggle); Now(false, "Fictional-now", "«Скрыть»"); ui.Call("SetLanguage", 1); ui.Call("SetLanguage", 0); ui.Call("SetCompact", true); ui.Call("SetCompact", false); Now(false, "Fictional-now", "Hidden, the same entry"); ui.Call("ShowItem", bank.Id); Now(true, "Fictional-bank-2", "The next entry after «Скрыть»");
        ui.Assert(!visible.CanUndo, "Ctrl+Z empties a password that is shown at once");
        visible.Text = "Fictional-typed"; ui.Call("RefreshLists"); ui.Call("ShowDraft"); Now(true, "Fictional-typed", "An unsaved password"); ui.Assert(ui.Draft!.Password == "Fictional-typed" && ui.Control<TextBlock>("WasPassword").Text.Contains("Fictional-bank-2") && visible.Undo() && ui.Draft.Password == "Fictional-bank-2", "The typed password or its undo"); visible.Text = "Fictional-typed";

        // The list of edits, the comparison, the whole version, the history of the vault, a found former version.
        ui.Call("ChangesClick", ui.Window, new RoutedEventArgs()); ui.Settle(); ui.Shot("passwords-changes"); string changes = Ui.Drawn(ui.Control<Border>("ChangesBox")); ui.Assert(changes.Contains("Fictional-bank-2") && changes.Contains("Fictional-typed"), "The list of edits: " + changes); ui.Call("CloseChanges");
        ui.Call("RevertClick", null, new RoutedEventArgs()); ui.Call("ShowItem", mail.Id); ui.Call("HistoryClick", null, new RoutedEventArgs()); ui.Shot("passwords-history"); ui.Assert(Ui.Words(detail).Contains("Fictional-old → Fictional-now"), "The comparison: " + Ui.Words(detail));
        ui.Click(Ui.Button(detail, "Скрыть")); ui.Assert(!Ui.Words(detail).Contains("Fictional"), "«Скрыть» in the history"); var list = ui.Control<ListBox>("HistoryList"); int at = list.SelectedIndex; list.SelectedIndex = at == 0 ? 1 : 0; list.SelectedIndex = at; ui.Assert(!Ui.Words(detail).Contains("Fictional"), "Another version of the same entry shows the password again");
        ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Settle(); void Pick(string title) { list.SelectedItem = list.Items.Cast<object>().First(row => (string)row.GetType().GetProperty("Title")!.GetValue(row)! == title); ui.Settle(); }
        Pick("Почта Example"); ui.Assert(Ui.Words(detail).Contains("Fictional-old → Fictional-now"), "The history of the vault: " + Ui.Words(detail)); ui.Click(Ui.Button(detail, "Скрыть")); Pick("Банк Demo"); ui.Assert(Ui.Words(detail).Contains("Fictional-bank"), "Another entry in the history of the vault"); ui.Call("CloseHistory");
        ui.Control<TextBox>("Search").Text = "sample@"; ui.Settle(); var rows = ui.Control<ListBox>("ItemList"); rows.SelectedItem = rows.Items.Cast<object>().Last(); ui.Settle(); ui.Assert(Ui.Words(ui.Control<StackPanel>("OldEntry")).Contains("Fictional-old"), "The found former version: " + Ui.Words(ui.Control<StackPanel>("OldEntry"))); ui.Control<TextBox>("Search").Clear();

        // The closed vault and the start screen: the master password stays hidden.
        ui.Close(); ui.Assert(visible.Text == "" && hidden.Password == "" && ui.Control<FrameworkElement>("RecentPassword") is PasswordBox, "A password stayed after closing");
        ui.Open(VaultSession.Open(Path.Combine(ui.Root, "passwords.kdbx"), ui.Password)); ui.Call("ShowItem", mail.Id); Now(true, "Fictional-now", "The setting after opening again");
        Choose("passwords1"); ui.Click(ui.Control<Button>("SettingsApply")); ui.Click(ui.Control<Button>("SettingsCancel")); Now(false, "Fictional-now", "Back to «По кнопке»");
        for (int language = 1; language < 10; language++) { ui.Call("SetLanguage", language); ui.Call("SettingsClick", ui.Window, new RoutedEventArgs()); ui.Settle(); ui.Control<ScrollViewer>("SettingsScroll").ScrollToEnd(); ui.Shot("passwords-language-" + language, 420, 640); ui.Click(ui.Control<Button>("SettingsCancel")); }
        ui.Call("SetLanguage", 0); ui.Close();
        ui.Layout = kept; ui.Call("UpdateWelcome");
    }
}
