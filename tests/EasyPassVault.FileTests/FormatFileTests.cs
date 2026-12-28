using EasyPassVault.Core;
using KeePassLib;
using KeePassLib.Security;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>
/// The formats of the vault (window-vault-formats.html): which files are v1 and which v2, that a v1 stays what 0.27 wrote, the update with
/// the former file kept byte for byte, a failure at every step of it, and that a file of a newer format is never written.
/// </summary>
internal static class FormatFileTests
{
    private const string Number = "easy-pass-vault:format";
    // What 0.27 writes itself.
    private static bool IsOld(string key) => !key.Contains("easy-pass-vault:", StringComparison.Ordinal) || key.EndsWith("easy-pass-vault:kind", StringComparison.Ordinal) || key.EndsWith("easy-pass-vault:saved-at", StringComparison.Ordinal) || key.Contains("easy-pass-vault:attachment-added:", StringComparison.Ordinal);
    private static readonly HashSet<string> WithoutNewData = ["0.10", "0.18", "0.22", "0.23", "0.24", "0.27"];
    // 1.42 and 1.43 wrote nothing of their own into a vault without codes and dates: such a file is the same as one of 0.27.
    private static bool IsFirst(Samples.Sample sample) => WithoutNewData.Contains(sample.Program) || sample.Name is "1.42-empty" or "1.43-empty";

    private static byte[] WithNumber(byte[] bytes, string? number)
    {
        var db = RawDump.Load(bytes, Samples.Password);
        try { if (number is null) db.CustomData.Remove(Number); else db.CustomData.Set(Number, number); return RawDump.Save(db); } finally { db.Close(); }
    }

    /// <summary>A vault of KeePass: codes, dates, a history and a full recycle bin of its own, and nothing of ours.</summary>
    private static byte[] KeePass()
    {
        var db = RawDump.Load(Samples.Foreign(), Samples.Password);
        try { db.CustomData.Remove("easy-pass-vault:from-the-future"); return RawDump.Save(db); } finally { db.Close(); }
    }

    private static string Put(string folder, byte[] bytes, string name = "Demo.kdbx") { string file = Path.Combine(NewFolder(folder), name); File.WriteAllBytes(file, bytes); return file; }
    private static byte[] Sample(string name) => Samples.All.Single(sample => sample.Name == name).Bytes;
    private static VaultSession Open(string file, AtomicVaultFile? writer = null) => VaultSession.Open(file, Samples.Password, writer);
    private static bool Same(byte[] a, string file) => a.AsSpan().SequenceEqual(File.ReadAllBytes(file));
    private static VaultChanges Edit(VaultSession vault, string login) => new() { Items = [vault.GetItem(vault.Items.First(item => item.Kind == ItemKind.Login && item.PasswordSet).Id) with { Login = login }] };
    private static readonly SaveOptions Usual = new() { PastFiles = 3, VersionInName = true, Basket = new() };

