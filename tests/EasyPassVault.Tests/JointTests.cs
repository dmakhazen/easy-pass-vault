using EasyPassVault.Core;

/// <summary>Where the parts meet in the vault: the basket and the size, the basket and the previous copies, the basket and one-time codes, the switches of format v1.</summary>
internal static class JointTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void Run(Action<string, Action> test, string root, string password)
    {
        static string Id(int n) => n.ToString("X32");
        static VaultItem Entry(int n, string folder, string title) => new(Id(n), folder, ItemKind.Login, title, "demo-user", "Fictional-1", "https://example.com", "вымысел");

        test("joint: the size of the vault counts the basket as entries, files, attachments and history, not as the rest", () =>
        {
            using var vault = TestVault.Create(Path.Combine(root, "joint-size.kdbx"), password);
            string home = vault.Folders[1].Id;
            var history = new HistoryOptions();
            var paper = new VaultAttachment("скан.bin", AttachmentContent.FromBytes(System.Security.Cryptography.RandomNumberGenerator.GetBytes(300_000)), DateTime.UtcNow);
            vault.SaveChanges(new() { Items = [Entry(1, home, "Магазин Demo") with { Text = new string('з', 20_000), Attachments = [paper] }, Entry(2, home, "Почта Example"), new(Id(3), home, ItemKind.Text, "Роутер.txt", Text: new string('т', 30_000))] }, new() { History = history });
            vault.SaveChanges(new() { Items = [vault.GetItem(Id(3)) with { Text = new string('ф', 30_000) }] }, new() { History = history });
            var before = vault.CountSize().Count();
            vault.SaveChanges(new() { DeletedItems = [Id(1), Id(3)] }, new() { History = history, Basket = new() });
            var after = vault.CountSize().Count();
            Check(vault.Basket.Count == 2 && after.EntryCount == before.EntryCount && after.Files.Count == 1 && after.Files[0].Id == Id(3) && after.FormerVersionCount == before.FormerVersionCount, "What is in the basket is not counted");
            Check(after.Of(SizePart.Attachments) == before.Of(SizePart.Attachments) && after.Attachments.Single().Owners.Single().Id == Id(1), "The attachment in the basket went to another part");
            Check(after.Of(SizePart.Entries) >= before.Of(SizePart.Entries) && after.Of(SizePart.Files) >= before.Of(SizePart.Files) && after.Of(SizePart.History) == before.Of(SizePart.History), "An entry or a file in the basket became smaller");
            Check(after.Of(SizePart.Other) - before.Of(SizePart.Other) is > 0 and < 2500, $"The rest grew by {after.Of(SizePart.Other) - before.Of(SizePart.Other)} bytes: only the group and the journal may");
            // "Delete history" promises a size: the former versions of what is in the basket go too.
            long promised = after.WithoutHistory().Total;
            vault.SaveChanges(new() { ForgetHistory = true }, new() { History = history, Basket = new() });
            Check(vault.FormerVersions == 0 && vault.Basket.Count == 2 && Math.Abs(vault.FileSize - promised) < 1500, $"Without history: {vault.FileSize} bytes instead of {promised}");
        });

        test("joint: what was deleted for good is still in the previous copy, and the copy brings it back", () =>
        {
            string file = Path.Combine(root, "joint-copies.kdbx");
            var kept = new SaveOptions { PastFiles = 3, Basket = new() };
            using (var vault = TestVault.Create(file, password))
            {
                vault.SaveChanges(new() { Items = [Entry(1, vault.Folders[1].Id, "Магазин Demo"), Entry(2, vault.Folders[1].Id, "Почта Example")] }, kept);
                vault.SaveChanges(new() { DeletedItems = [Id(1)] }, kept);
                vault.SaveChanges(new() { PurgedItems = [Id(1)] }, kept);
                Check(vault.Basket.Count == 0 && vault.Items.Count == 1, "The entry was not deleted for good");
            }
            var copies = VaultVersions.List(file, 0).Where(copy => !string.Equals(Path.GetFullPath(copy.Path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)).Select(copy => copy.Path).ToList();
            var opened = copies.Select(path => VaultSession.Open(path, password)).ToList();
            try
            {
                Check(opened.Any(copy => copy.Basket.Any(item => item.Item.Id == Id(1))) && opened.Any(copy => copy.Items.Any(item => item.Id == Id(1))), "No previous copy has the entry: " + string.Join(", ", copies.Select(Path.GetFileName)));
                var with = opened.First(copy => copy.Basket.Any(item => item.Item.Id == Id(1)));
                with.SaveChanges(new() { ReturnedItems = new Dictionary<string, string> { [Id(1)] = with.Folders[1].Id } }, kept with { Main = with.FindMain() });
                Check(with.Items.Count == 2 && with.Basket.Count == 0, "The entry does not come back from the previous copy");
            }
            finally { foreach (var copy in opened) copy.Dispose(); }
            using var again = VaultSession.Open(file, password);
            Check(again.Items.Any(item => item.Id == Id(1)), "The copy did not become the main file");
        });

        test("joint: a code in the basket of another program is not a known one for the import; without the basket it is", () =>
        {
            string file = Path.Combine(root, "joint-codes.kdbx"), code = Id(7);
            using (var vault = TestVault.Create(file, password))
                vault.SaveChanges(new() { Codes = [new(code, new(code, "Банк Demo", "demo-user", OtpKey.Parse("BANKDEMOBANKDEMO")))] });
            using (var raw = new RawVault(file, password))
            {
                // As KeePass deletes an entry.
                var bin = new KeePassLib.PwGroup(true, true, "Recycle Bin", KeePassLib.PwIcon.TrashBin);
                raw.Root.AddGroup(bin, true);
                (raw.Database.RecycleBinEnabled, raw.Database.RecycleBinUuid) = (true, bin.Uuid);
                var entry = raw.Entry(code); entry.ParentGroup.Entries.Remove(entry); bin.AddEntry(entry, true, true);
                raw.Save();
            }
            using var opened = VaultSession.Open(file, password);
            OtpImportState Found()
            {
                var list = new OtpImportList(opened.Codes.Select(one => one.Key).OfType<OtpKey>());
                list.Add(OtpImportReader.ReadText("otpauth://totp/Demo:demo-user?secret=BANKDEMOBANKDEMO&issuer=Demo").All);
                return list.Codes.Single().State;
            }
            Check(opened.Codes.Count == 0 && Found() == OtpImportState.New, "A deleted code hides the one that is imported");
            opened.HasBasket = false;
            Check(opened.Codes.Count == 1 && Found() == OtpImportState.Known, "Without the basket the code is an ordinary one");
        });

        test("joint: format v1 has all switches in one place, and by default everything is on", () =>
        {
            using var vault = TestVault.Create(Path.Combine(root, "joint-v1.kdbx"), password);
            Check(vault.Features == VaultFeatures.All && VaultFeatures.All is { FolderLooks: true, Basket: true, History: true, Codes: true }, "Something is switched off");
            string home = vault.Folders[1].Id;
            vault.Features = VaultFeatures.None;
            vault.SaveChanges(new() { Items = [Entry(1, home, "Магазин Demo")] }, new() { Basket = new() });
            vault.SaveChanges(new() { DeletedItems = [Id(1)], Folders = [new(home, new("Личное", vault.Folders[0].Id, "blue", null))] }, new() { Basket = new() });
            Check(!vault.HasBasket && !vault.HasFolderLooks && vault.Basket.Count == 0 && vault.Items.Count == 0, "A deleted entry stays in a vault without a basket");
            vault.Features = VaultFeatures.All;
            Check(vault.Basket.Count == 0 && vault.Folders.Single(folder => folder.Id == home).Color is null, "The switches did not reach the file");
        });
    }
}
