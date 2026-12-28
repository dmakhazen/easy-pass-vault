using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KeePassLib;
using KeePassLib.Security;

namespace EasyPassVault.Core;

/// <summary>An attachment that was too large for the history: only its name and size are known.</summary>
public sealed record SkippedAttachment(string Name, long Size);

/// <summary>One version of an entry or a text file.</summary>
/// <param name="Key">Identifies the version inside its item; the number for a numbered one.</param>
/// <param name="Number">The version of the vault with which it was saved; 0 when it is not known.</param>
/// <param name="ParentKey">The version it was made from; empty when there is none or it is not known.</param>
/// <param name="Folder">The folder at that time, with the whole path; null when it is not known.</param>
/// <param name="Item">The contents; null when they cannot be restored: the text they were stored against is gone.</param>
public sealed record ItemVersion(string Key, int Number, string ParentKey, DateTime SavedAt, bool IsCurrent, string? Folder, VaultItem? Item, IReadOnlyList<SkippedAttachment> Skipped);

public sealed record HistoryOptions
{
    public const long Everything = long.MaxValue;
    public bool Keep { get; init; } = true;
    /// <summary>How many former versions of one item stay.</summary>
    public int Versions { get; init; } = 10;
    /// <summary>Attachments up to this size stay in former versions. 0: none.</summary>
    public long AttachmentBytes { get; init; } = 1024 * 1024;
}

/// <summary>History: all former versions were deleted; their number is in <see cref="JournalEntry.WasKey"/>.</summary>
public enum JournalTarget { Entry, File, Folder, Code, History }
public enum JournalAction { Created, Edited, Moved, Renamed, Switched, Deleted }

/// <summary>One changed thing of one save. The words for it are made when it is shown, in the language of the interface.</summary>
/// <param name="Fields">For an edit, the letters of what changed: see <see cref="VaultHistory.FieldsOf"/>, for a folder <see cref="FolderLooks.Changed"/>.</param>
/// <param name="VersionKey">The version of the item that this action made or switched to.</param>
/// <param name="WasKey">The version it was made from, or the one that was current before the switch.</param>
public sealed record JournalEntry(int Version, DateTime At, JournalTarget Target, JournalAction Action, string Id, string Title, string Fields = "", string VersionKey = "", string WasKey = "", string Folder = "")
{
    /// <summary>Older lines go away, but only whole versions: a version is never left with a part of its lines. The newest one stays whatever its size is.</summary>
    internal const int Most = 2000;

    private static IEnumerable<JournalEntry> Newest(IReadOnlyList<JournalEntry> entries)
    {
        int from = Math.Max(0, entries.Count - Most);
        while (from > 0 && from < entries.Count && Same(entries[from - 1], entries[from])) from++;
        if (from == entries.Count) while (from > 0 && (from == entries.Count || Same(entries[from - 1], entries[from]))) from--;
        return entries.Skip(from);
        static bool Same(JournalEntry a, JournalEntry b) => a.Version == b.Version && a.At == b.At;
    }

    /// <summary>
    /// The basket in the journal: <see cref="Fields"/> of a deleted entry or file, <see cref="WasKey"/> of one that came back. They are no
    /// actions of their own: a former version of the program throws away lines with an action it does not know.
    /// </summary>
    public const string ToBasket = "b", ForGood = "g", ByTime = "t", FromBasket = "basket";

    internal static string Write(IReadOnlyList<JournalEntry> entries) => string.Join('\n', Newest(entries).Select(entry => string.Join('|',
        entry.Version.ToString(CultureInfo.InvariantCulture), entry.At.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), (int)entry.Target, (int)entry.Action,
        entry.Id, entry.Fields, entry.VersionKey, entry.WasKey, Uri.EscapeDataString(Clean(entry.Title)), Uri.EscapeDataString(Clean(entry.Folder)))));

    // Half of a surrogate pair cannot be escaped.
    private static string Clean(string text) => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));

    internal static IReadOnlyList<JournalEntry> Read(string? text) => (text ?? "").Split('\n').Select(line =>
    {
        string[] part = line.TrimEnd('\r').Split('|');
        return part.Length == 10 && int.TryParse(part[0], NumberStyles.None, CultureInfo.InvariantCulture, out int version) &&
            DateTime.TryParseExact(part[1], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) &&
            int.TryParse(part[2], out int target) && Enum.IsDefined((JournalTarget)target) && int.TryParse(part[3], out int action) && Enum.IsDefined((JournalAction)action)
            ? new JournalEntry(version, at, (JournalTarget)target, (JournalAction)action, part[4], Uri.UnescapeDataString(part[8]), part[5], part[6], part[7], Uri.UnescapeDataString(part[9])) : null;
    }).OfType<JournalEntry>().ToList();
}

