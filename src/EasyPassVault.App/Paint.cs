using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Media;

namespace EasyPassVault.App;

/// <summary>
/// The colours of the program by their meaning. Their values are in the table of <see cref="Themes"/>, one column for each theme;
/// no other file has a number of a colour. There is one brush for each name and everything shares it: a new theme changes the
/// colour inside the brush, so all that is on the screen is painted again at once, open menus and windows too.
/// </summary>
/// <remarks>In XAML: {x:Static local:Paint.Text}. Where a colour is needed and not a brush: {Binding Color, Source={x:Static local:Paint.Shadow}}.</remarks>
public static class Paint
{
    internal sealed class Tint : INotifyPropertyChanged
    {
        private Color color;
        public Color Color { get => color; set { if (color == value) return; color = value; PropertyChanged?.Invoke(this, new(nameof(Color))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static readonly Dictionary<string, Tint> Tints = [];

    // ----- Surfaces -----

    public static readonly SolidColorBrush
        Surface = Own(), Popup = Own(), WindowBack = Own(), Field = Own(), ListBack = Own(), Panel = Own(), PanelLow = Own(), PanelHead = Own(),
        NoteBack = Own(), Control = Own(), ControlLine = Own(), ControlLineHover = Own(), ControlPlain = Own(), ControlHover = Own(),
        StartControlLine = Own(), ChipBack = Own(), Raised = Own(), Track = Own();

    // ----- Text -----

    public static readonly SolidColorBrush
        Text = Own(), TextRow = Own(), TextStrong = Own(), TextMuted = Own(), TextLabel = Own(), TextSegment = Own(), TextHint = Own(), TextPale = Own(),
        TextMissing = Own(), LineNumber = Own(), DisabledInk = Own(), DisabledBack = Own();

    // ----- Lines -----

    public static readonly SolidColorBrush
        Line = Own(), LineBar = Own(), LineSoft = Own(), LineRow = Own(), LineItem = Own(), PopupLine = Own(), CardLine = Own(), FieldLine = Own(),
        KeyLine = Own(), ChipLine = Own(), LabelLine = Own(), PickLine = Own(), Dashed = Own(), QuietRing = Own(), HelpRing = Own(), EntranceLine = Own(),
        CardLineHover = Own(), CardHover = Own();

    // ----- Accent -----

    public static readonly SolidColorBrush
        Accent = Own(), AccentHover = Own(), AccentKey = Own(), OnAccent = Own(), OnPhone = Own(), AccentInk = Own(), AccentMark = Own(), AccentDeep = Own(),
        GoodHover = Own(), Apply = Own(), ApplyLine = Own(), OnApply = Own(), ApplyHover = Own(), ApplyHoverLine = Own(), FileNew = Own(),
        FileFormer = Own(), LockedInk = Own(), Focus = Own(), AccentInkHover = Own(), DashedInk = Own(), AccentFocus = Own(), AccentLight = Own(),
        AccentHint = Own(), IconQuiet = Own(), StartTitle = Own(), SideMark = Own(), SavePale = Own(), SavePaleKey = Own();

    // ----- Good, warning, bad -----

    public static readonly SolidColorBrush
        GoodInk = Own(), GoodBack = Own(), GoodLine = Own(), DestinationBack = Own(), DestinationLine = Own(), CardGood = Own(), WarnInk = Own(),
        WarnBack = Own(), WarnLine = Own(), WarnHover = Own(), WarnFieldBack = Own(), WarnFound = Own(), WarnMark = Own(), OnWarnMark = Own(),
        ChangedLine = Own(), WarnBadge = Own(), OnWarnBadge = Own(), WarnDetail = Own(), BadInk = Own(), BadBack = Own(), BadLine = Own(),
        BadLineStrong = Own(), GoneDash = Own(), BadFill = Own(), OnBadFill = Own(), LateInk = Own(), Alarm = Own(), AlarmInk = Own(), StrengthWeak = Own(),
        StrengthLow = Own(), StrengthMedium = Own(), StrengthGood = Own(), StrengthTrack = Own(), SpaceTrack = Own();

    // ----- Comparison of versions -----

    public static readonly SolidColorBrush
        WasBack = Own(), WasText = Own(), WasPart = Own(), NowBack = Own(), NowText = Own(), NowPart = Own(), SkipBack = Own(), MovedBack = Own(),
        RowSwitched = Own();

    // ----- Lists and folders -----

    public static readonly SolidColorBrush
        RowHover = Own(), RowSelected = Own(), FolderHover = Own(), FolderSelected = Own(), FolderDrop = Own(), FolderFound = Own(), OnFolderFound = Own(),
        CountFound = Own(), OtpHover = Own(), PartHover = Own(), MenuHover = Own(), Badge1 = Own(), Badge2 = Own(), Badge3 = Own(), BadgeInk1 = Own(),
        BadgeInk2 = Own(), BadgeInk3 = Own(), VersionNumber = Own(), DropBack = Own(), DropLine = Own(), DropOver = Own(), DropDash = Own(),
        PlainLine = Own();

    // ----- Search and text marks -----

    public static readonly SolidColorBrush
        Hit = Own(), OnHit = Own(), HitCurrent = Own(), HitCurrentLine = Own(), HitFlash = Own(), Band = Own(), OnBand = Own(), Rule = Own(),
        RuleDot = Own(), Pointed = Own(), Selection = Own(), ScrollThumb = Own(), ScrollThumbHover = Own();

    // ----- Switches, bars -----

    public static readonly SolidColorBrush
        SwitchOff = Own(), Knob = Own(), ProgressTrack = Own(), ImportTrack = Own(), TimerTrack = Own(), TimerLateTrack = Own(), LaneQuiet = Own(),
        LaneDraft = Own(), LaneInside = Own();

    // ----- Pictures in the settings -----

    public static readonly SolidColorBrush
        PictureChosen = Own(), PictureOld = Own(), PictureLane = Own(), PictureFilled = Own(), PictureRest = Own();

    // ----- Window over the others -----

    public static readonly SolidColorBrush
        Shade = Own(), ShadeDialog = Own(), ShadeInner = Own(), ShadeQuestion = Own(), ShadeBusy = Own(), Shadow = Own(), ShadowSoft = Own(),
        ShadowPlus = Own(), Bubble = Own(), OnBubble = Own();

    // ----- Size of the vault -----

    public static readonly SolidColorBrush
        SizeAttachments = Own(), SizeHistory = Own(), SizeFiles = Own(), SizeEntries = Own(), SizeOther = Own();

    // ----- Drawings: start screen and phone -----

    public static readonly SolidColorBrush
        DrawAccent = Own(), DrawPale = Own(), DrawSheetLine = Own(), DrawLine = Own(), DrawBad = Own(), DrawDark = Own(), DrawMint = Own(),
        DrawSheet = Own(), DrawField = Own(), DrawTwig = Own(), DrawRow = Own(), DrawBezel = Own(), DrawBase = Own(), DrawQuiet = Own(), DrawDots = Own(),
        DrawSpot = Own(), PhoneInk = Own(), PhoneLine = Own(), PhoneFrame = Own(), PhoneRow = Own(), PhoneGood = Own(), PhoneBad = Own(), PhoneBlue = Own(),
        PhoneBody = Own(), PhoneScreen = Own();

    // ----- The same in every theme: the sign of the program and the dark field of the camera -----

    public static readonly SolidColorBrush
        BrandGreen = Own(), BrandPaper = Own(), BrandGold = Own(), BrandLock = Own(), BrandLockHole = Own(), CameraBack = Own(), CameraInk = Own(),
        CameraInkOn = Own(), CameraFrame = Own(), CameraShade = Own(), ImageBack = Own(), GitHubBack = Own(), OnGitHub = Own(), GitHubMark = Own();

    // ----- Colours of folders by the words of FolderLooks; no yellow: it marks what the search has found -----

    public static readonly SolidColorBrush
        FolderNone = Own(), FolderGreen = Own(), FolderBlue = Own(), FolderViolet = Own(), FolderPink = Own(), FolderRed = Own(), FolderOrange = Own(),
        FolderGray = Own();

    // ----- Folders on the yellow row of a search -----

    public static readonly SolidColorBrush
        FolderFoundNone = Own(), FolderFoundGreen = Own(), FolderFoundBlue = Own(), FolderFoundViolet = Own(), FolderFoundPink = Own(),
        FolderFoundRed = Own(), FolderFoundOrange = Own(), FolderFoundGray = Own();

    // ----- How it works -----

    static Paint() => Themes.Start();

    public static IReadOnlyCollection<string> Names => Tints.Keys;

    internal static void Set(string name, Color color) => Tints[name].Color = color;
    internal static Color Get(string name) => Tints[name].Color;

    /// <summary>WPF freezes the brushes in styles and resources, and a frozen one never changes. A brush with a binding cannot be frozen.</summary>
    private static SolidColorBrush Own([CallerMemberName] string name = "")
    {
        var tint = Tints[name] = new Tint();
        var brush = new SolidColorBrush();
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding(nameof(Tint.Color)) { Source = tint });
        return brush;
    }
}