    public static void All()
    {
        Test("formats: every sample is v1 or v2 by what is in it, and opening writes nothing", () =>
        {
            Parallel.ForEach(Samples.All, new ParallelOptions { MaxDegreeOfParallelism = 4 }, sample =>
            {
                string file = Put("format-of-" + sample.Name, sample.Bytes);
                using var vault = Open(file);
                bool first = IsFirst(sample);
                Check(vault.Format.Number == (first ? 1 : 2) && vault.CanUpgrade == first && !vault.IsNewerFormat && !vault.IsViewOnly && vault.Features == VaultFeatures.Of(vault.Format), $"{sample.Name} is taken for {vault.Format.Name}");
                Check(Same(sample.Bytes, file) && Directory.GetFiles(Path.GetDirectoryName(file)!).Length == 1, sample.Name + ": opening touched the files");
                if (first) return;
                // The number is written by the next save, without a question.
                if (vault.Items.Count == 0) Save(vault, new() { Items = [new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo")] }); else Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "x" }] });
                Check(vault.Format.Number == 2 && RawDump.Of(File.ReadAllBytes(file), Samples.Password)["meta/data/" + Number] == "2", sample.Name + ": the number was not written");
            });
            string created = Path.Combine(NewFolder("format-new"), "New.kdbx"); using (VaultSession.Create(created, Samples.Password)) { }
            Check(RawDump.Of(File.ReadAllBytes(created), Samples.Password)["meta/data/" + Number] == "2", "A new vault is not a v2");
            string keepass = Put("format-keepass", KeePass()); using var other = Open(keepass);
            Check(other.Format.Number == 1 && other.Codes.Count == 0 && other.Items.All(item => item.Expires is null) && other.Items.Any(item => item.Title == "Удалённая в корзину") && other.Folders.Any(folder => folder.LeafName == "Корзина") && other.Basket.Count == 0, "A vault of KeePass is not a v1, or shows what v1 has not");
        });

        Test("formats: a v1 is edited as 0.27 did it, 0.27 reads it, and nothing of ours or of others appears or goes", () =>
        {
            var core = File.Exists(Path.Combine(".artifacts", "old-cores", "0.27", "EasyPassVault.Core.dll")) ? new OldCore(Path.Combine(".artifacts", "old-cores", "0.27")) : null;
            foreach (var (name, bytes) in new[] { ("0.27-full", Sample("0.27-full")), ("0.10-full", Sample("0.10-full")), ("0.27-empty", Sample("0.27-empty")), ("keepass", KeePass()) })
            {
                string file = Put("v1-" + name, bytes), folder = Path.GetDirectoryName(file)!;
                var raw = RawDump.Of(bytes, Samples.Password);
                string added = OldCore.NewId(), edited, moved, deleted = "", madeFolder = OldCore.NewId();
                using (var vault = Open(file))
                {
                    var logins = vault.Items.Where(item => item.Kind == ItemKind.Login).ToList();
                    // Everything the window asks of a save with the usual settings.
                    var changes = new VaultChanges { Items = [new(added, vault.Folders[1].Id, ItemKind.Text, "Новый файл.txt", Text: "вымысел\nстрока")], Folders = [new(madeFolder, new("Новая папка", vault.Folders[0].Id, "blue", "star"))] };
                    edited = moved = "";
                    if (logins.Count > 2)
                    {
                        edited = logins.First(item => item.Title is "Карта" or "Почта Example").Id; moved = logins.First(item => item.Id != edited).Id; deleted = logins.First(item => item.Id != edited && item.Id != moved && item.PasswordSet).Id;
                        changes = changes with { Items = [.. changes.Items, vault.GetItem(edited) with { Login = "новый логин", Password = "Fictional-new" }, vault.GetItem(moved) with { FolderId = madeFolder }], DeletedItems = [deleted] };
                    }
                    vault.SaveChanges(changes, Usual);
                    Check(vault.Format.Number == 1 && vault.CanUpgrade && vault.Version == 1 && vault.FilePath == file && vault.Journal.Count == 0 && vault.PastFiles.Count == 0 && vault.Basket.Count == 0, name + ": the vault is not a v1 any more");
                    Save(vault, new() { Items = [vault.GetItem(added) with { Text = "вымысел\nдругая строка" }] });
                }
                Check(Names(folder) == "Demo.kdbx", name + ": files beside the vault: " + Names(folder));
                var after = RawDump.Of(File.ReadAllBytes(file), Samples.Password);
                None(after.Keys.Where(key => !IsOld(key)).ToList(), name + ": data of the new format in a v1");
                Func<string, bool> expected = key => key == "meta/data/easy-pass-vault:saved-at" || key.StartsWith("entry/" + added, StringComparison.Ordinal) || key.StartsWith("group/" + madeFolder, StringComparison.Ordinal) ||
                    deleted.Length > 0 && (key.StartsWith("entry/" + deleted, StringComparison.Ordinal) || key == "meta/deleted/" + deleted) || key.EndsWith("/index", StringComparison.Ordinal) ||
                    new[] { edited, moved }.Any(id => id.Length > 0 && new[] { "LastModificationTime", "LastAccessTime", "UsageCount", "field/easy-pass-vault:kind" }.Any(end => key == $"entry/{id}/{end}")) ||
                    key == $"entry/{edited}/field/UserName" || key == $"entry/{edited}/field/Password" || new[] { "parent", "LocationChanged", "PreviousParentGroup" }.Any(end => key == $"entry/{moved}/{end}") ||
                    key.StartsWith("group/", StringComparison.Ordinal) && (key.EndsWith("/LastAccessTime", StringComparison.Ordinal) || key.EndsWith("/LastModificationTime", StringComparison.Ordinal) || key.EndsWith("/UsageCount", StringComparison.Ordinal));
                None(RawDump.Compare(raw, after, expected), name + ": something else has changed in the file");
                if (name == "keepass") Check(after.Keys.Count(key => key.Contains("/history/", StringComparison.Ordinal) && key.EndsWith("/field/Password", StringComparison.Ordinal)) == raw.Keys.Count(key => key.Contains("/history/", StringComparison.Ordinal) && key.EndsWith("/field/Password", StringComparison.Ordinal)), "The history of KeePass is another one");
                if (core is null) { TestParts.Skip("формат v1 в версии 0.27, нет .artifacts/old-cores"); continue; }
                using var now = Open(file);
                dynamic old = core.Open(file, Samples.Password);
                None(((Contents)Contents.Read(old)).Compare(Contents.Read(now) with { Items = [.. Contents.Read(now).Items.Select(item => item with { Expires = null })], Codes = [] }, history: false), name + ": 0.27 reads other contents");
                // And back: 0.27 saves it, the file is a v1 as before.
                object item = core.Item(new Item(OldCore.NewId(), now.Folders[1].Id, "Login", "Из 0.27", "demo", "Fictional-27")); OldCore.Patiently(() => old.SaveItem((dynamic)item)); old.Dispose();
                using var again = Open(file); Check(again.Format.Number == 1 && again.Items.Any(one => one.Title == "Из 0.27"), name + ": after 0.27 it is not a v1");
            }
        });

        Test("formats: what v1 cannot hold is refused, not left out", () =>
        {
            string file = Put("v1-refused", Sample("0.27-full")); byte[] before = File.ReadAllBytes(file);
            using var vault = Open(file);
            foreach (var changes in new VaultChanges[] { new() { Codes = [new(OldCore.NewId(), null)] }, new() { ForgetHistory = true }, new() { ReturnedItems = new Dictionary<string, string> { [vault.Items[0].Id] = vault.Folders[1].Id } } })
                try { vault.SaveChanges(changes, Usual); throw new Exception("saved"); } catch (InvalidOperationException) { }
            Check(Same(before, file) && vault.Format.Number == 1, "A refused save touched the file");
        });

        Test("formats: the update keeps the former file byte for byte and saves the edits, the name stays", () =>
        {
            foreach (var (name, bytes) in new[] { ("0.27-full", Sample("0.27-full")), ("keepass", KeePass()) })
            {
                string file = Put("update-" + name, bytes), folder = Path.GetDirectoryName(file)!;
                Contents before; string gone;
                using (var vault = Open(file))
                {
                    before = Contents.Read(vault);
                    gone = vault.Items.First(item => item.Kind == ItemKind.Login && item.Id != Edit(vault, "").Items[0].Id && item.PasswordSet && item.FolderId != vault.Folders.FirstOrDefault(one => one.LeafName == "Корзина")?.Id).Id;
                    var (former, result) = vault.Upgrade(Edit(vault, "с обновлением") with { DeletedItems = [gone] }, Usual);
                    Check(former == Path.Combine(folder, "Demo_format-v1.kdbx") && Same(bytes, former) && result is { NotDeleted: null, NotKept: null }, "The former file is another one: " + former);
                    Check(vault.Format.Number == 2 && !vault.CanUpgrade && vault.Features == VaultFeatures.All && vault.FilePath == file && Names(folder) == "Demo.kdbx Demo_format-v1.kdbx" && vault.PastFiles.Count == 0, name + ": after the update: " + Names(folder));
                    Check(vault.Basket.Any(item => item.Item.Id == gone && item.DeletedAt is not null) && vault.Journal.Count == 2, "The deletion of the same save went past the basket");
                }
                using var after = Open(file);
                Check(after.Format.Number == 2, "The number is not in the file");
                string edited = after.Items.Single(item => item.Login == "с обновлением").Id;
                None((before with { Version = after.Version, Items = [.. before.Items.Select(item => item.Id == edited ? item with { Login = "с обновлением" } : item).Where(item => item.Id != gone)] })
                    .Compare(Contents.Read(after) with { Items = [.. Contents.Read(after).Items.Where(item => item.Id != gone)] , Folders = [.. Contents.Read(after).Folders.Where(one => one.Name != "Корзина" || before.Folders.Any(was => was.Id == one.Id))] }, history: false), name + ": the update lost something");
                // Later saves count and delete past files; the former one is not among them.
                for (int n = 0; n < 6; n++) Save(after, new() { Items = [after.GetItem(edited) with { Login = "n" + n }] });
                Check(Same(bytes, Path.Combine(folder, "Demo_format-v1.kdbx")) && Directory.GetFiles(folder).Length == 5 && VaultVersions.List(file, after.Version).All(one => !one.Path.Contains("format-v1", StringComparison.Ordinal)), "The former file was counted: " + Names(folder));
                // It opens as a vault of its own.
                using var own = Open(Path.Combine(folder, "Demo_format-v1.kdbx")); Check(own.Format.Number == 1 && own.FindMain() is null, "The former file is taken for a past one");
            }
            // An entry with a date set in KeePass, edited while the date was not shown: the date stays, and so do the code and the history.
            string dated = Put("update-dated", KeePass());
            using (var vault = Open(dated))
            {
                var card = vault.GetItem(vault.Items.Single(item => item.Title == "Карта").Id); int former = vault.HistoryCount(card.Id); Check(card.Expires is null && former > 10, "v1 shows the date");
                vault.Upgrade(new() { Items = [card with { Login = "правка" }] }, Usual);
                Check(vault.GetItem(card.Id) is { Login: "правка", Expires: { Year: 2098 } } && vault.HistoryCount(card.Id) == former + 1 - Math.Max(0, former + 1 - 10 > 0 ? 1 : 0), $"The date or the history of KeePass is gone: {vault.GetItem(card.Id).Expires}, {vault.HistoryCount(card.Id)} of {former}");
            }
            // Without edits, and into a name that is taken: nothing is overwritten.
            string taken = Put("update-taken", Sample("0.24-full")), beside = Path.Combine(Path.GetDirectoryName(taken)!, "Demo_format-v1.kdbx"); File.WriteAllText(beside, "чужой файл");
            using (var vault = Open(taken))
            {
                Check(vault.FormerFormatPath.EndsWith("Demo_format-v1 (2).kdbx", StringComparison.Ordinal), "The free name: " + vault.FormerFormatPath);
                var (former, _) = vault.Upgrade(new(), Usual);
                Check(former.EndsWith("Demo_format-v1 (2).kdbx", StringComparison.Ordinal) && Same(Sample("0.24-full"), former) && File.ReadAllText(beside) == "чужой файл" && vault.Format.Number == 2, "The update without edits");
            }
            // Changed on the disk since it was opened: neither the copy nor the new file is written.
            string touched = Put("update-touched", Sample("0.27-full"));
            using (var vault = Open(touched))
            {
                File.WriteAllBytes(touched, Sample("0.24-full"));
                try { vault.Upgrade(new(), Usual); throw new Exception("updated"); } catch (VaultException) { }
                Check(Same(Sample("0.24-full"), touched) && Names(Path.GetDirectoryName(touched)!) == "Demo.kdbx" && vault.Format.Number == 1, "A file changed by another program was updated");
            }
        });

        Test("formats: a v1 put back from an older file does not take the place of the newer copy on another disk", () =>
        {
            string file = Put("copy-first", Sample("0.27-full")), disk = NewFolder("copy-first-disk");
            var copies = VaultCopying.AfterSave(VaultCopyList.Empty, file, file, 1, disk, moved: true);
            using var vault = Open(file);
            void Next(string login) { bool older = VaultCopying.IsOlder(vault, copies.Find(file, disk)); vault.SaveChanges(Edit(vault, login), Usual); copies = VaultCopying.AfterSave(copies, file, file, 1, disk, moved: true, older); copies = copies.With(VaultCopying.Write(copies.Find(file, disk)!, vault.Image)); }
            Next("первая"); Next("вторая"); Check(Names(disk) == "Demo.kdbx" && Same(File.ReadAllBytes(file), Path.Combine(disk, "Demo.kdbx")), "Two saves in v1 made two copies: " + Names(disk));
            byte[] newest = File.ReadAllBytes(file); File.WriteAllBytes(file, Sample("0.27-full")); vault.Dispose();
            using var back = Open(file); Check(VaultCopying.IsOlder(back, copies.Find(file, disk)), "The older file is not noticed");
            back.SaveChanges(Edit(back, "из старого"), Usual); copies = VaultCopying.AfterSave(copies, file, file, 1, disk, moved: true, older: true); VaultCopying.Write(copies.Find(file, disk)!, back.Image);
            Check(Same(newest, Path.Combine(disk, "Demo.kdbx")) && Names(disk) == "Demo (2).kdbx Demo.kdbx", "The newer copy was replaced: " + Names(disk));
        });

        Test("formats: a damaged main file is replaced from a v1 next to it: both stay, in v1 and with the update", () =>
        {
            foreach (bool upgrade in new[] { false, true })
            {
                byte[] sample = Sample("0.27-full"), broken = [.. sample]; broken[^40] ^= 1;
                string file = Put("v1-damaged-" + upgrade, broken), folder = Path.GetDirectoryName(file)!, kept = Path.Combine(folder, "Demo_v3.kdbx"); File.WriteAllBytes(kept, sample);
                var found = VaultSession.OpenPast(file, Samples.Password, 0); Check(found is [{ Format.Number: 1 }] && found[0].DamagedMain == file, "The v1 next to the damaged file was not found: " + found.Count);
                using var vault = found[0]; string wanted = Path.GetFileName(vault.FormerFormatPath); var options = Usual with { VersionInName = false, Main = vault.FindMain() };
                if (upgrade) vault.Upgrade(Edit(vault, "новый"), options); else vault.SaveChanges(Edit(vault, "новый"), options);
                Check(vault.FilePath == file && vault.Format.Number == (upgrade ? 2 : 1), $"Saved as {vault.FilePath}, v{vault.Format.Number}");
                using var again = Open(file); Check(again.Format.Number == vault.Format.Number && again.Items.Any(item => again.GetItem(item.Id).Login == "новый"), "The new main file does not have the edit");
                Check(Same(sample, kept) && Directory.GetFiles(folder).Any(other => Same(broken, other)), "The file next to it or the damaged one is gone: " + Names(folder));
                Check(Directory.GetFiles(folder).Length == (upgrade ? 4 : 3) && (!upgrade || wanted == "Demo_format-v1.kdbx" && Same(sample, Path.Combine(folder, wanted))), "The files: " + Names(folder));
            }
        });

        Test("formats: a failure at every step of the update leaves the former file and the format, the next try works", () =>
        {
            byte[] original = Sample("0.27-full");
            // The first time the step belongs to the copy, the second time to the vault itself.
            foreach (string step in new[] { "before-write", "after-flush", "after-verify", "before-replace" })
                foreach (int time in new[] { 1, 2 })
                {
                    string file = Put($"fault-{step}-{time}", original), folder = Path.GetDirectoryName(file)!; int seen = 0; bool broken = true;
                    using var vault = Open(file, new AtomicVaultFile(stage => { if (broken && stage == step && ++seen == time) throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)); }));
                    var edit = Edit(vault, "правка");
                    try { vault.Upgrade(edit, Usual); throw new Exception("no failure"); } catch (SaveException ex) { Check(ex.Reason == SaveFailure.DiskFull, step + ": " + ex.Reason); }
                    Check(vault.Format.Number == 1 && vault.CanUpgrade && vault.Features == VaultFeatures.None && Same(original, file) && Names(folder) == (time == 1 ? "Demo.kdbx" : "Demo.kdbx Demo_format-v1.kdbx"), $"{step}, {time}: {vault.Format.Name}, {Names(folder)}");
                    if (time == 2) Check(Same(original, Path.Combine(folder, "Demo_format-v1.kdbx")), step + ": the copy is another one");
                    broken = false;
                    vault.Upgrade(edit, Usual);
                    Check(vault.Format.Number == 2 && Names(folder) == "Demo.kdbx Demo_format-v1.kdbx" && Same(original, Path.Combine(folder, "Demo_format-v1.kdbx")) && vault.Items.Any(item => item.Login == "правка"), $"{step}, {time}: the second try: {Names(folder)}");
                }
            // A copy that comes back from the disk otherwise is no copy.
            string wrong = Put("fault-wrong", original);
            using (var vault = Open(wrong, new AtomicVaultFile(stage =>
            {
                if (stage == "after-flush" && Directory.GetFiles(Path.GetDirectoryName(wrong)!, "*.tmp") is [var temp]) { using var spoil = new FileStream(temp, FileMode.Open, FileAccess.Write); spoil.Position = 1000; spoil.WriteByte(0x55); }
            })))
            {
                try { vault.Upgrade(new(), Usual); throw new Exception("updated"); } catch (SaveException ex) { Check(ex.Reason == SaveFailure.NotVerified, "A wrong copy: " + ex.Reason); }
                Check(Same(original, wrong) && Names(Path.GetDirectoryName(wrong)!) == "Demo.kdbx" && vault.Format.Number == 1, "After a wrong copy: " + Names(Path.GetDirectoryName(wrong)!));
            }
        });

        Test("formats: a file of a newer format is shown and never written, renamed, replaced or copied", () =>
        {
            byte[] mine = Sample("1.52-full");
            foreach (var (number, shown) in new (string, int?)[] { ("3", 3), ("999999999", 999999999), ("99999999999", null), ("", null), ("два", null), ("0", null), ("-1", null), ("2.0", null) })
            {
                string file = Put("newer", WithNumber(mine, number)); byte[] bytes = File.ReadAllBytes(file);
                using var vault = Open(file);
                Check(vault.IsNewerFormat && vault.IsViewOnly && !vault.CanUpgrade && vault.NewerFormatNumber == shown && vault.Items.Count > 3 && vault.GetItem(vault.Items.First(item => item.PasswordSet).Id).Password.Length > 0, $"The number «{number}» is not taken for a newer one, or nothing is shown");
                foreach (var way in new Action[]
                {
                    () => vault.SaveChanges(Edit(vault, "x"), Usual), () => vault.SaveChanges(Edit(vault, "x"), Usual with { VersionInName = false }), () => vault.SaveChanges(Edit(vault, "x"), Usual with { Folder = NewFolder("newer-elsewhere") }),
                    () => vault.SaveItem(vault.GetItem(vault.Items[0].Id)), () => vault.DeleteItem(vault.Items[0].Id), () => vault.AddFolder("x"), () => vault.RenameFolder(vault.Folders[1].Id, "x"), () => vault.Upgrade(new(), Usual),
                    () => vault.SaveChanges(new() { ForgetHistory = true }, Usual), () => VaultCopying.Write(new(file, NewFolder("newer-copy")), vault.Image)
                })
                    try { way(); throw new Exception("written"); } catch (VaultException ex) { Check(ex.Message == VaultSession.NewerFormat, ex.Message); }
                Check(!vault.FinishReplacement() && Same(bytes, file) && Names(Path.GetDirectoryName(file)!) == "Demo.kdbx" && Directory.GetFiles(NewFolder("newer-elsewhere")).Length + Directory.GetFiles(NewFolder("newer-copy")).Length == 0, $"«{number}»: a file was written");
            }
            // "1" by itself, for example after the number was put back by hand, does not hide what is in the file.
            using (var back = Open(Put("newer-back", WithNumber(mine, "1")))) Check(back.Format.Number == 2, "A v2 with the number 1 is saved as a v1");

            // A past version is open and the main file is of a newer format: it does not take its place.
            string main = Path.Combine(NewFolder("newer-main"), "Demo.kdbx"), past = Path.Combine(Path.GetDirectoryName(main)!, "Demo_v2.kdbx");
            using (var vault = VaultSession.Create(main, Samples.Password)) for (int n = 0; n < 3; n++) Save(vault, new() { Items = [new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo " + n)] });
            File.WriteAllBytes(main, WithNumber(File.ReadAllBytes(main), "3")); byte[] newer = File.ReadAllBytes(main); string names = Names(Path.GetDirectoryName(main)!);
            using (var vault = Open(past))
            {
                var found = vault.FindMain(); Check(found is { IsNewerFormat: true, State: MainState.Healthy }, "The newer main file was not noticed");
                foreach (bool numbers in new[] { false, true })
                    try { vault.SaveChanges(new() { Items = [new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "x")] }, Usual with { Main = found, VersionInName = numbers }); throw new Exception("written"); } catch (VaultException ex) { Check(ex.Message == VaultSession.NewerFormat, ex.Message); }
                Check(Same(newer, main) && Names(Path.GetDirectoryName(main)!) == names, "The newer main file was touched");
            }
            // The two files of a broken save of a newer version: neither gets another name.
            string half = Path.Combine(NewFolder("newer-half"), "Demo.kdbx"), left = half + "." + Guid.NewGuid().ToString("N") + ".tmp"; File.WriteAllBytes(left, newer); File.WriteAllBytes(left + ".old.tmp", newer);
            var opened = VaultSession.OpenPast(half, Samples.Password, 0); names = Names(Path.GetDirectoryName(half)!);
            Check(opened.Count == 2 && opened.All(one => one.IsNewerFormat && !one.FinishReplacement()) && Names(Path.GetDirectoryName(half)!) == names, "The files of a newer version got other names: " + Names(Path.GetDirectoryName(half)!));
            foreach (var one in opened) one.Dispose();
        });

        // Was "the only file from before the update is deleted by the fourth save" of --known-bugs.
        Test("formats: the only file from before the marks is never deleted, also when an earlier version has put it into the list", () =>
        {
            byte[] original = Sample("1.46-full");
            foreach (bool numbers in new[] { false, true })
            {
                string file = Put("first-" + numbers, original), folder = Path.GetDirectoryName(file)!;
                using var vault = Open(file);
                for (int n = 0; n < 6; n++) { Save(vault, Edit(vault, "n" + n), versionInName: numbers); Check(Directory.GetFiles(folder).Any(name => Same(original, name)), $"After save {n + 1} the file in the former form is gone: {Names(folder)}"); }
                Check(vault.PastFiles.All(past => past.Hash != Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original))) && Directory.GetFiles(folder).Length == 5, "Three past files, the former one and the main one: " + Names(folder));
            }
            if (!Directory.Exists(Path.Combine(".artifacts", "old-cores", "1.52"))) { TestParts.Skip("файл из версии 1.52, нет .artifacts/old-cores"); return; }
            // 1.52 lists the copy of the 0.27 file for deletion; the first save of this version takes it out.
            var core = new OldCore(Path.Combine(".artifacts", "old-cores", "1.52"));
            byte[] first = Sample("0.27-full"); string listed = Put("first-listed", first), beside = Path.GetDirectoryName(listed)!;
            using (dynamic old = core.Open(listed, Samples.Password))
            {
                object options = Activator.CreateInstance(((object)old).GetType().Assembly.GetType("EasyPassVault.Core.SaveOptions")!)!; options.GetType().GetProperty("PastFiles")!.SetValue(options, 3);
                object item = core.Item(new Item(OldCore.NewId(), old.Folders[1].Id, "Login", "Из 1.52", "demo", "Fictional-152"));
                var list = Array.CreateInstance(item.GetType(), 1); list.SetValue(item, 0);
                object changes = Activator.CreateInstance(((object)old).GetType().Assembly.GetType("EasyPassVault.Core.VaultChanges")!)!; changes.GetType().GetProperty("Items")!.SetValue(changes, list);
                old.SaveChanges((dynamic)changes, (dynamic)options);
            }
            using var later = Open(listed);
            Check(later.Format.Number == 2 && later.PastFiles.Count == 1, "1.52 did not list the former file: the test shows nothing");
            for (int n = 0; n < 6; n++) Save(later, Edit(later, "n" + n));
            Check(Directory.GetFiles(beside).Any(name => Same(first, name)) && Directory.GetFiles(beside).Length == 5, "The listed file was deleted: " + Names(beside));
        });
    }
}
