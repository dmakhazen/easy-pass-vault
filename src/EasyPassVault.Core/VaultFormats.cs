using System.Globalization;
using KeePassLib;

namespace EasyPassVault.Core;

/// <summary>What a vault can hold, in the words of the user. The names are in <see cref="VaultFormats.NameOf"/>.</summary>
public enum VaultFeature { Contents, Attachments, History, Versions, PastFiles, Codes, Expiry, Basket, FolderLooks }

/// <summary>One format of the vault. The file is an ordinary KDBX 4 in all of them and is encrypted in the same way.</summary>
/// <param name="Added">What it can hold and the format before it could not.</param>
public sealed record VaultFormat(int Number, params VaultFeature[] Added)
{
    public string Name => VaultFormats.NameOf(Number);
}

/// <summary>
/// The formats this program works with (window-vault-formats.html). This is the only place that describes them: the window that
/// offers a newer one, the table in "Version" and <see cref="VaultFeatures"/> are made from it. A new format is one more line here.
/// </summary>
/// <remarks>
/// The number is a word in the custom data of the database, inside the encrypted file: other programs and former versions of this
/// one keep such data as it is. Format v1 has no number: that is what a file of 0.27 and older or of another program looks like.
/// </remarks>
public static class VaultFormats
{
    internal const string Field = Prefix + "format";
    private const string Prefix = "easy-pass-vault:";

    public static readonly IReadOnlyList<VaultFormat> All =
    [
        new(1, VaultFeature.Contents, VaultFeature.Attachments),
        new(2, VaultFeature.History, VaultFeature.Versions, VaultFeature.PastFiles, VaultFeature.Codes, VaultFeature.Expiry, VaultFeature.Basket, VaultFeature.FolderLooks)
    ];

    public static VaultFormat First => All[0];
    public static VaultFormat Latest => All[^1];

    /// <summary>The same in every language.</summary>
    public static string NameOf(int number) => "easy-pass-vault v" + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>In Russian, as every text of the program that is translated.</summary>
    public static string NameOf(VaultFeature feature) => feature switch
    {
        VaultFeature.Contents => "Пароли, тексты и папки",
        VaultFeature.Attachments => "Вложения",
        VaultFeature.History => "История записей и текстов",
        VaultFeature.Versions => "Версии хранилища",
        VaultFeature.PastFiles => "Предыдущие копии хранилища",
        VaultFeature.Codes => "Коды Authenticator (OTP)",
        VaultFeature.Expiry => "Срок «Действует до»",
        VaultFeature.Basket => "Корзина",
        VaultFeature.FolderLooks => "Цвета и значки папок",
        _ => throw new ArgumentOutOfRangeException(nameof(feature))
    };

    public static bool Has(this VaultFormat format, VaultFeature feature) => All.Any(one => one.Number <= format.Number && one.Added.Contains(feature));

    // ----- Which format a file has -----

    /// <param name="Known">Null: the file must not be saved, its number is greater than this program knows or cannot be read.</param>
    /// <param name="Number">Of a newer format; null when it cannot be read.</param>
    internal sealed record Found(VaultFormat? Known, int? Number, bool Written);

    internal static Found Of(PwDatabase db)
    {
        if (db.CustomData.Get(Field) is not { } text) return new(HasNewerData(db) ? All[1] : First, null, false);
        // Better a file that cannot be saved than one of an unknown kind that is.
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1) return new(null, null, true);
        if (number > Latest.Number) return new(null, number, true);
        // The number tells the least: a vault whose number was put back by hand still has what it has.
        return new(number == 1 && HasNewerData(db) ? All[1] : All[number - 1], number, true);
    }

    // What 0.27 writes itself. Everything else of ours came with 1.x and is what makes a file without a number a v2.
    private static bool IsNewer(string field) => field.StartsWith(Prefix, StringComparison.Ordinal) &&
        field[Prefix.Length..] is not ("kind" or "saved-at") && !field.StartsWith(Prefix + "attachment-added:", StringComparison.Ordinal) && field != Field;

    /// <summary>Codes, dates, former versions and the recycle bin of KeePass are not ours and tell nothing.</summary>
    private static bool HasNewerData(PwDatabase db) => db.CustomData.Any(pair => IsNewer(pair.Key)) ||
        db.RootGroup.GetGroups(true).Prepend(db.RootGroup).Any(group => group.CustomData.Any(pair => IsNewer(pair.Key))) ||
        db.RootGroup.GetEntries(true).Any(entry => entry.History.Append(entry).Any(source => source.CustomData.Any(pair => IsNewer(pair.Key)) || source.Strings.Any(pair => IsNewer(pair.Key))));
}

/// <summary>What the program does with a vault, by its format: see <see cref="VaultFormats"/>.</summary>
/// <param name="FolderLooks">Colours and icons of folders. Off: they are not read, not written and not offered in the menu.</param>
/// <param name="Basket">Deleted entries and files stay in the vault for a while. Off: they are deleted for good, and the recycle bin of another program is an ordinary folder.</param>
/// <param name="History">Former versions of entries and files. Off: none are made or shown; those of another program stay as they are.</param>
/// <param name="Codes">One-time codes. Off: there is no section for them and no import.</param>
/// <param name="Versions">The number of the vault, its journal and the marks of its files. Off: a save replaces the open file and keeps nothing beside it.</param>
/// <param name="Expiry">The date until which an entry is valid. Off: it is not shown, and one set in another program stays.</param>
public sealed record VaultFeatures(bool FolderLooks = true, bool Basket = true, bool History = true, bool Codes = true, bool Versions = true, bool Expiry = true)
{
    public static readonly VaultFeatures All = Of(VaultFormats.Latest);
    /// <summary>For format v1.</summary>
    public static readonly VaultFeatures None = Of(VaultFormats.First);

    public static VaultFeatures Of(VaultFormat format) => new(format.Has(VaultFeature.FolderLooks), format.Has(VaultFeature.Basket), format.Has(VaultFeature.History),
        format.Has(VaultFeature.Codes), format.Has(VaultFeature.Versions), format.Has(VaultFeature.Expiry));
}
