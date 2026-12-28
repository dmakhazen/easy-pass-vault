using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using EasyPassVault.Core;
using EasyPassVault.Release;

/// <summary>
/// Updates of the program: signatures, the exchange with a server on this computer, the archive and the replacement of the EXE with a
/// failure at every step. Everything is invented; the real GitHub is never asked and no new program is really started.
/// </summary>
internal static class UpdateTests
{
    private static string root = "";
    private static int passed;
    private const string Old = "1.10.0", New = "1.12.0", Between = "1.11.0";
    private static readonly Version Installed = new(1, 10, 0, 0);

    private static void Check(bool condition, string message) { if (!condition) throw new Exception("Update: " + message); }
    private static void Fails(UpdateProblem expected, Action action, string what)
    {
        try { action(); }
        catch (UpdateException ex) { Check(ex.Problem == expected, $"{what}: {ex.Problem} instead of {expected}"); return; }
        throw new Exception($"Update: {what} was accepted");
    }
    private static readonly List<(string Name, Action Action)> tests = [];
    private static void Test(string name, Action action) => tests.Add((name, action));

    public static void Run(string folder)
    {
        root = Path.Combine(folder, "update"); Directory.CreateDirectory(root);
        var watch = Stopwatch.StartNew();
        Test("versions and tags", Versions);
        Test("only a public P-256 key is a key", Keys);
        Test("signature, foreign key, other version, rollback", Signatures);
        Test("list of changes", Notes);
        Test("addresses of GitHub only", Addresses);
        Test("check through the server", Checking);
        Test("download: broken, replaced, too long, cancelled", Downloading);
        Test("archive with foreign names", Archives);
        Test("whole update", WholeUpdate);
        foreach (string step in new[] { "prepare", "download", "check", "unpack", "check-program", "trial", "launch" }) Test("failure at every step before the restart: " + step, () => FailureBefore(step));
        foreach (string step in new[] { "lock", "keep-previous", "copy", "replace", "texts", "start" }) Test("failure at every step of the replacement: " + step, () => FailureOf(step));
        foreach (string step in new[] { "lock", "keep-previous", "copy", "replace", "texts", "start" }) Test("the program breaks off at every step: " + step, () => BreakOff(step));
        Test("the new program does not start", WontStart);
        Test("no access, no space, other window, busy file", Obstacles);
        Test("the replacement refuses foreign paths and older programs", Refusals);
        Test("key of the author and signed release", Releases);
        // They stay together: one part of scripts/Test.ps1 runs all of them.
        if (EasyPassVault.FileTests.Run.Parts.Names) { foreach (var test in tests) EasyPassVault.FileTests.Run.Parts.Take("update: " + test.Name); return; }
        if (!EasyPassVault.FileTests.Run.Parts.Take("update", size: tests.Count)) return;
        // Every check has folders and a server of its own. Most of the time they wait, so four run at once.
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        Parallel.ForEach(tests, new ParallelOptions { MaxDegreeOfParallelism = 4 }, test =>
        {
            try { var time = Stopwatch.StartNew(); test.Action(); Interlocked.Increment(ref passed); Console.WriteLine($"PASS update: {test.Name} ({time.Elapsed.TotalSeconds:0.0} s)"); }
            catch (Exception ex) { failures.Enqueue(ex); Console.WriteLine($"FAIL update: {test.Name}: {ex}"); }
        });
        if (failures.TryPeek(out var failure)) throw new Exception("Update tests failed.", failure);
        Console.WriteLine($"{passed} update checks passed in {watch.Elapsed.TotalSeconds:0.0} s.");
    }

    private static void Versions()
    {
        foreach (string bad in new[] { "", "1", "1.2", "1.2.3.4", "01.2.3", "1.2.3 ", "1.2.3\n", "v1.2.3", "1.2.-3", "1.2.3-beta", "1.2.100000", "１.2.3" }) Check(UpdateVersion.Parse(bad) is null, "a wrong version was read: " + bad);
        Check(UpdateVersion.ParseTag("v1.9.0") < UpdateVersion.ParseTag("v1.10.0") && UpdateVersion.ParseTag("1.9.0") is null && UpdateVersion.ParseTag("vv1.9.0") is null, "tags");
        Check(UpdateVersion.Of(new(1, 60, 0, 0)) == UpdateVersion.Parse("1.60.0") && UpdateVersion.Display(new(1, 5, 0)) == "1.05" && UpdateVersion.Tag(new(1, 5, 0)) == "v1.5.0", "the version of an assembly");
    }

    private static void Keys()
    {
        using var key = FakeRelease.NewKey();
        using (var read = UpdateKey.Read(FakeRelease.PublicOf(key) + "\n")) Check(UpdateKey.Fingerprint(read) == UpdateKey.Fingerprint(key) && UpdateKey.Fingerprint(key).Length == 39, "a good key was not read");
        using var large = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var rsa = RSA.Create(2048);
        foreach (string bad in new[] { "", "text", key.ExportPkcs8PrivateKeyPem(), key.ExportECPrivateKeyPem(), FakeRelease.PublicOf(large), rsa.ExportSubjectPublicKeyInfoPem(), FakeRelease.PublicOf(key) + "\n" + FakeRelease.PublicOf(key), FakeRelease.PublicOf(key).Replace("MFkw", "MFkx") })
            try { UpdateKey.Read(bad).Dispose(); throw new Exception("Update: a wrong key was read"); } catch (CryptographicException) { }
        // The key of the author is inside the program. How a program without a key behaves is checked with an empty one in its place.
        using (var own = UpdateKey.Read(UpdateKey.BuiltIn)) Check(UpdateKey.Fingerprint(own) == "6112 1849 CC78 9380 556F FF66 D23D 288B", "the key inside the program is not the one of the author");
    }

