using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KeePassLib;
using KeePassLib.Collections;
using KeePassLib.Cryptography.KeyDerivation;
using KeePassLib.Keys;
using KeePassLib.Security;
using KeePassLib.Serialization;

namespace EasyPassVault.FileTests;

/// <summary>
/// The stored files of former versions, in tests/samples. A sample is never changed: it is what that version really wrote. Every
/// release adds one. The password is public and everything inside is invented. The extension is not .kdbx, so .gitignore keeps
/// guarding real vaults, and <see cref="Check"/> refuses a file that is not in the list or does not open with the public password.
/// </summary>
internal static class Samples
{
    public const string Password = "Fictional-sample-password-482!";
    public const string Extension = ".epvsample";
    public static string Folder { get; } = Path.GetFullPath(Path.Combine("tests", "samples"));
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="Program">The version of the program that wrote it.</param>
    /// <param name="Hash">SHA-256 of the file: a sample that was changed is noticed.</param>
    internal sealed record Sample(string Name, string Program, string Hash, string Note)
    {
        [System.Text.Json.Serialization.JsonIgnore] public byte[] Bytes => File.ReadAllBytes(Path.Combine(Folder, Name + Extension));
        [System.Text.Json.Serialization.JsonIgnore] public Contents Contents => JsonSerializer.Deserialize<Contents>(File.ReadAllText(Path.Combine(Folder, Name + ".json")))!;
    }

    /// <summary>
    /// Every value of a sample as KeePassLib read it when the sample was added. If the reading and the writing change together, for
    /// example the name of an element, a comparison before and after a save shows nothing; this one does. Kept for two samples.
    /// </summary>
    public static SortedDictionary<string, string>? Raw(string name) => File.Exists(RawPath(name)) ? JsonSerializer.Deserialize<SortedDictionary<string, string>>(File.ReadAllText(RawPath(name))) : null;
    public static void AddRaw(string name)
    {
        if (File.Exists(RawPath(name))) throw new Exception("Already there: " + name);
        File.WriteAllText(RawPath(name), JsonSerializer.Serialize(RawDump.Of(All.Single(sample => sample.Name == name).Bytes, Password), Json));
    }
    private static string RawPath(string name) => Path.Combine(Folder, name + ".raw.json");

    public static IReadOnlyList<Sample> All { get; } = File.Exists(ListPath) ? JsonSerializer.Deserialize<List<Sample>>(File.ReadAllText(ListPath))! : [];
    private static string ListPath => Path.Combine(Folder, "samples.json");

    /// <summary>What is wrong with the folder itself; empty when every file is a known, unchanged sample.</summary>
    public static List<string> CheckFolder()
    {
        var wrong = new List<string>();
        var names = All.Select(sample => sample.Name).ToHashSet();
        foreach (string file in Directory.GetFiles(Folder))
        {
            string name = Path.GetFileName(file).Replace(".raw.json", ".json");
            if (name is "samples.json" or "README.md") continue;
            if (Path.GetExtension(file) is not (Extension or ".json") || !names.Contains(Path.GetFileNameWithoutExtension(name))) wrong.Add("not in the list: " + name);
        }
        foreach (var sample in All)
            if (!File.Exists(Path.Combine(Folder, sample.Name + Extension))) wrong.Add("missing: " + sample.Name);
            else if (Convert.ToHexString(SHA256.HashData(sample.Bytes)) != sample.Hash) wrong.Add("changed: " + sample.Name);
        return wrong;
    }

    public static void Add(string name, string program, string note, byte[] bytes, Contents contents)
    {
        Directory.CreateDirectory(Folder);
        if (All.Any(sample => sample.Name == name) || File.Exists(Path.Combine(Folder, name + Extension))) throw new Exception("A sample is never written again: " + name);
        File.WriteAllBytes(Path.Combine(Folder, name + Extension), bytes);
        File.WriteAllText(Path.Combine(Folder, name + ".json"), JsonSerializer.Serialize(contents, Json));
        ((List<Sample>)All).Add(new(name, program, Convert.ToHexString(SHA256.HashData(bytes)), note));
        File.WriteAllText(ListPath, JsonSerializer.Serialize(All, Json));
    }

