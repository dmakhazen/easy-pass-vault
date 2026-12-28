using System.Security.Cryptography;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using KeePassLib;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;

namespace EasyPassVault.Core;

public sealed partial class VaultSession : IDisposable
{
    private const string KindField = "easy-pass-vault:kind";
    private const string SavedAtField = "easy-pass-vault:saved-at";
    private const string VersionField = "easy-pass-vault:version";
    // The name under which the file was written: a past file has another one. And the past files made here, see PastFile.
    private const string SavedAsField = "easy-pass-vault:saved-as";
    private const string PastFilesField = "easy-pass-vault:past-files";
    private const string JournalField = "easy-pass-vault:journal";
    // Entry custom data (hidden in other clients): when each attachment was added, by attachment name.
    private const string AddedPrefix = "easy-pass-vault:attachment-added:";
    // Entry custom data: the day chosen here and the moment written for it, "2027-01-10 2027-01-10T16:59:59Z". The standard
    // field holds only the moment, and in another time zone that moment may fall on the next day.
    private const string ExpiryDayField = "easy-pass-vault:expires-on";
    private PwDatabase database;
    private byte[] snapshot;
    private byte[] fingerprint;
    private readonly AtomicVaultFile writer;
    private bool disposed;
    private bool readOnly;
    public string FilePath { get; private set; }
    /// <summary>Size in bytes of the encrypted file as last read or written.</summary>
    public long FileSize => snapshot.Length;
    public DateTimeOffset? LastSavedAt => SavedAtOf(database);

    private static DateTimeOffset? SavedAtOf(PwDatabase db) =>
        DateTimeOffset.TryParseExact(db.CustomData.Get(SavedAtField), "O",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var savedAt) ? savedAt : null;

    /// <summary>
    /// The version of the vault: 1 for a new one, plus one for every save. Until 1.52 every changed thing counted; those numbers stay. A file written before the
    /// number was kept inside has the one of its name, or 1. A greater number in the name wins: a program older than
    /// 1.44 continues the numbers of the names and does not know about the one inside.
    /// </summary>
    public int Version => Math.Max(VaultVersions.Parse(FilePath).Number,
        StoredVersion(database));

    private static int StoredVersion(PwDatabase db) => int.TryParse(db.CustomData.Get(VersionField), NumberStyles.None, CultureInfo.InvariantCulture, out int stored) && stored > 0 ? stored : 1;

    /// <summary>
    /// The greatest version this vault is known to have had, when a past file is open: the number of a damaged main file is
    /// not used a second time. 0 when nothing is known.
    /// </summary>
    public int KnownVersion { get; private set; }

    /// <summary>The main file that could not be opened when this past file was opened instead of it.</summary>
    public string? DamagedMain { get; private set; }

    /// <summary>The past files made by this program that the vault knows of.</summary>
    public IReadOnlyList<PastFile> PastFiles => PastFile.Read(database.CustomData.Get(PastFilesField));

    private VaultSession(string path, PwDatabase db, byte[] data, AtomicVaultFile? fileWriter)
    { FilePath = Path.GetFullPath(path); database = db; snapshot = data; fingerprint = SHA256.HashData(data); writer = fileWriter ?? new(); TakeFormat(VaultFormats.Of(db)); }

    public static VaultSession Create(string path, string password, AtomicVaultFile? writer = null)
    {
        if (string.IsNullOrWhiteSpace(password)) throw new VaultException("Главный пароль не может быть пустым.");
        var db = new PwDatabase();
        try
        {
            db.New(IOConnectionInfo.FromPath(path), MakeKey(password));
            db.RootGroup.Name = "easy-pass-vault";
            db.Compression = PwCompressionAlgorithm.None; // Avoid decompression bombs and unnecessary complexity.
            db.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();
            db.KdfParameters.SetUInt64(Argon2Kdf.ParamMemory, 64UL * 1024 * 1024);
            db.KdfParameters.SetUInt64(Argon2Kdf.ParamIterations, 3);
            db.KdfParameters.SetUInt32(Argon2Kdf.ParamParallelism, 2);
            foreach (string name in new[] { "Личное", "Работа", "Заметки" })
                db.RootGroup.AddGroup(new PwGroup(true, true, name, PwIcon.Folder), true);
            byte[] bytes = Encode(db, VaultFormats.Latest, version: 1, Path.GetFileName(path), []);
            KdbxGuard.Validate(bytes);
            (writer ?? new()).Write(path, bytes, null, () => ReadsAs(bytes, db));
            return new(path, db, bytes, writer);
        }
        catch { db.Close(); throw; }
    }

    public static VaultSession Open(string path, string password, AtomicVaultFile? writer = null)
    {
        byte[] bytes;
        try { bytes = AtomicVaultFile.Read(path); }
        // Windows was stopped while the file was replaced, or the file is gone and an older one was kept; OpenPast finds the contents.
        catch (FileNotFoundException ex) when (IsKeptElsewhere(path)) { throw new VaultException(NotOpened, ex); }
        KdbxGuard.Validate(bytes);
        return new(path, Decode(bytes, MakeKey(password)), bytes, writer);
    }

    /// <summary>
    /// Opens a vault from bytes the platform has already read (Android hands out a stream, not a path).
    /// The session is for viewing only: every change is refused and nothing is ever written anywhere.
    /// <paramref name="name"/> is the file name to show. The session takes ownership of <paramref name="bytes"/>.
    /// </summary>
    public static VaultSession OpenReadOnly(byte[] bytes, string name, string password)
    {
        if (bytes.Length is < 12 or > AtomicVaultFile.MaxFileBytes)
            throw new VaultException("Недопустимый размер файла хранилища: он пустой или больше 512 МБ. Файл не расшифровывался и не изменён.");
        KdbxGuard.Validate(bytes);
        return new(name, Decode(bytes, MakeKey(password)), bytes, null) { readOnly = true };
    }

    /// <summary>
    /// Whether the password opens this vault: the encrypted bytes that were read or written last are decrypted with it, exactly as at
    /// opening and just as slowly. Needs neither the file nor its disk; the password is not compared with anything that is kept.
    /// </summary>
    public bool IsMasterPassword(string password)
    {
        ThrowIfDisposed();
        if (password.Length == 0) return false;
        try { Decode(snapshot, MakeKey(password)).Close(); return true; }
        catch (VaultException) { return false; }
    }

    private static CompositeKey MakeKey(string password)
    { var key = new CompositeKey(); key.AddUserKey(new KcpPassword(password)); return key; }

