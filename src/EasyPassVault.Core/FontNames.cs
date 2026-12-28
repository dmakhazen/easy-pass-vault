namespace EasyPassVault.Core;

/// <summary>The fonts the interface can have, in the order of the list. The first one is in Windows, the others are inside the program.</summary>
public static class FontNames
{
    public const string Default = "Segoe UI";
    public static readonly string[] All =
    [
        Default, "Golos Text", "Google Sans", "Inter", "Onest", "Manrope", "Geologica", "Wix Madefor Text", "Commissioner", "Geist", "TikTok Sans",
        "Rubik", "Montserrat", "Nunito", "Mulish", "Roboto", "IBM Plex Sans", "Source Sans 3", "Sofia Sans", "Literata", "JetBrains Mono"
    ];

    /// <summary>A name that is not in the list, from a newer or a hand-edited settings file, means the default font.</summary>
    public static string Known(string? name) => All.Contains(name) ? name! : Default;
}
