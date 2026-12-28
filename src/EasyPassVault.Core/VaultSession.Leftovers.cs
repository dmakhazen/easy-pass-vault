using System.Security.Cryptography;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;

namespace EasyPassVault.Core;

// What is left of a save that was broken off, and whether a file with a similar name belongs to this vault at all.
public sealed partial class VaultSession
{
    /// <summary>
    /// KeePassLib fills its list of key derivations at the first use and without a lock. When several threads came first, as in
    /// <see cref="OpenPast"/> after a damaged header, the list could stay broken and no file opened any more until the program was closed.
    /// .NET runs this once, before anything else of the class, and other threads wait for it.
    /// </summary>
    static VaultSession() => _ = KdfPool.Engines;

    private enum Inside { Readable, OtherPassword, Unreadable, Unavailable }

    /// <summary>What the key of this vault opens in another file.</summary>
    private sealed record Look(Inside State, string Root = "", int Version = 0, bool Marked = false, byte[]? Hash = null, bool Newer = false, DateTimeOffset? SavedAt = null);

    /// <summary>Files next to the vault that were looked into and are of another one: not decrypted again before every save.</summary>
    private readonly HashSet<(string Path, long Size, DateTime Time)> strangers = [];

    /// <summary>The group at the top gets a random id when a vault is made and keeps it for good, in every copy and version.</summary>
    private string Root => database.RootGroup.Uuid.ToHexString();

    /// <summary>
    /// Opened by a password that was typed for another file with a similar name, and nothing tells that they are the same vault.
    /// It is a vault of its own: a save goes into its own file. Only a file kept by an update of the format still becomes the main one,
    /// see <see cref="IsFormerFile"/>.
    /// </summary>
    public bool MayBeOtherVault { get; private set; }

    /// <summary>The header is whole, only the password does not fit: the file is not damaged.</summary>
    private static bool IsOtherPassword(Exception ex) => ex is VaultException { InnerException: InvalidCompositeKeyException };

    private Look LookInto(string path)
    {
        try
        {
            byte[] bytes = AtomicVaultFile.Read(path);
            KdbxGuard.Validate(bytes);
            var db = Decode(bytes, database.MasterKey);
            try { return new(Inside.Readable, db.RootGroup.Uuid.ToHexString(), StoredVersion(db), db.CustomData.Get(SavedAsField) is not null, SHA256.HashData(bytes), VaultFormats.Of(db).Known is null, SavedAtOf(db)); }
            finally { db.Close(); }
        }
        catch (VaultException ex) { return new(IsOtherPassword(ex) ? Inside.OtherPassword : Inside.Unreadable); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(Inside.Unavailable); }
    }

    // ----- Windows was stopped between the two renames of a replacement -----

