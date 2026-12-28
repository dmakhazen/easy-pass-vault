using System.Diagnostics;
using System.Reflection;
using EasyPassVault.Core;
using KeePassLib;
using KeePassLib.Security;

/// <summary>What takes up the space in the file. The counted parts are checked against real files from which those parts were taken out.</summary>
internal static class VaultSizeTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception("Vault size: " + message); }
    private static byte[] Noise(int seed, int size) { var data = new byte[size]; new Random(seed).NextBytes(data); return data; }
    private static string NewId() => Convert.ToHexString(Guid.NewGuid().ToByteArray());
    private static VaultAttachment File1(string name, byte[] data) => new(name, AttachmentContent.FromBytes(data), DateTime.UtcNow);
    private static VaultSize Count(VaultSession vault)
    {
        var size = vault.CountSize().Count();
        Check(size.Total == vault.FileSize && size.Total == new FileInfo(vault.FilePath).Length, "the total is not the size of the file");
        Check(Enum.GetValues<SizePart>().Sum(size.Of) == size.Total && Enum.GetValues<SizePart>().All(part => size.Of(part) >= 0), "the parts do not add up: " + size);
        return size;
    }

    public static void Run(string root, string password)
    {
        string path = Path.Combine(root, "synthetic-size.kdbx");
        using (var vault = TestVault.Create(path, password))
        {
            var empty = Count(vault);
            Check(empty.Of(SizePart.Other) == empty.Total && empty is { Attachments.Count: 0, Files.Count: 0, EntryCount: 0, FormerVersionCount: 0 }, "an empty vault has something in it");

            // Everything that has a length of its own in the XML: markup, line breaks, other alphabets, empty and long values.
            string home = vault.Folders[1].Id, bank = NewId(), mail = NewId(), notes = NewId(), code = NewId();
            byte[] shared = Noise(1, 700_001);
            VaultItem Bank(string secret) => new(bank, home, ItemKind.Login, "Банк <Demo> & сыновья", "demo@example.test", secret, "https://example.test/?a=1&b=2", "Строка 1\nСтрока \"2\"\r\nСтрока 3\t银行 🏦")
                { Attachments = [File1("договор.pdf", shared), File1("a&b.bin", Noise(2, 3))], Expires = new DateOnly(2027, 5, 6) };
            vault.SaveChanges(new()
            {
                Folders = [new(NewId(), new("Вложенная папка", home))],
                Items = [Bank("one"), new(mail, home, ItemKind.Login, "Почта Example", Text: "") { Attachments = [File1("та же.pdf", shared)] },
                    new(notes, home, ItemKind.Text, "Журнал работ.txt", Text: string.Join('\n', Enumerable.Range(0, 900).Select(n => "Строка сети " + n)))],
                Codes = [new(code, new(code, "Код Example", "demo", OtpKey.Parse("JBSWY3DPEHPK3PXP")))]
            });
            var first = Count(vault);
            Check(first.Attachments.Count == 2 && first.Attachments[0] is { Name: "договор.pdf", Size: > 700_000 and < 700_100 } both && both.Owners.Select(owner => owner.Id).ToHashSet().SetEquals([bank, mail]),
                "equal contents were counted twice or lost an owner");
            Check(first is { EntryCount: 2, Files.Count: 1, FormerVersionCount: 0, FormerAttachmentCount: 0 } && first.Files[0] is { Title: "Журнал работ.txt", Size: > 20_000 }, "entries, files or codes are mixed up: " + first);

            // Former versions: a replaced attachment stays only in the history, a shared one is still a present one.
            vault.SaveItem(vault.GetItem(mail) with { Attachments = [File1("новый.pdf", Noise(3, 90_000))] });
            vault.SaveItem(Bank("two"));
            vault.SaveItem(vault.GetItem(mail) with { Attachments = [] });
            vault.SaveItem(vault.GetItem(notes) with { Text = vault.GetItem(notes).Text + "\nещё строка" });
        }

        // As it is after opening: the values are protected in memory and must stay so.
        using (var vault = VaultSession.Open(path, password))
        {
            byte[] before = File.ReadAllBytes(path);
            var size = Count(vault);
            Check(size.FormerVersionCount == vault.FormerVersions && size is { FormerVersionCount: 4, FormerAttachmentCount: 1, FormerAttachmentBytes: > 90_000 and < 90_100, Attachments.Count: 2 }, "the history: " + size);
            Check(size.Attachments[0].Owners.Count == 1 && size == size with { }, "a former version is an owner of a present attachment");
            var db = (PwDatabase)typeof(VaultSession).GetField("database", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vault)!;
            var plain = typeof(ProtectedString).GetField("m_strPlainText", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Check(db.RootGroup.GetEntries(true).All(entry => !entry.Strings.GetSafe(PwDefs.PasswordField).IsProtected || entry.Strings.GetSafe(PwDefs.PasswordField).IsEmpty || plain.GetValue(entry.Strings.GetSafe(PwDefs.PasswordField)) is null),
                "a password was left without protection in memory");
            Check(File.ReadAllBytes(path).SequenceEqual(before) && vault.IsFileUnchanged() == true, "counting has changed the file");

            // The same file without the history, then without anything but the folders and the codes, written by KeePassLib itself.
            // The encryption is written in blocks of 16 bytes, an empty and a full history element differ by several.
            string stripped = Path.Combine(root, "synthetic-size-stripped.kdbx");
            File.Copy(path, stripped);
            long Without(Action<PwDatabase> remove)
            {
                using (var raw = new RawVault(stripped, password)) { remove(raw.Database); raw.Save(); }
                return new FileInfo(stripped).Length;
            }
            void Near(long counted, long real, string what) => Check(Math.Abs(counted - real) <= 120, $"{what}: counted {counted}, really {real}");
            long noHistory = Without(raw => { foreach (var entry in raw.RootGroup.GetEntries(true)) entry.History.Clear(); });
            Near(size.Of(SizePart.History), size.Total - noHistory, "the history");
            Near(size.WithoutHistory().Total, noHistory, "the vault without the history");
            long noFiles = Without(raw => Take(raw, entry => entry.Strings.ReadSafe("easy-pass-vault:kind") == "text"));
            Near(size.Of(SizePart.Files), noHistory - noFiles, "text files");
            long rest = Without(raw => Take(raw, entry => entry.Strings.ReadSafe("easy-pass-vault:kind") == "login"));
            Near(size.Of(SizePart.Entries) + size.Of(SizePart.Attachments), noFiles - rest, "entries with attachments");
            Near(size.Of(SizePart.Other), rest, "the rest");

            // What the window promises before "Save".
            vault.SaveChanges(new() { ForgetHistory = true });
            Check(Math.Abs(vault.FileSize - size.WithoutHistory().Total) < 1000 && Count(vault).Of(SizePart.History) == 0, $"without the history: promised {size.WithoutHistory().Total}, really {vault.FileSize}");
        }

        // One huge attachment, and the same bytes added a second time in the same session.
        using (var vault = TestVault.Create(Path.Combine(root, "synthetic-size-huge.kdbx"), password))
        {
            byte[] data = Noise(5, 12_000_000);
            vault.SaveItem(new(NewId(), vault.Folders[1].Id, ItemKind.Login, "Роутер") { Attachments = [File1("видео-инструкция.mp4", data)] });
            vault.SaveItem(new(NewId(), vault.Folders[1].Id, ItemKind.Text, "Копия") { Attachments = [File1("видео.mp4", data)] });
            var size = Count(vault);
            Check(size.Attachments.Count == 1 && size.Of(SizePart.Attachments) is > 12_000_000 and < 12_000_100 && size.Of(SizePart.Other) < 12_000, "one huge attachment: " + size);
        }

        // Many small entries with former versions.
        using (var vault = TestVault.Create(Path.Combine(root, "synthetic-size-many.kdbx"), password))
        {
            var items = Enumerable.Range(0, 2000).Select(n => new VaultItem(NewId(), vault.Folders[1 + n % 3].Id, n % 10 == 0 ? ItemKind.Text : ItemKind.Login, "Запись " + n, "demo-" + n, "secret-" + n, Text: "вымысел")).ToList();
            vault.SaveItems(items);
            vault.SaveItems(items.Select(item => item with { Password = item.Password + "!" }).ToList());
            using var opened = VaultSession.Open(vault.FilePath, password);
            var effort = new Effort();
            var size = Count(opened);
            Check(size is { EntryCount: 1800, Files.Count: 200, FormerVersionCount: 2000 } && effort.Under(10_000), "many entries: " + size);
            Console.WriteLine($"Vault size: 2000 items with 2000 former versions were counted in {effort}");
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try { opened.CountSize().Count(cancel.Token); Check(false, "it cannot be cancelled"); } catch (OperationCanceledException) { }
            // The vault is closed while it is still being counted: no exception on the other thread.
            var late = opened.CountSize();
            opened.Dispose();
            Check(late.Count().EntryCount == 1800, "closing the vault broke the count");
        }

        // A file with shorter XML from another program: the texts are fitted into the space that is left.
        var scale = typeof(VaultSizeCount).GetMethod("Scale", BindingFlags.NonPublic | BindingFlags.Static)!;
        double Scale(long room, long texts) => (double)scale.Invoke(null, [room, texts])!;
        Check(Scale(100, 50) == 1 && Scale(50, 100) == 0.5 && Scale(-5, 100) == 0 && Scale(0, 0) == 1, "the scale");
        Console.WriteLine("Vault size: parts add up to the file, shared attachments once, history, promise before saving, huge attachment, many entries, cancelling");

        static void Take(PwDatabase db, Func<PwEntry, bool> which)
        { foreach (var entry in db.RootGroup.GetEntries(true).Where(which).ToList()) entry.ParentGroup.Entries.Remove(entry); }
    }
}
