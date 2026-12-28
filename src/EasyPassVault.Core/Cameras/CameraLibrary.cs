using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace EasyPassVault.Core;

/// <summary>
/// A library that is not a part of the program: it is downloaded only when the user presses the button and deleted after the
/// import. The address and the hash of the package are fixed here, so another file is never used.
/// </summary>
/// <param name="Sha512">In Base64, as nuget.org states it for this version.</param>
/// <param name="Files">What is taken out of the package, with the SHA-256 of every file: it is checked again before the library is loaded.</param>
public sealed record CameraLibrary(string Id, string Version, long PackageBytes, string Sha512, IReadOnlyList<CameraLibraryFile> Files)
{
    public Uri Page => new($"https://www.nuget.org/packages/{Id}");
    public Uri Package => new($"https://api.nuget.org/v3-flatcontainer/{Id.ToLowerInvariant()}/{Version}/{Id.ToLowerInvariant()}.{Version}.nupkg");
    public int DownloadMegabytes => (int)Math.Round(PackageBytes / 1e6);
    public int DiskMegabytes => (int)Math.Round(Files.Sum(file => file.Bytes) / 1e6);

    /// <summary>The cameras of Windows Runtime for .NET. License: https://aka.ms/WinSDKLicenseURL</summary>
    public static readonly CameraLibrary Microsoft = new("Microsoft.Windows.SDK.NET.Ref", "10.0.26100.87", 14_276_686,
        "ESBNznwNe82NJ1kJAauV9gqkNY5v2P5RZC5jHqPg7aVOtdElawwiZQBPxBXc/G7PCPLhvTjnYMufSHQfXBo7Iw==",
        [new("lib/net9.0/Microsoft.Windows.SDK.NET.dll", 27_249_976, "C31A32FEBB8798D7D8A0BCBF2F2373D34ACEF3B3EB9AAC5BDDE2F94698098C12"), new("lib/net9.0/WinRT.Runtime.dll", 598_840, "42AC514D4AECDD3137B5F6513270DE8082AF81D9F205A62B7379F0F3F229319C")]);

    /// <summary>OpenCV with the C functions of OpenCvSharp. License: Apache 2.0, https://github.com/shimat/opencvsharp</summary>
    public static readonly CameraLibrary OpenCv = new("OpenCvSharp4.runtime.win", "4.14.0.20261127", 40_878_800,
        "t4yVJvL2k8r/bKzXQSk0hJMH5IqT+dheGfTlAe+fZ7scVsTCc8ThGw7AGSKzcxo5bP37bhrlIiSU9aR1GqYa9g==",
        [new("runtimes/win-x64/native/OpenCvSharpExtern.dll", 69_069_824, "2FFC333F04660046988CDC376FB357800F371137EFBC2BC2C4FBA36B4DB165E1"), new("runtimes/win-x64/native/opencv_videoio_ffmpeg4140_64.dll", 30_518_784, "131D7657A173F659DE69E1E331916E4A9C0D8CF7BDE7201A6988AF6056B94853")]);
}

public sealed record CameraLibraryFile(string Entry, long Bytes, string Sha256)
{
    public string Name => Entry[(Entry.LastIndexOf('/') + 1)..];
}

