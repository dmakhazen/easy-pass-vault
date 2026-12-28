using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EasyPassVault.Core;

/// <summary>What another program says about a code, before anything is checked.</summary>
/// <param name="Supported">False for codes by counter (HOTP) and for unknown settings.</param>
public sealed record OtpImportEntry(string Name, string Issuer, string Secret, bool Supported = true,
    int Digits = OtpCode.DefaultDigits, int Period = OtpCode.DefaultPeriod, OtpAlgorithm Algorithm = OtpAlgorithm.Sha1)
{
    /// <summary>The record would print the key: no log or message may get it by accident.</summary>
    public override string ToString() => nameof(OtpImportEntry);
}

public enum OtpImportState { New, Known, BadKey, Unsupported }

/// <summary>A code in the list of the import window. Only a new one can be added.</summary>
/// <param name="Title">Empty when the other program has no name for the code.</param>
/// <param name="Key">Null when the key is damaged.</param>
public sealed record OtpImportCode(string Title, string Login, OtpKey? Key, OtpImportState State, int Digits, int Period, OtpAlgorithm Algorithm) { public override string ToString() => nameof(OtpImportCode); }

/// <summary>What was found in a text, a file or the QR codes of a picture.</summary>
public sealed record OtpImportFindings(IReadOnlyList<OtpImportEntry> Entries, IReadOnlyList<OtpMigrationPart> Parts)
{
    public static readonly OtpImportFindings None = new([], []);
    public IEnumerable<OtpImportEntry> All => Entries.Concat(Parts.SelectMany(part => part.Entries));
    public bool IsEmpty => Entries.Count == 0 && Parts.Count == 0;
}

/// <summary>
/// Reads codes out of the texts of other programs. Damaged and foreign texts give nothing, never an exception.
/// Text and otp.json of extract_otp_secrets: https://github.com/scito/extract_otp_secrets (print_otp and write_json in
/// src/extract_otp_secrets.py). Links otpauth://: https://github.com/google/google-authenticator/wiki/Key-Uri-Format
/// </summary>
public static partial class OtpImportReader
{
    /// <summary>A file with thousands of codes is much smaller.</summary>
    public const int MaxFileBytes = 8 * 1024 * 1024;
    private const int MaxEntries = 10_000;

    [GeneratedRegex(@"^\s*(name|secret|issuer|type|counter)\s*:\s*(.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    public static OtpImportFindings ReadText(string text)
    {
        text = text.TrimStart('\uFEFF');
        if (text.TrimStart().StartsWith('[') && ReadJson(text) is { } listed) return listed;
        return ReadLines(text);
    }

    /// <summary>The texts of the QR codes of a picture or of a camera frame.</summary>
    public static OtpImportFindings ReadLinks(IEnumerable<string> texts)
    {
        var entries = new List<OtpImportEntry>();
        var parts = new List<OtpMigrationPart>();
        foreach (string text in texts) ReadLink(text, entries, parts);
        return new(entries, parts);
    }

    /// <summary>A list of objects with "name", "secret", "issuer", "type", "counter" and "url".</summary>
    private static OtpImportFindings? ReadJson(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, new() { AllowTrailingCommas = true });
            var entries = new List<OtpImportEntry>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || entries.Count >= MaxEntries) continue;
                string Field(string name) => item.TryGetProperty(name, out var value) ? value.ValueKind switch { JsonValueKind.String => value.GetString()!, JsonValueKind.Number => value.GetRawText(), _ => "" } : "";
                string secret = Field("secret"), name = Field("name"), url = Field("url");
                if (name.Length == 0 && secret.Length == 0) continue;
                entries.Add(WithSettingsOf(url, new(name, Field("issuer"), secret, IsByTime(Field("type")))));
            }
            return new(entries, []);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; } // Broken JSON or half of a character.
    }

    /// <summary>Lines "Name: …", "Secret: …" in any order, an empty line between the codes; links on lines of their own. Other lines are skipped.</summary>
    private static OtpImportFindings ReadLines(string text)
    {
        var entries = new List<OtpImportEntry>();
        var parts = new List<OtpMigrationPart>();
        Dictionary<string, string> block = [];
        foreach (string raw in text.Split('\n'))
        {
            if (entries.Count >= MaxEntries) break;
            string line = raw.Trim();
            if (line.Length == 0) { Finish(); continue; }
            if (OtpInput.IsLink(line))
            {
                // The verbose text of extract_otp_secrets repeats the code as a link after its lines.
                if (block.Count > 0 && ReadLinks([line]) is { Entries: [var same] } && same.Secret.Length > 0 && same.Secret == block.GetValueOrDefault("secret"))
                {
                    string type = block.GetValueOrDefault("type", "");
                    entries.Add(WithSettingsOf(line, Entry() with { Supported = same.Supported && IsByTime(type) }));
                    block = [];
                    continue;
                }
                Finish();
                ReadLink(line, entries, parts);
            }
            else if (Line().Match(line) is { Success: true } match)
            {
                string name = match.Groups[1].Value.ToLowerInvariant();
                if (block.ContainsKey(name)) Finish();
                block[name] = match.Groups[2].Value;
            }
        }
        Finish();
        return new(entries, parts);

        OtpImportEntry Entry() => new(block.GetValueOrDefault("name", ""), block.GetValueOrDefault("issuer", ""), block.GetValueOrDefault("secret", ""), IsByTime(block.GetValueOrDefault("type", "")));
        void Finish()
        {
            // "Name: …" alone is a line of some letter. A code has a key, or at least looks like the text of that program.
            if (block.ContainsKey("secret") || block.ContainsKey("name") && block.ContainsKey("type")) entries.Add(Entry());
            block = [];
        }
    }

    private static bool IsByTime(string type) => type.Length == 0 || type.Trim().Equals("totp", StringComparison.OrdinalIgnoreCase);

    /// <summary>The fields of otp.json have no digits, period and algorithm. A link next to them may have.</summary>
    private static OtpImportEntry WithSettingsOf(string link, OtpImportEntry entry)
    {
        if (!OtpInput.IsLink(link) || OtpMigration.IsLink(link)) return entry;
        return ReadLinks([link]) is { Entries: [var full] } ? entry with { Digits = full.Digits, Period = full.Period, Algorithm = full.Algorithm, Supported = entry.Supported && full.Supported } : entry;
    }

    private static void ReadLink(string text, List<OtpImportEntry> entries, List<OtpMigrationPart> parts)
    {
        if (OtpMigration.IsLink(text)) { if (OtpMigration.TryRead(text) is { } part) parts.Add(part); return; }
        string link = text.Trim();
        const string scheme = "otpauth://";
        if (!link.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return;
        string rest = link[scheme.Length..].Split('#')[0];
        int slash = rest.IndexOf('/'), question = rest.IndexOf('?');
        if (slash < 0 || question < slash) return;
        string type = rest[..slash], label = Uri.UnescapeDataString(rest[(slash + 1)..question]);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in rest[(question + 1)..].Split('&'))
            if (pair.Split('=', 2) is [var name, var value]) values.TryAdd(name, Uri.UnescapeDataString(value.Replace('+', ' ')).Trim());
        int Number(string name, int missing) => !values.TryGetValue(name, out string? value) ? missing
            : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
        int digits = Number("digits", OtpCode.DefaultDigits), period = Number("period", OtpCode.DefaultPeriod);
        var algorithm = OtpInput.AlgorithmOf(values.GetValueOrDefault("algorithm", "SHA1"));
        entries.Add(new(label, values.GetValueOrDefault("issuer", ""), values.GetValueOrDefault("secret", ""),
            type.Equals("totp", StringComparison.OrdinalIgnoreCase) && algorithm is not null && OtpCode.IsSupported(digits, period), digits, period, algorithm ?? default));
    }
}

