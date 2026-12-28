using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using KeePassLib;
using KeePassLib.Security;

namespace EasyPassVault.Core;

public enum SizePart { Attachments, History, Files, Entries, Other }

/// <summary>An entry or a text file by its place in the vault.</summary>
public sealed record SizeOwner(string Id, string Title, ItemKind Kind);

/// <summary>The contents of an attachment. They are in the file once, however many items have them.</summary>
/// <param name="Name">The name in the first of the owners.</param>
public sealed record SizedAttachment(string Name, long Size, IReadOnlyList<SizeOwner> Owners);

/// <summary>A text file without its attachments and former versions.</summary>
public sealed record SizedFile(string Id, string Title, string FolderId, long Size);

/// <summary>
/// What takes up the space in the file of a vault, in bytes. The parts always add up to <see cref="Total"/>: folders, one-time
/// codes, the journal, the header and the encryption are the rest, <see cref="SizePart.Other"/>.
/// </summary>
public sealed record VaultSize
{
    /// <summary>The size of the file on the disk.</summary>
    public required long Total { get; init; }
    /// <summary>The contents that present entries and files have, the largest first.</summary>
    public required IReadOnlyList<SizedAttachment> Attachments { get; init; }
    /// <summary>Text files, the largest first.</summary>
    public required IReadOnlyList<SizedFile> Files { get; init; }
    public required int EntryCount { get; init; }
    public required long EntryBytes { get; init; }
    /// <summary>The contents that only former versions have.</summary>
    public required int FormerAttachmentCount { get; init; }
    public required long FormerAttachmentBytes { get; init; }
    public required int FormerVersionCount { get; init; }
    public required long FormerVersionBytes { get; init; }

    public long Of(SizePart part) => part switch
    {
        SizePart.Attachments => Attachments.Sum(file => file.Size),
        SizePart.History => FormerAttachmentBytes + FormerVersionBytes,
        SizePart.Files => Files.Sum(file => file.Size),
        SizePart.Entries => EntryBytes,
        _ => Total - Of(SizePart.Attachments) - Of(SizePart.History) - Of(SizePart.Files) - EntryBytes
    };

    /// <summary>How it will be when all former versions are deleted and nothing else is changed.</summary>
    public VaultSize WithoutHistory() => this with
    {
        Total = Total - Of(SizePart.History), FormerAttachmentCount = 0, FormerAttachmentBytes = 0, FormerVersionCount = 0, FormerVersionBytes = 0
    };
}

/// <summary>
/// Counts <see cref="VaultSize"/>. KDBX is written here without compression, so every byte of an attachment and of the XML is a byte
/// of the file, and the XML of an entry is counted the way KeePassLib writes it. Nothing is written, encrypted or changed, and
/// passwords are not kept: only the lengths are taken. It reads the vault as it was when this object was made, so it may be used
/// from another thread: a save makes a new vault in memory and does not touch this one.
/// </summary>
public sealed class VaultSizeCount
{
    private const int BinaryFrame = 6; // The kind of the field, its length and the flags.
    private const int LeastGroup = 600; // A folder is never written shorter by anyone.
    private static readonly string[] MovedTimes = ["CreationTime", "LastModificationTime", "LastAccessTime", "ExpiryTime", "LocationChanged"];

    private readonly long total;
    private readonly bool version41;
    private readonly MemoryProtectionConfig protection;
    private readonly List<(PwEntry Entry, int Depth)> entries = [];
    private readonly long leastRest;

    internal VaultSizeCount(PwDatabase db, byte[] file)
    {
        total = file.Length;
        version41 = BitConverter.ToUInt32(file, 8) > 0x00040000;
        protection = db.MemoryProtection;
        int groups = 0;
        void Visit(PwGroup group, int depth)
        {
            groups++;
            foreach (var entry in group.Entries) entries.Add((entry, depth + 1));
            foreach (var child in group.Groups) Visit(child, depth + 1);
        }
        Visit(db.RootGroup, 2); // KeePassFile, Root, Group.
        leastRest = groups * LeastGroup + db.CustomData.Sum(pair => (long)pair.Key.Length + pair.Value.Length);
    }

