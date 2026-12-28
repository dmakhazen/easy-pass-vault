using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>Files with colours and icons of folders in another program and in the storage code of former versions: they open, edit and save them, and the looks stay.</summary>
internal static class FolderLookFileTests
{
    public static void All()
    {
        Test("folder looks: another KDBX program edits the file and keeps them", () =>
        {
            string file = Make("looks-other");
            var db = RawDump.Load(File.ReadAllBytes(file), Samples.Password);
            byte[] saved;
            try
            {
                db.RootGroup.Groups.First().Name = "Renamed elsewhere";
                saved = RawDump.Save(db);
            }
            finally { db.Close(); }
            File.WriteAllBytes(file, saved);
            Same(file, "Renamed elsewhere");
        });
        Test("folder looks: former versions of the program open, edit and save the file and keep them", () =>
        {
            string cores = Path.GetFullPath(Path.Combine(".artifacts", "old-cores"));
            var old = Directory.Exists(cores) ? Directory.GetDirectories(cores).Where(folder => File.Exists(Path.Combine(folder, "EasyPassVault.Core.dll"))).Order(StringComparer.Ordinal).Select(folder => new OldCore(folder)).ToList() : [];
            if (old.Count == 0) { TestParts.Skip("цвета папок в прежних версиях, нет .artifacts/old-cores"); return; }
            // Every opening takes a part of a second on purpose (Argon2id), so the versions go side by side.
            var failed = new System.Collections.Concurrent.ConcurrentBag<string>();
            Parallel.ForEach(old, new ParallelOptions { MaxDegreeOfParallelism = 6 }, core => { try { Edit(core); } catch (Exception ex) { failed.Add(core.Name + ": " + ex.Message); } });
            None(failed, "Former versions");
            Console.WriteLine($"  {old.Count} versions: " + string.Join(" ", old.Select(core => core.Name)));
        });
    }

    private static void Edit(OldCore core)
    {
        string file = Make("looks-" + core.Name);
        dynamic vault = core.Open(file, Samples.Password);
        string folder = "";
        foreach (dynamic one in vault.Folders) if ((string)one.Name == "Личное") folder = one.Id;
        OldCore.Patiently(() => vault.SaveItem(core.Item(new Item(OldCore.NewId(), folder, "Login", "Из старой версии", "demo", "Fictional-old"))));
        string path = vault.FilePath; // Some versions write a new file.
        vault.Dispose();
        Same(path, "Личное");
        using var now = VaultSession.Open(path, Samples.Password);
        Check(now.Items.Any(item => item.Title == "Из старой версии"), core.Name + ": the edit is not there");
    }

    private static string Make(string name)
    {
        string file = Path.Combine(NewFolder(name), "Looks.kdbx");
        using var vault = TestVault.Create(file, Samples.Password);
        string home = vault.Folders[1].Id, work = vault.Folders[2].Id, top = vault.Folders[0].Id;
        Save(vault, new() { Folders = [new(home, new("Личное", top, "orange", "user")), new(work, new("Работа", top, "turquoise", "rocket")), new(OldCore.NewId(), new("Дом", home, "none", "house"))] });
        return file;
    }

    private static void Same(string file, string home)
    {
        using var vault = VaultSession.Open(file, Samples.Password);
        var folders = vault.Folders.ToDictionary(folder => folder.DisplayName);
        Check(folders[home] is { Color: "orange", Icon: "user" } && folders["Работа"] is { Color: "turquoise", Icon: "rocket" } && folders["Дом"] is { Color: "none", Icon: "house" }, "The looks of the folders were changed: " + file);
    }
}
