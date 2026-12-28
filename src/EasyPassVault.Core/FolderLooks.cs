using KeePassLib;

namespace EasyPassVault.Core;

/// <summary>
/// The colour and the icon of a folder (window-folder-colors.html). Both are words in the custom data of the folder, inside the
/// encrypted file: other programs and former versions keep such data as it is. A word this version does not know is shown as
/// an ordinary folder and stays in the file until the user chooses something else.
/// </summary>
public static class FolderLooks
{
    private const string ColorField = "easy-pass-vault:folder-color", IconField = "easy-pass-vault:folder-icon";

    /// <summary>The colour of an ordinary folder. As the own colour of a folder: without a colour even inside a coloured one.</summary>
    public const string NoColor = "none";
    public const string OrdinaryIcon = "folder";

    /// <summary>In the order of the menu. There is no yellow: it marks what the search has found.</summary>
    public static readonly string[] Colors = ["green", "blue", "violet", "pink", "red", "orange", "gray"];

    /// <summary>In the order of the menu, by their names in Phosphor Icons.</summary>
    public static readonly string[] Icons =
    [
        OrdinaryIcon, "user", "house", "users-three", "briefcase", "bank", "credit-card", "shopping-cart",
        "envelope-simple", "chat-circle-dots", "globe-hemisphere-west", "cloud", "hard-drives", "desktop", "device-mobile", "terminal-window",
        "key", "shield-check", "file-text", "identification-card", "notebook", "graduation-cap", "heart", "airplane-tilt",
        "car", "game-controller", "film-slate", "music-notes", "camera", "star", "paw-print"
    ];

    /// <summary>
    /// The folders with what is shown: a folder without a colour of its own has the one of the folder above it.
    /// Parents come before their children, as <see cref="VaultFolders.Apply"/> and the vault give them.
    /// </summary>
    public static IReadOnlyList<FolderInfo> Resolve(IReadOnlyList<FolderInfo> folders)
    {
        var colors = new Dictionary<string, string>();
        return folders.Select(folder =>
        {
            string color = folder.Color is { } own ? Colors.Contains(own) ? own : NoColor : colors.GetValueOrDefault(folder.ParentId ?? "", NoColor);
            colors[folder.Id] = color;
            return folder with { ShownColor = color, ShownIcon = Icons.Contains(folder.Icon) ? folder.Icon! : OrdinaryIcon };
        }).ToArray();
    }

    /// <summary>What to store for "Remove colour": nothing is enough where the folder above has no colour either.</summary>
    public static string? WithoutColor(FolderInfo? above) => above is null || above.ShownColor == NoColor ? null : NoColor;

    internal static (string? Color, string? Icon) Read(PwGroup group) => (Word(group.CustomData.Get(ColorField)), Word(group.CustomData.Get(IconField)));
    private static string? Word(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    internal static void Write(PwGroup group, FolderState state)
    {
        var (color, icon) = Read(group);
        if (color == state.Color && icon == state.Icon) return;
        Set(ColorField, state.Color);
        Set(IconField, state.Icon);
        group.Touch(true);

        void Set(string field, string? word) { if (word is null) group.CustomData.Remove(field); else group.CustomData.Set(field, word); }
    }

    /// <summary>For the journal: c colour, i icon.</summary>
    internal static string Changed((string? Color, string? Icon) was, FolderState now) => (was.Color == now.Color ? "" : "c") + (was.Icon == now.Icon ? "" : "i");
}