    /// <summary>The main file is not there, but the files of an unfinished save of it are.</summary>
    public static bool HasUnfinishedSave(string path)
    {
        try { path = Path.GetFullPath(path); return !File.Exists(path) && SaveLeftovers.Of(path).Count > 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>
    /// The main file is not there, but its contents are, under other names: those of an unfinished save, or the file that an update of
    /// the format has kept. <see cref="OpenPast"/> opens them.
    /// </summary>
    public static bool IsKeptElsewhere(string path)
    {
        try { path = Path.GetFullPath(path); return !File.Exists(path) && (SaveLeftovers.Of(path).Count > 0 || VaultVersions.FormerFormats(path).Count > 0); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>One of the two files of an unfinished save of <see cref="DamagedMain"/>, decrypted and whole.</summary>
    public bool IsOfUnfinishedSave => DamagedMain is { } main && SaveLeftovers.IsOf(FilePath, main);

    /// <summary>
    /// The user chose this file of an unfinished save: it gets the name of the main one, which is all that Windows had left to do.
    /// The other file of that save becomes a past one. Nothing is overwritten. False: the names stayed as they were.
    /// </summary>
    public bool FinishReplacement()
    {
        ThrowIfDisposed();
        if (IsViewOnly || DamagedMain is not { } main || !SaveLeftovers.IsOf(FilePath, main)) return false;
        bool done = writer.UnderLocks(main, () => !File.Exists(main) && writer.RenameLeftover(FilePath, fingerprint, main));
        if (!done) return false;
        FilePath = main;
        DamagedMain = null;
        reached = LeftoverVersion(main);
        ApplyLeftovers(PlanLeftovers(main, all: true, versionInName: false, keep: true).Where(plan => plan.Name is not null), 0);
        return true;
    }

    // ----- What happens to the files of a broken save -----

    /// <param name="Hash">Null for a fragment that nothing could read.</param>
    /// <param name="Name">The name of a past file it gets. Null: it is deleted.</param>
    /// <param name="Past">For the list of the past files, which is inside the new file.</param>
    private sealed record LeftoverPlan(SaveLeftovers.Leftover File, byte[]? Hash, string? Name = null, PastFile? Past = null);

    /// <summary>The greatest version seen when a broken save was put right: its number is not used a second time.</summary>
    private int reached;

    /// <summary>What was seen in them, so that one that stays is not decrypted before every save.</summary>
    private readonly Dictionary<(string Path, long Size, DateTime Time), Look> looks = [];

    /// <summary>Those of the main file; with numbers in names every save has a main name of its own, so there those of the whole series.</summary>
    private static IReadOnlyList<SaveLeftovers.Leftover> LeftoversOf(string main, bool versionInName)
    {
        var name = VaultVersions.Parse(main);
        return !versionInName && name.Number == 0 ? SaveLeftovers.Of(main) : SaveLeftovers.List(Path.GetDirectoryName(main)!)
            .Where(leftover => SaveLeftovers.IsOf(leftover.Path, main) || VaultVersions.Parse(leftover.Main) is { Number: > 0 } other && other.BaseName.Equals(name.BaseName, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Unavailable also while another copy of the program is saving: then it is not a leftover.</summary>
    private Look LookIntoLeftover(SaveLeftovers.Leftover leftover)
    {
        var info = new FileInfo(leftover.Path);
        if (!info.Exists) return new(Inside.Unavailable);
        var key = (leftover.Path, info.Length, info.LastWriteTimeUtc);
        if (looks.TryGetValue(key, out var known)) return known;
        var look = new Look(Inside.Unavailable);
        try { writer.UnderLocks(Path.Combine(Path.GetDirectoryName(leftover.Path)!, leftover.Main), () => { look = LookInto(leftover.Path); return true; }); }
        catch (OutOfMemoryException) { } // It stays as it is; the save has to go on.
        if (look.State != Inside.Unavailable) looks[key] = look;
        return look;
    }

    /// <summary>The greatest version of this vault among the files of broken saves; 0 when there are none. The next save continues after it.</summary>
    private int LeftoverVersion(string main) => LeftoversOf(main, versionInName: false).Select(LookIntoLeftover)
        .Where(look => look.State == Inside.Readable && look.Root == Root).Select(look => look.Version).Append(reached).Max();

    /// <summary>
    /// Decides before a save, changes nothing. A whole file of this very vault may hold edits that are nowhere else, so it is never
    /// deleted without a word: it becomes a past file and is counted like the others. With past files off a new one stays as it is.
    /// Fragments go, and so do the previous contents when past files are off. Whatever is of another vault or needs another password stays.
    /// </summary>
    /// <param name="all">The main file was damaged or missing: every whole file gets a name, also with past files off.</param>
    private IReadOnlyList<LeftoverPlan> PlanLeftovers(string main, bool all, bool versionInName, bool keep)
    {
        var plans = new List<LeftoverPlan>();
        try
        {
            var found = LeftoversOf(main, versionInName);
            if (found.Count == 0) return plans;
            string directory = Path.GetDirectoryName(main)!, series = VaultVersions.ParseCopy(main).BaseName;
            // The contents that are replaced now get the first free name of their number.
            var taken = Directory.EnumerateFiles(directory).Select(file => Path.GetFileName(file)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string Free(int version) { string name = VaultAttachments.UniqueName(taken, Path.GetFileName(VaultVersions.PathFor(directory, series, version))); taken.Add(name); return name; }
            Free(Version);
            foreach (var leftover in found)
            {
                var look = LookIntoLeftover(leftover);
                // If the main name was lost on the way, both files of that save are real versions.
                bool paired = found.Any(other => other.Save == leftover.Save && other.IsOld != leftover.IsOld);
                if (look.State == Inside.Unreadable && !leftover.IsOld && !paired) plans.Add(new(leftover, null));
                if (look.State != Inside.Readable || look.Root != Root || look.Newer) continue;
                if (all || paired || keep)
                {
                    string hash = Convert.ToHexString(look.Hash!);
                    string? planned = PastFiles.FirstOrDefault(file => file.Hash == hash)?.Name;
                    string name = planned is not null && taken.Add(planned) ? planned : Free(look.Version);
                    plans.Add(new(leftover, look.Hash, name, look.Marked ? new(name, look.Version, hash) : null));
                }
                // In format v1 there are no numbers, only the time of the save.
                else if (leftover.IsOld && (Features.Versions ? look.Version <= Version : look.SavedAt < LastSavedAt)) plans.Add(new(leftover, look.Hash));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException) { }
        return plans;
    }

    /// <summary>
    /// After a complete save. If it stops halfway, or a file is held, the next save does the rest: the planned name is found in the
    /// list by the hash. Nothing here may tell the user that the save failed.
    /// </summary>
    private void ApplyLeftovers(IEnumerable<LeftoverPlan> plans, int previousVersion)
    {
        try
        {
            string directory = Path.GetDirectoryName(FilePath)!;
            foreach (var plan in plans.OrderBy(plan => plan.Name is not null)) // Fragments first: a new past file may take the name they are known by.
            {
                string main = Path.Combine(directory, plan.File.Main);
                int number = VaultVersions.Parse(main).Number;
                // A fragment tells nothing about its vault. It is of this one by its name, or this save has just passed over its number.
                if (plan.Hash is null && !SaveLeftovers.IsOf(plan.File.Path, FilePath) && (File.Exists(main) || number <= previousVersion || number > Version)) continue;
                writer.UnderLocks(main, () => plan.Name is null ? writer.DeleteLeftover(plan.File.Path, plan.Hash) : writer.RenameLeftover(plan.File.Path, plan.Hash!, Path.Combine(directory, plan.Name)));
            }
        }
        catch (Exception) { }
    }

    // ----- Another vault with a similar name -----

    /// <summary>
    /// Files that hold another vault leave the list. That is known when a past file says it was written for this very name: then only
    /// the ones with the same id are of this vault. Without such a file those that name another main file are only marked.
    /// </summary>
    private static IEnumerable<VaultSession> OfThisVault(string path, IReadOnlyCollection<VaultSession> opened)
    {
        string wanted = Path.GetFileName(path), directory = Path.GetDirectoryName(path)!;
        bool numbered = VaultVersions.Parse(path).Number > 0;
        string? SavedAs(VaultSession session) => session.database.CustomData.Get(SavedAsField);
        var known = opened.Where(session => SaveLeftovers.IsOf(session.FilePath, path) || wanted.Equals(SavedAs(session), StringComparison.OrdinalIgnoreCase)).Select(session => session.Root).ToHashSet();
        // A file kept by an update of the format has no name of a main file inside. It is of this vault if its id is the one of a file known to be.
        // The very name that this program gives and the right password are enough too: a doubt would only frighten there.
        var sure = new HashSet<string>();
        foreach (var session in opened.OrderBy(session => session.IsFormerFile).ThenBy(session => !VaultVersions.IsExactFormerFormat(session.FilePath, path)))
        {
            if (sure.Count == 0 && session.IsFormerFile && VaultVersions.IsExactFormerFormat(session.FilePath, path)) sure.Add(session.Root);
            if (session.IsFormerFile && known.Count == 0) { session.MayBeOtherVault = !sure.Contains(session.Root); yield return session; continue; }
            if (known.Count > 0) { if (known.Contains(session.Root)) yield return session; else session.Dispose(); continue; }
            // With the version in names every file names itself, so there only the name of a present file without a number tells something.
            session.MayBeOtherVault = SavedAs(session) is { } own && (!numbered || VaultVersions.Parse(own).Number == 0 && own == Path.GetFileName(own) && File.Exists(Path.Combine(directory, own)));
            if (numbered && !session.MayBeOtherVault && SavedAs(session) is not null) sure.Add(session.Root);
            yield return session;
        }
    }

    /// <summary>The main file of the numbered one that is open: the greatest newer number that is of this vault, or may be it, damaged.</summary>
    private MainFile? FindNewerMain()
    {
        foreach (string file in VaultVersions.NewerFiles(FilePath, Version))
        {
            var info = new FileInfo(file);
            var seen = (file, info.Length, info.LastWriteTimeUtc);
            if (strangers.Contains(seen)) continue;
            int known = KnownVersion;
            var found = ReadMain(file);
            // Unmarked ones are files the user keeps from before the marks.
            if (found.State == MainState.Healthy ? found.Marked && found.Root == Root : !found.OtherPassword) return found;
            KnownVersion = known;
            strangers.Add(seen);
        }
        return null;
    }
}