    /// <exception cref="OperationCanceledException"/>
    public VaultSize Count(CancellationToken cancel = default)
    {
        var contents = new Contents();
        var files = new List<SizedFile>();
        int entryCount = 0, versions = 0;
        long entryBytes = 0, versionBytes = 0, codeBytes = 0;
        foreach (var (entry, depth) in entries)
        {
            cancel.ThrowIfCancellationRequested();
            var owner = new SizeOwner(entry.Uuid.ToHexString(), entry.Strings.ReadSafe(PwDefs.TitleField), VaultSession.KindOf(entry));
            foreach (var (name, binary) in entry.Binaries) contents.Add(binary, name, owner);
            long own = Entry(entry, depth, contents) + Empty(depth + 1, "History");
            if (!VaultCodes.IsItem(entry)) codeBytes += own;
            else if (owner.Kind == ItemKind.Text) files.Add(new(owner.Id, owner.Title, entry.ParentGroup.Uuid.ToHexString(), own));
            else { entryCount++; entryBytes += own; }
            foreach (var former in entry.History)
            {
                cancel.ThrowIfCancellationRequested();
                foreach (var (name, binary) in former.Binaries) contents.Add(binary, name, owner: null);
                versions++;
                versionBytes += Entry(former, depth + 2, contents);
            }
        }
        var attachments = contents.All.Where(content => content.Owners.Count > 0)
            .Select(content => new SizedAttachment(content.Name, content.Size, content.Owners)).OrderByDescending(file => file.Size).ToList();
        var formerOnly = contents.All.Where(content => content.Owners.Count == 0).ToList();

        // Another program may write the same XML shorter, without line breaks. Then the texts take what is left for them.
        long texts = entryBytes + versionBytes + files.Sum(file => file.Size);
        double scale = Scale(total - contents.All.Sum(content => content.Size) - leastRest - codeBytes, texts);
        long Fit(long bytes) => scale == 1 ? bytes : (long)(bytes * scale);
        return new()
        {
            Total = total, Attachments = attachments, Files = files.Select(file => file with { Size = Fit(file.Size) }).OrderByDescending(file => file.Size).ToList(),
            EntryCount = entryCount, EntryBytes = Fit(entryBytes), FormerAttachmentCount = formerOnly.Count, FormerAttachmentBytes = formerOnly.Sum(content => content.Size),
            FormerVersionCount = versions, FormerVersionBytes = Fit(versionBytes)
        };
    }

    internal static double Scale(long room, long texts) => texts <= room || texts == 0 ? 1 : Math.Max(0, (double)room / texts);

    // ----- Attachments -----

    /// <summary>The attachments the way they are written: equal ones once. Only those of one length are compared.</summary>
    private sealed class Contents
    {
        public sealed class Content(ProtectedBinary binary, string name, int index)
        {
            public ProtectedBinary Binary { get; } = binary;
            public string Name { get; private set; } = name;
            public int Index { get; } = index;
            public long Size => Binary.Length + BinaryFrame;
            public List<SizeOwner> Owners { get; } = [];
            public void Add(string name, SizeOwner owner)
            {
                if (Owners.Count == 0) Name = name; // A former version may have had it under another name.
                if (!Owners.Contains(owner)) Owners.Add(owner);
            }
        }

        private readonly Dictionary<ProtectedBinary, Content> known = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<uint, List<Content>> byLength = [];
        public List<Content> All { get; } = [];

        public void Add(ProtectedBinary binary, string name, SizeOwner? owner)
        {
            if (!known.TryGetValue(binary, out var content))
            {
                if (!byLength.TryGetValue(binary.Length, out var same)) byLength[binary.Length] = same = [];
                content = same.FirstOrDefault(other => other.Binary.Equals(binary));
                if (content is null) { All.Add(content = new(binary, name, All.Count)); same.Add(content); }
                known[binary] = content;
            }
            if (owner is not null) content.Add(name, owner);
        }

        public int IndexOf(ProtectedBinary binary) => known[binary].Index;
    }

    // ----- The length of the XML: lines with tabs, as in KdbxFile.WriteEntry -----

