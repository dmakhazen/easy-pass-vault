using System.Text;
using EasyPassVault.Core;
using static ImportSamples;

/// <summary>The import of one-time codes without a window: formats, the list, the camera thread and the libraries for it.</summary>
internal static class OtpImportTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static string Titles(OtpImportList list, OtpImportState state) => string.Join("|", list.Codes.Where(code => code.State == state).Select(code => code.Title + "/" + code.Login));

    public static void Run(Action<string, Action> test, string root, string password)
    {
        test("import of codes: an export of Google Authenticator, one QR code and several", () =>
        {
            // A public example made from the key in the Key URI wiki of Google Authenticator.
            var known = OtpMigration.TryRead("otpauth-migration://offline?data=CjEKCkhlbGxvId6tvu8SGEV4YW1wbGU6YWxpY2VAZ29vZ2xlLmNvbRoHRXhhbXBsZSABKAEwAhABGAEgACjr4JKK%2B%2F%2F%2F%2F%2F8B");
            Check(known is { Index: 0, Count: 1, Entries: [{ Name: "Example:alice@google.com", Issuer: "Example", Secret: "JBSWY3DPEHPK3PXP", Supported: true, Digits: 6, Period: 30, Algorithm: OtpAlgorithm.Sha1 }] }, "A known export was read wrongly");
            foreach (string link in new[] { "otpauth-migration://offline?data=" + Convert.ToBase64String(ExportBytes(5, 0, 1, Mail)), "  OTPAUTH-MIGRATION://offline?data=" + Convert.ToBase64String(ExportBytes(5, 0, 1, Mail)).Replace('+', ' ') + "\n" })
                Check(OtpMigration.TryRead(link) is { Batch: 5, Entries: [{ Issuer: "Почта Example" }] }, "Another way to write the link was not read");

            var kinds = OtpMigration.TryRead(Export(9, 0, 1, Mail with { Algorithm = 0, Digits = 0, Type = 0 }, Mail with { Algorithm = 2, Digits = 2 }, Mail with { Algorithm = 3 }, Mail with { Algorithm = 4 }, Mail with { Digits = 7 }, Token))!.Entries;
            Check(kinds[0] is { Supported: true, Digits: 6, Algorithm: OtpAlgorithm.Sha1 } && kinds[1] is { Supported: true, Digits: 8, Algorithm: OtpAlgorithm.Sha256 } && kinds[2] is { Supported: true, Algorithm: OtpAlgorithm.Sha512 } &&
                kinds.Skip(3).All(entry => !entry.Supported), "Algorithms, digits or kinds are mixed up");
            Check(!kinds[0].ToString().Contains("DEMO"), "The key gets into a printed record");

            var progress = new OtpMigrationProgress();
            OtpMigrationPart Part(int index, int batch = 77, int count = 4) => OtpMigration.TryRead(Export(batch, index, count, Mail))!;
            Check(progress is { Count: 0, IsComplete: false } && progress.Add(Part(0)) && progress is { Read: 1, Count: 4, NextHelps: true } && !progress.Add(Part(0)), "The first QR code is counted wrongly");
            Check(progress.Add(Part(3)) && progress.Missing.SequenceEqual([2, 3]) && !progress.IsComplete && !progress.NextHelps, "The missing QR codes are not named: " + string.Join(",", progress.Missing));
            Check(progress.Add(Part(2)) && progress.Add(Part(1)) && progress.IsComplete && progress.Missing.Count == 0, "All QR codes are read and something is missing");
            Check(progress.Add(Part(1, batch: 78, count: 2)) && progress.Missing.SequenceEqual([1]), "Another export was mixed with the last one");
            Check(progress.Add(Part(0, batch: -5, count: 1)) && progress.IsComplete, "A negative number of an export");
        });

        test("import of codes: damaged and foreign data give nothing and never stop the program", () =>
        {
            byte[] good = ExportBytes(3, 1, 2, Mail, Bank);
            string Link(byte[] bytes) => "otpauth-migration://offline?data=" + Uri.EscapeDataString(Convert.ToBase64String(bytes));
            for (int length = 0; length < good.Length; length++) OtpMigration.TryRead(Link(good[..length]));
            Check(OtpMigration.TryRead(Link(good[..40])) is null, "A cut export gave codes");
            var random = new Random(20261228);
            for (int i = 0; i < 20000; i++)
            {
                byte[] bytes = random.Next(2) == 0 ? new byte[random.Next(80)] : [.. good];
                if (bytes.Length == good.Length) for (int n = random.Next(1, 5); n > 0; n--) bytes[random.Next(bytes.Length)] = (byte)random.Next(256); else random.NextBytes(bytes);
                if (OtpMigration.TryRead(Link(bytes)) is { } part) new OtpImportList([]).Add(part.Entries);
            }
            foreach (string link in new[] { "otpauth-migration:", "otpauth-migration://offline", "otpauth-migration://offline?data=", "otpauth-migration://offline?data=%%%", "otpauth-migration://offline?data=abc", "otpauth-migration://offline?other=1", "https://example.com", Export(1, 5, 3, Mail), Export(1, 0, 100000, Mail), Export(1, 0, 1) })
                Check(OtpMigration.TryRead(link) is null, "Something was read out of " + link);
            foreach (string text in new[] { "", "\n\n", "[", "[]", "[1, null, \"a\", [], {}]", "[{\"name\": 5}, {\"secret\": {}}]", "{\"name\":\"a\"}", "[{\"name\":\"\\ud800\",\"secret\":\"A\"}]", "Письмо другу\nName: Анна\n\nПока", "otpauth://", "otpauth://totp", "otpauth://totp/?", "\0\0\0", new string('[', 100000), "Just a password 123" })
                Check(OtpImportReader.ReadText(text) is { } findings && findings.All.All(entry => entry.Secret.Length == 0) , "Something was read out of a foreign text");
            Check(OtpImportReader.ReadText("Письмо другу\nName: Анна\n\nПока").IsEmpty && OtpImportReader.ReadText("[]").IsEmpty && OtpImportReader.ReadLinks(["https://example.com/?a=1", ""]).IsEmpty, "A foreign text is taken for codes");
            var list = new OtpImportList([]);
            list.Add([new("a\r\nb\0c", "", "DEMODEMODEMODEMO"), new("", "", "TESTTESTTESTTEST")]);
            Check(list.Codes[0].Title == "a b c" && list.Codes[1] is { Title: "", State: OtpImportState.New }, "Control characters stay in a name: " + list.Codes[0].Title);
        });

        test("import of codes: the text and otp.json of extract_otp_secrets, links otpauth://", () =>
        {
            foreach (var (name, text) in new[] { ("text", Text), ("text with \\r\\n", Text.ReplaceLineEndings("\r\n")), ("json", Json()), ("json with a mark", "\uFEFF" + Json()) })
            {
                var list = new OtpImportList([OtpKey.Parse("bank demo bank demo")]);
                list.Add(OtpImportReader.ReadText(text).All);
                Check(Titles(list, OtpImportState.New) == "Почта Example/demo@example.com|Репозиторий Demo/dev@example.com|Хостинг Sample/admin@example.org", name + ": new: " + Titles(list, OtpImportState.New));
                Check(Titles(list, OtpImportState.Known) == "Банк Demo/demo-user" && Titles(list, OtpImportState.BadKey) == "Облако Test/team@example.net" && Titles(list, OtpImportState.Unsupported) == "Токен Demo/old-token", name + ": the refused ones");
                list.Add(OtpImportReader.ReadText(text).All);
                Check(list.Codes.Count == 6, name + ": the same text read twice changed the list");
            }
            // The lines in another order, spaces in the key, the verbose form with a link, other lines in between.
            var mixed = OtpImportReader.ReadText("Reading otp secrets...\nType: totp\nIssuer: Demo\n secret : demo demo demo demo \nNAME: a@example.com\n\n" +
                "Name:    b@example.com\nSecret:  TESTTESTTESTTEST\nType:    totp\notpauth://totp/b%40example.com?secret=TESTTESTTESTTEST&digits=8&period=60&algorithm=SHA256\n█▀▀▀▀▀█ ▀▄\n\n" +
                "otpauth://totp/Example:c%40example.com?secret=SAMPLESAMPLESAMP&issuer=Example\notpauth://hotp/Old:d?secret=TOKENTOKENTOKENT&counter=4\n" + Export(1, 0, 2, Bank) + "\nName: one\nSecret: DEMOTESTDEMOTEST\nName: two\nSecret: TESTDEMOTESTDEMO");
            Check(mixed.Entries.Count == 6 && mixed.Parts is [{ Count: 2, Entries: [{ Issuer: "Банк Demo" }] }], "A mixed text gave " + mixed.Entries.Count);
            Check(mixed.Entries[1] is { Digits: 8, Period: 60, Algorithm: OtpAlgorithm.Sha256, Name: "b@example.com" } && mixed.Entries[2] is { Issuer: "Example", Supported: true } && !mixed.Entries[3].Supported && mixed.Entries[5].Name == "two", "The parts of a mixed text are mixed up");
            Check(OtpImportReader.ReadText("otpauth://totp/a?secret=TESTTESTTESTTEST&digits=12").Entries is [{ Supported: false }] && OtpImportReader.ReadText("otpauth://totp/a?secret=TESTTESTTESTTEST&algorithm=MD5").Entries is [{ Supported: false }], "Unknown settings are taken for the usual ones");
        });

        test("import of codes: repeats are shown and not added, keys are compared and not their writing", () =>
        {
            var kept = new OtpImportList([]); kept.Add(OtpImportReader.ReadText("otpauth://totp/one?secret=ONEDEMOONEDEMOAA\notpauth://totp/two?secret=TWODEMOTWODEMOAA").All);
            kept.Added([kept.Codes[0]]); Check(kept.Codes.Count == 1 && Titles(kept, OtpImportState.New) == "two/", "A code that was added stays in the list");
            kept.Add(OtpImportReader.ReadText("otpauth://totp/again?secret=ONEDEMOONEDEMOAA").All); Check(Titles(kept, OtpImportState.New) == "two/" && Titles(kept, OtpImportState.Known) == "again/", "A code that was added is offered again");
            var list = new OtpImportList([OtpKey.Parse("BANKDEMOBANKDEMO")]);
            list.Add([new("one", "", "TEST-TEST testtest"), new("two", "", "TESTTESTTESTTEST"), new("bank", "", "bankdemobankdemo====")]);
            Check(Titles(list, OtpImportState.New) == "one/" && Titles(list, OtpImportState.Known) == "two/|bank/", "Repeats: " + Titles(list, OtpImportState.Known));
            // Two accounts with the same name and other keys are two codes: none of them may be lost.
            list.Add([new("one", "", "DEMODEMODEMODEMO"), new("short", "", "DEMOTEST"), new("tiny", "", "DEMO"), new("cut", "", "DEMOTESTDEM"), new("none", "", "")]);
            Check(Titles(list, OtpImportState.New) == "one/|one/|short/" && Titles(list, OtpImportState.BadKey) == "tiny/|cut/|none/", "Keys: " + Titles(list, OtpImportState.New) + " " + Titles(list, OtpImportState.BadKey));
            Check(OtpKey.Parse("DEMODEMODEMODEMO").Matches(OtpKey.Parse("demo-demo demo-demo")) && !OtpKey.Parse("DEMODEMODEMODEMO").Matches(OtpKey.Parse("DEMODEMODEMODEMODE")), "Keys are compared wrongly");
        });

        test("import of codes: saved codes are in the vault after opening it again and give the right numbers", () =>
        {
            string file = Path.Combine(root, "import.kdbx");
            var list = new OtpImportList([]);
            list.Add(OtpMigration.TryRead(Export(4, 0, 1, Mail, Repository with { Algorithm = 2, Digits = 2 }))!.Entries);
            using (var vault = TestVault.Create(file, password))
                vault.SaveChanges(new() { Codes = list.Codes.Select((code, n) => new OtpCode((n + 1).ToString("X32"), code.Title, code.Login, code.Key, code.Digits, code.Period, code.Algorithm)).Select(code => new OtpChange(code.Id, code)).ToArray() });
            using var again = VaultSession.Open(file, password);
            foreach (var (account, digits, algorithm) in new[] { (Mail, 6, OtpAlgorithm.Sha1), (Repository, 8, OtpAlgorithm.Sha256) })
                Check(again.Codes.Single(code => code.Title == account.Issuer).Generate(58000000) == OtpGenerator.Generate(account.Secret, 58000000, digits, algorithm), "Another number for " + account.Issuer);
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("DEMODEMO"), "The key is in the file as a text");
        });

        test("camera: pictures are shown, the QR code is read once it appears, the camera is let go", () =>
        {
            string? before = null;
            var camera = new Camera(() => Volatile.Read(ref before));
            int shown = 0;
            var texts = new System.Collections.Concurrent.BlockingCollection<string>();
            var scanner = new CameraScanner(() => camera, _ => Interlocked.Increment(ref shown), found => { foreach (string text in found) texts.Add(text); }, problem => throw new Exception("Failed: " + problem));
            Check(SpinWait.SpinUntil(() => Volatile.Read(ref shown) > 3, 60_000) && texts.Count == 0 && !scanner.IsStopped, "An empty picture gave a code, or nothing is shown");
            string export = Export(1, 0, 1, Mail, Repository, Hosting);
            Volatile.Write(ref before, export);
            Check(texts.TryTake(out string? read, 60_000) && read == export, "The QR code before the camera was not read");
            scanner.Stop();
            Check(scanner.Finished.Wait(60_000) && camera is { Closed: 1, Cancelled: 1 } && scanner.IsStopped, "The camera was not let go");
            int reads = camera.Reads; Thread.Sleep(60);
            Check(camera.Reads == reads, "The camera is read after the end");

            foreach (var (failure, expected) in new (Exception, CameraProblem)[] { (new CameraException(CameraProblem.NotFound, "x"), CameraProblem.NotFound), (new UnauthorizedAccessException(), CameraProblem.NotAllowed),
                (CameraException.From(unchecked((int)0xC00D3704)), CameraProblem.Busy), (new InvalidOperationException(), CameraProblem.Failed) })
                foreach (bool atOpening in new[] { true, false })
                {
                    var broken = new Camera(() => null, failure);
                    var problems = new System.Collections.Concurrent.BlockingCollection<CameraProblem>();
                    var run = new CameraScanner(() => atOpening ? throw failure : broken, _ => { }, _ => { }, problems.Add);
                    Check(problems.TryTake(out var problem, 60_000) && problem == expected && run.Finished.Wait(60_000) && broken.Closed == (atOpening ? 0 : 1) && problems.Count == 0, $"{failure.GetType().Name}: {problem} instead of {expected}");
                }
        });

        test("camera: both built-in ways of Windows read a video file, without a camera", () =>
        {
            string video = Path.Combine(root, "camera.avi"), export = Export(1, 0, 1, Mail, Bank);
            WriteVideo(video, export);
            foreach (var (name, open) in new (string, Func<string, ICamera>)[] { ("Media Foundation", MediaFoundationCamera.OpenFile), ("DirectShow", DirectShowCamera.OpenFile) })
            {
                using (var camera = open(video))
                {
                    var frame = camera.Read() ?? camera.Read() ?? throw new Exception(name + ": no picture");
                    Check(frame is { Width: 640, Height: 480 } && frame.Pixels[0] < 40 && frame.Pixels[2] > 200, name + ": the picture is upside down or has other colours");
                    Check(camera.ReadCodes(Grey(frame), frame.Width, frame.Height).SequenceEqual([export]), name + ": the QR code was not read");
                }
                try { using var none = open(Path.Combine(root, "none.avi")); throw new Exception(name + ": a missing file was opened"); } catch (CameraException) { }
            }
            File.Delete(video);
        });

        test("libraries for the camera: only the expected file is used, everything is deleted", () =>
        {
            string folder = Path.Combine(root, "libraries");
            var (library, package) = Package("Demo.Library", ("lib/one.dll", new byte[3000]), ("lib/deep/two.dll", [1, 2, 3]));
            byte[] given = package;
            Uri? asked = null;
            var store = new CameraLibraryStore(folder, (address, _) => { asked = address; return Task.FromResult<Stream>(new MemoryStream(given)); });
            void Install() => store.Install(library, _ => { }, default).GetAwaiter().GetResult();
            void Refuse(string what, string expected)
            {
                try { Install(); } catch (VaultException ex) when (ex.Message.StartsWith(expected)) { Check(!store.IsInstalled(library) && !Directory.Exists(folder), what + ": something stayed on the disk"); return; }
                throw new Exception(what + " was accepted");
            }
            given = [.. package]; given[100] ^= 1; Refuse("A changed package", "Скачался не тот файл");
            given = package[..^1]; Refuse("A cut package", "Скачался не тот файл");
            given = [.. package, 0]; Refuse("A longer package", "Скачался не тот файл");
            var offline = new CameraLibraryStore(folder, (_, _) => throw new System.Net.Http.HttpRequestException("no network"));
            try { offline.Install(library, _ => { }, default).GetAwaiter().GetResult(); throw new Exception("No network is not noticed"); } catch (VaultException ex) { Check(ex.Message.StartsWith("Библиотека не скачалась"), ex.Message); }
            var broken = new CameraLibraryStore(folder, (_, _) => Task.FromResult<Stream>(new Broken(package[..(package.Length / 2)])));
            try { broken.Install(library, _ => { }, default).GetAwaiter().GetResult(); throw new Exception("A broken download is not noticed"); }
            catch (VaultException ex) { Check(ex.Message.StartsWith("Библиотека не скачалась") && !Directory.Exists(folder), "A broken download: " + ex.Message); }
            using (var cancel = new CancellationTokenSource())
            {
                var slow = new CameraLibraryStore(folder, async (_, token) => { cancel.Cancel(); await Task.Delay(10000, token); return Stream.Null; });
                try { slow.Install(library, _ => { }, cancel.Token).GetAwaiter().GetResult(); throw new Exception("Cancelling does not work"); } catch (OperationCanceledException) { }
            }

            given = package;
            double last = 0;
            store.Install(library, part => last = part, default).GetAwaiter().GetResult();
            Check(last == 1 && store.IsInstalled(library) && asked!.AbsoluteUri == "https://api.nuget.org/v3-flatcontainer/demo.library/1.0.0/demo.library.1.0.0.nupkg" && File.ReadAllBytes(store.PathOf(library, library.Files[1])).SequenceEqual(new byte[] { 1, 2, 3 }), "The library was not installed");
            using (store.Lock(library))
            {
                Check(!store.Uninstall(library), "A library in use was deleted");
                store.DeleteLater(library);
                Check(!store.IsInstalled(library), "A library that waits for deleting is offered");
            }
            store.DeleteMarked(library);
            Check(!Directory.Exists(folder), "A marked library stays after the next start");
            Install();
            File.WriteAllBytes(store.PathOf(library, library.Files[1]), [1, 2, 4]);
            try { store.Lock(library).Dispose(); throw new Exception("A changed file of a library is used"); } catch (CameraException) { }
            File.WriteAllText(Path.Combine(folder, "notes.txt"), "somebody else's");
            Check(store.Uninstall(library) && Directory.GetFileSystemEntries(folder).Length == 1, "More or less than the library was deleted");
            File.Delete(Path.Combine(folder, "notes.txt"));
            Check(store.Uninstall(library) && !Directory.Exists(folder), "An empty folder stays");
            Check(CameraLibrary.Microsoft is { DownloadMegabytes: 14, DiskMegabytes: 28 } && CameraLibrary.OpenCv is { DownloadMegabytes: 41, DiskMegabytes: 100 }, "The sizes differ from what the window promises");
            foreach (var real in new[] { CameraLibrary.Microsoft, CameraLibrary.OpenCv }) Check(real.Files.All(file => file.Sha256.Length == 64) && Convert.FromBase64String(real.Sha512).Length == 64, "A library without a fingerprint");
        });
    }
}
