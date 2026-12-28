using System.Security.Cryptography;

namespace EasyPassVault.Core;

// The format of the open file and its update to a newer one. What the formats are is in VaultFormats.cs.
public sealed partial class VaultSession
{
    public const string NewerFormat = "Формат хранилища новее программы. Файл открыт только для просмотра, изменения не записаны.";

    private bool formatWritten; // The number is in the file; before 1.62 it was not.

    /// <summary>The format of the file. A newer one is shown with everything this program knows.</summary>
    public VaultFormat Format { get; private set; } = VaultFormats.Latest;

    /// <summary>The file was written by a newer version of the program, or its number cannot be read: it is opened to look at, and nothing saves it.</summary>
    public bool IsNewerFormat { get; private set; }

    /// <summary>The number of a newer format; null when it cannot be read.</summary>
    public int? NewerFormatNumber { get; private set; }

    public bool IsViewOnly => readOnly || IsNewerFormat;
    public bool CanUpgrade => !IsViewOnly && Format.Number < VaultFormats.Latest.Number;

    private void TakeFormat(VaultFormats.Found found)
    {
        var format = found.Known ?? VaultFormats.Latest;
        if (format != Format) Features = VaultFeatures.Of(format);
        (Format, IsNewerFormat, NewerFormatNumber, formatWritten) = (format, found.Known is null, found.Known is null ? found.Number : null, found.Written);
    }

    /// <summary>The name for the file as it was before the update, next to it: "demo_format-v1.kdbx", or the first free one with a number.</summary>
    /// <remarks>It has no number of a version, so it belongs to no series: it is never taken for a past file, counted or deleted.</remarks>
    public string FormerFormatPath
    {
        get
        {
            ThrowIfDisposed();
            string directory = Path.GetDirectoryName(FilePath)!, wanted = $"{Path.GetFileNameWithoutExtension(DamagedMain ?? FilePath)}_format-v{Format.Number}.kdbx";
            if (IsFormerFile || IsKeptOriginal) return FilePath; // It is that copy.
            string plain = Path.Combine(directory, wanted);
            try { return SameAsOpened(directory, wanted) ?? Path.Combine(directory, FreeName(directory, wanted)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return plain; } // It is told when the update is tried.
        }
    }

    /// <summary>
    /// Opened by <see cref="OpenPast"/> instead of a damaged or missing main file: the file an update of the format has kept. It is
    /// only read. A save writes the contents under the main name.
    /// </summary>
    public bool IsFormerFile => DamagedMain is not null && VaultVersions.IsFormerFormat(FilePath);

    /// <summary>
    /// The file an update of the format has kept is open by itself: by its name, and by an older format inside, so that a vault the user
    /// has named so is not taken for it. It may be the only file from before, so it is never written: the edits go into <see cref="EditsPath"/>.
    /// </summary>
    public bool IsKeptOriginal => DamagedMain is null && Format.Number < VaultFormats.Latest.Number && VaultVersions.IsFormerFormat(FilePath);

    /// <summary>The file the next save writes, without the version in names: "demo_format-v1_edited.kdbx" for a kept original, otherwise the open one.</summary>
    public string EditsPath
    {
        get
        {
            ThrowIfDisposed();
            if (!IsKeptOriginal) return FilePath;
            string directory = Path.GetDirectoryName(FilePath)!, wanted = EditsName;
            try { return Path.Combine(directory, FreeName(directory, wanted)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Path.Combine(directory, wanted); } // It is told by the save.
        }
    }

    private string EditsName => IsKeptOriginal ? Path.GetFileNameWithoutExtension(FilePath) + "_edited.kdbx" : Path.GetFileName(FilePath);

    /// <summary>A copy of this very file that an update broken off later has left. Another one is not needed.</summary>
    private string? SameAsOpened(string directory, string wanted)
    {
        string stem = Path.GetFileNameWithoutExtension(wanted);
        foreach (string file in Directory.EnumerateFiles(directory, stem + "*.kdbx"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!name.Equals(stem, StringComparison.OrdinalIgnoreCase) && !(name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) && name.EndsWith(')'))) continue;
            try { if (new FileInfo(file).Length == snapshot.Length && AtomicVaultFile.IsUnchanged(file, fingerprint)) return file; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // Held by somebody: then a new one.
        }
        return null;
    }

    /// <summary>
    /// Saves the vault in the latest format under the same name, together with the unsaved edits. Before that the file is copied byte for
    /// byte to <see cref="FormerFormatPath"/> and the copy is compared. If anything fails, the file and its format stay as they were; a copy that
    /// was already made stays too and is used by the next try.
    /// </summary>
    /// <returns>The copy of the former file, and what the save has left over.</returns>
    /// <exception cref="SaveException">The copy or the new file could not be written.</exception>
    public (string FormerFile, SaveResult Result) Upgrade(VaultChanges changes, SaveOptions options)
    {
        ThrowIfDisposed();
        if (IsViewOnly) throw new VaultException(NewerFormat);
        if (!CanUpgrade) throw new InvalidOperationException("The vault has the latest format already.");
        string copy = FilePath;
        try
        {
            // The copy has to be of the file that is going to be replaced.
            AtomicVaultFile.VerifyUnchanged(FilePath, fingerprint);
            copy = FormerFormatPath;
            if (!File.Exists(copy)) writer.WriteNew(copy + ".epv-lock", () => copy, snapshot, () => CryptographicOperations.FixedTimeEquals(SHA256.HashData(snapshot), fingerprint));
            AtomicVaultFile.VerifyUnchanged(copy, fingerprint);
        }
        catch (SaveException ex) { throw new SaveException(ex.Reason, ex.Step, ex.InnerException) { FormerCopy = copy }; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { var told = AtomicVaultFile.Describe(ex); throw new SaveException(told.Reason, told.Step, ex) { FormerCopy = copy }; }
        // The former format did not show the date of an entry, so an edited one does not know it. A date of another program must not go with that.
        var entries = database.RootGroup.GetEntries(true).ToDictionary(entry => entry.Uuid.ToHexString());
        if (!Features.Expiry) changes = changes with { Items = [.. changes.Items.Select(item => entries.TryGetValue(item.Id, out var entry) ? item with { Expires = ReadExpiry(entry) } : item)] };
        // The name stays, also with the version in names: a file with a number begins with the next save. The former contents are
        // in the copy, so no past file is made of them.
        return (copy, Save(changes, options with { VersionInName = false, PastFiles = 0, Folder = null }, VaultFormats.Latest, VaultFeatures.All));
    }
}