    private static void Signatures()
    {
        using var key = FakeRelease.NewKey();
        using var foreign = FakeRelease.NewKey();
        string pem = FakeRelease.PublicOf(key);
        var release = FakeRelease.Make(New, 0, FakeRelease.Note(New, "Новое"));
        byte[] bytes = release.Bytes, signature = UpdateManifest.Sign(bytes, key);
        Version version = new(New), installed = Installed;
        var opened = UpdateManifest.Open(bytes, signature, pem, version, installed);
        Check(opened.Version == version && opened.Hash == release.Manifest.Hash && opened.Notes.Single().Changes.Single()["ru"] == "Новое", "a good description");
        Fails(UpdateProblem.NoKey, () => UpdateManifest.Open(bytes, signature, "", version, installed), "a program without a key");
        Fails(UpdateProblem.BadSignature, () => UpdateManifest.Open(bytes, UpdateManifest.Sign(bytes, foreign), pem, version, installed), "a signature with a foreign key");
        Fails(UpdateProblem.BadSignature, () => UpdateManifest.Open(bytes, [], pem, version, installed), "an empty signature");
        for (int n = 0; n < signature.Length; n += 7) { var other = signature.ToArray(); other[n] ^= 1; Fails(UpdateProblem.BadSignature, () => UpdateManifest.Open(bytes, other, pem, version, installed), "a changed signature"); }
        for (int n = 0; n < bytes.Length; n += 11) { var other = bytes.ToArray(); other[n] ^= 1; Fails(UpdateProblem.BadSignature, () => UpdateManifest.Open(other, signature, pem, version, installed), "a changed description"); }
        // A signed older version in the release of a newer one, with its own good signature, and with the signature of the newer.
        var older = FakeRelease.Make(Between, 0);
        byte[] olderSignature = UpdateManifest.Sign(older.Bytes, key);
        Fails(UpdateProblem.BadSignature, () => UpdateManifest.Open(older.Bytes, olderSignature, pem, version, installed), "an old version given out as a new one");
        Fails(UpdateProblem.BadSignature, () => UpdateManifest.Open(bytes, olderSignature, pem, version, installed), "the signature of another version");
        Fails(UpdateProblem.NotNewer, () => UpdateManifest.Open(older.Bytes, olderSignature, pem, new(Between), version), "a rollback");
        Fails(UpdateProblem.NotNewer, () => UpdateManifest.Open(bytes, signature, pem, version, version), "the same version");
        // Signed, but wrong inside: a mistake while releasing must not become a wrong update.
        string text = Encoding.UTF8.GetString(bytes);
        foreach (var (from, to) in new[] { ("\"format\": \"easy-pass-vault-update-1\"", "\"format\": \"another\""), (UpdateManifest.ArchiveName, "../other.zip"), ("\"size\": ", "\"size\": -"), ("\"sha256\": \"", "\"sha256\": \"ZZ"),
            ("\"version\": \"" + New + "\",\n", ""), ("\"size\": ", "\"size\": 1,\n  \"size\": "), ("{\n", "[\n"), ("\"notes\": [", "\"notes\": [ null, ") })
        {
            string changed = text.ReplaceLineEndings("\n"); int at = changed.IndexOf(from, StringComparison.Ordinal);
            Check(at >= 0, "nothing to change: " + from);
            byte[] wrong = Encoding.UTF8.GetBytes(changed[..at] + to + changed[(at + from.Length)..]);
            Fails(UpdateProblem.BadSignature, () => UpdateManifest.Open(wrong, UpdateManifest.Sign(wrong, key), pem, version, installed), "a wrong description: " + to);
        }
        try { using var large = ECDsa.Create(ECCurve.NamedCurves.nistP384); UpdateManifest.Sign(bytes, large); throw new Exception("Update: signed with another kind of key"); } catch (CryptographicException) { }
    }

    private static void Notes()
    {
        string[] languages = ["ru", "en"]; // The other languages of the interface show the English text when they have none of their own.
        foreach (var note in ReleaseNotes.BuiltIn)
            foreach (var change in note.Changes) Check(languages.All(change.ContainsKey), $"the list of changes of {note.Version} is not in Russian and English");
        var notes = ReleaseNotes.Parse("""[{"version":"1.9.0","changes":[{"en":"a"}]},{"version":"1.12.0","changes":[{"ru":"б","en":"b"}]},{"version":"1.11.0","changes":[{"ru":"в"}]},{"version":"1.10.0","changes":[{"en":"d"}]}]""");
        Check(string.Join(" ", ReleaseNotes.Between(notes, new(1, 10, 0), new(1, 12, 0)).Select(note => note.Version)) == "1.12.0 1.11.0", "the changes between two versions");
        Check(ReleaseNotes.TextFor(notes[0].Changes[0], "ru") == "б" && ReleaseNotes.TextFor(notes[0].Changes[0], "pt-BR") == "b" && ReleaseNotes.TextFor(notes[1].Changes[0], "fr") == "в", "the language of a change");
        foreach (string bad in new[] { "null", "{}", """[{"version":"1.9","changes":[{"en":"a"}]}]""", """[{"version":"1.9.0","changes":[]}]""", """[{"version":"1.9.0","changes":[{}]}]""", """[{"version":"1.9.0","changes":[{"en":"a\nb"}]}]""", "[{\"version\":\"1.9.0\",\"changes\":[{\"en\":\"" + new string('a', 301) + "\"}]}]" })
            try { ReleaseNotes.Parse(bad); throw new Exception("Update: a wrong list of changes was read: " + bad); } catch (System.Text.Json.JsonException) { }
    }