/// <summary>
/// Former versions of entries and text files in the standard history of KDBX, so other programs show them too. An entry is
/// kept whole. Of a text file only the present text is whole, in its usual place; every former version has the lines in which
/// it differs from the present one. They do not depend on each other: one damaged version does not spoil the rest.
/// </summary>
/// <remarks>
/// The number, the parent and the date of a version are in the custom data of the entry, with a hash of its contents. When
/// another program has changed the entry, the hash does not fit and the version is one without a number: nothing is made up.
/// </remarks>
public static class VaultHistory
{
    private const string VersionField = "easy-pass-vault:item-version", FolderField = "easy-pass-vault:item-folder", SkippedField = "easy-pass-vault:not-in-history";
    private const string PatchField = "easy-pass-vault:text-changes"; // A protected string: KDBX keeps those exact to the character.
    private const string Placeholder = "Здесь хранятся только отличия от нынешнего текста. Откройте эту версию в easy-pass-vault.\n" +
        "Only the differences from the present text are kept here. Open this version in easy-pass-vault.";

    private sealed record Mark(string Key, string Parent, DateTime SavedAt, string Hash);

    /// <param name="Text">The restored text; null when it cannot be restored.</param>
    /// <param name="Known">False for a version made or changed by another program or before the history.</param>
    internal sealed record Node(PwEntry Source, string Key, string Parent, DateTime SavedAt, bool IsCurrent, bool Known, string? Text)
    {
        public int Number => int.TryParse(Key, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
        public override string ToString() => nameof(Node);
    }

    // ----- Reading -----

    /// <summary>All versions, the current one last, with their texts put together.</summary>
    internal static List<Node> Read(PwEntry entry)
    {
        var sources = entry.History.Append(entry).ToList();
        var texts = Texts(sources);
        var nodes = new List<Node>();
        var keys = new HashSet<string>();
        foreach (var source in sources)
        {
            string? text = texts[source];
            var mark = ReadMark(source);
            bool known = mark is not null && mark.Hash == ContentHash(source, text is null ? PatchResult(source) : TextPatch.HashOf(text));
            string key = known ? mark!.Key : "d" + Utc(source.LastModificationTime).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            for (int n = 2; !keys.Add(key); n++) key = key.Split('#')[0] + "#" + n.ToString(CultureInfo.InvariantCulture);
            nodes.Add(new(source, key, known ? mark!.Parent : "", known ? mark!.SavedAt : Utc(source.LastModificationTime), ReferenceEquals(source, entry), known, text));
        }
        return nodes;
    }

    /// <summary>From the oldest to the newest, the current one last. Versions of one second go by number, one without a number after its neighbour in the file.</summary>
    internal static IEnumerable<Node> InOrder(List<Node> nodes)
    {
        int last = 0;
        return nodes.Select(node => (Node: node, Place: last = node.Number > 0 ? node.Number : last)).ToList()
            .OrderBy(x => x.Node.IsCurrent).ThenBy(x => x.Node.SavedAt).ThenBy(x => x.Place).ThenBy(x => x.Node.Number == 0).Select(x => x.Node);
    }

    /// <summary>The text of an entry as it is shown; the placeholder only when the real one is lost.</summary>
    internal static string TextOf(PwEntry entry) => entry.Strings.Exists(PatchField) ? Texts(entry.History.Append(entry).ToList())[entry] ?? Notes(entry) : Notes(entry);

