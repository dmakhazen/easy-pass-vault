using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EasyPassVault.Core;

/// <summary>
/// The rule of the user: Ctrl+Z works only in the field that is being edited, and only for that field. The commands are the ones that
/// Ctrl+Z and Ctrl+Y give. They go to the element that has the keyboard; without a window on the screen nothing can have it, so the
/// element is named.
/// </summary>
internal static class UndoTests
{
    public static void Run(Ui ui)
    {
        var kept = ui.Layout;
        foreach (int seed in new[] { 1, 7 }) UndoStress.Run(ui, seed, 400);
        ui.Layout = new WindowLayout { KeepPastFiles = false, VersionInFileName = false };
        OneField(ui);
        Elsewhere(ui);
        ui.Layout = kept;
        ui.Call("UpdateWelcome");
    }

    /// <summary>What Ctrl+Z (or Ctrl+Y) does when the element has the keyboard. False: nobody took it.</summary>
    private static bool Press(RoutedCommand command, UIElement at)
    {
        if (!command.CanExecute(null, (IInputElement)at)) return false;
        command.Execute(null, (IInputElement)at);
        return true;
    }

    private static VaultItem Login(VaultSession vault, string mark) => new(Ui.NewId(), vault.Folders[1].Id, ItemKind.Login, "Запись " + mark, "login-" + mark, "Fictional-" + mark, "https://" + mark + ".example.com", "заметка " + mark);

    private static void OneField(Ui ui)
    {
        var vault = ui.Create("undo-field.kdbx"); var a = Login(vault, "a"); var b = Login(vault, "b"); vault.SaveChanges(new() { Items = [a, b] });
        ui.Open(vault); ui.Shot("undo-field"); ui.Call("ShowItem", a.Id); ui.Settle();
        TextBox Box(string name) => ui.Control<TextBox>(name);

        // The login first, then the site: Ctrl+Z in the site takes back the site only, however often it is pressed.
        Box("LoginField").Text = "login-typed"; Box("SiteField").Text = "https://typed.example.com";
        ui.Assert(Press(ApplicationCommands.Undo, Box("SiteField")) && ui.Draft is { Site: "https://a.example.com", Login: "login-typed" }, "Ctrl+Z in the site: " + ui.Draft!.Site + " " + ui.Draft.Login);
        for (int n = 0; n < 5; n++) Press(ApplicationCommands.Undo, Box("SiteField")); ui.Assert(ui.Draft is { Site: "https://a.example.com", Login: "login-typed", Title: "Запись a", Text: "заметка a" }, "More Ctrl+Z in the site changed another field");
        ui.Assert(Press(ApplicationCommands.Redo, Box("SiteField")) && ui.Draft is { Site: "https://typed.example.com", Login: "login-typed" }, "Ctrl+Y in the site"); Press(ApplicationCommands.Undo, Box("LoginField")); ui.Assert(ui.Draft is { Site: "https://typed.example.com", Login: "login-a" }, "Ctrl+Z in the login"); Press(ApplicationCommands.Redo, Box("LoginField"));

        // The keyboard is in the list, in the tree, on a button, in a choice: nothing happens.
        ui.Control<TextBox>("Search").Text = "зап"; ui.Control<TextBox>("Search").Clear(); ui.Settle(); var before = ui.Draft; var list = ui.Control<ListBox>("ItemList"); var tree = ui.Control<TreeView>("FolderList");
        foreach (var element in new UIElement[] { list, (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1), tree, (TreeViewItem)tree.Items[0], ui.Control<Button>("SaveButton"), ui.Control<Button>("ShowPassword"), ui.Control<Button>("HistoryButton"), ui.Control<ComboBox>("ItemFolder"), ui.Control<PasswordBox>("PasswordField"), ui.View })
            foreach (var command in new[] { ApplicationCommands.Undo, ApplicationCommands.Redo })
                ui.Assert(!Press(command, element) && ui.Draft == before, $"{command.Name} on {element.GetType().Name} {(element as FrameworkElement)?.Name} did something");

        // A password behind dots; in the search only the query changes.
        ui.Control<PasswordBox>("PasswordField").Password = "Fictional-typed"; ui.Assert(!Press(ApplicationCommands.Undo, ui.Control<PasswordBox>("PasswordField")) && ui.Draft!.Password == "Fictional-typed", "Ctrl+Z in the dots");
        before = ui.Draft; Box("Search").Text = "login"; ui.Settle(); Press(ApplicationCommands.Undo, Box("Search")); Press(ApplicationCommands.Undo, Box("Search")); Press(ApplicationCommands.Redo, Box("Search")); ui.Assert(ui.Draft == before, "Ctrl+Z in the search changed the entry"); Box("Search").Clear();

        // The window does not take the keys by itself either.
        ui.Close();
    }

