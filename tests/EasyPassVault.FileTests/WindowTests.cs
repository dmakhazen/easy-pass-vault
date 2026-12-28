using System.Diagnostics;
using System.Windows.Controls;
using EasyPassVault.Core;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>The way of a user after an update: the old file is opened in the window, looked at, edited, saved, closed, opened again.</summary>
internal static class WindowTests
{
    public static void All() => Test("window: files of 0.18, 0.27 and 1.51 opened, looked through, edited, saved and opened again", () =>
    {
        string folder = NewFolder("window");
        OffscreenWindow.Use(folder, window =>
        {
            // With the settings as they come, and with the version not in the name: then the vault stays one file.
            foreach (bool inName in new[] { true, false })
            foreach (string name in new[] { "0.18-full", "0.27-full", "1.51-full" })
            {
                window.Set("layout", inName ? new WindowLayout() : new WindowLayout { VersionInFileName = false });
                var sample = Samples.All.Single(s => s.Name == name);
                string own = NewFolder("window-" + name + (inName ? "" : "-plain")), file = Path.Combine(own, "Personal.kdbx"); File.WriteAllBytes(file, sample.Bytes);
                Check(window.Open(file, Samples.Password), name + " does not open: " + string.Join(" ", window.Errors));
                bool first = window.Session.CanUpgrade; Check(first == (name != "1.51-full"), name + " is taken for another format"); window.Call("CloseUpdate"); // The question.
                var before = Contents.Read(window.Session);
                // Looking at every item, searching and sorting is not an edit.
                foreach (var item in before.Items) { window.Call("ShowItem", item.Id); window.Lay(); Check(window.Draft!.Id == item.Id && !window.Control<Button>("SaveButton").IsEnabled, $"{name}: looking at «{item.Title}» became an edit"); }
                foreach (string query in new[] { "demo", "Роутер", "" }) { window.Type("Search", query); window.Idle(); }
                Check(!window.Control<Button>("SaveButton").IsEnabled && sample.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)) && Directory.GetFiles(own).Length == 1, name + ": looking changed something");
                // One letter in one field of each item in turn; the rest of what is shown comes back from the fields as it was.
                foreach (var item in before.Items) { window.Call("ShowItem", item.Id); window.Type("TitleField", item.Title + "·"); }
                Check(window.Save(), $"{name}: not saved: " + window.Control<TextBlock>("FailureReason").Text);
                string saved = window.Session.FilePath; window.Close();
                // A v1 stays one file, as 0.27 saves it.
                if (first || !inName) Check(saved == file && Directory.GetFiles(own).Length == 1, name + ": the save left something beside the file, or has another name: " + Names(own));
                else Check(saved == Path.Combine(own, $"Personal_v{before.Version + 1}.kdbx") && Directory.GetFiles(own).Length == 2 && sample.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(own, $"Personal_v{before.Version}.kdbx"))), name + ": the file from before is not kept under its number: " + Names(own));
                Check(window.Open(saved, Samples.Password), name + " does not open after the save");
                Check(window.Session.CanUpgrade == first, name + ": the format changed by itself"); window.Call("CloseUpdate");
                None((before with { Version = first ? window.Session.Version : before.Version + 1, Items = [.. before.Items.Select(item => item with { Title = item.Title + "·" })] }).Compare(Contents.Read(window.Session), history: false), name + " after a save in the window");
                window.Close();
            }
            window.Set("layout", new WindowLayout());
            Corrected(window);
            Check(window.Errors.Count == 0, string.Join("\n", window.Errors));
            LeftoverTests.InWindow(window);
            FormerFileTests.InWindow(window);
        });
    });

    /// <summary>Mistakes of 1.52 that are corrected in 1.53. They stand here, not in a group of their own, because the process has only one window.</summary>
    private static void Corrected(OffscreenWindow window)
    {
        static void Bug(string name, Func<string?> repeat) { if (repeat() is { } wrong) throw new Exception("Again: " + name + ": " + wrong); }
        window.Set("askYesNo", (Func<string, string, bool>)((_, _) => true));
        string Make(string name, out VaultItem a, out VaultItem b, params VaultItem[] more)
        {
            string file = Path.Combine(NewFolder("bug-" + name), "Demo.kdbx");
            using var vault = VaultSession.Create(file, Samples.Password); string home = vault.Folders[1].Id;
            a = new(OldCore.NewId(), home, ItemKind.Login, "А", "login-a", "Fictional-a", "https://a.example.com", "заметка А"); b = new(OldCore.NewId(), home, ItemKind.Login, "Б", "login-b", "Fictional-b", "https://b.example.com", "заметка Б");
            vault.SaveItems([a, b, .. more.Select(item => item with { FolderId = home })]);
            return file;
        }
        Bug("Ctrl+Z after another entry was opened puts the text of the former entry into this one", () =>
        {
            Check(window.Open(Make("undo", out var a, out var b), Samples.Password), "open");
            window.Call("ShowItem", a.Id); window.Lay(); window.Idle(); window.Call("ShowItem", b.Id); window.Lay(); window.Idle();
            var found = new List<string>();
            foreach (string field in new[] { "TitleField", "LoginField", "SiteField", "TextField" }) { var box = window.Control<TextBox>(field); string was = box.Text; if (box.Undo() && box.Text != was) found.Add($"{field}: «{was}» → «{box.Text}»"); }
            bool pending = window.Control<Button>("SaveButton").IsEnabled; string staged = window.Draft!.ToString();
            window.Call("ClearPending"); window.Close();
            return found.Count == 0 ? null : string.Join("; ", found) + $"; it is an unsaved edit now: {pending}, in the draft: {staged[..Math.Min(200, staged.Length)]}";
        });
        Bug("Ctrl+Z after the vault was closed and another one opened shows texts of the closed vault", () =>
        {
            string first = Make("undo-first", out var a, out _), second = Make("undo-second", out var c, out _);
            window.Open(first, Samples.Password); window.Call("ShowItem", a.Id); window.Lay(); window.Close();
            window.Open(second, Samples.Password);
            var box = window.Control<TextBox>("TextField"); bool any = false; string seen = "";
            window.Call("ShowItem", c.Id);
            for (int n = 0; n < 12 && box.CanUndo; n++) { box.Undo(); seen += "«" + box.Text + "» "; any = true; }
            window.Call("ClearPending"); window.Close();
            return any ? "the field went through " + seen : null;
        });
        Bug("restoring a version drops a present attachment over 1 MB that has the same name", () =>
        {
            string file = Make("large", out _, out _); var id = OldCore.NewId();
            using (var vault = VaultSession.Open(file, Samples.Password))
            {
                var item = new VaultItem(id, vault.Folders[1].Id, ItemKind.Login, "Договор") { Attachments = [new("doc.pdf", AttachmentContent.FromBytes(new byte[500_000]))] };
                vault.SaveItem(item); vault.SaveItem(item with { Attachments = [new("doc.pdf", AttachmentContent.FromBytes(new byte[5_000_000]))] });
            }
            window.Open(file, Samples.Password); window.Call("ShowItem", id);
            window.Call("RestoreVersion", window.Session.GetHistory(id)[0]); window.Save();
            var sizes = window.Session.GetHistory(id).Select(version => string.Join(",", version.Item!.Attachments.Select(f => f.Size)) + (version.Skipped.Count > 0 ? " (left out: " + version.Skipped[0].Size + ")" : "")).ToList();
            window.Close();
            return sizes.Any(size => size.Split(' ')[0].Contains("5000000")) ? null : "the 5 MB file is in no version any more: " + string.Join(" | ", sizes);
        });
        Bug("Restore in the history of the vault replaces an unsaved edit without a question", () =>
        {
            string file = Make("restore", out var a, out _); using (var vault = VaultSession.Open(file, Samples.Password)) vault.SaveItem(a with { Text = "вторая" });
            window.Open(file, Samples.Password); window.Call("ShowItem", a.Id); window.Type("TextField", "несохранённая правка"); window.Type("LoginField", "новый логин");
            window.Call("CloseHistory"); window.Call("ShowItem", a.Id); window.Call("RestoreVersion", window.Session.GetHistory(a.Id)[0]); // What the button does.
            string now = window.Draft!.Text + " / " + window.Draft.Login; window.Call("ClearPending"); window.Close();
            return now.Contains("несохранённая") ? null : "the typed text is gone, in the fields: " + now;
        });
        Bug("a replaced attachment of the same name and size is called no difference", () =>
        {
            string file = Make("same", out _, out _); var id = OldCore.NewId();
            using (var vault = VaultSession.Open(file, Samples.Password)) { var item = new VaultItem(id, vault.Folders[1].Id, ItemKind.Login, "Ключ") { Attachments = [new("key.bin", AttachmentContent.FromBytes([1, 2, 3]))] }; vault.SaveItem(item); vault.SaveItem(item with { Attachments = [new("key.bin", AttachmentContent.FromBytes([4, 5, 6]))] }); }
            using var again = VaultSession.Open(file, Samples.Password); var history = again.GetHistory(id);
            window.Open(file, Samples.Password);
            string different = (string)window.Call("DifferentFields", history[0].Item, history[1].Item, false)!; window.Close();
            return different.Length > 0 ? null : "two versions with different files are compared as equal";
        });
        Bug("the calendar of an entry that expires in December 9999 closes the program", () =>
        {
            string file = Make("calendar", out var a, out _); byte[] bytes = File.ReadAllBytes(file); var db = RawDump.Load(bytes, Samples.Password);
            var entry = db.RootGroup.GetEntries(true).Single(e => e.Uuid.ToHexString() == a.Id); entry.Expires = true; entry.ExpiryTime = new DateTime(9999, 12, 20, 0, 0, 0, DateTimeKind.Utc); File.WriteAllBytes(file, RawDump.Save(db));
            window.Open(file, Samples.Password); window.Call("ShowItem", a.Id);
            try { window.Control<Button>("ExpiryCalendar").RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return null; } finally { window.Call("CloseExpiry"); window.Call("ClearPending"); window.Close(); }
        });
        Bug("one entry with all fields emptied stops the save of all the other edits, and it is not told which entry", () =>
        {
            window.Open(Make("empty", out var a, out var b), Samples.Password);
            window.Call("ShowItem", a.Id); window.Type("TextField", "важная правка"); window.Call("ShowItem", b.Id);
            foreach (string field in new[] { "TitleField", "LoginField", "SiteField", "TextField" }) window.Type(field, ""); window.Control<PasswordBox>("PasswordField").Password = "";
            bool saved = window.Save(); string? opened = window.Draft?.Id; string reason = window.Control<TextBlock>("FailureReason").Text; window.Call("CloseSaveFailure"); window.Call("ClearPending"); window.Close();
            return saved || opened == b.Id ? null : "nothing is saved, the reason shown: " + reason;
        });
        Bug("the JSON view of a text with half of a pair closes the program", () => { TextPreview.FromText("{\"a\":\"\\ud83d\"}", json: true); return null; });
        Bug("the window with an attachment stays open after the vault is closed", () =>
        {
            string file = Make("preview", out _, out _); var id = OldCore.NewId();
            using (var vault = VaultSession.Open(file, Samples.Password)) vault.SaveItem(new VaultItem(id, vault.Folders[1].Id, ItemKind.Login, "С файлом") { Attachments = [new("a.txt", AttachmentContent.FromBytes([65, 66]))] });
            window.Open(file, Samples.Password); window.Call("ShowItem", id); window.Lay(); object before = window.Get("showAttachmentWindow")!; int closed = 0;
            window.Set("showAttachmentWindow", (Action<System.Windows.Window>)(shown => shown.Closed += (_, _) => closed++));
            try { window.Call("ShowAttachmentWindow", window.Call("CreateAttachmentPreview", window.Draft!.Attachments[0])); window.Close(); return closed == 1 ? null : "it is still open"; }
            finally { window.Set("showAttachmentWindow", before); }
        });
    }
}

