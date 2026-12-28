using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>A file of any former version is opened, saved, opened again, and nothing in it is lost: not a field, not a date of a folder, not what other programs keep there.</summary>
internal static class CompatibilityTests
{
    // What a save changes by itself, apart from the edited item.
    private static readonly string[] OwnData = ["format", "saved-at", "saved-as", "version", "past-files", "journal"];
    public static bool IsOwnMeta(string key) => OwnData.Any(name => key == "meta/data/easy-pass-vault:" + name) || key is "meta/HistoryMaxItems" or "meta/HistoryMaxSize";

    /// <summary>What an edit of the item may change in the file: its fields named here, its dates, its marks and its history.</summary>
    public static Func<string, bool> Edited(string id, params string[] fields) => key => IsOwnMeta(key) ||
        key.StartsWith($"entry/{id}/history/", StringComparison.Ordinal) || fields.Any(field => key == $"entry/{id}/field/{field}") ||
        key == $"entry/{id}/field/easy-pass-vault:kind" || key is var k && new[] { "LastModificationTime", "LastAccessTime", "UsageCount", "data/easy-pass-vault:item-version", "data/easy-pass-vault:item-folder" }.Any(name => k == $"entry/{id}/{name}") ||
        key.StartsWith("group/", StringComparison.Ordinal) && (key.EndsWith("/LastAccessTime", StringComparison.Ordinal) || key.EndsWith("/LastModificationTime", StringComparison.Ordinal) || key.EndsWith("/UsageCount", StringComparison.Ordinal));

    public static void All()
    {
        Test("samples: every file is known, unchanged and opens with the public password", () =>
        {
            None(Samples.CheckFolder(), "The folder of samples");
            Check(Samples.All.Count >= 2, "No samples: run from the root of the project");
        });
        // Every opening takes a part of a second on purpose (Argon2id), so the samples go side by side.
        Test("files of every former version: opened, saved many times, nothing is lost", () =>
        {
            // KeePassLib fills its list of key derivations at the first use and without a lock. The program does it in one thread; so does this.
            RawDump.Load(Samples.All[0].Bytes, Samples.Password).Close();
            var failed = new System.Collections.Concurrent.ConcurrentBag<string>();
            Parallel.ForEach(Samples.All, new ParallelOptions { MaxDegreeOfParallelism = 8 }, sample => { try { FromSample(sample); } catch (Exception ex) { failed.Add(sample.Name + ": " + ex.Message); } });
            None(failed, "Samples");
            Console.WriteLine($"  {Samples.All.Count} files: " + string.Join(" ", Samples.All.Select(sample => sample.Name)));
        });
    }

