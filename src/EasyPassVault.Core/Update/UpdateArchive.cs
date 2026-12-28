using System.IO.Compression;
using System.Security.Cryptography;

namespace EasyPassVault.Core;

/// <summary>
/// The archive of a release: the program and the texts next to it, nothing else. The names are checked before anything is
/// written, and no name of the archive ever becomes a path without that check.
/// </summary>
public static class UpdateArchive
{
    public const string Program = "easy-pass-vault.exe", Licenses = "licenses/";
    public static readonly string[] Texts = ["LICENSE", "TRADEMARKS.md", "THIRD_PARTY_NOTICES.md", "SOURCE.txt"];
    private const int MaxEntries = 64;
    private const long MaxTexts = 16 * 1024 * 1024;

    /// <summary>A file of the program: one of the known names, or a plain name in "licenses" at most two folders deep.</summary>
    public static bool IsKnown(string name)
    {
        if (name == Program || Texts.Contains(name)) return true;
        if (!name.StartsWith(Licenses, StringComparison.Ordinal) || name.Length > 160) return false;
        string[] parts = name.Split('/');
        return parts.Length is 2 or 3 && parts.All(IsPlain);
    }

    private static bool IsPlain(string part) => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') && part[0] != '.' && part[^1] != '.' && !IsDevice(part.Split('.')[0]);
    private static bool IsDevice(string name) => name.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" ||
        name.Length == 4 && char.IsAsciiDigit(name[3]) && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));

    /// <summary>Looks at all names first, then writes the program and, into a folder of its own, the texts.</summary>
    public static void Extract(Stream archive, UpdateManifest manifest, string programPath, string? textsFolder)
    {
        try
        {
            using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
            Inspect(zip, manifest);
            foreach (var entry in zip.Entries.Where(entry => entry.FullName != Program))
            {
                if (textsFolder is null) break;
                string root = Path.GetFullPath(textsFolder) + Path.DirectorySeparatorChar, path = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new UpdateException(UpdateProblem.BadArchive);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var text = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                Copy(entry, text, entry.Length, null);
            }
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var program = new FileStream(programPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Copy(zip.GetEntry(Program)!, program, manifest.ProgramSize, hash);
                program.Flush(flushToDisk: true);
            }
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != manifest.ProgramHash) throw new UpdateException(UpdateProblem.BadArchive);
        }
        catch (InvalidDataException ex) { throw new UpdateException(UpdateProblem.BadArchive, ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw UpdateException.OfDisk(ex); }
    }

    private static void Inspect(ZipArchive zip, UpdateManifest manifest)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long texts = 0;
        if (zip.Entries.Count > MaxEntries) throw new UpdateException(UpdateProblem.BadArchive);
        foreach (var entry in zip.Entries)
        {
            if (!IsKnown(entry.FullName) || !names.Add(entry.FullName) || entry.IsEncrypted) throw new UpdateException(UpdateProblem.BadArchive);
            if (entry.FullName != Program) texts += entry.Length;
            else if (entry.Length != manifest.ProgramSize) throw new UpdateException(UpdateProblem.BadArchive);
        }
        if (!names.Contains(Program) || texts is < 0 or > MaxTexts) throw new UpdateException(UpdateProblem.BadArchive);
    }

    /// <summary>The size in the archive is only a claim: not a byte more is taken.</summary>
    private static void Copy(ZipArchiveEntry entry, Stream to, long size, IncrementalHash? hash)
    {
        using var from = entry.Open();
        var buffer = new byte[128 * 1024];
        long left = size;
        for (int count; (count = from.Read(buffer)) > 0; left -= count)
        {
            if (count > left) throw new UpdateException(UpdateProblem.BadArchive);
            hash?.AppendData(buffer, 0, count);
            to.Write(buffer, 0, count);
        }
        if (left != 0) throw new UpdateException(UpdateProblem.BadArchive);
    }
}