    /// <summary>Another program may have put a former version in the place of the present one, so any whole text can be the base of any other.</summary>
    private static Dictionary<PwEntry, string?> Texts(List<PwEntry> sources)
    {
        var texts = new Dictionary<PwEntry, string?>(ReferenceEqualityComparer.Instance);
        var patches = sources.Where(source => source.Strings.Exists(PatchField)).ToList();
        foreach (var source in sources) texts[source] = patches.Contains(source) ? null : Notes(source);
        if (patches.Count == 0) return texts;
        var whole = new Dictionary<string, string>();
        foreach (string text in texts.Values.OfType<string>()) whole.TryAdd(TextPatch.HashOf(text), text);
        for (bool found = true; found;)
        {
            found = false;
            foreach (var source in patches.Where(source => texts[source] is null))
            {
                string patch = source.Strings.ReadSafe(PatchField);
                if (TextPatch.BaseOf(patch) is not { } from || !whole.TryGetValue(from, out string? text) || TextPatch.Apply(patch, text) is not { } result) continue;
                texts[source] = result;
                whole.TryAdd(TextPatch.HashOf(result), result);
                found = true;
            }
        }
        return texts;
    }

    internal static IReadOnlyList<SkippedAttachment> Skipped(PwEntry source) => (source.CustomData.Get(SkippedField) ?? "").Split('\n').Select(line =>
    {
        string[] part = line.TrimEnd('\r').Split('|', 2);
        return part.Length == 2 && long.TryParse(part[0], NumberStyles.None, CultureInfo.InvariantCulture, out long size) ? new SkippedAttachment(part[1], size) : null;
    }).OfType<SkippedAttachment>().ToList();

    internal static string? FolderOf(PwEntry source) => source.CustomData.Get(FolderField);

    // ----- Writing -----

    /// <summary>
    /// Writes the new contents of an existing item and puts the former ones into its history. When a former version came back
    /// and nothing was changed in it, that version becomes the current one and no new version appears.
    /// </summary>
    /// <param name="restored">The version the user returned to before saving, or null.</param>
    /// <param name="write">Writes the item into the entry, and moves it if the folder is another one.</param>
    internal static (JournalAction Action, string Fields, string Key, string Was) Update(PwEntry entry, VaultItem item, string folder, bool moves, int number, string? restored, HistoryOptions options, DateTime now, Action write)
    {
        var nodes = Read(entry);
        var current = nodes[^1];
        var target = restored is null ? null : nodes.FirstOrDefault(node => node.Key == restored && !node.IsCurrent);
        bool switches = target?.Text is not null && !moves && FieldsOf(target, item, options.AttachmentBytes).Length == 0;
        string? fromFolder = FolderOf(entry);
        string fields = FieldsOf(target?.Text is null ? current : target, item, options.AttachmentBytes) + (moves ? "f" : "");
        var texts = nodes.ToDictionary(node => node.Source, node => node.Text, (IEqualityComparer<PwEntry>)ReferenceEqualityComparer.Instance);

        // Switching always keeps the version that was current: it is one the user can come back to.
        if (options.Keep || switches)
        {
            var copy = Backup(entry, current, options.AttachmentBytes);
            texts[copy] = current.Text;
            entry.History.Add(copy);
        }
        if (switches) entry.History.Remove(target!.Source);
        write();
        entry.CustomData.Remove(SkippedField);
        entry.Strings.Remove(PatchField);
        entry.CustomData.Set(FolderField, folder);
        string text = Notes(entry);
        if (switches) SetMark(entry, new(target!.Key, target.Parent, target.SavedAt, ""), text);
        else SetMark(entry, new(number.ToString(CultureInfo.InvariantCulture), target?.Key ?? current.Key, now, ""), text);
        if (options.Keep || switches) Trim(entry, options.Versions);
        if (item.Kind == ItemKind.Text) Rebase(entry, texts, text);
        return (switches ? JournalAction.Switched : fields == "f" ? JournalAction.Moved : JournalAction.Edited, fields,
            switches ? target!.Key : number.ToString(CultureInfo.InvariantCulture), switches ? current.Key : target?.Key ?? current.Key);
    }

    /// <summary>The first version of a new item.</summary>
    internal static void Start(PwEntry entry, string folder, int number, DateTime now)
    {
        entry.CustomData.Set(FolderField, folder);
        SetMark(entry, new(number.ToString(CultureInfo.InvariantCulture), "", now, ""), Notes(entry));
    }

