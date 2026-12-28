namespace EasyPassVault.Core;

/// <param name="Id">Kept in the settings and used in the table of colours.</param>
/// <param name="Name">Shown in the list. Only the name of the first theme is translated, the others have the names given by their authors.</param>
public sealed record ThemeName(string Id, string Name, bool IsDark);

/// <summary>The themes of the interface in the order of the list: eight light ones, eight dark ones.</summary>
public static class ThemeNames
{
    public const string Default = "green";
    public static readonly ThemeName[] All =
    [
        new(Default, "Светлая зелёная", false), new("latte", "Catppuccin Latte", false), new("github", "GitHub Light", false), new("iceberg", "Iceberg Light", false),
        new("flexoki", "Flexoki Light", false), new("hibernus", "Noctis Hibernus", false), new("dawn", "Rosé Pine Dawn", false), new("zenwritten", "Zenwritten Light", false),
        new("nord", "Nord", true), new("frappe", "Catppuccin Frappé", true), new("everforest", "Everforest Dark", true), new("moon", "Rosé Pine Moon", true),
        new("dimmed", "GitHub Dimmed", true), new("gruvbox", "Gruvbox Material Dark", true), new("selenized", "Selenized Dark", true), new("seoul", "Seoulbones Dark", true)
    ];

    /// <summary>A name that is not in the list, from a newer or a hand-edited settings file, means the default theme.</summary>
    public static ThemeName Known(string? id) => All.FirstOrDefault(theme => theme.Id == id) ?? All[0];
}
