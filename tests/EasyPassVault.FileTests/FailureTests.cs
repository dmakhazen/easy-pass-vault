using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>A process of its own that is killed in the middle of a save, as when the program is closed by force or the computer is switched off.</summary>
internal static class Crash
{
    public const string Password = "Fictional-crash-password-482!";
    public static readonly string[] Steps = ["before-write", "after-flush", "after-verify", "before-replace", "before-keep", "before-delete-old"];

    public static void Child(string file, string step)
    {
        // Only killing: no finally block, no temporary file is deleted, no lock is given back in the usual way.
        void Kill() { Process.GetCurrentProcess().Kill(); Thread.Sleep(Timeout.Infinite); }
        if (step == "cold") { LeftoverTests.OpenCold(file, Password); return; }
        if (step.StartsWith("finish:")) { LeftoverTests.KillWhileFinishing(file, int.Parse(step[7..])); return; }
        bool names = step.EndsWith(":names"); int past = step.EndsWith(":0") ? 0 : 3; step = step.Split(':')[0];
        var writer = step == "halfway" ? new AtomicVaultFile(replaceFile: (temp, main, aside) => { File.Move(main, aside); Kill(); })
            : step == "before-delete-aside" ? new AtomicVaultFile(replaceFile: (temp, main, aside) => { File.Replace(temp, main, aside); Kill(); }) // The replacement is over, the previous contents still have to go.
            : new AtomicVaultFile(stage => { if (stage == step) Kill(); });
        using var vault = VaultSession.Open(file, Password, writer);
        if (step == "endless")
        {
            Console.WriteLine("saving"); // The parent kills it at a moment of its own choice.
            for (int n = 0; ; n++) Save(vault, new() { Items = [vault.Items[0] is var item ? vault.GetItem(item.Id) with { Login = "n" + n, Password = "Fictional-" + n } : null!] });
        }
        Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "new" }] }, names, past);
        Console.WriteLine("not killed at " + step);
    }

    public static Process Start(string file, string step)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath)!.Equals("dotnet", StringComparison.OrdinalIgnoreCase)) start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        foreach (string argument in new[] { "--crash", file, step }) start.ArgumentList.Add(argument);
        return Process.Start(start)!;
    }
}

internal static class FailureTests
{
    private static readonly byte[] Attachment = RandomNumberGenerator.GetBytes(3_000_000);

