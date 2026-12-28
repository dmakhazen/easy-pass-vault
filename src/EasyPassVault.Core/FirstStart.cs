namespace EasyPassVault.Core;

/// <summary>What the program shows before anything was chosen.</summary>
public static class FirstStart
{
    /// <summary>The culture name of the language at the very first start.</summary>
    public const string Language = "en";

    /// <summary>
    /// The remembered settings. Without a settings file this is the first start, and the language is English. With a file
    /// that names no language, or cannot be read, it stays Russian: the program was already in use.
    /// </summary>
    public static WindowLayout Load(string path) =>
        File.Exists(path) ? WindowLayoutStore.Load(path) : new() { Language = Language };
}

/// <summary>The only addresses the start screen opens, in the browser of the user. Nothing is added to them.</summary>
public static class StartLinks
{
    public const string Source = "https://github.com/dmakhazen/easy-pass-vault", SourceShown = "github.com/dmakhazen/easy-pass-vault";
    public const string Format = "https://keepass.info/help/kb/kdbx.html", FormatShown = "keepass.info/help/kb/kdbx.html";
}
