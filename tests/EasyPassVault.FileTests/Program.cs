using System.Diagnostics;
using System.Text;
using EasyPassVault.Core;
using EasyPassVault.FileTests;

// The safety of the vault file: files of former versions, crashes, damaged files, names and copies. No test framework, like the other
// runners. Everything is invented; files go to .artifacts/file-tests and are deleted afterwards.
//   (nothing)            the quick checks, a part of scripts/Test.ps1
//   --only word          the quick checks with this word in the name
//   --list               the names of the quick checks
//   --part 2/5           the second of five parts of them, see tests/Shared/TestParts.cs
//   --long               the slow ones: scripts/Test.ps1 -Long; also with --list and --part
//   --pictures folder    before --only: the window tests also draw some screens there
//   --known-bugs         repeats the mistakes that are not corrected yet and tells which are still there
//   --perf 3000/0 …      times and memory: items/megabytes of attachments
//   --extract exe folder the storage code out of a published EXE
//   --make-samples folder-of-cores name…   new samples; existing ones are never written again
//   --add-raw name       keeps every value of a sample as it is read now, for a comparison later
//   --update-real …      a published program is replaced by a signed release for real, see UpdateTests.Real
//   --crash file step    used by the checks themselves: saves and kills its own process at the step
Console.OutputEncoding = Encoding.UTF8;
if (args is ["--crash", var crashFile, var crashStep]) { Crash.Child(crashFile, crashStep); return 0; }
if (args is ["--cold", var coldFile, var coldPassword]) { LeftoverTests.OpenCold(coldFile, coldPassword); return 0; }
if (args is ["--update-real", ..]) return UpdateTests.Real(args[1..]);
if (args is ["--extract", var exe, var target]) { OldCore.Extract(exe, target); return 0; }
Run.Root = TestParts.Folder(Path.Combine(".artifacts", "file-tests"));
Run.Parts = new TestParts(args);
Directory.CreateDirectory(Run.Root);
// KeePassLib fills its list of key derivations on the first use, without a lock. VaultSession does it in time for the program; the
// samples are also read by KeePassLib alone, eight at once, and then the list could stay broken for the whole run.
_ = KeePassLib.Cryptography.KeyDerivation.KdfPool.Engines;
try
{
    if (args is ["--add-raw", var rawName]) { Samples.AddRaw(rawName); return 0; }
    if (args is ["--make-samples", var cores, .. var names]) { MakeSamples(cores, names); return 0; }
    Run.Only = args is [.., "--only", var word] ? word : null;
    Run.Pictures = args is ["--pictures", var pictures, ..] ? Directory.CreateDirectory(pictures).FullName : null;
    if (args.Contains("--long")) LongTests.All();
    else if (args is ["--known-bugs"]) { KnownBugs.All(); return 0; }
    else if (args is ["--perf", .. var sizes]) { var watch = Stopwatch.StartNew(); Perf.All(sizes); Console.WriteLine($"PASS speed {string.Join(" ", sizes)} ({watch.Elapsed.TotalSeconds:0.0} s)"); return 0; }
    else
    {
        CompatibilityTests.All();
        FailureTests.All();
        NameTests.All();
        LeftoverTests.All();
        FormatFileTests.All();
        FormerFileTests.All();
        FolderLookFileTests.All();
        BasketFileTests.All();
        WindowTests.All();
        if (Run.Only is null or "update") UpdateTests.Run(Run.Root);
    }
    if (Run.Parts.OnlyList) { Run.Parts.TellCount(); return 0; }
    Console.WriteLine($"{Run.Passed} file checks passed; synthetic data only.");
    return 0;
}
catch (Exception ex) { Console.WriteLine("FAIL " + Run.Current + ": " + ex); return 1; }
finally { Run.DeleteFolder(Run.Root); }

static void MakeSamples(string cores, string[] names)
{
    foreach (string name in names)
    {
        if (name == "foreign")
        {
            byte[] bytes = Samples.Foreign();
            string copy = Path.Combine(Run.Root, "foreign.kdbx"); File.WriteAllBytes(copy, bytes);
            using var vault = VaultSession.Open(copy, Samples.Password);
            Samples.Add("other-program", "KeePassLib", "A vault of another program with everything KDBX can hold.", bytes, Contents.Read(vault));
            continue;
        }
        var core = new OldCore(Path.Combine(cores, name));
        string folder = Path.Combine(Run.Root, name); Directory.CreateDirectory(folder);
        string empty = Path.Combine(folder, "Empty.kdbx");
        core.Create(empty, Samples.Password).Dispose();
        foreach (var (kind, file, note) in new[] { ("empty", empty, "Just created."), ("full", Samples.Make(core, Path.Combine(folder, "Full.kdbx")), "Entries, texts, folders, attachments, many saves.") })
        {
            // What that version itself reads after reopening: the truth to compare with.
            var vault = core.Open(file, Samples.Password);
            Contents contents = Contents.Read(vault);
            vault.Dispose();
            Samples.Add($"{name}-{kind}", name, note, File.ReadAllBytes(file), contents);
        }
        Console.WriteLine("Samples of " + name);
    }
}

namespace EasyPassVault.FileTests
{
    internal static class Run
    {
        public static string Root = "", Current = "";
        public static string? Only, Pictures;
        public static int Passed;
        public static TestParts Parts = new([]);

        public static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        public static void None(IReadOnlyCollection<string> differences, string what)
        { if (differences.Count > 0) throw new Exception($"{what}: {differences.Count} differences\n  " + string.Join("\n  ", differences.Take(25))); }

        public static void Test(string name, Action action, bool alone = false)
        {
            if (Only is not null && !name.Contains(Only, StringComparison.OrdinalIgnoreCase) || !Parts.Take(name, alone: alone)) return;
            Current = name;
            var watch = Stopwatch.StartNew();
            action();
            Passed++;
            Console.WriteLine($"PASS {name} ({watch.Elapsed.TotalSeconds:0.0} s)");
        }

        public static string NewFolder(string name) { string folder = Path.Combine(Root, name); Directory.CreateDirectory(folder); return folder; }
        public static string Names(string folder) => string.Join(" ", Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        /// <summary>Saves the way the window does with the default settings: three past files, asks for the main file first.</summary>
        public static SaveResult Save(VaultSession vault, VaultChanges changes, bool versionInName = false, int past = 3) =>
            vault.SaveChanges(changes, new SaveOptions { VersionInName = versionInName, PastFiles = past, Main = vault.FindMain() });

        public static void DeleteFolder(string folder)
        {
            // Another program, an indexer for example, may still hold a new file for a moment.
            for (int attempt = 0; Directory.Exists(folder); attempt++)
                try { foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal); Directory.Delete(folder, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 20) { Thread.Sleep(200); }
        }
    }
}
