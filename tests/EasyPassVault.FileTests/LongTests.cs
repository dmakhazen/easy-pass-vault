using System.Diagnostics;
using System.Reflection;
using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>The slow checks: other versions of the program themselves, hundreds of saves, large vaults, times and memory.</summary>
internal static class LongTests
{
    private static readonly OldCore Present = new("present", typeof(VaultSession).Assembly);

    public static void All()
    {
        string cores = Path.GetFullPath(Path.Combine(".artifacts", "old-cores"));
        var old = Directory.Exists(cores) ? Directory.GetDirectories(cores).Where(folder => File.Exists(Path.Combine(folder, "EasyPassVault.Core.dll"))).Order(StringComparer.Ordinal).Select(folder => new OldCore(folder)).ToList() : [];
        if (old.Count == 0) TestParts.Skip("туда и обратно в прежних версиях, нет .artifacts/old-cores");
        foreach (var core in old)
        {
            Test($"back: a file of the present version in {core.Name}, edited there and opened here again", () => Back(core));
            Test($"back: {core.Name} and the present version in turns, 10 times", () => InTurns(core));
        }
        Test("300 openings and saves in a row", ManySaves);
        Test("killed 60 times at random moments", () => FailureTests.KillAtRandom(60));
        Test("a file damaged in every byte of the header and in 400 places", () => FailureTests.Damaged(400));
        Test("a vault with 3000 entries: opened, edited, compared", () => Large(3000, 0), alone: true);
        Test("a vault of 100 MB: opened, edited, compared", () => Large(300, 100), alone: true);
    }

    /// <summary>Items as a former version sees them: before the codes had a section of their own they were entries.</summary>
    private static Contents Seen(Contents contents, IEnumerable<string> codes, bool withDates) => contents with
    { Items = [.. contents.Items.Where(item => !codes.Contains(item.Id)).Select(item => withDates ? item : item with { Expires = null })], Codes = [], Version = null };

    private static void Back(OldCore core)
    {
        string folder = NewFolder("back-" + core.Name), file = Samples.Make(Present, Path.Combine(folder, "Demo.kdbx"));
        Contents before; using (var vault = VaultSession.Open(file, Samples.Password)) before = Contents.Read(vault);
        var codes = before.Codes.Select(code => code.Id).ToHashSet();
        var raw = RawDump.Of(File.ReadAllBytes(file), Samples.Password);
        byte[] bytes = File.ReadAllBytes(file);
        string mail = before.Items.First(item => item.Title == "Почта Example").Id, net = before.Items.First(item => item.Title == "Домашняя сеть.txt").Id;
        bool dates = core.Has("VaultItem", "Expires"), files = core.Has("VaultAttachment");

        // It opens there and shows everything it knows about.
        dynamic there = core.Open(file, Samples.Password);
        Contents seen = Contents.Read(there);
        Contents Known(Contents all) => Seen(all, codes, dates) with { Items = [.. Seen(all, codes, dates).Items.Select(item => files ? item : item with { Files = [] })], Folders = core.Has("FolderInfo", "ParentId") ? all.Folders : [.. all.Folders.Select(f => f with { Parent = null })] };
        Contents short_ = core.Has("FolderInfo", "ParentId") ? seen : seen with { Folders = [.. seen.Folders.Select((f, n) => f with { Name = before.Folders[n].Name })] };
        None(Known(before).Compare(Seen(short_, codes, dates), history: false), $"What {core.Name} shows");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "Opening there changed the file");

