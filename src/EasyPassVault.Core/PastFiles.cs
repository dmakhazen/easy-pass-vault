using System.Globalization;

namespace EasyPassVault.Core;

/// <summary>
/// A file this program made or left as a past one: its name next to the vault, the version inside and the hash. The list of
/// them is kept inside the vault. Only a file from the list, still with the same hash, may be deleted by the program:
/// files of the user have the same names.
/// </summary>
public sealed record PastFile(string Name, int Version, string Hash)
{
    internal static string Write(IEnumerable<PastFile> files) => string.Join('\n', files.Select(file => $"{file.Hash}|{file.Version.ToString(CultureInfo.InvariantCulture)}|{file.Name}"));

    public static IReadOnlyList<PastFile> Read(string? text) => (text ?? "").Split('\n').Select(line =>
    {
        string[] parts = line.TrimEnd('\r').Split('|', 3);
        return parts.Length == 3 && parts[0].Length == 64 && parts[0].All(char.IsAsciiHexDigitUpper) &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int version) &&
            parts[2].Length > 0 && Path.GetFileName(parts[2]) == parts[2] ? new PastFile(parts[2], version, parts[0]) : null;
    }).OfType<PastFile>().ToList();
}

public enum MainState { Missing, Healthy, Unreadable }

/// <summary>The main file of the vault while a past version of it is open.</summary>
/// <param name="Version">The version inside; for an unreadable file the last one known, or 0.</param>
public sealed record MainFile(string Path, MainState State, int Version)
{
    internal byte[]? Hash { get; init; }
    /// <summary>It is whole, and only a newer version of the program may write it: nothing takes its place.</summary>
    public bool IsNewerFormat { get; internal init; }
    /// <summary>The id of the vault inside, see <see cref="VaultSession"/>; empty when it cannot be read.</summary>
    internal string Root { get; init; } = "";
    /// <summary>It does not open, but it is not damaged either.</summary>
    public bool OtherPassword { get; init; }
    /// <summary>Written by a version of the program that marks its files: only such a file may later be deleted as a past one.</summary>
    internal bool Marked { get; init; }
    internal IReadOnlyList<PastFile> Past { get; init; } = [];
}

/// <summary>How to save, apart from what.</summary>
public sealed record SaveOptions
{
    /// <summary>The new file is {name}_v{N}.kdbx instead of the open one.</summary>
    public bool VersionInName { get; init; }
    /// <summary>Another folder: a new file there, the open one stays where it is.</summary>
    public string? Folder { get; init; }
    /// <summary>How many past files stay next to the vault; 0: none are made and the previous file is not kept.</summary>
    public int PastFiles { get; init; }
    /// <summary>From <see cref="VaultSession.FindMain"/>: a past version is open and becomes the main one.</summary>
    public MainFile? Main { get; init; }
    public HistoryOptions History { get; init; } = new();
    /// <summary>Null: deleted entries and files are deleted for good, and nothing in the basket is touched.</summary>
    public BasketOptions? Basket { get; init; }
    public Action<SaveProgress>? Progress { get; init; }
}

/// <summary>What was left over after a complete save. Everything null: as it should be.</summary>
/// <param name="NotDeleted">A file that had to be deleted and could not be.</param>
/// <param name="NotKept">The previous contents did not get the name of a past file; they are in this file.</param>
public sealed record SaveResult(string? NotDeleted = null, string? NotKept = null);
