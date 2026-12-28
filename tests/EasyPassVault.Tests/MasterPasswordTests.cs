using EasyPassVault.Core;

/// <summary>The estimate of a master password. All passwords are made up.</summary>
internal static class MasterPasswordTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception("Master password: " + message); }
    private static bool Near(double a, double b) => Math.Abs(a - b) <= Math.Abs(b) * 1e-9 + 1e-12;

    public static void Judged()
    {
        foreach (var (password, counted, hint, level) in new[]
        {
            ("", 0, PasswordHint.Short, MasterLevel.VeryWeak),
            // A word, with signs in the place of letters too, a year, a row of keys and a repetition are one character each.
            ("Qwerty123456", 2, PasswordHint.AddMore, MasterLevel.VeryWeak), ("P@ssw0rd2026", 2, PasswordHint.AddMore, MasterLevel.VeryWeak), ("Vesna-Sochi2026", 4, PasswordHint.AddMore, MasterLevel.VeryWeak), ("МойПароль-вымысел", 6, PasswordHint.AddMore, MasterLevel.Weak),
            ("aaaaaaaaaaaa", 1, PasswordHint.AddMore, MasterLevel.VeryWeak), ("abcdabcdabcdabcd", 1, PasswordHint.AddMore, MasterLevel.VeryWeak), ("Kp7wKp7w", 5, PasswordHint.AddMore, MasterLevel.VeryWeak), ("lkjhGFDS", 1, PasswordHint.AddMore, MasterLevel.VeryWeak), ("😀😀😀😀😀", 1, PasswordHint.AddMore, MasterLevel.VeryWeak),
            ("kq2031zvbnwx", 7, PasswordHint.AddMore, MasterLevel.Weak), ("вымыслы, их много", 7, PasswordHint.AddMore, MasterLevel.Weak), ("w1nter+Kp7Rx2", 8, PasswordHint.AddMore, MasterLevel.Medium),
            // Five digits are no year, consonants no word, four letters are one only when they stand alone.
            ("19905", 5, PasswordHint.Short, MasterLevel.VeryWeak), ("Kote7", 2, PasswordHint.AddMore, MasterLevel.VeryWeak), ("STRENGTHS", 7, PasswordHint.AddMore, MasterLevel.VeryWeak),
            // Enough of the rest makes it a good one.
            ("Masha1990!kp7Rw2xQ9m", 13, PasswordHint.Random, MasterLevel.Excellent), ("Masha-kp7Rw2xQ", 10, PasswordHint.Random, MasterLevel.Good),
            // Short: never above medium; from twelve characters on nothing is said.
            ("582039174625", 12, PasswordHint.OnlyDigits, MasterLevel.Weak), ("7", 1, PasswordHint.Short, MasterLevel.VeryWeak), ("Kp7w!x", 6, PasswordHint.Short, MasterLevel.Weak), ("kp7Rw2xQ9m!", 11, PasswordHint.Short, MasterLevel.Medium), ("kp7Rw2xQ9m!T", 12, PasswordHint.Random, MasterLevel.Excellent),
            ("kqztwxbhdfnr", 12, PasswordHint.Random, MasterLevel.Medium), ("kqztwxbhdfnrjt", 14, PasswordHint.Random, MasterLevel.Good), ("!@#$%^&*()_+", 12, PasswordHint.Random, MasterLevel.Medium), ("kp7Rw2xQ9m!Tz4", 14, PasswordHint.Random, MasterLevel.Excellent)
        })
            Check(MasterPassword.Estimate(password) is var now && now.Counted == counted && now.Hint == hint && now.Level == level && now.IsBad == level < MasterLevel.Medium, $"“{password}”: {MasterPassword.Estimate(password)}");
        // Cyrillic letters are counted; what is seen as one character is one. A very long one takes no time.
        Check(MasterPassword.Estimate("вымыслы, их много").Sets == (CharacterSets.Cyrillic | CharacterSets.Symbols) && MasterPassword.PoolOf(CharacterSets.Cyrillic) == 66, "Cyrillic letters");
        var watch = System.Diagnostics.Stopwatch.StartNew(); Check(MasterPassword.Estimate(string.Concat(Enumerable.Repeat("kp7Rw2xQ9m!Tz4", 10_000))) is { Length: 140_000, Level: MasterLevel.Excellent } && watch.Elapsed.TotalSeconds < 1, "a very long password: " + watch.Elapsed);
        foreach (var (password, count) in new[] { ("😀b😀", 3), ("👨‍👩‍👧", 1), ("e\u0301", 1) }) Check(MasterPassword.CountCharacters(password) == count, $"“{password}” is {MasterPassword.CountCharacters(password)} characters");
        // Half of all variants, 1256 tries in a second on a card; the borders of the levels.
        const double year = MasterPassword.YearSeconds; Check(MasterPassword.Farm == 125_600 && Near(MasterPassword.Estimate("kqztwxbh").Seconds, Math.Pow(26, 8) / 2 / 125_600), "the seconds");
        foreach (var (years, below, from) in new[] { (1.0 / 365, MasterLevel.VeryWeak, MasterLevel.Weak), (100, MasterLevel.Weak, MasterLevel.Medium), (1e6, MasterLevel.Medium, MasterLevel.Good), (1e9, MasterLevel.Good, MasterLevel.Excellent) })
            Check(MasterPassword.LevelOf(years * year * 0.999999) == below && MasterPassword.LevelOf(years * year * 1.000001) == from, "the border at " + years + " years");
    }

    public static void TimesAndGenerator()
    {
        const double year = MasterPassword.YearSeconds;
        foreach (var (seconds, unit, count) in new (double, GuessUnit, double)[]
        {
            (0, GuessUnit.LessThanSecond, 0), (0.99, GuessUnit.LessThanSecond, 0), (1, GuessUnit.Seconds, 1), (59.4, GuessUnit.Seconds, 59), (59.7, GuessUnit.Minutes, 1), (3599, GuessUnit.Hours, 1), (86399, GuessUnit.Days, 1),
            (364.4 * 86400, GuessUnit.Days, 364), (364.8 * 86400, GuessUnit.Years, 1), (year, GuessUnit.Years, 1), (999.4 * year, GuessUnit.Years, 999), (1500 * year, GuessUnit.Years, 1500)
        })
            Check(MasterPassword.TimeOf(seconds) is var time && time.Unit == unit && Near(time.Count, count), $"{seconds} seconds: {MasterPassword.TimeOf(seconds)}");
        Check(!MasterPassword.TimeOf(1.37e10 * year).LongerThanUniverse && MasterPassword.TimeOf(1.39e10 * year).LongerThanUniverse, "the age of the Universe");
        var made = Enumerable.Range(0, 1000).Select(_ => MasterPassword.Generate()).ToArray();
        Check(made.Distinct().Count() == made.Length && made.All(password => password.Length == 14 && !password.Any(PasswordGenerator.SimilarChars.Contains)), "the length or the characters of a generated password");
        Check(made.All(password => MasterPassword.Estimate(password) is { IsPlain: true, Level: MasterLevel.Excellent } now && now.Sets == (CharacterSets.Lower | CharacterSets.Upper | CharacterSets.Digits | CharacterSets.Symbols)), "a generated password is not called excellent");
    }
}