    /// <summary>A vault that was saved four times: the main file and three past ones. The login says which save it is.</summary>
    private static string Make(string folder, int saves = 4)
    {
        string file = Path.Combine(folder, "Demo.kdbx");
        using var vault = TestVault.Create(file, Crash.Password);
        var item = new VaultItem(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo", "0", "Fictional-0") { Attachments = [new("a.bin", AttachmentContent.FromBytes([.. Attachment]))] };
        for (int n = 1; n <= saves; n++) Save(vault, new() { Items = [item with { Login = "" + n }] });
        return file;
    }

    private static string LoginIn(string file)
    {
        using var vault = VaultSession.Open(file, Crash.Password);
        var item = vault.GetItem(vault.Items[0].Id);
        byte[] data = item.Attachments[0].Content.ReadBytes();
        Check(data.AsSpan().SequenceEqual(Attachment), "The attachment differs in " + Path.GetFileName(file));
        return item.Login;
    }

    public static void All()
    {
        Test("killed at every step of a save: the vault opens, with the old contents or with the new ones", () =>
        {
            Parallel.ForEach(Crash.Steps, new ParallelOptions { MaxDegreeOfParallelism = 3 }, step =>
            {
                string folder = NewFolder("killed-" + step), file = Make(folder);
                var before = Directory.GetFiles(folder).ToDictionary(name => name, File.ReadAllBytes);
                using (var child = Crash.Start(file, step)) { string said = child.StandardOutput.ReadToEnd(); Check(child.WaitForExit(60_000) && said.Length == 0, $"{step}: the process was not killed: {said}"); }
                bool replaced = step is "before-keep" or "before-delete-old";
                Check(LoginIn(file) == (replaced ? "new" : "4"), $"{step}: the main file has other contents");
                if (!replaced) Check(before[file].AsSpan().SequenceEqual(File.ReadAllBytes(file)), $"{step}: the main file changed");
                // Not one of the former files is lost; the contents that were replaced are there too, under some name.
                foreach (var (name, bytes) in before)
                    Check(Directory.GetFiles(folder).Any(now => new FileInfo(now).Length == bytes.Length && File.ReadAllBytes(now).AsSpan().SequenceEqual(bytes)), $"{step}: the contents of {Path.GetFileName(name)} are gone");
                Check(Directory.GetFiles(folder, "*.epv-lock").Length == 0, $"{step}: the lock stayed and would block the next save");
                // Work goes on.
                using (var vault = VaultSession.Open(file, Crash.Password)) { Check(vault.FindMain() is null, step + ": another file is taken for the main one"); Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "after" }] }); }
                Check(LoginIn(file) == "after", step + ": the next save");
            });
        });
        Test("killed at a random moment of endless saving: the vault always opens and is whole", () => KillAtRandom(4));
        Test("the disk goes away at every step: the reason is told, the edits stay, the next save works", DiskGoesAway);
        Test("a damaged file never opens with other contents and is never written", () => Damaged(24));
        Test("a failed copy on another disk at every step touches neither the vault nor the former copy", CopyFails);
        Test("a name taken by somebody else at the very last moment is not overwritten", () =>
        {
            string folder = NewFolder("taken"), file = Make(folder), wanted = Path.Combine(folder, "Demo_v5.kdbx");
            byte[] before = File.ReadAllBytes(file);
            using var vault = VaultSession.Open(file, Crash.Password, new AtomicVaultFile(stage => { if (stage == "before-keep") File.WriteAllText(wanted, "чужой файл"); }, busyWait: TimeSpan.Zero));
            Check(vault.Version == 5 && !File.Exists(wanted), "Another number than expected: " + vault.Version);
            var result = Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "new" }] });
            Check(File.ReadAllText(wanted) == "чужой файл" && LoginIn(file) == "new", "The file of somebody else was overwritten, or the save was not completed");
            Check(result.NotKept is { } left && before.AsSpan().SequenceEqual(File.ReadAllBytes(left)), "The former contents are lost, or it is not told where they are: " + result);
        });
        Test("characters a file cannot hold: the save works, the rest of the text stays", () =>
        {
            string file = Path.Combine(NewFolder("characters"), "Demo.kdbx");
            using var vault = TestVault.Create(file, Crash.Password);
            var item = new VaultItem(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "a\u0001b", "c\u0000d", "p\u0001\u0000\u001F \r\n\uD800x", "u\u000Bv", "строка\fвторая\u0002 \uDC00конец 🔐");
            Save(vault, new() { Items = [item] });
            using var again = VaultSession.Open(file, Crash.Password);
            var now = again.GetItem(item.Id);
            Check(now.Title == "ab" && now.Login == "cd" && now.Site == "uv" && now.Text == "строкавторая конец 🔐", "Other contents: " + now);
            Check(now.Password.Replace("\uFFFD", "") == "p\u0001\u0000\u001F \r\nx", "A password keeps every character, except half of a pair");
        });
        Test("two programs with one vault: the second save is refused, nothing of the first is lost", () =>
        {
            string file = Make(NewFolder("two"));
            using var first = VaultSession.Open(file, Crash.Password); using var second = VaultSession.Open(file, Crash.Password);
            string id = first.Items[0].Id;
            Save(first, new() { Items = [first.GetItem(id) with { Login = "first" }] });
            byte[] bytes = File.ReadAllBytes(file); string names = Names(Path.GetDirectoryName(file)!);
            try { Save(second, new() { Items = [second.GetItem(id) with { Login = "second" }] }); throw new Exception("The second program has overwritten the first"); } catch (VaultException) { }
            Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)) && names == Names(Path.GetDirectoryName(file)!), "The refused save changed files");
            // The edits of the second are not lost: they go into another folder.
            string other = NewFolder("two-other"); second.SaveChanges(new() { Items = [second.GetItem(id) with { Login = "second" }] }, folder: other);
            Check(LoginIn(Path.Combine(other, "Demo.kdbx")) == "second" && LoginIn(file) == "first", "Saving elsewhere");
        });
    }

    public static void KillAtRandom(int rounds)
    {
        string folder = NewFolder("random-" + rounds), file = Make(folder); var random = new Random(); var seen = new List<string>();
        for (int round = 0; round < rounds; round++)
        {
            using (var child = Crash.Start(file, "endless"))
            {
                Check(child.StandardOutput.ReadLine() == "saving", "The saving process did not start");
                Thread.Sleep(random.Next(0, 900));
                child.Kill(); child.WaitForExit();
            }
            Check(File.Exists(file), "The main file is gone: " + Names(folder));
            string login = LoginIn(file); seen.Add(login);
            using (var vault = VaultSession.Open(file, Crash.Password)) Check(login == "4" || vault.GetItem(vault.Items[0].Id).Password == "Fictional-" + login[1..] || login.StartsWith("round"), "A mixture of two saves: " + login);
            using (var vault = VaultSession.Open(file, Crash.Password)) Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "round" + round }] });
        }
        Console.WriteLine($"  killed {rounds} times, the last save each time: {string.Join(" ", seen)}; unfinished files left: {Directory.GetFiles(folder, "*.tmp").Length}");
    }

    /// <summary>The vault is opened through a junction. The junction is removed at the step, so the path is gone, as with a pulled flash drive.</summary>
    private static void DiskGoesAway()
    {
        Parallel.ForEach(new[] { "before-write", "after-flush", "after-verify", "before-replace" }, step =>
        {
            string real = NewFolder("disk-" + step), link = Path.Combine(Root, "link-" + step); Make(real);
            void Connect() { using var command = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{real}\"") { CreateNoWindow = true, RedirectStandardOutput = true, UseShellExecute = false })!; command.WaitForExit(); Check(Directory.Exists(link), "The junction was not made"); }
            Connect();
            string file = Path.Combine(link, "Demo.kdbx"); byte[] before = File.ReadAllBytes(file); bool pull = true;
            using var vault = VaultSession.Open(file, Crash.Password, new AtomicVaultFile(stage => { if (pull && stage == step) Directory.Delete(link); }, busyWait: TimeSpan.FromMilliseconds(200)));
            var changes = new VaultChanges { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "new" }] };
            int version = vault.Version;
            try { Save(vault, changes); throw new Exception("Saved to a disk that is not there, " + step); }
            catch (SaveException ex) { Check(ex.Reason == SaveFailure.Unavailable, $"{step}: the reason is {ex.Reason}: {ex.InnerException?.Message}"); }
            Check(vault.Version == version && vault.GetItem(vault.Items[0].Id).Login == "4" && before.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(real, "Demo.kdbx"))), step + ": something changed");
            pull = false; Connect();
            Save(vault, changes);
            Check(LoginIn(file) == "new", step + ": the next save");
            Directory.Delete(link);
        });
    }

    public static void Damaged(int bodyPlaces)
    {
        string folder = NewFolder("damaged-" + bodyPlaces); byte[] good = Samples.All.First(s => s.Name.EndsWith("-full", StringComparison.Ordinal)).Bytes;
        // The header is public and short, every byte of it counts; of the encrypted body some places in every part.
        int header = 0; using (var reader = new BinaryReader(new MemoryStream(good))) { reader.ReadBytes(12); while (true) { byte field = reader.ReadByte(); reader.ReadBytes(reader.ReadInt32()); if (field == 0) break; } header = (int)reader.BaseStream.Position; }
        var random = new Random(3);
        var places = Enumerable.Range(0, header + 64).Where(n => bodyPlaces > 100 || n % 5 == 0).Concat(Enumerable.Range(0, bodyPlaces).Select(n => header + 64 + (int)((long)(good.Length - header - 65) * n / bodyPlaces))).Append(good.Length - 1).ToList();
        int refused = 0;
        void Try(string what, byte[] bad)
        {
            string file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".kdbx"); File.WriteAllBytes(file, bad);
            try { VaultSession.Open(file, Samples.Password).Dispose(); throw new Exception("A damaged file opened: " + what); }
            catch (VaultException) { Interlocked.Increment(ref refused); }
            Check(bad.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "A damaged file was written: " + what);
            File.Delete(file);
        }
        var limit = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        Parallel.ForEach(places, limit, place => { byte[] bad = [.. good]; bad[place] ^= (byte)(1 << (place % 8)); Try("byte " + place, bad); });
        int[] lengths = [0, 1, 12, header - 1, header, header + 32, header + 64, header + 65, good.Length / 3, good.Length - 37, good.Length - 36, good.Length - 1];
        Parallel.ForEach(lengths, limit, length => Try("cut at " + length, good[..length]));
        // Parts that a failing disk gives back as zeros, two exchanged blocks, bytes after the end.
        foreach (int at in new[] { header + 200, good.Length / 2, good.Length - 4096 }) { byte[] bad = [.. good]; Array.Clear(bad, at, 512); Try("zeros at " + at, bad); }
        byte[] swapped = [.. good]; good.AsSpan(header + 1000, 512).CopyTo(swapped.AsSpan(header + 3000)); good.AsSpan(header + 3000, 512).CopyTo(swapped.AsSpan(header + 1000)); Try("two exchanged blocks", swapped);
        Try("only zeros", new byte[good.Length]);
        Console.WriteLine($"  {refused} kinds of damage, all refused");
    }

    private static void CopyFails()
    {
        string home = NewFolder("copy-home"), disk = NewFolder("copy-disk"), file = Make(home);
        using var vault = VaultSession.Open(file, Crash.Password);
        var copy = VaultCopying.Write(new VaultCopy(file, disk), vault.Image);
        byte[] former = File.ReadAllBytes(Path.Combine(disk, copy.Name));
        Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "new" }] });
        byte[] main = File.ReadAllBytes(file);
        foreach (string step in new[] { "copy-write", "copy-piece", "copy-verify", "copy-replace" })
        {
            try { VaultCopying.Write(copy, vault.Image, writer: new AtomicVaultFile(stage => { if (stage == step) throw new IOException("Synthetic", unchecked((int)0x80070070)); }, busyWait: TimeSpan.Zero)); throw new Exception("Not reported: " + step); }
            catch (SaveException ex) { Check(ex.Reason == SaveFailure.DiskFull, step + ": " + ex.Reason); }
            Check(Names(disk) == "Demo.kdbx" && former.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(disk, "Demo.kdbx"))) && main.AsSpan().SequenceEqual(File.ReadAllBytes(file)), step + ": " + Names(disk));
        }
        copy = VaultCopying.Write(copy, vault.Image);
        Check(LoginIn(Path.Combine(disk, copy.Name)) == "new" && Names(disk) == "Demo.kdbx", "The copy after the failures: " + Names(disk));
    }
}
