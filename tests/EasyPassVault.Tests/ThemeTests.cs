using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using EasyPassVault.Core;

/// <summary>The table of colours and the source code: a new colour must get a name and a value in every theme.</summary>
internal static class ThemeTests
{
    private static void Check(bool condition, string message) { if (!condition) throw new Exception("Themes: " + message); }

    private static string Sources([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "EasyPassVault.App"));

    public static void Run()
    {
        // ----- The list -----
        Check(ThemeNames.All.Length == 16 && ThemeNames.All.Count(theme => theme.IsDark) == 8 && ThemeNames.All.Select(theme => theme.Id).Distinct().Count() == 16 && ThemeNames.All[0].Id == ThemeNames.Default, "the list");
        Check(new WindowLayout().Theme == ThemeNames.Default, "the theme of a new user");
        var screen = new WindowLayout.Area(0, 0, 1920, 1080);
        foreach (string? unknown in new[] { "no-such-theme", "", "NORD", null }) Check((new WindowLayout() with { Theme = unknown! }).Normalize(screen).Theme == ThemeNames.Default && ThemeNames.Known(unknown).Id == ThemeNames.Default, "an unknown theme is taken: " + unknown);
        Check(ThemeNames.All.All(theme => (new WindowLayout() with { Theme = theme.Id }).Normalize(screen).Theme == theme.Id), "a known theme is not kept");

        // ----- The table: all names, all themes -----
        string folder = Sources();
        var lines = File.ReadAllLines(Path.Combine(folder, "Themes.Table.cs")).SkipWhile(line => !line.TrimStart().StartsWith("name ")).TakeWhile(line => !line.Contains("\"\"\"")).Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        Check(lines[0].Skip(1).SequenceEqual(ThemeNames.All.Select(theme => theme.Id)), "the columns are not the themes");
        foreach (var line in lines.Skip(1)) Check(line.Length == 17 && line.Skip(1).All(value => Regex.IsMatch(value, "^([0-9A-F]{6}|[0-9A-F]{8})$")), $"{line[0]} has no colour in some theme");
        string[] named = Regex.Matches(File.ReadAllText(Path.Combine(folder, "Paint.cs")), @"(\w+) = Own\(\)").Select(match => match.Groups[1].Value).ToArray(), rows = lines.Skip(1).Select(line => line[0]).ToArray();
        Check(named.Length > 150 && rows.Distinct().Count() == rows.Length && named.Order().SequenceEqual(rows.Order()), "names without colours or colours without names: " + string.Join(", ", named.Except(rows).Concat(rows.Except(named))));

        // ----- No other place has a number or a usual name of a colour. The sign of the program is a picture. -----
        var number = new Regex(@"#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})\b|From(?:Rgb|Argb|ScRgb)\s*\(|ColorConverter|BrushConverter|(?<![\w.])(?:System\.Windows\.Media\.)?(?:Brushes|Colors)\.(?!Transparent\b)\w+|(?:Foreground|Background|Fill|Stroke|BorderBrush|Color|Brush)=""(?!Transparent"")[A-Z][A-Za-z]+""");
        var found = new List<string>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories).Where(file => Path.GetExtension(file) is ".cs" or ".xaml"))
        {
            string name = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (name.StartsWith("bin/") || name.StartsWith("obj/") || name is "Themes.Table.cs" or "Themes.cs" or "Assets/VaultIcon.xaml") continue; // Themes.cs reads the table.
            string[] text = File.ReadAllLines(file);
            for (int n = 0; n < text.Length; n++) foreach (Match match in number.Matches(text[n])) found.Add($"{name}:{n + 1} {match.Value}");
        }
        Check(found.Count == 0, $"{found.Count} colours outside the table: " + string.Join("; ", found.Take(12)));
    }
}