    // ----- The invented contents -----

    private static byte[] Noise(int seed, int size) { var data = new byte[size]; new Random(seed).NextBytes(data); return data; }
    public static string Long(int seed, int length) { var random = new Random(seed); var text = new StringBuilder(length); while (text.Length < length) text.Append("вымысел demo 0123 ёЁ—«»"[random.Next(23)]).Append(random.Next(40) == 0 ? "\n" : ""); return text.ToString()[..length]; }
    public static string Net(int n) => string.Join('\n', Enumerable.Range(0, 40).Select(k => k == 3 ? "Роутер: demo-" + n : k == 30 && n % 2 == 0 ? "Чётная " + n : "Строка сети " + k));

    /// <summary>The same contents for every version, made through its own code in many saves, as a user does. Returns the file.</summary>
    public static string Make(OldCore core, string path)
    {
        dynamic vault = core.Create(path, Password);
        List<Folder> Folders() => Contents.Read(vault).Folders;
        string FolderOf(string name) => Folders().First(f => f.Name == name || f.Name.EndsWith(" / " + name)).Id;
        string root = Folders()[0].Id, home = Folders()[1].Id, work = Folders()[2].Id, notes = Folders()[3].Id;

        // Folders: nested, empty, of the same name, with other alphabets. The first builds had only one level.
        bool nested = core.Has("FolderInfo", "ParentId");
        OldCore.Patiently(() => vault.AddFolder("Проекты 🚀"));
        string projects = FolderOf("Проекты 🚀"), deep = projects;
        if (nested)
        {
            foreach (string name in new[] { "Уровень 2", "Уровень 3 / со знаком", "مجلد", "Уровень 5" }) { OldCore.Patiently(() => vault.AddFolder(name, deep)); deep = Folders().Last(f => f.Parent == deep).Id; }
            OldCore.Patiently(() => vault.AddFolder("Личное", work));
            OldCore.Patiently(() => vault.AddFolder("На переезд", home));
            OldCore.Patiently(() => vault.MoveFolder(Folders().Last(f => f.Name == "На переезд").Id, projects));
        }
        OldCore.Patiently(() => vault.AddFolder("Пустая папка"));
        OldCore.Patiently(() => vault.AddFolder("Старое имя")); OldCore.Patiently(() => vault.RenameFolder(FolderOf("Старое имя"), "Новое имя & <знаки> \"'"));
        OldCore.Patiently(() => vault.AddFolder("На удаление")); OldCore.Patiently(() => vault.DeleteFolder(FolderOf("На удаление")));

        void Save(Item item) { object made = core.Item(item); OldCore.Patiently(() => vault.SaveItem((dynamic)made)); }
        var mail = new Item(OldCore.NewId(), home, "Login", "Почта Example", "demo@example.com", "Fictional-1 <&>\"' \\ пробел в конце ", "https://example.com/?a=1&b=2", "Первая строка\r\nвторая\n\n  отступ\tтабуляция\nконец");
        Save(mail with { Password = "Fictional-0" }); Save(mail with { Login = "old@example.com" }); Save(mail);
        Save(new(OldCore.NewId(), home, "Login", "Emoji 🔐👨‍👩‍👧‍👦 e\u0301 中文 हिन्दी", "مستخدم", "пароль-كلمة-🔑", "", "עברית \u200Fнаправление\u200E ‏العربية"));
        Save(new(OldCore.NewId(), root, "Login", "Лежит в корне"));
        Save(new(OldCore.NewId(), work, "Login", "", Password: "Fictional-only-password"));
        Save(new(OldCore.NewId(), work, "Login", " ", "", "", "", "Название из пробела"));
        Save(new(OldCore.NewId(), deep, "Login", Long(1, 1500), Long(2, 3000), Long(3, 4000).Replace("\n", " "), "https://example.com/" + new string('a', 3000), Long(4, 5_000)));
        Save(new(OldCore.NewId(), notes, "Text", "Большой текст.txt", Text: Long(5, 12_000)));
        Save(new(OldCore.NewId(), notes, "Text", "настройки.json", Text: "{\r\n  \"a\": [1, 2, {\"б\": null}],\r\n  \"пусто\": \"\"\r\n}\r\n"));
        // Lines that later versions give a meaning to: headings, separators, dates, the form of a stored difference.
        Save(new(OldCore.NewId(), notes, "Text", "Разметка.txt", Text: "# Заголовок\n---\nДоговор [до 10.01.2027]\n@1,2,3\n1|" + new string('A', 64) + "|" + new string('B', 64) + "\nЗдесь хранятся только отличия от нынешнего текста."));
        var net = new Item(OldCore.NewId(), notes, "Text", "Домашняя сеть.txt");
        for (int n = 1; n <= 5; n++) Save(net with { Text = Net(n) });
        var moved = new Item(OldCore.NewId(), home, "Text", "Переехал.txt", Text: "вымысел"); Save(moved); Save(moved with { Folder = projects });
        string gone = OldCore.NewId(); Save(new(gone, home, "Login", "Удалённая запись", "x", "Fictional-deleted")); OldCore.Patiently(() => vault.DeleteItem(gone));
        if (core.Has("VaultAttachment"))
        {
            var picture = Attached.Of("Схема сети.png", Noise(1, 12_000));
            var files = new Item(OldCore.NewId(), work, "Login", "С вложениями", "demo") { Files = [picture, Attached.Of("пусто.bin", []), Attached.Of("один байт", [0]), Attached.Of("договор 📎 (2).pdf", Noise(2, 5000))] };
            Save(files); Save(files with { Login = "demo-2" });
            Save(new Item(OldCore.NewId(), notes, "Text", "Та же картинка.txt", Text: "одно вложение в двух элементах") { Files = [picture with { Name = "copy.png" }] });
        }
        if (core.Has("VaultItem", "Expires")) Save(new Item(OldCore.NewId(), work, "Login", "Со сроком", "demo", "Fictional-expires") { Expires = "2099-01-10" });
        if (core.KnowsCodes) OldCore.Patiently(() => core.SaveCode(vault, OldCore.NewId(), "Код Example", "demo@example.com", "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"));
        string file = vault.FilePath;
        vault.Dispose();
        return file;
    }

