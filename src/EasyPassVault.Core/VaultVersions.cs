using System.Globalization;
using System.Text.RegularExpressions;

namespace EasyPassVault.Core;

// The number of a vault is kept inside the file (VaultSession.Version) and grows by one with every save,
// however much was changed. Until 1.52 it grew by one for every changed thing: the numbers given then stay as they are.
// While "Version in the file name" is on, every save creates {name}_v{N}.kdbx next to the current file with the same number
// in the name. Files made before 1.51 are {name}_{yyyy-MM-dd}_v{N}.kdbx: they are read as before and never renamed.
// Existing files are never modified. The number in the name of another file is
// the least its own number can be: with the setting off a file grows inside and keeps its name.
public static partial class VaultVersions
{
    public const string NewerVersionExists =
        "В папке есть более новая версия этого хранилища. Изменения не записаны. Откройте последнюю версию.";
    public const string SeriesExists =
        "В папке уже есть хранилище с таким названием. Выберите другое название.";

    public readonly record struct VersionName(string BaseName, int Number);

    [GeneratedRegex(@"^(?<base>.+)_(?<date>\d{4}-\d{2}-\d{2})_v(?<n>\d{1,9})$", RegexOptions.CultureInvariant)]
    private static partial Regex Versioned();

    [GeneratedRegex(@"^(?<base>.+)_v(?<n>[1-9]\d{0,8})$", RegexOptions.CultureInvariant)]
    private static partial Regex Numbered();

    // The program adds " (2)" when the name of a former copy is taken by another file.
    [GeneratedRegex(@"^(?<name>.+_v[1-9]\d{0,8}) \(\d{1,4}\)$", RegexOptions.CultureInvariant)]
    private static partial Regex Repeated();

