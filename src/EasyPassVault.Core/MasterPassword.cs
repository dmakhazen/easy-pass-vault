using System.Globalization;

namespace EasyPassVault.Core;

[Flags]
public enum CharacterSets { None = 0, Lower = 1, Upper = 2, Digits = 4, Symbols = 8, Cyrillic = 16 }

/// <summary>The one thing to tell about a password. How words and repetitions are counted is not explained to the user.</summary>
public enum PasswordHint { Random, AddMore, Short, OnlyDigits }

public enum MasterLevel { VeryWeak, Weak, Medium, Good, Excellent }

public enum GuessUnit { LessThanSecond, Seconds, Minutes, Hours, Days, Years }

/// <summary>A time as it is told: 5 minutes, 300 years. From a thousand years on the number is not rounded, the words for it differ in every language.</summary>
public readonly record struct GuessTime(GuessUnit Unit, double Count)
{
    public bool LongerThanUniverse => Unit == GuessUnit.Years && Count > MasterPassword.UniverseYears;
}

/// <param name="Length">What is seen as one character counts as one: an emoji, a letter with a mark.</param>
/// <param name="Counted">The same, but a word, a year, a row of keys and a repetition are one character each.</param>
/// <param name="Log10">How many variants a random password of so many characters has, as a power of ten.</param>
public sealed record MasterEstimate(int Length, int Counted, CharacterSets Sets, double Log10)
{
    /// <summary>For a farm of a hundred cards, on the average.</summary>
    public double Seconds => MasterPassword.Seconds(Log10, MasterPassword.Farm);
    public MasterLevel Level => Length < MasterPassword.AdvisedLength ? (MasterLevel)Math.Min((int)MasterPassword.LevelOf(Seconds), (int)MasterLevel.Medium) : MasterPassword.LevelOf(Seconds);
    /// <summary>Found in less than a hundred years. It is told and not forbidden.</summary>
    public bool IsBad => Level < MasterLevel.Medium;
    /// <summary>Nothing in it was counted as one character.</summary>
    public bool IsPlain => Counted == Length;
    public PasswordHint Hint => !IsPlain && Level < MasterLevel.Good ? PasswordHint.AddMore : Length < MasterPassword.AdvisedLength ? PasswordHint.Short
        : Level < MasterLevel.Good && Sets == CharacterSets.Digits ? PasswordHint.OnlyDigits : PasswordHint.Random;
    /// <summary>How many random characters are missing to the advised number.</summary>
    public int Missing => Math.Max(1, MasterPassword.AdvisedLength - Counted);
}

/// <summary>
/// How long the master password holds when somebody has the file of the vault (window-password-final.html, window-fixes-1.62.html). Nothing is kept,
/// written or sent: the password is only looked at. The speed is a measurement of Argon2id with the settings of the vault,
/// 64 MB and 3 passes, on one server card.
/// </summary>
public static class MasterPassword
{
    public const int AdvisedLength = 12, GeneratedLength = 14;
    /// <summary>Tries in a second.</summary>
    public const double Laptop = 17, Card = 1256, Farm = Card * 100, LargeFarm = Card * 10_000;
    public const double YearSeconds = 3.156e7, UniverseYears = 1.38e10;

