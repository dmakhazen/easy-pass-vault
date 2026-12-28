using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>Files with a basket in former versions of the program and in another one, and a vault that came with a recycle bin of its own.</summary>
internal static class BasketFileTests
{
    private static readonly SaveOptions Week = new() { Basket = new(7, Chosen: true) };

    public static void All()
    {
        Test("basket: a recycle bin of another program is shown, never deleted by time, and nothing of it is lost", () =>
        {
            string file = Path.Combine(NewFolder("bin-foreign"), "Foreign.kdbx");
            File.WriteAllBytes(file, Samples.Foreign());
            var before = RawDump.Of(File.ReadAllBytes(file), Samples.Password);
            using (var vault = VaultSession.Open(file, Samples.Password))
            {
                var there = vault.Basket.Single();
                Check(there is { DeletedAt: null, Item: { Title: "Удалённая в корзину", FolderId: "" } } && vault.DaysLeft(there, new(7, true)) is null, "An item of another program has a date");
                Check(vault.Items.All(item => item.Title != "Удалённая в корзину") && vault.Folders.All(folder => folder.DisplayName != "Корзина") && vault.Codes.Count == 0, "The bin is an ordinary folder");
                var own = vault.Items.First(item => item.Title == "В корне");
                vault.SaveChanges(new() { DeletedItems = [own.Id] }, Week);
                Check(vault.Basket.Count == 2, "The deleted item is not in the bin that was there");
            }
            using var again = VaultSession.Open(file, Samples.Password);
            Check(again.Basket.Single(item => item.DeletedAt is not null).Item.Title == "В корне", "The date was lost");
            string id = again.Basket.Single(item => item.DeletedAt is not null).Item.Id, stays = again.Basket.Single(item => item.DeletedAt is null).Item.Id;
            var after = RawDump.Of(File.ReadAllBytes(file), Samples.Password);
            None(RawDump.Compare(before, after, key => CompatibilityTests.IsOwnMeta(key) || key.StartsWith($"entry/{id}/", StringComparison.Ordinal) || key.StartsWith("group/", StringComparison.Ordinal) && key.EndsWith("Time", StringComparison.Ordinal) ||
                key == $"entry/{stays}/index" || key.StartsWith("entry/", StringComparison.Ordinal) && key.EndsWith("/index", StringComparison.Ordinal)), "Deleting one entry changed something else");
        });
        Test("basket: former versions of the program open, edit and save the file, and nothing goes away or comes back by itself", () =>
        {
            string cores = Path.GetFullPath(Path.Combine(".artifacts", "old-cores"));
            var old = Directory.Exists(cores) ? Directory.GetDirectories(cores).Where(folder => File.Exists(Path.Combine(folder, "EasyPassVault.Core.dll"))).Order(StringComparer.Ordinal).Select(folder => new OldCore(folder)).ToList() : [];
            if (old.Count == 0) { TestParts.Skip("корзина в прежних версиях, нет .artifacts/old-cores"); return; }
            var failed = new System.Collections.Concurrent.ConcurrentBag<string>();
            Parallel.ForEach(old, new ParallelOptions { MaxDegreeOfParallelism = 6 }, core => { try { Former(core); } catch (Exception ex) { failed.Add(core.Name + ": " + ex.Message); } });
            None(failed, "Former versions");
            Console.WriteLine($"  {old.Count} versions: " + string.Join(" ", old.Select(core => core.Name)) + ". They show the basket as a folder with that name.");
        });
    }

    private static void Former(OldCore core)
    {
        string file = Path.Combine(NewFolder("basket-" + core.Name), "Basket.kdbx");
        string kept = OldCore.NewId(), changed = OldCore.NewId(), taken = OldCore.NewId(), text = OldCore.NewId(), home;
        string[] all = [kept, changed, taken, text];
        Contents before;
        using (var vault = TestVault.Create(file, Samples.Password))
        {
            home = vault.Folders[1].Id;
            VaultItem Entry(string id, string title) => new(id, home, ItemKind.Login, title, "demo", "Fictional-1");
            Save(vault, new() { Items = [Entry(kept, "Останется"), Entry(changed, "Изменят"), Entry(taken, "Вынут"), new(text, home, ItemKind.Text, "demo.txt", Text: "# Раз\nстрока"), Entry(OldCore.NewId(), "Живая")] });
            Save(vault, new() { Items = [vault.GetItem(kept) with { Password = "Fictional-2", Attachments = [new("скан.txt", AttachmentContent.FromBytes([1, 2, 3]))] }, vault.GetItem(text) with { Text = "# Раз\nдругая" }] });
            vault.SaveChanges(new() { DeletedItems = all }, Week);
            before = Contents.Read(vault);
        }
        // Dates in the file have whole seconds, and an edit there is known by its date: it has to come in another second than the last save here.
        for (long second = DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond; DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond == second;) Thread.Sleep(20);
        // What that version shows: the folder is there under its name, and all four entries are in it and nowhere else.
        dynamic former = core.Open(file, Samples.Password);
        string bin = "";
        foreach (dynamic folder in former.Folders) if ((string)folder.Name == "Корзина") bin = folder.Id;
        var inside = new List<string>();
        foreach (dynamic item in former.Items) if ((string)item.FolderId == bin) inside.Add((string)item.Id);
        Check(bin.Length > 0 && inside.Order().SequenceEqual(all.Order()), "The deleted entries are not together in the folder of the basket");
        // The user of that version edits one of them, takes another out and adds an entry of his own.
        OldCore.Patiently(() => former.SaveItem(core.Item(new Item(changed, bin, "Login", "Изменят", "другой", "Fictional-1"))));
        OldCore.Patiently(() => former.SaveItem(core.Item(new Item(taken, home, "Login", "Вынут", "demo", "Fictional-1"))));
        OldCore.Patiently(() => former.SaveItem(core.Item(new Item(OldCore.NewId(), home, "Login", "Новая", "demo", "Fictional-new"))));
        string path = former.FilePath;
        former.Dispose();

        using var now = VaultSession.Open(path, Samples.Password);
        var basket = now.Basket.ToDictionary(item => item.Item.Id);
        Check(basket.Keys.Order().SequenceEqual(new[] { kept, changed, text }.Order()), "The basket has other entries: " + string.Join(", ", basket.Values.Select(item => item.Item.Title)));
        Check(now.Items.Count == 3 && now.Items.Any(item => item.Id == taken && item.FolderId == home), "Present entries: " + string.Join(", ", now.Items.Select(item => item.Title)));
        Check(basket[kept] is { DeletedAt: not null, Days: 7 } && basket[kept].Item.FolderId == home && now.DaysLeft(basket[kept], new(7, true)) == 7 && basket[text].DeletedAt is not null, "An entry nobody touched lost its date or its folder");
        Check(basket[changed].DeletedAt is null, "An entry edited there kept the date of the deletion");
        var after = Contents.Read(now);
        foreach (string id in new[] { kept, text })
            Check(before.Items.Single(item => item.Id == id).Files.Count == after.Items.Single(item => item.Id == id).Files.Count && now.GetHistory(id).Count == 2 && now.GetHistory(id).All(version => version.Item is not null), "The history or the attachments of a deleted entry were lost");
        // Out of the basket and in again elsewhere: the former date does not come to life.
        now.SaveChanges(new() { DeletedItems = [taken] }, Week);
        Check(now.Basket.Single(item => item.Item.Id == taken).DeletedAt is { } at && DateTime.UtcNow - at < TimeSpan.FromMinutes(5), "A second deletion has the date of the first");
    }
}
