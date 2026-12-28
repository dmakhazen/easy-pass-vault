using System.Security.AccessControl;
using System.Security.Principal;
using EasyPassVault.Core;

/// <summary>Where a new vault is kept, and what is told when a vault is opened for the first time.</summary>
internal static class FirstOpeningTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception("First opening: " + message); }

    public static void Steps(string root)
    {
        VaultFeatures present = VaultFeatures.All, former = VaultFeatures.None;
        foreach (var (layout, features, steps, files) in new[]
        {
            (new WindowLayout(), present, "Save Files Copy Anywhere Ready", 3), (new WindowLayout(), former, "Save Copy Anywhere Look", 0),
            (new WindowLayout { PastFiles = 10 }, present, "Save Files Copy Anywhere Ready", 10), (new WindowLayout { VersionInFileName = false }, present, "Save Copy Anywhere Ready", 0), (new WindowLayout { KeepPastFiles = false }, present, "Save Copy Anywhere Ready", 0),
            (new WindowLayout { KeepCopy = true, CopyFolder = "E:\\Copies" }, present, "Save Files Anywhere Ready", 3), (new WindowLayout { KeepCopy = true, CopyFolder = "E:\\Copies" }, former, "Save Anywhere Look", 0),
            (new WindowLayout { KeepHistory = false }, present, "Save Files Copy Anywhere Ready", 3), (new WindowLayout { BasketDays = 0 }, present, "Save Files Copy Anywhere Ready", 3), (new WindowLayout { KeepHistory = false, BasketDays = 0 }, present, "Save Files Copy Anywhere Look", 3)
        })
        {
            var now = Introduction.For(layout, features);
            Check(string.Join(' ', now.Steps) == steps && now.PastFiles == files && now.History == (features.History && layout.KeepHistory) && now.Basket == (features.Basket && layout.BasketDays != 0) && now.FolderColours == features.FolderLooks, $"{steps}: {now}, {string.Join(' ', now.Steps)}");
        }

        // The mark: only the number of the root folder, the latest first, the oldest go.
        string Id(int n) => n.ToString("X32"); var marked = new WindowLayout();
        for (int n = 1; n <= WindowLayout.MaxIntroducedVaults + 5; n++) marked = marked.WithIntroduced(Id(n));
        Check(marked.IntroducedVaults.Split(' ').Length == WindowLayout.MaxIntroducedVaults && !marked.IsIntroduced(Id(5)) && marked.IsIntroduced(Id(6)) && marked.IsIntroduced(Id(105)) && marked.WithIntroduced(Id(50)).IntroducedVaults.Split(' ').Length == WindowLayout.MaxIntroducedVaults, "the number of marks");
        string file = Path.Combine(root, "introduced-" + WindowLayout.FileName);
        Check(WindowLayoutStore.Save(file, marked) && WindowLayoutStore.Load(file) == marked && !new WindowLayout().IsIntroduced(""), "the marks are not kept");
        foreach (string damaged in new[] { "null", "\"" + Id(7) + "  C:\\\\Demo\\\\demo.kdbx " + Id(7) + " 12\"" })
        {
            File.WriteAllText(file, "{ \"IntroducedVaults\": " + damaged + " }"); string left = WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)).IntroducedVaults;
            Check(left == (damaged == "null" ? "" : Id(7)), "damaged marks: " + left);
        }
    }

    public static void Folder(string root)
    {
        string path = Directory.CreateDirectory(Path.Combine(root, "new-vault")).FullName;
        foreach (string name in new[] { "Demo.kdbx", "Work_v7.kdbx", "Notes.txt" }) File.WriteAllText(Path.Combine(path, name), "made up");
        string[] before = Directory.GetFileSystemEntries(path); var folder = NewVaultFolder.Read(path);
        foreach (var (typed, problem, file) in new[]
        {
            ("Personal", NewVaultProblem.None, "Personal"), (" Личное 2026.kdbx ", NewVaultProblem.None, "Личное 2026"), ("Personal_v3", NewVaultProblem.None, "Personal"), ("Notes", NewVaultProblem.None, "Notes"), ("a.b", NewVaultProblem.None, "a.b"),
            ("demo", NewVaultProblem.Taken, ""), ("WORK", NewVaultProblem.Taken, ""), ("work_v1", NewVaultProblem.Taken, ""), ("", NewVaultProblem.NoName, ""), ("  ", NewVaultProblem.NoName, ""), (".kdbx", NewVaultProblem.NoName, ""),
            ("a:b", NewVaultProblem.BadCharacters, ""), ("..\\Demo", NewVaultProblem.BadCharacters, ""), ("a|b", NewVaultProblem.BadCharacters, ""), ("con", NewVaultProblem.BadName, ""), ("LPT1.x", NewVaultProblem.BadName, ""), ("a\tb", NewVaultProblem.BadName, ""), (new string('a', 101), NewVaultProblem.BadName, "")
        })
        {
            Check(folder.Check(typed) == problem, $"“{typed}”: {folder.Check(typed)}");
            if (problem == NewVaultProblem.None) Check(folder.PathFor(typed, true) == Path.Combine(path, file + "_v1.kdbx") && folder.PathFor(typed, false) == Path.Combine(path, file + ".kdbx"), $"“{typed}”: {folder.PathFor(typed, true)}");
        }
        Check(NewVaultFolder.Read(Path.Combine(path, "gone")).Check("") == NewVaultProblem.NoFolder, "a folder that is not there");
        // Windows is asked for the right, and nothing is written for that.
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny); var directory = new DirectoryInfo(path);
        var rights = directory.GetAccessControl(); rights.AddAccessRule(rule); directory.SetAccessControl(rights);
        try { Check(NewVaultFolder.Read(path).Check("Personal") == NewVaultProblem.NoAccess, "a folder that cannot be written to"); }
        finally { rights.RemoveAccessRule(rule); directory.SetAccessControl(rights); }
        Check(NewVaultFolder.Read(path).Check("Personal") == NewVaultProblem.None && Directory.GetFileSystemEntries(path).SequenceEqual(before), "looking at the folder has changed it");
    }
}