    // Names from the former "Save dated version" button: {name}-{yyyy-MM-dd}.
    [GeneratedRegex(@"^(?<base>.+)-(?<date>\d{4}-\d{2}-\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyDated();

    public static VersionName Parse(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var match = Versioned().Match(name);
        if (match.Success && IsDate(match.Groups["date"].Value) &&
            int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0)
            return new(match.Groups["base"].Value, number);
        match = Numbered().Match(name);
        if (match.Success) return new(match.Groups["base"].Value, int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture));
        match = LegacyDated().Match(name);
        if (match.Success && IsDate(match.Groups["date"].Value))
            return new(match.Groups["base"].Value, 0);
        return new(name, 0);
    }

    /// <summary>The same for a former copy whose name was taken: "demo_v11 (2).kdbx" belongs to "demo". As the open vault it would be one of its own.</summary>
    public static VersionName ParseCopy(string path)
    {
        var match = Repeated().Match(Path.GetFileNameWithoutExtension(path));
        return Parse(match.Success ? match.Groups["name"].Value + ".kdbx" : path);
    }

    // The file as it was before an update of the format, see VaultSession.Upgrade: "demo_format-v1.kdbx", "demo_format-v1 (2).kdbx".
    [GeneratedRegex(@"^(?<name>.+)_format-v[1-9]\d{0,8}(?<again> \(\d{1,4}\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FormerFormat();

    /// <summary>Whether this is, by its name, a file kept by an update of the format. With <paramref name="main"/>: of that vault, also when the version is in its name.</summary>
    public static bool IsFormerFormat(string path, string? main = null)
    {
        var match = FormerFormat().Match(Path.GetFileNameWithoutExtension(path));
        if (!match.Success || !Path.GetExtension(path).Equals(".kdbx", StringComparison.OrdinalIgnoreCase)) return false;
        // The update may have been of a file with a number or a date in its name, "demo_2026-11-07_v7_format-v1.kdbx".
        return main is null || string.Equals(Path.GetFileNameWithoutExtension(main), match.Groups["name"].Value, StringComparison.OrdinalIgnoreCase) ||
            ParseCopy(match.Groups["name"].Value + ".kdbx").BaseName.Equals(ParseCopy(main).BaseName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The same with the very name an update gives, not with " (2)" after it because that name was taken.</summary>
    public static bool IsExactFormerFormat(string path, string main) => IsFormerFormat(path, main) && !FormerFormat().Match(Path.GetFileNameWithoutExtension(path)).Groups["again"].Success;

    /// <summary>The files next to the vault that updates of its format have kept.</summary>
    public static IReadOnlyList<string> FormerFormats(string main) =>
        Directory.EnumerateFiles(DirectoryOf(main), "*_format-v*.kdbx").Where(file => IsFormerFormat(file, main)).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private static bool IsDate(string value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public static string PathFor(string directory, string baseName, int number) =>
        Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{baseName}_v{number}.kdbx"));

    public static string LockPath(string vaultPath) =>
        Path.Combine(DirectoryOf(vaultPath), Parse(vaultPath).BaseName + ".epv-lock");

    /// <summary>Path of the highest number among the file names of the series, or null when it has no numbered files.</summary>
    public static string? FindLatest(string vaultPath)
    {
        string baseName = Parse(vaultPath).BaseName;
        return Directory.EnumerateFiles(DirectoryOf(vaultPath), "*.kdbx")
            .Where(file => Path.GetExtension(file).Equals(".kdbx", StringComparison.OrdinalIgnoreCase))
            .Select(file => (File: file, Name: Parse(file)))
            .Where(x => x.Name.Number > 0 && x.Name.BaseName.Equals(baseName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Name.Number)
            .Select(x => x.File)
            .FirstOrDefault();
    }

    /// <summary>
    /// A file of the series whose name has a greater number than <paramref name="version"/>, the version of the vault in
    /// <paramref name="vaultPath"/>. Null when there is none. No other file is opened.
    /// </summary>
    public static string? FindNewer(string vaultPath, int version)
    {
        string? latest = FindLatest(vaultPath);
        return latest is not null && Parse(latest).Number > version ? latest : null;
    }

    /// <summary>All the files <see cref="FindNewer"/> chooses from, the greatest number first.</summary>
    public static IReadOnlyList<string> NewerFiles(string vaultPath, int version)
    {
        string baseName = Parse(vaultPath).BaseName;
        return Directory.EnumerateFiles(DirectoryOf(vaultPath), "*.kdbx").Select(file => (File: file, Name: Parse(file)))
            .Where(x => Path.GetExtension(x.File).Equals(".kdbx", StringComparison.OrdinalIgnoreCase) && x.Name.Number > version && x.Name.BaseName.Equals(baseName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Name.Number).Select(x => x.File).ToList();
    }

    /// <summary>The greatest number in the file names of the series; 0 when no name has one.</summary>
    public static int LatestNumber(string vaultPath) => FindLatest(vaultPath) is { } file ? Parse(file).Number : 0;

    /// <summary>The number after the next save. A new file also continues after the greatest number in the folder.</summary>
    public static int Next(int version, int latestInFolder = 0) => checked(Math.Max(version, latestInFolder) + 1);

    /// <summary>
    /// The file of a new vault with the name chosen by the user: Personal.kdbx, or Personal_v1.kdbx with the
    /// version in file names. A name already used by a vault in the folder is refused, otherwise the two would mix.
    /// </summary>
    public static string FirstPath(string chosenPath, bool versionInName)
    {
        string full = Path.GetFullPath(chosenPath), baseName = Parse(full).BaseName;
        string plain = Path.Combine(DirectoryOf(full), baseName + ".kdbx");
        if (FindLatest(full) is not null || File.Exists(plain)) throw new VaultException(SeriesExists);
        return versionInName ? PathFor(DirectoryOf(full), baseName, 1) : plain;
    }

    /// <summary>A file of the series as found on disk. Number is 0 when it is not known without opening the file.</summary>
    public sealed record VersionFile(string Path, int Number, DateTime ModifiedUtc, long Size, bool IsCurrent, bool IsLatest);

    /// <summary>
    /// The files of the series of <paramref name="vaultPath"/> in its folder: the numbered ones, the newest number first,
    /// then {name}.kdbx without a number. The given file is always in the list (marked current) with the number
    /// <paramref name="version"/> of the open vault. Only the folder listing and file sizes and times are read; no file is opened.
    /// </summary>
    public static IReadOnlyList<VersionFile> List(string vaultPath, int version)
    {
        string current = Path.GetFullPath(vaultPath);
        string baseName = Parse(current).BaseName;
        var files = Directory.EnumerateFiles(DirectoryOf(current), "*.kdbx")
            .Where(file => Path.GetExtension(file).Equals(".kdbx", StringComparison.OrdinalIgnoreCase))
            .Select(file => (File: Path.GetFullPath(file), Name: ParseCopy(file)))
            .Where(x => x.Name.BaseName.Equals(baseName, StringComparison.OrdinalIgnoreCase) &&
                (x.Name.Number > 0 || Path.GetFileNameWithoutExtension(x.File).Equals(baseName, StringComparison.OrdinalIgnoreCase)))
            .Select(x => (x.File, x.Name.Number))
            .Where(x => !x.File.Equals(current, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (File.Exists(current)) files.Add((current, version));
        int latest = files.Count == 0 ? 0 : files.Max(x => x.Number);
        return files
            .OrderByDescending(x => x.Number).ThenBy(x => x.File, StringComparer.OrdinalIgnoreCase)
            .Select(x =>
            {
                var info = new FileInfo(x.File);
                bool exists = info.Exists;
                return new VersionFile(x.File, x.Number, exists ? info.LastWriteTimeUtc : default, exists ? info.Length : 0,
                    x.File.Equals(current, StringComparison.OrdinalIgnoreCase), x.Number > 0 && x.Number == latest);
            })
            .ToList();
    }

    private static string DirectoryOf(string path) => Path.GetDirectoryName(Path.GetFullPath(path))!;
}
