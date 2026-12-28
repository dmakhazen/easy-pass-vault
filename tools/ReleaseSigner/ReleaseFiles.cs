using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using EasyPassVault.Core;

namespace EasyPassVault.Release;

/// <summary>A mistake that is told to the author in plain words.</summary>
internal sealed class ReleaseException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The private key of the author and the files of a signed release. The checks are the very ones the program makes.</summary>
internal static class ReleaseFiles
{
    public const string KeyName = "easy-pass-vault-release-key.pem";
    public const int MinPassword = 12;
    // PBKDF2 with SHA-256, as OWASP recommends for it.
    private static readonly PbeParameters Protection = new(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);

    /// <summary>Whether the folder lies in the project: a key there could get into Git or into a backup of the project.</summary>
    public static bool IsInside(string folder, string project)
    {
        string inner = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + "\\", outer = Path.TrimEndingDirectorySeparator(Path.GetFullPath(project)) + "\\";
        return inner.StartsWith(outer, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Makes a new key and writes it encrypted (PKCS#8). An existing file is never overwritten. Returns the public key.</summary>
    public static string CreateKey(string path, ReadOnlySpan<char> password)
    {
        if (password.Length < MinPassword) throw new ReleaseException($"Пароль слишком короткий: нужно не меньше {MinPassword} символов.");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            file.Write(Encoding.ASCII.GetBytes(key.ExportEncryptedPkcs8PrivateKeyPem(password, Protection) + "\n"));
            file.Flush(flushToDisk: true);
        }
        // Read back: a key that cannot be opened is worse than none.
        using var again = OpenKey(path, password);
        string publicKey = key.ExportSubjectPublicKeyInfoPem();
        if (again.ExportSubjectPublicKeyInfoPem() != publicKey) throw new ReleaseException("Ключ записался с ошибкой. Не используйте этот файл.");
        return publicKey;
    }

    public static ECDsa OpenKey(string path, ReadOnlySpan<char> password)
    {
        string text = File.ReadAllText(path);
        if (!text.Contains("BEGIN ENCRYPTED PRIVATE KEY", StringComparison.Ordinal)) throw new ReleaseException("Это не ключ выпусков, защищённый паролем: " + path);
        var key = ECDsa.Create();
        try
        {
            key.ImportFromEncryptedPem(text, password);
            if (!UpdateKey.IsP256(key)) throw new ReleaseException("Это ключ другого вида: " + path);
            return key;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException) { key.Dispose(); throw new ReleaseException("Ключ не открылся: неверный пароль или файл повреждён.", ex); }
        catch { key.Dispose(); throw; }
    }

    /// <summary>Whether the private key belongs to the public one that is built into the program.</summary>
    public static void CheckPair(ECDsa key, string publicKey)
    {
        if (publicKey.Trim().Length == 0) throw new ReleaseException("В программе ещё нет открытого ключа. Сначала создайте ключ: scripts/New-ReleaseKey.ps1");
        using var known = UpdateKey.Read(publicKey);
        if (!known.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(key.ExportSubjectPublicKeyInfo())) throw new ReleaseException("Этот ключ не подходит к программе: в ней открытый ключ от другого ключа.");
    }

    /// <summary>The archive, its description and the signature, from the folder of scripts/Publish.ps1.</summary>
    public static UpdateManifest Pack(string published, string target, string versionText, IReadOnlyList<VersionNotes> notes, ECDsa key)
    {
        var version = UpdateVersion.Parse(versionText) ?? throw new ReleaseException("Неверный номер версии: " + versionText);
        if (notes.FirstOrDefault(note => note.Version == versionText) is not { } own || own.Changes.Any(change => !change.ContainsKey("ru") || !change.ContainsKey("en")))
            throw new ReleaseException($"Нет списка изменений версии {versionText} на русском и английском: src/EasyPassVault.Core/Update/release-notes.json");
        string program = Path.Combine(published, UpdateArchive.Program), archive = Path.Combine(target, UpdateManifest.ArchiveName);
        if (!File.Exists(program)) throw new ReleaseException("Нет собранной программы: " + program);
        if (UpdateInstaller.VersionOf(program) != version) throw new ReleaseException($"Собрана версия {UpdateInstaller.VersionOf(program)}, а выпускается {versionText}.");
        Directory.CreateDirectory(target);
        string[] names = Directory.GetFiles(published, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(published, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        foreach (string name in names) if (!UpdateArchive.IsKnown(name)) throw new ReleaseException("Лишний файл в папке сборки: " + name);
        foreach (string name in UpdateArchive.Texts) if (!names.Contains(name)) throw new ReleaseException("В папке сборки нет файла: " + name);
        using (var file = new FileStream(archive, FileMode.CreateNew))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            foreach (string name in names) zip.CreateEntryFromFile(Path.Combine(published, name), name, CompressionLevel.SmallestSize);
        var manifest = new UpdateManifest
        {
            VersionText = versionText, Size = new FileInfo(archive).Length, Hash = HashOf(archive), ProgramSize = new FileInfo(program).Length, ProgramHash = HashOf(program),
            Notes = notes.Where(note => UpdateVersion.Parse(note.Version) <= version).Take(ReleaseNotes.MaxVersions).ToArray()
        };
        byte[] bytes = manifest.ToBytes();
        File.WriteAllBytes(Path.Combine(target, UpdateManifest.FileName), bytes);
        File.WriteAllBytes(Path.Combine(target, UpdateManifest.SignatureName), UpdateManifest.Sign(bytes, key));
        return manifest;
    }

    /// <summary>Checks a release exactly as the program does before it installs one.</summary>
    public static UpdateManifest Verify(string folder, string versionText, string publicKey)
    {
        if (publicKey.Trim().Length == 0) throw new ReleaseException("В программе нет открытого ключа.");
        string trial = Path.Combine(folder, "check-" + Guid.NewGuid().ToString("N"));
        try
        {
            var manifest = UpdateManifest.Open(File.ReadAllBytes(Path.Combine(folder, UpdateManifest.FileName)), File.ReadAllBytes(Path.Combine(folder, UpdateManifest.SignatureName)), publicKey,
                UpdateVersion.Parse(versionText) ?? throw new ReleaseException("Неверный номер версии: " + versionText), new Version(0, 0, 0));
            string archive = Path.Combine(folder, UpdateManifest.ArchiveName);
            if (new FileInfo(archive).Length != manifest.Size || HashOf(archive) != manifest.Hash) throw new ReleaseException("Архив не совпадает с подписанным описанием.");
            Directory.CreateDirectory(trial);
            string program = Path.Combine(trial, UpdateArchive.Program);
            using (var stream = File.OpenRead(archive)) UpdateArchive.Extract(stream, manifest, program, Path.Combine(trial, "files"));
            if (HashOf(program) != manifest.ProgramHash || UpdateInstaller.VersionOf(program) != manifest.Version) throw new ReleaseException("Программа в архиве не та, что в описании.");
            return manifest;
        }
        catch (UpdateException ex) { throw new ReleaseException("Выпуск не прошёл проверку: " + ex.Problem, ex); }
        finally { if (Directory.Exists(trial)) Directory.Delete(trial, recursive: true); }
    }

    private static string HashOf(string file) { using var stream = File.OpenRead(file); return Convert.ToHexStringLower(SHA256.HashData(stream)); }
}
