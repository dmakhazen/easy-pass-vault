using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;
using KeePassLib;
using static EasyPassVault.FileTests.Run;

namespace EasyPassVault.FileTests;

/// <summary>
/// The file an update of the format has kept, "Demo_format-v1.kdbx", when the main file is damaged, was being replaced or is gone: it
/// is offered as the last one, it is never changed by that, and a save writes its contents under the main name.
/// </summary>
internal static class FormerFileTests
{
    private const string Kept = "Demo_format-v1.kdbx";
    private static byte[] V1 => Samples.All.Single(sample => sample.Name == "0.27-full").Bytes;
    private static readonly SaveOptions Usual = new() { PastFiles = 3 };

    private static VaultSession Open(string file) => VaultSession.Open(file, Samples.Password);
    private static bool Same(byte[] a, string file) => File.Exists(file) && a.AsSpan().SequenceEqual(File.ReadAllBytes(file));
    private static bool Holds(string folder, byte[] bytes) => Directory.GetFiles(folder).Any(file => Same(bytes, file));
    private static VaultChanges Edit(VaultSession vault, string login) => new() { Items = [vault.GetItem(First(vault)) with { Login = login }] };
    private static string First(VaultSession vault) => vault.Items.First(item => item.Kind == ItemKind.Login && item.HasPassword).Id;
    private static string LoginIn(string file) { using var vault = Open(file); return vault.GetItem(First(vault)).Login; }
    private static byte[] Damage(string file) { byte[] bytes = File.ReadAllBytes(file); bytes[bytes.Length / 2] ^= 1; File.WriteAllBytes(file, bytes); return bytes; }
    private static byte[] OfAnotherVault(byte[] bytes)
    { var db = RawDump.Load(bytes, Samples.Password); try { db.RootGroup.Uuid = new PwUuid(true); return RawDump.Save(db); } finally { db.Close(); } }

    /// <summary>A vault of 0.27 that was updated here, with as many saves after that as asked.</summary>
    private static string Updated(string name, int saves = 0, bool inName = false, int past = 3)
    {
        string file = Path.Combine(NewFolder(name), "Demo.kdbx"); File.WriteAllBytes(file, V1);
        using var vault = Open(file); vault.Upgrade(new(), Usual);
        for (int n = 1; n <= saves; n++) vault.SaveChanges(Edit(vault, "after " + n), new() { PastFiles = past, VersionInName = inName });
        return vault.FilePath;
    }

    private static List<VaultSession> Found(string file, int known = 0) => [.. VaultSession.OpenPast(file, Samples.Password, known)];
    private static void Close(IEnumerable<VaultSession> all) { foreach (var one in all) one.Dispose(); }
    private static string Told(IEnumerable<VaultSession> all) => string.Join(", ", all.Select(one => Path.GetFileName(one.FilePath) + (one.IsFormerFile ? " former" : "") + (one.MayBeOtherVault ? " perhaps" : "")));