    /// <summary>What is longer than that is not looked at: so much is more than enough, and the typing is never held up.</summary>
    private const int MostCharacters = 512, MostTries = 100;
    // Whatever the size of the letters, and with signs in the place of them. Other words are known by their vowels.
    private static readonly string[] Words = ["password", "qwerty", "admin", "letmein", "welcome", "iloveyou", "dragon", "monkey", "пароль", "йцукен", "masha", "маша", "лето", "зима", "весна", "осень", "love", "winter", "summer"];
    private static readonly string[] Rows = [.. new[] { "qwertyuiop", "asdfghjkl", "zxcvbnm", "йцукенгшщзхъ", "фывапролджэ", "ячсмитьбю", "1234567890", "abcdefghijklmnopqrstuvwxyz", "абвгдеёжзийклмнопрстуфхцчшщъыьэюя" }.SelectMany(row => new[] { row, new string([.. row.Reverse()]) })];
    private const string Vowels = "aeiouyаеёиоуыэюя";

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
        int counted = Count(password, out int length);
        return new(length, counted, sets, Log10Of(counted, PoolOf(sets)));
    }

    /// <summary>Letters of other alphabets are counted as symbols: rather too short a time than too long.</summary>
    private static CharacterSets SetOf(char letter) => letter switch
    {
        >= 'a' and <= 'z' => CharacterSets.Lower, >= 'A' and <= 'Z' => CharacterSets.Upper, >= '0' and <= '9' => CharacterSets.Digits,
        >= 'А' and <= 'я' or 'Ё' or 'ё' => CharacterSets.Cyrillic, _ => CharacterSets.Symbols
    };

    /// <summary>
    /// The characters of the password, where a word, a year, a row of keys or digits and a repetition are one character each: whoever guesses
    /// takes them from a list. From the left, each time the longest of what begins there.
    /// </summary>
    private static int Count(ReadOnlySpan<char> password, out int length)
    {
        // One place for what is seen as one character. The copies of the password are cleared, no text is made of it.
        Span<char> letters = stackalloc char[MostCharacters], low = stackalloc char[MostCharacters], plain = stackalloc char[MostCharacters];
        Span<int> from = stackalloc int[MostCharacters];
        try
        {
            length = 0;
            for (int at = 0, size; at < password.Length; at += size, length++)
            {
                size = StringInfo.GetNextTextElementLength(password[at..]);
                if (length >= MostCharacters) continue;
                from[length] = at;
                char letter = password[at];
                if (size > 1)
                {
                    // An emoji or a letter with a mark: a sign of its own, the same for equal ones.
                    int first = 0;
                    while (!password.Slice(from[first], StringInfo.GetNextTextElementLength(password[from[first]..])).SequenceEqual(password.Slice(at, size))) first++;
                    letter = (char)('\uE000' + first);
                }
                (letters[length], low[length]) = (letter, char.ToLowerInvariant(letter));
                plain[length] = LetterFor(low[length]);
            }
            int known = Math.Min(length, MostCharacters), counted = 0;
            for (int at = 0; at < known; counted++) at += Math.Max(1, Together(letters[..known], low[..known], plain[..known], at));
            return counted;
        }
        finally { letters.Clear(); low.Clear(); plain.Clear(); }
    }

    /// <summary>"P@ssw0rd": a sign in the place of a letter.</summary>
    private static char LetterFor(char sign) => sign switch { '@' or '4' => 'a', '0' => 'o', '1' => 'i', '3' => 'e', '$' or '5' => 's', '7' => 't', _ => sign };

    /// <summary>How many characters from this place on are guessed as one; 0 when it is a character like any other.</summary>
    private static int Together(ReadOnlySpan<char> letters, ReadOnlySpan<char> low, ReadOnlySpan<char> plain, int at)
    {
        ReadOnlySpan<char> here = low[at..];
        int most = Word(letters, low, at);
        foreach (string word in Words) if (word.Length > most && (here.StartsWith(word) || plain[at..].StartsWith(word))) most = word.Length;
        foreach (string row in Rows)
        {
            int start = row.IndexOf(here[0]);
            if (start >= 0) most = Longer(most, here.CommonPrefixLength(row.AsSpan(start)));
        }
        if (here.Length >= 4 && (here[0], here[1]) is ('1', '9') or ('2', '0') && char.IsAsciiDigit(here[2]) && char.IsAsciiDigit(here[3]) && (here.Length == 4 || !char.IsAsciiDigit(here[4]))) most = Math.Max(most, 4);
        int same = 1;
        while (at + same < letters.Length && letters[at + same] == letters[at]) same++;
        most = Longer(most, same);
        // A piece that was there before.
        for (int before = 0; before + 3 <= at; before++) most = Longer(most, low[before..at].CommonPrefixLength(here));
        return most;

        static int Longer(int most, int found) => found >= 3 && found > most ? found : most;
    }

    /// <summary>
    /// The length of what looks like a word: letters of one size, the first may be a capital, with vowels among them as in a word. Four letters
    /// only when they stand alone, five and more anywhere.
    /// </summary>
    private static int Word(ReadOnlySpan<char> letters, ReadOnlySpan<char> low, int at)
    {
        static bool IsUpper(char letter) => letter is >= 'A' and <= 'Z' or >= 'А' and <= 'Я' or 'Ё';
        static bool IsLower(char letter) => letter is >= 'a' and <= 'z' or >= 'а' and <= 'я' or 'ё';
        if (!IsUpper(letters[at]) && !IsLower(letters[at])) return 0;
        int end = at + 1;
        bool capitals = IsUpper(letters[at]) && end < letters.Length && IsUpper(letters[end]);
        while (end < letters.Length && (capitals ? IsUpper(letters[end]) : IsLower(letters[end]))) end++;
        int length = end - at;
        bool alone = (at == 0 || !IsUpper(letters[at - 1]) && !IsLower(letters[at - 1])) && (end == letters.Length || !IsUpper(letters[end]) && !IsLower(letters[end]));
        if (length < 4 || length == 4 && !alone) return 0;
        int vowels = 0, others = 0;
        foreach (char letter in low[at..end])
        {
            if (Vowels.Contains(letter)) { vowels++; others = 0; }
            else if (++others == 5) return 0;
        }
        return vowels >= length * .25 && vowels <= length * .7 ? length : 0;
    }

    /// <summary>
    /// A random password for a new vault, without the characters that are confused when it is written on paper. Now and then it has by
    /// chance what is counted as one character: then another one is made.
    /// </summary>
    public static string Generate()
    {
        for (int tries = 1; ; tries++)
        {
            string password = PasswordGenerator.Generate(new() { Length = GeneratedLength, ExcludeSimilar = true });
            if (tries == MostTries || Estimate(password).IsPlain) return password;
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
