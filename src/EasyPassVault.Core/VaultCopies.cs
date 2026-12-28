using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyPassVault.Core;

/// <summary>The encrypted file of a vault in memory. Its bytes are never changed.</summary>
public sealed class VaultImage(string fileName, int version, byte[] bytes, string hash, bool viewOnly = false)
{
    /// <summary>The vault may not be written anywhere by this program: no copy of it either.</summary>
    public bool ViewOnly { get; } = viewOnly;
    public string FileName { get; } = fileName;
    public int Version { get; } = version;
    internal byte[] Bytes { get; } = bytes;
    public string Hash { get; } = hash;
}

/// <summary>What is known of the copy of one vault in one folder. Kept in the settings file: nothing of it is secret.</summary>
/// <param name="Vault">The full path of the vault.</param>
/// <param name="Name">The file of the last copy; empty when there is none yet or it must not be replaced.</param>
/// <param name="Hash">The hash of that file. A file with another one is not ours any more: it is never replaced or deleted.</param>
/// <param name="Owed">The vault was saved and the copy was not written yet.</param>
/// <param name="Left">Former copies that could not be deleted, in the form of <see cref="PastFile"/>.</param>
public sealed record VaultCopy(string Vault, string Folder, string Name = "", int Version = 0, DateTime WrittenUtc = default, string Hash = "", bool Owed = false, string Left = "");

public enum CopyProblem { DriveMissing, FolderMissing, DiskFull, AccessDenied, Busy, Other }

