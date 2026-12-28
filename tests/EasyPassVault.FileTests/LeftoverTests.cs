using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>What a broken save leaves next to the vault, and files of another vault with a similar name.</summary>
internal static class LeftoverTests
{
    private const string Password = Crash.Password;

    /// <summary>Version 5 with past files 2, 3, 4; the login is the number of the version. Then a save of version 6 is killed.</summary>
    private static string Killed(string folder, string step, int past = 3)
    {
        string file = Path.Combine(folder, "Demo.kdbx");
        foreach (string made in Directory.GetFiles((past > 0 ? WithPastFiles : Alone).Value)) File.Copy(made, Path.Combine(folder, Path.GetFileName(made)));
        using var child = Crash.Start(file, step + (past == 0 ? ":0" : ""));
        Check(child.WaitForExit(60_000) && child.StandardOutput.ReadToEnd().Length == 0, step + ": the process was not killed");
        return file;
    }

    private static string Login(VaultSession vault) => vault.GetItem(vault.Items[0].Id).Login;
    // Made once and copied: every save takes time on purpose.
    private static readonly Lazy<string> WithPastFiles = new(() => Template(3)), Alone = new(() => Template(0));
    private static string Template(int past)
    {
        string folder = NewFolder("template-" + past);
        using var vault = TestVault.Create(Path.Combine(folder, "Demo.kdbx"), Password);
        var item = new VaultItem(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo", "2", "Fictional");
        for (int n = 2; n <= 5; n++) Save(vault, new() { Items = [item with { Login = "" + n }] }, past: past);
        return folder;
    }

    private static string LoginIn(string file) { using var vault = VaultSession.Open(file, Password); return Login(vault); }
    private static void Edit(VaultSession vault, string login, int past = 3, bool inName = false) => Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = login }] }, inName, past);
    private static int Temporary(string folder) => Directory.GetFiles(folder, "*.tmp").Length;
    private static Dictionary<string, byte[]> Contents(string folder) => Directory.GetFiles(folder).ToDictionary(name => name, File.ReadAllBytes);
    private static bool StillThere(string folder, byte[] bytes) => Directory.GetFiles(folder, "*.kdbx").Any(name => new FileInfo(name).Length == bytes.Length && File.ReadAllBytes(name).AsSpan().SequenceEqual(bytes));
    private static void SetWriter(VaultSession vault, AtomicVaultFile writer) => typeof(VaultSession).GetField("writer", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vault, writer);
    private static void Together(params Action[] parts) => Parallel.ForEach(parts, new ParallelOptions { MaxDegreeOfParallelism = 8 }, part => part());

    /// <summary>For <see cref="Crash.Child"/>: the user has chosen the newest file, and the process is killed at the given rename.</summary>
    public static void KillWhileFinishing(string file, int rename)
    {
        var found = VaultSession.OpenPast(file, Password, 0); int n = 0;
        SetWriter(found[0], new AtomicVaultFile(stage => { if (stage == "before-rename-leftover" && ++n == rename) { Process.GetCurrentProcess().Kill(); Thread.Sleep(Timeout.Infinite); } }));
        found[0].FinishReplacement(); Console.WriteLine("not killed");
    }

    public static void All()
    {
        Test("unfinished replacement: the contents without a main name are found, offered and get the name back", () => Together(
            [.. new[] { 0, 1, 2 }.SelectMany(choice => new[] { 3, 0 }.Select(past => (Action)(() => Unfinished(choice, past)))), .. new[] { 1, 2 }.Select(n => (Action)(() => KilledAgain(n)))]));
        Test("leftovers: after a broken save the next complete one removes them, and only them", () => Together(
            [.. new[] { "after-flush", "after-verify", "before-replace", "before-keep", "before-delete-old" }.SelectMany(step => new[] { 3, 0 }.Where(past => past > 0 || !step.StartsWith("before-delete") && step != "before-keep").Select(past => (Action)(() => Cleaned(step, past)))),
             () => Cleaned("before-delete-aside", 0), .. new[] { "after-flush", "after-verify", "before-replace", "halfway", "before-keep", "before-rename-leftover" }.Select(step => (Action)(() => KilledTwice(step))), Fragments, Strangers, Held, FailedSave, InNames]));
        Test("the first opening in a process by several threads at once: every whole file opens", FirstOpening);
        Test("similar names: another vault is not taken for a version of this one", () => Together(OtherIsDamagedNeighbour, KnownByPastFiles, Numbered, OtherPasswordNextToIt, HealthyOther, NameTaken, StillAsksAboutADamagedOne));
    }

    // ----- Windows was stopped between the two renames -----

    private static void Unfinished(int choice, int past)
    {
        string what = $"choice {choice}, past files {past}", folder = NewFolder($"unfinished-{choice}-{past}"), file = Killed(folder, "halfway", past);
        var before = Contents(folder);
        Check(!File.Exists(file) && Temporary(folder) == 2 && VaultSession.HasUnfinishedSave(file), what + ": the replacement was not broken off: " + Names(folder));
        try { VaultSession.Open(file, Password).Dispose(); throw new Exception(what + ": opened without a file"); } catch (Exception ex) when (VaultSession.MayBeDamaged(ex)) { }
        Check(VaultSession.OpenPast(file, "Wrong-fictional-password", 5).Count == 0, what + ": a wrong password opened something");
        var found = VaultSession.OpenPast(file, Password, 5);
        Check(found.Select(vault => vault.Version + "=" + Login(vault)).SequenceEqual(past > 0 ? ["6=new", "5=5", "4=4", "3=3", "2=2"] : ["6=new", "5=5"]), $"{what}: offered {string.Join(" ", found.Select(vault => vault.Version + "=" + Login(vault)))}");
        Check(Names(folder) == string.Join(" ", before.Keys.Select(Path.GetFileName).Order(StringComparer.Ordinal)) && before.All(pair => pair.Value.AsSpan().SequenceEqual(File.ReadAllBytes(pair.Key))), what + ": looking changed files");
        if (choice >= found.Count) { foreach (var session in found) session.Dispose(); return; }
        using var open = found[choice]; foreach (var session in found.Where(session => session != open)) session.Dispose();
        int version = open.Version; string login = Login(open);
        bool finished = open.FinishReplacement();
        Check(finished == choice < 2 && (!finished || open.FilePath == file && LoginIn(file) == login && open.DamagedMain is null && Temporary(folder) == 0), $"{what}: the name was not given back: {open.FilePath}; {Names(folder)}");
        Check(!finished || open.FindMain() is null, what + ": the file with its name back is taken for a past one");
        Edit(open, "after", past);
        Check(open.FilePath == file && LoginIn(file) == "after" && open.Version > version && Temporary(folder) == 0, $"{what}: the next save: V{open.Version}, {Names(folder)}");
        // Both files of the broken save are real versions: neither is lost, except the one that was replaced now with past files turned off.
        foreach (var (name, bytes) in before.Where(pair => pair.Key.EndsWith(".tmp")))
        {
            bool chosen = login == (name.EndsWith(".old.tmp") ? "5" : "new");
            Check(StillThere(folder, bytes) == (past > 0 || !chosen), $"{what}: the contents of {Path.GetFileName(name)}, chosen {chosen}: {Names(folder)}");
        }
        for (int n = 0; n < 3; n++) Edit(open, "more" + n, past);
        using var again = VaultSession.Open(file, Password);
        Check(Login(again) == "more2" && again.FindMain() is null, what + ": after more saves");
    }

    private static void KilledAgain(int rename)
    {
        string folder = NewFolder("unfinished-again-" + rename), file = Killed(folder, "halfway"); var before = Contents(folder);
        using (var child = Crash.Start(file, "finish:" + rename)) Check(child.WaitForExit(60_000) && child.StandardOutput.ReadToEnd().Length == 0, "Not killed at rename " + rename);
        foreach (var bytes in before.Values) Check(Directory.GetFiles(folder).Any(name => File.ReadAllBytes(name).AsSpan().SequenceEqual(bytes)), $"Killed at rename {rename}: contents are gone: {Names(folder)}");
        Check(File.Exists(file) == (rename == 2), "The main name after rename " + rename);
        if (rename == 1) { var found = VaultSession.OpenPast(file, Password, 0); using var open = found[0]; Check(open.Version == 6 && open.FinishReplacement(), "The second attempt"); foreach (var session in found.Skip(1)) session.Dispose(); Edit(open, "after"); }
        else { using var open = VaultSession.Open(file, Password); Check(Login(open) == "new" && open.FindMain() is null, "After the first rename"); Edit(open, "after"); }
        Check(LoginIn(file) == "after" && Temporary(folder) == 0 && File.Exists(Path.Combine(folder, "Demo_v5.kdbx")) && LoginIn(Path.Combine(folder, "Demo_v5.kdbx")) == "5", "After all: " + Names(folder));
    }

    // ----- Temporary files stay after a kill -----

    private static void Cleaned(string step, int past)
    {
        string what = $"{step}, past files {past}", folder = NewFolder($"cleaned-{step}-{past}"), file = Killed(folder, step, past); var before = Contents(folder);
        int left = Temporary(folder); Check(left == (step == "before-delete-old" ? 0 : 1), $"{what}: {left} temporary files after the kill");
        using (var vault = VaultSession.Open(file, Password))
        {
            Check(vault.FindMain() is null && Temporary(folder) == left, what + ": opening touched the leftovers");
            Edit(vault, "after", past);
        }
        if (left == 1 && step != "before-keep" && step != "before-delete-aside")
        {
            // Whole, never put in place: its edits are nowhere else. It is a past file now, or stays as it is when they are off.
            byte[] unsaved = before.Single(pair => pair.Key.EndsWith(".tmp")).Value;
            using var vault = VaultSession.Open(file, Password);
            Check(vault.Version == 7 && LoginIn(file) == "after", $"{what}: the number of a broken save was used again: V{vault.Version}");
            if (past == 0)
            {
                for (int n = 0; n < 3; n++) Edit(vault, "off" + n, past: 0);
                Check(Directory.GetFiles(folder).Length == 2 && Directory.GetFiles(folder, "*.tmp").Any(name => File.ReadAllBytes(name).AsSpan().SequenceEqual(unsaved)), $"{what}: deleted without a word: {Names(folder)}");
                Edit(vault, "on"); // Past files are turned on again: it becomes one of them.
            }
            else Check(vault.PastFiles.Any(copy => copy is { Version: 6, Name: "Demo_v6.kdbx" }) && LoginIn(Path.Combine(folder, "Demo_v6.kdbx")) == "new", $"{what}: not in the list of the past files: {Names(folder)}");
            Check(StillThere(folder, unsaved) && Temporary(folder) == 0, $"{what}: the unsaved version is gone: {Names(folder)}");
            if (past == 0) return;
        }
        Check(LoginIn(file) == "after" && Temporary(folder) == 0 && Directory.GetFiles(folder, "*.epv-lock").Length == 0, $"{what}: left after the next save: {Names(folder)}");
        // The previous contents that did not get their name are the past file of version 5 now, and are counted like the others.
        if (step == "before-keep") Check(LoginIn(Path.Combine(folder, "Demo_v5.kdbx")) == "5", what + ": the past file 5 is missing: " + Names(folder));
        Check(Directory.GetFiles(folder).Length == past + 1, $"{what}: the number of files: {Names(folder)}");
    }

    /// <summary>The save after a broken one is broken off too, at every step: nothing whole is lost.</summary>
    private static void KilledTwice(string step)
    {
        string folder = NewFolder("twice-" + step), file = Killed(folder, "after-flush"); var before = Contents(folder); byte[] unsaved = before.Single(pair => pair.Key.EndsWith(".tmp")).Value, main = before[file];
        using (var child = Crash.Start(file, step)) Check(child.WaitForExit(60_000) && child.StandardOutput.ReadToEnd().Length == 0, step + ": not killed the second time");
        var second = Contents(folder).Values.ToList();
        Check(second.Any(bytes => bytes.AsSpan().SequenceEqual(unsaved)) && second.Any(bytes => bytes.AsSpan().SequenceEqual(main)), $"{step}: lost by the second kill: {Names(folder)}");
        byte[][] mine = [.. second.Where(bytes => !before.Values.Any(old => old.AsSpan().SequenceEqual(bytes)))]; // What the second save has written.
        Check(mine.Length == 1, step + ": the second save wrote files: " + mine.Length);
        VaultSession open;
        if (File.Exists(file)) open = VaultSession.Open(file, Password);
        else { var found = VaultSession.OpenPast(file, Password, 0); open = found[0]; foreach (var other in found.Skip(1)) other.Dispose(); Check(open.Version == 7 && open.FinishReplacement(), step + ": the newest is not offered first: V" + open.Version); }
        using (open) { Edit(open, "after"); Check(open.Version == 8, $"{step}: V{open.Version}"); }
        Check(LoginIn(file) == "after" && Temporary(folder) == 0 && StillThere(folder, unsaved) && StillThere(folder, main) && StillThere(folder, mine[0]) && Directory.GetFiles(folder).Length == 4, $"{step}: after the next complete save: {Names(folder)}");
        Check(Directory.GetFiles(folder, "Demo_v*.kdbx").Select(name => VaultVersions.Parse(name).Number).Order().SequenceEqual([5, 6, 7]), $"{step}: the numbers: {Names(folder)}");
    }

    private static string Fake(string folder, string main, byte[] bytes, bool old = false) { string name = Path.Combine(folder, $"{main}.{Guid.NewGuid():N}.tmp" + (old ? ".old.tmp" : "")); File.WriteAllBytes(name, bytes); return name; }

    /// <summary>The power went off while the new file was being written.</summary>
    private static void Fragments()
    {
        string folder = NewFolder("fragments"), file = Killed(folder, "after-flush"); byte[] whole = File.ReadAllBytes(Directory.GetFiles(folder, "*.tmp").Single());
        foreach (int length in new[] { 0, 5, 100, 300, whole.Length / 2, whole.Length - 1 }) Fake(folder, "Demo.kdbx", whole[..length]);
        Fake(folder, "Demo.kdbx", new byte[whole.Length]); byte[] holes = [.. whole]; Array.Clear(holes, 400, 200); Fake(folder, "demo.KDBX", holes);
        using var vault = VaultSession.Open(file, Password); Edit(vault, "after");
        Check(Temporary(folder) == 0 && LoginIn(file) == "after", "Fragments stayed: " + Names(folder));
    }

    /// <summary>Everything that is not surely a remainder of this very vault stays.</summary>
    private static void Strangers()
    {
        string folder = NewFolder("strangers"), file = Killed(folder, "before-write"), other = Path.Combine(folder, "other.kdbx"), locked = Path.Combine(folder, "locked.kdbx");
        using (var vault = TestVault.Create(other, Password)) vault.SaveItem(new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "другое"));
        using (TestVault.Create(locked, "Other-fictional-password")) { }
        byte[] alien = File.ReadAllBytes(other), foreign = File.ReadAllBytes(locked), own = File.ReadAllBytes(file); File.Delete(other); File.Delete(locked);
        string newer; using (var vault = VaultSession.Open(file, Password)) { string copy = Path.Combine(folder, "copy.kdbx"); File.Copy(file, copy); using (var ahead = VaultSession.Open(copy, Password)) for (int n = 0; n < 6; n++) Edit(ahead, "ahead" + n, past: 0); newer = Fake(folder, "Demo.kdbx", File.ReadAllBytes(copy)); File.Delete(copy); }
        byte[] ahead6 = File.ReadAllBytes(newer);
        string[] stay = [Fake(folder, "Demo.kdbx", alien), Fake(folder, "Demo.kdbx", foreign), Fake(folder, "Demo.kdbx", foreign, old: true), Fake(folder, "Demo.kdbx", new byte[50], old: true), Fake(folder, "other.kdbx", alien), Fake(folder, "other.kdbx", alien[..500]),
            Fake(folder, "Demo_v9.kdbx", own), Fake(folder, "Demo.kdbx.bak", own), .. new[] { "Demo.kdbx.tmp", "Demo.tmp", "Demo.kdbx.123.tmp", "Demo.kdbx." + new string('g', 32) + ".tmp" }.Select(name => { string path = Path.Combine(folder, name); File.WriteAllText(path, "чужое"); return path; })];
        var before = stay.ToDictionary(name => name, File.ReadAllBytes);
        using (var vault = VaultSession.Open(file, Password))
        {
            Edit(vault, "a"); Check(!File.Exists(newer) && StillThere(folder, ahead6) && vault.Version > 11, "A much newer version of this vault: V" + vault.Version + " " + Names(folder)); Edit(vault, "b");
            foreach (var (name, bytes) in before) Check(File.Exists(name) && File.ReadAllBytes(name).AsSpan().SequenceEqual(bytes), "Not ours, but gone: " + Path.GetFileName(name));
        }
    }

    private static void Held()
    {
        string folder = NewFolder("held"), file = Killed(folder, "after-flush"), left = Directory.GetFiles(folder, "*.tmp").Single();
        using var vault = VaultSession.Open(file, Password);
        using (File.Open(left, FileMode.Open, FileAccess.Read, FileShare.Read)) Edit(vault, "held");
        Check(File.Exists(left) && LoginIn(file) == "held", "A held leftover");
        // Another copy of the program is saving right now: its file is not a leftover.
        using (new FileStream(Path.Combine(folder, "Demo.epv-lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)) Edit(vault, "busy");
        Check(File.Exists(left) && LoginIn(file) == "busy", "Deleted while another program was saving");
        Edit(vault, "free"); Check(!File.Exists(left), "Not deleted later");
    }

    private static void FailedSave()
    {
        foreach (string step in new[] { "before-write", "after-flush", "after-verify", "before-replace" })
        {
            string folder = NewFolder("failed-" + step), file = Killed(folder, "after-flush"); var before = Contents(folder); bool fail = true;
            using var vault = VaultSession.Open(file, Password, new AtomicVaultFile(stage => { if (fail && stage == step) throw new IOException("Synthetic"); }, busyWait: TimeSpan.Zero));
            try { Edit(vault, "x"); throw new Exception("Not reported"); } catch (SaveException) { }
            Check(before.All(pair => File.Exists(pair.Key) && pair.Value.AsSpan().SequenceEqual(File.ReadAllBytes(pair.Key))) && Directory.GetFiles(folder).Length == before.Count, step + ": a failed save touched the leftovers: " + Names(folder));
        }
        foreach (string step in new[] { "leftover-locks", "before-rename-leftover" }) // Cleaning fails in any way: the save is complete all the same.
        {
            string folder = NewFolder("failed-" + step), file = Killed(folder, "after-flush");
            using var vault = VaultSession.Open(file, Password, new AtomicVaultFile(stage => { if (stage == step) throw new OutOfMemoryException(); }));
            Edit(vault, "saved"); Check(LoginIn(file) == "saved" && vault.Version >= 6 && Temporary(folder) == 1, "A failure after the save was told as a failed save");
        }
    }

    /// <summary>With the version in names every save has a name of its own, and so has what is left of it.</summary>
    private static void InNames()
    {
        string folder = NewFolder("in-names"), file = Path.Combine(folder, "Demo_v1.kdbx");
        using (var vault = TestVault.Create(file, Password)) { vault.SaveChanges(new() { Items = [new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo", "2")] }, new SaveOptions { VersionInName = true, PastFiles = 3 }); file = vault.FilePath; }
        foreach (string step in new[] { "after-flush:names", "before-replace:names" }) using (var child = Crash.Start(file, step)) child.WaitForExit();
        byte[] whole = File.ReadAllBytes(Directory.GetFiles(folder, "Demo_v3.kdbx.*.tmp")[0]); Fake(folder, "Demo_v3.kdbx", whole[..700]); string far = Fake(folder, "Demo_v9.kdbx", whole[..700]);
        Check(Temporary(folder) == 4, "Leftovers with numbers: " + Names(folder));
        using (var vault = VaultSession.Open(file, Password))
        {
            var item = vault.GetItem(vault.Items[0].Id);
            Save(vault, new() { Items = [item with { Login = "two" }, item with { Id = OldCore.NewId() }] }, versionInName: true); // V3 and V4 were never saved: the numbers continue after them, by two until 1.52 and by one later.
            Check(Path.GetFileName(vault.FilePath) == $"Demo_v{vault.Version}.kdbx" && (vault.Version is 5 or 6) && Directory.GetFiles(folder, "*.tmp").SequenceEqual([far]), "After a save with another number: " + Names(folder));
            Check(LoginIn(Path.Combine(folder, "Demo_v3.kdbx")) == "new" && LoginIn(Path.Combine(folder, "Demo_v4.kdbx")) == "new" && new[] { 2, 3, 4 }.All(n => vault.PastFiles.Any(copy => copy.Version == n)), "The unsaved versions with numbers in names: " + Names(folder));
        }
    }

    // ----- Another vault with a similar name -----

    private static string Vault(string folder, string name, string title, string password = Password, int edits = 1, bool inName = false, int past = 3)
    {
        using var vault = TestVault.Create(Path.Combine(folder, name), password); var item = new VaultItem(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, title);
        for (int n = 0; n < edits; n++) Save(vault, new() { Items = [item with { Login = "" + n }] }, inName, past);
        return vault.FilePath;
    }
    private static void Damage(string file) { byte[] bytes = File.ReadAllBytes(file); bytes[bytes.Length / 2] ^= 1; File.WriteAllBytes(file, bytes); }

    private static void OtherIsDamagedNeighbour()
    {
        string folder = NewFolder("similar-unknown"), first = Vault(folder, "wallet.kdbx", "первое", past: 0), second = Vault(folder, "wallet_v2.kdbx", "второе", past: 0); Damage(first); byte[] broken = File.ReadAllBytes(first);
        // Nothing tells whose wallet_v2.kdbx is: it is not hidden, but it is not called a version either, and it saves into itself.
        using var open = VaultSession.OpenPast(first, Password, 2).Single();
        Check(open.MayBeOtherVault && open.DamagedMain is null && open.KnownVersion == 0 && open.FindMain() is null, "Another vault is offered as a version of the damaged one");
        Edit(open, "x"); Check(open.FilePath == second && broken.AsSpan().SequenceEqual(File.ReadAllBytes(first)) && !Names(folder).Contains("damaged"), "It took the place of the damaged one: " + Names(folder));
    }

    private static void KnownByPastFiles()
    {
        string folder = NewFolder("similar-known"), first = Vault(folder, "wallet.kdbx", "первое", edits: 3); Vault(folder, "wallet_v7.kdbx", "второе"); Damage(first);
        var found = VaultSession.OpenPast(first, Password, 4);
        Check(found.Count == 3 && found.All(vault => !vault.MayBeOtherVault && vault.DamagedMain == first && vault.Items.All(item => item.Title == "первое")), "The past files know their vault: " + string.Join(" ", found.Select(vault => Path.GetFileName(vault.FilePath))));
        foreach (var vault in found) vault.Dispose();
    }

    private static void Numbered()
    {
        {   // The damaged one has a number, its neighbour without a number is there with a past file of its own.
            string folder = NewFolder("similar-numbered"), first = Vault(folder, "wallet.kdbx", "первое", edits: 1), second = Vault(folder, "wallet_v8.kdbx", "второе", past: 0); Damage(second);
            var found = VaultSession.OpenPast(second, Password, 0); Check(found.Count == 2 && found.All(vault => vault.MayBeOtherVault), "The neighbour is offered as a version: " + found.Count); foreach (var vault in found) vault.Dispose();
        }
        {   // A series with the version in names: every file names itself, and they are of one vault.
            string folder = NewFolder("similar-series"), main = Vault(folder, "wallet_v1.kdbx", "первое", edits: 3, inName: true); Damage(main);
            var found = VaultSession.OpenPast(main, Password, 0); Check(found.Select(vault => vault.Version).SequenceEqual([3, 2, 1]) && found.All(vault => !vault.MayBeOtherVault && vault.DamagedMain == main), "A series is not recognized: " + string.Join(" ", found.Select(vault => vault.Version + "" + vault.MayBeOtherVault))); foreach (var vault in found) vault.Dispose();
        }
    }

    private static void OtherPasswordNextToIt()
    {
        foreach (string name in new[] { "wallet_v9.kdbx", "wallet_2026-01-01_v9.kdbx" })
        {
            string folder = NewFolder("similar-password-" + name.Length), file = Vault(folder, "wallet_v2.kdbx", "моё", past: 0), other = Vault(folder, name, "чужое", "Other-fictional-password", past: 0); byte[] before = File.ReadAllBytes(other);
            using var vault = VaultSession.Open(file, Password);
            for (int n = 0; n < 3; n++) { Check(vault.FindMain() is null, "A question about a vault with another password"); Edit(vault, "n" + n); Check(vault.FilePath == file && before.AsSpan().SequenceEqual(File.ReadAllBytes(other)), "The name after a save: " + vault.FilePath); }
        }
    }

    private static void HealthyOther()
    {
        string folder = NewFolder("similar-healthy"), file = Vault(folder, "wallet_v2.kdbx", "моё", past: 0); Vault(folder, "wallet_v9.kdbx", "чужое", past: 0);
        using var vault = VaultSession.Open(file, Password); Check(vault.FindMain() is null, "A question about another vault with the same password"); Edit(vault, "x"); Check(vault.FilePath == file, "The name");
    }

    /// <summary>wallet.kdbx was replaced by hand with another vault: a past file of the former one must not take its place without a word.</summary>
    private static void NameTaken()
    {
        string folder = NewFolder("similar-taken"), file = Vault(folder, "wallet.kdbx", "первое", edits: 2), elsewhere = Vault(NewFolder("similar-taken-2"), "wallet.kdbx", "второе"); File.Copy(elsewhere, file, overwrite: true); byte[] taken = File.ReadAllBytes(file);
        string past = Path.Combine(folder, "wallet_v2.kdbx"); using var vault = VaultSession.Open(past, Password);
        Check(vault.FindMain() is null, "Another vault is called the main file of this one"); Edit(vault, "x"); Check(vault.FilePath == past && taken.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "The other vault was replaced");
    }

    /// <summary>What has to stay: a newer file of the series that is really damaged is still asked about, also behind files of others.</summary>
    private static void StillAsksAboutADamagedOne()
    {
        string folder = NewFolder("similar-damaged"), main = Vault(folder, "wallet_v1.kdbx", "моё", edits: 3, inName: true); Damage(main); Vault(folder, "wallet_v9.kdbx", "чужое", "Other-fictional-password", past: 0); Vault(folder, "wallet_v8.kdbx", "чужое 2", past: 0);
        using var vault = VaultSession.Open(Path.Combine(folder, "wallet_v3.kdbx"), Password);
        Check(vault.FindMain() is { State: MainState.Unreadable } found && found.Path == main && vault.KnownVersion == 4, "The damaged main file is not noticed: " + vault.FindMain() + " " + vault.KnownVersion);
    }

    /// <summary>
    /// For a process that has just started: the vault is opened for the very first time, by several threads at the same moment, as when
    /// the past files of a vault with a damaged header are tried. Prints how many did it, and how many engines the library knows then.
    /// </summary>
    public static void OpenCold(string file, string password)
    {
        const int count = 8; int opened = 0; byte[] bytes = File.ReadAllBytes(file); using var together = new Barrier(count);
        var threads = Enumerable.Range(0, count).Select(_ => new Thread(() =>
        {
            together.SignalAndWait();
            try { VaultSession.OpenReadOnly(bytes, "Demo.kdbx", password).Dispose(); Interlocked.Increment(ref opened); } catch (Exception) { }
        })).ToList();
        foreach (var thread in threads) thread.Start(); foreach (var thread in threads) thread.Join();
        Console.WriteLine($"{opened} of {count}, engines {KeePassLib.Cryptography.KeyDerivation.KdfPool.Engines.Count(engine => engine is not null)}");
    }

    private static void FirstOpening()
    {
        string file = Path.Combine(WithPastFiles.Value, "Demo.kdbx");
        for (int n = 0; n < 6; n++)
        {
            using var child = Crash.Start(file, "cold"); string said = child.StandardOutput.ReadToEnd().Trim(); child.WaitForExit();
            Check(said == "8 of 8, engines 3", "The first opening by several threads: " + said);
        }
    }

    // ----- In the window -----

    public static void InWindow(OffscreenWindow window)
    {
        string Texts(DependencyObject parent) { var all = new List<string>(); void Visit(DependencyObject at) { if (at is TextBlock { Visibility: Visibility.Visible } block) all.Add(block.Text); for (int n = 0; n < VisualTreeHelper.GetChildrenCount(at); n++) if (VisualTreeHelper.GetChild(at, n) is var child && child is not UIElement { Visibility: not Visibility.Visible }) Visit(child); } Visit(parent); return string.Join("|", all).Replace("\u200E", ""); }
        List<Button> Buttons(DependencyObject parent) { var all = new List<Button>(); void Visit(DependencyObject at) { if (at is Button button) all.Add(button); for (int n = 0; n < VisualTreeHelper.GetChildrenCount(at); n++) Visit(VisualTreeHelper.GetChild(at, n)); } Visit(parent); return all; }
        string folder = NewFolder("window-unfinished"), file = Killed(folder, "halfway");
        window.Set("layout", new WindowLayout { RecentVaults = RecentVaultList.Empty.Touch(file, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 5) });
        window.Call("UpdateWelcome"); window.Lay(); window.Picture("unfinished-start");
        Check(window.Control<TextBlock>("RecentInfo").Text.StartsWith("сохранение прервалось") && window.Control<FrameworkElement>("RecentPasswordRow").Visibility == Visibility.Visible && window.Control<FrameworkElement>("RecentRemoveButton").Visibility != Visibility.Visible, "The start card: " + window.Control<TextBlock>("RecentInfo").Text);
        Check(!window.Open(file, "Wrong-fictional-password") && window.Errors.Single().Contains("неверный главный пароль"), "A wrong password: " + string.Join(" ", window.Errors)); window.Errors.Clear();
        Check(window.Open(file, Password) && window.Get("session") is null, "The screen did not come");
        window.Lay(); window.Idle(); window.Picture("unfinished-screen"); var pane = window.Control<ScrollViewer>("DamagedPane"); string text = Texts(pane);
        Check(text.Contains("Сохранение файла Demo.kdbx прервалось") && text.Contains("файл не найден") && text.Contains("Данные целы. Откройте последнюю версию, она снова станет файлом Demo.kdbx.") && !text.Contains("не читается") && !text.Contains("овреждён"), "The screen: " + text);
        for (int n = 1; n < 10; n++) { window.Call("SetLanguage", n); window.Lay(); window.Idle(); string other = Texts(pane); Check(!other.Any(c => c is >= 'а' and <= 'я') && other.Contains("Demo.kdbx") && !other.Contains("{0}"), "Not translated: " + n + " " + other); if (n is 1 or 5) window.Picture("unfinished-screen-" + (n == 1 ? "en" : "ar")); }
        window.Call("SetLanguage", 0); window.Lay(); window.Idle();
        var open = Buttons(pane).First(button => button.Content is "Открыть v.6"); open.RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(window.Session.FilePath == file && File.Exists(file) && Temporary(folder) == 0 && window.Control<TextBlock>("Status").Text == "Хранилище открыто", "After the choice: " + Names(folder) + " " + window.Control<TextBlock>("Status").Text);
        window.Call("ShowItem", window.Session.Items[0].Id); window.Type("LoginField", "после обрыва"); Check(window.Save(), "Not saved"); string next = window.Session.FilePath; window.Close(); Check(next == Path.Combine(folder, "Demo_v7.kdbx") && !File.Exists(file) && LoginIn(next) == "после обрыва", "The saved contents: " + Names(folder));

        // One of the two is damaged: the other one is offered. Both are: nothing is called intact, it is the usual screen with the past files.
        foreach (bool inName in new[] { true, false })
        foreach (var (broken, first) in new[] { ("new", "Открыть v.5"), ("old", "Открыть v.6"), ("both", "Открыть v.4") })
        {
            window.Set("layout", inName ? new WindowLayout() : new WindowLayout { VersionInFileName = false }); folder = NewFolder("window-half-" + broken + (inName ? "" : "-plain")); file = Killed(folder, "halfway"); var parts = Directory.GetFiles(folder, "*.tmp");
            foreach (string part in parts.Where(part => broken == "both" || part.EndsWith(".old.tmp") == (broken == "old"))) Damage(part);
            var before = Contents(folder); Check(window.Open(file, Password), broken + ": the screen did not come"); window.Lay(); window.Idle(); if (broken == "both") window.Picture("unfinished-both-damaged"); text = Texts(pane);
            Check(text.Contains("Данные целы") == (broken != "both") && text.Contains("прервалось") == (broken != "both") && text.Contains("Файл Demo.kdbx не найден") == (broken == "both"), broken + ": " + text);
            Check((string)Buttons(pane).First(button => (button.Content as string)?.StartsWith("Открыть v") == true).Content == first, broken + ": offered first: " + text);
            Buttons(pane).First(button => (string?)button.Content == first).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            // The whole part is the main file again, byte for byte; without past files the next save replaces it like any other main file.
            if (broken != "both") Check(before[parts.Single(part => part.EndsWith(".old.tmp") != (broken == "old"))].AsSpan().SequenceEqual(File.ReadAllBytes(file)), $"{broken}: the whole part did not become the main file: {Names(folder)}");
            window.Call("ShowItem", window.Session.Items[0].Id); window.Type("LoginField", "дальше"); Check(window.Save() && (window.Session.FilePath == file) == !inName && LoginIn(window.Session.FilePath) == "дальше", broken + ": the next save: " + Names(folder)); window.Close();
            // What was damaged is not called a copy, and nothing whole is lost.
            foreach (var (name, bytes) in before.Where(pair => pair.Key.EndsWith(".kdbx") && !pair.Key.EndsWith("_v2.kdbx"))) Check(StillThere(folder, bytes), $"{broken}: {Path.GetFileName(name)} is gone: {Names(folder)}");
            foreach (string part in parts.Where(part => inName && broken != "both" && part.EndsWith(".old.tmp") != (broken == "old"))) Check(StillThere(folder, before[part]), $"{broken}: the whole part is gone: {Names(folder)}");
        }

        // Broken off before the replacement: nothing is asked and no screen comes, the unsaved version becomes a past file, the numbers go on after it.
        window.Set("layout", new WindowLayout()); folder = NewFolder("window-unsaved"); file = Killed(folder, "after-verify"); byte[] unsaved = File.ReadAllBytes(Directory.GetFiles(folder, "*.tmp").Single());
        Check(window.Open(file, Password) && window.Session.Version == 5 && window.Session.FilePath == file, "The whole main file does not open as usual");
        window.Call("ShowItem", window.Session.Items[0].Id); window.Type("LoginField", "другое"); Check(window.Save(), "Not saved after a broken save");
        object run = window.Get("saveRun")!; Check(((string)run.GetType().GetProperty("Title")!.GetValue(run)!).EndsWith("v.7") && window.Session.Version == 7 && window.Control<TextBlock>("Status").Text == "Сохранено и проверено: v.7", "The number shown and the number saved differ: " + window.Control<TextBlock>("Status").Text);
        window.Close(); Check(StillThere(folder, unsaved) && Temporary(folder) == 0, "The unsaved version: " + Names(folder));

        folder = NewFolder("window-similar"); file = Vault(folder, "wallet.kdbx", "первое", past: 0); string second = Vault(folder, "wallet_v2.kdbx", "второе", past: 0); Damage(file);
        Check(window.Open(file, Password), "The second screen did not come"); window.Lay(); window.Idle(); window.Picture("similar-screen"); text = Texts(pane);
        Check(text.Contains("возможно, другое хранилище") && text.Contains("Это могут быть другие хранилища") && !text.Contains("пароль верный"), "The screen about a similar name: " + text);
        int languages = 10; var set = window.Get("language"); for (int n = 1; n < languages; n++) { window.Call("SetLanguage", n); window.Lay(); string other = Texts(pane); Check(!other.Any(c => c is >= 'а' and <= 'я'), "Not translated: " + n + " " + other); } window.Call("SetLanguage", set);
        window.Lay(); Buttons(pane).First(button => (button.Content as string)?.StartsWith("Открыть v") == true).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(window.Session.FilePath == second, "Another vault opens as itself"); window.Close();
    }
}
