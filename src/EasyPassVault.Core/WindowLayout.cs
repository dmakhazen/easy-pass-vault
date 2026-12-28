using System.Text.Json;

namespace EasyPassVault.Core;

public enum SaveView { Button, Steps }

/// <summary>
/// Window geometry, the settings, list order and the recently opened vault files remembered between runs.
/// Never vault contents or secrets: of a vault only its full path, the time it was opened and its version number are kept,
/// and of its copy on another disk the folder, the name, the version, the time and the hash of the encrypted file.
/// Apart from that, the numbers of the vaults that were introduced: see <see cref="IntroducedVaults"/>.
/// Units are WPF device-independent pixels.
/// </summary>
public sealed record WindowLayout
{
    public const string FileName = "easy-pass-vault.window.json";
    public const double MinWideWidth = 950, MinCompactWidth = 420, MinHeight = 520;
    public const double MinFoldersWidth = 160, MinListWidth = 240, MinEditorWidth = 380;

    public double? Left { get; init; }
    public double? Top { get; init; }
    public double Width { get; init; } = 1180;
    public double Height { get; init; } = 760;
    public double CompactWidth { get; init; } = 460;
    public double CompactHeight { get; init; } = 760;
    public bool Maximized { get; init; }
    public bool Compact { get; init; }
    public double FoldersWidth { get; init; } = 220;
    public double ListWidth { get; init; } = 310;
    public FolderSort FolderSort { get; init; }
    /// <summary>The order of the list when the program starts. The buttons above the list change it until the program is closed.
    /// Until 1.52 the last chosen order was kept under another name; it is not taken over.</summary>
    public ItemSort DefaultItemSort { get; init; }
    /// <summary>Search also finds the same letters in the other alphabet: "tg" finds "ТГ". Off until chosen in the settings.</summary>
    public bool SearchBothAlphabets { get; init; }
    /// <summary>A query that finds nothing is tried as typed with the other keyboard layout. Off until chosen in the settings.</summary>
    public bool SearchOtherLayout { get; init; }
    /// <summary>The search also looks through former versions of what it does not find among the present ones.</summary>
    public bool SearchFormerVersions { get; init; } = true;
    /// <summary>Enter goes on to the found former versions after the present items.</summary>
    public bool EnterOpensFormerVersions { get; init; }
    /// <summary>Passwords of entries are seen as soon as an entry, its history or the list of edits is opened. The master password never is.</summary>
    public bool AlwaysShowPasswords { get; init; }
    /// <summary>"Save" creates a new file with the version in its name. Settings from before this field have it on too; a written "off" stays off.</summary>
    public bool VersionInFileName { get; init; } = true;
    /// <summary>The previous contents stay next to the vault as files: "previous copies of the vault". Only together with
    /// <see cref="VersionInFileName"/>: without it none are made, and this choice waits until it is on again.</summary>
    public bool KeepPastFiles { get; init; } = true;
    public int PastFiles { get; init; } = 3;
    public static readonly int[] PastFileChoices = [1, 2, 3, 5, 10, 20];
    /// <summary>Former versions of entries and files stay inside the vault, so many of each, with attachments up to the size. Megabytes: 0 none, -1 all.</summary>
    public bool KeepHistory { get; init; } = true;
    public int HistoryVersions { get; init; } = 10;
    public int HistoryAttachmentMegabytes { get; init; } = 1;
    public static readonly int[] HistoryVersionChoices = [5, 10, 20, 50], HistoryAttachmentChoices = [0, 1, 5, -1];
    /// <summary>The vault is closed when the program has not been used for so many minutes; 0 never.</summary>
    public int AutoCloseMinutes { get; init; }
    /// <summary>For how many days deleted entries and files stay in the basket; 0: not at all. Null until the user chooses: then it is
    /// <see cref="DefaultBasketDays"/>, and what was deleted on another computer with a longer time keeps that time.</summary>
    public int? BasketDays { get; init; }
    public const int DefaultBasketDays = 30;
    public static readonly int[] BasketChoices = [0, 7, 30, 90];
    /// <summary>How the steps of a save are shown: the button fills with colour, or a small window lists them.</summary>
    public SaveView SaveView { get; init; }
    /// <summary>At the start the program asks GitHub whether there is a newer version. Nothing is downloaded by itself.</summary>
    public bool CheckUpdates { get; init; } = true;
    /// <summary>The culture name of the interface language; null for the first one.</summary>
    public string? Language { get; init; }
    /// <summary>The theme of the interface, one of <see cref="ThemeNames.All"/>.</summary>
    public string Theme { get; init; } = ThemeNames.Default;
    /// <summary>The font of the interface, one of <see cref="FontNames.All"/>.</summary>
    public string Font { get; init; } = FontNames.Default;
    /// <summary>After every save the encrypted file also goes into <see cref="CopyFolder"/>, on another disk.</summary>
    public bool KeepCopy { get; init; }
    public string? CopyFolder { get; init; }
    public VaultCopyList Copies { get; init; } = VaultCopyList.Empty;
    public RecentVaultList RecentVaults { get; init; } = RecentVaultList.Empty;
    /// <summary>The vaults whose first opening was told about, the latest first, with spaces between them. Of each only the number of its root folder,
    /// which is a random one and says nothing of what is inside.</summary>
    public string IntroducedVaults { get; init; } = "";
    public const int MaxIntroducedVaults = 100;
    private const int VaultNumberLength = 32;
    /// <summary>Password generator length and character sets; the generated password is never stored.</summary>
    public PasswordOptions Generator { get; init; } = new();

