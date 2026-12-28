using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using KeePassLib.Security;
using KeePassLib.Utility;

namespace EasyPassVault.Core;

public enum OtpAlgorithm { Sha1, Sha256, Sha512 }

/// <summary>
/// The shared key of a one-time code, kept in KeePassLib's protected string. Opaque to the UI: the text is read
/// only for "Show key". Equality is by reference, as for attachments: a renamed code shares the key of the original.
/// </summary>
public sealed class OtpKey
{
    /// <summary>Base32 without padding: the form other KeePass programs read and write.</summary>
    internal ProtectedString Base32 { get; }
    private OtpKey(ProtectedString base32) => Base32 = base32;

    /// <summary>Checks a key as the site shows it. Spaces, hyphens, letter case and the "=" at the end do not matter.</summary>
    public static OtpKey Parse(string typed)
    {
        string key = string.Concat(typed.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '\u2010' or '\u2011' or '\u2013')))
            .ToUpperInvariant().TrimEnd('=');
        if (key.Length == 0) throw new VaultException("Вставьте ключ с сайта");
        if (key.Any(c => c is not (>= 'A' and <= 'Z' or >= '2' and <= '7')))
            throw new VaultException("В ключе лишние знаки. Бывают только латинские буквы и цифры от 2 до 7");
        if (key.Length < 16) throw new VaultException("Ключ слишком короткий. Скопируйте его целиком");
        // These lengths cannot come out of whole bytes (RFC 4648), so a part of the key is missing.
        if (key.Length % 8 is 1 or 3 or 6) throw new VaultException("Ключ скопирован не целиком. Скопируйте его ещё раз");
        return new(new ProtectedString(true, key));
    }

    /// <summary>A key already stored in a vault: only what cannot be decoded at all is refused.</summary>
    internal static OtpKey? FromStored(ProtectedString stored)
    {
        string key = stored.ReadString().Trim().TrimEnd('=');
        return key.Length > 1 && key.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '2' and <= '7')
            ? new(new ProtectedString(true, key)) : null;
    }

    /// <summary>
    /// A key from another program, or null. It already gives codes there, so it may be shorter than the ones that are typed in.
    /// </summary>
    internal static OtpKey? TryImport(string text)
    {
        string key = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '-')).ToUpperInvariant().TrimEnd('=');
        return key.Length >= 8 && key.Length % 8 is not (1 or 3 or 6) && key.All(c => c is >= 'A' and <= 'Z' or >= '2' and <= '7')
            ? new(new ProtectedString(true, key)) : null;
    }

    /// <summary>Whether both keys give the same codes. The way they are written does not matter.</summary>
    public bool Matches(OtpKey other)
    {
        byte[] mine = ReadBytes(), its = other.ReadBytes();
        try { return CryptographicOperations.FixedTimeEquals(mine, its); }
        finally { CryptographicOperations.ZeroMemory(mine); CryptographicOperations.ZeroMemory(its); }
    }

    /// <summary>Base32 (RFC 4648) without padding.</summary>
    internal static string ToBase32(ReadOnlySpan<byte> bytes)
    {
        var text = new System.Text.StringBuilder((bytes.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (byte value in bytes)
        {
            buffer = (buffer << 8 | value) & 0xFFFF;
            for (bits += 8; bits >= 5; bits -= 5) text.Append(Letter(buffer >> (bits - 5)));
        }
        if (bits > 0) text.Append(Letter(buffer << (5 - bits)));
        return text.ToString();
        static char Letter(int value) => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"[value & 31];
    }

    /// <summary>The key in groups of four characters, for reading and typing it into another program.</summary>
    public string ReadText() => string.Join(' ', Base32.ReadString().Chunk(4).Select(part => new string(part)));

    /// <summary>The caller must clear the bytes.</summary>
    internal byte[] ReadBytes()
    {
        string key = Base32.ReadString();
        return MemUtil.ParseBase32(key.PadRight((key.Length + 7) / 8 * 8, '='));
    }
}

/// <summary>
/// One code of the "Authenticator (OTP)" section. In the KDBX file it is an entry of its own with the standard
/// KeePass 2 fields TimeOtp-*; it never appears among entries and files.
/// </summary>
/// <param name="Key">Null when the stored key or its settings cannot be read. Such a code can only be renamed or deleted.</param>
public sealed record OtpCode(string Id, string Title, string Login, OtpKey? Key,
    int Digits = OtpCode.DefaultDigits, int Period = OtpCode.DefaultPeriod, OtpAlgorithm Algorithm = OtpAlgorithm.Sha1)
{
    public const int DefaultDigits = 6, DefaultPeriod = 30;

    public override string ToString() => nameof(OtpCode);

    internal static bool IsSupported(int digits, int period) => digits is >= 6 and <= 8 && period is >= 5 and <= 3600;

    /// <summary>The number of the period the moment belongs to: the counter of RFC 6238.</summary>
    public long StepAt(DateTimeOffset moment) => moment.ToUnixTimeSeconds() / Period;

    /// <summary>The code of a period, digits only.</summary>
    public string Generate(long step)
    {
        if (Key is null) throw new VaultException("Ключ этого кода не удалось прочитать");
        byte[] key = Key.ReadBytes();
        try { return OtpGenerator.Generate(key, step, Digits, Algorithm); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>Two halves for reading: "123 456", "1234 5678".</summary>
    public static string Group(string code) => code[..(code.Length / 2)] + " " + code[(code.Length / 2)..];
}

/// <summary>HOTP (RFC 4226): the HMAC is the one of .NET, the rest is the truncation described there.
/// TOTP (RFC 6238) is the same with the number of the period as the counter.</summary>
public static class OtpGenerator
{
    public static string Generate(ReadOnlySpan<byte> key, long counter, int digits, OtpAlgorithm algorithm)
    {
        Span<byte> message = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(message, counter);
        byte[] hash = algorithm switch
        {
            OtpAlgorithm.Sha256 => HMACSHA256.HashData(key, message),
            OtpAlgorithm.Sha512 => HMACSHA512.HashData(key, message),
            _ => HMACSHA1.HashData(key, message)
        };
        int number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xF)) & 0x7FFFFFFF;
        int power = 1;
        for (int i = 0; i < digits; i++) power *= 10;
        return (number % power).ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }
}

/// <summary>What was typed or pasted into the "Key" field: a plain key, or a link otpauth://totp/… with everything in it.</summary>
public sealed record OtpInput(string Title, string Login, OtpKey Key, int Digits, int Period, OtpAlgorithm Algorithm)
{
    private const string Scheme = "otpauth://";

    public override string ToString() => nameof(OtpInput);

    public static bool IsLink(string text) => text.TrimStart().StartsWith("otpauth", StringComparison.OrdinalIgnoreCase) && text.Contains(':');

    /// <summary>Throws <see cref="VaultException"/> with a text for the user. The text never contains the key.</summary>
    public static OtpInput Parse(string text)
    {
        if (!IsLink(text)) return new("", "", OtpKey.Parse(text), OtpCode.DefaultDigits, OtpCode.DefaultPeriod, OtpAlgorithm.Sha1);

        string link = text.Trim();
        if (link.StartsWith(Scheme + "hotp/", StringComparison.OrdinalIgnoreCase))
            throw new VaultException("Это ссылка для кодов по счётчику (HOTP). Поддерживаются только коды по времени (TOTP)");
        if (link.StartsWith("otpauth-migration:", StringComparison.OrdinalIgnoreCase))
            throw new VaultException("Это код переноса из Google Authenticator. Чтобы его прочитать, нажмите «Импорт…»");
        if (!link.StartsWith(Scheme + "totp/", StringComparison.OrdinalIgnoreCase))
            throw new VaultException("Ссылка не распознана. Нужна ссылка, которая начинается с otpauth://totp/");

        string rest = link[(Scheme.Length + "totp/".Length)..].Split('#')[0];
        int question = rest.IndexOf('?');
        string label = Uri.UnescapeDataString(question < 0 ? rest : rest[..question]);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in question < 0 ? [] : rest[(question + 1)..].Split('&'))
        {
            string[] parts = pair.Split('=', 2);
            // "+" is a space in the parameters, unlike the label, where it is a part of an address like name+tag@example.com.
            if (parts.Length == 2) values.TryAdd(parts[0], Uri.UnescapeDataString(parts[1].Replace('+', ' ')).Trim());
        }

        // The label is "site:login" or only "login"; the parameter "issuer" names the site more reliably.
        int colon = label.IndexOf(':');
        string title = values.GetValueOrDefault("issuer", "");
        if (title.Length == 0 && colon >= 0) title = label[..colon].Trim();
        string login = label[(colon + 1)..].Trim();

        if (!values.TryGetValue("secret", out string? secret) || secret.Length == 0) throw new VaultException("В ссылке нет ключа");
        int Number(string name, int missing) => !values.TryGetValue(name, out string? value) ? missing
            : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
        int digits = Number("digits", OtpCode.DefaultDigits), period = Number("period", OtpCode.DefaultPeriod);
        if (AlgorithmOf(values.GetValueOrDefault("algorithm", "SHA1")) is not { } known || !OtpCode.IsSupported(digits, period))
            throw new VaultException("Такой код не поддерживается. Подходят коды из 6–8 цифр с периодом от 5 до 3600 секунд и алгоритмом SHA-1, SHA-256 или SHA-512");
        return new(title, login, OtpKey.Parse(secret), digits, period, known);
    }

    internal static OtpAlgorithm? AlgorithmOf(string name) => name.Replace("-", "").ToUpperInvariant() switch
    {
        "SHA1" or "HMACSHA1" => OtpAlgorithm.Sha1,
        "SHA256" or "HMACSHA256" => OtpAlgorithm.Sha256,
        "SHA512" or "HMACSHA512" => OtpAlgorithm.Sha512,
        _ => null
    };
}

/// <summary>One unsaved edit of the section. <paramref name="Code"/> is null when the code is deleted.</summary>
public sealed record OtpChange(string Id, OtpCode? Code);
