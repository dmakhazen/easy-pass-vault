using System.Security.Cryptography;
using System.Text;
using EasyPassVault.Core;
using EasyPassVault.Release;

// The key of the author and the signature of releases. The password is typed here, is never shown, written down or passed on
// in a command line. Commands: new-key PROJECT | check-key PROJECT | sign PROJECT PUBLISHED TARGET VERSION | verify PROJECT FOLDER VERSION
Console.OutputEncoding = Encoding.UTF8;
try
{
    switch (args)
    {
        case ["new-key", var project]: NewKey(project); break;
        case ["check-key", var project]: CheckKey(project); break;
        case ["sign", var project, var published, var target, var version]: Sign(project, published, target, version); break;
        case ["verify", var project, var folder, var version]:
            var good = ReleaseFiles.Verify(folder, version, PublicKey(project));
            Console.WriteLine($"Подпись и архив версии {good.VersionText} проверены.");
            break;
        default: Console.WriteLine("Запускайте scripts/New-ReleaseKey.ps1 или scripts/Release.ps1."); return 2;
    }
    return 0;
}
catch (Exception ex) when (ex is ReleaseException or IOException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException)
{ Console.WriteLine("\nОШИБКА: " + ex.Message); return 1; }

static string PublicPath(string project) => Path.Combine(project, "src", "EasyPassVault.Core", "Update", UpdateKey.FileName);
static string PublicKey(string project) => File.ReadAllText(PublicPath(project)).Trim();

static void NewKey(string project)
{
    if (PublicKey(project).Length > 0)
        throw new ReleaseException("В программе уже есть открытый ключ. Если его заменить, выпущенные раньше программы не примут новые версии.\nПроверить ключ и пароль: scripts/New-ReleaseKey.ps1 -Check");
    Console.WriteLine("Создаём ключ, которым подписываются версии программы.\n\nКлюч хранится в файле под паролем. Восстановить пароль или потерянный файл нельзя.\n");
    string folder = AskFolder("Папка для ключа, вне проекта (например, D:\\Ключи): ", project);
    string path = Path.Combine(folder, ReleaseFiles.KeyName);
    if (File.Exists(path)) throw new ReleaseException("В этой папке уже есть ключ: " + path);
    char[] password = AskPassword($"Придумайте пароль, не короче {ReleaseFiles.MinPassword} символов: "), again = AskPassword("Повторите пароль: ");
    try
    {
        if (!password.AsSpan().SequenceEqual(again)) throw new ReleaseException("Пароли не совпали. Ключ не создан.");
        if (password.Length < ReleaseFiles.MinPassword) throw new ReleaseException($"Пароль слишком короткий: нужно не меньше {ReleaseFiles.MinPassword} символов. Ключ не создан.");
        Directory.CreateDirectory(folder);
        string publicKey = ReleaseFiles.CreateKey(path, password);
        File.WriteAllText(PublicPath(project), publicKey + "\n");
        using var key = UpdateKey.Read(publicKey);
        Console.WriteLine($"\nГотово.\nКлюч: {path}\nОткрытая часть записана в программу: src/EasyPassVault.Core/Update/{UpdateKey.FileName}\nОтпечаток: {UpdateKey.Fingerprint(key)}\n\n" +
            "Сделайте сейчас:\n1. Скопируйте файл ключа на флешку.\n2. Проверьте копию: scripts/New-ReleaseKey.ps1 -Check, папка — флешка.\n3. Уберите флешку в надёжное место. Не отправляйте ключ по почте и не кладите его в облако.");
    }
    finally { Array.Clear(password); Array.Clear(again); }
}

static void CheckKey(string project)
{
    using var key = AskKey(project);
    ReleaseFiles.CheckPair(key, PublicKey(project));
    Console.WriteLine($"\nКлюч и пароль подходят к программе.\nОтпечаток: {UpdateKey.Fingerprint(key)}");
}

static void Sign(string project, string published, string target, string version)
{
    var notes = ReleaseNotes.Parse(File.ReadAllText(Path.Combine(project, "src", "EasyPassVault.Core", "Update", "release-notes.json")));
    using var key = AskKey(project);
    ReleaseFiles.CheckPair(key, PublicKey(project));
    var manifest = ReleaseFiles.Pack(published, target, version, notes, key);
    Console.WriteLine($"\nВерсия {version} подписана. Архив: {manifest.Size / 1048576.0:0.0} МБ.");
}

static ECDsa AskKey(string project)
{
    string path = Path.Combine(AskFolder("Папка с ключом: ", project), ReleaseFiles.KeyName);
    if (!File.Exists(path)) throw new ReleaseException("Нет файла ключа: " + path);
    char[] password = AskPassword("Пароль ключа: ");
    try { return ReleaseFiles.OpenKey(path, password); } finally { Array.Clear(password); }
}

// The one who is asked must see it at once among the rest of the output.
static void Ask(string what, string question)
{
    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("\n>>> НУЖНЫ ВЫ: " + what);
    Console.ResetColor();
    Console.Write(question);
}

static string AskFolder(string question, string project)
{
    Ask("введите полный путь к папке и нажмите Enter", question);
    string folder = (Console.ReadLine() ?? "").Trim().Trim('"');
    if (folder.Length == 0 || !Path.IsPathFullyQualified(folder)) throw new ReleaseException("Нужен полный путь к папке, например D:\\Ключи");
    if (ReleaseFiles.IsInside(folder, project)) throw new ReleaseException("Эта папка внутри проекта. Ключ должен лежать в другом месте: так он не попадёт на GitHub.");
    return folder;
}

// Every key press is taken without showing it. Input from a file is only for the checks of this tool.
static char[] AskPassword(string question)
{
    Ask("введите пароль и нажмите Enter, на экране он не виден", question);
    if (Console.IsInputRedirected) { Console.WriteLine(); return (Console.ReadLine() ?? "").ToCharArray(); }
    var typed = new List<char>(128);
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter) break;
        if (key.Key == ConsoleKey.Backspace) { if (typed.Count > 0) typed.RemoveAt(typed.Count - 1); }
        else if (!char.IsControl(key.KeyChar)) typed.Add(key.KeyChar);
    }
    Console.WriteLine();
    char[] password = [.. typed];
    for (int n = 0; n < typed.Count; n++) typed[n] = '\0';
    return password;
}
