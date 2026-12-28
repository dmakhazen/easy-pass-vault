using System.Text;
using System.Diagnostics;
using System.Reflection;
using EasyPassVault.Core;

// Dependency-free integration runner. Every file/password here is explicitly synthetic.
// "--only word", "--list", "--part 2/5": see below and tests/Shared/TestParts.cs.
Console.OutputEncoding = Encoding.UTF8;
string root = TestParts.Folder(Path.Combine(".artifacts", "tests"));
Directory.CreateDirectory(root);
const string password = "Fictional-test-password-482!";
if (args.Length == 2 && args[0] == "--open-in-child")
{
    using var reopened = VaultSession.Open(args[1], password);
    if (reopened.Items.Count != 1 || reopened.Items[0].Title != "SYNTHETIC TITLE") Environment.ExitCode = 1;
    return;
}
if (args.Length >= 1 && args[0] == "--benchmark")
{
    // Not part of Test.ps1: times opening and saving of large synthetic vaults made of random bytes.
    // Run: dotnet run --project tests/EasyPassVault.Tests -- --benchmark 100 300
    string bench = Path.GetFullPath(Path.Combine(".artifacts", "benchmark", Guid.NewGuid().ToString("N")));
    Directory.CreateDirectory(bench);
    try
    {
        foreach (int megabytes in args.Skip(1).Select(int.Parse).DefaultIfEmpty(100))
        {
            string file = Path.Combine(bench, $"synthetic-{megabytes}mb.kdbx");
            string id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
            const int chunk = 20 * 1024 * 1024;
            var attachments = new List<VaultAttachment>();
            for (long left = (long)megabytes * 1024 * 1024, n = 1; left > 0; left -= chunk, n++)
            {
                byte[] data = System.Security.Cryptography.RandomNumberGenerator.GetBytes((int)Math.Min(chunk, left));
                attachments.Add(new($"random-{n}.bin", AttachmentContent.FromBytes(data), DateTime.UtcNow));
            }
            var watch = Stopwatch.StartNew();
            using (var created = VaultSession.Create(file, password))
            {
                long createMs = watch.ElapsedMilliseconds; watch.Restart();
                created.SaveItem(new VaultItem(id, created.Folders[1].Id, ItemKind.Text, "Случайные данные.txt", Text: "вымысел") { Attachments = attachments });
                Console.WriteLine($"{megabytes} MB: create {createMs} ms, first save with attachments {watch.ElapsedMilliseconds} ms, file {new FileInfo(file).Length / 1048576.0:0.0} MB");
            }
            attachments.Clear();
            GC.Collect();
            watch.Restart();
            using var opened = VaultSession.Open(file, password);
            long openMs = watch.ElapsedMilliseconds; watch.Restart();
            var item = opened.GetItem(id);
            // The check of the new file is the time from its step to the next one; without it a save took the rest.
            var stamps = new Dictionary<SaveStep, long>();
            opened.SaveChanges(new() { Items = [item with { Text = "вымысел 2" }] }, progress: step => stamps[step.Step] = watch.ElapsedMilliseconds);
            long saveMs = watch.ElapsedMilliseconds, checkMs = stamps[SaveStep.Replace] - stamps[SaveStep.Verify]; watch.Restart();
            string version = SaveAsNew(opened, [item with { Text = "вымысел 3" }]);
            long versionMs = watch.ElapsedMilliseconds;
            Console.WriteLine($"{megabytes} MB: open {openMs} ms, save {saveMs} ms, of it the check {checkMs} ms (without it {saveMs - checkMs} ms), new version file {versionMs} ms, " +
                $"peak working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MB");
            opened.Dispose();
            File.Delete(file); File.Delete(version);
        }
    }
    finally { Directory.Delete(bench, recursive: true); }
    return;
}
int passed = 0;
FileStream? held = null;
void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
void Reject(Action action, string message)
{
    try { action(); } catch (Exception ex) when (ex is VaultException or IOException) { return; }
    throw new Exception(message);
}
// "--only word" runs the independent checks with this word in their names, for work on one part.
string? only = args is ["--only", var word] ? word : null;
var parts = new TestParts(args);
bool chained = true; // The first checks work on one vault, each goes on where the former has stopped.
void Test(string name, Action action)
{
    if (!parts.Take(name, chained)) return;
    if (only is not null && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) return;
    var watch = Stopwatch.StartNew();
    // For work on many checks at once: with this variable a failure is told and the rest goes on.
    if (Environment.GetEnvironmentVariable("EPV_KEEP_GOING") == "1") try { action(); } catch (Exception ex) { Console.WriteLine("FAIL " + name + ": " + ex.Message); Environment.ExitCode = 1; return; }
    else action();
    passed++; Console.WriteLine($"PASS {name} ({watch.Elapsed.TotalSeconds:0.0} s)");
}
string path = Path.Combine(root, "synthetic.kdbx");
string loginId = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
string textId = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
try
{
    using var session = VaultSession.Create(path, password);
    string folder = session.Folders[1].Id;
    var login = new VaultItem(loginId, folder, ItemKind.Login, "SYNTHETIC TITLE", "demo@example.com", "Fictional-secret-761!", "https://example.com", "Synthetic note");
    var text = new VaultItem(textId, folder, ItemKind.Text, "Тестовый файл.txt", Text: "Вымышленный текст\nВторая строка 🔐");
    Test("create, save both item types, reopen and Unicode", () =>
    {
        session.SaveItem(login);
        Check(session.FilePath == Path.GetFullPath(path), "Plain save switched to another file");
        byte[] original = File.ReadAllBytes(path);
        string first = SaveAsNew(session, [text with { Text = "Draft in v3" }]);
        Check(Path.GetFileName(first) == $"synthetic_v3.kdbx" && session.FilePath == first && session.Version == 3, "The third version did not become v3");
        Check(original.SequenceEqual(File.ReadAllBytes(path)), "Creating a version modified the previous file");
        session.SaveItem(text);
        Check(session.FilePath == first, "Plain save after a new version left the version file");
        using var reopened = VaultSession.Open(first, password);
        Check(reopened.GetItem(loginId) == login, "Login roundtrip differs");
        Check(reopened.GetItem(textId) == text, "Text roundtrip differs");
        using var older = VaultSession.Open(path, password);
        Check(older.Items.Count == 1 && older.GetItem(loginId) == login, "The previous file lost its own contents");
    });
    Test("file is KDBX4 and plaintext is absent", () =>
    {
        byte[] bytes = File.ReadAllBytes(session.FilePath); KdbxGuard.Validate(bytes);
        foreach (string value in new[] { login.Title, login.Password, text.Text, "demo@example.com" })
        {
            Check(!Encoding.UTF8.GetString(bytes).Contains(value, StringComparison.Ordinal), "Plaintext leaked (UTF8)");
            Check(!Encoding.Unicode.GetString(bytes).Contains(value, StringComparison.Ordinal), "Plaintext leaked (UTF16)");
        }
    });
    Test("version numbers are continuous across dates and legacy dated names", () =>
    {
        string series = Path.Combine(root, "series"); Directory.CreateDirectory(series);
        string old = Path.Combine(series, "my_vault_2000-01-01_v7.kdbx");
        File.Copy(session.FilePath, old);
        byte[] before = File.ReadAllBytes(old);
        using var version = VaultSession.Open(old, password);
        Check(version.NewerVersionPath is null, "The only version was reported as outdated");
        var edited = login with { Title = "SYNTHETIC VERSION" };
        SaveAsNew(version, [edited]);
        Check(Path.GetFileName(version.FilePath) == $"my_vault_v8.kdbx", "Numbering restarted or ignored the base name");
        Check(before.SequenceEqual(File.ReadAllBytes(old)), "Previous version was changed");
        using var reopened = VaultSession.Open(version.FilePath, password);
        Check(reopened.GetItem(loginId) == edited && reopened.LastSavedAt is not null &&
            reopened.LastSavedAt == version.LastSavedAt, "Version changes or saved timestamp did not survive reopening");

        string legacy = Path.Combine(series, "legacy-2000-01-01.kdbx");
        File.Copy(old, legacy);
        using var fromLegacy = VaultSession.Open(legacy, password);
        int before2 = fromLegacy.Version;
        SaveAsNew(fromLegacy, [edited]);
        Check(Path.GetFileName(fromLegacy.FilePath) == $"legacy_v{before2 + 1}.kdbx", "Legacy dated name was not converted");
    });
    Test("old version is detected and can continue the series without overwriting", () =>
    {
        string series = Path.Combine(root, "series");
        string old = Path.Combine(series, "my_vault_2000-01-01_v7.kdbx");
        string latest = Path.Combine(series, $"my_vault_v8.kdbx");
        byte[] oldBytes = File.ReadAllBytes(old), latestBytes = File.ReadAllBytes(latest);
        using var stale = VaultSession.Open(old, password);
        Check(stale.NewerVersionPath == latest, "Newer version was not detected");
        stale.SaveChanges(new(), versionInName: true);
        Check(stale.FilePath == old && stale.Version == 7, "Saving nothing created a version");
        SaveAsNew(stale, [stale.GetItem(loginId) with { Title = "From an old version" }]);
        Check(Path.GetFileName(stale.FilePath) == $"my_vault_v9.kdbx" && stale.Version == 9 && stale.NewerVersionPath is null,
            "An old version did not continue the series");
        Check(oldBytes.SequenceEqual(File.ReadAllBytes(old)) && latestBytes.SequenceEqual(File.ReadAllBytes(latest)),
            "An existing version was overwritten");

        Check(Path.GetFileName(VaultVersions.FirstPath(Path.Combine(series, "Personal.kdbx"), versionInName: true)) ==
            $"Personal_v1.kdbx", "New vault name is not v1");
        Check(VaultVersions.FirstPath(Path.Combine(series, "Personal.kdbx"), versionInName: false) == Path.Combine(series, "Personal.kdbx") &&
            VaultVersions.FirstPath(Path.Combine(series, "Personal_2026-01-02_v5.kdbx"), versionInName: false) == Path.Combine(series, "Personal.kdbx"),
            "Without the setting a new vault has a date or a number in its name");
        foreach (bool inName in new[] { true, false })
        {
            Reject(() => VaultVersions.FirstPath(Path.Combine(series, "my_vault.kdbx"), inName), "A new vault joined an existing series");
            Reject(() => VaultVersions.FirstPath(path, inName), "A new vault took the name of an existing one");
        }
        Check(VaultVersions.Parse("a_b_2026-02-30_v3.kdbx") == new VaultVersions.VersionName("a_b_2026-02-30", 3) &&
            VaultVersions.Parse("a_b_2026-02-03_v3.kdbx") == new VaultVersions.VersionName("a_b", 3),
            "Version names are parsed incorrectly");
    });
    Test("plain text export includes saved contents and refuses overwrites", () =>
    {
        string export = Path.Combine(root, "synthetic-export.txt");
        session.ExportText(export);
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(export));
        var exported = document.RootElement.EnumerateArray().ToArray();
        Check(exported.Any(entry => entry.GetProperty("Password").GetString() == login.Password), "Export omitted the saved password");
        Check(exported.Any(entry => entry.GetProperty("Text").GetString() == text.Text), "Export omitted the saved note");
        Reject(() => session.ExportText(export), "Existing export was overwritten");
    });
    Test("wrong password rejects and leaves file intact", () =>
    {
        byte[] before = File.ReadAllBytes(path);
        Reject(() => VaultSession.Open(path, "Wrong-fictional-password").Dispose(), "Wrong password accepted");
        Check(before.SequenceEqual(File.ReadAllBytes(path)), "Wrong-password open modified file");
    });
    Test("read-only session from bytes reads, refuses changes and wrong password", () =>
    {
        byte[] before = File.ReadAllBytes(path);
        using (var viewer = VaultSession.OpenReadOnly(File.ReadAllBytes(path), "synthetic.kdbx", password))
        {
            // The first file of the series holds only the login entry.
            Check(viewer.Items.Count == 1 && viewer.GetItem(loginId) == login, "Read-only session lost contents");
            Reject(() => viewer.SaveItem(login with { Title = "Changed" }), "Read-only session accepted a save");
            Reject(() => viewer.DeleteItem(loginId), "Read-only session accepted a deletion");
            Reject(() => viewer.AddFolder("Synthetic"), "Read-only session accepted a new folder");
            Check(viewer.GetItem(loginId) == login, "Refused change altered the read-only session");
        }
        Reject(() => VaultSession.OpenReadOnly(File.ReadAllBytes(path), "synthetic.kdbx", "Wrong-fictional-password").Dispose(),
            "Read-only open accepted a wrong password");
        Reject(() => VaultSession.OpenReadOnly(File.ReadAllBytes(path)[..200], "synthetic.kdbx", password).Dispose(),
            "Read-only open accepted a truncated file");
        Reject(() => VaultSession.OpenReadOnly(new byte[4], "synthetic.kdbx", password).Dispose(), "Read-only open accepted a tiny file");
        Check(before.SequenceEqual(File.ReadAllBytes(path)) && !Directory.EnumerateFiles(root, "*.tmp").Any(),
            "Read-only session touched the disk");
    });
    Test("ciphertext tampering rejected", () =>
    {
        byte[] bytes = File.ReadAllBytes(path); bytes[^30] ^= 0x80;
        string bad = Path.Combine(root, "tampered.kdbx"); File.WriteAllBytes(bad, bytes);
        Reject(() => VaultSession.Open(bad, password).Dispose(), "Tampered body accepted");
        Check(bytes.SequenceEqual(File.ReadAllBytes(bad)), "Bad file modified");
    });
    Test("truncated files rejected", () =>
    {
        byte[] bytes = File.ReadAllBytes(path);
        foreach (int length in new[] { 0, 11, 20, bytes.Length / 2, bytes.Length - 1 })
        {
            string bad = Path.Combine(root, "truncated.kdbx"); File.WriteAllBytes(bad, bytes[..length]);
            Reject(() => VaultSession.Open(bad, password).Dispose(), "Truncated file accepted");
        }
    });
    Test("hostile KDF memory rejected before derivation", () =>
    {
        byte[] bytes = File.ReadAllBytes(path);
        // Variant dictionary encodes UTF8 key M, followed by 8-byte value.
        byte[] pattern = [0x05, 1, 0, 0, 0, (byte)'M', 8, 0, 0, 0];
        int offset = bytes.AsSpan().IndexOf(pattern);
        Check(offset >= 0, "KDF memory field not found");
        Array.Fill(bytes, (byte)0xff, offset + pattern.Length, 8);
        Reject(() => KdbxGuard.Validate(bytes), "Excessive KDF memory accepted");
    });
    Test("safe save fault after flush preserves disk and in-memory version", () =>
    {
        string current = session.FilePath;
        byte[] before = File.ReadAllBytes(current);
        int files = Directory.GetFiles(root).Length;
        bool flushed = false;
        using var failing = VaultSession.Open(current, password, new AtomicVaultFile(stage =>
            { if (stage == "after-flush") { flushed = true; throw new IOException("Synthetic IO failure"); } }));
        Reject(() => failing.SaveItem(login with { Password = "Unsaved-fictional-secret" }), "Failure not propagated");
        Check(flushed, "The fault was not reached");
        Check(before.SequenceEqual(File.ReadAllBytes(current)), "Original damaged");
        Check(failing.FilePath == current && Directory.GetFiles(root).Length == files, "Failed save left a new version");
        Check(failing.GetItem(loginId) == login, "Failed transaction changed in-memory database");
        Check(!Directory.EnumerateFiles(root, "*.tmp").Any(), "Temporary file not cleaned");
        flushed = false;
        Reject(() => SaveAsNew(failing, [login with { Password = "Unsaved-fictional-secret" }]), "New-version failure not propagated");
        Check(flushed && failing.FilePath == current && Directory.GetFiles(root).Length == files &&
            !Directory.EnumerateFiles(root, "*.tmp").Any(), "Failed new version left files or switched the active file");
    });
    Test("new file creation does not overwrite existing file", () =>
    {
        byte[] before = File.ReadAllBytes(path);
        Reject(() => VaultSession.Create(path, "Other-fictional-password").Dispose(), "Existing file overwritten");
        Check(before.SequenceEqual(File.ReadAllBytes(path)), "Create overwrote original");
    });
    Test("external modification and stale second session rejected", () =>
    {
        using var stale = VaultSession.Open(session.FilePath, password);
        session.SaveItem(text with { Text = text.Text + "\nSaved update" });
        byte[] before = File.ReadAllBytes(session.FilePath);
        int files = Directory.GetFiles(root).Length;
        Reject(() => stale.SaveItem(login with { Title = "Stale edit" }), "Stale write accepted");
        Check(before.SequenceEqual(File.ReadAllBytes(session.FilePath)) && Directory.GetFiles(root).Length == files,
            "External change overwritten");

        string current = session.FilePath;
        using var modified = VaultSession.Open(current, password);
        byte[] original = File.ReadAllBytes(current);
        File.WriteAllBytes(current, File.ReadAllBytes(path));
        Reject(() => modified.SaveItem(login with { Title = "Edit after external change" }), "Externally modified current file ignored");
        File.WriteAllBytes(current, original);
    });
    Test("fresh encryption changes ciphertext for equal content", () =>
    {
        byte[] before = File.ReadAllBytes(session.FilePath); session.SaveItem(login);
        Check(!before.SequenceEqual(File.ReadAllBytes(session.FilePath)), "Encryption randomness reused");
    });
    Test("folder create, rename, delete and nonempty-folder protection", () =>
    {
        session.AddFolder("Synthetic folder");
        string id = session.Folders.Single(f => f.Name == "Synthetic folder").Id;
        session.RenameFolder(id, "Renamed synthetic folder");
        Check(session.Folders.Any(f => f.Id == id && f.Name == "Renamed synthetic folder"), "Rename failed");
        session.DeleteFolder(id); Check(session.Folders.All(f => f.Id != id), "Folder not deleted");
        Reject(() => session.DeleteFolder(folder), "Nonempty folder deleted");
    });
    Test("deletion persists on reopen", () =>
    {
        session.DeleteItem(textId);
        using var reopened = VaultSession.Open(session.FilePath, password);
        Check(reopened.Items.All(x => x.Id != textId) && reopened.GetItem(loginId) == login, "Deletion corrupted other entry");
    });
    Test("moving a folder preserves its subtree and rejects cycles", () =>
    {
        session.AddFolder("Synthetic destination");
        session.AddFolder("Synthetic child", folder);
        string destination = session.Folders.Single(f => f.DisplayName == "Synthetic destination").Id;
        string childFolder = session.Folders.Single(f => f.DisplayName == "Synthetic child").Id;
        Reject(() => session.MoveFolder(folder, childFolder), "Folder moved inside its own subtree");
        Reject(() => session.MoveFolder(folder, folder), "Folder moved into itself");
        Reject(() => session.MoveFolder(session.Folders[0].Id, destination), "Vault root was moved");
        session.MoveFolder(folder, destination);
        using var reopened = VaultSession.Open(session.FilePath, password);
        Check(reopened.Folders.Single(f => f.Id == folder).ParentId == destination, "Folder did not move");
        Check(reopened.Folders.Single(f => f.Id == childFolder).ParentId == folder, "Nested folder was lost");
        Check(reopened.GetItem(loginId) == login, "Record changed when moving its folder");
    });
    Test("vault reopens in a fresh process with no persisted memory keys", () =>
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--open-in-child"); start.ArgumentList.Add(session.FilePath);
        using var child = Process.Start(start)!;
        if (!child.WaitForExit(120000)) { child.Kill(); throw new Exception("Child open timed out"); }
        Check(child.ExitCode == 0, "Fresh process could not read vault");
    });
    Test("blank item rejected", () => Reject(() => session.SaveItem(new("00000000000000000000000000000001", folder, ItemKind.Text, " ", Text: "\n")), "Blank item saved"));
    chained = false;
    Test("the key: 64 MB, three passes and two threads of Argon2id after creating, saving, reopening and under another name", () =>
    {
        string file = Path.Combine(root, "key.kdbx"); VaultItem entry;
        void Strong(string path, string when)
        {
            using var raw = new RawVault(path, password); var key = raw.Database.KdfParameters;
            Check(key.KdfUuid.Equals(new KeePassLib.Cryptography.KeyDerivation.Argon2Kdf(KeePassLib.Cryptography.KeyDerivation.Argon2Type.ID).Uuid) && key.GetUInt64("M", 0) == 64UL << 20 && key.GetUInt64("I", 0) == 3 && key.GetUInt32("P", 0) == 2,
                $"The key is weaker {when}: {key.GetUInt64("M", 0) >> 20} MB, {key.GetUInt64("I", 0)} passes, {key.GetUInt32("P", 0)} threads");
        }
        using (var made = VaultSession.Create(file, password))
        {
            Strong(file, "in a new vault");
            entry = new(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), made.Folders[1].Id, ItemKind.Login, "Demo", "demo", "Fictional-1"); made.SaveItem(entry); Strong(file, "after a save");
        }
        using var opened = VaultSession.Open(file, password); opened.SaveItem(entry with { Login = "again" }); Strong(file, "after opening and saving");
        opened.SaveChanges(new() { Items = [entry with { Login = "with past files" }] }, new SaveOptions { VersionInName = true, PastFiles = 3 }); Strong(opened.FilePath, "with the version in the name");
        foreach (string past in Directory.GetFiles(root, "key*.kdbx")) Strong(past, "in " + Path.GetFileName(past));
    });
    Test("folder colors and icons: kept inside the file, inherited, unknown ones never lost", () => FolderLookTests.Run(root, password));
    Test("first start is in English, an existing settings file without a language stays Russian", () => FirstStartTests.Run(root));
    Test("basket: nothing goes away early or comes back by itself, doubts about the clock keep everything", () => BasketTests.Run(root, password));
    Test("window layout roundtrip keeps sizes and mode and stores nothing else", () =>
    {
        string file = Path.Combine(root, WindowLayout.FileName);
        Check(WindowLayoutStore.Load(file) == new WindowLayout(), "A missing layout file did not give defaults");
        var saved = new WindowLayout
        {
            Left = 40, Top = 30, Width = 1300, Height = 800, CompactWidth = 480, CompactHeight = 700,
            Maximized = true, Compact = true, FoldersWidth = 200, ListWidth = 330,
            FolderSort = FolderSort.NameDescending, DefaultItemSort = ItemSort.ModifiedNewest
        };
        Check(WindowLayoutStore.Save(file, saved), "The layout file was not written");
        Check(WindowLayoutStore.Load(file) == saved, "Layout roundtrip differs");
        var remembered = WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080));
        Check(remembered.FolderSort == FolderSort.NameDescending && remembered.DefaultItemSort == ItemSort.ModifiedNewest,
            "The chosen sort order was not remembered");
        foreach (var sort in Enum.GetValues<ItemSort>())
        {
            WindowLayoutStore.Save(file, saved with { DefaultItemSort = sort });
            Check(WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)).DefaultItemSort == sort, "An item sort order was lost");
        }
        WindowLayoutStore.Save(file, saved);
        string json = File.ReadAllText(file);
        Check(!json.Contains("kdbx", StringComparison.OrdinalIgnoreCase) && !json.Contains(root, StringComparison.Ordinal) &&
            !json.Contains(password, StringComparison.Ordinal), "The layout file contains more than sizes and mode");
        Check(!WindowLayoutStore.Save(Path.Combine(root, "missing-directory", WindowLayout.FileName), saved),
            "An unwritable layout path did not report failure");
    });
    Test("damaged window layout files fall back to defaults", () =>
    {
        string file = Path.Combine(root, "damaged-" + WindowLayout.FileName);
        foreach (string content in new[] { "", "{", "null", "[1,2]", "{\"Width\":\"wide\"}", "{\"Compact\":7}", "\0\0\0", new string('x', 20000) })
        {
            File.WriteAllText(file, content);
            Check(WindowLayoutStore.Load(file) == new WindowLayout(), "A damaged layout file was not replaced by defaults");
        }
        File.WriteAllText(file, "{\"Width\":99999,\"Height\":-5,\"Left\":50,\"Top\":50,\"FoldersWidth\":5000,\"ListWidth\":1,\"Unknown\":true}");
        var odd = WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080));
        Check(odd.Width is >= WindowLayout.MinWideWidth and <= 1920 && odd.Height == WindowLayout.MinHeight,
            "Out-of-range sizes were not clamped");
        Check(odd.FolderSort == FolderSort.NameAscending && odd.DefaultItemSort == ItemSort.NameAscending,
            "A layout file without a sort order did not give the default order");
        File.WriteAllText(file, "{\"FolderSort\":9,\"ItemSort\":3,\"DefaultItemSort\":-3}");
        var unknown = WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080));
        Check(unknown.FolderSort == FolderSort.NameAscending && unknown.DefaultItemSort == ItemSort.NameAscending,
            "An unknown sort order was not replaced by the default");
        Check(odd.FoldersWidth + odd.ListWidth + WindowLayout.MinEditorWidth <= odd.Width &&
            odd.ListWidth >= WindowLayout.MinListWidth && odd.FoldersWidth >= WindowLayout.MinFoldersWidth,
            "Area widths left no room for the editor");
    });
    Test("window position outside the screens is centered instead", () =>
    {
        var screen = new WindowLayout.Area(0, 0, 1920, 1080);
        var inside = new WindowLayout { Left = 100, Top = 80 }.Normalize(screen);
        Check(inside.Left == 100 && inside.Top == 80, "A visible position was discarded");
        foreach (var (left, top) in new (double?, double?)[] { (5000, 80), (-3000, 80), (100, 4000), (100, -500), (null, 80), (double.NaN, 80), (1900, 80) })
        {
            var moved = new WindowLayout { Left = left, Top = top }.Normalize(screen);
            Check(moved.Left is null && moved.Top is null, "An unreachable position was kept");
        }
        var second = new WindowLayout { Left = -1500, Top = 200 }.Normalize(new(-1920, 0, 3840, 1080));
        Check(second.Left == -1500, "A position on a second screen to the left was discarded");
        var small = new WindowLayout { Width = 3000, Height = 2000, CompactWidth = 100 }.Normalize(new(0, 0, 1280, 720));
        Check(small.Width == 1280 && small.Height == 720 && small.CompactWidth == WindowLayout.MinCompactWidth,
            "Sizes were not limited by the screen");
    });
    Test("sorting follows the interface language and ignores case", () =>
    {
        var ru = System.Globalization.CultureInfo.GetCultureInfo("ru");
        VaultItem Item(string title, int? day = null) => new(title, "f", ItemKind.Login, title)
            { Modified = day is { } d ? new DateTime(2026, 1, d, 0, 0, 0, DateTimeKind.Utc) : null };
        string Order(ItemSort sort, params VaultItem[] items) =>
            string.Join(",", VaultSorting.SortItems(items, sort, ru).Select(item => item.Title));

        // Ordinal order would put capitals first and "ё" after "я".
        var names = new[] { Item("яблоко"), Item("Груша"), Item("банан"), Item("ёлка"), Item("Арбуз"), Item("дом"), Item("вишня") };
        Check(Order(ItemSort.NameAscending, names) == "Арбуз,банан,вишня,Груша,дом,ёлка,яблоко", "Cyrillic titles are not sorted A to Z");
        Check(Order(ItemSort.NameAscending, Item("beta"), Item("Alpha"), Item("gamma"), Item("Delta")) == "Alpha,beta,Delta,gamma",
            "Latin titles are sorted with capitals first");
        Check(Order(ItemSort.NameAscending, Item("почта"), Item("Почта"), Item("ПОЧТА")) ==
            Order(ItemSort.NameAscending, Item("ПОЧТА"), Item("Почта"), Item("почта")), "Titles that differ only by case have no stable order");

        var dated = new[] { Item("b", 2), Item("a", 3), Item("c", 1), Item("new") };
        Check(Order(ItemSort.ModifiedNewest, dated) == "new,a,b,c", "Newest first is wrong or hides an unsaved item");
        Check(Order(ItemSort.ModifiedNewest, Item("б", 5), Item("А", 5)) == "А,б", "Equal dates are not ordered by title");
        Check(VaultSorting.SortItems([new("1", "f", ItemKind.Text, " "), Item("Яма")], ItemSort.NameAscending, ru,
            item => string.IsNullOrWhiteSpace(item.Title) ? "Новый файл" : item.Title)[0].Id == "1", "The shown title of an untitled draft is ignored");

        FolderInfo[] folders =
        [
            new("r", "root"), new("1", "яблоки", "r", "яблоки"), new("2", "Банки", "r", "Банки"),
            new("21", "Банки / почта", "2", "почта"), new("22", "Банки / Архив", "2", "Архив"), new("3", "ёлки", "r", "ёлки")
        ];
        string Tree(FolderSort sort) => string.Join(",", VaultSorting.SortFolders(folders, sort, ru).Select(f => f.Id));
        Check(Tree(FolderSort.NameAscending) == "r,2,22,21,3,1", "Folders are not sorted A to Z on each level");
        Check(Tree(FolderSort.NameDescending) == "r,1,3,2,21,22", "Folders are not sorted Z to A on each level");
        Check(VaultSorting.SortFolders(session.Folders, FolderSort.NameDescending, ru).Count == session.Folders.Count &&
            VaultSorting.SortFolders(session.Folders, FolderSort.NameDescending, ru)[0].Id == session.Folders[0].Id,
            "Sorting lost a folder or moved the root");
    });
    Test("modification time comes from the vault and sorting writes nothing", () =>
    {
        string file = Path.Combine(root, "synthetic-dates.kdbx");
        using var dates = TestVault.Create(file, password);
        string target = dates.Folders[1].Id;
        var before = DateTime.UtcNow.AddSeconds(-2);
        var entry = new VaultItem("000000000000000000000000000000A1", target, ItemKind.Login, "Synthetic dated", Password: "Fictional-secret-112!");
        var blank = new VaultItem("000000000000000000000000000000A2", target, ItemKind.Login, "Synthetic without password");
        dates.SaveItems([entry, blank]);
        using var reopened = VaultSession.Open(file, password);
        var listed = reopened.Items.Single(item => item.Id == entry.Id);
        Check(listed.Modified is { Kind: DateTimeKind.Utc } modified && modified >= before && modified <= DateTime.UtcNow.AddSeconds(2),
            "The modification time was not read from the vault");
        Check(reopened.GetItem(entry.Id).Modified == listed.Modified && reopened.GetItem(entry.Id) == entry,
            "The modification time changed the item's contents or differs between reads");
        Check(listed.Password.Length == 0 && listed.HasPassword && !reopened.Items.Single(item => item.Id == blank.Id).HasPassword &&
            entry.WithoutPassword() is { Password: "", HasPassword: true }, "Lists do not know whether an entry has a password");
        byte[] bytes = File.ReadAllBytes(file);
        foreach (var sort in Enum.GetValues<ItemSort>())
            VaultSorting.SortItems(reopened.Items, sort, System.Globalization.CultureInfo.InvariantCulture);
        VaultSorting.SortFolders(reopened.Folders, FolderSort.NameDescending, System.Globalization.CultureInfo.InvariantCulture);
        Check(bytes.SequenceEqual(File.ReadAllBytes(file)), "Sorting changed the vault file");
    });
    Test("only well-formed http and https addresses may be opened", () =>
    {
        foreach (string good in new[] { "https://example.com", "http://example.com/path?q=1", " HTTPS://Mail.Example.com:8443/ ", "https://пример.example" })
            Check(SiteAddress.TryGetWebUri(good, out var uri) && uri.Scheme is "http" or "https", "A web address was rejected: " + good);
        foreach (string? bad in new[] { null, "", "   ", "example.com", "www.example.com", "ftp://example.com", "file:///C:/Windows/notepad.exe",
            "C:\\Windows\\notepad.exe", "javascript:alert(1)", "http://", "http:example.com", "https://exa mple.com",
            "mailto:demo@example.com", "\\\\server\\share", "cmd /c calc", "https://example.com\ncalc" })
            Check(!SiteAddress.TryGetWebUri(bad, out _), "A non-web address was accepted: " + bad);
    });
    Test("text matches are found without case, left to right, without overlaps and up to the limit", () =>
    {
        string Starts(string? text, string? query, int limit = int.MaxValue) => string.Join(",", TextMatches.Find(text, query, limit).Select(match => match.Start));
        Check(Starts("Резерв и резервная копия, РЕЗЕРВ", "резерв") == "0,9,26", "Cyrillic matches are case sensitive or misplaced");
        Check(Starts("aaaa", "aa") == "0,2" && Starts("abcabc", "ABC", 1) == "0", "Matches overlap or ignore the limit");
        Check(Starts("text", "") == "" && Starts("", "x") == "" && Starts(null, "x") == "" && Starts("text", null) == "" &&
            Starts("text", "missing") == "", "An empty query or text produced matches");
    });
    Test("search finds the same letters in the other alphabet and marks exactly the characters found", () =>
    {
        string Found(string text, string query) => string.Join("|", TextMatches.Find(text, new(query, BothAlphabets: true)).Select(match => text.Substring(match.Start, match.Length)));
        Check(Found("Канал ТГ и TG", "tg") == "ТГ|TG" && Found("Канал ТГ и TG", "тг") == "ТГ|TG", "tg and ТГ do not find each other");
        Check(Found("Yandex, Яндекс", "яндекс") == "Yandex|Яндекс" && Found("Yandex, Яндекс", "YANDEX") == "Yandex|Яндекс" &&
            Found("Мой Telegram", "телеграм") == "Telegram", "Whole names in the other alphabet are not found");
        Check(Found("Щука и чашка", "chashka") == "чашка" && Found("Соль.", "sol") == "Соль" && Found("Schuka", "щука") == "Schuka",
            "Letters spelled with several Latin letters or with none are marked wrong");
        Check(Found("Каша", "as") == "" && Found("Каша", "ash") == "аш" && Found("Каша", "ha") == "", "A part of one letter was found");
        Check(Found("Тест test", "t") == "t|t" && Found("Тест test", "т") == "Т|т" && Found("подъезд ь", "ь") == "ь",
            "A single letter must be searched for as typed");
        Check(TextMatches.Contains("что угодно", "") && TextMatches.Contains("Сервер ТГ", new("tg", true)) && !TextMatches.Contains("Сервер", new("tg", true)),
            "The filter disagrees with the marks");
        Check(!TextMatches.Contains("Сервер ТГ", "tg") && TextMatches.Find("Сервер ТГ", "tg").Count == 0, "The other alphabet is searched without its setting");
    });
    Test("a query typed with the wrong keyboard layout is corrected in both directions", () =>
    {
        Check(TextMatches.InOtherLayout("щкфсду") == "oracle" && TextMatches.InOtherLayout("ЩКФСДУ") == "oracle" &&
            TextMatches.InOtherLayout("gjxnf") == "почта" && TextMatches.InOtherLayout(",fyr") == "банк", "A layout was not corrected");
        Check(TextMatches.InOtherLayout("сдщгвюсщь") == "cloud.com" && TextMatches.InOtherLayout("ызк 2026") == "spr 2026",
            "Punctuation, digits or spaces were corrected wrong");
        Check(TextMatches.InOtherLayout("щ") is null && TextMatches.InOtherLayout("") is null && TextMatches.InOtherLayout("2026") is null,
            "A query that cannot be corrected was changed");
        Check(new WindowLayout() is { SearchBothAlphabets: false, SearchOtherLayout: false }, "The search settings are on by default");
        string file = Path.Combine(root, "search-" + WindowLayout.FileName);
        var chosen = new WindowLayout { SearchBothAlphabets = true, SearchOtherLayout = true };
        Check(WindowLayoutStore.Save(file, chosen) && WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)) is
            { SearchBothAlphabets: true, SearchOtherLayout: true }, "The search settings were not remembered");
    });
    chained = true; // It looks for an entry of the first vault.
    Test("quick search finds titles, logins, sites and text, ignores case and never looks at passwords", () =>
    {
        var ru = System.Globalization.CultureInfo.GetCultureInfo("ru");
        VaultItem[] items =
        [
            new("1", "f", ItemKind.Login, "Почта (пример)", "demo.user@example.com", "Fictional-ПОЧТА-555", "https://mail.example.com"),
            new("2", "f", ItemKind.Login, "Рабочий портал", "i.ivanov@example.org", "Секретный-ёжик-pochta", "https://portal.example.org", "Заметка про ПОЧТУ"),
            new("3", "f", ItemKind.Text, "Настройки.txt", Text: "Сервер почты: mail.example.com"),
            new("4", "f", ItemKind.Login, "Форум", "kaktus_demo", "Fictional-secret-zzz")
        ];
        string Ids(string query) => string.Join(",", VaultSearch.Find(items, query, ru).Select(item => item.Id));
        string IdsBoth(string query) => string.Join(",", VaultSearch.Find(items, new(query, BothAlphabets: true), ru).Select(item => item.Id));
        Check(Ids("ёжик") == "" && Ids("pochta") == "" && IdsBoth("pochta") == "1" && Ids("secret-zzz") == "" && Ids("555") == "",
            "The search of the viewer looked at a password");
        Check(Ids("ПОЧТ") == "1,3,2" && Ids("почт") == "1,3,2" && Ids("  Почт ") == "1,3,2",
            "Cyrillic search is case sensitive or does not put title matches first");
        Check(Ids("MAIL.EXAMPLE") == "3,1", "Latin search over the site and the text is case sensitive");
        Check(IdsBoth("nastroyki") == "3" && IdsBoth("кактус") == "4" && IdsBoth("форум") == "4" && IdsBoth("forum") == "4" && Ids("forum") == "",
            "The search of the viewer does not find titles in the other alphabet");
        Check(Ids("portal.example") == "2" && Ids("KAKTUS") == "4" && Ids("сервер") == "3", "Site, login or text was not searched");
        Check(Ids("") == "3,1,2,4" && Ids("нет такого") == "", "An empty query must find everything, a missing word nothing");
        Check(VaultSearch.Find(session.Items, "Fictional-secret-761", ru).Count == 0 &&
            VaultSearch.Find(session.Items, "synthetic title", ru).Count == 1, "Search over a real vault list is wrong");
    });
    chained = false;
    Test("recent vault files: at most five, newest first, only paths and times", () =>
    {
        var start = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);
        string Vault(string name) => Path.Combine(root, name + ".kdbx");
        var recent = RecentVaultList.Empty;
        for (int i = 1; i <= 7; i++) recent = recent.Touch(Vault("vault" + i), start.AddHours(i));
        string Names(RecentVaultList list) => string.Join(",", list.Select(item => Path.GetFileNameWithoutExtension(item.Path)));
        Check(recent.Count == RecentVaultList.Max && Names(recent) == "vault7,vault6,vault5,vault4,vault3", "The list is not the five newest");
        recent = recent.Touch(Vault("VAULT4"), start.AddHours(10));
        Check(Names(recent) == "VAULT4,vault7,vault6,vault5,vault3", "Reopening a file did not move it to the top once");
        Check(recent.Touch("relative.kdbx", start) == recent && recent.Touch(Path.Combine(root, "notes.txt"), start) == recent &&
            recent.Touch("", start) == recent, "A relative path or a non-vault file got into the list");
        Check(Names(recent.Remove(Vault("vault6"))) == "VAULT4,vault7,vault5,vault3", "Removing from the list failed");

        string file = Path.Combine(root, "recent-" + WindowLayout.FileName);
        var layout = new WindowLayout { RecentVaults = recent };
        Check(WindowLayoutStore.Save(file, layout) && WindowLayoutStore.Load(file) == layout, "The recent list did not survive a roundtrip");
        Check(WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)).RecentVaults == recent, "Normalizing changed a valid list");
        using (var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)))
        {
            var stored = document.RootElement.GetProperty("RecentVaults").EnumerateArray().ToArray();
            Check(stored.Length == 5 && stored.All(entry =>
                entry.EnumerateObject().Select(property => property.Name).SequenceEqual(["Path", "OpenedUtc"]) &&
                entry.GetProperty("Path").GetString()!.EndsWith(".kdbx", StringComparison.OrdinalIgnoreCase)),
                "A recent entry holds more than its path and time");
        }
        Check(!File.ReadAllText(file).Contains(password, StringComparison.Ordinal), "The settings file contains a password");

        // Damaged settings: a wrong entry is skipped, a wrong list gives an empty one, a broken file the defaults.
        string Entry(string path, string time) => "{\"Path\":" + System.Text.Json.JsonSerializer.Serialize(path) + ",\"OpenedUtc\":\"" + time + "\"}";
        File.WriteAllText(file, "{\"Width\":1300,\"RecentVaults\":[{\"Path\":5}, null, 7, " + Entry(Vault("bad-time"), "yesterday") + ", " +
            Entry("relative.kdbx", "2026-01-01T00:00:00Z") + ", " + Entry(Vault("note") + ".txt", "2026-01-01T00:00:00Z") + ", " +
            "{\"Path\":" + System.Text.Json.JsonSerializer.Serialize(Vault("ok")) + ",\"OpenedUtc\":\"2026-01-02T00:00:00Z\",\"Password\":\"x\"}, " +
            Entry(Vault("OK"), "2026-01-01T00:00:00Z") + "]}");
        var damaged = WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080));
        Check(damaged.Width == 1300 && Names(damaged.RecentVaults) == "ok" && damaged.RecentVaults[0].OpenedUtc == new DateTime(2026, 1, 2),
            "Damaged recent entries were not skipped one by one");
        WindowLayoutStore.Save(file, damaged);
        Check(!File.ReadAllText(file).Contains("\"Password\"", StringComparison.Ordinal), "An unknown field of a recent entry was written back");
        foreach (string content in new[] { "{\"RecentVaults\":\"C:\\\\a.kdbx\"}", "{\"RecentVaults\":null}", "{\"RecentVaults\":{}}", "{\"RecentVaults\":[" })
        {
            File.WriteAllText(file, content);
            Check(WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)).RecentVaults.Count == 0, "A damaged recent list was not emptied: " + content);
        }
        var many = string.Join(",", Enumerable.Range(1, 20).Select(i => Entry(Vault("many" + i), $"2026-01-{i:00}T00:00:00Z")));
        File.WriteAllText(file, "{\"RecentVaults\":[" + many + "]}");
        Check(Names(WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)).RecentVaults) == "many20,many19,many18,many17,many16",
            "A long hand-edited list was not cut to the five newest");
    });
    Test("version list: newest first, current and newest marks, next file", () =>
    {
        string folderPath = Path.Combine(root, "version-list");
        Directory.CreateDirectory(folderPath);
        string Make(string name, int size, int day)
        {
            string file = Path.Combine(folderPath, name);
            File.WriteAllBytes(file, new byte[size]);
            File.SetLastWriteTimeUtc(file, new DateTime(2026, 10, day, 12, 0, 0, DateTimeKind.Utc));
            return file;
        }
        Make("personal_2026-09-30_v9.kdbx", 10, 1);
        Make("personal_2026-10-14_v10.kdbx", 2048, 14);
        string current = Make("personal_2026-10-28_v11.kdbx", 3000, 28);
        string latest = Make("Personal_2026-11-05_v12.kdbx", 5000, 30);
        Make("other_2026-11-05_v20.kdbx", 1, 2);
        Make("personal_2026-11-05_v13.kdbx.bak", 1, 3);
        Make("personal.txt", 1, 4);
        var list = VaultVersions.List(current, 11);
        Check(string.Join(",", list.Select(file => file.Number)) == "12,11,10,9", "The series is not listed newest first or has strangers");
        Check(list.Single(file => file.IsCurrent).Path == current && list.Single(file => file.IsLatest).Path == latest,
            "The open file or the newest file is not marked");
        Check(list.Single(file => file.Number == 10) is { Size: 2048 } ten && ten.ModifiedUtc == new DateTime(2026, 10, 14, 12, 0, 0),
            "Size or time on disk is wrong");
        Check(VaultVersions.LatestNumber(current) == 12 && VaultVersions.Next(11, 12) == 13 && VaultVersions.Next(11) == 12, "The next number is wrong");
        string plain = Make("plain.kdbx", 1, 5);
        Check(VaultVersions.List(plain, 4) is [{ Number: 4, IsCurrent: true, IsLatest: true }] && VaultVersions.LatestNumber(plain) == 0, "A file outside a series is not listed alone");
        Check(VaultVersions.List(latest, 12).Single(file => file.IsCurrent).IsLatest, "The newest open file is not marked as newest");
        // An open file has the number from inside; {name}.kdbx belongs to the series, its number is known only while it is open.
        Check(VaultVersions.List(current, 15) is [{ Number: 15, IsCurrent: true, IsLatest: true }, { Number: 12, IsLatest: false }, ..], "The open file is not listed with its own number");
        string unnumbered = Make("personal.kdbx", 1, 6);
        Check(string.Join(",", VaultVersions.List(current, 11).Select(file => file.Number)) == "12,11,10,9,0" && string.Join(",", VaultVersions.List(unnumbered, 20).Select(file => file.Number)) == "20,12,11,10,9", "The file without a number is missing from its series");
        Check(VaultVersions.FindNewer(unnumbered, 20) is null && VaultVersions.FindNewer(unnumbered, 12) is null && VaultVersions.FindNewer(unnumbered, 11) == latest, "A file without a number is compared wrongly");
    });
    Test("password generator: length, sets, similar characters, strength", () =>
    {
        const string similar = PasswordGenerator.SimilarChars;
        var all = new PasswordOptions();
        Check(all.Length == 20 && all.Upper && all.Lower && all.Digits && all.Symbols && !all.ExcludeSimilar, "Wrong defaults");
        foreach (int length in new[] { 8, 20, 64 })
            for (int i = 0; i < 200; i++)
            {
                string generated = PasswordGenerator.Generate(all with { Length = length });
                Check(generated.Length == length, "Wrong length");
                Check(generated.Any(char.IsAsciiLetterUpper) && generated.Any(char.IsAsciiLetterLower) && generated.Any(char.IsAsciiDigit) &&
                    generated.Any(c => PasswordGenerator.SymbolSet.Contains(c)), "A chosen set is missing: " + length);
            }
        Check(PasswordGenerator.Generate(all with { Length = 3 }).Length == 8 && PasswordGenerator.Generate(all with { Length = 500 }).Length == 64,
            "The length was not kept within 8–64");
        var noSimilar = all with { ExcludeSimilar = true, Length = 64 };
        for (int i = 0; i < 300; i++)
            Check(!PasswordGenerator.Generate(noSimilar).Any(c => similar.Contains(c)), "A similar character got in");
        foreach (var options in new[]
        {
            new PasswordOptions { Upper = false, Lower = false, Symbols = false },
            new PasswordOptions { Upper = false, Digits = false },
            new PasswordOptions { Lower = false, Digits = false, Symbols = false, ExcludeSimilar = true },
            new PasswordOptions { Upper = false, Lower = false, Digits = false }
        })
        {
            string allowed = string.Concat(PasswordGenerator.Sets(options));
            var seen = new HashSet<char>();
            for (int i = 0; i < 300; i++)
            {
                string generated = PasswordGenerator.Generate(options with { Length = 64 });
                Check(generated.All(c => allowed.Contains(c)), "A character outside the chosen sets");
                seen.UnionWith(generated);
            }
            Check(seen.Count == allowed.Length, "Some allowed characters never appear: the choice is not uniform");
        }
        Check(PasswordGenerator.Sets(new PasswordOptions { Digits = false, Symbols = false, Upper = false }).Single() == PasswordGenerator.LowerSet,
            "Only lowercase was not the only set");
        var none = new PasswordOptions { Upper = false, Lower = false, Digits = false, Symbols = false };
        Check(!PasswordGenerator.CanGenerate(none) && PasswordGenerator.EntropyBits(none) == 0, "No sets must disable the generator");
        try { PasswordGenerator.Generate(none); throw new Exception("Generated without sets"); }
        catch (InvalidOperationException) { }
        Check(PasswordGenerator.AlphabetSize(all) == 26 + 26 + 10 + PasswordGenerator.SymbolSet.Length, "Wrong alphabet size");
        Check(PasswordGenerator.AlphabetSize(all with { ExcludeSimilar = true }) == PasswordGenerator.AlphabetSize(all) - 5, "Similar characters not removed");
        Check(Math.Abs(PasswordGenerator.EntropyBits(new PasswordOptions { Length = 10, Upper = false, Lower = false, Symbols = false }) - 10 * Math.Log2(10)) < 1e-9,
            "Entropy is not length × log2(alphabet)");
        Check(PasswordGenerator.Strength(49.9) == PasswordStrength.Weak && PasswordGenerator.Strength(50) == PasswordStrength.Medium &&
            PasswordGenerator.Strength(80) == PasswordStrength.Medium && PasswordGenerator.Strength(80.1) == PasswordStrength.Strong,
            "Wrong strength thresholds");
        Check(PasswordGenerator.Strength(PasswordGenerator.EntropyBits(new PasswordOptions { Length = 8, Upper = false, Symbols = false, Digits = false })) == PasswordStrength.Weak &&
            PasswordGenerator.Strength(PasswordGenerator.EntropyBits(new PasswordOptions { Length = 12 })) == PasswordStrength.Medium &&
            PasswordGenerator.Strength(PasswordGenerator.EntropyBits(all)) == PasswordStrength.Strong, "Strength of typical settings is wrong");

        string file = Path.Combine(root, "generator-" + WindowLayout.FileName);
        var layout = new WindowLayout { Generator = new PasswordOptions { Length = 33, Symbols = false, ExcludeSimilar = true } };
        Check(WindowLayoutStore.Save(file, layout) && WindowLayoutStore.Load(file) == layout, "Generator settings did not survive a roundtrip");
        File.WriteAllText(file, "{\"Generator\":{\"Length\":1000,\"Upper\":false}}");
        var loaded = WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)).Generator;
        Check(loaded.Length == 64 && !loaded.Upper && loaded.Lower, "A hand-edited length was not clamped");
        File.WriteAllText(file, "{\"Generator\":null}");
        Check(WindowLayoutStore.Load(file).Normalize(new(0, 0, 1920, 1080)).Generator == new PasswordOptions(), "A missing generator block broke defaults");
    });
    Test("text lines: only '# ' headings and '---' separators", () =>
    {
        MarkupKind? Kind(string line) => TextMarkup.Classify(line);
        Check(Kind("# Заголовок") == MarkupKind.Heading && Kind("# ") == MarkupKind.Heading, "'# x' is not a heading");
        foreach (string plain in new[] { "#x", "## x", " # x", "#", "**bold**", "- item", "", "--", "----", "--- x", "-- -", "x ---" })
            Check(Kind(plain) is null, "Plain text was marked: " + plain);
        foreach (string separator in new[] { "---", "  ---", "---   ", "\t--- " })
            Check(Kind(separator) == MarkupKind.Separator, "A separator with spaces was not found: " + separator);

        string text = "# Домашний Wi-Fi\r\nСеть: Primer-Home\r\n---\n## не заголовок\r  ---  \r\n# Гостевая\n----";
        var lines = TextMarkup.Parse(text);
        Check(lines.Count == 4 && lines.Select(line => text.Substring(line.Start, line.Length)).SequenceEqual(
            ["# Домашний Wi-Fi", "---", "  ---  ", "# Гостевая"]) &&
            lines.Select(line => line.Kind).SequenceEqual([MarkupKind.Heading, MarkupKind.Separator, MarkupKind.Separator, MarkupKind.Heading]),
            "Parsing found wrong lines");
        Check(TextMarkup.Parse("").Count == 0 && TextMarkup.Parse("---\r\n").Single().Length == 3, "Edge lines are wrong");

        // Heading button: adds "# " to the caret's line, removes it again, the caret stays on its character.
        string note = "first\r\nsecond line\r\nthird";
        var add = TextMarkup.ToggleHeading(note, 10);
        string added = TextMarkup.Apply(note, add);
        Check(added == "first\r\n# second line\r\nthird" && add.Caret == 12, "Heading was not added to the caret line");
        var remove = TextMarkup.ToggleHeading(added, add.Caret);
        Check(TextMarkup.Apply(added, remove) == note && remove.Caret == 10, "Heading was not removed");
        Check(TextMarkup.Apply("## x", TextMarkup.ToggleHeading("## x", 0)) == "# ## x", "'##' was treated as a heading");
        Check(TextMarkup.ToggleHeading("# x", 1).Caret == 0, "A caret inside '# ' went before the line");

        // Separator button: a "---" line after the caret's line, with the text's own line break.
        var middle = TextMarkup.InsertSeparator(note, 2);
        Check(TextMarkup.Apply(note, middle) == "first\r\n---\r\nsecond line\r\nthird" && middle.Caret == 12, "Separator inside the text is wrong");
        var last = TextMarkup.InsertSeparator("a\nb", 3);
        Check(TextMarkup.Apply("a\nb", last) == "a\nb\n---\n" && last.Caret == 8, "Separator at the end is wrong");
        Check(TextMarkup.Apply("", TextMarkup.InsertSeparator("", 0)) == "\r\n---\r\n", "Separator in an empty text is wrong");

        // Stored as typed: markup is only a way of showing the text. KDBX is XML and has always kept every
        // line break as "\n" (before markup too), so the byte-for-byte check uses "\n" texts.
        string stored = "# Заголовок\n---\nтекст ## **x**\n  ---\t\n#без пробела\n----\n# ";
        string markupPath = Path.Combine(root, "markup.kdbx");
        string id = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        using (var vault = TestVault.Create(markupPath, password))
            vault.SaveItem(new VaultItem(id, vault.Folders[0].Id, ItemKind.Text, "Вымышленные заметки.txt", Text: stored));
        using (var reopened = VaultSession.Open(markupPath, password))
            Check(reopened.GetItem(id).Text == stored, "The text changed when saved");
    });
    // Attachments: standard KDBX 4 entry binaries. All bytes below are random or synthetic.
    string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
    byte[] marker = Encoding.ASCII.GetBytes("SYNTHETIC-ATTACHMENT-MARKER-5121");
    byte[] Payload(int size)
    {
        byte[] data = System.Security.Cryptography.RandomNumberGenerator.GetBytes(size);
        marker.CopyTo(data, 0);
        return data;
    }
    Test("attachments: bytes, names and dates survive saving and reopening; the file has no plain bytes", () =>
    {
        string attachPath = Path.Combine(root, "attachments.kdbx");
        string id = NewId(), textFileId = NewId();
        byte[] photo = Payload(300_000), archive = Payload(70_000);
        var added = new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc);
        var item = new VaultItem(id, "", ItemKind.Login, "Договор аренды (пример)", "arendator@example.com")
        {
            Attachments = [new("Фото счётчика (пример).jpg", AttachmentContent.FromBytes(photo), added),
                new("Сканы (пример).zip", AttachmentContent.FromBytes(archive), added)]
        };
        using (var vault = TestVault.Create(attachPath, password))
        {
            item = item with { FolderId = vault.Folders[1].Id };
            vault.SaveItems([item, new VaultItem(textFileId, vault.Folders[1].Id, ItemKind.Text, "Заметка.txt", Text: "x")
                { Attachments = [new("only.pdf", AttachmentContent.FromBytes(Payload(5_000)))] }]);
            Check(vault.FileSize == new FileInfo(attachPath).Length, "FileSize differs from the file on disk");
        }
        byte[] file = File.ReadAllBytes(attachPath);
        KdbxGuard.Validate(file);
        Check(file.AsSpan().IndexOf(marker) < 0 && file.AsSpan().IndexOf(photo.AsSpan(1000, 64)) < 0, "Attachment bytes are in plain form in the file");
        using (var reopened = VaultSession.Open(attachPath, password))
        {
            var back = reopened.GetItem(id);
            // KDBX keeps binaries sorted by name; the app shows them in that one order.
            Check(back.Attachments.Select(a => a.Name).SequenceEqual(["Сканы (пример).zip", "Фото счётчика (пример).jpg"]), "Attachment names or order changed");
            Check(back.Attachments[1].Content.ReadBytes().SequenceEqual(photo) && back.Attachments[0].Content.ReadBytes().SequenceEqual(archive),
                "Attachment bytes differ after reopening");
            Check(back == (back with { Attachments = VaultAttachments.Sorted(back.Attachments.Reverse()) }), "Sorting a reopened list made it look edited");
            Check(back.Attachments.All(a => a.Added == added), "Attachment dates were lost");
            Check(reopened.GetItem(textFileId).Attachments.Single().Added is null, "A text file lost its attachment or got a date");
            Check(reopened.Items.First(x => x.Id == id).AttachmentCount == 2, "The list copy does not know the attachment count");
            // Removing one attachment persists as well; the other stays byte-for-byte.
            reopened.SaveItem(back with { Attachments = [back.Attachments[0]] });
        }
        using (var again = VaultSession.Open(attachPath, password))
        {
            var left = again.GetItem(id).Attachments.Single();
            Check(left.Name == "Сканы (пример).zip" && left.Content.ReadBytes().SequenceEqual(archive), "Removing an attachment damaged the other one");
        }
    });
    chained = true;
    Test("a vault without attachments opens and saves as before", () =>
    {
        // The vault of the first checks was written without attachments.
        using var plain = VaultSession.Open(path, password);
        Check(plain.Items.All(x => x.Attachments.Count == 0), "A vault without attachments shows some");
        var item = plain.GetItem(loginId);
        plain.SaveItem(item with { Title = "SYNTHETIC TITLE 2" });
        using var reopened = VaultSession.Open(path, password);
        Check(reopened.GetItem(loginId).Title == "SYNTHETIC TITLE 2" && reopened.GetItem(loginId).Attachments.Count == 0,
            "Saving a vault without attachments changed it");
    });
    chained = false;
    Test("adding or removing an attachment edits the draft; the same list compares equal", () =>
    {
        var original = new VaultItem(NewId(), "f", ItemKind.Text, "Файл.txt", Text: "x");
        var attachment = new VaultAttachment("a.png", AttachmentContent.FromBytes([1, 2, 3]), DateTime.UtcNow);
        var withAttachment = original with { Attachments = [attachment] };
        Check(withAttachment != original && !withAttachment.Equals(original), "Adding an attachment did not change the item");
        Check(withAttachment == (withAttachment with { Attachments = withAttachment.Attachments.ToList() }), "An equal list of attachments looks edited");
        Check((withAttachment with { Attachments = [] }) == original, "Removing the added attachment did not return to the original");
        Check(withAttachment != (original with { Attachments = [attachment with { Name = "b.png" }] }), "A renamed attachment looks equal");
        Check(new VaultItem(NewId(), "f", ItemKind.Login, " ") { Attachments = [attachment] }.HasContent, "An item with only an attachment is blank");
    });
    Test("a vault named demo_v12.kdbx keeps its name; its former copies are never taken for it", () =>
    {
        const string password = "Fictional-numbered-password!";
        string folder = Path.Combine(root, "numbered-name"); Directory.CreateDirectory(folder); string file = Path.Combine(folder, "demo_v12.kdbx");
        string Names() => string.Join(" ", Directory.GetFiles(folder, "*.kdbx").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        using (var vault = TestVault.Create(file, password)) Check(vault.Version == 12, "The number of the name does not count: " + vault.Version);
        byte[] foreign = [1, 2, 3]; string kept = Path.Combine(folder, "demo_v14.kdbx"); File.WriteAllBytes(kept, foreign); // A file of the user with a name the copies would take.
        for (int n = 1; n <= 7; n++)
        {
            // Opened anew each time, as after closing the program.
            using var vault = VaultSession.Open(file, password);
            Check(n > 2 || vault.Version == 12 + n - 1, "The version when opened: " + vault.Version);
            if (n > 1) Check(vault.Items.Count == n - 1, "An older copy was opened instead of the vault");
            if (n != 1 && vault.Version > 14) Check(vault.FindMain() is null, "A former copy is taken for the vault: " + vault.FindMain()?.Path);
            vault.SaveChanges(new() { Items = [new(NewId(), vault.Folders[1].Id, ItemKind.Login, "Запись " + n)] }, new SaveOptions { PastFiles = 3 });
            Check(vault.FilePath == file && vault.Items.Count == n, "The vault was renamed or lost: " + vault.FilePath);
            Check(File.ReadAllBytes(kept).SequenceEqual(foreign), "A file of the user was replaced");
        }
        Check(Names() == "demo_v12.kdbx demo_v14.kdbx demo_v16.kdbx demo_v17.kdbx demo_v18.kdbx", "The files: " + Names());
        using (var vault = VaultSession.Open(file, password)) Check(vault.Version == 19 && vault.Items.Count == 7, "The vault after seven saves: v." + vault.Version);
        // An opened former copy knows which file is the vault.
        using (var past = VaultSession.Open(Path.Combine(folder, "demo_v18.kdbx"), password)) Check(past.Version == 18 && past.FindMain() is { State: MainState.Healthy, Version: 19 } main && main.Path == file, "The vault of a former copy");
    });
    Test("attachment names get ' (2)', kinds, badges and size limits", () =>
    {
        Check(VaultAttachments.UniqueName(["Договор.pdf"], "Договор.pdf") == "Договор (2).pdf", "No ' (2)' suffix");
        Check(VaultAttachments.UniqueName(["a.zip", "A (2).zip"], "a.zip") == "a (3).zip", "Suffix ignores taken names or case");
        // A former version comes back: its files whatever the limit is now, and the present ones that no history keeps.
        static VaultAttachment Of(string name, params byte[] bytes) => new(name, AttachmentContent.FromBytes(bytes));
        var (together, renamed) = VaultAttachments.WithPresent([Of("doc.pdf", 1), Of("same.bin", 7, 7)], [Of("Doc.pdf", 2, 2), Of("doc (2).pdf", 3, 3, 3), Of("same.bin", 7, 7), Of("other.zip", 4)]);
        Check(string.Join(" | ", together.Select(file => file.Name + "=" + file.Size)) == "doc (2).pdf=3 | Doc (3).pdf=2 | doc.pdf=1 | other.zip=1 | same.bin=2" && renamed.SequenceEqual(["Doc (3).pdf"]),
            "A returned version and the present attachments: " + string.Join(" | ", together.Select(file => file.Name + "=" + file.Size)));
        string limitPath = Path.Combine(root, "limit-lowered.kdbx"); string limitId = NewId();
        using (var vault = TestVault.Create(limitPath, "Fictional-limit-password!"))
        {
            var item = new VaultItem(limitId, vault.Folders[1].Id, ItemKind.Login, "Предел") { Attachments = [Of("scan.png", new byte[800])] };
            vault.SaveChanges(new() { Items = [item] }); vault.SaveChanges(new() { Items = [item with { Attachments = [] }] });
            // The limit became smaller after the version was written: switching back to it must not lose its file.
            var former = vault.GetHistory(limitId).First(version => !version.IsCurrent);
            vault.SaveChanges(new() { Items = [item with { Attachments = VaultAttachments.WithPresent(former.Item!.Attachments, []).Files }], Restored = new Dictionary<string, string> { [limitId] = former.Key } }, new SaveOptions { History = new() { AttachmentBytes = 500 } });
        }
        using (var again = VaultSession.Open(limitPath, "Fictional-limit-password!")) Check(again.GetItem(limitId).Attachments is [{ Name: "scan.png", Size: 800 }], "The file of a returned version is lost after the limit became smaller");
        Check(VaultAttachments.UniqueName([], "fresh.txt") == "fresh.txt" && VaultAttachments.UniqueName(["x"], "x") == "x (2)", "Plain names changed");
        Check(VaultAttachments.KindOf("p.JPEG") == AttachmentKind.Image && VaultAttachments.KindOf("d.pdf") == AttachmentKind.Document &&
            VaultAttachments.KindOf("s.7z") == AttachmentKind.Archive && VaultAttachments.KindOf("bin") == AttachmentKind.Other, "Kinds are wrong");
        Check(VaultAttachments.Badge("p.jpeg") == "JPG" && VaultAttachments.Badge("noext") == "FILE" && VaultAttachments.CanPreview("x.webp") &&
            !VaultAttachments.CanPreview("x.pdf"), "Badges or preview kinds are wrong");
        const long MB = 1024 * 1024;
        Check(VaultAttachments.Check(100 * MB) == SizeCheck.Fine && VaultAttachments.Check(100 * MB + 1) == SizeCheck.Warn &&
            VaultAttachments.Check(512 * MB) == SizeCheck.Warn && VaultAttachments.Check(512 * MB + 1) == SizeCheck.TooLarge, "Size thresholds are not 100 and 512 MB");
        var shared = new VaultAttachment("s.bin", AttachmentContent.FromBytes(new byte[1000]));
        var fresh = new VaultAttachment("n.bin", AttachmentContent.FromBytes(new byte[300]));
        var saved = new VaultItem("1", "f", ItemKind.Text, "t") { Attachments = [shared] };
        Check(VaultAttachments.EstimateSize(5000, [(saved with { Attachments = [fresh] }, saved)]) == 4300 &&
            VaultAttachments.EstimateSize(5000, [(saved with { Attachments = [shared, fresh] }, null)]) == 6300,
            "The size estimate does not add new and subtract removed attachments");
    });
    Test("a save over the size limit is refused and the file stays intact", () =>
    {
        string limitPath = Path.Combine(root, "limit.kdbx");
        string id = NewId();
        using (var first = TestVault.Create(limitPath, password))
            first.SaveItem(new VaultItem(id, first.Folders[1].Id, ItemKind.Text, "Маленький.txt", Text: "до"));
        byte[] before = File.ReadAllBytes(limitPath);
        // The same check as for 512 MB, with a limit just above the current size so the test stays small.
        using var limited = VaultSession.Open(limitPath, password, new AtomicVaultFile(maxFileBytes: before.Length + 50_000));
        var item = limited.GetItem(id);
        var big = item with { Attachments = [new("большой.bin", AttachmentContent.FromBytes(Payload(200_000)))] };
        try { limited.SaveItem(big); throw new Exception("An oversized vault was written"); }
        catch (VaultException ex) { Check(ex.Message.Contains("512 МБ") && ex.Message.Contains("не изменён"), "The refusal does not explain itself"); }
        Check(before.SequenceEqual(File.ReadAllBytes(limitPath)) && limited.FileSize == before.Length, "A refused save changed the file");
        Check(!Directory.EnumerateFiles(root, "limit.kdbx.*.tmp").Any(), "A refused save left a temporary file");
        limited.SaveItem(item with { Text = "после" });
        using var reopened = VaultSession.Open(limitPath, password);
        Check(reopened.GetItem(id).Text == "после" && reopened.GetItem(id).Attachments.Count == 0, "The vault did not work after a refusal");
    });
    Test("a junk file over 512 MB is rejected before anything is read or decrypted", () =>
    {
        string junk = Path.Combine(root, "junk-over-limit.kdbx");
        using (var stream = new FileStream(junk, FileMode.CreateNew)) stream.SetLength(AtomicVaultFile.MaxFileBytes + 1L);
        try
        {
            var effort = new Effort();
            long memory = GC.GetAllocatedBytesForCurrentThread();
            try { using var opened = VaultSession.Open(junk, password); throw new Exception("A junk file was opened"); }
            catch (VaultException ex) { Check(ex.Message.Contains("512 МБ"), "The size error does not name the limit"); }
            Check(GC.GetAllocatedBytesForCurrentThread() - memory < 16 * 1024 * 1024 && effort.Under(2000),
                "The junk file was read into memory before the size check");
            Check(new FileInfo(junk).Length == AtomicVaultFile.MaxFileBytes + 1L, "The junk file was changed");
        }
        finally { File.Delete(junk); }
        // A junk file under the limit is still rejected by the header guard before decryption.
        string small = Path.Combine(root, "junk-small.kdbx");
        File.WriteAllBytes(small, Payload(4096));
        Reject(() => VaultSession.Open(small, password), "Junk under the limit was accepted");
        Reject(() => KdbxGuard.Validate(File.ReadAllBytes(small)), "The header guard accepted junk");
    });
    Test("export lists attachment names and sizes, never their bytes; search finds names, not contents", () =>
    {
        string exportVault = Path.Combine(root, "export-attachments.kdbx");
        string id = NewId();
        byte[] text = Encoding.UTF8.GetBytes("SECRET-ATTACHMENT-CONTENT-Вымысел " + Convert.ToBase64String(Payload(200)));
        using var vault = TestVault.Create(exportVault, password);
        vault.SaveItem(new VaultItem(id, vault.Folders[1].Id, ItemKind.Text, "Документы.txt", Text: "без вложенного текста")
            { Attachments = [new("Квитанция (пример).txt", AttachmentContent.FromBytes(text), DateTime.UtcNow)] });
        string exportPath = Path.Combine(root, "export-attachments.txt");
        vault.ExportText(exportPath);
        string exported = File.ReadAllText(exportPath);
        Check(exported.Contains("Квитанция (пример).txt") && exported.Contains($"\"Size\": {text.Length}"), "Export does not list the attachment");
        Check(!exported.Contains("SECRET-ATTACHMENT-CONTENT") && !exported.Contains(Convert.ToBase64String(text)[..40]),
            "Export contains the bytes of an attachment");
        var culture = System.Globalization.CultureInfo.GetCultureInfo("ru");
        Check(VaultSearch.Find(vault.Items, "квитанция", culture).Single().Id == id, "The search of the viewer does not look at attachment names");
        Check(VaultSearch.Find(vault.Items, "SECRET-ATTACHMENT", culture).Count == 0, "The search of the viewer looked inside an attachment");
    });
    Test("JSON and text previews: formatted, broken JSON as is with its line, UTF-8 and other encodings", () =>
    {
        Check(TextPreview.KindOf("data.JSON") == PreviewKind.Json && TextPreview.KindOf("a.log") == PreviewKind.Text &&
            TextPreview.KindOf("a.md") == PreviewKind.Text && TextPreview.KindOf("p.png") == PreviewKind.Image &&
            TextPreview.KindOf("d.pdf") == PreviewKind.None && VaultAttachments.CanPreview("x.json") && !VaultAttachments.CanPreview("x.zip"),
            "Preview kinds are wrong");
        byte[] json = Encoding.UTF8.GetBytes("{\"имя\":\"Пример\",\"список\":[1,2],\"вложено\":{\"ok\":true}}");
        byte[] copy = (byte[])json.Clone();
        var formatted = TextPreview.Build(copy, json: true);
        Check(formatted.Formatted && formatted.Warning == TextPreviewWarning.None &&
            formatted.Text.Replace("\r\n", "\n") == "{\n  \"имя\": \"Пример\",\n  \"список\": [\n    1,\n    2\n  ],\n  \"вложено\": {\n    \"ok\": true\n  }\n}",
            "JSON was not indented: " + formatted.Text);
        Check(copy.All(b => b == 0), "The plain copy of the bytes was not cleared");
        byte[] withBom = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("[1]")];
        Check(TextPreview.Build(withBom, json: true) is { Formatted: true, Warning: TextPreviewWarning.None }, "A UTF-8 BOM broke the JSON");
        string broken = "{\n  \"a\": 1,\n  \"b\": oops\n}";
        var bad = TextPreview.Build(Encoding.UTF8.GetBytes(broken), json: true);
        Check(bad.Text == broken && !bad.Formatted && bad.Warning == TextPreviewWarning.InvalidJson && bad.ErrorLine == 3,
            $"Broken JSON is not shown as is with its line: {bad.ErrorLine}");
        var plain = TextPreview.Build(Encoding.UTF8.GetBytes("a;b\n1;2"), json: false);
        Check(plain.Text == "a;b\n1;2" && plain.Warning == TextPreviewWarning.None, "Plain text changed");
        var latin = TextPreview.Build([0x63, 0x61, 0x66, 0xE9, 0x0A], json: false);
        Check(latin.Text == "caf�\n" && latin.Warning == TextPreviewWarning.NotUtf8, "Non-UTF-8 text gave no warning or no replacement");
        Check(TextPreview.FromText("{\"x\":[]}", json: true).Text.Replace("\r\n", "\n") == "{\n  \"x\": []\n}", "Text from the vault was not formatted");

        // Viewing an attachment never changes it: the preview works on a copy.
        var attachment = new VaultAttachment("data.json", AttachmentContent.FromBytes(json));
        TextPreview.Build(attachment.Content.ReadBytes(), json: true);
        Check(attachment.Content.ReadBytes().SequenceEqual(json), "Viewing changed the attachment bytes");
    });
    Test("changes: folders, items, deletions and codes are written in one operation, in an order that works", () =>
    {
        string path1 = Path.Combine(root, "changes.kdbx");
        using var vault = TestVault.Create(path1, password);
        string rootId = vault.Folders[0].Id, personal = vault.Folders[1].Id, work = vault.Folders[2].Id, notes = vault.Folders[3].Id;
        VaultItem Entry2(string title, string folderId) => new(NewId(), folderId, ItemKind.Login, title, "demo", "Fictional-secret-761!");
        var mail = Entry2("Почта", personal); var bank = Entry2("Банк", personal); var forum = Entry2("Форум", notes);
        vault.SaveItems([mail, bank, forum]);
        byte[] before = File.ReadAllBytes(path1);
        string projects = NewId(), inner = NewId();
        // A new folder with a new subfolder, an entry moved there, a folder renamed and moved into the new one, a folder emptied and deleted.
        FolderChange[] folders = [new(inner, new("Внутри", projects)), new(work, new("Служба", projects)), new(projects, new("Проекты", rootId)), new(notes, null)];
        var added = Entry2("Хостинг", inner);
        var code = new OtpCode(NewId(), "Банк", "demo", OtpKey.Parse("GEZDGNBVGY3TQOJQ"));
        var shown = VaultFolders.Apply(vault.Folders, folders);
        Check(shown.Select(folder => folder.Name).SequenceEqual([vault.Folders[0].Name, "Личное", "Проекты", "Проекты / Служба", "Проекты / Внутри"]), "The folders to be are shown wrongly: " + string.Join("|", shown.Select(folder => folder.Name)));
        Check(before.SequenceEqual(File.ReadAllBytes(path1)), "Preparing changes touched the file");
        vault.SaveChanges(new() { Folders = folders, Items = [added, mail with { FolderId = work }], DeletedItems = [forum.Id], Codes = [new(code.Id, code)] });
        using (var reopened = VaultSession.Open(path1, password))
        {
            Check(reopened.Folders.Select(folder => (folder.Id, folder.Name)).Order().SequenceEqual(shown.Select(folder => (folder.Id, folder.Name)).Order()), "The saved folders differ from the shown ones");
            Check(reopened.GetItem(mail.Id).FolderId == work && reopened.GetItem(added.Id).FolderId == inner && reopened.Items.Count == 3 && reopened.Items.All(item => item.Id != forum.Id) && reopened.Codes.Count == 1, "Items did not reach their folders");
        }
        // Folders that change places: the child becomes the parent.
        vault.SaveChanges(new() { Folders = [new(projects, new("Проекты", work)), new(work, new("Служба", rootId))] });
        Check(vault.Folders.Single(folder => folder.Id == inner).Name == "Служба / Проекты / Внутри", "Folders did not change places");
        Check(VaultFolders.CanMove(vault.Folders, work, personal) && !VaultFolders.CanMove(vault.Folders, work, inner) && !VaultFolders.CanMove(vault.Folders, work, work) && !VaultFolders.CanMove(vault.Folders, rootId, work), "Wrong places are allowed for a folder");

        // Whatever cannot be written stops everything: the file and the open vault stay as they were.
        byte[] stable = File.ReadAllBytes(path1);
        var kept = vault.Folders.ToList();
        void Refused(VaultChanges changes, string what)
        {
            Reject(() => vault.SaveChanges(changes), what + " was written");
            Check(stable.SequenceEqual(File.ReadAllBytes(path1)) && vault.Folders.SequenceEqual(kept) && vault.Items.Count == 3, what + " changed something");
        }
        Refused(new() { Items = [bank with { Title = "Другой" }], Folders = [new(personal, null)] }, "Deleting a folder that is not empty");
        Refused(new() { Items = [bank with { Title = "Другой" }], Folders = [new(work, new("Служба", inner))] }, "A ring of folders");
        Refused(new() { Folders = [new(rootId, null)] }, "Deleting the root");
        Refused(new() { Folders = [new(NewId(), new(" ", rootId))] }, "A folder without a name");
        Refused(new() { Items = [Entry2("Без папки", NewId())] }, "An entry in an unknown folder");
        using (File.Open(path1, FileMode.Open, FileAccess.Read, FileShare.None)) Reject(() => vault.SaveChanges(new() { DeletedItems = [bank.Id] }), "A file held by another program was written");
        Check(stable.SequenceEqual(File.ReadAllBytes(path1)) && vault.Items.Count == 3, "A failed write changed the vault");

        // A code that another program put into a folder does not stop deleting the folder and is not lost.
        using (var db = new RawVault(path1, password))
        {
            var entry = db.Entry(code.Id); entry.ParentGroup.Entries.Remove(entry);
            db.Root.GetGroups(true).Single(group => group.Uuid.ToHexString() == personal).AddEntry(entry, true);
            db.Save();
        }
        using (var other = VaultSession.Open(path1, password))
        {
            other.SaveChanges(new() { DeletedItems = [bank.Id], Folders = [new(personal, null)] });
            Check(other.Codes.Single().Generate(3) == code.Generate(3) && other.Folders.All(folder => folder.Id != personal), "Deleting the folder lost the code or failed");
            string next = $"{Path.GetFileNameWithoutExtension(path1)}_v{other.Version + 1}.kdbx";
            Check(other.SaveChanges(new() { DeletedItems = [added.Id] }, versionInName: true) is null && !File.Exists(path1), "The previous file was not deleted after the save");
            Check(Path.GetFileName(other.FilePath) == next && other.Items.Count == 1, "Changes did not go into a new version file");
        }
    });
    Test("vault version: one for every save, kept inside the file, unchanged by opening and by a failed save", () =>
    {
        string folderPath = Path.Combine(root, "vault-version"); Directory.CreateDirectory(folderPath);
        string file = Path.Combine(folderPath, "Demo.kdbx");
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var disk = () => string.Join("|", Directory.GetFiles(folderPath).Order(StringComparer.Ordinal).Select(Path.GetFileName));
        bool fail = false;
        using var vault = TestVault.Create(file, password, new AtomicVaultFile(stage => { if (fail && stage == "before-replace") throw new IOException("Synthetic IO failure"); }));
        string home = vault.Folders[1].Id, work = vault.Folders[2].Id, rootId = vault.Folders[0].Id;
        int Reopened() { using var again = VaultSession.Open(vault.FilePath, password); return again.Version; }
        Check(vault.Version == 1 && Reopened() == 1, "A new vault is not V1");
        var a = new VaultItem(NewId(), home, ItemKind.Login, "Почта Example", "demo"); var b = new VaultItem(NewId(), home, ItemKind.Text, "Сеть.txt", Text: "вымысел");
        vault.SaveItems([a, b]);
        Check(vault.Version == 2 && Reopened() == 2 && vault.FilePath == file && disk() == "Demo.kdbx", "Two new things in one save: not V1 → V2 in the same file");
        // A save is +1 for each kind of edit, however many things and fields are in it.
        void Grows(VaultChanges changes, int by, string what) { int was = vault.Version; vault.SaveChanges(changes); Check(changes.Count == by && vault.Version == was + 1 && Reopened() == was + 1 && vault.Journal.Count(line => line.Version == vault.Version) == by && vault.Journal.Where(line => line.Version == vault.Version).Select(line => line.At).Distinct().Count() == 1, $"{what}: V{was} → V{vault.Version}"); }
        a = a with { Title = "Почта", Login = "demo-2", Password = "Demo-1", Site = "https://example.com", FolderId = work, Expires = new DateOnly(2099, 1, 1) };
        Grows(new() { Items = [a] }, 1, "Several fields and a move of one entry");
        Grows(new() { Items = [b = b with { Text = "вымысел 2" }] }, 1, "A file");
        Grows(new() { Items = [b = b with { FolderId = work }] }, 1, "A moved file");
        string added = NewId(); var code = new OtpCode(NewId(), "Код Demo", "", OtpKey.Parse("GEZDGNBVGY3TQOJQ"));
        Grows(new() { Folders = [new(added, new("Проекты", rootId))] }, 1, "A new folder");
        Grows(new() { Folders = [new(added, new("Планы", home))] }, 1, "A renamed and moved folder");
        Grows(new() { Codes = [new(code.Id, code)] }, 1, "A new code");
        Grows(new() { Codes = [new(code.Id, code with { Title = "Код" })] }, 1, "A renamed code");
        Grows(new() { DeletedItems = [b.Id], Folders = [new(added, null)], Codes = [new(code.Id, null)], Items = [a with { Login = "demo-3" }] }, 4, "A deleted file, folder and code with an edited entry");
        int number = vault.Version;
        byte[] stable = File.ReadAllBytes(file);
        vault.SaveChanges(new()); Check(vault.Version == number && stable.SequenceEqual(File.ReadAllBytes(file)), "Saving nothing wrote the file");
        fail = true;
        foreach (bool inName in new[] { false, true })
        {
            Reject(() => vault.SaveChanges(new() { Items = [a with { Login = "x" }] }, inName), "The failure was not reported");
            Check(vault.Version == number && vault.FilePath == file && Reopened() == number && stable.SequenceEqual(File.ReadAllBytes(file)) && disk() == "Demo.kdbx", "A failed save changed the version or left files");
        }
        fail = false;

        // The version in the name: a new file with the same number inside, the previous one stays as it is.
        string second = SaveAsNew(vault, [a with { Login = "demo-4" }]);
        Check(Path.GetFileName(second) == $"Demo_v{number + 1}.kdbx" && vault.Version == number + 1 && Reopened() == number + 1 && stable.SequenceEqual(File.ReadAllBytes(file)), "The new file has another number or the previous one was changed");
        Check(disk() == $"Demo.kdbx|Demo_v{number + 1}.kdbx", "Unexpected files: " + disk());
        // Without the version in names the numbered file keeps its name while the number inside grows.
        vault.SaveItems([a with { Login = "demo-5" }]);
        Check(vault.FilePath == second && vault.Version == number + 2 && Reopened() == number + 2 && vault.NewerVersionPath is null, "A plain save renamed the numbered file or lost the number inside");
        // A name that is taken: the numbers continue after the greatest one, inside and in the name.
        string taken = Path.Combine(folderPath, $"Demo_v{number + 3}.kdbx"), greater = Path.Combine(folderPath, $"Demo_2026-01-01_v{number + 20}.kdbx");
        File.WriteAllText(taken, "чужой файл"); File.WriteAllText(greater, "чужой файл 2");
        Check(vault.NewerVersionPath == greater, "A greater number in the folder was not noticed");
        SaveAsNew(vault, [a with { Login = "demo-6" }, a with { Id = NewId() }]);
        Check(vault.Version == number + 21 && Path.GetFileName(vault.FilePath) == $"Demo_v{number + 21}.kdbx" && Reopened() == number + 21 && File.ReadAllText(taken) == "чужой файл" && File.ReadAllText(greater) == "чужой файл 2", "A taken name was overwritten or the numbers differ: " + Path.GetFileName(vault.FilePath));

        // Files written before 1.44 have no number inside: the one of the name, or 1. Opening writes nothing.
        foreach (var (name, expected) in new[] { ("Old_2026-01-01_v12.kdbx", 12), ("Plain.kdbx", 1), ("Dated-2026-01-01.kdbx", 1) })
        {
            string old = Path.Combine(folderPath, name);
            File.Copy(file, old);
            using (var raw = new RawVault(old, password)) { Check(raw.Data.Remove("easy-pass-vault:version"), "No version inside the file"); raw.Save(); }
            byte[] before = File.ReadAllBytes(old); var time = File.GetLastWriteTimeUtc(old);
            using var opened = VaultSession.Open(old, password);
            Check(opened.Version == expected && before.SequenceEqual(File.ReadAllBytes(old)) && File.GetLastWriteTimeUtc(old) == time, $"{name}: V{opened.Version}, or opening changed the file");
            opened.SaveItems([opened.GetItem(a.Id) with { Login = "demo-7" }]);
            using var again = VaultSession.Open(old, password);
            Check(again.Version == expected + 1 && again.FilePath == old, $"{name} after a save: V{again.Version}");
        }
        // A program older than 1.44 keeps the number inside and continues the ones of the names: the greater wins.
        string foreign = Path.Combine(folderPath, "Series_2026-01-01_v90.kdbx"); File.Copy(file, foreign);
        using (var opened = VaultSession.Open(foreign, password)) Check(opened.Version == 90, "A greater number in the name was ignored");
        using (var viewer = VaultSession.OpenReadOnly(File.ReadAllBytes(file), "Demo.kdbx", password)) Check(viewer.Version == number, "The read-only session shows another version");
    });
    Test("safe save: a failure at every step leaves the old file, the number and no other files", () =>
    {
        string folderPath = Path.Combine(root, "safe-save"); Directory.CreateDirectory(folderPath);
        string file = Path.Combine(folderPath, "Demo.kdbx"), neighbour = Path.Combine(folderPath, "Demo_2026-01-01_v1.kdbx"), stranger = Path.Combine(folderPath, "Other.kdbx");
        File.WriteAllText(stranger, "чужой файл");
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string? failAt = null; Exception? failure = null; Action<string>? at = null;
        var steps = new List<SaveProgress>();
        using var vault = TestVault.Create(file, password, new AtomicVaultFile(stage => { at?.Invoke(stage); if (stage == failAt) throw failure!; }, busyWait: TimeSpan.FromMilliseconds(300)));
        File.WriteAllText(neighbour, "старый файл серии");
        string home = vault.Folders[1].Id;
        var item = new VaultItem(NewId(), home, ItemKind.Login, "Почта Example", "demo", "Demo-1", Text: "строка\r\nвторая") { Attachments = [new("Схема.png", AttachmentContent.FromBytes(System.Security.Cryptography.RandomNumberGenerator.GetBytes(3_000_000)))] };
        var code = new OtpCode(NewId(), "Код Demo", "", OtpKey.Parse("GEZDGNBVGY3TQOJQ"));
        vault.SaveItems([item], [new(code.Id, code)]);
        byte[] before = File.ReadAllBytes(file); int version = vault.Version;
        string Files() => string.Join("|", Directory.GetFiles(folderPath).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        string filesBefore = Files();
        SaveException Fails(bool inName, SaveFailure reason, SaveStep step, string what)
        {
            steps.Clear();
            try { vault.SaveChanges(new() { Items = [item with { Login = "changed" }] }, inName, progress: steps.Add); }
            catch (SaveException ex)
            {
                Check(ex.Reason == reason && ex.Step == step && ex.Message == SaveException.MessageOf(reason) && ex.PreviousIsAt is null, $"{what}: {ex.Reason} at {ex.Step} instead of {reason} at {step}");
                Check(steps[^1].Step == step, $"{what}: the last reported step is {steps[^1]}");
                Check(before.SequenceEqual(File.ReadAllBytes(file)) && Files() == filesBefore && vault.Version == version && vault.FilePath == file && vault.GetItem(item.Id).Login == "demo" && vault.IsFileUnchanged() == true, $"{what}: something changed: {Files()}");
                return ex;
            }
            throw new Exception(what + " was not reported");
        }
        IOException Win32(int code) => new("Synthetic", unchecked((int)0x80070000) | code);
        foreach (bool inName in new[] { false, true })
        {
            foreach (var (stage, step) in new[] { ("before-write", SaveStep.Write), ("after-flush", SaveStep.Write), ("after-verify", SaveStep.Verify), ("before-replace", SaveStep.Replace) })
            {
                failAt = stage;
                failure = new IOException("Synthetic"); Fails(inName, SaveFailure.Unknown, step, "An unknown failure at " + stage);
                failure = Win32(112); Check(Fails(inName, SaveFailure.DiskFull, step, "A full disk at " + stage).ErrorCode == unchecked((int)0x80070070), "The error code is lost");
                failure = new UnauthorizedAccessException(); Fails(inName, SaveFailure.AccessDenied, step, "No access at " + stage);
                failure = Win32(21); Fails(inName, SaveFailure.Unavailable, step, "A missing disk at " + stage);
                failure = new OutOfMemoryException(); Fails(inName, SaveFailure.Unknown, step, "No memory at " + stage);
            }
            // The new file is damaged on the disk before the check.
            failAt = null;
            foreach (var (what, damage) in new (string, Action<string>)[] {
                ("A changed byte", temp => { using var stream = new FileStream(temp, FileMode.Open); stream.Position = stream.Length / 2; int value = stream.ReadByte(); stream.Position--; stream.WriteByte((byte)(value ^ 1)); }),
                ("A changed last byte", temp => { using var stream = new FileStream(temp, FileMode.Open); stream.Position = stream.Length - 1; int value = stream.ReadByte(); stream.Position--; stream.WriteByte((byte)(value ^ 1)); }),
                ("A cut file", temp => { using var stream = new FileStream(temp, FileMode.Open); stream.SetLength(stream.Length - 100); }),
                ("An empty file", temp => { using var stream = new FileStream(temp, FileMode.Open); stream.SetLength(0); }),
                ("A longer file", temp => File.AppendAllText(temp, "x")) })
            {
                at = stage => { if (stage == "after-flush") damage(Directory.GetFiles(folderPath, "*.tmp").Single()); if (stage == "before-replace") throw new Exception("A damaged file got through: " + what); };
                Fails(inName, SaveFailure.NotVerified, SaveStep.Verify, what);
            }
            at = null;
        }
        // Windows stopped halfway: the old file has already lost its name. It gets the name back.
        using (var halfway = VaultSession.Open(file, password, new AtomicVaultFile(replaceFile: (temp, main, old) => { File.Move(main, old); throw Win32(1177); }, busyWait: TimeSpan.Zero)))
        {
            try { halfway.SaveItem(item with { Login = "changed" }); throw new Exception("A half-done replacement was not reported"); } catch (SaveException ex) { Check(ex.PreviousIsAt is null && ex.Step == SaveStep.Replace, "The old file did not get its name back"); }
            Check(before.SequenceEqual(File.ReadAllBytes(file)) && Files() == filesBefore, "A half-done replacement left: " + Files());
        }
        // Even that did not work: both files stay, and it is said where the old one is.
        using (var stuck = VaultSession.Open(file, password, new AtomicVaultFile(replaceFile: (temp, main, old) => { File.Move(main, old); held = new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read); throw Win32(1177); }, busyWait: TimeSpan.Zero)))
        {
            try { stuck.SaveItem(item with { Login = "changed" }); throw new Exception("A lost name was not reported"); }
            catch (SaveException ex)
            {
                held!.Dispose();
                Check(ex.PreviousIsAt is { } aside && before.SequenceEqual(File.ReadAllBytes(aside)) && Directory.GetFiles(folderPath, "*.tmp").Length == 2, "The old or the new file is lost");
                using (var saved = VaultSession.Open(Directory.GetFiles(folderPath, "*.tmp").Single(name => name != ex.PreviousIsAt), password)) Check(saved.GetItem(item.Id).Login == "changed", "The new file is not usable");
                File.Delete(Directory.GetFiles(folderPath, "*.tmp").Single(name => name != ex.PreviousIsAt)); File.Move(ex.PreviousIsAt!, file);
            }
        }

        // And without failures: every step once, in order; the check sees everything that was saved.
        steps.Clear(); at = stage => { if (stage is "before-replace" or "after-verify") Check(before.SequenceEqual(File.ReadAllBytes(file)), "The old file changed before the check was over"); };
        Check(vault.SaveChanges(new() { Items = [item with { Login = "demo-2" }] }, progress: steps.Add) is null && steps.SequenceEqual([new(SaveStep.Write), new(SaveStep.Verify), new(SaveStep.Replace)]) && Files() == filesBefore && vault.Version == version + 1, "The steps of a save: " + string.Join(",", steps));
        using (var again = VaultSession.Open(file, password)) Check(again.GetItem(item.Id).Login == "demo-2" && again.Codes.Single().Generate(1) == code.Generate(1), "The saved file has other contents");
        at = null;
        // A name with characters that XML does not hold does not make the check fail for ever.
        vault.SaveChanges(new() { Folders = [new(NewId(), new("Пап\u0001ка\tс\r\nпереносом", vault.Folders[0].Id))] });
    });
    Test("safe save: the comparison sees a difference in every part of the vault", () =>
    {
        string file = Path.Combine(root, "comparison.kdbx");
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var item = new VaultItem(NewId(), "", ItemKind.Login, "Demo", "demo", "Demo-1", "https://example.com", "вымысел") { Expires = new DateOnly(2099, 1, 1), Attachments = [new("a.bin", AttachmentContent.FromBytes([1, 2, 3]))] };
        var code = new OtpCode(NewId(), "Код", "", OtpKey.Parse("GEZDGNBVGY3TQOJQ"));
        using (var vault = TestVault.Create(file, password)) vault.SaveItems([item = item with { FolderId = vault.Folders[1].Id }], [new(code.Id, code)]);
        using var one = new RawVault(file, password);
        void Differs(string what, Action<RawVault> change) { using var other = new RawVault(file, password); Check(VaultComparison.Same(one.Database, other.Database), "Two readings of one file differ"); change(other); Check(!VaultComparison.Same(one.Database, other.Database), "Not noticed: " + what); }
        foreach (string field in new[] { "Title", "UserName", "Password", "URL", "Notes", "Extra" }) Differs(field, raw => raw.Set(item.Id, field, "другое"));
        Differs("an attachment", raw => raw.Entry(item.Id).Binaries.Set("a.bin", new KeePassLib.Security.ProtectedBinary(true, new byte[] { 1, 2, 4 })));
        Differs("no attachment", raw => raw.Entry(item.Id).Binaries.Clear());
        Differs("a date", raw => raw.Entry(item.Id).ExpiryTime = raw.Entry(item.Id).ExpiryTime.AddDays(1));
        Differs("a key of a code", raw => raw.Set(code.Id, "TimeOtp-Secret-Base32", "AAAA"));
        Differs("no entry", raw => { var entry = raw.Entry(item.Id); entry.ParentGroup.Entries.Remove(entry); });
        Differs("another folder", raw => { var entry = raw.Entry(item.Id); entry.ParentGroup.Entries.Remove(entry); raw.Root.Groups.GetAt(1).AddEntry(entry, true); });
        Differs("a folder name", raw => raw.Root.Groups.GetAt(2).Name = "Другая");
        Differs("no folder", raw => raw.Root.Groups.RemoveAt(2));
        Differs("the version", raw => raw.Data.Set("easy-pass-vault:version", "99"));
    });
    Test("safe save: a file held by another program is tried again, then the reason is told", () =>
    {
        string folderPath = Path.Combine(root, "busy"); Directory.CreateDirectory(folderPath);
        string file = Path.Combine(folderPath, "Demo.kdbx");
        var steps = new List<SaveProgress>();
        using var vault = TestVault.Create(file, password);
        var item = new VaultItem(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), vault.Folders[1].Id, ItemKind.Login, "Demo");
        // Three seconds with the normal limit of 15: it goes through by itself. The time begins with the first attempt in vain.
        var other = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        Task? release = null; var watch = Stopwatch.StartNew();
        vault.SaveChanges(new() { Items = [item] }, progress: step => { steps.Add(step); if (step.Waiting && release is null) { watch.Restart(); release = Task.Run(() => { Thread.Sleep(3000); other.Dispose(); }); } }); release!.Wait();
        Check(watch.Elapsed.TotalSeconds is > 2.5 and < 8 && vault.Version == 2 && steps.SequenceEqual([new(SaveStep.Write), new(SaveStep.Verify), new(SaveStep.Replace), new(SaveStep.Replace, true), new(SaveStep.Replace)]), $"Waiting for a held file: {watch.Elapsed.TotalSeconds:0.0} s, " + string.Join(",", steps));
        // Longer than the limit.
        byte[] before = File.ReadAllBytes(file);
        using (var limited = VaultSession.Open(file, password, new AtomicVaultFile(busyWait: TimeSpan.FromSeconds(1))))
        {
            foreach (var share in new[] { FileShare.Read, FileShare.None, FileShare.ReadWrite })
                using (File.Open(file, FileMode.Open, FileAccess.Read, share))
                {
                    watch.Restart();
                    try { limited.SaveItem(item with { Login = "x" }); throw new Exception("A held file was saved"); }
                    catch (SaveException ex) { Check(ex.Reason == SaveFailure.Busy && watch.Elapsed.TotalSeconds is > 0.9 and < 10, $"A held file ({share}): {ex.Reason} after {watch.Elapsed.TotalSeconds:0.0} s"); }
                }
            Check(before.SequenceEqual(File.ReadAllBytes(file)) && limited.Version == 2 && Directory.GetFiles(folderPath).Length == 1, "Waiting in vain changed something");
            // While waiting another program changed the file: it is not overwritten.
            var writer = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            bool changed = false;
            void Change(SaveProgress step) { if (!step.Waiting || changed) return; changed = true; writer.Position = writer.Length; writer.WriteByte(1); writer.Dispose(); }
            try { limited.SaveChanges(new() { Items = [item with { Login = "x" }] }, progress: Change); throw new Exception("A file changed meanwhile was overwritten"); }
            catch (VaultException ex) { Check(ex is not SaveException && ex.Message.StartsWith("Файл изменён"), "A changed file: " + ex.Message); }
            Check(changed && File.ReadAllBytes(file).Length == before.Length + 1 && limited.IsFileUnchanged() == false && Directory.GetFiles(folderPath).Length == 1, "The changed file was touched");
        }
        // Nothing else is tried again.
        foreach (var failure in new Exception[] { new IOException("x", unchecked((int)0x80070070)), new UnauthorizedAccessException(), new IOException("x") })
        {
            File.WriteAllBytes(file, before);
            using var full = VaultSession.Open(file, password, new AtomicVaultFile(stage => { if (stage == "before-replace") throw failure; }));
            steps.Clear(); Reject(() => full.SaveChanges(new() { Items = [item] }, progress: steps.Add), "The failure was not reported");
            Check(!steps.Any(step => step.Waiting), "A failure that does not pass was tried again");
        }
    });
    Test("safe save: no access, a missing folder, and another folder", () =>
    {
        string folderPath = Path.Combine(root, "places"); Directory.CreateDirectory(folderPath);
        string file = Path.Combine(folderPath, "Demo.kdbx"), elsewhere = Path.Combine(root, "elsewhere");
        using var vault = TestVault.Create(file, password, new AtomicVaultFile(busyWait: TimeSpan.FromMilliseconds(200)));
        var item = new VaultItem(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), vault.Folders[1].Id, ItemKind.Login, "Demo");
        void Fails(SaveFailure reason, string? folder = null)
        {
            try { vault.SaveChanges(new() { Items = [item] }, folder: folder); } catch (SaveException ex) { Check(ex.Reason == reason, $"{ex.Reason} instead of {reason}: {ex.InnerException?.Message}"); return; }
            throw new Exception(reason + " was not reported");
        }
        byte[] before = File.ReadAllBytes(file);
        // Real refusals of Windows: the folder does not allow creating files, then a read-only file.
        var info = new DirectoryInfo(folderPath);
        var rule = new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!, System.Security.AccessControl.FileSystemRights.CreateFiles, System.Security.AccessControl.AccessControlType.Deny);
        var access = info.GetAccessControl(); access.AddAccessRule(rule); info.SetAccessControl(access);
        try { Fails(SaveFailure.AccessDenied); } finally { access = info.GetAccessControl(); access.RemoveAccessRule(rule); info.SetAccessControl(access); }
        File.SetAttributes(file, FileAttributes.ReadOnly); Fails(SaveFailure.AccessDenied); File.SetAttributes(file, FileAttributes.Normal);
        // The folder is gone, as with a removed flash drive.
        string moved = folderPath + "-moved"; Directory.Move(folderPath, moved);
        Fails(SaveFailure.Unavailable); Check(vault.IsFileUnchanged() is not true && vault.Version == 1, "A missing file is called intact");
        // Another folder: checked in the same way, existing files stay, the previous one is not deleted even with the version in names.
        Directory.CreateDirectory(elsewhere); File.WriteAllText(Path.Combine(elsewhere, "Demo.kdbx"), "чужой файл"); File.WriteAllText(Path.Combine(elsewhere, "Demo_2026-01-01_v7.kdbx"), "чужой файл 7");
        Fails(SaveFailure.Unavailable, Path.Combine(root, "no-such-folder"));
        Check(vault.SaveChanges(new() { Items = [item] }, folder: elsewhere) is null && vault.FilePath == Path.Combine(elsewhere, "Demo (2).kdbx") && vault.Version == 2, "Saving into another folder: " + vault.FilePath);
        Directory.Move(moved, folderPath); Check(before.SequenceEqual(File.ReadAllBytes(file)), "The previous file changed");
        string second = vault.FilePath; vault.SaveChanges(new() { Items = [item with { Login = "a" }] }, versionInName: true, folder: elsewhere);
        Check(Path.GetFileName(vault.FilePath) == $"Demo (2)_v3.kdbx" && File.Exists(second) && File.ReadAllText(Path.Combine(elsewhere, "Demo.kdbx")) == "чужой файл", "The version in names in another folder: " + vault.FilePath);
        using (var fromPlain = VaultSession.Open(file, password)) { fromPlain.SaveChanges(new() { Items = [item] }, versionInName: true, folder: elsewhere); Check(Path.GetFileName(fromPlain.FilePath) == $"Demo_v8.kdbx" && File.Exists(file), "The numbers of another folder: " + fromPlain.FilePath); }
        using (var again = VaultSession.Open(vault.FilePath, password)) Check(again.Version == 3 && again.GetItem(item.Id).Login == "a", "The file in another folder has other contents");
    });
    Test("safe save: the previous file is deleted only after the check, only if unchanged, and nothing else is", () =>
    {
        string folderPath = Path.Combine(root, "previous"); Directory.CreateDirectory(folderPath);
        string file = Path.Combine(folderPath, "Demo_2026-01-01_v5.kdbx");
        string[] strangers = [Path.Combine(folderPath, "Demo.kdbx"), Path.Combine(folderPath, "Demo_2026-01-01_v4.kdbx"), Path.Combine(folderPath, "Demo_2026-01-01_v3.kdbx"), Path.Combine(folderPath, "Other_2026-01-01_v5.kdbx")];
        Action<string>? at = null; var steps = new List<SaveProgress>();
        using var vault = TestVault.Create(file, password, new AtomicVaultFile(stage => at?.Invoke(stage), busyWait: TimeSpan.FromMilliseconds(300)));
        foreach (string name in strangers) File.WriteAllText(name, "файл " + name);
        var item = new VaultItem(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), vault.Folders[1].Id, ItemKind.Login, "Demo");
        void Strangers() => Check(strangers.All(name => File.ReadAllText(name) == "файл " + name), "Another file of the series or the folder was touched");
        string? Next(string login) { steps.Clear(); return vault.SaveChanges(new() { Items = [item with { Login = login }] }, versionInName: true, progress: steps.Add); }
        at = stage => Check(File.Exists(file) && (stage != "before-delete" || Directory.GetFiles(folderPath, "*_v6.kdbx").Length == 1), "The previous file went away before the new one was ready: " + stage);
        Check(Next("1") is null && !File.Exists(file) && vault.Version == 6 && steps.Select(step => step.Step).SequenceEqual([SaveStep.Write, SaveStep.Verify, SaveStep.Replace, SaveStep.RemovePrevious]), "The previous file was not deleted, or the steps differ"); at = null; Strangers();
        // Held by a reader that does not allow deleting: the save is complete, the file stays and is named.
        string previous = vault.FilePath;
        using (File.Open(previous, FileMode.Open, FileAccess.Read, FileShare.Read)) Check(Next("2") == previous && vault.Version == 7 && vault.FilePath != previous && File.Exists(previous) && steps.Any(step => step is { Step: SaveStep.RemovePrevious, Waiting: true }), "A held previous file: V" + vault.Version);
        // Changed on the disk just before deleting: it stays.
        previous = vault.FilePath; at = stage => { if (stage == "before-delete") File.AppendAllText(previous, "x"); };
        Check(Next("3") == previous && vault.Version == 8 && File.Exists(previous), "A changed previous file was deleted"); at = null;
        File.Delete(previous); File.SetAttributes(vault.FilePath, FileAttributes.ReadOnly); previous = vault.FilePath;
        Check(Next("4") == previous && File.Exists(previous) && vault.Version == 9, "A read-only previous file: V" + vault.Version); File.SetAttributes(previous, FileAttributes.Normal); Strangers();
        // Already gone: nothing to report.
        previous = vault.FilePath; at = stage => { if (stage == "before-delete") File.Delete(previous); }; Check(Next("5") is null && vault.Version == 10, "A previous file that is gone was reported"); at = null; Strangers();
    });
    Test("past files: one for each save, three stay, in both ways of naming; files of the user are never deleted", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        foreach (bool inName in new[] { false, true })
        {
            string folderPath = Path.Combine(root, "past-" + inName); Directory.CreateDirectory(folderPath);
            string plain = Path.Combine(folderPath, "Demo.kdbx");
            string[] own = [.. Enumerable.Range(1, 6).Select(n => Path.Combine(folderPath, $"Demo_2026-01-01_v{n}.kdbx")), Path.Combine(folderPath, "Demo.kdbx.bak"), Path.Combine(folderPath, "Other.kdbx")];
            foreach (string name in own) File.WriteAllText(name, "файл пользователя " + name);
            void Own() => Check(own.All(name => File.ReadAllText(name) == "файл пользователя " + name), "A file of the user was changed or deleted");
            string[] Mine() => [.. Directory.GetFiles(folderPath).Except(own, StringComparer.OrdinalIgnoreCase).Select(name => Path.GetFileName(name)!).Order(StringComparer.OrdinalIgnoreCase)];
            Action<string>? at = null; string? failAt = null;
            using var vault = TestVault.Create(inName ? Path.Combine(folderPath, $"Demo_v1.kdbx") : plain, password, new AtomicVaultFile(stage => { at?.Invoke(stage); if (stage == failAt) throw new IOException("Synthetic"); }, busyWait: TimeSpan.FromMilliseconds(200)));
            var item = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo", "0"); var other = item with { Id = NewId() };
            int turn = 0; var contents = new Dictionary<int, string>();
            // Two edits in the first save: V1 → V2 leaves one past file, V1.
            SaveResult Next(int past = 3, bool two = false) { contents[vault.Version] = turn == 0 ? "" : "" + turn; turn++; var main = vault.FindMain(); Check(main is null || inName && turn == 1 && main.State == MainState.Unreadable, "The main file is taken for a past one"); return vault.SaveChanges(new() { Items = two ? [item with { Login = "" + turn }, other] : [item with { Login = "" + turn }] }, new SaveOptions { VersionInName = inName, PastFiles = past, Main = main }); }
            string Past(int n) => $"Demo_v{n}.kdbx";
            void Expect(int main, params int[] past)
            {
                string[] names = [.. past.Select(Past), inName ? Past(main) : "Demo.kdbx"];
                Check(Mine().SequenceEqual(names.Order(StringComparer.OrdinalIgnoreCase)) && vault.Version == main && Path.GetFileName(vault.FilePath) == names[^1], $"By name {inName}: {string.Join(", ", Mine())} instead of {string.Join(", ", names)}");
                foreach (int n in past) { using var old = VaultSession.Open(Path.Combine(folderPath, Past(n)), password); Check(old.Version == n && (contents[n] == "" ? old.Items.Count == 0 : old.GetItem(item.Id).Login == contents[n]), $"The past file V{n} has other contents"); }
                Own();
            }
            // A greater number that does not open may be a damaged main file: it is left alone, and so is the open one.
            // With the version in names the numbers continue after the files of the user, the greatest is 6.
            Check(Next(two: true) == new SaveResult(), "The first save left something over");
            int[] numbers = inName ? [1, 7, 8, 9, 10, 11] : [1, 2, 3, 4, 5, 6];
            Expect(numbers[1], numbers[0]); Next(); Expect(numbers[2], numbers[..2]); Next(); Expect(numbers[3], numbers[..3]);
            Next(); Expect(numbers[4], numbers[1..4]); Next(); Expect(numbers[5], numbers[2..5]);
            Check(inName || vault.NewerVersionPath is null, "The past files next to demo.kdbx are called newer");
            // A failed save deletes nothing; neither does one that fails to check the new file.
            var before = Mine(); foreach (string stage in new[] { "before-write", "after-flush", "after-verify", "before-replace" }) { failAt = stage; Reject(() => Next(), "The failure was not reported"); turn--; Check(Mine().SequenceEqual(before), "A failed save changed the past files: " + string.Join(", ", Mine())); } failAt = null;
            at = stage => { if (stage == "after-flush") File.AppendAllText(Directory.GetFiles(folderPath, "*.tmp").Single(), "x"); }; Reject(() => Next(), "A damaged file was accepted"); turn--; at = null; Expect(numbers[5], numbers[2..5]);
            // Another number of files; a past file that was changed is the user's now; one that is held is deleted by the next save.
            int last = numbers[5]; Next(5); Expect(last + 1, [.. numbers[2..5], last]); Next(1); Expect(last + 2, last + 1);
            Next(2); Expect(last + 3, last + 1, last + 2); File.AppendAllText(Path.Combine(folderPath, Past(last + 1)), "x"); contents[last + 1] = "?"; Next(2); Next(2);
            Check(Mine().Length == 4 && File.Exists(Path.Combine(folderPath, Past(last + 1))), "A changed past file was deleted: " + string.Join(", ", Mine())); File.Delete(Path.Combine(folderPath, Past(last + 1)));
            string oldest = Path.Combine(folderPath, Past(last + 3)); using (File.Open(oldest, FileMode.Open, FileAccess.Read, FileShare.Read)) Check(Next(2).NotDeleted == oldest && File.Exists(oldest), "A held past file is not reported"); Check(Next(2) == new SaveResult() && !File.Exists(oldest) && Mine().Length == 3, "A past file held before was not deleted later: " + string.Join(", ", Mine()));
            // The past file cannot be made: the save is complete, the previous contents are not lost, and it is told where they are.
            if (!inName)
            {
                byte[] previous = File.ReadAllBytes(plain); int was = vault.Version; failAt = "before-keep"; var result = Next(); failAt = null;
                Check(vault.Version == was + 1 && result.NotKept is { } left && previous.SequenceEqual(File.ReadAllBytes(left)) && !File.Exists(Path.Combine(folderPath, Past(was))), "A past file that could not be made: " + result); File.Delete(result.NotKept!);
            }
            // Turned off: nothing is deleted at once, and later only the previous file is not kept.
            var kept = Mine().Where(name => name != Path.GetFileName(vault.FilePath)).ToArray(); Next(0); Check(Mine().SequenceEqual(kept.Append(Path.GetFileName(vault.FilePath)!).Order(StringComparer.OrdinalIgnoreCase)), "Turning past files off: " + string.Join(", ", Mine())); Own();
        }
        // Files from before 1.47, opened and saved: with the version in names the previous one stays for good, however many saves follow.
        string oldFolder = Path.Combine(root, "past-old"); Directory.CreateDirectory(oldFolder); string legacy = Path.Combine(oldFolder, "Demo_2026-01-01_v7.kdbx"), copy = Path.Combine(oldFolder, "Copy.kdbx");
        using (TestVault.Create(legacy, password)) { } using (var raw = new RawVault(legacy, password)) { raw.Data.Remove("easy-pass-vault:saved-as"); raw.Data.Remove("easy-pass-vault:past-files"); raw.Save(); }
        byte[] legacyBytes = File.ReadAllBytes(legacy);
        using (var vault = VaultSession.Open(legacy, password)) { var item = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo"); for (int n = 0; n < 4; n++) vault.SaveChanges(new() { Items = [item with { Login = "" + n }] }, new SaveOptions { VersionInName = true, PastFiles = 1 }); Check(legacyBytes.SequenceEqual(File.ReadAllBytes(legacy)) && Directory.GetFiles(oldFolder).Length == 3 && vault.Version == 11, "A version file from before was deleted: " + string.Join(", ", Directory.GetFiles(oldFolder).Select(Path.GetFileName))); File.Copy(vault.FilePath, copy); }
        // A copy with another name carries the list of the first vault along; it must not touch the files of that vault.
        int count = Directory.GetFiles(oldFolder).Length; using (var vault = VaultSession.Open(copy, password)) { Check(vault.PastFiles.Count > 0 && vault.FindMain() is null, "The copy is taken for a past file"); vault.SaveChanges(new() { Items = [vault.Items[0] with { Login = "copy" }] }, new SaveOptions { PastFiles = 1 }); Check(Directory.GetFiles(oldFolder).Length == count + 1 && vault.PastFiles.Count == 1, "A copy with another name deleted files of the first vault"); }
        Check(PastFile.Read("x|1|a.kdbx\n" + new string('A', 64) + "|1|..\\a.kdbx\n" + new string('A', 64) + "|-1|a.kdbx\n" + new string('A', 64) + "|2|a.kdbx") is [{ Version: 2, Name: "a.kdbx" }], "A damaged list is read wrongly");
    });
    Test("damaged main file: the password is tried on the past ones; saving goes on after the damaged number", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string Names(string folder) => string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase));
        // The date in the name is that of the save, which may be after midnight although this run began before it.
        IEnumerable<string> DamagedNames(string folder) => Directory.GetFiles(folder).Where(file => System.Text.RegularExpressions.Regex.Match(Path.GetFileName(file), @"^Demo_damaged_(\d{4}-\d{2}-\d{2})\.kdbx$") is { Success: true } match &&
            DateTime.ParseExact(match.Groups[1].Value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) is var date && (DateTime.Today - date).TotalDays is 0 or 1);
        // Four versions, three past files; then the main one is damaged in one of several ways.
        string Make(string folder, bool inName, out VaultItem item)
        {
            Directory.CreateDirectory(folder); string file = Path.Combine(folder, inName ? $"Demo_v1.kdbx" : "Demo.kdbx");
            using var vault = TestVault.Create(file, password); item = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo");
            for (int n = 2; n <= 5; n++) vault.SaveChanges(new() { Items = [item with { Login = "V" + n }] }, new SaveOptions { VersionInName = inName, PastFiles = 3 });
            return vault.FilePath;
        }
        int round = 0;
        foreach (bool inName in new[] { false, true })
            foreach (var (what, damage) in new (string, Action<string>)[] {
                ("a changed byte", file => { byte[] bytes = File.ReadAllBytes(file); bytes[bytes.Length / 2] ^= 1; File.WriteAllBytes(file, bytes); }),
                ("a changed header", file => { byte[] bytes = File.ReadAllBytes(file); bytes[40] ^= 1; File.WriteAllBytes(file, bytes); }),
                ("half a file", file => { using var stream = File.OpenWrite(file); stream.SetLength(stream.Length / 2); }),
                ("an empty file", file => File.WriteAllBytes(file, [])) })
            {
                string folder = Path.Combine(root, "damaged-" + ++round), main = Make(folder, inName, out var item); damage(main); byte[] broken = File.ReadAllBytes(main);
                try { VaultSession.Open(main, password).Dispose(); throw new Exception("A damaged file opened: " + what); } catch (Exception ex) when (VaultSession.MayBeDamaged(ex)) { }
                Check(VaultSession.OpenPast(main, "Wrong-fictional-password", 5).Count == 0, "A wrong password opened a past file");
                var found = VaultSession.OpenPast(main, password, inName ? 0 : 5);
                Check(found.Select(session => session.Version).SequenceEqual([4, 3, 2]) && found.All(session => session.KnownVersion == 5 && session.DamagedMain == main) && broken.SequenceEqual(File.ReadAllBytes(main)), $"{what}: {string.Join(",", found.Select(session => session.Version))}");
                using var open = found[0]; foreach (var session in found.Skip(1)) session.Dispose(); byte[] pastBytes = File.ReadAllBytes(open.FilePath); string past = open.FilePath;
                var state = open.FindMain(); Check(state is { State: MainState.Unreadable, Version: 5 } && state.Path == main, "The damaged main file: " + state);
                open.SaveChanges(new() { Items = [item with { Login = "after" }] }, new SaveOptions { VersionInName = inName, PastFiles = 3, Main = state });
                string damagedName = inName ? main : DamagedNames(folder).Single();
                Check(open.Version == 6 && open.FilePath == Path.Combine(folder, inName ? $"Demo_v6.kdbx" : "Demo.kdbx") && broken.SequenceEqual(File.ReadAllBytes(damagedName)) && pastBytes.SequenceEqual(File.ReadAllBytes(past)) && open.FindMain() is null && open.DamagedMain is null, $"{what}, by name {inName}: V{open.Version}, {Names(folder)}");
                using (var again = VaultSession.Open(open.FilePath, password)) Check(again.Version == 6 && again.GetItem(item.Id).Login == "after", "The restored vault has other contents");
                // The damaged file is not one of the past ones, whatever is saved later.
                for (int n = 0; n < 4; n++) open.SaveChanges(new() { Items = [item with { Login = "later " + n }] }, new SaveOptions { VersionInName = inName, PastFiles = 1 });
                Check(broken.SequenceEqual(File.ReadAllBytes(damagedName)) && Directory.GetFiles(folder).Length == 3, "The damaged file was deleted, or others stayed: " + Names(folder));
            }
        {   // A second damaged file of the same day (or of the next one, if midnight passes); the number is not known.
            string folder = Path.Combine(root, "damaged-twice"), main = Make(folder, false, out var item); string[] first = [.. new[] { 0, 1 }.Select(days => Path.Combine(folder, $"Demo_damaged_{DateTime.Today.AddDays(days):yyyy-MM-dd}.kdbx"))]; foreach (string file in first) File.WriteAllText(file, "первый"); File.WriteAllText(main, "совсем не хранилище");
            var found = VaultSession.OpenPast(main, password, 0); Check(found.All(session => session.KnownVersion == 0), "An unknown number was made up"); foreach (var session in found.Skip(1)) session.Dispose();
            using var open = found[0]; open.SaveChanges(new() { Items = [item] }, new SaveOptions { PastFiles = 3, Main = open.FindMain() }); Check(first.All(file => File.ReadAllText(file) == "первый") && File.ReadAllText(Directory.GetFiles(folder, "Demo_damaged_* (2).kdbx").Single()) == "совсем не хранилище", "The first damaged file was overwritten: " + Names(folder));
        }
        {   // The past files are damaged too, or some of them; a failed save changes nothing.
            string folder = Path.Combine(root, "damaged-all"), main = Make(folder, false, out var item); foreach (string file in Directory.GetFiles(folder)) if (!file.EndsWith("_v3.kdbx")) File.AppendAllText(file, "x"); foreach (string file in Directory.GetFiles(folder)) if (!file.EndsWith("_v3.kdbx")) { byte[] bytes = File.ReadAllBytes(file); bytes[300] ^= 1; File.WriteAllBytes(file, bytes); }
            var found = VaultSession.OpenPast(main, password, 5); Check(found.Count == 1 && found[0].Version == 3, "Only V3 can be read: " + found.Count);
            var before = Directory.GetFiles(folder).ToDictionary(file => file, File.ReadAllBytes); using (File.Open(main, FileMode.Open, FileAccess.Read, FileShare.Read)) { using var open = found[0]; var field = typeof(VaultSession).GetField("writer", BindingFlags.NonPublic | BindingFlags.Instance)!; field.SetValue(open, new AtomicVaultFile(busyWait: TimeSpan.FromMilliseconds(100))); Reject(() => open.SaveChanges(new() { Items = [item] }, new SaveOptions { Main = open.FindMain() }), "A held damaged file was replaced"); Check(open.Version == 3 && open.DamagedMain == main, "A failed save forgot the damaged file"); }
            Check(Directory.GetFiles(folder).Length == before.Count && before.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))), "A failed save changed files: " + Names(folder));
            File.Delete(found[0].FilePath); Check(VaultSession.OpenPast(main, password, 5).Count == 0, "Something opened though every file is damaged");
        }
        // A past version opened by the user while the main file is fine.
        foreach (bool inName in new[] { false, true })
        {
            string folder = Path.Combine(root, "past-opened-" + inName), main = Make(folder, inName, out var item), past = Path.Combine(folder, $"Demo_v3.kdbx"); byte[] pastBytes = File.ReadAllBytes(past), mainBytes = File.ReadAllBytes(main);
            using var open = VaultSession.Open(past, password); var state = open.FindMain(); Check(state is { State: MainState.Healthy, Version: 5 } && state.Path == main, $"The main file was not found, by name {inName}: {state}");
            open.SaveChanges(new() { Items = [item with { Login = "chosen" }] }, new SaveOptions { VersionInName = inName, PastFiles = 3, Main = state });
            string keptMain = Path.Combine(folder, $"Demo_v5.kdbx");
            Check(open.Version == 6 && Path.GetFileName(open.FilePath) == (inName ? $"Demo_v6.kdbx" : "Demo.kdbx") && mainBytes.SequenceEqual(File.ReadAllBytes(keptMain)) && pastBytes.SequenceEqual(File.ReadAllBytes(past)) && open.FindMain() is null, $"V3 made the main one, by name {inName}: {Names(folder)}");
            Check(open.PastFiles.Any(file => file.Version == 5) && !Names(folder).Contains("_v2"), "The previous main file is not a past one, or the oldest stayed: " + Names(folder));
            // Turning the version in names off or on later does not make the main file a past one.
            open.SaveChanges(new() { Items = [item] }, new SaveOptions { VersionInName = !inName, PastFiles = 3 }); Check(open.FindMain() is null && open.Version == 7, "After changing the way of naming: " + Names(folder)); using var reopened = VaultSession.Open(open.FilePath, password); Check(reopened.FindMain() is null, "The reopened main file is taken for a past one");
        }
        {   // The numbered files of the user from before, next to the vault without a number: none of them is the main one.
            string folder = Path.Combine(root, "past-legacy"); Directory.CreateDirectory(folder); string plain = Path.Combine(folder, "Demo.kdbx"), old = Path.Combine(folder, "Demo_2026-01-01_v12.kdbx");
            using (TestVault.Create(old, password)) { } using (var raw = new RawVault(old, password)) { raw.Data.Remove("easy-pass-vault:saved-as"); raw.Data.Remove("easy-pass-vault:past-files"); raw.Save(); } byte[] oldBytes = File.ReadAllBytes(old); File.Copy(old, plain);
            using var vault = VaultSession.Open(plain, password); for (int n = 0; n < 3; n++) { Check(vault.FindMain() is null, "A numbered file from before is taken for the main one"); vault.SaveChanges(new() { Items = [new(NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo")] }, new SaveOptions { PastFiles = 1 }); } Check(oldBytes.SequenceEqual(File.ReadAllBytes(old)) && Directory.GetFiles(folder).Length == 4, "A numbered file from before was touched: " + Names(folder));
            // The contents without the marks could be the only file of the former kind: with one past file allowed, V2 went and they stayed.
            Check(oldBytes.SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "Demo_v1.kdbx"))) && !Names(folder).Contains("Demo_v2"), "The contents without the marks were deleted: " + Names(folder));
            // The first past file has the contents from before the marks; opened later it is still known as a past one.
        }
        {   string folder = Path.Combine(root, "past-first"); Directory.CreateDirectory(folder); string plain = Path.Combine(folder, "Demo.kdbx"); using (TestVault.Create(plain, password)) { } using (var raw = new RawVault(plain, password)) { raw.Data.Remove("easy-pass-vault:saved-as"); raw.Data.Remove("easy-pass-vault:past-files"); raw.Save(); }
            using (var vault = VaultSession.Open(plain, password)) vault.SaveChanges(new() { Items = [new(NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo")] }, new SaveOptions { PastFiles = 3 }); string past = Directory.GetFiles(folder, "*_v1.kdbx").Single();
            // It is in no list of files to delete, so it is a vault of its own: saving it, in both ways of naming, leaves the main file as it is.
            byte[] mainBytes = File.ReadAllBytes(plain), firstBytes = File.ReadAllBytes(past);
            foreach (bool inName in new[] { false, true })
            {
                File.WriteAllBytes(past, firstBytes); using var first = VaultSession.Open(past, password); Check(first.FindMain() is null, "A file without the marks got a main one");
                first.SaveChanges(new() { Items = [new(NewId(), first.Folders[1].Id, ItemKind.Login, "Demo")] }, new SaveOptions { VersionInName = inName, PastFiles = 1 });
                Check(first.FilePath != plain && mainBytes.SequenceEqual(File.ReadAllBytes(plain)), $"Saving a file without the marks touched the main one, by name {inName}: " + Names(folder));
                Check(Directory.GetFiles(folder).Any(file => firstBytes.SequenceEqual(File.ReadAllBytes(file))), $"The contents without the marks were deleted, by name {inName}: " + Names(folder));
            }
        }
        {   string folder = Path.Combine(root, "past-time"), main = Make(folder, false, out _); File.AppendAllText(main, "x"); byte[] bytes = File.ReadAllBytes(main); bytes[^40] ^= 1; File.WriteAllBytes(main, bytes);
            var watch = Stopwatch.StartNew(); foreach (var session in VaultSession.OpenPast(main, password, 5)) session.Dispose(); long right = watch.ElapsedMilliseconds; watch.Restart(); VaultSession.OpenPast(main, "Wrong-fictional-password", 5); Console.WriteLine($"Trying the password on three past files: {right} ms when it is right, {watch.ElapsedMilliseconds} ms when it is wrong");
        }
    });
    Test("vault version: a file without a number next to numbered ones, and the settings", () =>
    {
        string folderPath = Path.Combine(root, "vault-neighbours"); Directory.CreateDirectory(folderPath);
        string plain = Path.Combine(folderPath, "Demo.kdbx"), numbered = Path.Combine(folderPath, "Demo_2026-01-01_v3.kdbx");
        var item = new VaultItem(Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)), "", ItemKind.Login, "Demo");
        using (var vault = TestVault.Create(plain, password))
        {
            item = item with { FolderId = vault.Folders[1].Id };
            File.WriteAllText(numbered, "not a vault: neighbours are never opened");
            Check(vault.NewerVersionPath == numbered, "V1 next to v3 is not older");
            vault.SaveItem(item); Check(vault.Version == 2 && vault.NewerVersionPath == numbered, "V2 next to v3 is not older");
            vault.SaveItem(item with { Login = "a" }); Check(vault.Version == 3 && vault.NewerVersionPath is null, "V3 next to v3 is called old");
            vault.SaveItem(item with { Login = "b" });
        }
        using (var vault = VaultSession.Open(plain, password)) Check(vault.Version == 4 && vault.NewerVersionPath is null, "The newest file without a number in its name is called old");

        string settings = Path.Combine(folderPath, WindowLayout.FileName);
        Check(new WindowLayout() is { VersionInFileName: true, KeepPastFiles: true, PastFiles: 3 }, "The version is not in file names by default, or no past files are kept");
        var layout = new WindowLayout { VersionInFileName = false, RecentVaults = RecentVaultList.Empty.Touch(plain, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 4) };
        Check(WindowLayoutStore.Save(settings, layout) && WindowLayoutStore.Load(settings) == layout && layout.Normalize(new(0, 0, 1920, 1080)).RecentVaults[0].Version == 4, "The settings did not survive a roundtrip"); Check(WindowLayoutStore.Load(settings) is { VersionInFileName: false, KeepPastFiles: true, PastFiles: 3 }, "A written \"off\" was turned on");
        var noted = layout.RecentVaults.WithVersion(plain, 9);
        Check(noted[0].Version == 9 && noted[0].OpenedUtc == layout.RecentVaults[0].OpenedUtc && noted.WithVersion(numbered, 5) == noted, "Noting a version changed something else");
        File.WriteAllText(settings, "{\"RecentVaults\":[{\"Path\":" + System.Text.Json.JsonSerializer.Serialize(plain) + ",\"OpenedUtc\":\"2026-01-01T00:00:00Z\",\"Version\":\"x\"}]}");
        Check(WindowLayoutStore.Load(settings) is { VersionInFileName: true, KeepPastFiles: true, RecentVaults: [{ Version: 0 }] }, "Settings of an older program or a damaged number are not read");
    });
    Test("history: a text patch gives back the exact text, only from its own base", () =>
    {
        void Exact(string from, string wanted) { if (TextPatch.Make(from, wanted) is { } patch) { Check(TextPatch.Apply(patch, from) == wanted && patch.Length < wanted.Length && TextPatch.BaseOf(patch) == TextPatch.HashOf(from) && TextPatch.ResultOf(patch) == TextPatch.HashOf(wanted), "A patch gives another text"); Check(TextPatch.Apply(patch, from + " ") is null && TextPatch.Apply(patch[..^1], from) is null, "A patch went onto another text, or a cut one was accepted"); } }
        string long1 = string.Join('\n', Enumerable.Range(0, 300).Select(n => "вымышленная строка " + n));
        foreach (string changed in new[] { long1, long1 + "\n", "\n" + long1, long1.Replace("строка 7\n", ""), long1.Replace("строка 5", "\r\nдругая\u2028\f 5"), long1.Replace("\n", "\r\n"), long1 + "\n@1,2,3\n@", "🔐" + long1, long1[..2000], long1.Replace("строка 1", "") }) { Exact(long1, changed); Exact(changed, long1); }
        Check(TextPatch.Make(long1, long1 + "\nещё") is { Length: < 200 } && TextPatch.Make(long1, "совсем другой") is null && TextPatch.Make("", "") is null && TextPatch.Make(long1, "") is null, "The size of a patch");
        var random = new Random(11);
        for (int round = 0; round < 400; round++) { string Text() => string.Join('\n', Enumerable.Range(0, random.Next(0, 40)).Select(_ => new string((char)('а' + random.Next(4)), random.Next(0, 40)))); Exact(Text(), Text()); }
        string whole = TextPatch.Make(long1, long1.Replace("строка 100", "другая 100"))!; for (int n = 0; n < whole.Length; n += 7) { var letters = whole.ToCharArray(); letters[n] = letters[n] == '1' ? '2' : '1'; string? result = TextPatch.Apply(new string(letters), long1); Check(result is null || result == long1.Replace("строка 100", "другая 100"), "A damaged patch gave a wrong text at " + n); }
    });
    Test("history: versions of an entry and a file, switching, branches, the limit, other programs", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string file = Path.Combine(root, "history.kdbx"); var options = new SaveOptions();
        string Net(int n) => string.Join('\n', Enumerable.Range(0, 60).Select(k => k == 3 ? "Роутер: demo-" + n : k == 40 && n % 2 == 0 ? "Чётная " + n : "Строка сети " + k));
        using (var vault = TestVault.Create(file, password))
        {
            string home = vault.Folders[1].Id, work = vault.Folders[2].Id;
            var mail = new VaultItem(NewId(), home, ItemKind.Login, "Почта Example", "old-demo", "Demo-1", "https://example.com", "заметка\r\nвторая") { Expires = new DateOnly(2099, 1, 10) };
            var net = new VaultItem(NewId(), home, ItemKind.Text, "Домашняя сеть.txt", Text: Net(1));
            void Save(params VaultItem[] items) => vault.SaveChanges(new() { Items = items }, options);
            void Back(VaultItem item, string key) => vault.SaveChanges(new() { Items = [item], Restored = new Dictionary<string, string> { [item.Id] = key } }, options);
            string Tree(string id) => string.Join(" ", vault.GetHistory(id).Select(v => (v.IsCurrent ? "*" : "") + v.Key + (v.ParentKey.Length > 0 ? "<" + v.ParentKey : "")));
            // Every reading of the file gives the same versions with the same contents as before writing it.
            void Reopened() { using var again = VaultSession.Open(file, password); foreach (var item in vault.Items) { var (a, b) = (vault.GetHistory(item.Id), again.GetHistory(item.Id)); Check(a.Count == b.Count && a.Zip(b).All(p => p.First.Key == p.Second.Key && p.First.ParentKey == p.Second.ParentKey && p.First.SavedAt == p.Second.SavedAt && p.First.IsCurrent == p.Second.IsCurrent && p.First.Folder == p.Second.Folder && (p.First.Item is null) == (p.Second.Item is null) && (p.First.Item is null || p.First.Item.Text == p.Second.Item!.Text && p.First.Item.Password == p.Second.Item.Password && p.First.Item.Login == p.Second.Item.Login && p.First.Item.Expires == p.Second.Item.Expires)), $"{item.Title}: other versions after reopening"); } Check(again.Journal.SequenceEqual(vault.Journal), "The journal differs after reopening"); }
            // Two things in one save: both have its number.
            Save(mail, net); Check(vault.Version == 2 && Tree(mail.Id) == "*2" && Tree(net.Id) == "*2" && vault.Journal.Select(e => (e.Version, e.Action, e.Target)).SequenceEqual([(2, JournalAction.Created, JournalTarget.Entry), (2, JournalAction.Created, JournalTarget.File)]), "New things: " + Tree(mail.Id) + " / " + Tree(net.Id));
            Save(net with { Text = Net(2) }); Save(mail = mail with { Password = "Demo-2", Login = "demo" }, net with { Text = Net(3) });
            Check(vault.Version == 4 && Tree(net.Id) == "2 3<2 *4<3" && Tree(mail.Id) == "2 *4<2" && vault.Journal[^2] is { Fields: "lp", VersionKey: "4", WasKey: "2" } && vault.Journal[^1] is { Fields: "n", Version: 4, VersionKey: "4", WasKey: "3" }, "Edits: " + Tree(net.Id) + " / " + Tree(mail.Id));
            Check(vault.GetHistory(net.Id).Select(v => v.Item!.Text).SequenceEqual([Net(1), Net(2), Net(3)]) && vault.GetHistory(mail.Id)[0].Item is { Password: "Demo-1", Login: "old-demo", Text: "заметка\nвторая" } first && first.Expires == mail.Expires, "Former contents"); Reopened();
            // Case 1: back to v.2 without changes: the pointer moves, there is no new version, the vault gets a number.
            Back(net with { Text = Net(1) }, "2"); Check(vault.Version == 5 && Tree(net.Id) == "3<2 4<3 *2" && Tree(mail.Id) == "2 *4<2" && vault.GetItem(net.Id).Text == Net(1) && vault.Journal[^1] is { Action: JournalAction.Switched, VersionKey: "2", WasKey: "4", Version: 5 }, "Switching: " + Tree(net.Id) + " " + vault.Journal[^1]); Reopened();
            // Case 2: back to v.3 and changed: a new version, a branch of v.3; then a branch of that branch.
            Back(net with { Text = Net(2) + "\nправка" }, "3"); Check(vault.Version == 6 && Tree(net.Id) == "2 3<2 4<3 *6<3" && vault.Journal[^1] is { Action: JournalAction.Edited, Fields: "n", VersionKey: "6", WasKey: "3" }, "A branch: " + Tree(net.Id));
            Save(net with { Text = Net(2) + "\nправка 2" }); Back(net with { Text = Net(9) }, "6"); Check(Tree(net.Id) == "2 3<2 4<3 6<3 7<6 *8<6" && vault.GetHistory(net.Id)[3].Item!.Text == Net(2) + "\nправка", "A branch of a branch: " + Tree(net.Id)); Reopened();
            // The same for an entry; a returned version in another folder is a new one.
            Back(mail with { Password = "Demo-1", Login = "old-demo" }, "2"); Check(Tree(mail.Id) == "4<2 *2" && vault.GetItem(mail.Id).Password == "Demo-1", "Switching an entry: " + Tree(mail.Id));
            Back(mail with { FolderId = work }, "4"); Check(Tree(mail.Id) == "2 4<2 *10<4" && vault.Journal[^1] is { Action: JournalAction.Moved, Fields: "f" } && vault.GetHistory(mail.Id)[^1].Folder == vault.Folders[2].Name && vault.GetHistory(mail.Id)[0].Folder == vault.Folders[1].Name, "Returning and moving: " + Tree(mail.Id) + vault.Journal[^1]);
            // The limit: ten former ones for the item, the current one is never deleted, a deleted parent stays named.
            for (int n = 20; n < 32; n++) Save(net with { Text = Net(n) }); var kept = vault.GetHistory(net.Id); Check(kept.Count == 11 && kept[^1].IsCurrent && kept[0].Number == vault.Version - 10 && kept[0].ParentKey == (vault.Version - 11).ToString() && kept.Take(10).Select(v => v.Item!.Text).SequenceEqual(Enumerable.Range(21, 10).Select(Net)), "The limit: " + Tree(net.Id));
            string old = kept[0].Key; Back(net with { Text = Net(21) }, old); Check(vault.GetHistory(net.Id)[^1].Key == old && vault.GetHistory(net.Id).Count == 11, "Switching to the oldest: " + Tree(net.Id)); Save(net with { Text = Net(50) }); Save(net with { Text = Net(51) });
            Check(vault.GetHistory(net.Id).Count == 11 && vault.GetHistory(net.Id)[^1].Item!.Text == Net(51) && vault.GetHistory(net.Id).All(v => v.Item is not null), "Deleting the oldest after a switch: " + Tree(net.Id)); Reopened();
            // The oldest one is current: others go, not this one.
            string back = vault.GetHistory(net.Id)[0].Key; Back(vault.GetHistory(net.Id)[0].Item!, back); vault.SaveChanges(new() { Items = [mail with { Login = "x", FolderId = work }] }, new SaveOptions { History = new() { Versions = 5 } }); Check(vault.GetHistory(net.Id)[^1].Key == back && vault.GetHistory(mail.Id).Count <= 6, "The current version was deleted");
            // Turned off: nothing new is kept, nothing old is deleted; switching still keeps the present one.
            int count = vault.HistoryCount(net.Id); vault.SaveChanges(new() { Items = [net with { Text = Net(60) }] }, new SaveOptions { History = new() { Keep = false } }); Check(vault.HistoryCount(net.Id) == count && vault.GetHistory(net.Id).All(v => v.Item is not null) && vault.GetHistory(net.Id)[^1].ParentKey == back, "History turned off: " + Tree(net.Id));
            // A failed save: the versions stay as they were. A deleted item goes with its history and leaves a line.
            string tree = Tree(net.Id); using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read)) { var field = typeof(VaultSession).GetField("writer", BindingFlags.NonPublic | BindingFlags.Instance)!; field.SetValue(vault, new AtomicVaultFile(busyWait: TimeSpan.Zero)); Reject(() => Save(net with { Text = "x" }), "A held file was saved"); field.SetValue(vault, new AtomicVaultFile()); } Check(Tree(net.Id) == tree, "A failed save changed the history");
            var temp = new VaultItem(NewId(), home, ItemKind.Text, "Временный | файл\u20ac.txt", Text: "x"); Save(temp); Save(temp with { Text = "y" }); int lines = vault.Journal.Count; vault.SaveChanges(new() { DeletedItems = [temp.Id] }); Check(vault.Journal.Count == lines + 1 && vault.Journal[^1] is { Action: JournalAction.Deleted, Title: "Временный | файл\u20ac.txt", Target: JournalTarget.File }, "The line about a deleted file: " + vault.Journal[^1]);
            string folder = NewId(); var code = new OtpCode(NewId(), "Код Demo", "", OtpKey.Parse("GEZDGNBVGY3TQOJQ")); vault.SaveChanges(new() { Folders = [new(folder, new("Проекты", vault.Folders[0].Id))], Codes = [new(code.Id, code)] }); vault.SaveChanges(new() { Folders = [new(folder, null)], Codes = [new(code.Id, code with { Title = "Код" })] }); vault.SaveChanges(new() { Codes = [new(code.Id, null)] });
            Check(vault.Journal.TakeLast(5).Select(e => (e.Target, e.Action, e.Title)).SequenceEqual([(JournalTarget.Folder, JournalAction.Created, "Проекты"), (JournalTarget.Code, JournalAction.Created, "Код Demo"), (JournalTarget.Folder, JournalAction.Deleted, "Проекты"), (JournalTarget.Code, JournalAction.Edited, "Код"), (JournalTarget.Code, JournalAction.Deleted, "Код")]) && vault.Journal.Select(e => e.Version).SequenceEqual(vault.Journal.Select(e => e.Version).Order()) && vault.Journal[^1].Version == vault.Version && !File.ReadAllText(file).Contains("GEZD"), "Folders and codes in the journal"); Reopened();
        }
    });
    Test("one save is one version: nine edits, former numbers, a long journal", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string file = Path.Combine(root, "one-save.kdbx");
        using (var vault = TestVault.Create(file, password))
        {
            string home = vault.Folders[1].Id, first = NewId(), second = NewId();
            var items = Enumerable.Range(1, 4).Select(n => new VaultItem(NewId(), home, n % 2 == 0 ? ItemKind.Text : ItemKind.Login, "Запись " + n, Text: "текст " + n)).ToArray();
            vault.SaveChanges(new() { Items = items });
            var code = new OtpCode(NewId(), "Код Demo", "", OtpKey.Parse("GEZDGNBVGY3TQOJQ"));
            // Everything at once: folders, an edit, an edit with a move, a new entry, a deletion, a code.
            var changes = new VaultChanges { Folders = [new(first, new("Дом", home)), new(second, new("Дача", first))], Items = [items[0] with { Login = "x" }, items[1] with { Text = "другой", FolderId = first }, items[2] with { Site = "https://example.com" }, new(NewId(), second, ItemKind.Login, "Новая"), new(NewId(), second, ItemKind.Text, "Новый.txt", Text: "а")], DeletedItems = [items[3].Id], Codes = [new(code.Id, code)] };
            vault.SaveChanges(changes); Check(changes.Count == 9 && vault.Version == 3 && vault.Journal.Count(line => line.Version == 3) == 9 && vault.Journal.Count == 13, $"Nine edits: V{vault.Version}, {vault.Journal.Count}");
            foreach (var item in items[..3]) Check(vault.GetHistory(item.Id)[^1] is { Key: "3", ParentKey: "2", IsCurrent: true }, "A version of an entry has another number than the save");
            Check(vault.GetHistory(items[0].Id)[0].SavedAt <= vault.GetHistory(items[0].Id)[1].SavedAt && vault.GetHistory(items[0].Id)[1].SavedAt == vault.GetHistory(items[1].Id)[1].SavedAt, "One save has several times");
            using (var again = VaultSession.Open(file, password)) Check(again.Version == 3 && again.Journal.SequenceEqual(vault.Journal), "The order of the lines after opening again");
            // Deleting the history belongs to the same version as the edits.
            vault.SaveChanges(new() { ForgetHistory = true, Items = [items[0] with { Login = "y" }] }); Check(vault.Version == 4 && vault.Journal.Where(line => line.Version == 4).Select(line => line.Target).SequenceEqual([JournalTarget.History, JournalTarget.Entry]) && vault.GetHistory(items[0].Id).Select(v => v.Key).SequenceEqual(["3", "4"]), "Deleting the history with an edit: V" + vault.Version);
        }
        // A vault from before 1.53, where every changed thing had a number: they stay, the next save is one more.
        using (var raw = new RawVault(file, password))
        {
            var lines = raw.Data.Get("easy-pass-vault:journal").Split('\n').ToList(); for (int n = 0; n < lines.Count; n++) lines[n] = (n + 4) + lines[n][lines[n].IndexOf('|')..];
            raw.Data.Set("easy-pass-vault:journal", string.Join('\n', lines)); raw.Data.Set("easy-pass-vault:version", (lines.Count + 3).ToString()); raw.Save();
        }
        using (var vault = VaultSession.Open(file, password))
        {
            int was = vault.Version; var numbers = vault.Journal.Select(line => line.Version).ToArray(); Check(numbers.Distinct().Count() == numbers.Length && numbers[^1] == was, "The former numbers");
            vault.SaveChanges(new() { Items = vault.Items.Select(item => vault.GetItem(item.Id) with { Title = item.Title + "!" }).ToArray() }); Check(vault.Version == was + 1 && vault.Journal.Select(line => line.Version).Take(numbers.Length).SequenceEqual(numbers) && vault.Journal.Skip(numbers.Length).All(line => line.Version == was + 1), $"After the former numbers: V{was} → V{vault.Version}");
        }
        // The journal keeps 2000 lines, but no version with a part of them; the newest one is whole whatever its size is.
        file = Path.Combine(root, "one-save-long.kdbx");
        using (var vault = TestVault.Create(file, password))
        {
            string home = vault.Folders[1].Id; VaultItem[] Many(int count, string mark) => Enumerable.Range(0, count).Select(n => new VaultItem(NewId(), home, ItemKind.Login, mark + n)).ToArray();
            int Lines(int version) => vault.Journal.Count(line => line.Version == version);
            vault.SaveItems(Many(900, "a")); vault.SaveItems(Many(900, "b")); Check(vault.Journal.Count == 1800, "The journal is cut too early");
            vault.SaveItems(Many(300, "c")); Check(Lines(2) == 0 && Lines(3) == 900 && Lines(4) == 300, $"A version was cut in the middle: {Lines(2)} {Lines(3)} {Lines(4)}");
            vault.SaveItems(Many(2300, "d")); Check(Lines(5) == 2300 && vault.Journal.Count == 2300, "The newest version is not whole: " + vault.Journal.Count);
            vault.SaveItems(Many(1, "e")); Check(Lines(5) == 0 && Lines(6) == 1 && vault.Journal.Count == 1, "After a version longer than the journal: " + vault.Journal.Count);
        }
    });
    Test("history: other programs, damaged differences, attachments, vaults without a history", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string Net(int n) => string.Join('\n', Enumerable.Range(0, 60).Select(k => k == 3 ? "Роутер: demo-" + n : "Строка сети " + k));
        const string patchField = "easy-pass-vault:text-changes";
        string Make(string name, out VaultItem net) { string path2 = Path.Combine(root, name); using var vault = TestVault.Create(path2, password); net = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Text, "Сеть.txt", Text: Net(1)); for (int n = 1; n <= 5; n++) vault.SaveItem(net with { Text = Net(n) }); return path2; }
        string Texts(VaultSession vault, string id) => string.Join(" ", vault.GetHistory(id).Select(v => (v.Number == 0 ? "?" : "v" + v.Number) + "=" + (v.Item is null ? "нет" : Enumerable.Range(1, 99).FirstOrDefault(n => v.Item.Text == Net(n)).ToString())));
        // Another program sees whole entries and a clear note where only the differences are.
        string file = Make("history-foreign.kdbx", out var net);
        using (var raw = new RawVault(file, password)) { var entry = raw.Entry(net.Id); Check(entry.History.UCount == 4 && raw.Database.HistoryMaxItems == -1 && raw.Database.HistoryMaxSize == -1 && entry.Strings.ReadSafe("Notes") == Net(5) && entry.History.All(old => old.Strings.ReadSafe("Notes").Contains("только отличия") && old.Strings.ReadSafe(patchField).Length < 400 && old.CustomData.Get("easy-pass-vault:item-version") is not null), "What another program sees"); }
        // It edits the file as KeePass does, with a backup: the numbers stay, its version has none, every text is there.
        using (var raw = new RawVault(file, password)) { var entry = raw.Entry(net.Id); entry.CreateBackup(raw.Database); raw.Set(net.Id, "Notes", Net(70)); entry.Touch(true); raw.Save(); }
        using (var vault = VaultSession.Open(file, password)) { Check(Texts(vault, net.Id) == "v2=1 v3=2 v4=3 v5=4 v6=5 ?=70" && vault.GetItem(net.Id).Text == Net(70), "After KeePass: " + Texts(vault, net.Id)); vault.SaveItem(net with { Text = Net(71) }); Check(Texts(vault, net.Id) == "v2=1 v3=2 v4=3 v5=4 v6=5 ?=70 v7=71", "A version after KeePass: " + Texts(vault, net.Id)); }
        // It returns a former version, with the note about the differences in it: the real text is shown.
        using (var raw = new RawVault(file, password)) { var entry = raw.Entry(net.Id); entry.CreateBackup(raw.Database); var old = entry.History.First(); entry.Strings.Set("Notes", old.Strings.Get("Notes")); entry.Strings.Set(patchField, old.Strings.Get(patchField)); raw.Save(); }
        using (var vault = VaultSession.Open(file, password)) { Check(vault.GetItem(net.Id).Text == Net(1) && vault.Items.Single().Text == Net(1), "A version returned in KeePass shows the note instead of the text"); vault.SaveItem(vault.GetItem(net.Id) with { Title = "Другое.txt" }); Check(vault.GetHistory(net.Id).All(v => v.Item is not null) && vault.GetItem(net.Id).Text == Net(1), "Saving after that lost a text: " + Texts(vault, net.Id)); }
        // The text is changed without a backup, as versions before 1.50 do: the base is gone. The present text stays, a wrong one is never shown.
        file = Make("history-lost.kdbx", out net); using (var raw = new RawVault(file, password)) { raw.Set(net.Id, "Notes", Net(80)); raw.Save(); }
        using (var vault = VaultSession.Open(file, password)) { Check(Texts(vault, net.Id) == "v2=нет v3=нет v4=нет v5=нет ?=80", "The base is gone: " + Texts(vault, net.Id)); vault.SaveItem(net with { Text = Net(81) }); Check(Texts(vault, net.Id) == "v2=нет v3=нет v4=нет v5=нет ?=80 v7=81", "Saving over a lost base: " + Texts(vault, net.Id));
            // The base comes back: so do the texts.
            vault.SaveItem(net with { Text = Net(5) }); Check(Texts(vault, net.Id) == "v2=1 v3=2 v4=3 v5=4 ?=80 v7=81 v8=5", "The base is back: " + Texts(vault, net.Id)); }
        // One damaged version does not spoil the others.
        file = Make("history-damaged.kdbx", out net); using (var raw = new RawVault(file, password)) { var old = raw.Entry(net.Id).History.GetAt(1); old.Strings.Set(patchField, new KeePassLib.Security.ProtectedString(true, old.Strings.ReadSafe(patchField).Replace("demo-2", "demo-X"))); raw.Save(); }
        using (var vault = VaultSession.Open(file, password)) { Check(Texts(vault, net.Id) == "v2=1 ?=нет v4=3 v5=4 v6=5" || Texts(vault, net.Id) == "v2=1 v3=нет v4=3 v5=4 v6=5", "One damaged version: " + Texts(vault, net.Id)); vault.SaveItem(net with { Text = Net(9) }); Check(vault.GetHistory(net.Id).Count(v => v.Item is null) == 1, "Saving with a damaged version: " + Texts(vault, net.Id)); }
        // A vault without a history: no number is made up; a long history of another program does not go at once.
        file = Path.Combine(root, "history-none.kdbx"); var mail = new VaultItem(NewId(), "", ItemKind.Login, "Почта", "demo-0");
        using (var vault = TestVault.Create(file, password)) vault.SaveItem(mail = mail with { FolderId = vault.Folders[1].Id });
        using (var raw = new RawVault(file, password)) { var entry = raw.Entry(mail.Id); entry.CustomData.Remove("easy-pass-vault:item-version"); entry.CustomData.Remove("easy-pass-vault:item-folder"); raw.Data.Remove("easy-pass-vault:journal"); entry.LastModificationTime = new DateTime(2026, 11, 5, 9, 0, 0, DateTimeKind.Utc); for (int n = 0; n < 15; n++) { entry.CreateBackup(null); entry.History.Last().LastModificationTime = new DateTime(2026, 10, 1 + n, 9, 0, 0, DateTimeKind.Utc); } raw.Save(); }
        using (var vault = VaultSession.Open(file, password))
        {
            var all = vault.GetHistory(mail.Id); Check(all.Count == 16 && all.All(v => v.Number == 0 && v.ParentKey == "") && all[^1].SavedAt == new DateTime(2026, 11, 5, 9, 0, 0, DateTimeKind.Utc) && vault.Journal.Count == 0, "Without a history: " + all.Count);
            vault.SaveItem(mail with { Login = "demo-1" }); all = vault.GetHistory(mail.Id); Check(all.Count == 16 && all[^1].Number == vault.Version && all[^1].ParentKey == all[^2].Key && all[^2].Number == 0 && all[0].SavedAt.Day == 2, "The first save with a history: " + string.Join(" ", all.Select(v => v.Key)));
            string key = all[^2].Key; vault.SaveChanges(new() { Items = [mail], Restored = new Dictionary<string, string> { [mail.Id] = key } }); Check(vault.GetHistory(mail.Id)[^1].Key == key && vault.GetItem(mail.Id).Login == "demo-0" && vault.Journal[^1] is { Action: JournalAction.Switched } last && last.VersionKey == key, "Switching to a version without a number"); vault.SaveItem(mail with { Login = "demo-3" }); Check(vault.GetHistory(mail.Id)[^1].ParentKey == key, "The parent of a version after that");
        }
        // Attachments: up to 1 MB stay in former versions, the same one is in the file once; a larger one is only named and the present one stays.
        file = Path.Combine(root, "history-files.kdbx"); var small = new VaultAttachment("малое.bin", AttachmentContent.FromBytes(System.Security.Cryptography.RandomNumberGenerator.GetBytes(900_000))); var large = new VaultAttachment("большое.bin", AttachmentContent.FromBytes(System.Security.Cryptography.RandomNumberGenerator.GetBytes(1_150_000)));
        using (var vault = TestVault.Create(file, password))
        {
            var item = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Login, "Договор", "0") { Attachments = VaultAttachments.Sorted([small, large]) }; vault.SaveItem(item); long once = vault.FileSize; for (int n = 1; n <= 5; n++) vault.SaveItem(item with { Login = "" + n }); Check(vault.FileSize - once < 20_000, $"The same attachment is stored again: {vault.FileSize - once}");
            var first = vault.GetHistory(item.Id)[0]; Check(first.Item!.Attachments.Select(a => a.Name).SequenceEqual(["малое.bin"]) && first.Skipped is [{ Name: "большое.bin", Size: 1_150_000 }], "Attachments of a former version");
            vault.SaveItem(item with { Login = "без малого", Attachments = [large] }); vault.SaveChanges(new() { Items = [item with { Login = "5" }], Restored = new Dictionary<string, string> { [item.Id] = vault.GetHistory(item.Id)[^2].Key } }); Check(vault.Journal[^1].Action == JournalAction.Switched && vault.GetItem(item.Id).Attachments.Count == 2, "Returning a version with its small attachment: " + vault.Journal[^1]);
            foreach (var (limit, left) in new[] { (0L, 0), (HistoryOptions.Everything, 2), (5L * 1024 * 1024, 2) }) { vault.SaveChanges(new() { Items = [item with { Login = "limit " + limit }] }, new SaveOptions { History = new() { AttachmentBytes = limit } }); Check(vault.GetHistory(item.Id)[^2].Item!.Attachments.Count == left, $"The limit {limit}: {vault.GetHistory(item.Id)[^2].Item!.Attachments.Count}"); }
        }
        // How much it takes: ten former versions of a file with a small change in each.
        foreach (int count in new[] { 300, 3000 })
        {
            string Big(int n) => string.Join('\n', Enumerable.Range(0, count).Select(k => k == n * 7 + 5 ? $"Изменено {n}: вымышленное значение" : $"Строка {k}: вымышленный текст для замера размера")); file = Path.Combine(root, $"history-{count}.kdbx"); using var vault = TestVault.Create(file, password); var item = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Text, "Большой.txt", Text: Big(0)); vault.SaveItem(item); long one = vault.FileSize;
            var watch = Stopwatch.StartNew(); for (int n = 1; n <= 10; n++) vault.SaveItem(item with { Text = Big(n) }); long save = watch.ElapsedMilliseconds / 10; watch.Restart(); using (var again = VaultSession.Open(file, password)) { long open = watch.ElapsedMilliseconds; Check(again.GetHistory(item.Id).Select(v => v.Item!.Text).SequenceEqual(Enumerable.Range(0, 11).Select(Big)), "The texts of a large file"); int whole = Encoding.UTF8.GetByteCount(Big(1)); Console.WriteLine($"History of a file with {count} lines, 10 former versions: file {one / 1024} KB with one version, {vault.FileSize / 1024} KB with the differences, about {(one + 10 * (whole + 700)) / 1024} KB if they were whole; save {save} ms, open {open} ms"); }
        }
    });
    Test("names without a date: both forms are read, new files have only the number, taken names stay with their owners", () =>
    {
        foreach (var (name, series, number) in new[] { ("demo-vault_v12.kdbx", "demo-vault", 12), ("demo-vault_2026-12-27_v12.kdbx", "demo-vault", 12), ("a_v2_v3.kdbx", "a_v2", 3), ("a_v0.kdbx", "a_v0", 0), ("a_v012.kdbx", "a_v012", 0), ("a_v.kdbx", "a_v", 0), ("_v5.kdbx", "_v5", 0), ("a_v9999999999.kdbx", "a_v9999999999", 0), ("demo_v11 (2).kdbx", "demo_v11 (2)", 0) })
            Check(VaultVersions.Parse(name) == new VaultVersions.VersionName(series, number), "Parsed wrongly: " + name + " " + VaultVersions.Parse(name));
        Check(VaultVersions.ParseCopy("demo_v11 (2).kdbx") == new VaultVersions.VersionName("demo", 11) && VaultVersions.ParseCopy("demo (2).kdbx").Number == 0, "A repeated name");
        Check(VaultVersions.PathFor("C:\\x", "demo-vault", 12) == "C:\\x\\demo-vault_v12.kdbx", "The name of a new file");

        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string Names(string folder) => string.Join(' ', Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
        foreach (bool inName in new[] { false, true })
        {
            // Former copies in the old form, made here (they are in the list), and a file of the user in each form.
            string folder = Path.Combine(root, "names-" + inName); Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, inName ? "Demo_2026-12-20_v1.kdbx" : "Demo.kdbx"); VaultItem item;
            using (var made = TestVault.Create(file, password)) { item = new(NewId(), made.Folders[1].Id, ItemKind.Login, "Demo", Password: "p0"); made.SaveChanges(new() { Items = [item] }, new SaveOptions { PastFiles = 3 }); }
            string first = Path.Combine(folder, "Demo_v1.kdbx"), dated = Path.Combine(folder, "Demo_2026-12-20_v1.kdbx");
            if (!inName)
            {
                // As 1.50 has left it: the same file and the same record of it with the date in the name.
                File.Move(first, dated);
                using (var raw = new RawVault(file, password)) { raw.Data.Set("easy-pass-vault:past-files", raw.Data.Get("easy-pass-vault:past-files")!.Replace("Demo_v1.kdbx", "Demo_2026-12-20_v1.kdbx")); raw.Save(); }
            }
            else { File.Move(file, Path.Combine(folder, "Demo_2026-12-21_v2.kdbx")); file = Path.Combine(folder, "Demo_2026-12-21_v2.kdbx"); using (var raw = new RawVault(file, password)) { raw.Data.Set("easy-pass-vault:saved-as", "Demo_2026-12-21_v2.kdbx"); raw.Save(); } }
            string own = Path.Combine(folder, "Demo_v3.kdbx"), ownDated = Path.Combine(folder, "Demo_2026-01-01_v2.kdbx"); File.WriteAllText(ownDated, "файл пользователя"); if (!inName) File.WriteAllText(own, "файл пользователя");
            using var vault = VaultSession.Open(file, password);
            for (int n = 1; n <= 4; n++) vault.SaveChanges(new() { Items = [item with { Password = "p" + n }] }, new SaveOptions { PastFiles = 3, VersionInName = inName });
            Check(vault.Version == 6 && File.ReadAllText(ownDated) == "файл пользователя" && (inName || File.ReadAllText(own) == "файл пользователя"), "A file of the user was touched");
            // The dated former copy is over the number now and is gone; the taken name got " (2)".
            Check(Names(folder) == (inName ? "Demo_2026-01-01_v2.kdbx Demo_v3.kdbx Demo_v4.kdbx Demo_v5.kdbx Demo_v6.kdbx" : "Demo.kdbx Demo_2026-01-01_v2.kdbx Demo_v3 (2).kdbx Demo_v3.kdbx Demo_v4.kdbx Demo_v5.kdbx"), "Names: " + Names(folder));
            if (inName) continue;
            Check(VaultVersions.List(file, 6).Select(x => x.Number).SequenceEqual([6, 5, 4, 3, 3, 2]), "The list of versions");
            // The damaged main file: the copy with " (2)" is offered too, also after the program forgot everything else.
            File.WriteAllText(file, "совсем не хранилище"); File.Delete(Path.Combine(folder, "Demo_v5.kdbx")); File.Delete(Path.Combine(folder, "Demo_v4.kdbx"));
            var past = VaultSession.OpenPast(file, password, 6);
            Check(past.Select(x => (Path.GetFileName(x.FilePath), x.Version)).SequenceEqual([("Demo_v3 (2).kdbx", 3)]), "The former copy is not offered"); foreach (var open in past) open.Dispose();
            using var vault2 = VaultSession.Open(Path.Combine(folder, "Demo_v3 (2).kdbx"), password); for (int n = 1; n <= 4; n++) { vault2.SaveChanges(new() { Items = [item with { Password = "q" + n }] }, new SaveOptions { PastFiles = 1, Main = n == 1 ? vault2.FindMain() : null }); }
            Check(!File.Exists(Path.Combine(folder, "Demo_v3 (2).kdbx")) && File.Exists(own), "The copy with a repeated name is not counted among the former ones: " + Names(folder));
        }
    });
    Test("deleting all former versions: counted, gone from the decrypted contents, the present ones do not change", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string Xml(string file) { using var raw = new RawVault(file, password); using var stream = new MemoryStream(); new KeePassLib.Serialization.KdbxFile(raw.Database).Save(stream, raw.Root, KeePassLib.Serialization.KdbxFormat.PlainXml, null); string xml = Encoding.UTF8.GetString(stream.ToArray()); return xml + "\n" + string.Join('\n', raw.Data.Select(pair => pair.Value)) + string.Join('\n', raw.Root.GetEntries(true).SelectMany(e => e.CustomData).Select(pair => pair.Value)); }
        byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
        string file = Path.Combine(root, "forget.kdbx"); var options = new SaveOptions(); string body = string.Join('\n', Enumerable.Range(0, 60).Select(n => "строка " + n));
        VaultItem mail, net, gone; string moved = NewId();
        using (var vault = TestVault.Create(file, password))
        {
            string folder = vault.Folders[1].Id;
            mail = new(NewId(), folder, ItemKind.Login, "OLDTITLE почта", "OLDLOGIN", "OLDPASSWORD-1", "https://oldsite.example.com", "OLDNOTE") { Attachments = [new("OLDFILE.txt", AttachmentContent.FromBytes(Bytes("OLDATTACHMENT")), DateTime.UtcNow)] };
            net = new(NewId(), folder, ItemKind.Text, "сеть.txt", Text: body + "\nOLDLINE"); gone = new(NewId(), folder, ItemKind.Login, "OLDGONE", Password: "x");
            vault.SaveChanges(new() { Items = [mail, net, gone], Folders = [new(moved, new("OLDFOLDER", vault.Folders[0].Id))] }, options);
            mail = mail with { Title = "Почта", Login = "demo", Password = "OLDPASSWORD-2", FolderId = moved }; net = net with { Text = body + "\nOLDLINE2\nконец" };
            vault.SaveChanges(new() { Items = [mail, net], DeletedItems = [gone.Id] }, options);
            mail = mail with { Password = "NEWPASSWORD", Site = "https://new.example.com", Text = "NEWNOTE", Attachments = [new("new.txt", AttachmentContent.FromBytes(Bytes("NEWATTACHMENT")), DateTime.UtcNow)] }; net = net with { Text = body.Replace("строка 5\n", "NEWLINE\n") };
            vault.SaveChanges(new() { Items = [mail, net], Folders = [new(moved, new("Работа 2", vault.Folders[0].Id))] }, options);
        }
        // Another program has made the former text the present one: its text is only the difference from a text in the history.
        var swap = new VaultItem(NewId(), mail.FolderId, ItemKind.Text, "обмен.txt", Text: body + "\nBACKLINE");
        using (var vault = VaultSession.Open(file, password)) { vault.SaveItem(swap); vault.SaveItem(swap with { Text = body + "\nOLDSWAP" }); vault.SaveItem(swap with { Text = body + "\nOLDSWAP2" }); }
        using (var raw = new RawVault(file, password))
        {
            const string patch = "easy-pass-vault:text-changes"; var entry = raw.Entry(swap.Id); var old = entry.History.GetAt(0); Check(old.Strings.Exists(patch), "The former text is whole");
            var whole = entry.CloneDeep(); whole.History.Clear(); entry.Strings.Set(patch, old.Strings.GetSafe(patch)); entry.Strings.Set("Notes", old.Strings.GetSafe("Notes")); entry.History.Add(whole); raw.Save();
        }
        string[] words = ["OLDTITLE", "OLDLOGIN", "OLDPASSWORD", "oldsite", "OLDNOTE", "OLDFILE", "OLDLINE", "OLDGONE", "OLDFOLDER", "OLDSWAP", Convert.ToBase64String(Bytes("OLDATTACHMENT"))];
        string before = Xml(file); Check(words.All(before.Contains), "The check does not see: " + string.Join(' ', words.Where(word => !before.Contains(word))));
        using (var vault = VaultSession.Open(file, password))
        {
            Check(vault.GetItem(swap.Id).Text == swap.Text && vault.FormerVersions == 7 && vault.FormerVersions == vault.Items.Sum(item => vault.HistoryCount(item.Id)), "The number of former versions: " + vault.FormerVersions);
            int version = vault.Version; var items = vault.Items.ToDictionary(item => item.Id, item => vault.GetItem(item.Id));
            // Any failure leaves everything as it was.
            Check(vault.FormerVersions == 7 && new VaultChanges { ForgetHistory = true }.Count == 1, "Deleting the history is one change");
            vault.SaveChanges(new() { ForgetHistory = true }, options with { History = new() { Keep = false } });
            Check(vault.FormerVersions == 0 && vault.Version == version + 1, "The former versions stayed");
            foreach (var (id, item) in items) { var now = vault.GetItem(id); Check(now.Equals(item) || now with { Attachments = [] } == item with { Attachments = [] } && now.Attachments.Select(a => a.Name).SequenceEqual(item.Attachments.Select(a => a.Name)), "A present item was changed: " + item.Title); Check(vault.GetHistory(id) is [{ IsCurrent: true, ParentKey: "" }], "A trace of a former version"); }
            Check(vault.Journal is [.., { Target: JournalTarget.History, Action: JournalAction.Deleted, WasKey: "7" }] && vault.Journal.Any(line => line.Id == mail.Id && line.Title == "Почта") && vault.Journal.All(line => line.Id != gone.Id), "The journal");
        }
        string after = Xml(file); Check(words.All(word => !after.Contains(word)), "Still in the file: " + string.Join(' ', words.Where(after.Contains))); Check(after.Contains("NEWPASSWORD") && after.Contains("NEWLINE") && after.Contains("BACKLINE") && after.Contains("Работа 2"), "Present values are gone");
        using (var vault = VaultSession.Open(file, password))
        {
            // Together with other edits: the history is deleted first, so with the history on the value replaced now stays.
            vault.SaveChanges(new() { ForgetHistory = true, Items = [mail with { Password = "THIRD" }] }, options);
            Check(vault.GetHistory(mail.Id) is [{ Item.Password: "NEWPASSWORD" }, { IsCurrent: true, Item.Password: "THIRD" }] && vault.FormerVersions == 1, "Edits together with the deletion");
            // With the history off nothing of it stays, even when a former version was returned before.
            string key = vault.GetHistory(mail.Id)[0].Key;
            vault.SaveChanges(new() { ForgetHistory = true, Items = [mail with { Password = "NEWPASSWORD" }], Restored = new Dictionary<string, string> { [mail.Id] = key } }, options with { History = new() { Keep = false } });
            Check(vault.FormerVersions == 0 && vault.GetItem(mail.Id).Password == "NEWPASSWORD", "A returned version kept another one");
        }
        Check(!Xml(file).Contains("THIRD"), "The replaced password is still in the file");
        string bad = Path.Combine(root, "forget-fails.kdbx"); File.Copy(file, bad);
        using (var vault = VaultSession.Open(bad, password, new AtomicVaultFile(stage => { if (stage == "before-replace" && File.Exists(bad + ".fail")) throw new IOException("SIMULATED"); })))
        {
            vault.SaveItem(mail with { Password = "FOURTH" }); File.WriteAllText(bad + ".fail", ""); int version = vault.Version;
            Reject(() => vault.SaveChanges(new() { ForgetHistory = true }, options), "The failure was not reported"); Check(vault.FormerVersions == 1 && vault.Version == version, "A failed save deleted the history");
        }
    });
    Test("search in both alphabets: the quick look says the same as the full one", () =>
    {
        const string letters = "aбschщшяйкx wv.ё1Ы𝒳İ\n"; var random = new Random(5); string Word(int most) => new(Enumerable.Range(0, random.Next(1, most)).Select(_ => letters[random.Next(letters.Length)]).ToArray());
        int found = 0; for (int round = 0; round < 40_000; round++) { string text = Word(24); var query = new TextQuery(Word(5), true); bool full = text.Contains(query.Text!, StringComparison.OrdinalIgnoreCase) || TextMatches.Find(text, query, 1).Count > 0; if (full) found++; Check(TextMatches.Contains(text, query) == full, $"«{query.Text}» in «{text}»: not {full}"); }
        Check(found > 1000, "Too few matches to tell: " + found);
    });
    Test("search in former versions: the latest one with the query, by the fields of the list, never by passwords", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)); string file = Path.Combine(root, "former-search.kdbx");
        using var vault = TestVault.Create(file, password); string folder = vault.Folders[1].Id; string body = string.Join('\n', Enumerable.Range(0, 200).Select(n => "строка " + n));
        var mail = new VaultItem(NewId(), folder, ItemKind.Login, "Старое имя", "sample-user", "Тайна-sample", "https://old.example.com", "первая\nвторая Метка строка\nтретья"); var text = new VaultItem(NewId(), folder, ItemKind.Text, "a.txt", Text: body + "\nметка в файле\nконец"); var still = new VaultItem(NewId(), folder, ItemKind.Login, "Без истории", "sample");
        vault.SaveItems([mail, text, still]); vault.SaveItem(mail with { Login = "sample-user2" }); vault.SaveItem(mail with { Title = "Новое имя", Login = "demo", Site = "https://new.example.com", Text = "", Password = "Другая" }); vault.SaveItem(text with { Text = body });
        IReadOnlyList<FormerFind> Find(TextQuery query) { var run = vault.SearchFormer().Find(query); Check(run.Continue(), "The search did not come to the end"); return run.Found; }
        Check(Find("sample") is [{ Field: 'l', Line: "sample-user2", Number: 3 } one] && one.Id == mail.Id, "Not the latest version, or an item without a history"); Check(Find("СТАРОЕ") is [{ Field: 't', Number: 3 }] && Find("old.example") is [{ Field: 'u' }] && Find("тайна").Count == 0 && Find("нет такого").Count == 0, "The fields");
        var both = Find("метка"); Check(both.Count == 2 && both.Single(hit => hit.Id == mail.Id) is { Field: 'n', Line: "вторая Метка строка" } && both.Single(hit => hit.Id == text.Id) is { Field: 'n', Line: "метка в файле", Number: 2 }, "The line of a note or of a stored difference"); Check(Find(new TextQuery("metka", true)).Count == 2 && Find("metka").Count == 0, "The other alphabet");
        Check(vault.SearchFormer().CountInText(both[1], "строка", 1000) == 200 + 0 || vault.SearchFormer().CountInText(both[0], "строка", 1000) == 200, "The number of matches in a former text"); var key = both.Single(hit => hit.Id == text.Id).Key; Check(vault.GetHistory(text.Id).Single(version => version.Key == key).Item!.Text == text.Text, "The key leads to another version");
        // The names of attachments, also of one that was too large to stay; a note or a title goes before them.
        VaultAttachment Of(string name, int size) => new(name, AttachmentContent.FromBytes(new byte[size]));
        var scans = new VaultItem(NewId(), folder, ItemKind.Login, "Документы", "d") { Attachments = [Of("договор.pdf", 10), Of("Договор большой.pdf", 1_200_000), Of("фото.png", 10)] }; vault.SaveItem(scans); vault.SaveItem(scans with { Attachments = [] });
        Check(Find("договор") is [{ Field: 'a', Line: "договор.pdf, Договор большой.pdf" }] && Find(new TextQuery("dogovor", true)).Count == 1 && Find("документы").Single().Field == 't', "The names of attachments: " + string.Join(" / ", Find("договор").Select(hit => hit.Field + hit.Line))); vault.DeleteItem(scans.Id);
        // In parts and cancelled; an older search goes on after a save, a new one sees the new versions.
        var slow = vault.SearchFormer().Find("метка"); int parts = 0; while (!slow.Continue(TimeSpan.Zero)) if (++parts > 10) break; Check(parts > 10 && slow.Found.Count == 0, "Without time nothing is done"); using (var stop = new CancellationTokenSource()) { stop.Cancel(); try { slow.Continue(null, stop.Token); throw new Exception("Not cancelled"); } catch (OperationCanceledException) { } }
        var before = vault.SearchFormer(); vault.SaveItem(still with { Login = "другой" }); var run2 = before.Find("sample"); run2.Continue(); Check(run2.Found.Count == 1 && Find("sample").Count == 2, "A search after a save"); vault.DeleteItem(mail.Id); Check(Find("sample") is [{ } left] && left.Id == still.Id, "A deleted entry is found");
    });
    Test("copy on another disk: one verified file with the name of the vault, never over a file of somebody else", () =>
    {
        string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        string Names(string folder) => string.Join(' ', Directory.GetFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
        AtomicVaultFile Writer(Action<string>? stage = null) => new(stage, busyWait: TimeSpan.FromMilliseconds(200));
        foreach (bool inName in new[] { false, true })
        {
            string home = Path.Combine(root, "copy-home-" + inName), disk = Path.Combine(root, "copy-disk-" + inName); Directory.CreateDirectory(home); Directory.CreateDirectory(disk);
            string file = Path.Combine(home, inName ? "demo_v1.kdbx" : "demo.kdbx"); var copies = VaultCopyList.Empty; var save = new SaveOptions { VersionInName = inName };
            using var vault = TestVault.Create(file, password); var item = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo", Password: "p0");
            VaultCopy Save(string value, Action<string>? stage = null, bool copy = true)
            {
                string from = vault.FilePath; int version = vault.Version; vault.SaveChanges(new() { Items = [item with { Password = value }] }, save);
                copies = VaultCopying.AfterSave(copies, from, vault.FilePath, version, disk, moved: true); var known = copies.Find(vault.FilePath, disk)!; Check(known.Owed && VaultCopying.IsOwed(known, vault.Image), "The copy is not owed after a save");
                if (copy) copies = copies.With(known = VaultCopying.Write(known, vault.Image, writer: Writer(stage))); return known;
            }
            bool Same(VaultCopy copy) => File.ReadAllBytes(Path.Combine(disk, copy.Name)).SequenceEqual(File.ReadAllBytes(vault.FilePath)) && !copy.Owed && copy.Version == vault.Version && copy.Hash == vault.Image.Hash;
            string N(int version) => inName ? $"demo_v{version}.kdbx" : "demo.kdbx";
            Check(Same(Save("p1")) && Names(disk) == N(2), "The first copy: " + Names(disk)); Check(Same(Save("p2")) && Names(disk) == N(3), "The second copy is not the only one: " + Names(disk));
            using (var opened = VaultSession.Open(Path.Combine(disk, N(3)), password)) Check(opened.GetItem(item.Id).Password == "p2", "The copy does not open");
            // Until the new copy is checked the former one is whole, and the new one never has its name half-written.
            byte[] former = File.ReadAllBytes(Path.Combine(disk, N(3)));
            foreach (string stop in new[] { "copy-write", "copy-piece", "copy-verify", "copy-replace" })
            {
                try { Save("p-" + stop, stage => { if (stage == stop) throw new IOException("SIMULATED"); }); throw new Exception("No failure at " + stop); } catch (SaveException) { }
                Check(Names(disk) == N(3) && File.ReadAllBytes(Path.Combine(disk, N(3))).SequenceEqual(former) && copies.Find(vault.FilePath, disk) is { Owed: true, Version: 3 }, "A failure at " + stop + " spoiled the former copy: " + Names(disk));
            }
            // Bytes that did not reach the disk as they were.
            try { Save("p-broken", stage => { if (stage == "copy-verify") { string temp = Directory.GetFiles(disk, "*.tmp").Single(); byte[] bytes = File.ReadAllBytes(temp); bytes[^5] ^= 1; File.WriteAllBytes(temp, bytes); } }); throw new Exception("A broken copy was accepted"); } catch (SaveException ex) { Check(ex.Reason == SaveFailure.NotVerified, "Reason " + ex.Reason); }
            Check(Names(disk) == N(3), "A broken copy stayed: " + Names(disk));
            // Cancelled on a slow disk: nothing half-written stays.
            using (var cancel = new CancellationTokenSource())
            {
                Save("p-slow", copy: false);
                try { VaultCopying.Write(copies.Find(vault.FilePath, disk)!, vault.Image, cancel.Token, Writer(stage => { if (stage == "copy-piece") cancel.Cancel(); })); throw new Exception("Not cancelled"); } catch (OperationCanceledException) { }
                Check(Names(disk) == N(3), "After cancelling: " + Names(disk));
            }
            // A power cut leaves temporary files; the next copy clears them. The former copy may be under its temporary name.
            File.WriteAllText(Path.Combine(disk, "demo.epv-copy.tmp"), "обрывок"); File.Move(Path.Combine(disk, N(3)), Path.Combine(disk, "demo.epv-copy.old.tmp"));
            Check(Same(Save("p5")) && Names(disk) == N(vault.Version), "After a power cut: " + Names(disk));
            // The user has changed the copy, or put another file there: it stays, the copy gets a free name.
            string kept = Path.Combine(disk, N(vault.Version)); File.AppendAllText(kept, "правка"); int changedAt = vault.Version;
            var next = Save("p6"); Check(Same(next) && File.ReadAllText(kept).EndsWith("правка") && Names(disk) == (inName ? $"{N(changedAt)} {N(vault.Version)}" : "demo (2).kdbx demo.kdbx"), "A changed copy: " + Names(disk));
            next = Save("p7"); Check(Same(next) && Directory.GetFiles(disk).Length == 2 && File.ReadAllText(kept).EndsWith("правка"), "The next copy made one more file: " + Names(disk)); File.Delete(kept);
            next = Save("p8"); Check(Same(next) && Names(disk) == N(vault.Version), "The name is free again: " + Names(disk));
            if (inName) { string taken = Path.Combine(disk, N(vault.Version + 1)); File.WriteAllText(taken, "чужой файл"); next = Save("p9"); Check(Same(next) && next.Name == $"demo_v{vault.Version} (2).kdbx" && File.ReadAllText(taken) == "чужой файл" && Directory.GetFiles(disk).Length == 2, "A taken name: " + Names(disk)); File.Delete(taken); next = Save("p10"); }
            // Changed at the last moment, between the check and the replacement.
            string current = Path.Combine(disk, next.Name); if (!inName) { next = Save("p10", stage => { if (stage == "copy-replace" && !File.ReadAllText(current).EndsWith("!")) File.AppendAllText(current, "!"); }); Check(Same(next) && File.ReadAllText(current).EndsWith("!") && next.Name != "demo.kdbx", "A file changed at the last moment: " + Names(disk)); File.Delete(current); next = Save("p11"); }
            // The same copy is not written twice. Without the record a file is not ours, even with the same contents: the user may have put it there.
            Check(VaultCopying.Write(next with { Owed = true }, vault.Image, writer: Writer(stage => throw new Exception("The same copy was written again"))).Name == next.Name, "The same copy was not recognized");
            var again = VaultCopying.Write(new(vault.FilePath, disk, Owed: true), vault.Image, writer: Writer()); Check(again.Name != next.Name && Directory.GetFiles(disk).Length == 2, "A file without a record was taken for our copy"); File.Delete(Path.Combine(disk, again.Name));
            // The folder of the vault itself: neither the vault nor its previous copies are ever taken for the copy.
            string own = Path.Combine(home, "own"); Directory.CreateDirectory(own); using (var near = TestVault.Create(Path.Combine(own, inName ? "demo_v1.kdbx" : "demo.kdbx"), password))
            {
                var records = VaultCopyList.Empty; var thing = item with { FolderId = near.Folders[1].Id };
                for (int n = 1; n <= 5; n++)
                {
                    string from = near.FilePath; int version = near.Version; near.SaveChanges(new() { Items = [thing with { Password = "n" + n }] }, save with { PastFiles = 3 }); records = VaultCopying.AfterSave(records, from, near.FilePath, version, own, moved: true); records = records.With(VaultCopying.Write(records.Find(near.FilePath, own)!, near.Image, writer: Writer()));
                    Check(File.Exists(near.FilePath) && near.IsFileUnchanged() == true && Directory.GetFiles(own).Length == Math.Min(n, 3) + 2, "The copy in the folder of the vault, save " + n + ": " + Names(own));
                }
            }
            // A former copy that is held stays and is deleted the next time.
            if (inName)
            {
                string held = Path.Combine(disk, next.Name); using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read)) { next = Save("p12"); Check(Same(next) && next.Left.Length > 0 && File.Exists(held), "A held former copy"); }
                next = Save("p13"); Check(Same(next) && next.Left.Length == 0 && Names(disk) == N(vault.Version), "The held one was not deleted later: " + Names(disk));
            }
            else using (new FileStream(Path.Combine(disk, next.Name), FileMode.Open, FileAccess.Read, FileShare.Read)) { try { Save("p12"); throw new Exception("No failure"); } catch (SaveException ex) { Check(ex.Reason == SaveFailure.Busy && VaultCopying.ProblemOf(ex, disk) == CopyProblem.Busy, "A held copy: " + ex.Reason); } }
            if (!inName) Save("p13");

            // Another vault with the same name in another folder.
            string home2 = Path.Combine(home, "second"); Directory.CreateDirectory(home2); byte[] mine = File.ReadAllBytes(Path.Combine(disk, N(vault.Version)));
            using (var other = TestVault.Create(Path.Combine(home2, N(vault.Version)), password)) { var made = VaultCopying.Write(copies.Find(other.FilePath, disk) ?? new(other.FilePath, disk, Owed: true), other.Image, writer: Writer()); Check(made.Name == Path.GetFileNameWithoutExtension(N(vault.Version)) + " (2).kdbx" && File.ReadAllBytes(Path.Combine(disk, N(vault.Version))).SequenceEqual(mine), "The copy of another vault was replaced"); }

            // The folder is gone, then the disk.
            foreach (var (folder, problem) in new[] { (Path.Combine(disk, "нет"), CopyProblem.FolderMissing), (@"\\.\epv-no-such-disk\copies", CopyProblem.DriveMissing) })
                try { VaultCopying.Write(new(vault.FilePath, folder, Owed: true), vault.Image, writer: Writer()); throw new Exception("Written into " + folder); } catch (SaveException ex) { Check(VaultCopying.ProblemOf(ex, folder) == problem && !Directory.Exists(folder), "The problem of " + folder + ": " + VaultCopying.ProblemOf(ex, folder)); }
            var full = new IOException("SIMULATED", unchecked((int)0x80070070)); try { Save("p14", stage => { if (stage == "copy-piece") throw full; }); throw new Exception("No failure"); } catch (SaveException ex) { Check(VaultCopying.ProblemOf(ex, disk) == CopyProblem.DiskFull, "A full disk"); }
            var denied = new UnauthorizedAccessException("SIMULATED"); try { Save("p15", stage => { if (stage == "copy-write") throw denied; }); throw new Exception("No failure"); } catch (SaveException ex) { Check(VaultCopying.ProblemOf(ex, disk) == CopyProblem.AccessDenied, "No access"); }
            Check(Directory.GetFiles(disk, "*.tmp").Length == 0 && Directory.GetFiles(disk, "*.lock").Length == 0, "Temporary files: " + Names(disk));
        }
    });
    Test("copy on another disk: an old version never replaces a newer copy, the records are kept and read with care", () =>
    {
        string V(string name) => @"C:\Demo\" + name; const string disk = @"E:\Копии"; string hash = new('A', 64);
        var list = VaultCopyList.Empty.With(new(V("demo.kdbx"), disk, "demo.kdbx", 14, new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc), hash));
        // The former copy 8 was opened and becomes the main file: copy 14 has edits that the vault does not have.
        var after = VaultCopying.AfterSave(list, V("demo_v8.kdbx"), V("demo.kdbx"), 8, disk, moved: true).Find(V("demo.kdbx"), disk)!; Check(after is { Owed: true, Name: "", Hash: "" }, "A newer copy would be replaced");
        after = VaultCopying.AfterSave(list, V("demo.kdbx"), V("demo.kdbx"), 14, disk, moved: true).Find(V("demo.kdbx"), disk)!; Check(after is { Owed: true, Name: "demo.kdbx", Version: 14 }, "The usual save");
        after = VaultCopying.AfterSave(list, V("demo.kdbx"), V("demo_v15.kdbx"), 14, disk, moved: true)[0]; Check(after is { Owed: true, Name: "demo.kdbx" } && after.Vault == V("demo_v15.kdbx"), "The record does not follow the vault");
        var kept = VaultCopying.AfterSave(list, V("demo.kdbx"), @"D:\Other\demo.kdbx", 14, disk, moved: false); Check(kept.Count == 2 && kept.Find(V("demo.kdbx"), disk) is { Owed: false }, "A save into another folder changed the record of the vault that stays");
        Check(VaultCopying.AfterSave(list, V("demo.kdbx"), V("demo.kdbx"), 14, null, moved: true).Equals(list) && VaultCopying.AfterSave(list, V("demo.kdbx"), V("demo.kdbx"), 14, @"F:\Другая", moved: true).Find(V("demo.kdbx"), disk) == list[0], "The copy that is off or in the former folder");

        string file = Path.Combine(root, "copy-owed.kdbx"); using (var vault = TestVault.Create(file, password))
        {
            var image = vault.Image; Check(!VaultCopying.IsOwed(null, image) && !VaultCopying.IsOwed(new(file, disk), image) && VaultCopying.IsOwed(new(file, disk, Owed: true), image) && !VaultCopying.IsOwed(new(file, disk, "demo.kdbx", 5, default, hash, Owed: true), image), "An older file at the place of the vault would replace a newer copy when it is opened");
        }
        string settings = Path.Combine(root, "copy-settings.json"); var layout = new WindowLayout { KeepCopy = true, CopyFolder = disk, Copies = list.With(new(V("b.kdbx"), disk, Owed: true)), Language = "es" };
        Check(WindowLayoutStore.Save(settings, layout) && WindowLayoutStore.Load(settings) == layout && layout.Normalize(new(0, 0, 1920, 1080)) is { KeepCopy: true, Copies.Count: 2 }, "The records did not survive a roundtrip");
        Check(new WindowLayout() is { KeepCopy: false, CopyFolder: null, KeepHistory: true, HistoryVersions: 10, HistoryAttachmentMegabytes: 1, SearchBothAlphabets: false, SearchOtherLayout: false, SaveView: SaveView.Button, VersionInFileName: true, KeepPastFiles: true, PastFiles: 3, Compact: false }, "The defaults");
        File.WriteAllText(settings, """{"KeepCopy":true,"PastFiles":5,"Copies":[{"Vault":"C:\\a.kdbx","Folder":"E:\\x","Name":"..\\b.kdbx","Hash":"zz","Version":-4},{"Vault":7},5,null]}""");
        Check(WindowLayoutStore.Load(settings) is { PastFiles: 5, Copies.Count: 0 } read && read.Normalize(new(0, 0, 1920, 1080)) is { KeepCopy: false }, "Damaged records spoiled the other settings, or a copy without a folder is on");
        Check(VaultCopyList.CleanFolder("E:\\Копии\\") == disk && VaultCopyList.CleanFolder("E:\\") == "E:\\" && VaultCopyList.CleanFolder("Копии") is null && VaultCopying.SameDrive("c:\\a\\b.kdbx", "C:\\x") && !VaultCopying.SameDrive("C:\\a", "E:\\a") && VaultCopying.IsNetwork("\\\\nas.example.net\\copies"), "Folders and disks");
    });
    Test("changes of a text: only changed lines with their numbers; long texts are compared quickly", () =>
    {
        string Show(string a, string b) => string.Join(" ~ ", TextDiff.Compare(a, b).Select(place => string.Join(",", place.Was.Select(l => $"-{l.Number}{l.Text}").Concat(place.Now.Select(l => $"+{l.Number}{l.Text}")))));
        Check(Show("а\nб\nв\nг", "а\nБ\nв\nг\nд") == "-2б,+2Б ~ +5д", "Changed and added lines: " + Show("а\nб\nв\nг", "а\nБ\nв\nг\nд"));
        Check(Show("а\r\nб", "а\nб") == "" && Show("", "") == "" && Show("", "а") == "+1а" && Show("а\nб\nа", "а") == "-2б,-3а" && Show("а\nб", "б\nа").Length > 0, "Line breaks, an empty text or a removed line are compared wrongly");
        Check(TextDiff.Inside("Пароль: Guest-41", "Пароль: Guest-58") == (14, 2, 2) && TextDiff.Inside("кот", "дом") == (0, 3, 3) && TextDiff.Inside("🔐 ключ раз", "🔑 ключ раз") is (0, 11, 11) or (0, 2, 2), "The changed part of a line is wrong");
        // Whatever the two texts are, the places must turn the first into the second.
        var random = new Random(7);
        for (int round = 0; round < 300; round++)
        {
            string Text(int count) => string.Join('\n', Enumerable.Range(0, count).Select(_ => ((char)('a' + random.Next(5))).ToString()));
            string a = Text(random.Next(1, 14)), b = Text(random.Next(1, 14));
            var lines = a.Split('\n').ToList(); int shift = 0;
            foreach (var place in TextDiff.Compare(a, b))
            {
                int at = place.Was.Count > 0 ? place.Was[0].Number - 1 + shift : place.Now[0].Number - 1;
                Check(lines.Skip(at).Take(place.Was.Count).SequenceEqual(place.Was.Select(line => line.Text)), "The old lines do not match");
                lines.RemoveRange(at, place.Was.Count); lines.InsertRange(at, place.Now.Select(line => line.Text)); shift += place.Now.Count - place.Was.Count;
            }
            Check(string.Join('\n', lines) == b, "The places do not give the new text");
        }
        var effort = new Effort();
        var many = Enumerable.Range(0, 60_000).Select(n => $"строка {n} вымышленного текста").ToArray();
        string large = string.Join('\n', many); many[10] = "другая"; many[30_000] = "другая"; many[59_990] = "другая";
        Check(TextDiff.Compare(large, string.Join('\n', many)).Count == 3, "Changes of a long text were not found");
        Check(TextDiff.Compare(string.Concat(Enumerable.Repeat("да\n", 30_000)), string.Concat(Enumerable.Repeat("нет\nда\n", 30_000))).Count > 0, "A text of repeated lines was not compared");
        Check(effort.Under(3000), $"Comparing long texts takes {effort}");
    });
    Test("expiry dates: days left, tones, typed dates, end of the local day in every time zone", () =>
    {
        var today = new DateOnly(2026, 12, 27);
        foreach (var (days, tone) in new[] { (15, ExpiryTone.Calm), (14, ExpiryTone.Soon), (1, ExpiryTone.Soon), (0, ExpiryTone.Soon), (-1, ExpiryTone.Over), (-400, ExpiryTone.Over) })
            Check(Expiry.DaysLeft(today.AddDays(days), today) == days && Expiry.ToneOf(days) == tone, $"Wrong tone for {days} days");
        Check(Expiry.TryParse(" 1.2.2027 ", out var typed) && typed == new DateOnly(2027, 2, 1) && Expiry.TryParse("29.02.2028", out _), "A typed date was not read");
        foreach (string bad in new[] { "", "45.13.2027", "29.02.2027", "2027-01-10", "10/01/2027", "10.01.27", "10.01.1999" }) Check(!Expiry.TryParse(bad, out _), "Accepted as a date: " + bad);
        var date = new DateOnly(2027, 1, 10);
        foreach (int hours in Enumerable.Range(-12, 27))
        {
            var zone = TimeZoneInfo.CreateCustomTimeZone("Synthetic" + hours, TimeSpan.FromHours(hours), "", "");
            var utc = Expiry.ToUtc(date, zone);
            Check(utc.Kind == DateTimeKind.Utc && Expiry.FromUtc(utc, zone) == date && Expiry.FromUtc(utc.AddSeconds(1), zone) == date.AddDays(1), $"The day does not end at midnight in UTC{hours:+0;-0}");
        }
        // A zone whose clocks jump over midnight: the last hour of the day does not exist.
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new(2027, 1, 1), new(2027, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 23, 0, 0), 1, 10), TimeZoneInfo.TransitionTime.CreateFixedDateRule(new(1, 1, 1, 23, 0, 0), 6, 10));
        var jump = TimeZoneInfo.CreateCustomTimeZone("Synthetic jump", TimeSpan.FromHours(3), "", "", "", [rule]);
        Check(Expiry.FromUtc(Expiry.ToUtc(date, jump), jump) is var near && Math.Abs(near.DayNumber - date.DayNumber) <= 1, "A skipped hour stopped the conversion");
    });
    Test("expiry dates of an entry: standard KDBX fields, none by default, other programs' times and time zones", () =>
    {
        string expiryPath = Path.Combine(root, "expiry.kdbx");
        var date = new DateOnly(2027, 1, 10);
        string id = NewId(), plainId = NewId();
        using (var vault = TestVault.Create(expiryPath, password))
        {
            var plain = new VaultItem(plainId, vault.Folders[1].Id, ItemKind.Login, "Без срока");
            vault.SaveItems([plain, new VaultItem(id, vault.Folders[1].Id, ItemKind.Login, "Со сроком") { Expires = date }]);
            Check(vault.GetItem(plainId).Expires is null && vault.GetItem(plainId) == plain, "An entry got a date nobody chose");
            Check(plain != plain with { Expires = date } && new VaultItem(NewId(), "f", ItemKind.Login, "") { Expires = date }.HasContent, "A date is not a part of the content");
        }
        using (var db = new RawVault(expiryPath, password))
        {
            Check(!db.Entry(plainId).Expires && db.Entry(id).Expires && Expiry.FromUtc(db.Entry(id).ExpiryTime, TimeZoneInfo.Local) == date, "The date is not in the standard fields");
            // The moment as if it had been written far to the west: here it falls on the next day, the note keeps the chosen one.
            var utc = Expiry.ToUtc(date, TimeZoneInfo.Utc).AddHours(12);
            db.Entry(id).ExpiryTime = utc;
            db.Entry(id).CustomData.Set("easy-pass-vault:expires-on", "2027-01-10 " + utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
            db.Save();
        }
        var inside = Expiry.ToUtc(new DateOnly(2027, 3, 5), TimeZoneInfo.Local).AddHours(-9).AddMinutes(-17);
        using (var vault = VaultSession.Open(expiryPath, password)) Check(vault.GetItem(id).Expires == date, "Another time zone moved the date");
        using (var db = new RawVault(expiryPath, password)) { db.Entry(id).ExpiryTime = inside; db.Save(); }
        using (var vault = VaultSession.Open(expiryPath, password))
        {
            var item = vault.GetItem(id);
            Check(item.Expires == new DateOnly(2027, 3, 5), "A time inside the day, set by another program, gives another date");
            vault.SaveItem(item with { Text = "правка" });
        }
        using (var db = new RawVault(expiryPath, password)) Check(db.Entry(id).ExpiryTime == inside, "Editing the note changed the time set by another program");
        using (var vault = VaultSession.Open(expiryPath, password))
        {
            string exportPath = Path.Combine(root, "expiry.txt"); vault.ExportText(exportPath);
            Check(File.ReadAllText(exportPath).Contains("\"Expires\": \"2027-03-05\""), "The date is missing in the export");
            vault.SaveItem(vault.GetItem(id) with { Expires = null });
            Check(vault.GetItem(id).Expires is null, "The date was not removed");
        }
        using (var db = new RawVault(expiryPath, password)) Check(!db.Entry(id).Expires && db.Entry(id).CustomData.Get("easy-pass-vault:expires-on") is null, "A removed date left something in the file");
    });
    Test("expiry marks in a text: only '[до dd.MM.yyyy]' at the end of a line; setting, replacing, removing", () =>
    {
        var date = new DateOnly(2027, 1, 10);
        string stamp = ExpiryMarks.Stamp(date);
        Check(stamp == "[до\u00A010.01.2027]", "The mark is written differently");
        Check(ExpiryMarks.Parse("Ключ demo [до 10.01.2027]\r\nдалее") is [{ LineStart: 0, BodyEnd: 9, Start: 10, End: 25 } mark] && mark.Date == date, "A mark with an ordinary space was not read");
        Check(ExpiryMarks.Parse("a " + stamp + "\nб\r\n# в " + stamp + "  \n" + stamp).Select(m => m.LineStart).SequenceEqual([0, 21, 43]), "Marks of several lines were not found");
        foreach (string plain in new[] { "x [до 45.13.2027]", "x [до 29.02.2027]", "x [до 1.1.2027]", "x [до 10.01.2027] y", "x [До 10.01.2027]", "x [until 10.01.2027]", "x [до 10.01.2027", "x (до 10.01.2027)", "[до", "x [до  0.01.2027]", "x [до 10.01.1027]" })
            Check(ExpiryMarks.Parse(plain).Count == 0, "Ordinary text was taken for a mark: " + plain);

        string text = "Один\r\n\r\n---\r\nДва  \r\nТри";
        Check(ExpiryMarks.Lines(text, 0, text.Length).SequenceEqual([0, 13, 20]) && ExpiryMarks.Lines(text, 0, 6).SequenceEqual([0]) && ExpiryMarks.Lines(text, 6, 0).Count == 0 && ExpiryMarks.Lines(text, 14, 0).SequenceEqual([13]), "Wrong lines for a selection");
        string dated = TextMarkup.Apply(text, ExpiryMarks.Set(text, [0, 13, 20], date)!.Value);
        Check(dated == $"Один {stamp}\r\n\r\n---\r\nДва {stamp}\r\nТри {stamp}", "The date was not added to every line");
        Check(ExpiryMarks.Set(dated, [0], date) is null && ExpiryMarks.Set(text, [0, 13], null) is null && ExpiryMarks.Set(text, [], date) is null, "Nothing to change, yet there is an edit");
        string changed = TextMarkup.Apply(dated, ExpiryMarks.Set(dated, [0], date.AddDays(1))!.Value);
        Check(changed == dated.Replace($"Один {stamp}", $"Один {ExpiryMarks.Stamp(date.AddDays(1))}"), "The date was not replaced");
        Check(TextMarkup.Apply(dated, ExpiryMarks.Set(dated, ExpiryMarks.Lines(dated, 0, dated.Length), null)!.Value) == text.Replace("Два  ", "Два"), "The dates were not removed");

        var item = new VaultItem("i", "f", ItemKind.Text, "Сеть.txt", Text: $"a {ExpiryMarks.Stamp(date.AddDays(9))}\nb {stamp}");
        Check(Expiry.Nearest(item) == date && Expiry.Nearest(item with { Expires = date.AddDays(-1) }) == date.AddDays(-1) && Expiry.Nearest(item with { Text = "" }) is null, "The nearest date is wrong");
        Check(Expiry.Nearest(item with { Title = "data.json" }) is null && !ExpiryMarks.IsAllowed(item with { Title = "Data.JSON " }), "Marks work in a JSON file");
        var effort = new Effort();
        string large = string.Concat(Enumerable.Range(0, 100_000).Select(i => i % 50 == 0 ? $"строка {i} {stamp}\r\n" : $"строка {i} [до обеда]\r\n"));
        Check(ExpiryMarks.Parse(large).Count == 2000 && effort.Under(1000), $"A text of {large.Length / 1000} thousand characters takes {effort}");
    });
    Test("expiry marks and keys: the mark stays at the end of its line, whole marks are erased, lines are joined", () =>
    {
        string stamp = ExpiryMarks.Stamp(new DateOnly(2027, 1, 10)), other = ExpiryMarks.Stamp(new DateOnly(2027, 5, 5));
        string text = $"Ключ {stamp}\r\nДалее {other}\r\nКонец";
        int body = 4, end = 5 + stamp.Length, second = end + 2;
        Check(ExpiryMarks.TypingPosition(text, end) == body && ExpiryMarks.TypingPosition(text, 2) == 2 && ExpiryMarks.TypingPosition(text, text.Length) == text.Length && ExpiryMarks.TypingPosition(text, end - 3) == end - 3, "Typed text goes to a wrong place");
        Check(ExpiryMarks.EnterPosition(text, body) == end && ExpiryMarks.EnterPosition(text, 2) == 2 && ExpiryMarks.EnterPosition(text, end) == end, "Enter carries the date to the next line");
        Check(TextMarkup.Apply(text, ExpiryMarks.Erase(text, end, backspace: true)!.Value).StartsWith("Ключ\r\nДалее") && TextMarkup.Apply(text, ExpiryMarks.Erase(text, body, backspace: false)!.Value).StartsWith("Ключ\r\nДалее"), "The whole mark was not erased");
        Check(ExpiryMarks.Erase(text, 2, true) is null && ExpiryMarks.Erase(text, 2, false) is null && ExpiryMarks.Erase(text, text.Length, false) is null && ExpiryMarks.Erase("a\r\nb", 3, true) is null, "Keys far from a mark work unusually");
        Check(TextMarkup.Apply(text, ExpiryMarks.Erase(text, second, true)!.Value) == $"КлючДалее {stamp}\r\nКонец", "Joining with Backspace lost or misplaced the mark");
        int thirdLine = text.LastIndexOf('К');
        Check(TextMarkup.Apply(text, ExpiryMarks.Erase(text, thirdLine, true)!.Value) == $"Ключ {stamp}\r\nДалееКонец {other}", "Joining the last line misplaced the mark");
    });
    // Known answers from the documents themselves; the keys are the published test strings.
    Test("one-time codes: every example of RFC 4226 and RFC 6238 (SHA-1, SHA-256, SHA-512)", () =>
    {
        byte[] Ascii(int length) => Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("1234567890", 7))[..length]);
        string[] counters = ["755224", "287082", "359152", "969429", "338314", "254676", "287922", "162583", "399871", "520489"];
        for (int i = 0; i < counters.Length; i++)
            Check(OtpGenerator.Generate(Ascii(20), i, 6, OtpAlgorithm.Sha1) == counters[i], $"RFC 4226 counter {i} differs");
        (long Time, string Sha1, string Sha256, string Sha512)[] times =
        [
            (59, "94287082", "46119246", "90693936"), (1111111109, "07081804", "68084774", "25091201"),
            (1111111111, "14050471", "67062674", "99943326"), (1234567890, "89005924", "91819424", "93441116"),
            (2000000000, "69279037", "90698825", "38618901"), (20000000000, "65353130", "77737706", "47863826")
        ];
        foreach (var (time, sha1, sha256, sha512) in times)
            foreach (var (algorithm, length, expected) in new[] { (OtpAlgorithm.Sha1, 20, sha1), (OtpAlgorithm.Sha256, 32, sha256), (OtpAlgorithm.Sha512, 64, sha512) })
            {
                Check(OtpGenerator.Generate(Ascii(length), time / 30, 8, algorithm) == expected, $"RFC 6238 {algorithm} at {time} differs");
                // The same through a typed Base32 key, as the program does it.
                var code = new OtpCode(NewId(), "RFC 6238", "", OtpKey.Parse(Base32(Ascii(length))), 8, 30, algorithm);
                Check(code.Generate(code.StepAt(DateTimeOffset.FromUnixTimeSeconds(time))) == expected, $"The Base32 key gives another code: {algorithm} at {time}");
            }
        Check(OtpCode.Group("123456") == "123 456" && OtpCode.Group("1234567") == "123 4567" && OtpCode.Group("12345678") == "1234 5678", "Digits are grouped wrongly");
    });
    Test("one-time codes: typed keys and otpauth links, clear refusals without the key in them", () =>
    {
        void Refuse(string input, string expected)
        {
            try { OtpInput.Parse(input); }
            catch (VaultException ex)
            {
                Check(ex.Message.Contains(expected), $"Another refusal than \"{expected}\": {ex.Message}");
                Check(!ex.Message.Contains("GEZDGNB", StringComparison.OrdinalIgnoreCase), "The refusal repeats the key");
                return;
            }
            throw new Exception("Accepted, though expected: " + expected);
        }
        Check(OtpInput.Parse(" gezd-gnbv gy3t\u00A0qojq\t====\n") is { Digits: 6, Period: 30, Algorithm: OtpAlgorithm.Sha1, Title: "" } plain &&
            plain.Key.ReadText() == "GEZD GNBV GY3T QOJQ", "Spaces, hyphens, letter case or padding matter");
        Refuse(" - ", "Вставьте ключ");
        Refuse("GEZDGNBVGY3TQOJ1", "лишние знаки");
        Refuse("ПРИВЕТПРИВЕТПРИВЕТ", "лишние знаки");
        Refuse("GEZDGNBVGY3T", "слишком короткий");
        Refuse("GEZDGNBVGY3TQOJQG", "не целиком");

        var full = OtpInput.Parse("otpauth://totp/Old%20name:demo%2Btag%40example.com?secret=GEZDGNBVGY3TQOJQ&issuer=%D0%91%D0%B0%D0%BD%D0%BA+Demo&algorithm=SHA256&digits=8&period=60");
        Check(full is { Title: "Банк Demo", Login: "demo+tag@example.com", Digits: 8, Period: 60, Algorithm: OtpAlgorithm.Sha256 } &&
            full.Key.ReadText() == "GEZD GNBV GY3T QOJQ", "A full link was read wrongly");
        Check(OtpInput.Parse("OTPAUTH://TOTP/Example%3A%20demo+tag@example.com?secret=gezdgnbvgy3tqojq") is
            { Title: "Example", Login: "demo+tag@example.com", Digits: 6, Period: 30, Algorithm: OtpAlgorithm.Sha1 }, "A short link was read wrongly");
        Check(OtpInput.Parse("otpauth://totp/demo@example.com?secret=GEZDGNBVGY3TQOJQ") is { Title: "", Login: "demo@example.com" }, "A link without a site was read wrongly");
        Refuse("otpauth://hotp/Example:demo?secret=GEZDGNBVGY3TQOJQ&counter=1", "по счётчику (HOTP)");
        Refuse("otpauth-migration://offline?data=GEZDGNBVGY3TQOJQ", "переноса из Google Authenticator");
        Refuse("otpauth://steam/Example:demo?secret=GEZDGNBVGY3TQOJQ", "не распознана");
        Refuse("otpauth://totp/Example:demo?issuer=Example", "нет ключа");
        Refuse("otpauth://totp/Example:demo?secret=GEZDGNBV0", "лишние знаки");
        foreach (string bad in new[] { "digits=5", "digits=9", "digits=x", "period=0", "period=-30", "algorithm=MD5" })
            Refuse("otpauth://totp/Example:demo?secret=GEZDGNBVGY3TQOJQ&" + bad, "не поддерживается");
    });
    Test("QR codes: read from grey pixels, sorted into codes to add and reasons why there are none", () =>
    {
        const string link = "otpauth://totp/Example:demo@example.com?secret=GEZDGNBVGY3TQOJQ&issuer=Example";
        var budget = TimeSpan.FromSeconds(60);
        // A white picture with codes; every module is a square of the given number of pixels.
        byte[] Picture(int width, int height, params (string Text, int Module, int X, int Y)[] codes)
        {
            var grey = new byte[width * height];
            Array.Fill(grey, (byte)255);
            foreach (var (text, module, left, top) in codes)
            {
                var bits = new ZXing.QrCode.QRCodeWriter().encode(text, ZXing.BarcodeFormat.QR_CODE, 0, 0);
                for (int y = 0; y < bits.Height * module && top + y < height; y++)
                    for (int x = 0; x < bits.Width * module && left + x < width; x++)
                        if (bits[x / module, y / module]) grey[(top + y) * width + left + x] = 0;
            }
            return grey;
        }
        Check(QrCodes.Read(Picture(800, 600, (link, 4, 300, 200)), 800, 600, budget).SequenceEqual([link]), "A code on a white page was not read once");
        Check(QrCodes.Read(Picture(800, 600, (link, 4, 300, 200)).Select(p => (byte)(255 - p)).ToArray(), 800, 600, budget).SequenceEqual([link]), "An inverted code was not read");
        string second = link.Replace("demo@", "other@");
        Check(QrCodes.Read(Picture(900, 500, (link, 4, 40, 60), (second, 4, 520, 120)), 900, 500, budget).Order().SequenceEqual(new[] { link, second }.Order()), "Two codes were not both read");
        Check(QrCodes.Read(Picture(400, 300, (link, 6, 250, 100)), 400, 300, budget).Count == 0, "A cut code gave something");
        Check(QrCodes.Read(Picture(400, 300), 400, 300, budget).Count == 0, "An empty picture gave something");
        foreach (var (w, h) in new[] { (0, 10), (10, 0), (10000, 10000) })
            try { QrCodes.Read(new byte[100], w, h, budget); throw new Exception("A wrong size was accepted"); } catch (ArgumentException) { }

        Check(QrCodes.Sort([link]) is { Problem: null, Codes: [{ Title: "Example", Login: "demo@example.com" }] }, "A link was not recognized");
        Check(QrCodes.Sort(["https://example.com/private?token=1", link, "otpauth://hotp/Example:demo?secret=GEZDGNBVGY3TQOJQ"]) is { Problem: null, Codes.Count: 1 }, "Other codes on the page got in the way");
        Check(QrCodes.Sort([]).Problem!.StartsWith("QR-код не найден. Увеличьте"), "Nothing found is not explained");
        Check(QrCodes.Sort(["https://example.com/private?token=1"]) is { Codes.Count: 0 } other && other.Problem!.StartsWith("Это QR-код не для входа") && !other.Problem.Contains("example"), "Another code is not explained, or its contents are shown");
        Check(QrCodes.Sort(["otpauth-migration://offline?data=abc"]).Problem!.Contains("переноса из Google Authenticator"), "A transfer code is not explained");
        Check(QrCodes.Sort(["otpauth://hotp/Example:demo?secret=GEZDGNBVGY3TQOJQ&counter=0"]).Problem!.Contains("HOTP"), "A counter code is not explained");
    });
    OtpImportTests.Run(Test, root, password);
    AutoCloseTests.Run(Test, root, password);
    JointTests.Run(Test, root, password);
    Test("one-time codes: saved in standard KeePass fields, reopened, renamed, deleted; never among entries", () =>
    {
        string codesPath = Path.Combine(root, "codes.kdbx");
        const string secret = "GEZDGNBVGY3TQOJQ";
        using var vault = TestVault.Create(codesPath, password);
        var entry = new VaultItem(NewId(), vault.Folders[1].Id, ItemKind.Login, "Банк Demo", "demo-user", "Fictional-secret-761!");
        var bank = new OtpCode(NewId(), "Банк Demo", "demo-user", OtpKey.Parse(secret));
        var cloud = new OtpCode(NewId(), "Облако Test", "", OtpKey.Parse(secret), 8, 60, OtpAlgorithm.Sha512);
        vault.SaveItems([entry], [new(bank.Id, bank), new(cloud.Id, cloud)]);
        byte[] bytes = File.ReadAllBytes(codesPath);
        foreach (string value in new[] { secret, bank.Title, "TimeOtp" })
            Check(!Encoding.UTF8.GetString(bytes).Contains(value) && !Encoding.Unicode.GetString(bytes).Contains(value), "Plaintext of a code leaked into the file");

        using (var reopened = VaultSession.Open(codesPath, password))
        {
            var codes = reopened.Codes.ToDictionary(code => code.Id);
            Check(codes.Count == 2 && codes[bank.Id] is { Title: "Банк Demo", Login: "demo-user", Digits: 6, Period: 30, Algorithm: OtpAlgorithm.Sha1 } &&
                codes[cloud.Id] is { Title: "Облако Test", Login: "", Digits: 8, Period: 60, Algorithm: OtpAlgorithm.Sha512 }, "The codes changed after reopening");
            Check(codes[bank.Id].Generate(1) == bank.Generate(1) && codes[cloud.Id].Generate(7) == cloud.Generate(7), "The reopened key gives other codes");
            Check(reopened.Items.Single().Id == entry.Id, "A code is listed among the entries");
            var culture = System.Globalization.CultureInfo.GetCultureInfo("ru");
            Check(VaultSearch.Find(reopened.Items, "Облако", culture).Count == 0 && VaultSearch.Find(reopened.Items, "", culture).Count == 1, "The search of the viewer finds a code");
        }
        using (var db = new RawVault(codesPath, password))
        {
            var raw = db.Entry(cloud.Id);
            Check(raw.ParentGroup == db.Root && raw.Strings.ReadSafe("TimeOtp-Secret-Base32") == secret && raw.Strings.ReadSafe("TimeOtp-Length") == "8" &&
                raw.Strings.ReadSafe("TimeOtp-Period") == "60" && raw.Strings.ReadSafe("TimeOtp-Algorithm") == "HMAC-SHA-512", "The fields are not those of KeePass 2");
            Check(raw.Strings.Get("TimeOtp-Secret-Base32").IsProtected, "The key is not a protected field");
        }

        string exportPath = Path.Combine(root, "export-codes.txt");
        vault.ExportText(exportPath);
        string exported = File.ReadAllText(exportPath);
        Check(exported.Contains("\"Otp\"") && exported.Contains("Облако Test") && !exported.Contains(secret), "Export misses the names of the codes or contains a key");

        var stored = vault.Codes.Single(code => code.Id == bank.Id);
        vault.SaveItems([], [new(bank.Id, stored with { Title = "Банк Sample", Login = "" }), new(cloud.Id, null)]);
        using (var reopened = VaultSession.Open(codesPath, password))
            Check(reopened.Codes.Single() is { Title: "Банк Sample", Login: "" } renamed && renamed.Generate(1) == bank.Generate(1) &&
                reopened.Items.Count == 1, "Renaming or deleting did not reach the file, or renaming changed the key");

        byte[] before = File.ReadAllBytes(codesPath);
        Reject(() => vault.SaveItems([], [new(NewId(), bank with { Title = " " })]), "A code without a title was written");
        Check(before.SequenceEqual(File.ReadAllBytes(codesPath)) && vault.Codes.Count == 1, "A refused code changed the vault");
        string version = SaveAsNew(vault, [], [new(bank.Id, null)]);
        using var withoutCode = VaultSession.Open(version, password);
        using var previous = VaultSession.Open(codesPath, password);
        Check(withoutCode.Codes.Count == 0 && previous.Codes.Count == 1, "A new version file did not take the edit, or the previous file changed");
    });
    Test("one-time codes: a code edited in an older version or another program loses nothing", () =>
    {
        string mixedPath = Path.Combine(root, "codes-mixed.kdbx");
        var code = new OtpCode(NewId(), "Форум Sample", "forum-demo", OtpKey.Parse("GEZDGNBVGY3TQOJQ"));
        using (var vault = TestVault.Create(mixedPath, password)) vault.SaveItems([], [new(code.Id, code)]);
        // Versions before 1.41 show a code as an entry; editing it there writes the usual fields of an entry.
        using (var db = new RawVault(mixedPath, password))
        {
            db.Set(code.Id, "easy-pass-vault:kind", "login"); db.Set(code.Id, "Password", "Fictional-secret-761!");
            db.Save();
        }
        using (var vault = VaultSession.Open(mixedPath, password))
        {
            Check(vault.Codes.Single().Generate(5) == code.Generate(5) && vault.Items.Single() is { Title: "Форум Sample", HasPassword: true },
                "An entry with both a code and a password is not shown in both places");
            vault.DeleteItem(code.Id);
            Check(vault.Items.Count == 0 && vault.Codes.Single().Generate(5) == code.Generate(5), "Deleting the entry took the code away");
        }
        using (var db = new RawVault(mixedPath, password)) { db.Set(code.Id, "Notes", "вымысел"); db.Save(); }
        using (var vault = VaultSession.Open(mixedPath, password))
        {
            vault.SaveItems([], [new(code.Id, null)]);
            Check(vault.Codes.Count == 0 && vault.Items.Single().Text == "вымысел", "Deleting the code took the note away");
        }

        // Settings that are not understood give no code, and renaming does not touch them.
        string strangePath = Path.Combine(root, "codes-strange.kdbx");
        using (var vault = TestVault.Create(strangePath, password)) vault.SaveItems([], [new(code.Id, code)]);
        using (var db = new RawVault(strangePath, password)) { db.Set(code.Id, "TimeOtp-Algorithm", "HMAC-MD5"); db.Save(); }
        using (var vault = VaultSession.Open(strangePath, password))
        {
            var unreadable = vault.Codes.Single();
            Check(unreadable.Key is null, "An unknown algorithm was replaced by another one");
            vault.SaveItems([], [new(code.Id, unreadable with { Title = "Новое имя" })]);
        }
        using (var db = new RawVault(strangePath, password))
            Check(db.Entry(code.Id).Strings.ReadSafe("TimeOtp-Algorithm") == "HMAC-MD5" &&
                db.Entry(code.Id).Strings.ReadSafe("TimeOtp-Secret-Base32") == "GEZDGNBVGY3TQOJQ" &&
                db.Entry(code.Id).Strings.ReadSafe("Title") == "Новое имя", "Renaming rewrote a key that could not be read");
    });
    Test("master password: what is said about it", MasterPasswordTests.Judged);
    Test("master password: times, the generator", MasterPasswordTests.TimesAndGenerator);
    Test("first opening: the steps and the marks", () => FirstOpeningTests.Steps(root));
    Test("new vault: the folder and the name", () => FirstOpeningTests.Folder(root));
    Test("themes: every colour has a name, a value in each theme, and no number elsewhere in the code", ThemeTests.Run);
    Test("what takes up the space in the file of a vault", () => VaultSizeTests.Run(root, password));
    if (parts.OnlyList) { parts.TellCount(); Directory.Delete(root, recursive: true); return; }
    Console.WriteLine($"{passed} integration checks passed. Synthetic encrypted test files: {root}");
}
catch (Exception ex)
{
    Console.Error.WriteLine("FAIL " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace);
    Environment.ExitCode = 1;
}