/// <summary>Downloads, checks and deletes the libraries. They lie in a folder next to the program, one folder for each.</summary>
/// <param name="download">Gives the package; the tests put their own here, so they need no network.</param>
public sealed class CameraLibraryStore(string root, Func<Uri, CancellationToken, Task<Stream>>? download = null)
{
    public const string FolderName = "easy-pass-vault.camera";
    private static readonly Lazy<HttpClient> Http = new(() => new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(20) }) { Timeout = TimeSpan.FromMinutes(30) });
    private readonly Func<Uri, CancellationToken, Task<Stream>> download = download ?? (async (address, cancel) =>
    {
        // Nothing but the address goes out: no name of the program, no cookies.
        var answer = await Http.Value.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
    });

    public string FolderOf(CameraLibrary library) => Path.Combine(root, library.Id + "." + library.Version);
    public string PathOf(CameraLibrary library, CameraLibraryFile file) => Path.Combine(FolderOf(library), file.Name);

    /// <summary>A quick look by the sizes; the contents are checked before the library is used.</summary>
    public bool IsInstalled(CameraLibrary library)
    {
        try { return !File.Exists(MarkOf(library)) && library.Files.All(file => new FileInfo(PathOf(library, file)) is { Exists: true } info && info.Length == file.Bytes); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <param name="progress">From 0 to 1.</param>
    public async Task Install(CameraLibrary library, Action<double> progress, CancellationToken cancel)
    {
        Uninstall(library);
        // The package is small enough for the memory, so nothing unchecked ever lies on the disk.
        byte[] package = new byte[library.PackageBytes];
        try
        {
            using var stream = await download(library.Package, cancel).ConfigureAwait(false);
            int length = 0;
            while (length < package.Length)
            {
                int count = await stream.ReadAsync(package.AsMemory(length, Math.Min(128 * 1024, package.Length - length)), cancel).ConfigureAwait(false);
                if (count == 0) break;
                progress((length += count) / (double)package.Length);
            }
            if (length != package.Length || await stream.ReadAsync(new byte[1], cancel).ConfigureAwait(false) != 0) throw new VaultException(NotTheSame);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !cancel.IsCancellationRequested)
        { throw new VaultException("Библиотека не скачалась. Проверьте интернет и попробуйте ещё раз", ex); }
        if (!CryptographicOperations.FixedTimeEquals(SHA512.HashData(package), Convert.FromBase64String(library.Sha512))) throw new VaultException(NotTheSame);
        cancel.ThrowIfCancellationRequested();
        try
        {
            using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
            Directory.CreateDirectory(FolderOf(library));
            foreach (var file in library.Files)
            {
                var entry = archive.GetEntry(file.Entry) ?? throw new VaultException(NotTheSame);
                if (entry.Length != file.Bytes) throw new VaultException(NotTheSame);
                byte[] bytes = new byte[file.Bytes];
                using (var from = entry.Open()) await from.ReadExactlyAsync(bytes, cancel).ConfigureAwait(false);
                await File.WriteAllBytesAsync(PathOf(library, file), bytes, cancel).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Uninstall(library);
            if (ex is InvalidDataException) throw new VaultException(NotTheSame, ex);
            if (ex is IOException or UnauthorizedAccessException) throw new VaultException("Библиотеку не удалось записать на диск. Проверьте свободное место и доступ к папке программы", ex);
            throw;
        }
    }

    private const string NotTheSame = "Скачался не тот файл, программа его удалила. Попробуйте ещё раз";

    /// <summary>
    /// Opens the files so that nobody can change them, and checks their contents. They stay locked until the result is disposed.
    /// </summary>
    public IDisposable Lock(CameraLibrary library)
    {
        var files = new Locked();
        try
        {
            foreach (var file in library.Files)
            {
                var stream = new FileStream(PathOf(library, file), FileMode.Open, FileAccess.Read, FileShare.Read);
                files.Add(stream);
                if (stream.Length != file.Bytes || !Convert.ToHexString(SHA256.HashData(stream)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new CameraException(CameraProblem.Failed, "A file of the library was changed.");
            }
            return files;
        }
        catch { files.Dispose(); throw; }
    }

    /// <summary>False when a file is still in use. The next call, or the next start of the program, deletes the rest.</summary>
    public bool Uninstall(CameraLibrary library)
    {
        try
        {
            // Only files with known names: nothing of somebody else is deleted together with them.
            if (Directory.Exists(FolderOf(library)))
            {
                foreach (var file in library.Files) File.Delete(PathOf(library, file));
                File.Delete(MarkOf(library));
            }
            foreach (string folder in new[] { FolderOf(library), root })
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private string MarkOf(CameraLibrary library) => Path.Combine(FolderOf(library), "delete.txt");

    /// <summary>For a library that Windows still holds: it is not offered any more and goes away at the next start.</summary>
    public void DeleteLater(CameraLibrary library)
    {
        try { if (Directory.Exists(FolderOf(library))) File.WriteAllText(MarkOf(library), ""); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void DeleteMarked(params CameraLibrary[] libraries)
    {
        foreach (var library in libraries) if (File.Exists(MarkOf(library))) Uninstall(library);
    }

    private sealed class Locked : IDisposable
    {
        private readonly List<FileStream> files = [];
        public void Add(FileStream file) => files.Add(file);
        public void Dispose() { foreach (var file in files) file.Dispose(); }
    }
}