    private static void Addresses()
    {
        foreach (string good in new[] { "https://github.com/a", "https://release-assets.githubusercontent.com/a?b=c", "https://objects.githubusercontent.com/a" }) Check(UpdateSource.IsGitHub(new(good)), "refused: " + good);
        foreach (string bad in new[] { "http://github.com/a", "https://github.com:8443/a", "https://user@github.com/a", "https://github.com.example.com/a", "https://evilgithubusercontent.com/a", "https://example.com/github.com", "ftp://github.com/a", "file:///C:/a", "https://gist.github.com/a", "https://127.0.0.1/a" })
            Check(!UpdateSource.IsGitHub(new(bad)), "allowed: " + bad);
        var source = UpdateSource.GitHub;
        Check(source.Latest.AbsoluteUri == "https://github.com/dmakhazen/easy-pass-vault/releases/latest" && source.Page(new(1, 5, 0)).AbsoluteUri == "https://github.com/dmakhazen/easy-pass-vault/releases/tag/v1.5.0" &&
            source.File(new(1, 5, 0), "x.zip").AbsoluteUri == "https://github.com/dmakhazen/easy-pass-vault/releases/download/v1.5.0/x.zip" && source.Source(new(1, 5, 0)).AbsoluteUri == "https://github.com/dmakhazen/easy-pass-vault/tree/v1.5.0", "the addresses of the releases");
    }