    private static void FromSample(Samples.Sample sample)
    {
        string folder = NewFolder(sample.Name), file = Path.Combine(folder, "Personal.kdbx");
        byte[] original = sample.Bytes; File.WriteAllBytes(file, original);
        var time = File.GetLastWriteTimeUtc(file);
        var expected = sample.Contents;
        var raw = RawDump.Of(original, Samples.Password);
        if (Samples.Raw(sample.Name) is { } known) None(RawDump.Compare(known, raw), "KeePassLib reads the file otherwise than when the sample was made");
        Contents before;
        using (var vault = VaultSession.Open(file, Samples.Password))
        {
            before = Contents.Read(vault);
            // The version that wrote the file did not know the later parts: a number, codes, a history.
            // The very first builds had one level of folders and did not name the parent.
            var shown = expected.Folders.All(folder => folder.Parent is null) ? before with { Folders = [.. before.Folders.Select(folder => folder with { Parent = null })] } : before;
            None((expected with { Version = before.Version }).Compare(shown, history: expected.History.Count > 0), "Opening shows other contents than the version that wrote it");
            Check(expected.Version is null ? before.Version == 1 : before.Version == expected.Version, "The number of the vault: " + before.Version);
            Check(vault.FindMain() is null, "An old file is taken for a past one");
            Save(vault, new());
        }
        Check(original.AsSpan().SequenceEqual(File.ReadAllBytes(file)) && File.GetLastWriteTimeUtc(file) == time && Directory.GetFiles(folder).Length == 1, "Opening, or saving nothing, touched the files: " + Names(folder));

        // One edit. A vault without items gets one.
        var target = before.Items.FirstOrDefault(item => item.Kind == "Login" && item.Password.Length > 0) ?? new Item(OldCore.NewId(), before.Folders[1].Id, "Login", "Первая запись", "demo", "Fictional-first");
        bool added = before.Items.All(item => item.Id != target.Id);
        string? former;
        using (var vault = VaultSession.Open(file, Samples.Password))
        {
            var item = added ? new VaultItem(target.Id, target.Folder, ItemKind.Login, target.Title, target.Login, target.Password) : vault.GetItem(target.Id);
            var edit = new VaultChanges { Items = [item with { Login = "изменённый логин 🔑" }] };
            // Without anything of 1.x in it the file is a v1: here it is updated, FormatFileTests has it stay as it is.
            former = vault.CanUpgrade ? vault.Upgrade(edit, new SaveOptions { PastFiles = 3 }).FormerFile : null;
            Check(former is null || Path.GetFileName(former) == "Personal_format-v1.kdbx", "The name of the former file: " + former);
            if (former is null) Save(vault, edit);
            Check(vault.Version == before.Version + 1 && vault.FilePath == file && vault.Format == VaultFormats.Latest, "The number, the name or the format after the first save");
        }
        // The file from before the first save stays next to it, byte for byte.
        string past = former ?? Path.Combine(folder, $"Personal_v{before.Version}.kdbx");
        Check(File.Exists(past) && original.AsSpan().SequenceEqual(File.ReadAllBytes(past)), "The former file is not kept as it was: " + Names(folder));
        Contents Reopened() { using var vault = VaultSession.Open(file, Samples.Password); return Contents.Read(vault); }
        var changed = target with { Login = "изменённый логин 🔑" };
        var wanted = before with { Items = added ? [.. before.Items, changed] : [.. before.Items.Select(item => item.Id == target.Id ? changed : item)] };
        None(wanted.Compare(Reopened() with { }, history: false), "After one edit");
        var after = RawDump.Of(File.ReadAllBytes(file), Samples.Password);
        None(RawDump.Compare(raw, after, added ? key => IsOwnMeta(key) || key.StartsWith($"entry/{target.Id}/", StringComparison.Ordinal) || Edited(target.Id)(key) : Edited(target.Id, "UserName")), "One edit changed something else in the file");

        // Every item is edited, with the one letter taken back in the next save, many times over.
        int cycles = sample.Name.EndsWith("-empty", StringComparison.Ordinal) ? 2 : 4; // Even: the last one takes the letter back.
        var ids = wanted.Items.Select(item => item.Id).ToArray();
        for (int cycle = 0; cycle < cycles; cycle++)
        {
            using var vault = VaultSession.Open(file, Samples.Password);
            Check(vault.FindMain() is null, "The saved file is taken for a past one");
            Save(vault, new() { Items = [.. ids.Select(id => vault.GetItem(id)).Select(item => item with { Title = cycle % 2 == 0 ? item.Title + "·" : item.Title[..^1] })] });
        }
        None(wanted.Compare(Reopened(), history: false), "After saving every item many times");
        var last = RawDump.Of(File.ReadAllBytes(file), Samples.Password);
        var edits = ids.Select(id => Edited(id)).ToArray();
        None(RawDump.Compare(after, last, key => key.StartsWith("entry/", StringComparison.Ordinal) ? Edited(key.Split('/')[1], "Title", "UserName", "Password", "URL", "Notes")(key) && !IsLost(key, after, last) : Edited("")(key)), "Saving every item changed something else in the file");
        // One from before the marks is not counted and never deleted.
        bool marked = sample.Contents.Version is not null && raw.ContainsKey("meta/data/easy-pass-vault:saved-as");
        Check(File.Exists(past) == (!marked || cycles < 3) && Directory.GetFiles(folder).Length == (marked ? Math.Min(3, cycles + 1) + 1 : Math.Min(3, cycles) + 2) && Directory.GetFiles(folder, "*.tmp").Length == 0, "Three past files and the main one: " + Names(folder));
    }

    // A field may only appear (an empty standard one) and never change here: the edits were taken back.
    private static bool IsLost(string key, IReadOnlyDictionary<string, string> was, IReadOnlyDictionary<string, string> now) =>
        key.Contains("/field/", StringComparison.Ordinal) && !key.Contains("/history/", StringComparison.Ordinal) && !key.EndsWith("easy-pass-vault:kind", StringComparison.Ordinal) && was.GetValueOrDefault(key, "") != now.GetValueOrDefault(key, "");
}
