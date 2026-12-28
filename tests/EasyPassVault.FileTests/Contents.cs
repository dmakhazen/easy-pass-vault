using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KeePassLib;
using KeePassLib.Collections;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;

namespace EasyPassVault.FileTests;

internal sealed record Attached(string Name, long Size, string Hash)
{
    [System.Text.Json.Serialization.JsonIgnore] public byte[]? Data { get; init; }
    public static Attached Of(string name, byte[] data) => new(name, data.Length, Convert.ToHexString(SHA256.HashData(data))) { Data = data };
}

/// <summary>One entry or text file as the user sees it.</summary>
internal sealed record Item(string Id, string Folder, string Kind, string Title, string Login = "", string Password = "", string Site = "", string Text = "")
{
    public List<Attached> Files { get; init; } = [];
    public string? Expires { get; init; }
}

internal sealed record Folder(string Id, string? Parent, string Name);
internal sealed record Code(string Id, string Title, string Login, string Key, string At1000000);

/// <summary>Everything a version of the program shows of a vault, read through its own code. Kept as JSON next to a sample.</summary>
internal sealed record Contents
{
    public int? Version { get; init; }
    public List<Folder> Folders { get; init; } = [];
    public List<Item> Items { get; init; } = [];
    public List<Code> Codes { get; init; } = [];
    /// <summary>The former versions of every item: "item/key<parent" and a hash of all the fields.</summary>
    public List<string> History { get; init; } = [];
    public List<string> Journal { get; init; } = [];

    private static object? Get(object from, string name) => from.GetType().GetProperty(name)?.GetValue(from);

    private static readonly EasyPassVault.Core.VaultFeatures Whole = EasyPassVault.Core.VaultFeatures.All with { Basket = false };

    public static Contents Read(dynamic vault)
    {
        object session = vault;
        // Everything there is, whatever the format shows, as the versions before the basket show it: the recycle bin of another program is a folder like the others.
        if (vault is EasyPassVault.Core.VaultSession present && present.Features != Whole) { var own = present.Features; present.Features = Whole; try { return Read(vault); } finally { present.Features = own; } }
        var folders = new List<Folder>();
        foreach (object folder in vault.Folders) folders.Add(new((string)Get(folder, "Id")!, (string?)Get(folder, "ParentId"), (string?)Get(folder, "LeafName") ?? (string)Get(folder, "Name")!));
        var items = new List<Item>();
        var history = new List<string>();
        foreach (object listed in vault.Items)
        {
            string id = (string)Get(listed, "Id")!;
            object whole = vault.GetItem(id);
            var item = ReadItem(whole);
            // The list and the opened item have to agree in everything but the password.
            var short_ = ReadItem(listed) with { Password = item.Password, Files = item.Files };
            if (Show(short_) != Show(item)) throw new Exception("The list shows another item than the editor: " + item.Title);
            items.Add(item);
            if (session.GetType().GetMethod("GetHistory") is null) continue;
            foreach (object version in vault.GetHistory(id))
            {
                object? former = Get(version, "Item");
                history.Add($"{id}/{Get(version, "Key")}<{Get(version, "ParentKey")}{((bool)Get(version, "IsCurrent")! ? "*" : "")} {(former is null ? "lost" : Hash(Show(ReadItem(former))))}");
            }
        }
        var codes = new List<Code>();
        if (Get(session, "Codes") is System.Collections.IEnumerable all)
            foreach (dynamic code in all) codes.Add(new(code.Id, code.Title, code.Login, code.Key is null ? "" : (string)code.Key.ReadText(), code.Key is null ? "" : (string)code.Generate(1_000_000L)));
        var journal = new List<string>();
        if (Get(session, "Journal") is System.Collections.IEnumerable lines)
            foreach (object line in lines) journal.Add(string.Join("|", new[] { "Version", "Target", "Action", "Id", "Title", "Fields", "VersionKey", "WasKey", "Folder" }.Select(name => Get(line, name)?.ToString())));
        return new() { Version = (int?)Get(session, "Version"), Folders = folders, Items = items, Codes = codes, History = history, Journal = journal };
    }

    private static Item ReadItem(object item)
    {
        var files = new List<Attached>();
        if (Get(item, "Attachments") is System.Collections.IEnumerable attachments)
            foreach (dynamic file in attachments) files.Add(Attached.Of((string)file.Name, (byte[])file.Content.ReadBytes()) with { Data = null });
        string T(string name) => (string)Get(item, name)!;
        return new(T("Id"), T("FolderId"), Get(item, "Kind")!.ToString()!, T("Title"), T("Login"), T("Password"), T("Site"), T("Text"))
        { Files = files, Expires = Get(item, "Expires") is DateOnly day ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null };
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..24];
    public static string Show(Item item) => JsonSerializer.Serialize(item);

    /// <summary>What <paramref name="other"/> has lost or changed. Empty: every folder in its order, every field, every attachment.</summary>
    public List<string> Compare(Contents other, bool history = true)
    {
        var found = new List<string>();
        void Lists<T>(string what, IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, string> show)
        {
            var (x, y) = (a.Select(show).ToList(), b.Select(show).ToList());
            if (x.SequenceEqual(y)) return;
            foreach (string gone in x.Except(y)) found.Add($"{what}: was {Cut(gone)}");
            foreach (string extra in y.Except(x)) found.Add($"{what}: now {Cut(extra)}");
            if (x.Order().SequenceEqual(y.Order())) found.Add(what + ": another order");
        }
        Lists("folder", Folders, other.Folders, f => $"{f.Id} in {f.Parent}: {f.Name}");
        Lists("item", Items, other.Items, Show);
        Lists("code", Codes, other.Codes, c => c.ToString());
        if (history) { Lists("history", History, other.History, h => h); Lists("journal", Journal, other.Journal, j => j); }
        return found;
    }

