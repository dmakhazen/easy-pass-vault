using System.Globalization;
using KeePassLib;
using KeePassLib.Security;

namespace EasyPassVault.Core;

/// <summary>
/// How one-time codes are kept in the KDBX file. A code is an entry in the root group with the title, the login and the
/// standard KeePass 2 fields TimeOtp-* (https://keepass.info/help/base/placeholders.html), so other programs show the same code.
/// </summary>
internal static class VaultCodes
{
    // Marks an entry made by the "Authenticator (OTP)" section. A field of its own rather than a value of "easy-pass-vault:kind":
    // versions before 1.41 show codes as entries without a password and overwrite that field when such an entry is edited.
    private const string MarkField = "easy-pass-vault:otp-code";
    private const string SecretField = "TimeOtp-Secret-Base32", LengthField = "TimeOtp-Length",
        PeriodField = "TimeOtp-Period", AlgorithmField = "TimeOtp-Algorithm";
    private static readonly string[] AlgorithmNames = ["HMAC-SHA-1", "HMAC-SHA-256", "HMAC-SHA-512"]; // In the order of OtpAlgorithm.

    public static bool IsCode(PwEntry entry) => entry.Strings.Exists(MarkField);

    /// <summary>
    /// False only for a pure code. A code that got a password, a site, a note or a file in another program is shown both in
    /// the section and among the entries: nothing of it may become invisible.
    /// </summary>
    public static bool IsItem(PwEntry entry) => !IsCode(entry) || entry.Binaries.UCount > 0 ||
        new[] { PwDefs.PasswordField, PwDefs.UrlField, PwDefs.NotesField }.Any(field => !entry.Strings.GetSafe(field).IsEmpty);

    public static OtpCode Read(PwEntry entry)
    {
        int Number(string field, int missing)
        {
            string text = entry.Strings.ReadSafe(field).Trim();
            return text.Length == 0 ? missing : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : 0;
        }
        int digits = Number(LengthField, OtpCode.DefaultDigits), period = Number(PeriodField, OtpCode.DefaultPeriod);
        string name = entry.Strings.ReadSafe(AlgorithmField).Trim();
        int algorithm = name.Length == 0 ? 0 : Array.IndexOf(AlgorithmNames, name.ToUpperInvariant());
        // Settings that are not understood would give a wrong code: better none at all.
        bool readable = algorithm >= 0 && OtpCode.IsSupported(digits, period);
        return new(entry.Uuid.ToHexString(), entry.Strings.ReadSafe(PwDefs.TitleField), entry.Strings.ReadSafe(PwDefs.UserNameField),
            readable ? OtpKey.FromStored(entry.Strings.GetSafe(SecretField)) : null,
            readable ? digits : OtpCode.DefaultDigits, readable ? period : OtpCode.DefaultPeriod, readable ? (OtpAlgorithm)algorithm : default);
    }

    public static void Apply(PwDatabase db, OtpChange change)
    {
        var entry = db.RootGroup.GetEntries(true).FirstOrDefault(e => e.Uuid.ToHexString() == change.Id);
        if (change.Code is { } code) Write(db, entry, code);
        else if (entry is not null) Delete(db, entry);
    }

    private static void Write(PwDatabase db, PwEntry? entry, OtpCode code)
    {
        if (string.IsNullOrWhiteSpace(code.Title)) throw new VaultException("Напишите название сайта");
        if (entry is null)
        {
            // The key and its settings are written once. Renaming leaves them alone, even if they cannot be read here.
            if (code.Key is null) throw new VaultException("Вставьте ключ с сайта");
            entry = new PwEntry(false, true) { Uuid = new PwUuid(Convert.FromHexString(code.Id)) };
            db.RootGroup.AddEntry(entry, true);
            entry.Strings.Set(MarkField, new ProtectedString(false, "1"));
            entry.Strings.Set(SecretField, code.Key.Base32.WithProtection(true));
            entry.Strings.Set(LengthField, new ProtectedString(false, code.Digits.ToString(CultureInfo.InvariantCulture)));
            entry.Strings.Set(PeriodField, new ProtectedString(false, code.Period.ToString(CultureInfo.InvariantCulture)));
            entry.Strings.Set(AlgorithmField, new ProtectedString(false, AlgorithmNames[(int)code.Algorithm]));
        }
        entry.Strings.Set(PwDefs.TitleField, new ProtectedString(true, code.Title));
        entry.Strings.Set(PwDefs.UserNameField, new ProtectedString(true, code.Login));
        entry.Touch(true);
    }

    private static void Delete(PwDatabase db, PwEntry entry)
    {
        if (!IsItem(entry))
        {
            entry.ParentGroup.Entries.Remove(entry);
            db.DeletedObjects.Add(new PwDeletedObject(entry.Uuid, DateTime.UtcNow));
            return;
        }
        // The entry has data of its own: only the code goes away.
        RemoveCode(entry);
        entry.Touch(true);
    }

    internal static void RemoveCode(PwEntry entry)
    {
        foreach (string field in new[] { MarkField, SecretField, LengthField, PeriodField, AlgorithmField }) entry.Strings.Remove(field);
    }

    /// <summary>The opposite case: an entry that is also a code is deleted from the list of entries. The code stays.</summary>
    public static void DeleteItemPart(PwEntry entry)
    {
        foreach (string field in new[] { PwDefs.PasswordField, PwDefs.UrlField, PwDefs.NotesField }) entry.Strings.Remove(field);
        entry.Binaries.Clear();
        entry.History.Clear(); // The former versions belong to the deleted part.
        entry.Touch(true);
    }
}