/// <summary>The codes read so far from all sources, without the keys that are in the vault already.</summary>
public sealed partial class OtpImportList(IEnumerable<OtpKey> existing)
{
    private readonly List<OtpKey> existing = [.. existing];
    private readonly List<OtpImportCode> codes = [];
    public IReadOnlyList<OtpImportCode> Codes => codes;

    /// <summary>Adds what is new to the list. The same source read once more changes nothing.</summary>
    public void Add(IEnumerable<OtpImportEntry> entries)
    {
        var before = codes.ToArray();
        foreach (var entry in entries)
        {
            var code = Check(entry);
            bool shown = code.State switch
            {
                OtpImportState.New => false,
                OtpImportState.Known => before.Any(other => other.Key is not null && other.Key.Matches(code.Key!)),
                _ => codes.Any(other => other.State == code.State && other.Title == code.Title && other.Login == code.Login)
            };
            if (!shown) codes.Add(code);
        }
    }

    /// <summary>These are in the vault now: they leave the list, and the same keys read again are known.</summary>
    public void Added(IReadOnlyCollection<OtpImportCode> added)
    {
        existing.AddRange(added.Select(code => code.Key).OfType<OtpKey>());
        codes.RemoveAll(added.Contains);
    }

    private OtpImportCode Check(OtpImportEntry entry)
    {
        // The name is "site:login" or only "login"; the issuer names the site more reliably.
        string issuer = Clean(entry.Issuer), name = Clean(entry.Name);
        int colon = name.IndexOf(':');
        string title = issuer.Length > 0 ? issuer : colon > 0 ? name[..colon].Trim() : name;
        string login = colon > 0 ? name[(colon + 1)..].Trim() : issuer.Length > 0 ? name : "";
        var key = entry.Supported ? OtpKey.TryImport(entry.Secret) : null;
        var state = !entry.Supported ? OtpImportState.Unsupported : key is null ? OtpImportState.BadKey
            : existing.Any(key.Matches) || codes.Any(code => code.State == OtpImportState.New && code.Key!.Matches(key)) ? OtpImportState.Known : OtpImportState.New;
        return new(title, login, key, state, entry.Digits, entry.Period, entry.Algorithm);
    }

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Blank();
    /// <summary>One line without control characters: a name comes from outside and may hold anything.</summary>
    private static string Clean(string name) => Blank().Replace(name, " ").Trim();
}
