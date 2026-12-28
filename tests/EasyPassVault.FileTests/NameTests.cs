using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>Names of files: whatever lies next to the vault and was not made by the program stays byte for byte.</summary>
internal static class NameTests
{
    /// <summary>Contents of files written before 1.47: without the marks the program finds its own files by.</summary>
    private static byte[] Unmarked(string text) => Samples.All.First(s => s.Name == (text == "" ? "0.27-full" : text)).Bytes;
    // The same vault after a save of 1.44 to 1.46: with the number inside, which makes it a v2, and still without the marks of 1.47.
    private static byte[] Numbered(int version)
    {
        var db = RawDump.Load(Unmarked(""), Samples.Password);
        try { db.CustomData.Set("easy-pass-vault:version", version.ToString(System.Globalization.CultureInfo.InvariantCulture)); return RawDump.Save(db); } finally { db.Close(); }
    }

    private sealed class Guarded(string folder)
    {
        private readonly Dictionary<string, byte[]> files = Directory.GetFiles(folder).ToDictionary(file => file, File.ReadAllBytes);
        public void Except(string file) => files.Remove(file);
        public void Check(string when) { foreach (var (file, bytes) in files) Run.Check(File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes), $"{when}: {Path.GetFileName(file)} was changed or deleted: {Names(folder)}"); }
    }

    private static void Edit(VaultSession vault, string value, bool inName = false, int past = 3)
    {
        var item = vault.Items.First(item => item.Kind == ItemKind.Login && item.HasPassword);
        Save(vault, new() { Items = [vault.GetItem(item.Id) with { Login = value }] }, inName, past);
    }

    public static void All()
    {
        foreach (bool inName in new[] { false, true })
        {
            string mode = inName ? ", the version in names" : "";
            Test("names: a whole series of dated files from before the marks, the last one is used for months" + mode, () =>
            {
                string folder = NewFolder("series-" + inName);
                foreach (int n in Enumerable.Range(1, 7)) File.WriteAllBytes(Path.Combine(folder, $"Personal_2026-11-{n:00}_v{n}.kdbx"), Numbered(n));
                File.WriteAllBytes(Path.Combine(folder, "Personal-2026-10-30.kdbx"), Unmarked("0.18-full")); // "Save dated version" of 0.18.
                File.WriteAllText(Path.Combine(folder, "Personal-export.txt"), "вымысел");
                string last = Path.Combine(folder, "Personal_2026-11-07_v7.kdbx"); byte[] original = File.ReadAllBytes(last);
                var guarded = new Guarded(folder); if (!inName) guarded.Except(last); // Without the setting it is the open vault itself.
                string open = last;
                for (int n = 1; n <= 8; n++)
                {
                    using var vault = VaultSession.Open(open, Samples.Password);
                    Check(vault.FindMain() is null && vault.NewerVersionPath is null && vault.Version == 6 + n, $"Save {n}: V{vault.Version}, newer: {vault.NewerVersionPath}");
                    Edit(vault, "n" + n, inName); open = vault.FilePath;
                    guarded.Check("Save " + n);
                    if (n == 1 && !inName) Check(File.ReadAllBytes(Path.Combine(folder, "Personal_v7.kdbx")).AsSpan().SequenceEqual(original), "The file from before the update is not kept: " + Names(folder));
                }
                using (var vault = VaultSession.Open(open, Samples.Password)) Check(vault.Version == 15 && vault.GetItem(vault.Items.First(item => item.Kind == ItemKind.Login && item.HasPassword).Id).Login == "n8", "The last contents");
                // Without the numbers in names the contents from before the marks are in Personal_v7.kdbx: they are never deleted and not counted.
                Check(Directory.GetFiles(folder).Length == 9 + 3 + 1 && (inName || File.ReadAllBytes(Path.Combine(folder, "Personal_v7.kdbx")).AsSpan().SequenceEqual(original)), "Three past files besides those of the user: " + Names(folder));
            });
            Test("names: the same series of 0.27 stays v1 for months, then the format is updated" + mode, () =>
            {
                string folder = NewFolder("series-v1-" + inName);
                foreach (int n in Enumerable.Range(1, 7)) File.WriteAllBytes(Path.Combine(folder, $"Personal_2026-11-{n:00}_v{n}.kdbx"), Unmarked(""));
                string last = Path.Combine(folder, "Personal_2026-11-07_v7.kdbx"); var guarded = new Guarded(folder); guarded.Except(last);
                for (int n = 1; n <= 5; n++)
                {
                    using var vault = VaultSession.Open(last, Samples.Password); Check(vault.CanUpgrade && vault.FindMain() is null, $"Save {n}: v{vault.Format.Number}");
                    Edit(vault, "n" + n, inName); guarded.Check("Save " + n); Check(vault.FilePath == last && Directory.GetFiles(folder).Length == 7, $"Save {n} in v1 made another file: " + Names(folder));
                }
                byte[] former = File.ReadAllBytes(last); string open;
                using (var vault = VaultSession.Open(last, Samples.Password))
                {
                    string kept = vault.FormerFormatPath; vault.Upgrade(new(), new() { VersionInName = inName, PastFiles = 3 }); open = vault.FilePath;
                    Check(open == last && vault.Format.Number == 2 && File.ReadAllBytes(kept).AsSpan().SequenceEqual(former) && Directory.GetFiles(folder).Length == 8, "The update: " + Names(folder)); guarded = new Guarded(folder); guarded.Except(last);
                }
                for (int n = 6; n <= 13; n++) { using var vault = VaultSession.Open(open, Samples.Password); Check(vault.FindMain() is null && vault.NewerVersionPath is null, $"Save {n} in v2 is not of the newest file"); Edit(vault, "n" + n, inName); open = vault.FilePath; guarded.Check("Save " + n); }
                using (var vault = VaultSession.Open(open, Samples.Password)) Check(vault.GetItem(vault.Items.First(item => item.Kind == ItemKind.Login && item.HasPassword).Id).Login == "n13", "The last contents");
                Console.WriteLine($"  after the update, by name {inName}: " + Names(folder));
            });
            Test("names: wallet_v2.kdbx chosen by the user, next to wallet.kdbx and others" + mode, () =>
            {
                string folder = NewFolder("wallet-" + inName);
                foreach (string name in new[] { "wallet.kdbx", "wallet_v1.kdbx", "wallet_v3.kdbx", "wallet_v2 (2).kdbx", "Wallet_2026-01-01_v1.kdbx", "wallet_v2.kdbx.bak", "wallet_v02.kdbx", "other_v3.kdbx" }) File.WriteAllText(Path.Combine(folder, name), "файл пользователя " + name);
                string file = Path.Combine(folder, "wallet_v2.kdbx"); File.WriteAllBytes(file, Numbered(2));
                var guarded = new Guarded(folder); if (!inName) guarded.Except(file);
                using var vault = VaultSession.Open(file, Samples.Password);
                for (int n = 1; n <= 6; n++) { Edit(vault, "n" + n, inName); guarded.Check("Save " + n); }
                Check(inName || vault.FilePath == file, "The vault got another name: " + vault.FilePath);
            });
        }
        Test("names: a vault copied under other names and into another folder never deletes files of the first one", () =>
        {
            string folder = NewFolder("copied"), elsewhere = NewFolder("copied-elsewhere"), file = Path.Combine(folder, "Personal.kdbx"); File.WriteAllBytes(file, Numbered(2));
            using (var vault = VaultSession.Open(file, Samples.Password)) for (int n = 1; n <= 4; n++) Edit(vault, "first" + n);
            var guarded = new Guarded(folder);
            foreach (string name in new[] { "Копия.kdbx", "Personal - Copy.kdbx", "Personal (2).kdbx" })
            {
                string copy = Path.Combine(folder, name); File.Copy(file, copy);
                using var vault = VaultSession.Open(copy, Samples.Password);
                Check(vault.FindMain() is null, name + " is taken for a past file");
                for (int n = 1; n <= 3; n++) { Edit(vault, "copy" + n, past: 1); guarded.Check(name); }
            }
            foreach (string source in Directory.GetFiles(folder, "Personal*.kdbx")) File.Copy(source, Path.Combine(elsewhere, Path.GetFileName(source)));
            using (var moved = VaultSession.Open(Path.Combine(elsewhere, "Personal.kdbx"), Samples.Password)) for (int n = 1; n <= 5; n++) Edit(moved, "moved" + n, past: 1);
            guarded.Check("The vault moved into another folder");
        });
        Test("names: the settings of 0.27 are read, a damaged settings file does not touch the vault", () =>
        {
            string folder = NewFolder("settings"), file = Path.Combine(folder, WindowLayout.FileName);
            File.WriteAllText(file, """{"Left":10,"Top":20,"Width":1180,"Height":760,"Compact":true,"FoldersWidth":220,"ListWidth":310,"FolderSort":1,"ItemSort":1,"RecentVaults":[{"Path":"C:\\demo\\Personal_2026-11-07_v7.kdbx","OpenedUtc":"2026-11-07T10:00:00Z"}],"Generator":{"Length":24}}""");
            var old = WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080));
            Check(old is { Compact: true, KeepPastFiles: true, PastFiles: 3, KeepHistory: true, VersionInFileName: true, KeepCopy: false } && old.RecentVaults is [{ Version: 0 }] && old.Generator.Length == 24, "The settings of 0.27: " + old);
            foreach (string bad in new[] { "", "{", "null", "[]", "{\"Copies\":null,\"RecentVaults\":7,\"Generator\":null}", new string('\0', 500) }) { File.WriteAllText(file, bad); Check(WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)) is { KeepPastFiles: true, VersionInFileName: true }, "Damaged settings: " + bad); }
            File.WriteAllText(file, """{"VersionInFileName":false,"KeepPastFiles":true,"PastFiles":5}"""); Check(WindowLayoutStore.Load(file) is { VersionInFileName: false, KeepPastFiles: true, PastFiles: 5 }, "The written choice was changed");
        });
        foreach (bool inName in new[] { false, true })
            Test("names: past files turned off stay for good, turned on again they are counted" + (inName ? ", the version in names" : ""), () =>
            {
                string folder = NewFolder("off-" + inName), file = Path.Combine(folder, "Demo.kdbx"); File.WriteAllBytes(file, Numbered(5));
                using var vault = VaultSession.Open(file, Samples.Password); for (int n = 1; n <= 5; n++) Edit(vault, "on" + n, inName: true);
                Check(vault.Version == 10 && Names(folder) == "Demo.kdbx Demo_v10.kdbx Demo_v7.kdbx Demo_v8.kdbx Demo_v9.kdbx", "Three past files and the one from before the marks: " + Names(folder));
                var guarded = new Guarded(folder); guarded.Except(vault.FilePath); string open = vault.FilePath;
                for (int n = 1; n <= 4; n++)
                {
                    Edit(vault, "off" + n, inName, past: 0); guarded.Check("Without past files, save " + n);
                    Check(Directory.GetFiles(folder).Length == 5 && vault.FilePath == (inName ? Path.Combine(folder, $"Demo_v{10 + n}.kdbx") : open) && vault.PastFiles.Select(past => past.Version).Order().SequenceEqual([7, 8, 9]), $"Save {n}: {Names(folder)}");
                }
                // Both on again: the number goes on, and now the oldest of all go.
                byte[] before = File.ReadAllBytes(vault.FilePath); Edit(vault, "on again", inName: true);
                Check(vault.Version == 15 && Names(folder) == "Demo.kdbx Demo_v14.kdbx Demo_v15.kdbx Demo_v8.kdbx Demo_v9.kdbx" && File.ReadAllBytes(Path.Combine(folder, "Demo_v14.kdbx")).AsSpan().SequenceEqual(before), "Turned on again: " + Names(folder));
            });
        Test("names: a vault without a number gets one with the first save, nothing without a number stays", () =>
        {
            // Made by this program and saved without the version in the name, with past files or without.
            foreach (int past in new[] { 0, 3 })
            {
                string folder = NewFolder("first-" + past), file = Path.Combine(folder, "Demo.kdbx"); File.WriteAllBytes(file, Numbered(5));
                using var vault = VaultSession.Open(file, Samples.Password); for (int n = 1; n <= 2; n++) Edit(vault, "old" + n, inName: false, past);
                if (past == 0) Check(Names(folder) == "Demo.kdbx", "The old way without past files: " + Names(folder));
                byte[] before = File.ReadAllBytes(file); Edit(vault, "first", inName: true);
                Check(vault.FilePath == Path.Combine(folder, "Demo_v8.kdbx") && vault.Version == 8 && !File.Exists(file) && File.ReadAllBytes(Path.Combine(folder, "Demo_v7.kdbx")).AsSpan().SequenceEqual(before) && vault.PastFiles.Any(one => one is { Name: "Demo_v7.kdbx", Version: 7 }) && vault.FindMain() is null, $"The first save, {past} past files before: {Names(folder)}");
                using (var kept = VaultSession.Open(Path.Combine(folder, "Demo_v7.kdbx"), Samples.Password)) Check(kept.Version == 7 && kept.FindMain() is { State: MainState.Healthy, Version: 8 }, "The past file has another number inside");
                Edit(vault, "second", inName: true); Check(vault.Version == 9 && !File.Exists(file) && File.Exists(Path.Combine(folder, "Demo_v8.kdbx")), "The second save: " + Names(folder));
            }
            {   // The name is taken by a file of the user: neither is lost.
                string folder = NewFolder("first-taken"), file = Path.Combine(folder, "Demo.kdbx"), own = Path.Combine(folder, "Demo_v6.kdbx"); File.WriteAllBytes(file, Numbered(5));
                using var vault = VaultSession.Open(file, Samples.Password); Edit(vault, "old", past: 0); byte[] before = File.ReadAllBytes(file); File.WriteAllText(own, "файл пользователя"); Edit(vault, "first", inName: true);
                Check(vault.FilePath == Path.Combine(folder, "Demo_v7.kdbx") && !File.Exists(file) && File.ReadAllText(own) == "файл пользователя" && File.ReadAllBytes(Path.Combine(folder, "Demo_v6 (2).kdbx")).AsSpan().SequenceEqual(before), "The name was taken: " + Names(folder));
            }
            {   // After the update of the format: the update keeps the name, the next save adds the number.
                string folder = NewFolder("first-upgrade"), file = Path.Combine(folder, "Demo.kdbx"); File.WriteAllBytes(file, Unmarked("")); byte[] original = File.ReadAllBytes(file);
                using var vault = VaultSession.Open(file, Samples.Password); vault.Upgrade(new(), new() { VersionInName = true, PastFiles = 3 }); Check(Names(folder) == "Demo.kdbx Demo_format-v1.kdbx", "The update: " + Names(folder));
                int number = vault.Version; byte[] before = File.ReadAllBytes(file); Edit(vault, "first", inName: true);
                Check(Names(folder) == string.Join(" ", new[] { "Demo_format-v1.kdbx", $"Demo_v{number}.kdbx", $"Demo_v{number + 1}.kdbx" }.Order(StringComparer.OrdinalIgnoreCase)) && File.ReadAllBytes(Path.Combine(folder, $"Demo_v{number}.kdbx")).AsSpan().SequenceEqual(before) && File.ReadAllBytes(Path.Combine(folder, "Demo_format-v1.kdbx")).AsSpan().SequenceEqual(original), "The first save after the update: " + Names(folder));
            }
            {   // Without the marks of 1.47 it could be the only file the user keeps: it stays under its own name, untouched.
                string folder = NewFolder("first-unmarked"), file = Path.Combine(folder, "Demo.kdbx"); File.WriteAllBytes(file, Numbered(5)); var guarded = new Guarded(folder);
                using var vault = VaultSession.Open(file, Samples.Password); Edit(vault, "first", inName: true); guarded.Check("A file from before the marks"); Check(Names(folder) == "Demo.kdbx Demo_v6.kdbx" && vault.PastFiles.Count == 0, "A file from before the marks: " + Names(folder));
            }
        });
    }
}
