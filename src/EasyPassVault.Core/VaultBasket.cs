using System.Globalization;
using KeePassLib;

namespace EasyPassVault.Core;

/// <summary>What the settings say about deleted entries and files.</summary>
/// <param name="Days">For how many days they stay in the basket; 0: they are deleted for good at once.</param>
/// <param name="Chosen">The user has chosen the number on this computer. The default one never shortens what was promised on another computer.</param>
/// <param name="Name">The name of the group in the file, seen by other programs. Used only when it is made.</param>
public sealed record BasketOptions(int Days = 30, bool Chosen = false, string Name = "Корзина");

/// <summary>An entry or a file in the basket.</summary>
/// <param name="Item">Its folder is the one it was deleted from; empty when it is not known.</param>
/// <param name="DeletedAt">Null when another program has put it there or has changed it since: such an item never goes away by itself.</param>
/// <param name="Days">The number of days that was in force when it was deleted.</param>
public sealed record BasketItem(VaultItem Item, DateTime? DeletedAt, int Days);

/// <summary>
/// The basket is the recycle bin of KDBX: an ordinary group that the file names in its header, so other programs show it as
/// theirs. An entry goes there whole, with its history and attachments, and with a mark of its own: when it was deleted here,
/// from where and for how long it stays.
/// </summary>
/// <remarks>
/// Only the mark lets an entry be deleted by time. It is valid while nobody has touched the entry since: another program or a former
/// version that moves or edits it changes the times the mark is compared with. Without a valid mark the entry stays for good.
/// </remarks>
internal static class VaultBasket
{
    private const string MarkField = "easy-pass-vault:deleted", TimeFormat = "yyyyMMddHHmmss";

    public static PwGroup? Find(PwDatabase db) => db.RecycleBinEnabled && !db.RecycleBinUuid.Equals(PwUuid.Zero) && !db.RecycleBinUuid.Equals(db.RootGroup.Uuid)
        ? db.RootGroup.FindGroup(db.RecycleBinUuid, true) : null;

    /// <summary>The groups whose entries are deleted: the bin and, when another program has put folders there, all of them.</summary>
    public static HashSet<PwGroup> Groups(PwDatabase db) => Find(db) is { } bin ? [bin, .. bin.GetGroups(true)] : [];

    private static PwGroup Need(PwDatabase db, string name, DateTime now)
    {
        if (Find(db) is { } known) return known;
        // A group that was a bin once and is switched off in another program stays an ordinary folder: a new one is made.
        var bin = new PwGroup(true, true, name, PwIcon.TrashBin) { EnableAutoType = false, EnableSearching = false, IsExpanded = false };
        db.RootGroup.AddGroup(bin, true);
        (db.RecycleBinEnabled, db.RecycleBinUuid, db.RecycleBinChanged) = (true, bin.Uuid, now);
        return bin;
    }

    /// <returns>The entry in the basket. It is another one when the deleted entry was a one-time code too: the code stays where it is.</returns>
    public static PwEntry Put(PwDatabase db, PwEntry entry, BasketOptions options, DateTime now)
    {
        var from = entry.ParentGroup;
        var bin = Need(db, options.Name, now);
        if (VaultCodes.IsCode(entry))
        {
            var part = entry.CloneDeep();
            part.SetUuid(new PwUuid(true), true);
            VaultCodes.RemoveCode(part);
            VaultCodes.DeleteItemPart(entry);
            entry = part;
        }
        else from.Entries.Remove(entry);
        bin.AddEntry(entry, true, true);
        entry.LocationChanged = now;
        entry.PreviousParentGroup = from.Uuid;
        entry.CustomData.Set(MarkField, string.Join('|', now.ToString(TimeFormat, CultureInfo.InvariantCulture), from.Uuid.ToHexString(), options.Days.ToString(CultureInfo.InvariantCulture), Time(entry.LastModificationTime)));
        return entry;
    }

    public static void Return(PwEntry entry, PwGroup folder)
    {
        entry.ParentGroup.Entries.Remove(entry);
        folder.AddEntry(entry, true, true);
        Forget(entry);
    }

    /// <summary>A mark outside of the basket means nothing, but it must not come to life when the entry gets there again.</summary>
    public static void Forget(PwEntry entry) => entry.CustomData.Remove(MarkField);

    public static void Delete(PwDatabase db, PwEntry entry)
    {
        entry.ParentGroup.Entries.Remove(entry);
        db.DeletedObjects.Add(new PwDeletedObject(entry.Uuid, DateTime.UtcNow));
    }

    /// <summary>Empty folders another program has left in the basket go away with its last entry.</summary>
    public static void DeleteEmptyFolders(PwDatabase db)
    {
        if (Find(db) is not { } bin || bin.GetEntries(true).Any()) return;
        foreach (var group in bin.GetGroups(true).Reverse().ToList())
        {
            group.ParentGroup.Groups.Remove(group);
            db.DeletedObjects.Add(new PwDeletedObject(group.Uuid, DateTime.UtcNow));
        }
    }

    /// <summary>When the entry was deleted here, from which folder and for how long; null without a valid mark.</summary>
    public static (DateTime At, string Folder, int Days)? ReadMark(PwEntry entry)
    {
        string[] part = (entry.CustomData.Get(MarkField) ?? "").Split('|');
        return part.Length == 4 && DateTime.TryParseExact(part[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) &&
            int.TryParse(part[2], NumberStyles.None, CultureInfo.InvariantCulture, out int days) && days > 0 &&
            part[0] == Time(entry.LocationChanged) && part[3] == Time(entry.LastModificationTime) ? (at, part[1], days) : null;
    }

    /// <summary>The folder an entry returns to when it is still there: from the mark, otherwise from the standard field that other programs write.</summary>
    public static string FolderOf(PwEntry entry) => ReadMark(entry)?.Folder ?? (entry.PreviousParentGroup.Equals(PwUuid.Zero) ? "" : entry.PreviousParentGroup.ToHexString());

    /// <summary>
    /// For how many whole days the item still stays: 0 when the next save deletes it, null when it has no date from here.
    /// Every doubt about the clock keeps it: a date in the future, or a clock that is behind the last save of the file.
    /// </summary>
    public static int? DaysLeft(DateTime? deletedAt, int days, BasketOptions options, DateTimeOffset? lastSaved, DateTime now)
    {
        if (deletedAt is not { } at) return null;
        // "Do not keep" is about new deletions; what is already in the basket was promised its own time.
        int all = options.Days <= 0 ? days : options.Chosen ? options.Days : Math.Max(options.Days, days);
        if (now < at) return all;
        int left = (int)Math.Min(all, Math.Ceiling(all - (now - at).TotalDays));
        return left > 0 ? left : lastSaved is { } saved && now < saved.UtcDateTime.AddSeconds(-1) ? 1 : 0; // "Now" has whole seconds only: two saves in one second are no clock that is behind.
    }

    private static string Time(DateTime time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);
}