    /// <summary>
    /// A vault of another program with everything KDBX can hold and this program never shows: icons, tags, notes of folders, colours,
    /// automatic typing, fields and custom data of others, a recycle bin, a history without marks.
    /// </summary>
    public static byte[] Foreign()
    {
        var db = new PwDatabase();
        var key = new CompositeKey(); key.AddUserKey(new KcpPassword(Password));
        db.New(IOConnectionInfo.FromPath("foreign"), key);
        db.Compression = PwCompressionAlgorithm.None;
        db.KdfParameters = new Argon2Kdf(Argon2Type.ID).GetDefaultParameters();
        db.KdfParameters.SetUInt64(Argon2Kdf.ParamMemory, 16UL * 1024 * 1024);
        db.Name = "Чужое хранилище"; db.Description = "Сделано другой программой"; db.DefaultUserName = "demo"; db.Color = System.Drawing.Color.FromArgb(10, 20, 30);
        db.HistoryMaxItems = 20; db.HistoryMaxSize = 50 * 1024 * 1024; db.MaintenanceHistoryDays = 100; db.MasterKeyChangeRec = 500;
        db.CustomData.Set("Other.Plugin", "значение 🔧"); db.CustomData.Set("easy-pass-vault:from-the-future", "42");
        var icon = new PwCustomIcon(new PwUuid(true), Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==")) { Name = "Значок" };
        db.CustomIcons.Add(icon);
        var root = db.RootGroup; root.Name = "Корень чужой программы"; root.Notes = "заметка корня";
        PwGroup Add(PwGroup parent, string name, PwIcon look) { var group = new PwGroup(true, true, name, look); parent.AddGroup(group, true); return group; }
        var bank = Add(root, "Банк", PwIcon.Homebanking); bank.Notes = "Заметка папки\nвторая строка"; bank.CustomIconUuid = icon.Uuid; bank.Tags.Add("семья"); bank.CustomData.Set("Other.Group", "данные папки");
        bank.EnableAutoType = false; bank.EnableSearching = true; bank.DefaultAutoTypeSequence = "{USERNAME}{ENTER}"; bank.Expires = true; bank.ExpiryTime = new DateTime(2099, 5, 6, 7, 8, 9, DateTimeKind.Utc); bank.IsExpanded = false;
        var inner = Add(bank, "Банк", PwIcon.Star); Add(inner, "Глубже", PwIcon.Folder);
        var bin = Add(root, "Корзина", PwIcon.TrashBin); db.RecycleBinEnabled = true; db.RecycleBinUuid = bin.Uuid; db.RecycleBinChanged = DateTime.UtcNow;
        var templates = Add(root, "Шаблоны", PwIcon.PaperNew); db.EntryTemplatesGroup = templates.Uuid; db.EntryTemplatesGroupChanged = DateTime.UtcNow;
        PwEntry Entry(PwGroup group, string title, string login, string password)
        {
            var entry = new PwEntry(true, true); group.AddEntry(entry, true);
            entry.Strings.Set("Title", new ProtectedString(false, title)); entry.Strings.Set("UserName", new ProtectedString(false, login)); entry.Strings.Set("Password", new ProtectedString(true, password));
            return entry;
        }
        var card = Entry(bank, "Карта", "demo", "Fictional-card");
        card.Strings.Set("PIN", new ProtectedString(true, "0000 ")); card.Strings.Set("Срок карты", new ProtectedString(false, "01/99")); card.Strings.Set("Пустое поле", new ProtectedString(false, "")); card.Strings.Set("Notes", new ProtectedString(false, "заметка\nдве строки"));
        card.IconId = PwIcon.Money; card.CustomIconUuid = icon.Uuid; card.Tags.Add("важное"); card.Tags.Add("карты"); card.ForegroundColor = System.Drawing.Color.Red; card.BackgroundColor = System.Drawing.Color.Yellow; card.OverrideUrl = "cmd://demo"; card.QualityCheck = false;
        card.AutoType.Enabled = false; card.AutoType.DefaultSequence = "{PASSWORD}"; card.AutoType.Add(new AutoTypeAssociation("Окно *", "{USERNAME}")); card.CustomData.Set("Other.Entry", "данные записи");
        card.Binaries.Set("чек.txt", new ProtectedBinary(false, Encoding.UTF8.GetBytes("вымышленный чек")));
        card.Expires = true; card.ExpiryTime = new DateTime(2098, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        for (int n = 1; n <= 14; n++) { card.CreateBackup(null); card.Strings.Set("Password", new ProtectedString(true, "Fictional-card-" + n)); card.LastModificationTime = new DateTime(2026, 9, n, 8, 0, 0, DateTimeKind.Utc); }
        Entry(root, "В корне", "root-demo", "Fictional-root"); Entry(inner, "Тёзка", "a", "1"); Entry(inner, "Тёзка", "b", "2"); Entry(bin, "Удалённая в корзину", "x", "Fictional-bin"); Entry(templates, "Шаблон", "", "");
        var totp = Entry(bank, "С ключом кода другой программы", "demo", "Fictional-otp"); totp.Strings.Set("TimeOtp-Secret-Base32", new ProtectedString(true, "GEZDGNBVGY3TQOJQ")); totp.Strings.Set("otp", new ProtectedString(true, "otpauth://totp/demo?secret=GEZDGNBVGY3TQOJQ"));
        db.DeletedObjects.Add(new PwDeletedObject(new PwUuid(true), new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc)));
        byte[] bytes = RawDump.Save(db);
        db.Close();
        return bytes;
    }
}