    private static UpdateOffer? Ask(FakeGitHub server, string key, Version? installed = null, double patience = 60)
    {
        using var client = new UpdateClient(server.Source, key, TimeSpan.FromSeconds(patience));
        return client.Check(installed ?? Installed, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static void Checking()
    {
        using var server = new FakeGitHub();
        using var key = FakeRelease.NewKey();
        string pem = FakeRelease.PublicOf(key);
        var release = FakeRelease.Make(New, 0);
        byte[] bytes = release.Bytes, signature = UpdateManifest.Sign(bytes, key);
        server.Publish(new(New), bytes, signature, release.Archive);
        var offer = Ask(server, pem)!;
        Check(offer.Version == new Version(New) && offer.Manifest!.Hash == release.Manifest.Hash && offer.Page.AbsoluteUri.EndsWith("/releases/tag/v" + New, StringComparison.Ordinal), "a newer version was not found");
        // What is told to the server: the address, the host and one common name of the program.
        foreach (string request in server.Requests)
        {
            var lines = request.TrimEnd().Split("\r\n").Skip(1).ToArray();
            Check(request.StartsWith("GET ", StringComparison.Ordinal) && lines.Length == 2 && lines.Any(line => line.StartsWith("Host: 127.0.0.1:", StringComparison.Ordinal)) && lines.Contains("User-Agent: " + UpdateClient.UserAgent), "a request tells too much:\n" + request);
        }
        Check(server.Requests.Count == 5 && !string.Join("", server.Requests).Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase) && !string.Join("", server.Requests).Contains(Old), "the requests of a check");
        Check(!server.Requests.Any(request => request.Contains(UpdateManifest.ArchiveName)), "the archive was downloaded without a question");

        server.Requests.Clear();
        Check(Ask(server, pem, new(New)) is null && Ask(server, pem, new(1, 13, 0, 0)) is null && server.Requests.Count == 2, "the last version asks for more than the number");
        server.Requests.Clear();
        Check(Ask(server, "") is { Manifest: null } bare && bare.Version == new Version(New) && server.Requests.Count == 1, "without a key only the number is known");

        server.Publish(new(New), null, null, release.Archive); Fails(UpdateProblem.NotSigned, () => Ask(server, pem), "a release without a description");
        server.Publish(new(New), bytes, null, release.Archive); Fails(UpdateProblem.NotSigned, () => Ask(server, pem), "a release without a signature");
        using (var foreign = FakeRelease.NewKey()) server.Publish(new(New), bytes, UpdateManifest.Sign(bytes, foreign), release.Archive);
        Fails(UpdateProblem.BadSignature, () => Ask(server, pem), "a foreign key");
        var older = FakeRelease.Make(Between, 0); server.Publish(new(New), older.Bytes, UpdateManifest.Sign(older.Bytes, key), older.Archive);
        Fails(UpdateProblem.BadSignature, () => Ask(server, pem), "a signed older version in a newer release");
        server.Publish(new(New), new byte[UpdateManifest.MaxBytes + 1], signature, null); Fails(UpdateProblem.BadSignature, () => Ask(server, pem), "a huge description");

        string latest = "/fictional/vault/releases/latest";
        foreach (var (answer, expected) in new (FakeGitHub.Answer, UpdateProblem)[]
        {
            (new(500), UpdateProblem.BadAnswer), (new(200, [1]), UpdateProblem.BadAnswer), (new(302), UpdateProblem.BadAnswer), (new(302, Location: server.Address + "/fictional/vault/releases"), UpdateProblem.BadAnswer),
            (new(302, Location: server.Address + "/fictional/vault/releases/tag/v9.9"), UpdateProblem.BadAnswer), (new(302, Location: "https://example.com/fictional/vault/releases/tag/v9.9.0"), UpdateProblem.BadAnswer), (new(200, Stall: true), UpdateProblem.NoConnection)
        }) { server.Pages[latest] = answer; Fails(expected, () => Ask(server, pem, patience: 1), "the answer " + answer); }

        // A file that is given out from a foreign address is not even asked for; redirects do not go on for ever.
        server.Publish(new(New), bytes, signature, release.Archive);
        string file = $"/fictional/vault/releases/download/v{New}/{UpdateManifest.FileName}";
        foreach (string location in new[] { "http://127.0.0.1:1/x", "https://example.com/x", "file:///C:/Windows/win.ini", file }) { server.Pages[file] = new(302, Location: location); Fails(UpdateProblem.BadAnswer, () => Ask(server, pem), "a redirect to " + location); }
        server.Dispose(); Fails(UpdateProblem.NoConnection, () => Ask(server, pem, patience: 2), "a server that is gone");
    }

    private static void Downloading()
    {
        using var server = new FakeGitHub();
        using var key = FakeRelease.NewKey();
        var release = FakeRelease.Make(New, 700_000);
        byte[] bytes = release.Bytes, signature = UpdateManifest.Sign(bytes, key), archive = release.Archive;
        void Load(FakeGitHub.Answer? answer, byte[]? body, out byte[] got, CancellationToken cancel = default, Action<long>? progress = null, double patience = 60)
        {
            server.Publish(new(New), bytes, signature, body ?? archive, answer);
            using var client = new UpdateClient(server.Source, FakeRelease.PublicOf(key), TimeSpan.FromSeconds(patience));
            var file = new MemoryStream();
            client.Download(release.Manifest, file, progress, cancel).GetAwaiter().GetResult();
            got = file.ToArray();
        }
        long last = 0;
        Load(null, null, out byte[] good, progress: count => { Check(count > last, "the progress goes back"); last = count; });
        Check(good.AsSpan().SequenceEqual(archive) && last == archive.Length, "a good download");
        Load(new(200, NoLength: true), null, out good); Check(good.Length == archive.Length, "a download without a length");
        var other = archive.ToArray(); other[^30] ^= 1;
        Fails(UpdateProblem.WrongFile, () => Load(null, other, out _), "a replaced archive of the same size");
        Fails(UpdateProblem.WrongFile, () => Load(null, FakeRelease.Make(Between, 700_000).Archive, out _), "the archive of another version");
        Fails(UpdateProblem.WrongFile, () => Load(null, [.. archive, 0], out _), "a longer archive");
        Fails(UpdateProblem.WrongFile, () => Load(new(200, NoLength: true), [.. archive, .. new byte[100_000]], out _), "an endless archive");
        Fails(UpdateProblem.Interrupted, () => Load(new(200, CutAfter: 200_000), null, out _), "a broken download");
        Fails(UpdateProblem.Interrupted, () => Load(new(200, CutAfter: 200_000, NoLength: true), null, out _), "a broken download without a length");
        Fails(UpdateProblem.Interrupted, () => Load(new(200, DelayPerPart: 3000), null, out _, patience: 1), "a download that stands still");
        Fails(UpdateProblem.BadAnswer, () => Load(new(404), null, out _), "an archive that is gone");
        using var stop = new CancellationTokenSource();
        try { Load(new(200, DelayPerPart: 100), null, out _, stop.Token, _ => stop.Cancel()); throw new Exception("Update: the download was not cancelled"); } catch (OperationCanceledException) { }
    }

    private static void Archives()
    {
        byte[] program = FakeRelease.ProgramOf(New, 5000);
        void Take(byte[] archive, UpdateManifest? manifest = null)
        {
            string folder = Path.Combine(root, Guid.NewGuid().ToString("N"), "inner"); Directory.CreateDirectory(folder);
            string[] Around() => Directory.GetFileSystemEntries(Path.GetDirectoryName(folder)!).Select(path => Path.GetFileName(path)).ToArray();
            try { UpdateArchive.Extract(new MemoryStream(archive), manifest ?? FakeRelease.Describe(New, archive, program), Path.Combine(folder, "new.exe"), Path.Combine(folder, "files")); }
            finally { Check(Around() is ["inner"] && Directory.GetFileSystemEntries(folder).All(path => Path.GetFileName(path) is "new.exe" or "files"), "a file outside the folder"); }
            Check(File.ReadAllBytes(Path.Combine(folder, "new.exe")).AsSpan().SequenceEqual(program), "the program of the archive");
        }
        (string, byte[]) exe = (UpdateArchive.Program, program);
        Take(FakeRelease.Zip([exe, .. FakeRelease.Texts(New)]));
        foreach (string name in new[] { "../evil.txt", "..\\evil.txt", "licenses/../../evil.txt", "licenses/..", "licenses/", "licenses//x.txt", "licenses\\x.txt", "/evil.txt", "C:/evil.txt", "C:evil.txt", "\\\\server\\share\\x", "evil.txt", "easy-pass-vault.window.json", "Easy-Pass-Vault.exe",
            "easy-pass-vault.exe:stream", "licenses/a.txt:stream", "licenses/CON", "licenses/nul.txt", "licenses/COM1.txt", "licenses/a.", "licenses/a ", "licenses/.a", "licenses/a/b/c.txt", "licenses/a\u202Etxt.exe", "licenses/ф.txt", "easy-pass-vault.dll" })
            Fails(UpdateProblem.BadArchive, () => Take(FakeRelease.Zip(exe, (name, [1, 2, 3]))), "the name " + name);
        Fails(UpdateProblem.BadArchive, () => Take(FakeRelease.Zip(FakeRelease.Texts(New))), "an archive without the program");
        Fails(UpdateProblem.BadArchive, () => Take(FakeRelease.Zip(exe, exe)), "two programs");
        Fails(UpdateProblem.BadArchive, () => Take(FakeRelease.Zip(exe, ("LICENSE", [1]), ("LICENSE", [2]))), "two files with one name");
        Fails(UpdateProblem.BadArchive, () => Take(FakeRelease.Zip([exe, .. Enumerable.Range(0, 70).Select(n => ($"licenses/{n}.txt", new byte[] { 1 }))])), "too many files");
        Fails(UpdateProblem.BadArchive, () => Take(FakeRelease.Zip(exe, ("LICENSE", new byte[17 * 1024 * 1024]))), "huge texts");
        Fails(UpdateProblem.BadArchive, () => Take([1, 2, 3, 4]), "not an archive");
        byte[] another = program.ToArray(); another[^1] ^= 1;
        byte[] swapped = FakeRelease.Zip((UpdateArchive.Program, another));
        Fails(UpdateProblem.BadArchive, () => Take(swapped, FakeRelease.Describe(New, swapped, program)), "another program in the archive");
        // The directory of the archive claims the right size and the contents are longer.
        byte[] lying = FakeRelease.Zip((UpdateArchive.Program, [.. program, 1, 2, 3, 4]));
        byte[] claimed = BitConverter.GetBytes(program.Length + 4), wanted = BitConverter.GetBytes(program.Length);
        for (int at; (at = lying.AsSpan().LastIndexOf(claimed)) >= 0;) wanted.CopyTo(lying, at);
        // .NET gives out only the claimed bytes. Then the program is exactly the signed one, which Take compares; nothing else may come out.
        try { Take(lying, FakeRelease.Describe(New, lying, program)); } catch (UpdateException ex) { Check(ex.Problem == UpdateProblem.BadArchive, "a wrong size in the archive"); }
    }

    /// <summary>scripts/New-ReleaseKey.ps1 and scripts/Release.ps1 use these. The key is made for this check and deleted after it.</summary>
    private static void Releases()
    {
        static void Refused(Action action, string what) { try { action(); } catch (ReleaseException) { return; } throw new Exception("Update: accepted: " + what); }
        string folder = Path.Combine(root, "release"), published = Path.Combine(folder, "win-x64"), keyPath = Path.Combine(folder, ReleaseFiles.KeyName);
        Directory.CreateDirectory(published);
        const string password = "Fictional-release-password-482!";
        Refused(() => ReleaseFiles.CreateKey(keyPath, "short"), "a short password"); Check(!File.Exists(keyPath), "a key was made with a short password");
        string pem = ReleaseFiles.CreateKey(keyPath, password), stored = File.ReadAllText(keyPath);
        Check(stored.StartsWith("-----BEGIN ENCRYPTED PRIVATE KEY-----", StringComparison.Ordinal) && !stored.Contains(password), "the key is not encrypted");
        try { ReleaseFiles.CreateKey(keyPath, password); throw new Exception("Update: a key was overwritten"); } catch (IOException) { }
        Check(File.ReadAllText(keyPath) == stored, "the key was changed");
        Refused(() => ReleaseFiles.OpenKey(keyPath, password + "x"), "a wrong password");
        using var key = ReleaseFiles.OpenKey(keyPath, password);
        ReleaseFiles.CheckPair(key, pem);
        using var foreign = FakeRelease.NewKey();
        Refused(() => ReleaseFiles.CheckPair(foreign, pem), "a foreign key"); Refused(() => ReleaseFiles.CheckPair(key, ""), "no public key");
        string plain = Path.Combine(folder, "plain.pem"); File.WriteAllText(plain, foreign.ExportPkcs8PrivateKeyPem()); Refused(() => ReleaseFiles.OpenKey(plain, password), "a key without a password");
        foreach (var (inner, inside) in new[] { (@"C:\p\project", true), (@"C:\P\Project\keys\", true), (@"C:\p\project\..\project\a", true), (@"C:\p\project-keys", false), (@"C:\p\project\..\keys", false), (@"D:\keys", false) })
            Check(ReleaseFiles.IsInside(inner, @"C:\p\project\") == inside, "inside the project: " + inner);

        void Put(string name, byte[] body) { string path = Path.Combine(published, name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, body); }
        Put(UpdateArchive.Program, FakeRelease.ProgramOf(New, 100_000)); foreach (var (name, body) in FakeRelease.Texts(New)) Put(name, body);
        VersionNotes[] notes = [FakeRelease.Note(New, "Новое"), FakeRelease.Note(Between, "Прежнее"), FakeRelease.Note("1.13.0", "Будущее")];
        string Target() => Path.Combine(folder, Guid.NewGuid().ToString("N"));
        string good = Target();
        var made = ReleaseFiles.Pack(published, good, New, notes, key);
        Check(ReleaseFiles.Verify(good, New, pem).Hash == made.Hash && made.Notes.Count == 2 && Directory.GetFileSystemEntries(good).Length == 3, "a good release");
        Refused(() => ReleaseFiles.Verify(good, New, FakeRelease.PublicOf(foreign)), "a release with a foreign key"); Refused(() => ReleaseFiles.Verify(good, "1.13.0", pem), "a release under another number");
        File.WriteAllBytes(Path.Combine(good, UpdateManifest.ArchiveName), [.. File.ReadAllBytes(Path.Combine(good, UpdateManifest.ArchiveName)), 0]); Refused(() => ReleaseFiles.Verify(good, New, pem), "a changed archive");
        Refused(() => ReleaseFiles.Pack(published, Target(), "1.13.0", notes, key), "a number that is not the one of the program"); Refused(() => ReleaseFiles.Pack(published, Target(), New, notes[1..], key), "a version without a list of changes");
        Put("easy-pass-vault.window.json", [1]); Refused(() => ReleaseFiles.Pack(published, Target(), New, notes, key), "a foreign file in the release"); File.Delete(Path.Combine(published, "easy-pass-vault.window.json"));
        File.Delete(Path.Combine(published, "SOURCE.txt")); Refused(() => ReleaseFiles.Pack(published, Target(), New, notes, key), "a release without the address of the source code");
    }

    /// <summary>
    /// By hand only, for a published EXE: ASSETS is a folder with a signed release, KEY its public key, PROGRAM an older published program. The server is on
    /// this computer; the new program is really started twice and at last opens its window, so run it on a desktop of its own.
    /// </summary>
    public static int Real(string[] arguments)
    {
        if (arguments is not [var assets, var keyFile, var program]) return 2;
        using var server = new FakeGitHub();
        byte[] Read(string name) => File.ReadAllBytes(Path.Combine(assets, name));
        string pem = File.ReadAllText(keyFile).Trim();
        var version = UpdateVersion.Parse(System.Text.Json.JsonDocument.Parse(Read(UpdateManifest.FileName)).RootElement.GetProperty("version").GetString())!;
        server.Publish(version, Read(UpdateManifest.FileName), Read(UpdateManifest.SignatureName), Read(UpdateManifest.ArchiveName));
        using var client = new UpdateClient(server.Source, pem);
        var offer = client.Check(UpdateInstaller.VersionOf(program)!, CancellationToken.None).GetAwaiter().GetResult()!;
        using var installer = new UpdateInstaller(program, step => Console.WriteLine($"{DateTime.Now:HH:mm:ss.f} {step}"));
        installer.Prepare(offer.Manifest!);
        installer.Fetch(client, offer.Manifest!, null, null, CancellationToken.None).GetAwaiter().GetResult();
        installer.Launch();
        return 0; // Now the new program waits for this process to close.
    }

    // ----- The replacement -----

    /// <summary>A folder with the installed program, a server with a newer one, and a record of what was started.</summary>
    private sealed class Place : IDisposable
    {
        public readonly string Folder = Path.Combine(root, "программа " + Guid.NewGuid().ToString("N"));
        public string Program => Path.Combine(Folder, "easy-pass-vault.exe");
        public string Fresh => Path.Combine(UpdateInstaller.FolderOf(Program), "easy-pass-vault.exe");
        public readonly byte[] OldBytes = FakeRelease.ProgramOf(Old, 200_000);
        public readonly FakeRelease Release = FakeRelease.Make(New);
        public readonly FakeGitHub Server = new();
        public readonly List<string> Started = [];
        private readonly ECDsa key = FakeRelease.NewKey();
        public Func<string, string[], Process?> Run;
        public long? Free = null;

        public Place(bool texts = true)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(Program, OldBytes);
            File.WriteAllText(Path.Combine(Folder, WindowLayout.FileName), "{}");
            File.WriteAllText(Path.Combine(Folder, "demo-vault.kdbx"), "invented");
            if (texts) foreach (var (name, body) in FakeRelease.Texts(Old)) { Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Folder, name))!); File.WriteAllBytes(Path.Combine(Folder, name), body); }
            byte[] manifest = Release.Bytes;
            Server.Publish(new(New), manifest, UpdateManifest.Sign(manifest, key), Release.Archive);
            Run = (file, arguments) => { Started.Add(Path.GetRelativePath(Folder, file) + " " + string.Join(" ", arguments.Select(a => a == Program ? "PROGRAM" : a == Environment.ProcessId.ToString() ? "ID" : a))); return null; };
        }

        public UpdateInstaller Installer(Action<string>? stage = null) => new(Program, stage, (file, arguments) => Run(file, arguments), _ => Free);

        public void Fetch(UpdateInstaller installer)
        {
            using var client = new UpdateClient(Server.Source, FakeRelease.PublicOf(key), TimeSpan.FromSeconds(60));
            var offer = client.Check(Installed, CancellationToken.None).GetAwaiter().GetResult()!;
            installer.Prepare(offer.Manifest!);
            installer.Fetch(client, offer.Manifest!, null, null, CancellationToken.None).GetAwaiter().GetResult();
        }

        /// <summary>Everything up to the moment when the new program takes over.</summary>
        public void UntilRestart() { using var installer = Installer(); Fetch(installer); installer.Launch(); }

        public UpdateProblem? Finish(Action<string>? stage = null, double patience = 20) => UpdateInstaller.Finish(ClosedProcess(), Program, Fresh, stage, (file, arguments) => Run(file, arguments), TimeSpan.FromSeconds(patience));

        public bool IsOld => File.ReadAllBytes(Program).AsSpan().SequenceEqual(OldBytes);
        public bool IsNew => File.ReadAllBytes(Program).AsSpan().SequenceEqual(Release.Program);
        public string Text(string name) => File.ReadAllText(Path.Combine(Folder, name));

        /// <summary>The next start of the program cleans up; the files of the user are as they were.</summary>
        public void CheckClean(string what)
        {
            UpdateInstaller.CleanUp(Program, TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            Check(!Directory.Exists(UpdateInstaller.FolderOf(Program)), what + ": the folder of the update stays: " + string.Join(", ", Directory.Exists(UpdateInstaller.FolderOf(Program)) ? Directory.GetFileSystemEntries(UpdateInstaller.FolderOf(Program)).Select(Path.GetFileName) : []));
            Check(Text(WindowLayout.FileName) == "{}" && Text("demo-vault.kdbx") == "invented", what + ": a file of the user was changed");
        }

        public void Dispose() { Server.Dispose(); key.Dispose(); }
    }

    private static int ClosedProcess()
    {
        using var closed = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { UseShellExecute = false, CreateNoWindow = true })!;
        closed.WaitForExit(); return closed.Id;
    }

    private static void WholeUpdate()
    {
        foreach (bool texts in new[] { true, false })
        {
            using var place = new Place(texts);
            place.UntilRestart();
            Check(place.IsOld && string.Join("|", place.Started) == @"easy-pass-vault.update\easy-pass-vault.exe --verify-startup|easy-pass-vault.update\easy-pass-vault.exe --finish-update ID PROGRAM", "before the restart: " + string.Join("|", place.Started));
            place.Started.Clear();
            Check(place.Finish() is null && place.IsNew && string.Join("|", place.Started) == "easy-pass-vault.exe --updated-from " + Old, "after the restart: " + string.Join("|", place.Started));
            if (texts) Check(place.Text("SOURCE.txt").Contains(New) && place.Text("licenses/dotnet/LICENSE.txt") == "dotnet " + New, "the texts next to the program are the former ones");
            else Check(!File.Exists(Path.Combine(place.Folder, "SOURCE.txt")) && !Directory.Exists(Path.Combine(place.Folder, "licenses")), "a program that was alone got files around it");
            place.CheckClean("the whole update");
            Check(Directory.GetFileSystemEntries(place.Folder).Length == (texts ? 8 : 3), "files are left next to the program");
        }
    }

    private static Exception Fault(int n) => n % 3 == 0 ? new IOException("Injected") : n % 3 == 1 ? new UnauthorizedAccessException("Injected") : new IOException("Injected", unchecked((int)0x80070070));

    private static void FailureBefore(string step)
    {
        for (int n = 0; n < 3; n++)
        {
            using var place = new Place();
            bool failed = false;
            try
            {
                using var installer = place.Installer(name => { if (name == step) throw Fault(n); });
                place.Fetch(installer);
                installer.Launch();
            }
            catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException) { failed = true; Check(step == "launch" || ex is UpdateException { Problem: var problem } && problem == (n == 0 ? UpdateProblem.Failed : n == 1 ? UpdateProblem.NoAccess : UpdateProblem.NoSpace), $"{step}: {ex.Message}"); }
            Check(failed && place.IsOld && !Directory.Exists(UpdateInstaller.FolderOf(place.Program)) && place.Text("SOURCE.txt").Contains(Old), "a failure before the restart: " + step);
        }
    }

    private static void FailureOf(string step)
    {
        for (int n = 0; n < 3; n++)
        {
            using var place = new Place();
            place.UntilRestart(); place.Started.Clear();
            var problem = place.Finish(name => { if (name == step) throw Fault(n); });
            Check(problem == (n == 0 ? UpdateProblem.Failed : n == 1 ? UpdateProblem.NoAccess : UpdateProblem.NoSpace) && place.IsOld && string.Join("|", place.Started) == "easy-pass-vault.exe --update-failed " + problem, $"a failure at {step}: {problem}, started {string.Join("|", place.Started)}");
            place.CheckClean("a failure at " + step);
        }
    }

    /// <summary>The power goes off or the program is killed: nothing after the step runs, and there is still a whole program.</summary>
    private static void BreakOff(string step)
    {
        using var place = new Place();
        place.UntilRestart(); place.Started.Clear();
        try { place.Finish(name => { if (name == step) throw new InsufficientExecutionStackException("Injected"); }); throw new Exception("Update: nothing broke off at " + step); } catch (InsufficientExecutionStackException) { }
        Check(step is "texts" or "start" ? place.IsNew : place.IsOld, "no whole program after a break at " + step);
        Check(place.Started.Count == 0, "something was started after a break at " + step);
        place.CheckClean("a break at " + step);
    }

    private static void WontStart()
    {
        // The trial before the restart.
        using (var place = new Place())
        {
            place.Run = (_, _) => Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 3") { UseShellExecute = false, CreateNoWindow = true });
            using (var installer = place.Installer()) Fails(UpdateProblem.WontStart, () => place.Fetch(installer), "a program that does not start");
            Check(place.IsOld && !Directory.Exists(UpdateInstaller.FolderOf(place.Program)), "after a failed trial");
        }
        // After the replacement: the former program comes back. Once Windows refuses to start it, once it breaks down at once.
        foreach (bool refuses in new[] { true, false })
        {
            using var place = new Place();
            place.UntilRestart(); place.Started.Clear();
            var record = place.Run;
            place.Run = (file, arguments) =>
            {
                record(file, arguments);
                if (arguments[0] != UpdateInstaller.UpdatedArgument) return null;
                Check(place.IsNew, "the new program is not in its place");
                return refuses ? throw new System.ComponentModel.Win32Exception(5) : Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 3") { UseShellExecute = false, CreateNoWindow = true });
            };
            Check(place.Finish() == UpdateProblem.WontStart && place.IsOld && place.Started[^1] == "easy-pass-vault.exe --update-failed WontStart", "the former program did not come back");
            place.CheckClean("a program that does not start");
        }
    }

    private static void Obstacles()
    {
        using (var place = new Place())
        {
            File.SetAttributes(place.Program, FileAttributes.ReadOnly);
            using (var installer = place.Installer()) Fails(UpdateProblem.NoAccess, () => place.Fetch(installer), "a program that may not be changed");
            File.SetAttributes(place.Program, FileAttributes.Normal);
            place.Free = 1000;
            using (var installer = place.Installer())
                try { place.Fetch(installer); throw new Exception("Update: a full disk"); }
                catch (UpdateException ex) { Check(ex is { Problem: UpdateProblem.NoSpace, Free: 1000 } && ex.Needed > 2 * place.Release.Program.Length, "the numbers of a full disk"); }
            Check(!Directory.Exists(UpdateInstaller.FolderOf(place.Program)), "the folder stays after a refusal");
            place.Free = null;
            // Two windows update at once.
            using (var first = place.Installer())
            {
                place.Fetch(first);
                using (var second = place.Installer()) Fails(UpdateProblem.OtherWindow, () => place.Fetch(second), "a second update at the same time");
                Check(File.Exists(place.Fresh), "the second window broke the update of the first");
            }
            // The cleaning of the start has the folder only for a moment: the update waits for it.
            string locked = Path.Combine(UpdateInstaller.FolderOf(place.Program), "lock"); Directory.CreateDirectory(Path.GetDirectoryName(locked)!);
            var cleaning = new FileStream(locked, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            _ = Task.Delay(700).ContinueWith(_ => cleaning.Dispose());
            using (var installer = place.Installer()) place.Fetch(installer);
            // A development build has its code in a file next to it.
            File.WriteAllText(Path.ChangeExtension(place.Program, ".dll"), "x");
            using (var installer = place.Installer()) Fails(UpdateProblem.NotPublished, () => place.Fetch(installer), "a development build");
            File.Delete(Path.ChangeExtension(place.Program, ".dll"));
            // Another window has updated the program meanwhile.
            File.WriteAllBytes(place.Program, place.Release.Program);
            using (var installer = place.Installer()) Fails(UpdateProblem.NotNewer, () => place.Fetch(installer), "a program that is updated already");
        }
        using (var place = new Place())
        {
            var folder = new DirectoryInfo(place.Folder);
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateDirectories | FileSystemRights.CreateFiles, AccessControlType.Deny);
            var access = folder.GetAccessControl(); access.AddAccessRule(rule); folder.SetAccessControl(access);
            try { using var installer = place.Installer(); Fails(UpdateProblem.NoAccess, () => place.Fetch(installer), "a folder without the right to write"); }
            finally { access = folder.GetAccessControl(); access.RemoveAccessRule(rule); folder.SetAccessControl(access); }
            Check(place.IsOld, "a folder without the right to write");
        }
        // The program runs in another window: a console tool of Windows stands in for it.
        using (var place = new Place())
        {
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), place.Program, overwrite: true);
            using var other = Process.Start(new ProcessStartInfo(place.Program, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
            try { using var installer = place.Installer(); Fails(UpdateProblem.OtherWindow, () => place.Fetch(installer), "a program with another window"); }
            finally { other.Kill(); other.WaitForExit(); }
        }
        // It is opened while the new one is getting ready, or an antivirus holds the file: the former program stays.
        using (var place = new Place())
        {
            place.UntilRestart(); place.Started.Clear();
            using (new FileStream(place.Program, FileMode.Open, FileAccess.Read, FileShare.Read)) Check(place.Finish(patience: 1) == UpdateProblem.NoAccess && place.Started.Single().Contains("--update-failed"), "a busy program");
            Check(place.IsOld, "a busy program was changed");
            place.CheckClean("a busy program");
        }
        // Held only for a moment: tried again.
        using (var place = new Place())
        {
            place.UntilRestart();
            var hold = new FileStream(place.Program, FileMode.Open, FileAccess.Read, FileShare.Read);
            _ = Task.Delay(1200).ContinueWith(_ => hold.Dispose());
            Check(place.Finish(patience: 20) is null && place.IsNew, "a file that was busy for a moment");
        }
        // The folder of the update leads to another place.
        using (var place = new Place())
        {
            string target = Path.Combine(root, "elsewhere-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(target); File.WriteAllText(Path.Combine(target, "previous.exe"), "mine");
            using (var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{UpdateInstaller.FolderOf(place.Program)}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!) link.WaitForExit();
            Check(Directory.Exists(UpdateInstaller.FolderOf(place.Program)), "no link was made");
            using (var installer = place.Installer()) Fails(UpdateProblem.NoAccess, () => place.Fetch(installer), "a folder that leads elsewhere");
            UpdateInstaller.CleanUp(place.Program, TimeSpan.Zero).GetAwaiter().GetResult();
            Check(File.ReadAllText(Path.Combine(target, "previous.exe")) == "mine", "a file elsewhere was deleted");
            Directory.Delete(UpdateInstaller.FolderOf(place.Program));
        }
    }

    private static void Refusals()
    {
        using var place = new Place();
        place.UntilRestart(); place.Started.Clear();
        UpdateProblem? Finish(string program, string self) => UpdateInstaller.Finish(ClosedProcess(), program, self, null, (file, arguments) => place.Run(file, arguments), TimeSpan.FromSeconds(1));
        string other = Path.Combine(place.Folder, "other.exe"); File.WriteAllBytes(other, place.OldBytes);
        foreach (string target in new[] { other, place.Folder, Path.Combine(place.Folder, "none.exe"), "", @"..\easy-pass-vault.exe" }) Check(Finish(target, place.Fresh) is not null, "a foreign path was taken: " + target);
        Check(Finish(place.Program, place.Program) is not null && File.ReadAllBytes(other).AsSpan().SequenceEqual(place.OldBytes), "a program outside the folder of the update");
        // The program in place is newer or the same.
        foreach (string version in new[] { New, "1.13.0" }) { File.WriteAllBytes(place.Program, FakeRelease.ProgramOf(version)); Check(Finish(place.Program, place.Fresh) == UpdateProblem.NotNewer, "a rollback by hand"); }
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), place.Program, overwrite: true);
        Check(Finish(place.Program, place.Fresh) == UpdateProblem.NotNewer && place.Started.Count == 0, "another program was replaced");
        // The former window does not close: nothing happens.
        File.WriteAllBytes(place.Program, place.OldBytes);
        Check(!UpdateInstaller.OthersRun(place.Program), "a program that does not run counts as another window");
    }
}
