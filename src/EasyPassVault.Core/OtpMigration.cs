using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace EasyPassVault.Core;

/// <summary>One QR code of an export from Google Authenticator: some of the accounts and which code of how many it is.</summary>
/// <param name="Batch">The number of the export: the same in all of its QR codes.</param>
/// <param name="Index">From 0.</param>
public sealed record OtpMigrationPart(int Batch, int Index, int Count, IReadOnlyList<OtpImportEntry> Entries);

/// <summary>
/// Reads links otpauth-migration://offline?data=… The data is a protocol buffer in Base64. Google has not published its
/// description; the fields are those that other open source programs read:
/// https://github.com/beemdevelopment/Aegis/blob/master/app/src/main/proto/google_auth.proto
/// https://github.com/qistoph/otp_export/blob/master/OtpMigration.proto
/// The encoding itself: https://protobuf.dev/programming-guides/encoding/
/// </summary>
public static class OtpMigration
{
    private const string Scheme = "otpauth-migration:";
    /// <summary>More than fits into any QR code (2953 bytes), with a margin for links from other programs.</summary>
    private const int MaxBytes = 64 * 1024;
    private const int MaxParts = 1000;

    public static bool IsLink(string text) => text.TrimStart().StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>Null when the link is damaged. Nothing about its content is told: it holds keys.</summary>
    public static OtpMigrationPart? TryRead(string link)
    {
        link = link.Trim();
        int question = link.IndexOf('?');
        if (!IsLink(link) || question < 0 || link.Length > MaxBytes * 2) return null;
        string? data = link[(question + 1)..].Split('#')[0].Split('&')
            .Where(pair => pair.StartsWith("data=", StringComparison.OrdinalIgnoreCase)).Select(pair => pair[5..]).FirstOrDefault();
        if (data is null) return null;
        // "+" of Base64 is usually written as %2B; some programs leave it as it is, and then it may come as a space.
        string base64 = Uri.UnescapeDataString(data).Replace(' ', '+').Replace('-', '+').Replace('_', '/').TrimEnd('=');
        base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
        byte[] bytes = new byte[Base64.GetMaxDecodedFromUtf8Length(base64.Length)];
        try { return Convert.TryFromBase64String(base64, bytes, out int length) && length > 0 ? ReadPart(bytes.AsSpan(0, length)) : null; }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static OtpMigrationPart? ReadPart(ReadOnlySpan<byte> bytes)
    {
        var entries = new List<OtpImportEntry>();
        long count = 1, index = 0, batch = 0;
        while (!bytes.IsEmpty)
        {
            if (!ReadField(ref bytes, out int field, out long number, out var part)) return null;
            switch (field)
            {
                case 1: if (ReadAccount(part) is { } entry) entries.Add(entry); else return null; break;
                case 3: count = number; break;
                case 4: index = number; break;
                case 5: batch = number; break;
            }
        }
        if (count < 1) count = 1; // An export of one QR code may leave the numbers out.
        return entries.Count == 0 || count > MaxParts || index < 0 || index >= count ? null : new(unchecked((int)batch), (int)index, (int)count, entries);
    }

    private static OtpImportEntry? ReadAccount(ReadOnlySpan<byte> bytes)
    {
        string name = "", issuer = "", secret = "";
        long algorithm = 0, digits = 0, type = 0;
        while (!bytes.IsEmpty)
        {
            if (!ReadField(ref bytes, out int field, out long number, out var part)) return null;
            switch (field)
            {
                case 1: secret = OtpKey.ToBase32(part); break;
                case 2: name = Encoding.UTF8.GetString(part); break;
                case 3: issuer = Encoding.UTF8.GetString(part); break;
                case 4: algorithm = number; break;
                case 5: digits = number; break;
                case 6: type = number; break;
            }
        }
        // Algorithm: 1 SHA-1, 2 SHA-256, 3 SHA-512, 4 MD5. Digits: 1 is six, 2 is eight. Type: 1 HOTP, 2 TOTP. 0 is the usual one.
        // The period is not in the export: Google Authenticator counts 30 seconds only.
        bool supported = algorithm is >= 0 and <= 3 && digits is >= 0 and <= 2 && type is 0 or 2;
        return new(name, issuer, secret, supported, digits == 2 ? 8 : OtpCode.DefaultDigits, OtpCode.DefaultPeriod,
            algorithm switch { 2 => OtpAlgorithm.Sha256, 3 => OtpAlgorithm.Sha512, _ => OtpAlgorithm.Sha1 });
    }

    /// <summary>One field: a number or a piece of bytes. False when the data is cut or is not a protocol buffer.</summary>
    private static bool ReadField(ref ReadOnlySpan<byte> bytes, out int field, out long number, out ReadOnlySpan<byte> part)
    {
        field = 0; number = 0; part = default;
        if (!ReadNumber(ref bytes, out long tag) || tag is <= 0 or > uint.MaxValue || tag >> 3 == 0) return false;
        field = (int)(tag >> 3);
        long size;
        switch (tag & 7)
        {
            case 0: return ReadNumber(ref bytes, out number);
            case 1: size = 8; break;
            case 2: if (!ReadNumber(ref bytes, out size)) return false; break;
            case 5: size = 4; break;
            default: return false;
        }
        if (size < 0 || size > bytes.Length) return false;
        part = bytes[..(int)size];
        bytes = bytes[(int)size..];
        // Known fields with an unexpected type are read as empty: a number in place of a key gives no key.
        return true;
    }

    private static bool ReadNumber(ref ReadOnlySpan<byte> bytes, out long number)
    {
        ulong value = 0;
        for (int i = 0; i < Math.Min(10, bytes.Length); i++)
        {
            value |= (ulong)(bytes[i] & 0x7F) << (7 * i);
            if ((bytes[i] & 0x80) != 0) continue;
            bytes = bytes[(i + 1)..];
            number = unchecked((long)value);
            return true;
        }
        number = 0;
        return false;
    }
}

/// <summary>Which QR codes of an export were read. A code of another export starts the count again.</summary>
public sealed class OtpMigrationProgress
{
    private readonly SortedSet<int> read = [];
    private int batch;

    /// <summary>How many QR codes the export has; 0 before the first one.</summary>
    public int Count { get; private set; }
    public int Read => read.Count;
    public bool IsComplete => Count > 0 && read.Count == Count;
    /// <summary>The numbers of the QR codes not read yet, from 1.</summary>
    public IReadOnlyList<int> Missing => Enumerable.Range(0, Count).Where(index => !read.Contains(index)).Select(index => index + 1).ToArray();
    /// <summary>The next QR code on the phone is one of those not read yet.</summary>
    public bool NextHelps { get; private set; }

    /// <summary>False when this QR code has been read already.</summary>
    public bool Add(OtpMigrationPart part)
    {
        if (Count != part.Count || batch != part.Batch) { Clear(); (Count, batch) = (part.Count, part.Batch); }
        bool added = read.Add(part.Index);
        NextHelps = part.Index + 1 < Count && !read.Contains(part.Index + 1);
        return added;
    }

    public void Clear()
    {
        read.Clear();
        Count = batch = 0;
        NextHelps = false;
    }
}