    /// <summary>One entry without its history.</summary>
    private long Entry(PwEntry entry, int depth, Contents contents)
    {
        int inside = depth + 1;
        long size = Id(inside, "UUID") + Element(inside, "IconID", Digits((int)entry.IconId)) +
            (entry.CustomIconUuid.Equals(PwUuid.Zero) ? 0 : Id(inside, "CustomIconUUID")) +
            Element(inside, "ForegroundColor", entry.ForegroundColor.A == 255 ? 7 : 0) + Element(inside, "BackgroundColor", entry.BackgroundColor.A == 255 ? 7 : 0) +
            Element(inside, "OverrideURL", Text(entry.OverrideUrl)) + Element(inside, "Tags", Text(string.Join(';', entry.Tags)));
        if (version41)
        {
            if (!entry.QualityCheck) size += Element(inside, "QualityCheck", 5);
            if (!entry.PreviousParentGroup.Equals(PwUuid.Zero)) size += Id(inside, "PreviousParentGroup");
        }
        size += List(inside, "Times", MovedTimes.Sum(name => Element(inside + 1, name, 12)) + Flag(inside + 1, "Expires", entry.Expires) + Element(inside + 1, "UsageCount", Digits((long)entry.UsageCount)));
        foreach (var (name, value) in entry.Strings) size += Field(inside, name, value);
        foreach (var (name, binary) in entry.Binaries)
            size += List(inside, "Binary", Element(inside + 1, "Key", Text(name)) + Empty(inside + 1, "Value") + " Ref=\"\"".Length + Digits(contents.IndexOf(binary)));
        long typing = Flag(inside + 1, "Enabled", entry.AutoType.Enabled) + Element(inside + 1, "DataTransferObfuscation", Digits((int)entry.AutoType.ObfuscationOptions));
        if (entry.AutoType.DefaultSequence.Length > 0) typing += Element(inside + 1, "DefaultSequence", Text(entry.AutoType.DefaultSequence));
        foreach (var association in entry.AutoType.Associations)
            typing += List(inside + 1, "Association", Element(inside + 2, "Window", Text(association.WindowName)) + Element(inside + 2, "KeystrokeSequence", Text(association.Sequence)));
        size += List(inside, "AutoType", typing);
        if (entry.CustomData.Count > 0)
            size += List(inside, "CustomData", entry.CustomData.Sum(pair => List(inside + 1, "Item", Element(inside + 2, "Key", Text(pair.Key)) + Element(inside + 2, "Value", Text(pair.Value)))));
        return List(depth, "Entry", size);
    }

    private long Field(int depth, string name, ProtectedString value)
    {
        bool hidden = name switch
        {
            PwDefs.TitleField => protection.ProtectTitle, PwDefs.UserNameField => protection.ProtectUserName, PwDefs.PasswordField => protection.ProtectPassword,
            PwDefs.UrlField => protection.ProtectUrl, PwDefs.NotesField => protection.ProtectNotes, _ => value.IsProtected
        };
        // Not ReadString: it would leave the value without protection in memory.
        byte[] bytes = value.ReadUtf8();
        long length = hidden ? (bytes.Length + 2) / 3 * 4 : Text(bytes);
        CryptographicOperations.ZeroMemory(bytes);
        return List(depth, "String", Element(depth + 1, "Key", Text(name)) + (hidden ? (length == 0 ? Empty(depth + 1, "Value") : Element(depth + 1, "Value", length)) + " Protected=\"True\"".Length : Element(depth + 1, "Value", length)));
    }

    private static int Line(int depth) => Environment.NewLine.Length + depth;
    /// <summary>An element to which nothing was written; one with an empty text has both its tags.</summary>
    private static long Empty(int depth, string name) => Line(depth) + name.Length + "< />".Length;
    private static long Element(int depth, string name, long content) => Line(depth) + 2 * name.Length + "<></>".Length + content;
    private static long List(int depth, string name, long content) => Element(depth, name, content + Line(depth));
    private static long Id(int depth, string name) => Element(depth, name, 24); // 16 bytes in Base64.
    private static long Flag(int depth, string name, bool value) => Element(depth, name, value ? 4 : 5);
    private static int Digits(long number) => number.ToString(CultureInfo.InvariantCulture).Length;
    private static long Text(string text) => Text(Encoding.UTF8.GetBytes(text));

    private static long Text(ReadOnlySpan<byte> utf8)
    {
        long length = 0;
        for (int n = 0; n < utf8.Length; n++)
            length += utf8[n] switch
            {
                (byte)'&' => 5, (byte)'<' or (byte)'>' => 4, (byte)'\t' => 1,
                (byte)'\n' => n > 0 && utf8[n - 1] == '\r' ? 0 : Environment.NewLine.Length, (byte)'\r' => Environment.NewLine.Length,
                < 0x20 => 0, // XML cannot have it.
                _ => 1
            };
        return length;
    }
}