    private static string Cut(string text) => text.Length > 160 ? text[..160] + $"… ({text.Length})" : text;
}

/// <summary>
/// Every value KDBX holds, also those the program never shows: icons, tags, dates, fields and custom data of other programs. Read with
/// KeePassLib alone. One line per value, so a difference tells its place.
/// </summary>
internal static class RawDump
{
    public static PwDatabase Load(byte[] bytes, string password)
    {
        var db = new PwDatabase { MasterKey = new CompositeKey() };
        db.MasterKey.AddUserKey(new KcpPassword(password));
        using var stream = new MemoryStream(bytes, writable: false);
        new KdbxFile(db).Load(stream, KdbxFormat.Default, null);
        return db;
    }

    public static byte[] Save(PwDatabase db)
    {
        using var stream = new MemoryStream();
        new KdbxFile(db).Save(stream, db.RootGroup, KdbxFormat.Default, null);
        return stream.ToArray();
    }

    public static SortedDictionary<string, string> Of(byte[] bytes, string password)
    {
        var db = Load(bytes, password);
        try { return Of(db); } finally { db.Close(); }
    }

    public static SortedDictionary<string, string> Of(PwDatabase db)
    {
        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Simple("meta", db);
        Data("meta/data", db.CustomData);
        foreach (var gone in db.DeletedObjects) lines["meta/deleted/" + gone.Uuid.ToHexString()] = Text(gone.DeletionTime);
        foreach (var icon in db.CustomIcons) lines["meta/icon/" + icon.Uuid.ToHexString()] = icon.Name + " " + Convert.ToHexString(SHA256.HashData(icon.ImageDataPng));
        Group("group/", db.RootGroup, 0);
        return lines;

        void Group(string prefix, PwGroup group, int index)
        {
            string at = prefix + group.Uuid.ToHexString();
            Simple(at, group);
            lines[at + "/parent"] = group.ParentGroup?.Uuid.ToHexString() ?? "-";
            lines[at + "/index"] = index.ToString(CultureInfo.InvariantCulture);
            lines[at + "/tags"] = string.Join(";", group.Tags);
            Data(at + "/data", group.CustomData);
            int n = 0;
            foreach (var entry in group.Entries) Entry("entry/" + entry.Uuid.ToHexString(), entry, n++);
            n = 0;
            foreach (var child in group.Groups) Group(prefix, child, n++);
        }

        void Entry(string at, PwEntry entry, int index)
        {
            Simple(at, entry);
            lines[at + "/parent"] = entry.ParentGroup?.Uuid.ToHexString() ?? "-";
            lines[at + "/index"] = index.ToString(CultureInfo.InvariantCulture);
            lines[at + "/tags"] = string.Join(";", entry.Tags);
            // The program writes all five standard fields; an empty one and none at all mean the same to every program.
            foreach (var pair in entry.Strings.Where(pair => pair.Value.Length > 0 || !PwDefs.IsStandardField(pair.Key))) lines[at + "/field/" + pair.Key] = pair.Value.ReadString();
            foreach (var pair in entry.Binaries) lines[at + "/file/" + pair.Key] = pair.Value.Length + " " + Convert.ToHexString(SHA256.HashData(pair.Value.ReadData()));
            lines[at + "/autotype"] = $"{entry.AutoType.Enabled} {entry.AutoType.ObfuscationOptions} {entry.AutoType.DefaultSequence} " + string.Join(";", entry.AutoType.Associations.Select(a => a.WindowName + "=" + a.Sequence));
            Data(at + "/data", entry.CustomData);
            int n = 0;
            foreach (var former in entry.History) Entry(at + "/history/" + (n++).ToString("D3", CultureInfo.InvariantCulture), former, 0);
        }

        void Data(string at, StringDictionaryEx data) { foreach (var pair in data) lines[at + "/" + pair.Key] = pair.Value; }

        // Every plain property, found by itself: one that a later version of the library adds is compared too.
        void Simple(string at, object from)
        {
            foreach (var property in from.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetGetMethod()!.IsStatic == false))
            {
                var type = property.PropertyType;
                if (!(type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(DateTime) || type == typeof(PwUuid) || type == typeof(System.Drawing.Color))) continue;
                if (property.Name is "IsOpen" or "Modified" or "UINeedsIconUpdate" or "HeaderHash" or "HashOfFileOnDisk" or "FileFormatVersion") continue; // Of the reading, not of the file.
                lines[at + "/" + property.Name] = Text(property.GetValue(from));
            }
        }
    }

    // KDBX keeps whole seconds.
    private static string Text(object? value) => value switch
    {
        null => "", DateTime time => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), PwUuid id => id.ToHexString(),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    /// <summary>The lines that differ, without those the caller expects.</summary>
    public static List<string> Compare(SortedDictionary<string, string> was, SortedDictionary<string, string> now, Func<string, bool>? expected = null)
    {
        var found = new List<string>();
        static string Cut(string text) => text.Length > 80 ? text[..80] + "…" : text;
        foreach (string key in was.Keys.Union(now.Keys).Order(StringComparer.Ordinal))
        {
            bool before = was.TryGetValue(key, out string? a), after = now.TryGetValue(key, out string? b);
            if (before && after && a == b || expected?.Invoke(key) == true) continue;
            found.Add($"{key}: {(before ? "«" + Cut(a!) + "»" : "none")} → {(after ? "«" + Cut(b!) + "»" : "none")}");
        }
        return found;
    }
}
