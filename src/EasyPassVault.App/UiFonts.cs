using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>
/// The font of the interface. The files are resources of the program: they are read from the EXE, nothing is downloaded and
/// nothing is installed into Windows. All windows, menus and tooltips take the font from the application resource
/// <see cref="Key"/>, so a new choice is seen at once everywhere.
/// </summary>
internal static class UiFonts
{
    public const string Key = "UiFont";
    private static readonly Uri Folder = new("pack://application:,,,/easy-pass-vault;component/Assets/Fonts/");
    private static readonly Dictionary<string, FontFamily> Families = [];

    /// <summary>
    /// The family is made by the file Ui.CompositeFont next to the font: its lines are as high as those of Segoe UI, so nothing in the
    /// windows moves or is cut when the font changes. A letter that the font does not have is taken from Segoe UI, and Chinese, Hindi,
    /// Bengali and Arabic from the other fonts of Windows. Each font has a folder of its own, otherwise the first use of one would
    /// read all of them.
    /// </summary>
    public static FontFamily Of(string? name)
    {
        name = FontNames.Known(name);
        if (Families.TryGetValue(name, out var family)) return family;
        return Families[name] = name == FontNames.Default ? new(name) : new(Folder, $"./{name.Replace(" ", "")}/#{name} UI, {FontNames.Default}");
    }

    /// <summary>
    /// Tooltips and menus have windows of their own and take the font of Windows, not the one of the place they belong to. They get
    /// the present font each time they open.
    /// </summary>
    static UiFonts()
    {
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(Dress));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(Dress));
    }

    private static void Dress(object sender, RoutedEventArgs e) => ((Control)sender).FontFamily = (FontFamily)Application.Current.Resources[Key];

    public static bool IsDefault { get; private set; } = true;

    /// <summary>How much wider than in Segoe UI the words are, at least 1: for sizes chosen by the length of words.</summary>
    public static double Wider { get; private set; } = 1;

    public static void Apply(string? name)
    {
        var family = Of(name);
        IsDefault = FontNames.Known(name) == FontNames.Default;
        Wider = IsDefault ? 1 : Math.Max(1, Width(family) / Width(Of(FontNames.Default)));
        Application.Current.Resources[Key] = family;

        static double Width(FontFamily family) => new FormattedText("Сохранить запись, Example", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 14, Brushes.Transparent, 1).Width;
    }

    /// <summary>For windows that are made in code: they follow the choice too.</summary>
    public static void Follow(FrameworkElement element) => element.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, Key);
}
