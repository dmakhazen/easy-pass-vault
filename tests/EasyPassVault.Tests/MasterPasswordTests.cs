using EasyPassVault.Core;

/// <summary>The estimate of a master password. All passwords are made up.</summary>
internal static class MasterPasswordTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception("Master password: " + message); }
    private static bool Near(double a, double b) => Math.Abs(a - b) <= Math.Abs(b) * 1e-9 + 1e-12;

    public static void Judged()
    {
        foreach (var (password, fault, level) in new[]
        {
            ("", PasswordFault.None, MasterLevel.VeryWeak),
            // Found quickly, however long.
            ("Qwerty123456", PasswordFault.CommonWord, MasterLevel.VeryWeak), ("МойПароль-вымысел", PasswordFault.CommonWord, MasterLevel.VeryWeak), ("P@ssw0rd2026", PasswordFault.CommonWord, MasterLevel.VeryWeak),
            ("aaaaaaaaaaaa", PasswordFault.FewCharacters, MasterLevel.VeryWeak), ("abcdabcdabcdabcd", PasswordFault.FewCharacters, MasterLevel.VeryWeak), ("😀😀😀😀😀", PasswordFault.FewCharacters, MasterLevel.VeryWeak),
            ("Vesna-Sochi2026", PasswordFault.WordAndDigits, MasterLevel.VeryWeak), ("Вымысел_77!", PasswordFault.WordAndDigits, MasterLevel.VeryWeak),
            ("582039174625", PasswordFault.OnlyDigits, MasterLevel.Weak), ("7", PasswordFault.OnlyDigits, MasterLevel.VeryWeak),
            // Short: never above medium; from twelve characters on nothing is said.
            ("Kp7w!x", PasswordFault.Short, MasterLevel.Weak), ("aaaa", PasswordFault.Short, MasterLevel.VeryWeak), ("kp7Rw2xQ9m!", PasswordFault.Short, MasterLevel.Medium), ("kp7Rw2xQ9m!T", PasswordFault.None, MasterLevel.Excellent),
            ("kqzvwxbhdfnr", PasswordFault.None, MasterLevel.Medium), ("kqzvwxbhdfnrjt", PasswordFault.None, MasterLevel.Good), ("Fiction70815xq", PasswordFault.None, MasterLevel.Excellent),
            // No rules any more: a year, three equal characters, a name.
            ("kq2031zvbnwx", PasswordFault.None, MasterLevel.Medium), ("kqaaazvbnwxh", PasswordFault.None, MasterLevel.Medium)
        })
            Check(MasterPassword.Estimate(password) is var now && now.Fault == fault && now.Level == level && now.IsBad == level < MasterLevel.Medium, $"“{password}”: {MasterPassword.Estimate(password).Fault}, {MasterPassword.Estimate(password).Level}");
        // Cyrillic letters are counted; what is seen as one character is one.
        Check(MasterPassword.Estimate("вымыслы, их много") is { Sets: CharacterSets.Cyrillic | CharacterSets.Symbols, Level: MasterLevel.Excellent } && MasterPassword.PoolOf(CharacterSets.Cyrillic) == 66, "Cyrillic letters");
        foreach (var (password, count) in new[] { ("😀b😀", 3), ("👨‍👩‍👧", 1), ("e\u0301", 1) }) Check(MasterPassword.CountCharacters(password) == count, $"“{password}” is {MasterPassword.CountCharacters(password)} characters");
        // Half of all variants, 1256 tries in a second on a card; the borders of the levels.
        const double year = MasterPassword.YearSeconds; Check(MasterPassword.Farm == 125_600 && Near(MasterPassword.Estimate("kqzvwxbh").Seconds, Math.Pow(26, 8) / 2 / 125_600), "the seconds");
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
        var made = Enumerable.Range(0, 3000).Select(_ => MasterPassword.Generate()).ToArray();
        Check(made.Distinct().Count() == made.Length && made.All(password => password.Length == 14 && !password.Any(PasswordGenerator.SimilarChars.Contains)), "the length or the characters of a generated password");
        Check(made.All(password => MasterPassword.Estimate(password) is { Fault: PasswordFault.None, Level: MasterLevel.Excellent } now && now.Sets == (CharacterSets.Lower | CharacterSets.Upper | CharacterSets.Digits | CharacterSets.Symbols)), "a generated password is not called excellent");
    }
}