    private static PwEntry Backup(PwEntry entry, Node current, long attachmentBytes)
    {
        var copy = entry.CloneDeep();
        copy.History.Clear();
        var large = copy.Binaries.Where(pair => attachmentBytes == 0 || pair.Value.Length > attachmentBytes).Select(pair => new SkippedAttachment(pair.Key, pair.Value.Length)).ToList();
        foreach (var attachment in large) copy.Binaries.Remove(attachment.Name);
        if (large.Count > 0) copy.CustomData.Set(SkippedField, string.Join('\n', large.Select(file => file.Size.ToString(CultureInfo.InvariantCulture) + "|" + file.Name)));
        if (current.Text is { } text) { copy.Strings.Set(PwDefs.NotesField, new ProtectedString(true, text)); copy.Strings.Remove(PatchField); }
        // Other programs sort and delete the history by this time.
        copy.LastModificationTime = current.SavedAt;
        SetMark(copy, new(current.Key, current.Parent, current.SavedAt, ""), current.Text);
        return copy;
    }

    /// <summary>
    /// Deletes the oldest versions over the number. Of those made by other programs only one goes for each new version: a
    /// long history from another program does not disappear at once.
    /// </summary>
    private static void Trim(PwEntry entry, int most)
    {
        bool foreignGone = false;
        while (entry.History.UCount > most)
        {
            var oldest = entry.History.Select(source => (Source: source, Mark: ReadMark(source))).OrderBy(x => x.Mark?.SavedAt ?? Utc(x.Source.LastModificationTime))
                .First();
            if (oldest.Mark is null && foreignGone) return;
            foreignGone |= oldest.Mark is null;
            entry.History.Remove(oldest.Source);
        }
    }

    /// <summary>Former texts are stored against the present one. One that cannot be read stays as it is: its base may still come back.</summary>
    private static void Rebase(PwEntry entry, Dictionary<PwEntry, string?> texts, string present)
    {
        foreach (var source in entry.History)
        {
            if (texts.GetValueOrDefault(source) is not { } text) continue;
            string? patch = TextPatch.Make(present, text);
            source.Strings.Set(PwDefs.NotesField, new ProtectedString(true, patch is null ? text : Placeholder));
            if (patch is null) source.Strings.Remove(PatchField); else source.Strings.Set(PatchField, new ProtectedString(true, patch));
        }
    }

    // ----- Deleting all of it -----

    /// <summary>
    /// Deletes every former version in the vault. The present contents and dates stay the same. Returns how many there were.
    /// </summary>
    internal static int Forget(PwDatabase db)
    {
        int count = 0;
        foreach (var entry in db.RootGroup.GetEntries(true))
        {
            count += (int)entry.History.UCount;
            string? text = Texts(entry.History.Append(entry).ToList())[entry];
            var mark = ReadMark(entry);
            bool known = mark is not null && mark.Hash == ContentHash(entry, text is null ? PatchResult(entry) : TextPatch.HashOf(text));
            // Another program may have made a former version the present one: its text is then only the difference from a text
            // in the history. One that cannot be put together stays as it is, nothing in the history would help it.
            if (text is not null && entry.Strings.Exists(PatchField))
            {
                entry.Strings.Set(PwDefs.NotesField, new ProtectedString(true, text));
                entry.Strings.Remove(PatchField);
            }
            entry.History.Clear();
            entry.CustomData.Remove(SkippedField);
            // Without the version it was made from; a hash of contents that are not there any more goes too.
            if (known) SetMark(entry, mark! with { Parent = "" }, text); else entry.CustomData.Remove(VersionField);
        }
        return count;
    }

    /// <summary>
    /// The journal without words that are only in former versions: things have their present names, and the lines about
    /// things and folders that are not there any more go away.
    /// </summary>
    internal static IEnumerable<JournalEntry> WithoutFormerWords(IEnumerable<JournalEntry> journal, PwDatabase db, Func<PwGroup, string> path)
    {
        var titles = db.RootGroup.GetEntries(true).ToDictionary(entry => entry.Uuid.ToHexString(), entry => entry.Strings.ReadSafe(PwDefs.TitleField));
        foreach (var group in db.RootGroup.GetGroups(true)) titles[group.Uuid.ToHexString()] = group.Name;
        var folders = db.RootGroup.GetGroups(true).Select(path).ToHashSet();
        foreach (var line in journal)
        {
            if (line.Target == JournalTarget.History) { yield return line; continue; }
            if (!titles.TryGetValue(line.Id, out string? title)) continue;
            bool present = line.Folder.Length == 0 || folders.Contains(line.Folder);
            if (!present && line.Fields == "f") continue;
            yield return line with { Title = title, Folder = present ? line.Folder : "" };
        }
    }

