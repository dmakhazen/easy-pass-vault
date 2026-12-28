using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace EasyPassVault.Core;

/// <summary>Why a vault cannot be made in the chosen folder with the chosen name.</summary>
public enum NewVaultProblem { None, NoName, BadCharacters, BadName, Taken, NoFolder, NoAccess }

/// <summary>
/// The folder for a new vault as it was when it was read: whether a file can be written there and which names are taken.
/// Nothing is written to find that out. The names are read once, so a disk that is slow does not hold up the typing.
/// </summary>
public sealed class NewVaultFolder
{
    /// <summary>Not allowed in the name of a file, in the order they are told to the user.</summary>
    public const string BadCharacters = "\\/:*?\"<>|";
    public const string DefaultName = "Personal";
    public const int MaxNameLength = 100;
    private static readonly HashSet<string> Reserved = new(["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { "COM" + n, "LPT" + n })], StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);

    private NewVaultFolder(string path) => Path = path;

    public string Path { get; }
    /// <summary>What is wrong with the folder itself.</summary>
    public NewVaultProblem Problem { get; private set; }

    /// <summary>Reads the disk: not on the thread of the window.</summary>
    public static NewVaultFolder Read(string path)
    {
        var folder = new NewVaultFolder(path);
        try
        {
            if (!Directory.Exists(path)) { folder.Problem = NewVaultProblem.NoFolder; return folder; }
            foreach (string file in Directory.EnumerateFiles(path, "*.kdbx"))
            {
                var name = VaultVersions.Parse(file);
                // The same names that VaultVersions.FirstPath refuses.
                folder.taken.Add(name.Number > 0 ? name.BaseName : System.IO.Path.GetFileNameWithoutExtension(file));
            }
            if (!MayAddFiles(path)) folder.Problem = NewVaultProblem.NoAccess;
        }
        catch (DirectoryNotFoundException) { folder.Problem = NewVaultProblem.NoFolder; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { folder.Problem = NewVaultProblem.NoAccess; }
        return folder;
    }

    /// <summary>The name as the file gets it: "Personal.kdbx" and "Personal_v3" are "Personal".</summary>
    public static string NameOf(string typed)
    {
        string name = typed.Trim();
        if (name.EndsWith(".kdbx", StringComparison.OrdinalIgnoreCase)) name = name[..^5].TrimEnd();
        return CheckName(name) == NewVaultProblem.None ? VaultVersions.Parse(name + ".kdbx").BaseName : name;
    }

    /// <summary>What is wrong with the name in this folder; a wrong folder comes first.</summary>
    public NewVaultProblem Check(string typed)
    {
        if (Problem != NewVaultProblem.None) return Problem;
        string name = NameOf(typed);
        return CheckName(name) is not NewVaultProblem.None and var wrong ? wrong : taken.Contains(name) ? NewVaultProblem.Taken : NewVaultProblem.None;
    }

    /// <summary>Without looking at any folder.</summary>
    public static NewVaultProblem CheckName(string name) => string.IsNullOrWhiteSpace(name) ? NewVaultProblem.NoName
        : name.IndexOfAny(BadCharacters.ToCharArray()) >= 0 ? NewVaultProblem.BadCharacters
        : name.Any(char.IsControl) || name.Length > MaxNameLength || Reserved.Contains(name.Split('.')[0].Trim()) ? NewVaultProblem.BadName : NewVaultProblem.None;

    public string PathFor(string typed, bool versionInName) => VaultVersions.FirstPath(System.IO.Path.Combine(Path, NameOf(typed) + ".kdbx"), versionInName);

    /// <summary>
    /// Asks Windows for the right to add a file and makes none. What forbids it in another way, for example a protection against
    /// ransomware, is found out only when the vault is written.
    /// </summary>
    private static bool MayAddFiles(string path)
    {
        if (!OperatingSystem.IsWindows()) return true;
        const uint addFile = 0x2, shareAll = 0x7, openExisting = 3, directories = 0x02000000;
        const int denied = 5, writeProtected = 19;
        using var folder = CreateFile(path, addFile, shareAll, 0, openExisting, directories, 0);
        return !folder.IsInvalid || Marshal.GetLastPInvokeError() is not (denied or writeProtected);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
}