        // An entry is edited there. Nothing else may be lost.
        var edited = seen.Items.First(item => item.Id == mail);
        SaveThere(core, there, edited with { Login = "из старой версии" }); file = there.FilePath; there.Dispose();
        var after = RawDump.Of(File.ReadAllBytes(file), Samples.Password);
        var lost = RawDump.Compare(raw, after, key => CompatibilityTests.Edited(mail, "UserName", "Notes")(key) && !key.Contains("/history/"));
        Contents now; using (var vault = VaultSession.Open(file, Samples.Password)) now = Contents.Read(vault);
        var changed = before with { Items = [.. before.Items.Select(item => item.Id == mail ? item with { Login = "из старой версии" } : item)], Version = now.Version };
        None(changed.Compare(now, history: false), $"After {core.Name} has edited an entry");
        int unknown = before.History.Except(now.History).Count();
        Console.WriteLine($"  {core.Name}: opens, V{before.Version} → V{now.Version}; an entry edited there: other differences in the file {lost.Count}, versions of history that read otherwise {unknown}, history lost {now.History.Count(h => h.EndsWith("lost"))}");
        foreach (string line in lost.Take(6)) Console.WriteLine("    " + line);

        // A text with a history kept as differences is edited there.
        there = core.Open(file, Samples.Password);
        SaveThere(core, there, now.Items.First(item => item.Id == net) with { Text = "совсем другой текст" }); file = there.FilePath; there.Dispose();
        using (var vault = VaultSession.Open(file, Samples.Password))
        {
            now = Contents.Read(vault);
            Check(vault.GetItem(net).Text == "совсем другой текст", "The present text after an edit there");
            var history = vault.GetHistory(net);
            Console.WriteLine($"    a text edited there: former versions {history.Count - 1}, of them readable {history.Count(version => !version.IsCurrent && version.Item is not null)}");
            // Never a wrong text: either the right one or none.
            var right = Enumerable.Range(1, 5).Select(Samples.Net).ToHashSet();
            Check(history.Where(version => !version.IsCurrent && version.Item is not null).All(version => right.Contains(version.Item!.Text)), "A wrong former text is shown");
            // The present version goes on with it.
            Save(vault, new() { Items = [vault.GetItem(net) with { Text = "и снова здесь" }] });
        }
        using (var vault = VaultSession.Open(file, Samples.Password)) None((now with { Version = null, Items = [.. now.Items.Select(item => item.Id == net ? item with { Text = "и снова здесь" } : item)] }).Compare(Contents.Read(vault) with { Version = null }, history: false), "Saved here after all that");
    }

    private static void SaveThere(OldCore core, dynamic vault, Item item)
    {
        // As its window does it: the item is read there and one field is changed, so its attachments are passed on.
        object whole = vault.GetItem(item.Id);
        object copy = whole.GetType().GetMethod("<Clone>$")!.Invoke(whole, null)!;
        foreach (var (name, value) in new[] { ("Title", item.Title), ("Login", item.Login), ("Password", item.Password), ("Site", item.Site), ("Text", item.Text) }) copy.GetType().GetProperty(name)!.SetValue(copy, value);
        OldCore.Patiently(() => vault.SaveItem((dynamic)copy));
    }

    private static void InTurns(OldCore core)
    {
        string file = Samples.Make(core, Path.Combine(NewFolder("turns-" + core.Name), "Demo.kdbx"));
        Contents wanted; using (var vault = VaultSession.Open(file, Samples.Password)) wanted = Contents.Read(vault);
        string id = wanted.Items.First(item => item.Title == "Почта Example").Id;
        for (int n = 0; n < 10; n++)
        {
            using (var vault = VaultSession.Open(file, Samples.Password)) Save(vault, new() { Items = [vault.GetItem(id) with { Login = "here " + n }] });
            dynamic there = core.Open(file, Samples.Password);
            Contents seen = Contents.Read(there);
            Check(seen.Items.First(item => item.Id == id).Login == "here " + n, "Round " + n);
            SaveThere(core, there, seen.Items.First(item => item.Id == id) with { Login = "there " + n });
            file = there.FilePath; there.Dispose();
        }
        wanted = wanted with { Version = null, Items = [.. wanted.Items.Select(item => item.Id == id ? item with { Login = "there 9" } : item)] };
        using var last = VaultSession.Open(file, Samples.Password);
        None(wanted.Compare(Contents.Read(last) with { Version = null }, history: false), "After ten turns");
    }

    private static void ManySaves()
    {
        string file = Samples.Make(Present, Path.Combine(NewFolder("many"), "Demo.kdbx"));
        Contents wanted; using (var vault = VaultSession.Open(file, Samples.Password)) wanted = Contents.Read(vault);
        string mail = wanted.Items.First(item => item.Title == "Почта Example").Id, net = wanted.Items.First(item => item.Title == "Домашняя сеть.txt").Id;
        long size = 0;
        for (int n = 1; n <= 300; n++)
        {
            using var vault = VaultSession.Open(file, Samples.Password);
            Save(vault, new() { Items = [n % 2 == 0 ? vault.GetItem(mail) with { Login = "n" + n } : vault.GetItem(net) with { Text = Samples.Net(n) }] });
            if (n == 100) size = vault.FileSize;
        }
        using var last = VaultSession.Open(file, Samples.Password);
        var now = Contents.Read(last);
        None((wanted with { Version = wanted.Version + 300, Items = [.. wanted.Items.Select(item => item.Id == mail ? item with { Login = "n300" } : item.Id == net ? item with { Text = Samples.Net(299) } : item)] }).Compare(now, history: false), "After 300 saves");
        var history = last.GetHistory(net);
        Check(history.Count == 11 && history.Select(version => version.Item!.Text).SequenceEqual(Enumerable.Range(139, 11).Select(n => Samples.Net(n * 2 + 1))), "The last ten former versions: " + string.Join(" ", history.Select(version => version.Key)));
        Check(Directory.GetFiles(Path.GetDirectoryName(file)!).Length == 4, "Files: " + Names(Path.GetDirectoryName(file)!));
        Console.WriteLine($"  the file after 100 saves {size / 1024} KB, after 300 {last.FileSize / 1024} KB");
    }

    /// <summary>A large vault made here in one save. Entries are of the usual size, one in ten is a text of 3 KB.</summary>
    public static string MakeLarge(string file, int entries, int megabytes)
    {
        using var vault = VaultSession.Create(file, Samples.Password);
        string root = vault.Folders[0].Id;
        var folders = Enumerable.Range(0, 60).Select(n => (Id: OldCore.NewId(), Name: "Папка " + n)).ToArray();
        var random = new Random(9);
        vault.SaveChanges(new()
        {
            Folders = [.. folders.Select((folder, n) => new FolderChange(folder.Id, new(folder.Name, n < 20 ? root : folders[n % 20].Id)))],
            Items = [.. Enumerable.Range(0, entries).Select(n => n % 10 == 0
                ? new VaultItem(OldCore.NewId(), folders[n % 60].Id, ItemKind.Text, $"Файл {n}.txt", Text: Samples.Long(n, 3000))
                : new VaultItem(OldCore.NewId(), folders[n % 60].Id, ItemKind.Login, $"Сайт {n} Example", $"demo{n}@example.com", "Fictional-" + n, $"https://site{n}.example.com", n % 3 == 0 ? Samples.Long(n, 200) : "") with
                { Attachments = megabytes > 0 && n % 10 == 1 ? [new("файл.bin", AttachmentContent.FromBytes(Bytes(megabytes * 1024 * 1024 / (entries / 10))))] : [] })]
        });
        return vault.FilePath;
        byte[] Bytes(int size) { var data = new byte[size]; random.NextBytes(data); return data; }
    }

    private static void Large(int entries, int megabytes)
    {
        string file = MakeLarge(Path.Combine(NewFolder($"large-{entries}-{megabytes}"), "Demo.kdbx"), entries, megabytes);
        Contents wanted; string id;
        using (var vault = VaultSession.Open(file, Samples.Password)) { wanted = Contents.Read(vault); id = wanted.Items[entries / 2].Id; }
        for (int n = 0; n < 3; n++) { using var vault = VaultSession.Open(file, Samples.Password); Save(vault, new() { Items = [vault.GetItem(id) with { Login = "n" + n }] }); }
        using var last = VaultSession.Open(file, Samples.Password);
        None((wanted with { Version = wanted.Version + 3, Items = [.. wanted.Items.Select(item => item.Id == id ? item with { Login = "n2" } : item)] }).Compare(Contents.Read(last), history: false), "A large vault after three saves");
    }
}