/// <summary>The copy of the vault on another disk: one file, always the last one.</summary>
public static class VaultCopying
{
    /// <summary>
    /// Writes the copy and returns what is known of it now. The former copy is replaced or deleted only after the new one was
    /// read back and compared, and only while it is the file that was written here. Any other file keeps its name, the copy
    /// then gets a free one.
    /// </summary>
    /// <exception cref="SaveException">The copy was not written. The former one is as it was.</exception>
    public static VaultCopy Write(VaultCopy last, VaultImage image, CancellationToken cancel = default, AtomicVaultFile? writer = null)
    {
        if (image.ViewOnly) throw new VaultException(VaultSession.NewerFormat);
        writer ??= new();
        string folder = last.Folder, stem = VaultVersions.Parse(image.FileName).BaseName;
        try
        {
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException();
            for (int attempt = 0; ; attempt++)
            {
                var (name, state) = Place(last, image, folder, cancel);
                bool renamed = last.Name.Length > 0 && !name.Equals(last.Name, StringComparison.OrdinalIgnoreCase);
                var left = PastFile.Read(last.Left).ToList();
                bool gone = true;
                if (state != PlaceState.Same)
                    try
                    {
                        gone = writer.WriteCopy(folder, stem, name, image.Bytes, state == PlaceState.Ours ? Convert.FromHexString(last.Hash) : null,
                            renamed ? (last.Name, Convert.FromHexString(last.Hash)) : null, last.Hash.Length > 0 ? Convert.FromHexString(last.Hash) : null, cancel);
                    }
                    // Somebody has taken or changed the file at this very moment: another name.
                    catch (VaultException ex) when (ex is not SaveException && attempt < 3) { continue; }
                else if (renamed) gone = writer.DeleteCopy(Path.Combine(folder, last.Name), last.Hash);
                if (!gone) left.Add(new(last.Name, last.Version, last.Hash));
                left.RemoveAll(file => file.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || (gone || file.Name != last.Name) && writer.DeleteCopy(Path.Combine(folder, file.Name), file.Hash));
                return new(last.Vault, folder, name, image.Version, DateTime.UtcNow, image.Hash, Owed: false, PastFile.Write(left));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw AtomicVaultFile.Describe(ex); }
    }

    private enum PlaceState { Free, Ours, Same }

    /// <summary>The name of the vault, or the first free one with a number: "demo (2).kdbx".</summary>
    private static (string Name, PlaceState State) Place(VaultCopy last, VaultImage image, string folder, CancellationToken cancel)
    {
        string stem = Path.GetFileNameWithoutExtension(image.FileName), extension = Path.GetExtension(image.FileName);
        for (int n = 1; ; n++)
        {
            cancel.ThrowIfCancellationRequested();
            string name = n == 1 ? image.FileName : $"{stem} ({n}){extension}", path = Path.Combine(folder, name);
            if (Directory.Exists(path)) continue;
            if (!File.Exists(path)) return (name, PlaceState.Free);
            // Only the file from the record was written here. Any other one stays, even with the very same contents: it may be the
            // vault itself, when the folder is its own, or a copy made by the user.
            if (!name.Equals(last.Name, StringComparison.OrdinalIgnoreCase)) continue;
            string hash = Convert.ToHexString(AtomicVaultFile.HashFile(path));
            if (hash == last.Hash) return (name, hash == image.Hash ? PlaceState.Same : PlaceState.Ours);
        }
    }

    /// <summary>
    /// After a save: what is known of the copies when the vault goes from <paramref name="from"/> to <paramref name="to"/>, and that
    /// a copy into <paramref name="folder"/> is owed. A copy newer than the version that was edited holds edits that the vault does not
    /// have: an old version was opened. Such a copy is forgotten here, so it is never replaced or deleted.
    /// </summary>
    /// <param name="folder">Null: the copies are off.</param>
    /// <param name="older">For a format without numbers: see <see cref="IsOlder"/>.</param>
    /// <param name="moved">False when the previous file stays a vault of its own, in another folder.</param>
    public static VaultCopyList AfterSave(VaultCopyList copies, string from, string to, int fromVersion, string? folder, bool moved, bool older = false)
    {
        bool same = RecentVaultList.Same(from, to);
        var list = copies.Select(copy => !same && moved && RecentVaultList.Same(copy.Vault, from) ? copy with { Vault = to } : copy)
            .Select(copy => RecentVaultList.Same(copy.Vault, to) && (copy.Version > fromVersion || older) ? copy with { Name = "", Version = 0, Hash = "", WrittenUtc = default, Left = "" } : copy);
        var result = VaultCopyList.From(list);
        if (folder is null) return result;
        return result.With((result.Find(to, folder) ?? new(to, folder)) with { Owed = true });
    }

    /// <summary>
    /// Without a number of the vault only the times tell that an older file has been put back in its place: the copy was written after the
    /// last save of the open file and holds something else. That is also so after an edit in another program; the copy then stays under its name.
    /// </summary>
    public static bool IsOlder(VaultSession vault, VaultCopy? copy) => !vault.Features.Versions && copy is { Hash.Length: > 0 } && copy.Hash != vault.Image.Hash && !(vault.LastSavedAt >= copy.WrittenUtc);

    /// <summary>When the vault is opened: whether the copy that could not be written earlier should be written now.</summary>
    public static bool IsOwed(VaultCopy? copy, VaultImage image) => copy is { Owed: true } && image.Version >= copy.Version && copy.Hash != image.Hash;

    /// <summary>Why the copy was not written, as it looks at this moment.</summary>
    public static CopyProblem ProblemOf(Exception? failure, string folder)
    {
        if (!Directory.Exists(folder)) return Directory.Exists(Path.GetPathRoot(folder)) ? CopyProblem.FolderMissing : CopyProblem.DriveMissing;
        return (failure as SaveException)?.Reason switch
        {
            SaveFailure.DiskFull => CopyProblem.DiskFull, SaveFailure.AccessDenied => CopyProblem.AccessDenied, SaveFailure.Busy => CopyProblem.Busy,
            SaveFailure.Unavailable => CopyProblem.DriveMissing, _ => CopyProblem.Other
        };
    }

    public static bool IsNetwork(string folder) => folder.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>The same drive letter or network share. Two letters on one disk are not told apart from two disks.</summary>
    public static bool SameDrive(string a, string b) => string.Equals(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}

/// <summary>The copies known to the program, the last written ones first. Immutable and compared by contents, like <see cref="RecentVaultList"/>.</summary>
[JsonConverter(typeof(VaultCopyListConverter))]
public sealed class VaultCopyList : IReadOnlyList<VaultCopy>, IEquatable<VaultCopyList>
{
    private const int Max = 20, MaxPathLength = 1024;
    public static readonly VaultCopyList Empty = new([]);
    private readonly VaultCopy[] items;
    private VaultCopyList(VaultCopy[] items) => this.items = items;

    public static VaultCopyList From(IEnumerable<VaultCopy> items) => new(items.Where(IsWhole)
        .DistinctBy(copy => (copy.Vault.ToUpperInvariant(), copy.Folder.ToUpperInvariant())).Take(Max).ToArray());

    public VaultCopy this[int index] => items[index];
    public int Count => items.Length;
    public IEnumerator<VaultCopy> GetEnumerator() => ((IEnumerable<VaultCopy>)items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public VaultCopy? Find(string vault, string? folder) => items.FirstOrDefault(copy => RecentVaultList.Same(copy.Vault, vault) && RecentVaultList.Same(copy.Folder, folder));
    public VaultCopyList With(VaultCopy copy) => From(items.Prepend(copy));

    /// <summary>The folder without the slash at the end; null when it is not a full path.</summary>
    public static string? CleanFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder.Length > MaxPathLength || folder.Any(char.IsControl) || !Path.IsPathFullyQualified(folder)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static bool IsWhole(VaultCopy? copy) => copy is { Vault: not null, Name: not null, Hash: not null, Left: not null, Version: >= 0 } && copy.Vault.Length is > 0 and <= MaxPathLength &&
        CleanFolder(copy.Folder) == copy.Folder && (copy.Name.Length == 0 ? copy.Hash.Length == 0 : Path.GetFileName(copy.Name) == copy.Name && copy.Hash.Length == 64 && copy.Hash.All(char.IsAsciiHexDigitUpper));

    public bool Equals(VaultCopyList? other) => other is not null && items.SequenceEqual(other.items);
    public override bool Equals(object? obj) => Equals(obj as VaultCopyList);
    public override int GetHashCode() => items.Aggregate(0, (hash, item) => HashCode.Combine(hash, item));
}

internal sealed class VaultCopyListConverter : JsonConverter<VaultCopyList>
{
    public override VaultCopyList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return VaultCopyList.Empty;
        var result = new List<VaultCopy>();
        foreach (var element in document.RootElement.EnumerateArray().Take(50))
            try { if (element.Deserialize<VaultCopy>() is { } copy) result.Add(copy); }
            catch (Exception ex) when (ex is JsonException or NotSupportedException) { }
        return VaultCopyList.From(result);
    }

    public override void Write(Utf8JsonWriter writer, VaultCopyList value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value.ToArray(), options);
}
