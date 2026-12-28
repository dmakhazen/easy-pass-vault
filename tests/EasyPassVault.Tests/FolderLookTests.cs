using System.Text;
using EasyPassVault.Core;

/// <summary>Colours and icons of folders in the vault: what is stored, what is shown, what the journal tells.</summary>
internal static class FolderLookTests
{
    public static void Run(string root, string password)
    {
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        string file = Path.Combine(root, "folder-looks.kdbx");
        using var vault = TestVault.Create(file, password);
        FolderInfo Saved(string name) => vault.Folders.Single(folder => folder.DisplayName == name);
        FolderInfo Shown(string name) => FolderLooks.Resolve(vault.Folders).Single(folder => folder.DisplayName == name);
        FolderState State(string name) => new(name, Saved(name).ParentId!, Saved(name).Color, Saved(name).Icon);
        void Save(params FolderChange[] changes) => vault.SaveChanges(new() { Folders = changes });
        static string Id(int n) => n.ToString("X32");
        string home = Saved("Личное").Id, work = Saved("Работа").Id, top = vault.Folders[0].Id;
        Check(vault.Folders.All(folder => folder.Color is null && folder.Icon is null) && FolderLooks.Resolve(vault.Folders).All(folder => folder is { ShownColor: "none", ShownIcon: "folder" }), "A new vault has folders with a look");
        Check(FolderLooks.Colors.Length == 7 && FolderLooks.Icons.Length == 31 && FolderLooks.Icons.Distinct().Count() == 31, "Not seven colors and thirty icons besides the ordinary one");

        // One save: new folders, a colour, an icon. Every folder is one change.
        int version = vault.Version;
        Save(new(home, State("Личное") with { Color = "orange", Icon = "user" }), new(Id(1), new("Дом", home, null, "house")), new(Id(2), new("Подвал", Id(1))), new(Id(3), new("Сад", home, "none")), new(Id(4), new("Почта", work, "violet", "envelope-simple")));
        Check(vault.Version == version + 1, "One save is one version, whatever the number of folders");
        Check(Saved("Личное") is { Color: "orange", Icon: "user" } && Saved("Дом") is { Color: null, Icon: "house" }, "The look was not saved");
        Check(Shown("Дом").ShownColor == "orange" && Shown("Подвал").ShownColor == "orange" && Shown("Сад").ShownColor == "none" && Shown("Почта").ShownColor == "violet" && Shown("Работа").ShownColor == "none", "Nested folders do not take the color of the one above");
        Check(FolderLooks.WithoutColor(Shown("Личное")) == "none" && FolderLooks.WithoutColor(Shown("Работа")) is null, "Removing a color stores the wrong word");

        // The journal: a new look is an edit, together with a move or another name it is one line.
        Save(new FolderChange(home, State("Личное") with { Color = "blue" }));
        Check(vault.Journal[^1] is { Target: JournalTarget.Folder, Action: JournalAction.Edited, Fields: "c", Title: "Личное" }, "The journal: a color");
        Save(new FolderChange(home, State("Личное") with { Icon = null, Color = null }));
        Check(vault.Journal[^1] is { Action: JournalAction.Edited, Fields: "ci" } && Saved("Личное") is { Color: null, Icon: null } && Shown("Дом").ShownColor == "none", "The look was not taken away");
        Save(new FolderChange(Id(1), State("Дом") with { Icon = "key", ParentId = work, Name = "Дача" }));
        Check(vault.Journal[^1] is { Action: JournalAction.Moved, Fields: "i", Title: "Дача" }, "The journal: moved with a new icon");
        Save(new FolderChange(Id(1), State("Дача") with { Name = "Дом" }));
        Check(vault.Journal[^1] is { Action: JournalAction.Renamed, Fields: "" } && Saved("Дом").Icon == "key", "A new name changed the look");

        // Words of a later version: shown as an ordinary folder, kept by every other edit.
        Save(new FolderChange(home, State("Личное") with { Color = "turquoise", Icon = "rocket" }), new FolderChange(Id(5), new("Внутри", home)));
        Check(Shown("Личное") is { ShownColor: "none", ShownIcon: "folder", Color: "turquoise", Icon: "rocket" } && Shown("Внутри").ShownColor == "none", "An unknown look is not shown as an ordinary one");
        Save(new FolderChange(home, State("Личное") with { Name = "Своё", ParentId = work }));
        Save(new FolderChange(home, State("Своё") with { Color = "red" }));
        vault.SaveChanges(new() { Items = [new(Id(20), home, ItemKind.Text, "demo.txt", Text: "вымысел")] });
        using (var again = VaultSession.Open(file, password))
        {
            var own = again.Folders.Single(folder => folder.Id == home);
            Check(own is { DisplayName: "Своё", Color: "red", Icon: "rocket" }, "An unknown icon was lost, or the look is not in the file");
            Check(again.Folders.Single(folder => folder.Id == Id(4)) is { Color: "violet", Icon: "envelope-simple" }, "Another folder lost its look");

            // The one switch: without looks nothing is read or written, and the file keeps what it has.
            again.HasFolderLooks = false;
            Check(again.Folders.All(folder => folder.Color is null && folder.Icon is null), "Switched off, the looks are still read");
            again.SaveChanges(new() { Folders = [new(home, new("Личное", top, "green", "star"))] });
            Check(again.Journal[^1] is { Action: JournalAction.Moved, Fields: "" }, "Switched off, a look is in the journal");
            again.HasFolderLooks = true;
            Check(again.Folders.Single(folder => folder.Id == home) is { DisplayName: "Личное", Color: "red", Icon: "rocket" }, "Switched off, a look was written or lost");
        }
        string bytes = Encoding.UTF8.GetString(File.ReadAllBytes(file));
        Check(!bytes.Contains("folder-color") && !bytes.Contains("rocket") && !bytes.Contains("envelope-simple"), "The look of a folder is readable without the password");
    }
}
