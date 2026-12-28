using System.Reflection;
using System.Runtime.Loader;
using System.Text;

namespace EasyPassVault.FileTests;

/// <summary>
/// The storage code of another version of the program, loaded beside the present one: from a build of its tag, or taken out of
/// a published EXE. It creates, opens and saves files exactly as that version did. Nothing of its window is loaded.
/// </summary>
internal sealed class OldCore
{
    private readonly Assembly core;
    public string Name { get; }

    public OldCore(string folder)
    {
        Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        var context = new AssemblyLoadContext("core " + Name);
        // Only what belongs to that version comes from its folder; the packages of .NET are the same for all of them.
        context.Resolving += (loader, wanted) => File.Exists(Path.Combine(folder, wanted.Name + ".dll")) ? loader.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(folder, wanted.Name + ".dll"))) : null;
        core = context.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(folder, "EasyPassVault.Core.dll")));
    }

    /// <summary>The present code through the same door, so both are read and driven in one way.</summary>
    public OldCore(string name, Assembly present) => (Name, core) = (name, present);

    public bool Has(string type, string? member = null) => core.GetType("EasyPassVault.Core." + type) is { } found && (member is null || found.GetMember(member).Length > 0);
    private Type Type(string name) => core.GetType("EasyPassVault.Core." + name, throwOnError: true)!;

    public dynamic Create(string path, string password) => Static("VaultSession", "Create", path, password, null)!;
    public dynamic Open(string path, string password) => Static("VaultSession", "Open", path, password, null)!;

    private object? Static(string type, string method, params object?[] args)
    {
        try { return Type(type).GetMethod(method)!.Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException!; }
    }

    /// <summary>Early versions give up at once when an indexer or an antivirus holds the new file for a moment. A user would press "Save" again.</summary>
    public static void Patiently(Action action)
    {
        for (int attempt = 1; ; attempt++)
            try { action(); return; }
            catch (Exception ex) when (attempt < 20 && (ex is IOException or UnauthorizedAccessException || ex.GetType().Name == "SaveException")) { Thread.Sleep(100); }
    }

    public static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

    /// <summary>An item as that version knows it. What it does not know is left out.</summary>
    public dynamic Item(Item item)
    {
        var type = Type("VaultItem");
        var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        object made = constructor.Invoke([item.Id, item.Folder, Enum.Parse(Type("ItemKind"), item.Kind), item.Title, item.Login, item.Password, item.Site, item.Text]);
        if (item.Files.Count > 0 && type.GetProperty("Attachments") is { } attachments)
        {
            var file = Type("VaultAttachment");
            var list = Array.CreateInstance(file, item.Files.Count);
            for (int n = 0; n < item.Files.Count; n++)
                list.SetValue(Activator.CreateInstance(file, item.Files[n].Name, Static("AttachmentContent", "FromBytes", item.Files[n].Data!.ToArray()), (DateTime?)new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc)), n);
            attachments.SetValue(made, list);
        }
        if (item.Expires is { } day && type.GetProperty("Expires") is { } expires) expires.SetValue(made, DateOnly.ParseExact(day, "yyyy-MM-dd"));
        return made;
    }

    public bool KnowsCodes => Has("OtpCode");

    /// <summary>One-time codes appeared in 1.4x; earlier versions have none.</summary>
    public void SaveCode(dynamic vault, string id, string title, string login, string key)
    {
        var code = Type("OtpCode");
        object made = code.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First()
            .Invoke([id, title, login, Static("OtpKey", "Parse", key), 6, 30, Enum.ToObject(Type("OtpAlgorithm"), 0)]);
        var changes = Array.CreateInstance(Type("OtpChange"), 1);
        changes.SetValue(Activator.CreateInstance(Type("OtpChange"), id, made), 0);
        object session = vault;
        var save = session.GetType().GetMethods().First(m => m.Name == "SaveItems" && m.GetParameters().Length >= 2);
        object?[] args = [Array.CreateInstance(Type("VaultItem"), 0), changes, .. save.GetParameters().Skip(2).Select(p => p.DefaultValue)];
        try { save.Invoke(session, args); } catch (TargetInvocationException ex) { throw ex.InnerException!; }
    }

    // ----- Out of a published EXE -----

    /// <summary>
    /// Copies the two assemblies of the storage out of a single-file EXE of this project. The list of the files inside is
    /// described in the .NET runtime, "src/installer/managed/Microsoft.NET.HostModel/Bundle". The EXE is only read.
    /// </summary>
    public static void Extract(string exe, string folder)
    {
        byte[] marker = Convert.FromHexString("8B1202B96A612038727B930214D7A03213F5B9E6EFAE3318EE3B2DCE24B36AAE");
        using var file = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] host = new byte[(int)Math.Min(file.Length, 32 * 1024 * 1024)];
        file.ReadExactly(host);
        int at = host.AsSpan().IndexOf(marker);
        if (at < 8) throw new InvalidDataException("Not a single-file EXE: " + exe);
        file.Position = BitConverter.ToInt64(host, at - 8);
        using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
        uint major = reader.ReadUInt32(); reader.ReadUInt32();
        int count = reader.ReadInt32(); reader.ReadString();
        if (major >= 2) reader.ReadBytes(5 * 8); // deps.json, runtimeconfig.json and the flags.
        var entries = Enumerable.Range(0, count).Select(_ => (Offset: reader.ReadInt64(), Size: reader.ReadInt64(), Compressed: major >= 6 ? reader.ReadInt64() : 0, Kind: reader.ReadByte(), Name: reader.ReadString())).ToList();
        Directory.CreateDirectory(folder);
        foreach (string name in new[] { "EasyPassVault.Core.dll", "KeePassLib.Standard.dll" })
        {
            var entry = entries.Single(e => e.Name == name);
            if (entry.Compressed != 0) throw new InvalidDataException("The EXE is compressed: " + exe);
            byte[] bytes = new byte[entry.Size];
            file.Position = entry.Offset;
            file.ReadExactly(bytes);
            File.WriteAllBytes(Path.Combine(folder, name), bytes);
        }
    }
}