// "Save" with the version in file names: a new file, and the previous one is gone. Most checks go on with both files, so
// the previous one is put back as it was.
static string SaveAsNew(VaultSession vault, IReadOnlyList<VaultItem> items, IReadOnlyList<OtpChange>? codes = null)
{
    string previous = vault.FilePath;
    byte[] bytes = File.ReadAllBytes(previous);
    if (vault.SaveChanges(new() { Items = items, Codes = codes ?? [] }, versionInName: true) is { } left) throw new Exception("The previous file was not deleted: " + left);
    if (File.Exists(previous) || vault.FilePath == previous) throw new Exception("The previous file is still there");
    File.WriteAllBytes(previous, bytes);
    return vault.FilePath;
}

static string Base32(byte[] bytes)
{
    string bits = string.Concat(bytes.Select(b => Convert.ToString(b, 2).PadLeft(8, '0')));
    return string.Concat(bits.Chunk(5).Select(part => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"[Convert.ToInt32(new string(part).PadRight(5, '0'), 2)]));
}

/// <summary>The vault as another KeePass program sees it: plain entries and fields, without the code of the app.</summary>
internal sealed class RawVault : IDisposable
{
    private readonly string path;
    private readonly KeePassLib.PwDatabase db = new();

    public RawVault(string path, string password)
    {
        this.path = path;
        db.MasterKey = new KeePassLib.Keys.CompositeKey();
        db.MasterKey.AddUserKey(new KeePassLib.Keys.KcpPassword(password));
        using var stream = File.OpenRead(path);
        new KeePassLib.Serialization.KdbxFile(db).Load(stream, KeePassLib.Serialization.KdbxFormat.Default, null);
    }

    public KeePassLib.PwDatabase Database => db;
    public KeePassLib.PwGroup Root => db.RootGroup;
    public KeePassLib.Collections.StringDictionaryEx Data => db.CustomData;
    public KeePassLib.PwEntry Entry(string id) => db.RootGroup.GetEntries(true).Single(entry => entry.Uuid.ToHexString() == id);
    public void Set(string id, string field, string value) => Entry(id).Strings.Set(field, new KeePassLib.Security.ProtectedString(true, value));

    public void Save()
    {
        using var stream = File.Create(path);
        new KeePassLib.Serialization.KdbxFile(db).Save(stream, db.RootGroup, KeePassLib.Serialization.KdbxFormat.Default, null);
    }

    public void Dispose() => db.Close();
}