    public readonly record struct Area(double Left, double Top, double Width, double Height);

    /// <summary>
    /// Returns a layout that is safe to apply: finite sizes within the screen and a position whose title bar
    /// is reachable. An unreachable or missing position becomes null, which means "center the window".
    /// </summary>
    public WindowLayout Normalize(Area screen)
    {
        double wide = Clamp(Width, MinWideWidth, screen.Width, 1180);
        double height = Clamp(Height, MinHeight, screen.Height, 760);
        double compact = Clamp(CompactWidth, MinCompactWidth, screen.Width, 460);
        double compactHeight = Clamp(CompactHeight, MinHeight, screen.Height, 760);
        var (folders, list) = FitColumns(wide, FoldersWidth, ListWidth);

        double? left = Left, top = Top;
        double current = Compact ? compact : wide;
        // At least 120 px of the title bar must stay inside the screens.
        bool reachable = left is { } x && top is { } y && double.IsFinite(x) && double.IsFinite(y) &&
            Math.Min(x + current, screen.Left + screen.Width) - Math.Max(x, screen.Left) >= 120 &&
            y >= screen.Top - 8 && y <= screen.Top + screen.Height - 48;
        if (!reachable) left = top = null;

        return this with
        {
            Left = left, Top = top, Width = wide, Height = height, CompactWidth = compact,
            CompactHeight = compactHeight, FoldersWidth = folders, ListWidth = list,
            // A number outside the enum (a hand-edited or newer file) means the default order.
            FolderSort = Enum.IsDefined(FolderSort) ? FolderSort : default,
            DefaultItemSort = Enum.IsDefined(DefaultItemSort) ? DefaultItemSort : default,
            PastFiles = PastFileChoices.Contains(PastFiles) ? PastFiles : 3,
            HistoryVersions = HistoryVersionChoices.Contains(HistoryVersions) ? HistoryVersions : 10,
            HistoryAttachmentMegabytes = HistoryAttachmentChoices.Contains(HistoryAttachmentMegabytes) ? HistoryAttachmentMegabytes : 1,
            BasketDays = BasketDays is { } days && BasketChoices.Contains(days) ? days : null,
            SaveView = Enum.IsDefined(SaveView) ? SaveView : default,
            AutoCloseMinutes = IdleWatch.Choices.Contains(AutoCloseMinutes) ? AutoCloseMinutes : 0,
            Font = FontNames.Known(Font),
            Theme = ThemeNames.Known(Theme).Id,
            // Without a folder there is nowhere to write.
            KeepCopy = KeepCopy && VaultCopyList.CleanFolder(CopyFolder) is not null, CopyFolder = VaultCopyList.CleanFolder(CopyFolder),
            Copies = Copies ?? VaultCopyList.Empty,
            RecentVaults = (RecentVaults ?? RecentVaultList.Empty).Normalize(),
            IntroducedVaults = Known(IntroducedVaults),
            Generator = (Generator ?? new()).Normalize()
        };
    }

    public bool IsIntroduced(string vault) => vault.Length > 0 && IntroducedVaults.Split(' ').Contains(vault, StringComparer.OrdinalIgnoreCase);
    /// <summary>The oldest marks make room for the new one.</summary>
    public WindowLayout WithIntroduced(string vault) => this with { IntroducedVaults = Known(vault + " " + IntroducedVaults) };
    private static string Known(string? vaults) => string.Join(' ', (vaults ?? "").Split(' ').Where(vault => vault.Length == VaultNumberLength && vault.All(char.IsAsciiHexDigit))
        .Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxIntroducedVaults));

    /// <summary>Shrinks the folder and list areas so the editor keeps its minimum width.</summary>
    public static (double Folders, double List) FitColumns(double total, double folders, double list)
    {
        folders = Clamp(folders, MinFoldersWidth, double.MaxValue, 220);
        list = Clamp(list, MinListWidth, double.MaxValue, 310);
        double excess = folders + list + MinEditorWidth - total;
        if (!(excess > 0)) return (folders, list);
        double fromList = Math.Min(excess, list - MinListWidth);
        list -= fromList;
        folders = Math.Max(MinFoldersWidth, folders - (excess - fromList));
        return (folders, list);
    }

    private static double Clamp(double value, double min, double max, double fallback) =>
        !double.IsFinite(value) ? Math.Max(min, Math.Min(fallback, Math.Max(min, max)))
        : Math.Max(min, Math.Min(value, Math.Max(min, max)));
}

/// <summary>Reads and writes <see cref="WindowLayout"/> as a small JSON file. Never throws: a missing,
/// damaged or unwritable file only means the default layout.</summary>
public static class WindowLayoutStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private const int MaxFileBytes = 256 * 1024;

    public static WindowLayout Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileBytes) return new();
            return JsonSerializer.Deserialize<WindowLayout>(File.ReadAllText(path), Options) ?? new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException
            or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            return new();
        }
    }

    public static bool Save(string path, WindowLayout layout)
    {
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(layout, Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or System.Security.SecurityException)
        {
            return false;
        }
    }
}