    private const string NotOpened = "Не удалось открыть хранилище: неверный главный пароль либо файл повреждён или изменён.";
    private static PwDatabase Decode(byte[] bytes, CompositeKey key)
    {
        var db = new PwDatabase { MasterKey = key };
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var file = new KdbxFile(db) { RepairMode = false };
            file.Load(stream, KdbxFormat.Default, null);
            return db;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            db.Close();
            throw new VaultException(NotOpened, ex);
        }
    }

    /// <summary>Whether the encrypted bytes open with the same key and hold the same vault.</summary>
    private static bool ReadsAs(byte[] bytes, PwDatabase expected)
    {
        try
        {
            KdbxGuard.Validate(bytes);
            var read = Decode(bytes, expected.MasterKey);
            try { return VaultComparison.Same(expected, read) && VaultHistory.SameTexts(expected, read); }
            finally { read.Close(); }
        }
        catch (VaultException) { return false; }
    }

    private static byte[] Encode(PwDatabase db, VaultFormat format, int version, string savedAs, IReadOnlyList<PastFile> past)
    {
        // A file of format v1 is written as 0.27 did it: without anything of ours that came later, and with the limits its owner has set.
        if (format != VaultFormats.First)
        {
            db.CustomData.Set(VaultFormats.Field, format.Number.ToString(CultureInfo.InvariantCulture));
            // The number of former versions is watched here. With the usual limits of KDBX, 10 versions and 6 MB, KeePassLib would
            // delete more of them by itself, already while reading.
            db.HistoryMaxItems = -1;
            db.HistoryMaxSize = -1;
            db.CustomData.Set(SavedAsField, savedAs);
            db.CustomData.Set(PastFilesField, PastFile.Write(past));
            db.CustomData.Set(VersionField, version.ToString(CultureInfo.InvariantCulture));
        }
        db.CustomData.Set(SavedAtField, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        using var stream = new MemoryStream();
        new KdbxFile(db).Save(stream, db.RootGroup, KdbxFormat.Default, null);
        return stream.ToArray();
    }

    /// <summary>What this file can hold, by its <see cref="Format"/>. What it has already and must not have stays as it is.</summary>
    public VaultFeatures Features { get; set; } = VaultFeatures.All;
    public bool HasFolderLooks { get => Features.FolderLooks; set => Features = Features with { FolderLooks = value }; }
    public bool HasBasket { get => Features.Basket; set => Features = Features with { Basket = value }; }
    private HashSet<PwGroup> BasketGroups => HasBasket ? VaultBasket.Groups(database) : [];

    /// <summary>All entries outside of the basket.</summary>
    private IEnumerable<PwEntry> LiveEntries
    {
        get { var basket = BasketGroups; return basket.Count == 0 ? database.RootGroup.GetEntries(true) : database.RootGroup.GetEntries(true).Where(entry => !basket.Contains(entry.ParentGroup)); }
    }

    /// <summary>What is in the basket. It is not in <see cref="Items"/>, in the codes, in the search or in the export.</summary>
    public IReadOnlyList<BasketItem> Basket
    {
        get
        {
            ThrowIfDisposed();
            var basket = BasketGroups;
            return basket.Count == 0 ? [] : database.RootGroup.GetEntries(true).Where(entry => basket.Contains(entry.ParentGroup)).Select(entry =>
            {
                var mark = VaultBasket.ReadMark(entry);
                return new BasketItem(ReadItem(entry, includePassword: false, VaultBasket.FolderOf(entry)), mark?.At, mark?.Days ?? 0);
            }).ToList();
        }
    }

    /// <summary>For how many days the item still stays in the basket: 0 when the next save deletes it, null when nothing deletes it by itself.</summary>
    public int? DaysLeft(BasketItem item, BasketOptions options, DateTime? now = null) => VaultBasket.DaysLeft(item.DeletedAt, item.Days, options, LastSavedAt, now ?? DateTime.UtcNow);

    public IReadOnlyList<FolderInfo> Folders
    {
        get
        {
            ThrowIfDisposed();
            var result = new List<FolderInfo>();
            var basket = BasketGroups;
            void Visit(PwGroup group, string prefix)
            {
                if (basket.Contains(group)) return;
                string name = prefix.Length == 0 ? group.Name : prefix + " / " + group.Name;
                var (color, icon) = HasFolderLooks ? FolderLooks.Read(group) : default;
                result.Add(new(group.Uuid.ToHexString(), name, group.ParentGroup.Uuid.ToHexString(), group.Name, color, icon));
                foreach (var child in group.Groups) Visit(child, name);
            }
            // Root entries from other clients remain accessible as well.
            result.Add(new(database.RootGroup.Uuid.ToHexString(), "Корень хранилища"));
            foreach (var child in database.RootGroup.Groups) Visit(child, "");
            return result;
        }
    }

    public IReadOnlyList<VaultItem> Items
    {
        get
        {
            ThrowIfDisposed();
            return LiveEntries.Where(VaultCodes.IsItem).Select(e => ReadItem(e, includePassword: false)).ToList();
        }
    }

    /// <summary>The codes of the "Authenticator (OTP)" section. They are not a part of <see cref="Items"/>.</summary>
    public IReadOnlyList<OtpCode> Codes
    {
        get
        {
            ThrowIfDisposed();
            return LiveEntries.Where(VaultCodes.IsCode).Select(VaultCodes.Read).ToList();
        }
    }

    public VaultItem GetItem(string id)
    {
        ThrowIfDisposed();
        var entry = database.RootGroup.GetEntries(true).First(e => e.Uuid.ToHexString() == id);
        return ReadItem(entry, includePassword: true);
    }

    /// <summary>
    /// The versions of an item: the former ones from the oldest, the current one last. Passwords are in them, so they are read
    /// only when the history is shown.
    /// </summary>
    public IReadOnlyList<ItemVersion> GetHistory(string id)
    {
        ThrowIfDisposed();
        return HistoryOf(database.RootGroup.GetEntries(true).First(e => e.Uuid.ToHexString() == id));
    }

    /// <summary>The same for every entry and file at once: the vault is walked through one time, not once for each of them.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ItemVersion>> GetHistories()
    {
        ThrowIfDisposed();
        return database.RootGroup.GetEntries(true).Where(VaultCodes.IsItem).ToDictionary(entry => entry.Uuid.ToHexString(), HistoryOf);
    }

    private IReadOnlyList<ItemVersion> HistoryOf(PwEntry entry)
    {
        string folder = entry.ParentGroup.Uuid.ToHexString();
        return VaultHistory.InOrder(VaultHistory.Read(entry)).Select(node => new ItemVersion(node.Key, node.Number, node.Parent, node.SavedAt,
            node.IsCurrent, VaultHistory.FolderOf(node.Source), node.Text is null ? null : ReadItem(node.Source, includePassword: true, folder, node.Text), VaultHistory.Skipped(node.Source))).ToList();
    }

    /// <summary>How many former versions the item has.</summary>
    public int HistoryCount(string id)
    {
        ThrowIfDisposed();
        return database.RootGroup.GetEntries(true).FirstOrDefault(e => e.Uuid.ToHexString() == id) is { } entry ? (int)entry.History.UCount : 0;
    }

    /// <summary>A search through the former versions of entries and files as they are now; after a save a new one is needed.</summary>
    public FormerSearch SearchFormer() { ThrowIfDisposed(); return new(LiveEntries.Where(VaultCodes.IsItem).ToList()); }

    /// <summary>How many former versions all the entries and files have together, also those made by other programs.</summary>
    public int FormerVersions { get { ThrowIfDisposed(); return database.RootGroup.GetEntries(true).Sum(e => (int)e.History.UCount); } }

    /// <summary>What was changed by every save, the oldest first.</summary>
    public IReadOnlyList<JournalEntry> Journal { get { ThrowIfDisposed(); return JournalEntry.Read(database.CustomData.Get(JournalField)); } }

    /// <summary>The encrypted file as it was last read or written and checked, for the copy on another disk. It shares the bytes and does not copy them.</summary>
    public VaultImage Image { get { ThrowIfDisposed(); return new(Path.GetFileName(FilePath), Version, snapshot, Convert.ToHexString(fingerprint), IsViewOnly); } }

    /// <summary>What takes up the space in <see cref="FileSize"/>. It is counted by the returned object, also on another thread.</summary>
    public VaultSizeCount CountSize() { ThrowIfDisposed(); return new(database, snapshot); }

    internal static ItemKind KindOf(PwEntry entry) => entry.Strings.ReadSafe(KindField) == "text" ? ItemKind.Text : ItemKind.Login;

    private VaultItem ReadItem(PwEntry entry, bool includePassword, string? folderId = null, string? text = null) =>
        new(entry.Uuid.ToHexString(), folderId ?? entry.ParentGroup.Uuid.ToHexString(),
            entry.Strings.ReadSafe(KindField) == "text" ? ItemKind.Text : ItemKind.Login,
            entry.Strings.ReadSafe(PwDefs.TitleField), entry.Strings.ReadSafe(PwDefs.UserNameField),
            includePassword ? entry.Strings.ReadSafe(PwDefs.PasswordField) : "",
            entry.Strings.ReadSafe(PwDefs.UrlField), text ?? VaultHistory.TextOf(entry))
        {
            // KDBX keeps the time of the last change of every entry; sorting by date uses it as is.
            Modified = DateTime.SpecifyKind(entry.LastModificationTime, DateTimeKind.Utc),
            PasswordSet = !includePassword && !entry.Strings.GetSafe(PwDefs.PasswordField).IsEmpty,
            Expires = Features.Expiry ? ReadExpiry(entry) : null,
            // The bytes stay in KeePassLib's protected binaries; the item only holds references to them.
            Attachments = VaultAttachments.Sorted(entry.Binaries.Select(pair => new VaultAttachment(pair.Key,
                new AttachmentContent(pair.Value), ReadAddedTime(entry, pair.Key))))
        };

    private static string ExpiryMoment(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    internal static DateOnly? ReadExpiry(PwEntry entry)
    {
        if (!entry.Expires) return null;
        // The note about the day counts only while no other program has changed the moment.
        string[] note = (entry.CustomData.Get(ExpiryDayField) ?? "").Split(' ');
        return note.Length == 2 && note[1] == ExpiryMoment(entry.ExpiryTime) &&
            DateOnly.TryParseExact(note[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : Expiry.FromUtc(entry.ExpiryTime, TimeZoneInfo.Local);
    }

    private static void WriteExpiry(PwEntry entry, DateOnly? day)
    {
        if (day == ReadExpiry(entry)) return; // A time of the day set by another program stays as it is.
        entry.Expires = day is not null;
        entry.CustomData.Remove(ExpiryDayField);
        if (day is not { } date) return;
        entry.ExpiryTime = Expiry.ToUtc(date, TimeZoneInfo.Local);
        entry.CustomData.Set(ExpiryDayField, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + ExpiryMoment(entry.ExpiryTime));
    }

    public void ExportText(string path)
    {
        ThrowIfDisposed();
        path = Path.GetFullPath(path);
        if (!Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            throw new VaultException("Выберите текстовый файл с расширением .txt.");
        var folders = Folders.ToDictionary(folder => folder.Id, folder => folder.Name);
        var items = LiveEntries.Where(VaultCodes.IsItem).Select(entry =>
        {
            var item = ReadItem(entry, includePassword: true);
            // Attachments are never exported: only the name and the size of each one.
            return new { Folder = folders[item.FolderId], Kind = item.Kind.ToString(), item.Title, item.Login, item.Password, item.Site, item.Text,
                Expires = item.Expires?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Attachments = item.Attachments.Select(attachment => new { attachment.Name, attachment.Size }).ToArray() };
        });
        // The keys of one-time codes are never exported either: only the title and the login of each code.
        var codes = Codes.Select(code => new { Kind = "Otp", code.Title, code.Login });
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
                JsonSerializer.Serialize(output, items.Cast<object>().Concat(codes), new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    public void SaveItem(VaultItem item) => SaveItems([item]);

    /// <summary>Encrypts and writes the changes into the currently open file.</summary>
    public void SaveItems(IReadOnlyList<VaultItem> items, IReadOnlyList<OtpChange>? codes = null) =>
        SaveChanges(new() { Items = items, Codes = codes ?? [] });

    /// <summary>
    /// Writes everything that waited for "Save" in one operation; <see cref="Version"/> grows by one, however much has changed.
    /// The new file is read back and compared before it takes the place of the open one. With <paramref name="versionInName"/>
    /// it is {name}_v{N}.kdbx next to the open file, which is then deleted for good if nobody has changed it.
    /// With <paramref name="folder"/> it goes there under a free name and the open file stays where it is.
    /// If any part cannot be written, nothing is: the file on disk and the version stay as they were.
    /// </summary>
    /// <returns>The file that had to be deleted after the save and could not be; usually null.</returns>
    /// <exception cref="SaveException">The new file could not be written, checked or put in place.</exception>
    public string? SaveChanges(VaultChanges changes, bool versionInName = false, string? folder = null, Action<SaveProgress>? progress = null) =>
        SaveChanges(changes, new SaveOptions { VersionInName = versionInName, Folder = folder, Progress = progress }).NotDeleted;

    /// <summary>
    /// The same with past files: the previous contents stay next to the vault as {name}_v{N}.kdbx, and after a complete
    /// save the oldest of the past files made here are deleted until <see cref="SaveOptions.PastFiles"/> are left.
    /// </summary>
    public SaveResult SaveChanges(VaultChanges changes, SaveOptions options) => changes.Count == 0 ? new() : Save(changes, options, Format, Features);

    private SaveResult Save(VaultChanges changes, SaveOptions options, VaultFormat format, VaultFeatures features)
    {
        if (changes.Items.Any(item => !item.HasContent))
            throw new VaultException("Заполните хотя бы одно поле.");
        // The window does not offer them there. If something still asks for them, a refused save is better than one that leaves them out.
        if (!features.Codes && changes.Codes.Count > 0 || !features.Basket && changes.ReturnedItems.Count > 0 || !features.History && changes.ForgetHistory)
            throw new InvalidOperationException("The format of the vault cannot hold this.");
        return Commit((db, number) =>
        {
            // One save is one version: everything written now gets the same number and the same time.
            var now = DateTime.UtcNow;
            now = new(now.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc); // KDBX keeps whole seconds.
            var journal = JournalEntry.Read(db.CustomData.Get(JournalField)).ToList();
            var before = db.RootGroup.GetGroups(true).ToDictionary(group => group.Uuid.ToHexString(), group => (group.Name, Parent: group.ParentGroup.Uuid.ToHexString(), Look: FolderLooks.Read(group)));
            var earlier = journal;
            if (changes.ForgetHistory)
            {
                // First of all: the edits of this save may already make new former versions, if the history is on.
                int forgotten = VaultHistory.Forget(db);
                journal = [new(number, now, JournalTarget.History, JournalAction.Deleted, "", "", WasKey: forgotten.ToString(CultureInfo.InvariantCulture))];
            }
            // New and moved folders come before the items in them, deleted folders after everything has left them.
            PlaceFolders(db, changes.Folders, features.FolderLooks);
            foreach (var (id, state) in changes.Folders)
            {
                bool known = before.TryGetValue(id, out var was);
                string look = state is not null && known && features.FolderLooks ? FolderLooks.Changed(was.Look, state) : "";
                var action = state is null ? JournalAction.Deleted : !known ? JournalAction.Created : was.Parent != state.ParentId ? JournalAction.Moved
                    : was.Name == state.Name && look.Length > 0 ? JournalAction.Edited : JournalAction.Renamed;
                journal.Add(new(number, now, JournalTarget.Folder, action, id, state?.Name ?? was.Name ?? "", look, Folder: state is null ? "" : FolderPath(FindGroup(db, state.ParentId))));
            }
            JournalTarget TargetOf(PwEntry entry) => entry.Strings.ReadSafe(KindField) == "text" ? JournalTarget.File : JournalTarget.Entry;
            JournalEntry Gone(PwEntry entry, int version, string how) => new(version, now, TargetOf(entry), JournalAction.Deleted, entry.Uuid.ToHexString(), entry.Strings.ReadSafe(PwDefs.TitleField), how);
            // An item that was edited too leaves the basket below, with its edits.
            foreach (var (id, folder) in changes.ReturnedItems.Where(pair => changes.Items.All(item => item.Id != pair.Key)))
            {
                var entry = db.RootGroup.GetEntries(true).First(e => e.Uuid.ToHexString() == id);
                VaultBasket.Return(entry, FindGroup(db, folder));
                journal.Add(new(number, now, TargetOf(entry), JournalAction.Moved, id, entry.Strings.ReadSafe(PwDefs.TitleField), "f", WasKey: JournalEntry.FromBasket, Folder: FolderPath(entry.ParentGroup)));
            }
            foreach (var item in changes.Items) journal.Add(WriteItem(db, item, number, changes.Restored.GetValueOrDefault(item.Id), options.History, now, features));
            foreach (string id in changes.DeletedItems)
            {
                var entry = db.RootGroup.GetEntries(true).First(e => e.Uuid.ToHexString() == id);
                if (features.Basket && options.Basket is { Days: > 0 } basket) journal.Add(Gone(VaultBasket.Put(db, entry, basket, now), number, JournalEntry.ToBasket));
                else { journal.Add(Gone(entry, number, "")); RemoveItem(db, id); }
            }
            foreach (string id in changes.PurgedItems)
            {
                var entry = db.RootGroup.GetEntries(true).First(e => e.Uuid.ToHexString() == id);
                journal.Add(Gone(entry, number, JournalEntry.ForGood));
                if (features.Basket && VaultBasket.Groups(db).Contains(entry.ParentGroup)) VaultBasket.Delete(db, entry); else RemoveItem(db, id);
            }
            foreach (var code in changes.Codes)
            {
                var entry = db.RootGroup.GetEntries(true).FirstOrDefault(e => e.Uuid.ToHexString() == code.Id);
                journal.Add(new(number, now, JournalTarget.Code, code.Code is null ? JournalAction.Deleted : entry is null ? JournalAction.Created : JournalAction.Edited, code.Id,
                    code.Code?.Title ?? entry?.Strings.ReadSafe(PwDefs.TitleField) ?? ""));
                VaultCodes.Apply(db, code);
            }
            if (features.Basket && options.Basket is { } terms)
            {
                // They are not edits of the user: every one is only a line of this save.
                var gone = VaultBasket.Groups(db).SelectMany(group => group.Entries).Where(entry => VaultBasket.ReadMark(entry) is { } mark &&
                    VaultBasket.DaysLeft(mark.At, mark.Days, terms, LastSavedAt, now) == 0).ToList();
                foreach (var entry in gone) { journal.Add(Gone(entry, number, JournalEntry.ByTime)); VaultBasket.Delete(db, entry); }
                if (gone.Count + changes.PurgedItems.Count > 0) VaultBasket.DeleteEmptyFolders(db);
            }
            RemoveFolders(db, changes.Folders.Where(change => change.State is null).Select(change => change.Id).ToHashSet());
            if (changes.ForgetHistory) journal = [.. VaultHistory.WithoutFormerWords(earlier, db, group => FolderPath(group)), .. journal];
            if (features.Versions) db.CustomData.Set(JournalField, JournalEntry.Write(journal));
        }, options, format);
    }

    /// <summary>The folder with all those above it, without the root.</summary>
    private static string FolderPath(PwGroup group) => group.ParentGroup is null ? "" : FolderPath(group.ParentGroup) is { Length: > 0 } above ? above + " / " + group.Name : group.Name;

    private static void PlaceFolders(PwDatabase db, IReadOnlyList<FolderChange> changes, bool looks)
    {
        var root = db.RootGroup;
        var groups = root.GetGroups(true).ToDictionary(group => group.Uuid.ToHexString());
        var moved = new List<(PwGroup Group, string ParentId, PwGroup? Previous)>();
        foreach (var (id, state) in changes)
        {
            if (state is null) continue;
            if (string.IsNullOrWhiteSpace(state.Name)) throw new VaultException("Введите название папки.");
            if (id == root.Uuid.ToHexString()) throw new VaultException("Нельзя переместить корень, папку в себя или в её подпапку.");
            if (!groups.TryGetValue(id, out var group))
            {
                group = new PwGroup(false, true, state.Name, PwIcon.Folder) { Uuid = new PwUuid(Convert.FromHexString(id)) };
                groups.Add(id, group);
                if (looks) FolderLooks.Write(group, state);
                moved.Add((group, state.ParentId, null));
                continue;
            }
            if (group.Name != state.Name) { group.Name = state.Name; group.Touch(true); }
            if (looks) FolderLooks.Write(group, state);
            if (group.ParentGroup.Uuid.ToHexString() != state.ParentId) moved.Add((group, state.ParentId, group.ParentGroup));
        }
        // A ring of folders would hang in the air, outside of the root.
        var parents = groups.ToDictionary(pair => pair.Key, pair => pair.Value.ParentGroup?.Uuid.ToHexString());
        foreach (var (group, parentId, _) in moved) parents[group.Uuid.ToHexString()] = parentId;
        foreach (var (group, _, _) in moved)
        {
            int steps = 0;
            for (string? id = group.Uuid.ToHexString(); id is not null; id = parents.GetValueOrDefault(id))
                if (++steps > parents.Count + 1) throw new VaultException("Нельзя переместить корень, папку в себя или в её подпапку.");
        }
        // All of them leave their places first: folders that change places with each other never meet on the way.
        foreach (var (group, _, previous) in moved) previous?.Groups.Remove(group);
        foreach (var (group, parentId, previous) in moved)
        {
            var parent = parentId == root.Uuid.ToHexString() ? root : groups.GetValueOrDefault(parentId) ?? throw new VaultException("Папка не найдена.");
            parent.AddGroup(group, true, previous is not null);
            if (previous is not null) group.PreviousParentGroup = previous.Uuid;
        }
    }

    private static void RemoveFolders(PwDatabase db, HashSet<string> ids)
    {
        if (ids.Contains(db.RootGroup.Uuid.ToHexString())) throw new VaultException("Корневую папку удалить нельзя.");
        // Children first: a folder is deleted only when it is empty by then.
        foreach (var group in db.RootGroup.GetGroups(true).Where(group => ids.Contains(group.Uuid.ToHexString())).Reverse().ToList())
        {
            // One-time codes are not seen in folders. If another program has moved one here, it goes back to the root.
            foreach (var code in group.Entries.Where(entry => !VaultCodes.IsItem(entry)).ToList())
            { group.Entries.Remove(code); db.RootGroup.AddEntry(code, true, true); }
            if (!IsFolderEmpty(group)) throw new VaultException("Сначала удалите или переместите содержимое папки.");
            group.ParentGroup.Groups.Remove(group);
            db.DeletedObjects.Add(new PwDeletedObject(group.Uuid, DateTime.UtcNow));
        }
    }

    /// <summary>A file of the same series with a greater number in its name, if one exists.</summary>
    public string? NewerVersionPath
    {
        get { ThrowIfDisposed(); return VaultVersions.FindNewer(FilePath, Version); }
    }

    private static JournalEntry WriteItem(PwDatabase db, VaultItem item, int number, string? restored, HistoryOptions history, DateTime now, VaultFeatures features)
    {
        var group = FindGroup(db, item.FolderId);
        var entry = db.RootGroup.GetEntries(true).FirstOrDefault(e => e.Uuid.ToHexString() == item.Id);
        var target = item.Kind == ItemKind.Text ? JournalTarget.File : JournalTarget.Entry;
        string folder = FolderPath(group), key = number.ToString(CultureInfo.InvariantCulture);
        if (entry is null)
        {
            entry = new PwEntry(false, true) { Uuid = new PwUuid(Convert.FromHexString(item.Id)) };
            group.AddEntry(entry, true);
            Write();
            if (features.History) VaultHistory.Start(entry, folder, number, now);
            return new(number, now, target, JournalAction.Created, item.Id, item.Title, VersionKey: key, Folder: folder);
        }
        bool moves = entry.ParentGroup != group;
        if (!features.History)
        {
            // As 0.27 did it. The former versions another program has made stay, and none is added.
            if (moves) { entry.ParentGroup.Entries.Remove(entry); group.AddEntry(entry, true); }
            Write();
            return new(number, now, target, JournalAction.Edited, item.Id, item.Title);
        }
        var (action, fields, version, was) = VaultHistory.Update(entry, item, folder, moves, number, restored, history, now, () =>
        {
            if (moves) { entry.ParentGroup.Entries.Remove(entry); group.AddEntry(entry, true); VaultBasket.Forget(entry); }
            Write();
        });
        return new(number, now, target, action, item.Id, item.Title, fields, version, was, folder);

        void Write()
        {
            entry.Strings.Set(PwDefs.TitleField, new ProtectedString(true, item.Title));
            entry.Strings.Set(PwDefs.UserNameField, new ProtectedString(true, item.Login));
            entry.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, item.Password));
            entry.Strings.Set(PwDefs.UrlField, new ProtectedString(true, item.Site));
            // As the file will give it back: KDBX keeps a note as plain XML text, with "\n" for every line break.
            entry.Strings.Set(PwDefs.NotesField, new ProtectedString(true, VaultComparison.Plain(item.Text)));
            entry.Strings.Set(KindField, new ProtectedString(false, item.Kind == ItemKind.Text ? "text" : "login"));
            WriteAttachments(entry, item.Attachments);
            if (features.Expiry) WriteExpiry(entry, item.Expires);
            entry.Touch(true);
        }
    }

    // Standard KDBX 4 entry binaries: other clients see them as ordinary attachments.
    private static void WriteAttachments(PwEntry entry, IReadOnlyList<VaultAttachment> attachments)
    {
        if (attachments.Select(a => a.Name).Distinct(StringComparer.Ordinal).Count() != attachments.Count ||
            attachments.Any(a => string.IsNullOrWhiteSpace(a.Name)))
            throw new VaultException("У вложений одной записи имена должны быть разными и непустыми.");
        entry.Binaries.Clear();
        foreach (var attachment in attachments) entry.Binaries.Set(attachment.Name, attachment.Content.Binary);
        foreach (string key in entry.CustomData.Select(pair => pair.Key).Where(key => key.StartsWith(AddedPrefix, StringComparison.Ordinal)).ToList())
            entry.CustomData.Remove(key);
        foreach (var attachment in attachments.Where(a => a.Added is not null))
            entry.CustomData.Set(AddedPrefix + attachment.Name,
                attachment.Added!.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
    }

    private static DateTime? ReadAddedTime(PwEntry entry, string name) =>
        DateTime.TryParseExact(entry.CustomData.Get(AddedPrefix + name), "O", CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var added) ? added : null;

    public void DeleteItem(string id) => SaveChanges(new() { DeletedItems = [id] });

    private static void RemoveItem(PwDatabase db, string id)
    {
        var entry = db.RootGroup.GetEntries(true).First(e => e.Uuid.ToHexString() == id);
        if (VaultCodes.IsCode(entry)) { VaultCodes.DeleteItemPart(entry); return; }
        entry.ParentGroup.Entries.Remove(entry);
        db.DeletedObjects.Add(new PwDeletedObject(entry.Uuid, DateTime.UtcNow));
    }

    public void AddFolder(string name, string? parentId = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new VaultException("Введите название папки.");
        Commit(db =>
        {
            var parent = parentId is null ? db.RootGroup : FindGroup(db, parentId);
            parent.AddGroup(new PwGroup(true, true, name.Trim(), PwIcon.Folder), true);
        });
    }

    public void RenameFolder(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new VaultException("Введите название папки.");
        Commit(db => { var group = FindGroup(db, id); group.Name = name.Trim(); group.Touch(true); });
    }

    public void MoveFolder(string id, string destinationId) => Commit(db =>
    {
        var folder = FindGroup(db, id);
        var destination = FindGroup(db, destinationId);
        if (folder == db.RootGroup || folder == destination || destination.IsContainedIn(folder))
            throw new VaultException("Нельзя переместить корень, папку в себя или в её подпапку.");

        var previousParent = folder.ParentGroup;
        previousParent.Groups.Remove(folder);
        destination.AddGroup(folder, true, true);
        folder.PreviousParentGroup = previousParent.Uuid;
    });

    public bool IsFolderEmpty(string id)
    {
        ThrowIfDisposed();
        return IsFolderEmpty(FindGroup(database, id));
    }

    private static bool IsFolderEmpty(PwGroup group) => group.Entries.UCount == 0 && group.Groups.UCount == 0;

    public void DeleteFolder(string id) => Commit(db =>
    {
        var group = FindGroup(db, id);
        if (group == db.RootGroup) throw new VaultException("Корневую папку удалить нельзя.");
        if (!IsFolderEmpty(group)) throw new VaultException("Сначала удалите или переместите содержимое папки.");
        group.ParentGroup.Groups.Remove(group);
        db.DeletedObjects.Add(new PwDeletedObject(group.Uuid, DateTime.UtcNow));
    });

    private static PwGroup FindGroup(PwDatabase db, string id) =>
        db.RootGroup.Uuid.ToHexString() == id ? db.RootGroup :
        db.RootGroup.GetGroups(true).FirstOrDefault(g => g.Uuid.ToHexString() == id) ?? throw new VaultException("Папка не найдена.");

    private SaveResult Commit(Action<PwDatabase> change) => Commit((db, _) => change(db), new(), Format);

    /// <param name="change">Gets the vault and the number it will have.</param>
    private SaveResult Commit(Action<PwDatabase, int> change, SaveOptions options, VaultFormat format)
    {
        ThrowIfDisposed();
        if (readOnly) throw new VaultException("Хранилище открыто только для просмотра. Изменения не записаны.");
        // No way of saving goes past this line: neither a newer file nor one that would replace it is written.
        if (IsNewerFormat || options.Main is { IsNewerFormat: true }) throw new VaultException(NewerFormat);
        bool versions = format != VaultFormats.First;
        // In v1 the vault is one file: under its own name, with nothing left beside it. A damaged main file is still kept, see below.
        if (!versions) options = options with { VersionInName = false, PastFiles = 0 };
        // The only file from before an update is not written: the edits get a file of their own next to it, or in the chosen folder.
        if (IsKeptOriginal && options.Main is null) options = options with { Folder = options.Folder ?? Path.GetDirectoryName(FilePath), VersionInName = false };
        // Work on a separate decrypted database. IO failure never commits UI edits in memory.
        PwDatabase candidate = Decode(snapshot, database.MasterKey);
        try
        {
            var main = options.Folder is null ? options.Main : null;
            // A former copy may have a name of its own, "demo_v11 (2).kdbx"; the series is that of the main file.
            string name = VaultVersions.Parse(main?.Path ?? FilePath).BaseName, directory = options.Folder is null ? Path.GetDirectoryName(FilePath)! : Path.GetFullPath(options.Folder);
            string series = VaultVersions.PathFor(directory, name, 1); // Stands for all of them; there may be no such file.
            // A main file with a number in its name is never replaced from a past version: the next number gets a file of its own.
            if (main is not null && VaultVersions.Parse(main.Path).Number > 0) options = options with { VersionInName = true };
            var leftovers = options.Folder is null ? PlanLeftovers(main?.Path ?? FilePath, all: main is { State: not MainState.Healthy }, options.VersionInName, keep: options.PastFiles > 0) : [];
            if (options.Folder is null) KnownVersion = Math.Max(KnownVersion, LeftoverVersion(main?.Path ?? FilePath));
            // The same number goes inside and into the name. An older version saved as a new file continues after the
            // greatest number in the folder, so nothing existing is overwritten and no number is used twice.
            int NextNumber() => VaultVersions.Next(Math.Max(Version, options.Folder is null ? KnownVersion : 0),
                // A format without numbers knows none: with the update the number goes on after those next to the vault.
                options.VersionInName || main is not null || format != Format ? VaultVersions.LatestNumber(series) : 0);
            int number = NextNumber();
            string destination = options.VersionInName ? VaultVersions.PathFor(directory, name, number)
                : options.Folder is not null ? Path.Combine(directory, FreeName(directory, EditsName))
                : main?.Path ?? FilePath;
            change(candidate, number);
            var (then, past) = options.Folder is null ? PlanFiles(options, main, directory, name, destination, leftovers) : (new(), []);

            byte[] bytes = Encode(candidate, format, number, Path.GetFileName(destination), past);
            KdbxGuard.Validate(bytes);
            bool Verify() => ReadsAs(bytes, candidate);
            AtomicVaultFile.Written written;
            if (options.VersionInName)
                written = writer.WriteNew(VaultVersions.LockPath(series),
                    () => NextNumber() == number ? destination : throw new VaultException(VaultVersions.NewerVersionExists), bytes, Verify, then, options.Progress);
            else if (options.Folder is not null || main is { State: MainState.Missing })
                written = writer.WriteNew(destination + ".epv-lock", () => destination, bytes, Verify, then, options.Progress);
            else if (main is { State: MainState.Unreadable })
                written = writer.WriteOverUnreadable(destination, bytes, main.Hash, Verify, options.Progress, then);
            else written = writer.Write(destination, bytes, main?.Hash ?? fingerprint, Verify, options.Progress, then);
            int previousVersion = Version;
            database.Close(); database = candidate;
            TakeFormat(VaultFormats.Of(candidate));
            FilePath = written.Path;
            KnownVersion = 0; DamagedMain = null;
            // The former bytes are not cleared: they are the encrypted file, and a slow copy may still be writing them.
            snapshot = bytes; fingerprint = SHA256.HashData(bytes);
            ApplyLeftovers(leftovers, previousVersion);
            return written.Result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { candidate.Close(); throw AtomicVaultFile.Describe(ex); }
        catch { candidate.Close(); throw; }
    }

    private static string FreeName(string directory, string wanted) =>
        VaultAttachments.UniqueName(Directory.EnumerateFiles(directory).Select(file => Path.GetFileName(file)), wanted);

    /// <summary>What becomes of the previous file and of the past ones, and the list of past files for the new file.</summary>
    private (AtomicVaultFile.Aftermath Then, IReadOnlyList<PastFile> Past) PlanFiles(SaveOptions options, MainFile? main, string directory, string name, string destination, IReadOnlyList<LeftoverPlan> leftovers)
    {
        bool keep = options.PastFiles > 0, marked = database.CustomData.Get(SavedAsField) is not null;
        void DropUnmarked(List<PastFile> files) { if (!formatWritten || main is not null) files.RemoveAll(file => LookInto(Path.Combine(directory, file.Name)) is not { State: Inside.Readable, Marked: true }); }
        string openName = Path.GetFileName(FilePath);
        // The list goes along when the file is copied. In a copy with another name it means files of the other vault: they are not ours.
        var past = PastFiles.Concat(main?.Past ?? []).Where(file => VaultVersions.ParseCopy(file.Name).BaseName.Equals(name, StringComparison.OrdinalIgnoreCase))
            .Where(file => File.Exists(Path.Combine(directory, file.Name))).DistinctBy(file => file.Name, StringComparer.OrdinalIgnoreCase).ToList();
        // Saves of 1.47 to 1.53 have put files from before the marks into the list, although they may be the user's own. The number of the
        // format appears in the vault once, and with it such files leave the list. They stay on the disk.
        DropUnmarked(past);
        past.AddRange(leftovers.Select(plan => plan.Past).OfType<PastFile>()); // They get these names after the save.
        void Track(string file, int version, byte[] hash) { past.RemoveAll(other => other.Name.Equals(file, StringComparison.OrdinalIgnoreCase)); past.Add(new(file, version, Convert.ToHexString(hash))); }
        string PastName(int version) => FreeName(directory, Path.GetFileName(VaultVersions.PathFor(directory, name, version)));

        var then = new AtomicVaultFile.Aftermath();
        if (main is null)
        {
            string pastName = VaultVersions.Parse(FilePath).Number == Version ? openName : PastName(Version);
            if (!options.VersionInName)
            {
                if (keep)
                {
                    pastName = PastName(Version);
                    // The contents without the marks may be the only file of the former kind: they get the name and are never deleted here.
                    if (marked) Track(pastName, Version, fingerprint);
                    then = then with { KeepReplacedAs = Path.Combine(directory, pastName) };
                }
            }
            else if (!keep) then = then with { Delete = (FilePath, fingerprint) };
            // A file from before the marks could be one of those the user keeps: it stays under its own name and is never deleted here.
            else if (marked)
            {
                Track(pastName, Version, fingerprint);
                if (pastName != openName) then = then with { Rename = (FilePath, fingerprint, Path.Combine(directory, pastName)) };
            }
        }
        else
        {
            // A past version is open. Its file is not touched, and the main one stays too: as a past file, or as a damaged one.
            if (marked && !VaultVersions.IsFormerFormat(openName) && !SaveLeftovers.IsOf(FilePath, main.Path)) Track(openName, Version, fingerprint);
            if (main.State == MainState.Unreadable && !options.VersionInName)
                then = then with { KeepReplacedAs = Path.Combine(directory, FreeName(directory, string.Create(CultureInfo.InvariantCulture, $"{name}_damaged_{DateTime.Today:yyyy-MM-dd}.kdbx"))) };
            else if (main.State == MainState.Healthy)
            {
                string mainName = Path.GetFileName(main.Path);
                string pastName = options.VersionInName && VaultVersions.Parse(mainName).Number == main.Version ? mainName : PastName(main.Version);
                if (main.Marked) Track(pastName, main.Version, main.Hash!);
                if (!options.VersionInName) then = then with { KeepReplacedAs = Path.Combine(directory, pastName) };
                else if (main.Marked && pastName != mainName) then = then with { Rename = (main.Path, main.Hash!, Path.Combine(directory, pastName)) };
            }
        }
        if (keep)
        {
            var extra = past.OrderByDescending(file => file.Version).Skip(options.PastFiles).Reverse()
                .Where(file => !file.Name.Equals(openName, StringComparison.OrdinalIgnoreCase) && !Path.Combine(directory, file.Name).Equals(destination, StringComparison.OrdinalIgnoreCase)).ToList();
            // Whoever changed a past file has made it their own: it is not counted any more.
            foreach (var file in extra.Where(file => IsChanged(Path.Combine(directory, file.Name), file.Hash)).ToList()) { extra.Remove(file); past.Remove(file); }
            // The ones to delete stay in the list: if that does not work now, the next save tries again.
            then = then with { DeleteOld = extra.Select(file => (Path.Combine(directory, file.Name), Convert.FromHexString(file.Hash))).ToList() };
        }
        return (then, past);
    }

    private static bool IsChanged(string path, string hash)
    {
        try { return File.Exists(path) && !AtomicVaultFile.IsUnchanged(path, Convert.FromHexString(hash)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } // Cannot be told now; it is checked again before deleting.
    }

    // ----- Past versions and a damaged main file -----

    /// <summary>
    /// The main file, when the open one is a past version of it; null when the open one is the main one, which is nearly always.
    /// A file written since 1.47 knows its own name. An older one is a past file only if the main one has it in its list (written by 1.47 to 1.53).
    /// Other files are decrypted here only when the open one is not the main one or is older than the marks.
    /// </summary>
    public MainFile? FindMain()
    {
        ThrowIfDisposed();
        try
        {
            if (FinishReplacement()) return null; // Only if the name could not be given back when the file was opened.
            if (DamagedMain is { } damaged) return ReadMain(damaged);
            if (Format == VaultFormats.First) return null; // Without the marks a file is a vault of its own.
            string directory = Path.GetDirectoryName(FilePath)!, openName = Path.GetFileName(FilePath), name = VaultVersions.ParseCopy(FilePath).BaseName;
            string plain = Path.Combine(directory, name + ".kdbx");
            bool SameSeries(string other) => VaultVersions.Parse(other).BaseName.Equals(name, StringComparison.OrdinalIgnoreCase);
            if (database.CustomData.Get(SavedAsField) is { } savedAs)
            {
                bool renamed = !savedAs.Equals(openName, StringComparison.OrdinalIgnoreCase) && savedAs == Path.GetFileName(savedAs) && SameSeries(savedAs);
                string main = Path.Combine(directory, renamed ? savedAs : openName);
                if (renamed && File.Exists(main))
                {
                    var found = ReadMain(main);
                    if (found.State != MainState.Healthy || found.Root == Root) return found;
                    (KnownVersion, renamed) = (0, false); // Another vault has the name now; this file is one of its own.
                }
                // Only a numbered file can be behind another number: next to demo.kdbx the numbers may be files the user keeps from
                // before. For the same reason the greater number has to be written since the marks, or not open at all.
                if (VaultVersions.Parse(FilePath).Number > 0 && FindNewerMain() is { } newer) return newer;
                KnownVersion = renamed ? 0 : LeftoverVersion(FilePath);
                return renamed ? ReadMain(main) : null;
            }
            string hash = Convert.ToHexString(fingerprint);
            foreach (string? candidate in new[] { plain, VaultVersions.FindNewer(FilePath, Version) })
                if (candidate is not null && !candidate.Equals(FilePath, StringComparison.OrdinalIgnoreCase) && File.Exists(candidate) &&
                    ReadMain(candidate) is { State: MainState.Healthy } main && main.Past.Any(file => file.Hash == hash && file.Name.Equals(openName, StringComparison.OrdinalIgnoreCase)))
                    return main;
            KnownVersion = LeftoverVersion(FilePath);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw AtomicVaultFile.Describe(ex); }
    }

    private MainFile ReadMain(string path)
    {
        if (!File.Exists(path))
        {
            // The numbers of an unfinished save are not used a second time.
            KnownVersion = Math.Max(KnownVersion, LeftoverVersion(path));
            return new(path, MainState.Missing, 0);
        }
        byte[]? bytes = null;
        try
        {
            bytes = AtomicVaultFile.Read(path);
            KdbxGuard.Validate(bytes);
            var db = Decode(bytes, database.MasterKey);
            try
            {
                int version = Math.Max(VaultVersions.Parse(path).Number, StoredVersion(db));
                KnownVersion = Math.Max(KnownVersion, version);
                return new(path, MainState.Healthy, version)
                {
                    IsNewerFormat = VaultFormats.Of(db).Known is null, Root = db.RootGroup.Uuid.ToHexString(), Hash = SHA256.HashData(bytes), Marked = db.CustomData.Get(SavedAsField) is not null, Past = PastFile.Read(db.CustomData.Get(PastFilesField))
                };
            }
            finally { db.Close(); }
        }
        catch (Exception ex) when (ex is VaultException || AtomicVaultFile.IsDamagedDisk(ex))
        {
            KnownVersion = Math.Max(KnownVersion, VaultVersions.Parse(path).Number);
            return new(path, MainState.Unreadable, KnownVersion) { OtherPassword = IsOtherPassword(ex), Hash = bytes is null ? null : SHA256.HashData(bytes) };
        }
    }

    /// <summary>Whether a file that did not open may be damaged: not when it is missing, held or forbidden.</summary>
    public static bool MayBeDamaged(Exception ex) => ex is VaultException || AtomicVaultFile.IsDamagedDisk(ex);

    /// <summary>
    /// The files of the same vault next to <paramref name="path"/> that the password opens, the newest first, also those of an
    /// unfinished save. That some do means: the password is right and <paramref name="path"/> is damaged or has lost its name. Files that
    /// may be of another vault come later, and the ones kept by an update of the format last, see <see cref="MayBeOtherVault"/>. An empty list does not tell a wrong password from a damaged file.
    /// </summary>
    /// <param name="knownVersion">The last version the main file is known to have had, or 0.</param>
    public static IReadOnlyList<VaultSession> OpenPast(string path, string password, int knownVersion)
    {
        const int most = 10; const long large = 20 * 1024 * 1024; // Each try costs a part of a second and memory.
        path = Path.GetFullPath(path);
        int known = Math.Max(knownVersion, VaultVersions.Parse(path).Number);
        var files = SaveLeftovers.Of(path).Select(leftover => new VaultVersions.VersionFile(leftover.Path, 0, default, new FileInfo(leftover.Path).Length, false, false))
            .Concat(VaultVersions.List(path, 0).Where(file => !file.IsCurrent)).Take(most)
            .Concat(VaultVersions.FormerFormats(path).TakeLast(most).Select(file => new VaultVersions.VersionFile(file, 0, default, new FileInfo(file).Length, false, false))).ToList();
        var opened = new System.Collections.Concurrent.ConcurrentBag<VaultSession>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = files.Any(file => file.Size > large) ? 1 : 4 }, file =>
        {
            try { var session = Open(file.Path, password); if (VaultVersions.IsFormerFormat(file.Path)) session.DamagedMain = path; opened.Add(session); }
            catch (Exception ex) when (ex is VaultException or IOException or UnauthorizedAccessException) { }
        });
        var ours = OfThisVault(path, opened).ToList();
        foreach (var session in ours.Where(session => !session.MayBeOtherVault || session.IsFormerFile)) (session.DamagedMain, session.KnownVersion) = (path, known);
        return ours.OrderBy(session => session.IsFormerFile).ThenBy(session => session.MayBeOtherVault).ThenByDescending(session => session.Version).ThenByDescending(session => session.LastSavedAt).ToList();
    }

    /// <summary>
    /// Whether the open file on the disk is still the one that was read or written here: true, false, or null when it cannot be read now.
    /// </summary>
    public bool? IsFileUnchanged()
    {
        ThrowIfDisposed();
        try { return AtomicVaultFile.IsUnchanged(FilePath, fingerprint); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; database.Close(); snapshot = [];
        CryptographicOperations.ZeroMemory(fingerprint);
    }
}