    private static void Elsewhere(Ui ui)
    {
        var vault = ui.Create("undo-elsewhere.kdbx"); string home = vault.Folders[1].Id;
        var note = new VaultItem(Ui.NewId(), home, ItemKind.Text, "Сроки.txt", Text: "первая [до 01.02.2099]\nвторая [до 03.04.2099]"); var json = new VaultItem(Ui.NewId(), home, ItemKind.Text, "a.json", Text: "{\"a\":1}"); var other = new VaultItem(Ui.NewId(), home, ItemKind.Text, "b.json", Text: "{\"b\":2}");
        var codes = new[] { "Почта", "Банк" }.Select(title => new OtpCode(Ui.NewId(), title + " Example", title + "-login", OtpKey.Parse("GEZDGNBVGY3TQOJQ"))).ToArray();
        vault.SaveItems([note, json, other], codes.Select(code => new OtpChange(code.Id, code)).ToArray()); ui.Open(vault);
        TextBox Box(string name) => ui.Control<TextBox>(name);
        void Fresh(string when, params string[] names) { foreach (string name in names) ui.Assert(!Press(ApplicationCommands.Undo, Box(name)) && !Press(ApplicationCommands.Redo, Box(name)), $"{name}: a former text is there {when}: «{Box(name).Text}»"); }

        // One-time codes: the row for a new code, then the window that renames one code after another.
        ui.Call("OpenOtpSection"); ui.Shot("undo-codes"); ui.Click(ui.Control<Button>("OtpAddButton")); ui.Shot("undo-codes-add"); Box("OtpAddTitle").Text = "Первый"; Box("OtpAddLogin").Text = "первый-логин"; Box("OtpAddKey").Text = "GEZDGNBV";
        Press(ApplicationCommands.Undo, Box("OtpAddLogin")); ui.Assert(Box("OtpAddLogin").Text == "" && Box("OtpAddTitle").Text == "Первый" && Box("OtpAddKey").Text == "GEZDGNBV" && !Press(ApplicationCommands.Undo, Box("OtpAddKey")), "Ctrl+Z in one field of the new code"); ui.Call("CloseOtpAdd"); Fresh("after the row was closed", "OtpAddTitle", "OtpAddLogin", "OtpAddKey");
        var rows = ui.Control<ItemsControl>("OtpList"); foreach (int n in new[] { 0, 1 })
        {
            ui.Set("otpMenuRow", rows.Items[n]); ui.Call("OtpRenameClick", null, new RoutedEventArgs()); ui.Shot("undo-codes-rename-" + n); string title = Box("OtpDialogTitle").Text, login = Box("OtpDialogLogin").Text; ui.Assert(title.EndsWith("Example"), "The window for renaming is not open"); Fresh("of another code", "OtpDialogTitle", "OtpDialogLogin", "OtpDialogKey");
            Box("OtpDialogTitle").Text = "typed"; Box("OtpDialogLogin").Text = "typed-login"; Press(ApplicationCommands.Undo, Box("OtpDialogTitle")); ui.Assert(Box("OtpDialogTitle").Text == title && Box("OtpDialogLogin").Text == "typed-login", "Ctrl+Z in the title of the code changed the login"); ui.Call("CloseOtpDialog"); Fresh("after the window was closed", "OtpDialogTitle", "OtpDialogLogin");
        }

        // The date of one line, then of another.
        ui.Call("ShowItem", note.Id); ui.Shot("undo-dates"); foreach (int caret in new[] { 2, 30 }) { Box("TextField").CaretIndex = caret; ui.Click(ui.Control<Button>("ExpiryButton")); ui.Shot("undo-date-" + caret); string date = Box("ExpiryInput").Text; Fresh("of another line", "ExpiryInput"); Box("ExpiryInput").Text = "05.06.2098"; ui.Assert(Press(ApplicationCommands.Undo, Box("ExpiryInput")) && Box("ExpiryInput").Text == date && ui.Draft!.Text == note.Text, "Ctrl+Z in the date changed the text"); ui.Call("CloseExpiry"); }

        // The search in the history of the vault and in a JSON text: only their own query; the entry stays.
        ui.Call("VaultHistoryClick", null, new RoutedEventArgs()); ui.Shot("undo-history"); var draft = ui.Draft; Box("HistorySearch").Text = "сроки"; ui.Settle(); Press(ApplicationCommands.Undo, Box("HistorySearch")); ui.Assert(Box("HistorySearch").Text == "" && ui.Draft == draft, "Ctrl+Z in the search of the history"); ui.Call("CloseHistory");
        foreach (var item in new[] { json, other }) { ui.Call("ShowItem", item.Id); ui.Call("SetJsonView", true); ui.Shot("undo-" + item.Title); var view = ui.Window.FindName("JsonView"); var query = (TextBox)view.GetType().GetProperty("Query", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(view)!; var body = (TextBox)view.GetType().GetProperty("Body", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(view)!; ui.Assert(!Press(ApplicationCommands.Undo, body), "Ctrl+Z in the shown JSON"); query.Text = "a"; Press(ApplicationCommands.Undo, query); ui.Assert(ui.Draft!.Text == item.Text && !body.Text.Contains(item == json ? "\"b\"" : "\"a\""), "Ctrl+Z in the search of the JSON"); }
        ui.Close();
    }
}