    // ----- What changed -----

    /// <summary>
    /// The letters of the fields that differ: t title, l login, p password, u site, n note or text, e date, a attachments.
    /// Attachments too large for the history do not count. The folder, f, is added by the caller.
    /// </summary>
    private static string FieldsOf(Node node, VaultItem item, long attachmentBytes)
    {
        var source = node.Source;
        string Plain(string field) => VaultComparison.Plain(source.Strings.ReadSafe(field));
        var fields = new StringBuilder();
        if (Plain(PwDefs.TitleField) != VaultComparison.Plain(item.Title)) fields.Append('t');
        if (Plain(PwDefs.UserNameField) != VaultComparison.Plain(item.Login)) fields.Append('l');
        if (source.Strings.ReadSafe(PwDefs.PasswordField) != item.Password) fields.Append('p');
        if (Plain(PwDefs.UrlField) != VaultComparison.Plain(item.Site)) fields.Append('u');
        if (node.Text is null || VaultComparison.Plain(node.Text) != VaultComparison.Plain(item.Text)) fields.Append('n');
        if (VaultSession.ReadExpiry(source) != item.Expires) fields.Append('e');
        bool Small(long size) => attachmentBytes > 0 && size <= attachmentBytes;
        var was = source.Binaries.Where(pair => Small(pair.Value.Length)).ToDictionary(pair => pair.Key, pair => pair.Value);
        var now = item.Attachments.Where(file => Small(file.Size)).ToList();
        if (was.Count != now.Count || now.Any(file => !was.TryGetValue(file.Name, out var content) || !content.Equals(file.Content.Binary, false))) fields.Append('a');
        return fields.ToString();
    }

    // ----- After writing the file -----

    /// <summary>Puts every former version of both vaults together and compares them. The same ones may be impossible to restore, no others.</summary>
    internal static bool SameTexts(PwDatabase expected, PwDatabase read)
    {
        foreach (var (a, b) in expected.RootGroup.GetEntries(true).Zip(read.RootGroup.GetEntries(true)))
        {
            if (!a.History.Append(a).Any(source => source.Strings.Exists(PatchField))) continue;
            var (first, second) = (Read(a), Read(b));
            if (first.Count != second.Count || first.Zip(second).Any(pair => pair.First.Key != pair.Second.Key || pair.First.Text != pair.Second.Text)) return false;
        }
        return true;
    }

    // ----- Marks -----

    private static string Notes(PwEntry source) => VaultComparison.Plain(source.Strings.ReadSafe(PwDefs.NotesField));
    private static string PatchResult(PwEntry source) => TextPatch.ResultOf(source.Strings.ReadSafe(PatchField)) ?? "";
    private static DateTime Utc(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc);

    private static void SetMark(PwEntry source, Mark mark, string? text) => source.CustomData.Set(VersionField, string.Join('|', mark.Key, mark.Parent,
        mark.SavedAt.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), ContentHash(source, text is null ? PatchResult(source) : TextPatch.HashOf(text))));

    private static Mark? ReadMark(PwEntry source)
    {
        string[] part = (source.CustomData.Get(VersionField) ?? "").Split('|');
        return part.Length == 4 && part[0].Length > 0 &&
            DateTime.TryParseExact(part[2], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
            ? new(part[0], part[1], at, part[3]) : null;
    }

    /// <summary>Tells whether another program has changed the version since it was marked. Attachments count by name and size.</summary>
    private static string ContentHash(PwEntry source, string textHash)
    {
        string Plain(string field) => VaultComparison.Plain(source.Strings.ReadSafe(field));
        var parts = new List<string> { Plain(PwDefs.TitleField), Plain(PwDefs.UserNameField), source.Strings.ReadSafe(PwDefs.PasswordField), Plain(PwDefs.UrlField), textHash,
            source.Expires ? source.ExpiryTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) : "" };
        parts.AddRange(source.Binaries.Select(pair => pair.Key + ":" + pair.Value.Length.ToString(CultureInfo.InvariantCulture)));
        return TextPatch.HashOf(string.Join('\0', parts))[..32];
    }
}
