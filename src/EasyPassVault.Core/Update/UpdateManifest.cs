using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EasyPassVault.Core;

/// <summary>A version of the program: always three numbers, "1.61.0"; the window shows two, "1.61".</summary>
public static partial class UpdateVersion
{
    [GeneratedRegex(@"^(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static Version? Parse(string? text) => text is not null && Pattern().IsMatch(text) ? new Version(text) : null;
    /// <summary>The tag of a release: "v1.61.0".</summary>
    public static Version? ParseTag(string? tag) => tag is ['v', ..] ? Parse(tag[1..]) : null;
    /// <summary>Without a fourth number, which an assembly always has: otherwise 1.61.0 and 1.61.0.0 would not be equal.</summary>
    public static Version Of(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
    public static string Tag(Version version) => "v" + version.ToString(3);
    public static string Display(Version version) => FormattableString.Invariant($"{version.Major}.{version.Minor:D2}");
}

/// <summary>The public key of the author. The private one is only on the author's computer: see scripts/New-ReleaseKey.ps1.</summary>
public static class UpdateKey
{
    public const string FileName = "update-public-key.txt";
    private const string Curve = "1.2.840.10045.3.1.7"; // NIST P-256

    /// <summary>The key built into this program. Empty until the author has made one: then nothing is installed.</summary>
    public static string BuiltIn { get; } = Resource(FileName).Trim();

    internal static string Resource(string name)
    {
        using var stream = typeof(UpdateKey).Assembly.GetManifestResourceStream("EasyPassVault.Update." + name) ?? throw new InvalidOperationException("Missing in the program: " + name);
        return new StreamReader(stream).ReadToEnd();
    }

    /// <summary>Only a public ECDSA key on the curve P-256 in PEM is accepted.</summary>
    public static ECDsa Read(string pem)
    {
        var key = ECDsa.Create();
        try
        {
            var found = PemEncoding.Find(pem);
            if (pem[found.Label] != "PUBLIC KEY" || pem.Trim().Length != pem[found.Location].Length) throw new CryptographicException("Not a public key.");
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pem[found.Base64Data]), out _);
            if (!IsP256(key)) throw new CryptographicException("Another kind of key.");
            return key;
        }
        catch (Exception ex) { key.Dispose(); throw ex is CryptographicException ? ex : new CryptographicException("The public key cannot be read.", ex); }
    }

    public static bool IsP256(ECDsa key) => key.KeySize == 256 && key.ExportParameters(false).Curve is { IsNamed: true } curve && (curve.Oid.Value ?? Oid.FromFriendlyName(curve.Oid.FriendlyName!, OidGroup.All).Value) == Curve;

    /// <summary>A short name of the key to compare by eye.</summary>
    public static string Fingerprint(ECDsa key) => string.Join(" ", Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo())).Chunk(4).Take(8).Select(part => new string(part)));
}

/// <summary>
/// The description of a release. It is the thing that is signed: the number of the version together with the size and the SHA-256
/// of the archive and of the program in it. So a signed old version cannot be given out as a new one.
/// </summary>
public sealed record UpdateManifest
{
    public const string FileName = "easy-pass-vault-update.json", SignatureName = "easy-pass-vault-update.sig", ArchiveName = "easy-pass-vault-win-x64.zip";
    public const string Format = "easy-pass-vault-update-1";
    public const int MaxBytes = 256 * 1024, MaxSignatureBytes = 256;
    public const long MaxArchiveBytes = 400L * 1024 * 1024, MaxProgramBytes = 800L * 1024 * 1024;

    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, AllowDuplicateProperties = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, MaxDepth = 8 };

    [JsonPropertyName("format"), JsonRequired] public string FormatName { get; init; } = Format;
    [JsonPropertyName("version"), JsonRequired] public string VersionText { get; init; } = "";
    [JsonPropertyName("file"), JsonRequired] public string File { get; init; } = ArchiveName;
    [JsonPropertyName("size"), JsonRequired] public long Size { get; init; }
    [JsonPropertyName("sha256"), JsonRequired] public string Hash { get; init; } = "";
    [JsonPropertyName("programSize"), JsonRequired] public long ProgramSize { get; init; }
    [JsonPropertyName("programSha256"), JsonRequired] public string ProgramHash { get; init; } = "";
    [JsonPropertyName("notes"), JsonRequired] public IReadOnlyList<VersionNotes> Notes { get; init; } = [];

    [JsonIgnore] public Version Version => UpdateVersion.Parse(VersionText)!;

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(Checked(), Json);

    private UpdateManifest Checked()
    {
        static bool IsHash(string text) => text is { Length: 64 } && text.All(char.IsAsciiHexDigitLower);
        if (FormatName != Format || File != ArchiveName || UpdateVersion.Parse(VersionText) is null || !IsHash(Hash) || !IsHash(ProgramHash) ||
            Size is <= 0 or > MaxArchiveBytes || ProgramSize is <= 0 or > MaxProgramBytes || Notes is null) throw new JsonException("Wrong description of a release.");
        return this with { Notes = ReleaseNotes.Clean(Notes) };
    }

    public static byte[] Sign(byte[] manifest, ECDsa key)
    {
        if (!UpdateKey.IsP256(key)) throw new CryptographicException("Another kind of key.");
        return key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    /// <summary>
    /// Reads the description only after its signature has been checked, over the very bytes that came. The version must be the one of
    /// the release it lies in, and newer than the installed one.
    /// </summary>
    public static UpdateManifest Open(byte[] manifest, byte[] signature, string publicKey, Version release, Version installed)
    {
        if (publicKey.Length == 0) throw new UpdateException(UpdateProblem.NoKey);
        UpdateManifest read;
        try
        {
            using var key = UpdateKey.Read(publicKey);
            if (manifest.Length > MaxBytes || signature.Length > MaxSignatureBytes ||
                !key.VerifyData(manifest, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) throw new UpdateException(UpdateProblem.BadSignature);
            read = (JsonSerializer.Deserialize<UpdateManifest>(manifest, Json) ?? throw new JsonException()).Checked();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or NotSupportedException) { throw new UpdateException(UpdateProblem.BadSignature, ex); }
        if (read.Version != UpdateVersion.Of(release)) throw new UpdateException(UpdateProblem.BadSignature);
        if (read.Version <= UpdateVersion.Of(installed)) throw new UpdateException(UpdateProblem.NotNewer);
        return read;
    }

    internal static string HashOf(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));
}
