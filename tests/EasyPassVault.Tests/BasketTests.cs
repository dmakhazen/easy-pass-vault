using System.Reflection;
using EasyPassVault.Core;

/// <summary>The basket in the vault: what goes there whole, what comes back, and that only time counted from a sure date deletes anything.</summary>
internal static class BasketTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void Run(string root, string password)
    {
        Days();
        string file = Path.Combine(root, "basket.kdbx");
        using var vault = TestVault.Create(file, password);
        static string Id(int n) => n.ToString("X32");
        string home = vault.Folders[1].Id, work = vault.Folders[2].Id, top = vault.Folders[0].Id;
        var month = new SaveOptions { Basket = new() };
        void Save(VaultChanges changes, BasketOptions? basket = null) => vault.SaveChanges(changes, basket is null ? month : new SaveOptions { Basket = basket });
        BasketItem In(string id) => vault.Basket.Single(item => item.Item.Id == id);
        bool Live(string id) => vault.Items.Any(item => item.Id == id);
        VaultItem Entry(int n, string folder, string title, string password2 = "Fictional-1") => new(Id(n), folder, ItemKind.Login, title, "demo-user", password2, "https://example.com", "вымысел");
        var paper = new VaultAttachment("скан.txt", AttachmentContent.FromBytes([1, 2, 3, 4]), DateTime.UtcNow);
        Save(new() { Items = [Entry(1, home, "Магазин Demo"), Entry(2, work, "Репозиторий Demo"), new(Id(3), home, ItemKind.Text, "Роутер.txt", Text: "# Роутер\nстрока"), Entry(4, home, "Почта Example")] });
        Save(new() { Items = [vault.GetItem(Id(1)) with { Password = "Fictional-2", Attachments = [paper], Expires = new DateOnly(2027, 5, 6) }, vault.GetItem(Id(3)) with { Text = "# Роутер\nдругая строка" }] });
        var before = vault.GetItem(Id(1)); int versions = vault.GetHistory(Id(1)).Count, version = vault.Version;

        // Deleted: whole in the basket, in nothing else.
        Save(new() { DeletedItems = [Id(1), Id(3)] });
        Check(vault.Version == version + 1 && !Live(Id(1)) && !Live(Id(3)) && vault.Items.Count == 2 && vault.Folders.Count == 4, "Deleted items are still among the present ones, or the basket is a folder");
        Check(vault.Basket.Count == 2 && In(Id(1)) is { Days: 30, DeletedAt: not null } one && one.Item.FolderId == home && vault.DaysLeft(one, new()) == 30, "The basket does not know the item, its folder or its time");
        var kept = vault.GetItem(Id(1));
        Check(kept with { FolderId = home, Modified = before.Modified } == before with { Attachments = kept.Attachments } && kept.Attachments.Single().Content.ReadBytes().SequenceEqual(new byte[] { 1, 2, 3, 4 }) &&
            vault.GetHistory(Id(1)).Count == versions && vault.GetHistory(Id(3)).Count == 2 && vault.GetHistory(Id(1))[0].Item!.Password == "Fictional-1", "The history or the attachments did not go along");
        Check(vault.Journal[^1] is { Action: JournalAction.Deleted, Fields: JournalEntry.ToBasket, Target: JournalTarget.File } && vault.Journal[^2].Fields == JournalEntry.ToBasket, "The journal does not tell about the basket");
        var search = vault.SearchFormer().Find(new TextQuery("Роутер", false)); search.Continue(null, default);
        Check(search.Found.Count == 0, "The search finds former versions of what is deleted");
        string export = Path.Combine(root, "basket-export.txt"); vault.ExportText(export); string text = File.ReadAllText(export); File.Delete(export);
        Check(text.Contains("Репозиторий Demo") && !text.Contains("Магазин Demo") && !text.Contains("Роутер"), "Deleted items are in the exported text");

        // Opening changes nothing, saving nothing changes nothing.
        byte[] bytes = File.ReadAllBytes(file);
        using (var again = VaultSession.Open(file, password))
        {
            Check(again.Basket.Count == 2 && again.Items.Count == 2 && again.Basket.All(item => item.DeletedAt is not null && again.DaysLeft(item, new()) == 30), "After reopening the basket is different");
            again.SaveChanges(new(), month);
        }
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), "Opening the vault wrote the file");

        // Back into the folder it was deleted from, with everything; edited in the same save it is one change.
        version = vault.Version;
        Save(new() { ReturnedItems = new Dictionary<string, string> { [Id(1)] = home, [Id(3)] = work }, Items = [vault.GetItem(Id(3)) with { FolderId = work, Title = "Новый роутер.txt" }] });
        Check(vault.Version == version + 1 && vault.Basket.Count == 0 && vault.GetItem(Id(1)) is { Password: "Fictional-2" } back && back.FolderId == home && back.Attachments.Count == 1 && vault.GetHistory(Id(1)).Count == versions, "An item did not come back as it was");
        Check(vault.GetItem(Id(3)) is { Title: "Новый роутер.txt" } moved && moved.FolderId == work && vault.GetHistory(Id(3)).Count == 3, "An item returned with an edit");
        Check(vault.Journal.Any(line => line is { Action: JournalAction.Moved, WasKey: JournalEntry.FromBasket, Title: "Магазин Demo", Folder: "Личное" }), "The journal does not tell about the return");

        // Time. The clock of the test is the mark in the file: it is moved back by days.
        Save(new() { DeletedItems = [Id(1), Id(2), Id(3)] });
        Age(vault, Id(1), 29.9); Age(vault, Id(2), 30.1); Age(vault, Id(3), -400);
        Check(vault.DaysLeft(In(Id(1)), new()) == 1 && vault.DaysLeft(In(Id(2)), new()) == 0 && vault.DaysLeft(In(Id(3)), new()) == 30, "The days left are counted wrong");
        Check(vault.Basket.Count == 3, "Something was deleted without a save");
        version = vault.Version;
        Save(new() { Items = [vault.GetItem(Id(4)) with { Login = "другой" }] });
        Check(vault.Version == version + 1 && vault.Basket.Select(item => item.Item.Id).Order().SequenceEqual([Id(1), Id(3)]), "The save deleted something before its time, something with a date in the future, or left what was due");
        Check(vault.Journal[^1] is { Action: JournalAction.Deleted, Fields: JournalEntry.ByTime, Title: "Репозиторий Demo" } gone && gone.Version == vault.Version, "A deletion by time is not in the journal");
        // The default number does not shorten the time given on another computer; a chosen one does, and "do not keep" leaves it alone.
        Save(new() { ReturnedItems = new Dictionary<string, string> { [Id(1)] = home } }); Save(new() { DeletedItems = [Id(1)] }, new(90, true)); Age(vault, Id(1), 40);
        Check(vault.DaysLeft(In(Id(1)), new()) == 50 && vault.DaysLeft(In(Id(1)), new(30, true)) == 0 && vault.DaysLeft(In(Id(1)), new(0, true)) == 50, "The number of days of another computer");
        Save(new() { Items = [vault.GetItem(Id(4)) with { Login = "ещё" }] }, new(0, true)); Check(vault.Basket.Any(item => item.Item.Id == Id(1)), "\"Do not keep\" deleted what was promised its time");
        // Saving without a word about the basket, as the former calls do, never deletes by time.
        Age(vault, Id(1), 5000); vault.SaveChanges(new() { Items = [vault.GetItem(Id(4)) with { Login = "снова" }] }); Check(vault.Basket.Any(item => item.Item.Id == Id(1)), "A save without a basket setting deleted something");
        // The clock is behind the last save of the file: nothing is due.
        Check(vault.DaysLeft(In(Id(1)), new(30, true), DateTime.UtcNow.AddHours(-1)) == 1 && vault.DaysLeft(In(Id(1)), new(30, true)) == 0, "A clock that was set back deletes");
        // Touched since the deletion by a former version or another program: the mark counts no more.
        Touch(vault, Id(1)); Check(In(Id(1)).DeletedAt is null && vault.DaysLeft(In(Id(1)), new(7, true)) is null, "A changed item kept its date");
        Save(new() { Items = [vault.GetItem(Id(4)) with { Login = "и ещё" }] }, new(7, true)); Check(vault.Basket.Any(item => item.Item.Id == Id(1)), "An item without a sure date was deleted by time");

        // For good: from the basket and at once from a folder. "Do not keep": at once.
        Save(new() { PurgedItems = [Id(1), Id(4)] });
        Check(!Live(Id(4)) && vault.Basket.All(item => item.Item.Id == Id(3)) && vault.Journal[^1].Fields == JournalEntry.ForGood, "Deleting for good left something");
        Save(new() { Items = [Entry(5, home, "Пятая")] }); Save(new() { DeletedItems = [Id(5)] }, new(0, true));
        Check(!Live(Id(5)) && vault.Basket.Count == 1 && vault.Journal[^1] is { Action: JournalAction.Deleted, Fields: "" }, "\"Do not keep\" put something into the basket");

        // The folder is deleted while its item is in the basket; it can go anywhere.
        Save(new() { Folders = [new(Id(50), new("Склад", top))], Items = [Entry(6, Id(50), "Шестая")] }); Save(new() { DeletedItems = [Id(6)], Folders = [new(Id(50), null)] });
        Check(vault.Folders.All(folder => folder.Id != Id(50)) && In(Id(6)).Item.FolderId == Id(50), "A folder emptied into the basket"); Save(new() { ReturnedItems = new Dictionary<string, string> { [Id(6)] = top } });
        Check(vault.GetItem(Id(6)).FolderId == top, "The item did not go to the root");

        // An entry that is also a one-time code: the entry goes, the code stays; codes themselves have no basket.
        vault.SaveChanges(new() { Codes = [new(Id(7), new(Id(7), "Сайт Demo", "demo", OtpKey.Parse("GEZDGNBVGY3TQOJQ")))] });
        Save(new() { Items = [Entry(7, top, "Сайт Demo")] }); Save(new() { DeletedItems = [Id(7)] });
        Check(vault.Codes.Count == 1 && !Live(Id(7)) && vault.Basket.Single(item => item.Item.Title == "Сайт Demo").Item is { } part && part.Id != Id(7) && vault.GetItem(part.Id).Password == "Fictional-1", "An entry with a code lost the code or itself");

        // The one switch.
        vault.HasBasket = false;
        Check(vault.Basket.Count == 0 && vault.Folders.Any(folder => folder.DisplayName == "Корзина") && Live(Id(3)), "Switched off, the content of the basket is out of sight");
        Save(new() { DeletedItems = [Id(6)] }); vault.HasBasket = true;
        Check(!Live(Id(6)) && vault.Basket.All(item => item.Item.Id != Id(6)) && vault.Basket.Any(item => item.Item.Id == Id(3)), "Switched off, something went to the basket or was lost from it");
    }

    private static void Days()
    {
        var at = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var method = typeof(VaultSession).Assembly.GetType("EasyPassVault.Core.VaultBasket")!.GetMethod("DaysLeft")!;
        int? Left(double days, int own, int set, bool chosen) => (int?)method.Invoke(null, [at, own, new BasketOptions(set, chosen), null, at.AddDays(days)]);
        foreach (var (days, left) in new[] { (0.0, 30), (0.5, 30), (1.0, 29), (28.99, 2), (29.0, 1), (29.99, 1), (30.0, 0), (31.0, 0), (-1.0, 30), (-5000.0, 30) }) Check(Left(days, 30, 30, false) == left, $"{days} days: {Left(days, 30, 30, false)} instead of {left}");
        Check(Left(10, 7, 30, false) == 20 && Left(10, 7, 7, true) == 0 && Left(10, 30, 7, true) == 0 && Left(10, 7, 90, true) == 80 && Left(10, 90, 0, true) == 80, "The own number of days and the one of the settings");
    }

    /// <summary>As if the item had been deleted so many days ago. Only in memory, like everything the next save reads.</summary>
    private static void Age(VaultSession vault, string id, double days) => Change(vault, id, (entry, field) =>
    {
        string[] mark = ((string)field.GetType().GetMethod("Get")!.Invoke(field, ["easy-pass-vault:deleted"])!).Split('|');
        var then = DateTime.UtcNow.AddDays(-days); mark[0] = then.ToString("yyyyMMddHHmmss");
        field.GetType().GetMethod("Set", [typeof(string), typeof(string)])!.Invoke(field, ["easy-pass-vault:deleted", string.Join('|', mark)]);
        entry.GetType().GetProperty("LocationChanged")!.SetValue(entry, then);
    });

    private static void Touch(VaultSession vault, string id) => Change(vault, id, (entry, _) => entry.GetType().GetProperty("LastModificationTime")!.SetValue(entry, DateTime.UtcNow.AddSeconds(5)));

    // The next save starts from the encrypted bytes in memory, so the change is written into them as a save would do it.
    private static void Change(VaultSession vault, string id, Action<object, object> change) =>
        vault.GetType().GetMethod("Commit", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(Action<>).MakeGenericType(vault.GetType().GetField("database", BindingFlags.NonPublic | BindingFlags.Instance)!.FieldType)])!
            .Invoke(vault, [Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(vault.GetType().GetField("database", BindingFlags.NonPublic | BindingFlags.Instance)!.FieldType), new Changer(id, change), typeof(Changer).GetMethod("Run")!)]);

    private sealed class Changer(string id, Action<object, object> change)
    {
        public void Run(object db)
        {
            object root = db.GetType().GetProperty("RootGroup")!.GetValue(db)!;
            foreach (object entry in (System.Collections.IEnumerable)root.GetType().GetMethod("GetEntries")!.Invoke(root, [true])!)
                if ((string)entry.GetType().GetProperty("Uuid")!.GetValue(entry)!.GetType().GetMethod("ToHexString")!.Invoke(entry.GetType().GetProperty("Uuid")!.GetValue(entry), null)! == id)
                    change(entry, entry.GetType().GetProperty("CustomData")!.GetValue(entry)!);
        }
    }
}