/// <summary>
/// Mistakes of the program that are found and not corrected yet: each one is repeated here. "--known-bugs" tells which are still there.
/// Once a mistake is corrected, its check becomes an ordinary one.
/// </summary>
internal static class KnownBugs
{
    private static void Bug(string name, Func<string?> repeat)
    {
        string? result;
        try { result = repeat(); } catch (Exception ex) { result = "exception " + (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message.Split('\n')[0]; }
        Console.WriteLine((result is null ? "GONE  " : "STILL ") + name + (result is null ? "" : "\n        " + result));
    }

    public static void All()
    {
        Bug("a past file of another vault with the same beginning of the name is offered as a version of this one", () =>
        {
            string own = NewFolder("bug-mixed"), first = Path.Combine(own, "wallet.kdbx"), other = Path.Combine(own, "wallet_v2.kdbx");
            using (var vault = VaultSession.Create(first, Samples.Password)) vault.SaveItem(new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "первое"));
            using (var vault = VaultSession.Create(other, Samples.Password)) vault.SaveItem(new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "второе хранилище"));
            byte[] bytes = File.ReadAllBytes(first); bytes[bytes.Length / 2] ^= 1; File.WriteAllBytes(first, bytes);
            var past = VaultSession.OpenPast(first, Samples.Password, 2); string? found = past.Any(p => p.DamagedMain is not null && p.Items.Any(i => i.Title == "второе хранилище")) ? "wallet_v2.kdbx is another vault and is offered instead of the damaged wallet.kdbx" : null;
            foreach (var session in past) session.Dispose();
            return found;
        });
        Bug("wallet_v2.kdbx next to wallet_v9.kdbx with another password: a question at every save, and Yes gives the vault another name though the setting is off", () =>
        {
            string own = NewFolder("bug-asks"), file = Path.Combine(own, "wallet_v2.kdbx"); using (VaultSession.Create(Path.Combine(own, "wallet_v9.kdbx"), "Other-fictional-password")) { }
            using var vault = VaultSession.Create(file, Samples.Password); var main = vault.FindMain(); if (main is null) return null;
            Save(vault, new() { Items = [new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo")] });
            return $"asked about {Path.GetFileName(main.Path)} ({main.State}); after Yes the open file is {Path.GetFileName(vault.FilePath)}; after No nothing is saved";
        });
        Bug("unfinished files of a killed save stay for ever", () =>
        {
            string own = NewFolder("bug-left"), file = Path.Combine(own, "Demo.kdbx"); using (var vault = VaultSession.Create(file, Crash.Password)) vault.SaveItem(new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo"));
            using (var child = Crash.Start(file, "after-flush")) child.WaitForExit();
            using (var vault = VaultSession.Open(file, Crash.Password)) Save(vault, new() { Items = [vault.GetItem(vault.Items[0].Id) with { Login = "x" }] });
            int left = Directory.GetFiles(own, "*.tmp").Length; return left == 0 ? null : $"{left} encrypted file(s) with the name *.tmp next to the vault after the next complete save";
        });
        Bug("Windows was stopped between the two renames of a replacement: the vault is not found, though both files lie next to it", () =>
        {
            string own = NewFolder("bug-halfway"), file = Path.Combine(own, "Demo.kdbx"); using (var vault = VaultSession.Create(file, Crash.Password)) vault.SaveItem(new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo"));
            using (var child = Crash.Start(file, "halfway")) child.WaitForExit();
            if (File.Exists(file)) return null;
            foreach (string left in Directory.GetFiles(own, "*.tmp")) { string copy = left + ".kdbx"; File.Copy(left, copy); VaultSession.Open(copy, Crash.Password).Dispose(); File.Delete(copy); }
            try { VaultSession.Open(file, Crash.Password).Dispose(); return null; } catch (VaultException) { var past = VaultSession.OpenPast(file, Crash.Password, 0); bool back = past.Count > 0 && past[0].FinishReplacement(); foreach (var session in past) session.Dispose(); return back && File.Exists(file) ? null : "nothing is offered"; } catch (FileNotFoundException) { return "Demo.kdbx is not there; left: " + Names(own) + " (both open)"; }
        });
    }
}

internal static class Perf
{
    public static void All(string[] sizes)
    {
        foreach (string size in sizes.Length > 0 ? sizes : ["3000/0"]) // One for each process: a second window in it is not possible.
        {
            int entries = int.Parse(size.Split('/')[0]), megabytes = int.Parse(size.Split('/')[1]);
            string folder = NewFolder($"perf-{entries}-{megabytes}"), file = Path.Combine(folder, "Demo.kdbx");
            long made = Time(() => LongTests.MakeLarge(file, entries, megabytes));
            using (var vault = VaultSession.Open(file, Samples.Password)) // A history, as after months of use: every tenth item has two former versions.
                for (int n = 0; n < 2; n++) Save(vault, new() { Items = [.. vault.Items.Where((_, k) => k % 10 == 0).Select(item => vault.GetItem(item.Id) with { Title = item.Title + n })] });
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Console.WriteLine($"== {entries} items, {megabytes} MB of attachments, file {new FileInfo(file).Length / 1048576.0:0.0} MB (made in {made} ms)");
            using (var vault = VaultSession.Open(file, Samples.Password))
            {
                var ids = vault.Items.Select(item => item.Id).ToArray();
                Line("core: all items", 5, () => _ = vault.Items); Line("core: one item from the end", 5, () => vault.GetItem(ids[^1])); Line("core: number of versions of one", 5, () => vault.HistoryCount(ids[^1]));
                Line("core: open", 3, () => VaultSession.Open(file, Samples.Password).Dispose()); Line("core: save of one entry", 3, () => Save(vault, new() { Items = [vault.GetItem(ids[^1]) with { Login = "x" + Environment.TickCount64 }] }));
                Line($"core: save of {Math.Min(1000, ids.Length)} entries", 1, () => Save(vault, new() { Items = [.. ids.Take(1000).Select(id => vault.GetItem(id)).Select(item => item with { Site = "s" })] }));
                var steps = new List<(SaveStep, long)>(); var watch = Stopwatch.StartNew(); long peak = 0; bool on = true;
                var meter = Task.Run(() => { while (on) { using var me = Process.GetCurrentProcess(); peak = Math.Max(peak, me.PrivateMemorySize64); Thread.Sleep(10); } });
                vault.SaveChanges(new() { Items = [vault.GetItem(ids[0]) with { Login = "steps" }] }, new SaveOptions { PastFiles = 3, Progress = step => steps.Add((step.Step, watch.ElapsedMilliseconds)) }); long all = watch.ElapsedMilliseconds; on = false; meter.Wait();
                Console.WriteLine($"  the steps of a save: {string.Join(", ", steps.Select(s => $"{s.Item1} from {s.Item2}"))}, end {all} ms; private memory up to {peak / 1048576} MB");
            }
            OffscreenWindow.Use(folder, window =>
            {
                Line("window: open", 1, () => { window.Open(file, Samples.Password); window.Lay(); window.Idle(); });
                var items = window.Session.Items; var logins = items.Where(i => i.Kind == ItemKind.Login).ToArray(); var texts = items.Where(i => i.Kind == ItemKind.Text).ToArray(); int turn = 0;
                Line("window: go to another entry", 8, () => { window.Call("ShowItem", logins[turn++ * 7 % logins.Length].Id); window.Lay(); window.Idle(); });
                Line("window: go to another text", 8, () => { window.Call("ShowItem", texts[turn++ * 7 % texts.Length].Id); window.Lay(); window.Idle(); });
                window.Call("ShowItem", logins[^1].Id); Line("window: a letter in a note, all folders", 10, () => { window.Type("TextField", window.Control<TextBox>("TextField").Text + "x"); window.Lay(); });
                window.Call("SelectFolder", logins[^1].FolderId); window.Call("LoadDraft", window.Session, logins[^1].Id); window.Call("RefreshLists"); window.Call("ShowDraft");
                Line("window: a letter in a note, a folder selected", 10, () => { window.Type("TextField", window.Control<TextBox>("TextField").Text + "x"); window.Lay(); });
                foreach (string part in new[] { "UpdateStatusLine", "UpdateHistoryState", "MarkChangedFields", "UpdateCopyState", "ShowExpiry", "UpdateSaveState", "UpdateFolderActions", "FitTextTools", "UpdateVaultSpace", "RefreshLists", "ShowDraft" })
                    if (window.Has(part)) Line("  part of it: " + part, 5, () => window.Call(part));
                window.Call("ClearPending");
                string word = "сайт 12"; Line("window: a letter in the search", word.Length, () => { window.Type("Search", word[..(turn++ % word.Length + 1)]); window.Lay(); window.Idle(); });
                Line("window: a letter in the search that finds everything", 5, () => { window.Type("Search", turn++ % 2 == 0 ? "e" : "ex"); window.Lay(); window.Idle(); }); window.Type("Search", "");
                Line("window: the history of the vault", 2, () => { window.Call("VaultHistoryClick", null, null); window.Lay(); window.Idle(); window.Call("CloseHistory"); });
                window.Call("ShowItem", logins[0].Id); Line("window: save", 3, () => { window.Type("LoginField", "l" + turn++); if (!window.Save()) throw new Exception("not saved"); });
                Line("window: the same save by the storage alone, in the process with the window", 3, () => Save(window.Session, new() { Items = [window.Session.GetItem(logins[0].Id) with { Login = "c" + turn++ }] }));
                Line("window: looking for the main file", 3, () => window.Session.FindMain());
                window.Close();
            });
        }
    }

    private static long Time(Action action) { var watch = Stopwatch.StartNew(); action(); return watch.ElapsedMilliseconds; }
    private static void Line(string name, int times, Action action)
    {
        var all = Enumerable.Range(0, times).Select(_ => { var watch = Stopwatch.StartNew(); action(); return watch.Elapsed.TotalMilliseconds; }).ToArray();
        Console.WriteLine($"  {name}: {all.Order().ElementAt(all.Length / 2):0.0} ms{(times > 1 ? $" (at most {all.Max():0.0})" : "")}");
    }
}