    public static void All()
    {
        Test("former file: found by its name, the last one, by the id of the vault", () =>
        {
            // Right after the update there is nothing else, and the id in the damaged file cannot be read.
            string file = Updated("former-alone"), folder = Path.GetDirectoryName(file)!; Damage(file);
            File.WriteAllText(Path.Combine(folder, "Demo_format-v1 (3).kdbx"), "чужой файл"); File.WriteAllBytes(Path.Combine(folder, "Other_format-v1.kdbx"), V1);
            var found = Found(file); Check(Told(found) == Kept + " former" && found[0].DamagedMain == file && found[0].Format.Number == 1, "Alone: " + Told(found)); Close(found);
            Check(VaultSession.OpenPast(file, "Wrong-fictional-password", 0).Count == 0, "A wrong password opened something");

            // With " (4)" after the name it may be of somebody else, unless it is the same vault as the one with the exact name.
            File.WriteAllBytes(Path.Combine(folder, "Demo_format-v1 (2).kdbx"), V1); File.WriteAllBytes(Path.Combine(folder, "Demo_format-v1 (4).kdbx"), OfAnotherVault(V1));
            found = Found(file); Check(string.Join(", ", Told(found).Split(", ").Order(StringComparer.Ordinal)) == "Demo_format-v1 (2).kdbx former, Demo_format-v1 (4).kdbx former perhaps, " + Kept + " former" && found[^1].MayBeOtherVault, "Several: " + Told(found)); Close(found);

            // Past files written for this name tell whose it is.
            file = Updated("former-known", saves: 2); folder = Path.GetDirectoryName(file)!; Damage(file);
            File.WriteAllBytes(Path.Combine(folder, "Demo_format-v1 (2).kdbx"), V1); File.WriteAllBytes(Path.Combine(folder, "Demo_format-v1 (4).kdbx"), OfAnotherVault(V1));
            found = Found(file); string told = Told(found);
            Check(found.Count(one => one.IsFormerFile) == 2 && found.Count > 2 && !found[0].IsFormerFile && found.TakeLast(2).All(one => one.IsFormerFile && !one.MayBeOtherVault) && !told.Contains("(4)"), "With past files: " + told); Close(found);

            // With the version in names.
            file = Updated("former-numbered", saves: 2, inName: true); Damage(file);
            found = Found(file); Check(Path.GetFileName(file) != "Demo.kdbx" && found[^1].IsFormerFile && !found[^1].MayBeOtherVault && found.Count > 1, "Numbered: " + Path.GetFileName(file) + ": " + Told(found)); Close(found);
            Check(VaultVersions.IsFormerFormat("Demo_2026-11-07_v7_format-v1.kdbx", "Demo_v12.kdbx") && VaultVersions.IsFormerFormat("demo_format-v2 (12).KDBX", "Demo.kdbx") && !VaultVersions.IsFormerFormat("Demo_format-v1.kdbx", "Dem.kdbx")
                && !VaultVersions.IsFormerFormat("Demo_format-v1.kdbx.bak") && !VaultVersions.IsFormerFormat("Demo_format-vx.kdbx") && !VaultVersions.IsFormerFormat("Demo_format-v1_edited.kdbx"), "The names");
        });

        Test("former file: offered when a save was broken off and when the main file is gone", () =>
        {
            foreach (string what in new[] { "broken-off", "both-damaged", "gone" })
            {
                string file = Updated("former-" + what, saves: 1, past: 0), folder = Path.GetDirectoryName(file)!; byte[] main = File.ReadAllBytes(file); File.Delete(file);
                string left = Path.Combine(folder, "Demo.kdbx." + Guid.NewGuid().ToString("N") + ".tmp.old.tmp");
                if (what != "gone") { File.WriteAllBytes(left, main); if (what == "both-damaged") main = Damage(left); }
                Check(VaultSession.IsKeptElsewhere(file) && VaultSession.HasUnfinishedSave(file) == (what != "gone"), what + ": is it known that it can be opened");
                try { Open(file).Dispose(); throw new Exception(what + ": opened without a file"); } catch (Exception ex) when (VaultSession.MayBeDamaged(ex)) { }
                var found = Found(file, 5); Check(Told(found) == (what == "broken-off" ? Path.GetFileName(left) + ", " + Kept + " former" : Kept + " former"), what + ": " + Told(found));
                using var former = found[^1]; Close(found.SkipLast(1)); byte[] kept = File.ReadAllBytes(former.FilePath);
                var state = former.FindMain(); Check(state is { State: MainState.Missing } && state.Path == file, what + ": the main file: " + state);
                former.SaveChanges(Edit(former, "из прежнего"), Usual with { Main = state });
                Check(former.FilePath == file && LoginIn(file) == "из прежнего" && Same(kept, Path.Combine(folder, Kept)), what + ": after the save: " + Names(folder));
                if (what != "gone") Check(Holds(folder, main), what + ": what was left of the broken save is gone: " + Names(folder));
            }
            string none = Path.Combine(NewFolder("former-none"), "Demo.kdbx"); Check(!VaultSession.IsKeptElsewhere(none), "Something is said to be kept in an empty folder"); File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(none)!, "Other_format-v1.kdbx"), V1); Check(!VaultSession.IsKeptElsewhere(none), "The file of another name");
            Check(!VaultSession.IsKeptElsewhere(Path.Combine(Root, "no-such-folder", "Demo.kdbx")), "No folder");
        });

        Test("former file: saved and updated under the main name, it stays byte for byte and is in no list", () =>
        {
            foreach (bool inName in new[] { false, true })
                foreach (bool first in new[] { true, false }) // First a save in v1, or the update at once.
                {
                    string file = Updated($"former-save-{inName}-{first}", saves: 3, inName), folder = Path.GetDirectoryName(file)!, kept = Path.Combine(folder, Kept), what = $"by name {inName}, first a save {first}";
                    int known; using (var vault = Open(file)) known = vault.Version;
                    byte[] damaged = Damage(file); var found = Found(file, known); using var former = found.Single(one => one.IsFormerFile); Close(found.Where(one => one != former));
                    var options = Usual with { VersionInName = inName };
                    if (first)
                    {
                        former.SaveChanges(Edit(former, "в v1"), options with { Main = former.FindMain() });
                        Check(former.Format.Number == 1 && former.CanUpgrade && !former.IsFormerFile && Same(V1, kept) && Holds(folder, damaged) && LoginIn(former.FilePath) == "в v1", $"{what}: after a save in v1: {Names(folder)}");
                        Check(!VaultVersions.IsFormerFormat(former.FilePath) && former.FormerFormatPath != kept, what + ": the next copy would go over the first one: " + former.FormerFormatPath);
                    }
                    else Check(former.FormerFormatPath == kept, what + ": another copy of the same file: " + former.FormerFormatPath);
                    byte[] before = File.ReadAllBytes(former.FilePath); int files = Directory.GetFiles(folder).Length;
                    var (copy, _) = former.Upgrade(Edit(former, "в v2"), options with { Main = former.FindMain() });
                    Check(former.Format.Number == 2 && !former.CanUpgrade && Same(before, copy) && Same(V1, kept) && (copy == kept) == !first && Holds(folder, damaged), $"{what}: after the update: {Path.GetFileName(copy)}; {Names(folder)}");
                    Check(former.FindMain() is null && former.NewerVersionPath is null && LoginIn(former.FilePath) == "в v2" && Directory.GetFiles(folder).Length == files + 1, $"{what}: the open file is not the main one: {Path.GetFileName(former.FilePath)}; {Names(folder)}");
                    if (!first) Check(former.Version == known + 1, $"{what}: V{former.Version} after V{known}");
                    for (int n = 0; n < 4; n++) former.SaveChanges(Edit(former, "дальше " + n), options with { PastFiles = 1 });
                    Check(former.PastFiles.All(past => !VaultVersions.IsFormerFormat(past.Name)) && Same(V1, kept) && Same(before, copy), $"{what}: after more saves: {Names(folder)}; the list: {string.Join(" ", former.PastFiles.Select(past => past.Name))}");
                    using var again = Open(former.FilePath); Check(again.FindMain() is null && again.Format.Number == 2 && again.Version == former.Version, what + ": opened again");
                }
        });

        Test("former file: opened by itself it is never written, the edits go into a file next to it", () =>
        {
            foreach (string way in new[] { "save", "save by name", "update", "folder", "one entry" })
            {
                string folder = NewFolder("kept-" + way.Replace(' ', '-')), file = Path.Combine(folder, Kept), elsewhere = NewFolder("kept-elsewhere-" + way.Replace(' ', '-')); File.WriteAllBytes(file, V1); File.WriteAllText(Path.Combine(folder, "Demo_format-v1_edited.kdbx"), "чужой файл");
                using var vault = Open(file); Check(vault.IsKeptOriginal && !vault.IsFormerFile && vault.FormerFormatPath == file && Path.GetFileName(vault.EditsPath) == "Demo_format-v1_edited (2).kdbx" && vault.FindMain() is null, way + ": " + vault.EditsPath);
                if (way == "update") Check(vault.Upgrade(Edit(vault, "правка"), Usual).FormerFile == file && vault.Format.Number == 2, "The update");
                else if (way == "one entry") vault.SaveItem(vault.GetItem(First(vault)) with { Login = "правка" });
                else vault.SaveChanges(Edit(vault, "правка"), new() { PastFiles = way == "save" ? 0 : 3, VersionInName = way != "save", Folder = way == "folder" ? elsewhere : null, Main = vault.FindMain() });
                string wanted = way == "folder" ? Path.Combine(elsewhere, "Demo_format-v1_edited.kdbx") : Path.Combine(folder, "Demo_format-v1_edited (2).kdbx");
                Check(vault.FilePath == wanted && !vault.IsKeptOriginal && LoginIn(wanted) == "правка" && Same(V1, file) && Directory.GetFiles(folder).Length == (way == "folder" ? 2 : 3), $"{way}: {vault.FilePath}; {Names(folder)}");
                int count = Directory.GetFiles(Path.GetDirectoryName(wanted)!).Length; // From now on it is a file like any other.
                vault.SaveChanges(Edit(vault, "вторая"), new()); Check(vault.FilePath == wanted && LoginIn(wanted) == "вторая" && Same(V1, file) && Directory.GetFiles(Path.GetDirectoryName(wanted)!).Length == count, $"{way}, the second save: {Names(folder)}");
            }
            // A vault of the present format with such a name is the user's own: it is saved as any other.
            string own = Path.Combine(NewFolder("kept-own"), Kept); using (var made = VaultSession.Create(own, Samples.Password)) Check(!made.IsKeptOriginal, "A new vault is taken for a kept file");
            using (var vault = Open(own)) { vault.SaveChanges(new() { Items = [new(OldCore.NewId(), vault.Folders[1].Id, ItemKind.Login, "Demo")] }, new()); Check(vault.FilePath == own && Directory.GetFiles(Path.GetDirectoryName(own)!).Length == 1, "The user's own vault: " + vault.FilePath); }
            // A failure leaves the open file and the kept one as they were.
            string last = Path.Combine(NewFolder("kept-fail"), Kept); File.WriteAllBytes(last, V1);
            using (var vault = VaultSession.Open(last, Samples.Password, new AtomicVaultFile(stage => { if (stage == "after-flush") throw new IOException("fault"); })))
            { try { vault.SaveChanges(Edit(vault, "x"), new()); throw new Exception("saved"); } catch (SaveException) { } Check(vault.FilePath == last && vault.IsKeptOriginal && Same(V1, last) && Directory.GetFiles(Path.GetDirectoryName(last)!).Length == 1, "After a failure: " + Names(Path.GetDirectoryName(last)!)); }
        });

        Test("former file: a failed save from it changes nothing", () =>
        {
            foreach (string step in new[] { "before-write", "after-flush", "after-verify", "before-replace" })
            {
                string file = Updated("former-fail-" + step, past: 0), folder = Path.GetDirectoryName(file)!; byte[] damaged = Damage(file);
                using var former = Found(file).Single(); bool failed = false;
                typeof(VaultSession).GetField("writer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(former, new AtomicVaultFile(stage => { if (stage == step) { failed = true; throw new IOException("fault"); } }));
                try { former.SaveChanges(Edit(former, "x"), Usual with { Main = former.FindMain() }); throw new Exception(step + ": saved" + (failed ? "" : ", no such step")); } catch (SaveException) { }
                Check(failed && former.IsFormerFile && Same(damaged, file) && Same(V1, Path.Combine(folder, Kept)) && Directory.GetFiles(folder).Length == 2, step + ": " + Names(folder));
            }
        });
    }

    /// <summary>From the damaged file to a new update; there is one window for the whole run, so <see cref="WindowTests"/> calls this.</summary>
    public static void InWindow(OffscreenWindow window)
    {
        static IEnumerable<DependencyObject> Under(DependencyObject at) { for (int n = 0; n < VisualTreeHelper.GetChildrenCount(at); n++) { var child = VisualTreeHelper.GetChild(at, n); if (child is UIElement { Visibility: not Visibility.Visible }) continue; yield return child; foreach (var more in Under(child)) yield return more; } }
        string Texts() => string.Join("\n", Under(window.Control<ScrollViewer>("DamagedPane")).OfType<TextBlock>().Select(text => text.Text));
        void Press(string caption) => Under(window.Control<ScrollViewer>("DamagedPane")).OfType<Button>().First(button => (string?)button.Content == caption).RaiseEvent(new(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        void Settle() { window.Lay(); window.Idle(); window.Lay(); }
        string View() => window.Get("updateView")!.ToString()!;
        void InEveryLanguage(string what) { for (int n = 1; n < 10; n++) { window.Call("SetLanguage", n); Settle(); string said = Texts(); Check(!said.Any(c => c is >= 'а' and <= 'я') && !said.Contains("{0}") && said.Contains(Kept), $"{what}, language {n}: {said}"); } window.Call("SetLanguage", 0); Settle(); }
        void Upgrade() { var task = (Task)window.Call("UpgradeFormat")!; for (var until = DateTime.UtcNow.AddSeconds(60); !task.IsCompleted; window.Idle(), Thread.Sleep(5)) Check(DateTime.UtcNow < until, "The update does not end"); task.GetAwaiter().GetResult(); window.Idle(); }
        var asked = new List<string>(); bool answer = false; window.Set("askYesNo", (Func<string, string, bool>)((message, _) => { asked.Add(message); return answer; }));

        // Finding k of the audit: updated, then damaged at once.
        string file = Path.Combine(NewFolder("former-window-k"), "Demo.kdbx"), folder = Path.GetDirectoryName(file)!; File.WriteAllBytes(file, V1);
        Check(window.Open(file, Samples.Password) && View() == "Format", "The question about the format"); window.Call("LeaveUpdate"); Check(((WindowLayout)window.Get("layout")!).RecentVaults.IsFormatAsked(file), "Not now");
        Upgrade(); Check(window.Session.Format.Number == 2 && !((WindowLayout)window.Get("layout")!).RecentVaults.IsFormatAsked(file), "After the update the answer is still kept"); window.Close();
        byte[] damaged = Damage(file);
        Check(window.Open(file, Samples.Password) && window.Get("damagedVault") is not null, "No screen: " + string.Join(" ", window.Errors)); Settle(); window.Picture("former-damaged");
        string text = Texts(); Check(text.Contains("Файл") && text.Contains(Kept) && text.Contains("прежний файл, v1") && !text.Contains("возможно, другое") && text.Contains("читается"), "The screen: " + text);
        InEveryLanguage("damaged");
        Press("Открыть"); Settle(); Check(window.Session.IsFormerFile && window.Session.DamagedMain == file && View() == "Format", "The former file is not open, or no question about the format: " + View()); window.Call("LeaveUpdate");
        Check(window.Control<FrameworkElement>("FormatButton").Visibility == Visibility.Visible, "No button of the update");
        window.Call("ShowItem", First(window.Session)); window.Type("LoginField", "из прежнего"); Check(window.Save(), "Not saved");
        Check(asked.Count == 0 && window.Session.FilePath == file && window.Session.Format.Number == 1 && Same(V1, Path.Combine(folder, Kept)) && Holds(folder, damaged) && Directory.GetFiles(folder).Length == 3, $"After the save, {asked.Count} questions: {Names(folder)}"); window.Close();
        Check(window.Open(file, Samples.Password) && window.Session.GetItem(First(window.Session)).Login == "из прежнего" && View() == "Format", "The question about the format did not come again"); byte[] second = File.ReadAllBytes(file);
        window.Call("CloseUpdate"); Upgrade(); Check(window.Session.Format.Number == 2 && Same(V1, Path.Combine(folder, Kept)) && Same(second, Path.Combine(folder, "Demo_format-v1 (2).kdbx")) && Holds(folder, damaged), "The second update: " + Names(folder)); window.Close();

        // The main file is gone: the card on the start screen asks for the password, and the text does not speak of damage.
        file = Updated("former-window-gone"); folder = Path.GetDirectoryName(file)!; File.Delete(file);
        window.Set("layout", new WindowLayout { RecentVaults = RecentVaultList.Empty.Touch(file, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 5) }); window.Set("welcomePath", null); window.Call("UpdateWelcome"); Settle(); window.Picture("former-gone-start");
        Check(window.Control<TextBlock>("RecentInfo").Text.StartsWith("файл не найден") && window.Control<FrameworkElement>("RecentPasswordRow").Visibility == Visibility.Visible && window.Control<FrameworkElement>("RecentRemoveButton").Visibility == Visibility.Visible, "The start card: " + window.Control<TextBlock>("RecentInfo").Text);
        Check(window.Open(file, Samples.Password) && window.Get("damagedVault") is not null, "No screen without the file"); Settle(); window.Picture("former-gone"); text = Texts();
        Check(text.Contains("Файл Demo.kdbx не найден") && text.Contains("Более поздних правок в нём нет.") && text.Contains("файл не найден") && !text.Contains("овреждён") && !text.Contains("не читается") && text.Contains("прежний файл, v1"), "The screen without the file: " + text); InEveryLanguage("gone");
        Press("Открыть"); Settle(); Check(window.Control<TextBlock>("Status").Text == "Хранилище открыто", "The status: " + window.Control<TextBlock>("Status").Text);
        window.Call("CloseUpdate"); Upgrade(); Check(window.Session.FilePath == file && window.Session.Format.Number == 2 && window.Session.Version == 6 && Same(V1, Path.Combine(folder, Kept)) && Names(folder) == "Demo.kdbx " + Kept, $"Updated without the file: V{window.Session.Version}; {Names(folder)}"); window.Close();

        // The main file is whole and has another password: it may be another vault, so it is replaced only after a question.
        file = Path.Combine(NewFolder("former-window-other"), "Demo.kdbx"); folder = Path.GetDirectoryName(file)!; using (VaultSession.Create(file, "Another-fictional-password")) { } byte[] other = File.ReadAllBytes(file); File.WriteAllBytes(Path.Combine(folder, Kept), V1);
        Check(window.Open(file, Samples.Password) && window.Get("damagedVault") is not null, "No screen with another password"); Settle(); Press("Открыть"); window.Call("CloseUpdate");
        window.Call("ShowItem", First(window.Session)); window.Type("LoginField", "вопрос"); Check(!window.Save() && asked.Count == 1 && asked[0].StartsWith("Открыта предыдущая копия. Основной файл Demo.kdbx этим паролем не открывается") && Same(other, file) && Directory.GetFiles(folder).Length == 2, "No question, or something was written: " + string.Join(" ", asked));
        answer = true; Check(window.Save() && asked.Count == 2 && LoginIn(file) == "вопрос" && Holds(folder, other) && Same(V1, Path.Combine(folder, Kept)), "After the yes: " + Names(folder)); window.Close();
        // Opened by itself through "Open another file": closed by time, the version in names, a copy on another disk, the recent files.
        folder = NewFolder("kept-window"); string kept = Path.Combine(folder, Kept), edited = Path.Combine(folder, "Demo_format-v1_edited.kdbx"), disk = NewFolder("kept-window-disk"); File.WriteAllBytes(kept, V1); File.WriteAllBytes(Path.Combine(disk, Kept), V1);
        window.Set("layout", new WindowLayout { VersionInFileName = true, KeepPastFiles = true, PastFiles = 3, CopyFolder = disk, KeepCopy = true, Copies = VaultCopyList.Empty.With(new VaultCopy(kept, disk) { Name = Kept, Version = 1, Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(V1)), WrittenUtc = DateTime.UtcNow }) });
        Check(window.Open(kept, Samples.Password), "The kept file does not open"); Settle(); string offer = string.Join("\n", Under(window.Control<FrameworkElement>("UpdateLayer")).OfType<TextBlock>().Select(one => one.Text)); Check(offer.Contains("Demo_format-v1_edited.kdbx") && offer.Contains(Kept) && !offer.Contains("format-v1_format"), "The question names other files: " + offer); window.Call("LeaveUpdate");
        window.Call("ShowItem", First(window.Session)); window.Type("LoginField", "перед закрытием"); window.Call("CloseByTime"); Check(window.Get("session") is null && Same(V1, kept) && window.Await(window.Call("ResumeVault", Samples.Password)), "Closed by time");
        bool saved = false; var said = window.StatusesOf(() => saved = (int)window.Call("get_PendingCount")! == 1 && window.Save()); Check(saved, "The edit did not come back, or was not saved"); Check(said.Any(status => status.StartsWith($"Прежний файл {Kept} не изменён. Правки сохранены в файле Demo_format-v1_edited.kdbx.")), "The status: " + string.Join(" | ", said));
        Check(window.Session.FilePath == edited && LoginIn(edited) == "перед закрытием" && Same(V1, kept) && Names(folder) == $"{Kept} Demo_format-v1_edited.kdbx", "After the save: " + Names(folder));
        var until = DateTime.UtcNow.AddSeconds(30); while (Directory.GetFiles(disk, "*.kdbx").Length < 2 && DateTime.UtcNow < until) { window.Idle(); Thread.Sleep(10); }
        Check(Same(V1, Path.Combine(disk, Kept)) && LoginIn(Path.Combine(disk, "Demo_format-v1_edited.kdbx")) == "перед закрытием", "The copies on the other disk: " + Names(disk));
        var recent = ((WindowLayout)window.Get("layout")!).RecentVaults; Check(recent.Count == 1 && recent[0].Path == edited, "The recent files: " + string.Join(" ", recent.Select(one => one.Path))); window.Close();
        window.Set("layout", new WindowLayout());
        Check(window.Errors.Count == 0, string.Join("\n", window.Errors));
    }
}
