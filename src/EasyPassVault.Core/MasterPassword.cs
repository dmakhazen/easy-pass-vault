using System.Globalization;
using System.Text.RegularExpressions;

namespace EasyPassVault.Core;

[Flags]
public enum CharacterSets { None = 0, Lower = 1, Upper = 2, Digits = 4, Symbols = 8, Cyrillic = 16 }

/// <summary>The one thing to tell about a password. The first three are tried before all others, whatever the length.</summary>
public enum PasswordFault { None, CommonWord, FewCharacters, WordAndDigits, OnlyDigits, Short }

public enum MasterLevel { VeryWeak, Weak, Medium, Good, Excellent }

public enum GuessUnit { LessThanSecond, Seconds, Minutes, Hours, Days, Years }

/// <summary>A time as it is told: 5 minutes, 300 years. From a thousand years on the number is not rounded, the words for it differ in every language.</summary>
public readonly record struct GuessTime(GuessUnit Unit, double Count)
{
    public bool LongerThanUniverse => Unit == GuessUnit.Years && Count > MasterPassword.UniverseYears;
}

/// <param name="Length">What is seen as one character counts as one: an emoji, a letter with a mark.</param>
/// <param name="Log10">How many variants a random password of this kind has, as a power of ten.</param>
public sealed record MasterEstimate(int Length, CharacterSets Sets, double Log10, PasswordFault Fault)
{
    /// <summary>For a farm of a hundred cards, on the average. Says nothing about one that is found quickly.</summary>
    public double Seconds => MasterPassword.Seconds(Log10, MasterPassword.Farm);
    /// <summary>Not random: dictionaries and common schemes find it long before all variants are tried.</summary>
    public bool IsQuick => Fault is PasswordFault.CommonWord or PasswordFault.FewCharacters or PasswordFault.WordAndDigits;
    public MasterLevel Level => IsQuick ? MasterLevel.VeryWeak : Length < MasterPassword.AdvisedLength ? (MasterLevel)Math.Min((int)MasterPassword.LevelOf(Seconds), (int)MasterLevel.Medium) : MasterPassword.LevelOf(Seconds);
    /// <summary>Found in less than a hundred years. It is told and not forbidden.</summary>
    public bool IsBad => Level < MasterLevel.Medium;
}

/// <summary>
/// How long the master password holds when somebody has the file of the vault (password-strength-mockup.html, window-password-final.html). Nothing is kept,
/// written or sent: the password is only looked at. The speed is a measurement of Argon2id with the settings of the vault,
/// 64 MB and 3 passes, on one server card.
/// </summary>
public static partial class MasterPassword
{
    public const int AdvisedLength = 12, GeneratedLength = 14;
    /// <summary>Tries in a second.</summary>
    public const double Laptop = 17, Card = 1256, Farm = Card * 100, LargeFarm = Card * 10_000;
    public const double YearSeconds = 3.156e7, UniverseYears = 1.38e10;

    // Part of a word is enough, whatever the size of the letters.
    private static readonly string[] Common = ["password", "passw0rd", "qwerty", "123456", "admin", "letmein", "welcome", "iloveyou", "пароль", "йцукен", "dragon", "monkey"];

    public static int PoolOf(CharacterSets sets) => (sets.HasFlag(CharacterSets.Lower) ? 26 : 0) + (sets.HasFlag(CharacterSets.Upper) ? 26 : 0) + (sets.HasFlag(CharacterSets.Digits) ? 10 : 0) +
        (sets.HasFlag(CharacterSets.Symbols) ? 33 : 0) + (sets.HasFlag(CharacterSets.Cyrillic) ? 66 : 0);

    /// <summary>The variants of a random password, as a power of ten.</summary>
    public static double Log10Of(int length, int pool) => length * Math.Log10(Math.Max(pool, 1));

    /// <summary>On the average half of all variants is tried.</summary>
    public static double Seconds(double log10, double perSecond) => Math.Pow(10, log10) / 2 / perSecond;

    public static MasterLevel LevelOf(double seconds) => (seconds / YearSeconds) switch
    {
        < 1.0 / 365 => MasterLevel.VeryWeak, < 100 => MasterLevel.Weak, < 1e6 => MasterLevel.Medium, < 1e9 => MasterLevel.Good, _ => MasterLevel.Excellent
    };

    public static int CountCharacters(ReadOnlySpan<char> password)
    {
        int count = 0;
        for (; password.Length > 0; count++) password = password[StringInfo.GetNextTextElementLength(password)..];
        return count;
    }

    public static MasterEstimate Estimate(ReadOnlySpan<char> password)
    {
        var sets = CharacterSets.None;
        foreach (char letter in password) sets |= SetOf(letter);
        int length = CountCharacters(password);
        var fault = length == 0 ? PasswordFault.None : HasCommonWord(password) ? PasswordFault.CommonWord : length > 4 && HasFewCharacters(password) ? PasswordFault.FewCharacters
            : WordAndDigits().IsMatch(password) ? PasswordFault.WordAndDigits : OnlyDigits().IsMatch(password) ? PasswordFault.OnlyDigits : length < AdvisedLength ? PasswordFault.Short : PasswordFault.None;
        return new(length, sets, Log10Of(length, PoolOf(sets)), fault);
    }

    /// <summary>Letters of other alphabets are counted as symbols: rather too short a time than too long.</summary>
    private static CharacterSets SetOf(char letter) => letter switch
    {
        >= 'a' and <= 'z' => CharacterSets.Lower, >= 'A' and <= 'Z' => CharacterSets.Upper, >= '0' and <= '9' => CharacterSets.Digits,
        >= 'А' and <= 'я' or 'Ё' or 'ё' => CharacterSets.Cyrillic, _ => CharacterSets.Symbols
    };

    private static bool HasCommonWord(ReadOnlySpan<char> password)
    {
        foreach (string word in Common) if (password.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        // "P@ssw0rd": the same word with other signs in the place of letters.
        foreach (string word in Common)
            for (int from = 0; from + word.Length <= password.Length; from++)
            {
                int same = 0;
                while (same < word.Length && (char.ToLowerInvariant(password[from + same]) == word[same] || Letter(password[from + same]) == word[same])) same++;
                if (same == word.Length) return true;
            }
        return false;

        static char Letter(char sign) => sign switch { '@' or '4' => 'a', '0' => 'o', '1' or '!' => 'i', '3' => 'e', '$' or '5' => 's', _ => sign };
    }

    /// <summary>Fewer than five different ones.</summary>
    private static bool HasFewCharacters(ReadOnlySpan<char> password)
    {
        Span<(int From, int Length)> seen = stackalloc (int, int)[4];
        int known = 0;
        for (int at = 0, length; at < password.Length; at += length)
        {
            length = StringInfo.GetNextTextElementLength(password[at..]);
            bool isNew = true;
            foreach (var (from, size) in seen[..known]) isNew &= !password.Slice(from, size).SequenceEqual(password.Slice(at, length));
            if (!isNew) continue;
            if (known == seen.Length) return false;
            seen[known++] = (at, length);
        }
        return true;
    }

    [GeneratedRegex(@"\A[0-9]+\z")] private static partial Regex OnlyDigits();
    /// <summary>"Fiction-example2026!": words and up to four digits.</summary>
    [GeneratedRegex(@"\A[A-Za-zА-Яа-яЁё]+([-_ .][A-Za-zА-Яа-яЁё]+)*[-_ .]?[0-9]{1,4}[!?.]?\z")] private static partial Regex WordAndDigits();

    /// <summary>
    /// A random password for a new vault, without the characters that are confused when it is written on paper. Once in
    /// a very long time it has by chance what looks invented: it is made anew.
    /// </summary>
    public static string Generate()
    {
        while (true)
        {
            string password = PasswordGenerator.Generate(new() { Length = GeneratedLength, ExcludeSimilar = true });
            if (Estimate(password).Fault == PasswordFault.None) return password;
        }
    }

    /// <summary>Rounded to whole units; 59.7 seconds are a minute, not sixty seconds.</summary>
    public static GuessTime TimeOf(double seconds)
    {
        if (seconds < 1) return new(GuessUnit.LessThanSecond, 0);
        if (Math.Round(seconds) < 60) return new(GuessUnit.Seconds, Math.Round(seconds));
        if (Math.Round(seconds / 60) < 60) return new(GuessUnit.Minutes, Math.Round(seconds / 60));
        if (Math.Round(seconds / 3600) < 24) return new(GuessUnit.Hours, Math.Round(seconds / 3600));
        if (Math.Round(seconds / 86400) < 365) return new(GuessUnit.Days, Math.Round(seconds / 86400));
        double years = seconds / YearSeconds;
        return new(GuessUnit.Years, years < 999.5 ? Math.Max(1, Math.Round(years)) : years);
    }
}
