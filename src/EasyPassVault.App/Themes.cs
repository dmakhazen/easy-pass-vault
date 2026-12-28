using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>
/// The themes of the interface (window-themes-2.html). <see cref="Apply"/> gives the colours of a theme to the brushes of
/// <see cref="Paint"/> and to the controls of Windows, whose look is not ours: menus, lists, check boxes, scroll bars.
/// </summary>
internal static partial class Themes
{
    private static readonly Dictionary<string, Color[]> Colors = Read();

    static Themes()
    {
        Apply(ThemeNames.Default);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) => PaintTitle((Window)sender)));
    }

    /// <summary>The brushes have the colours of the default theme from the very first use.</summary>
    internal static void Start() { }

    public static ThemeName Current { get; private set; } = ThemeNames.All[0];
    /// <summary>What only this theme does as before: see <see cref="ThemeState"/>.</summary>
    public static bool IsDefault => Current.Id == ThemeNames.Default;

    /// <summary>For what is painted with colours of its own and not with the shared brushes.</summary>
    public static event Action? Changed;

    public static Color ColorOf(string theme, string name) => Colors[name][Array.FindIndex(ThemeNames.All, item => item.Id == theme)];

    public static void Apply(string? id)
    {
        Current = ThemeNames.Known(id);
        int column = Array.IndexOf(ThemeNames.All, Current);
        foreach (string name in Paint.Names) Paint.Set(name, Colors[name][column]);
        ThemeState.Now.Refresh();
        PaintControls();
        if (Application.Current is { } program) foreach (Window window in program.Windows) PaintTitle(window);
        Changed?.Invoke();
    }

    private static Dictionary<string, Color[]> Read()
    {
        var lines = Table.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        if (!lines[0].Skip(1).SequenceEqual(ThemeNames.All.Select(theme => theme.Id))) throw new InvalidOperationException("The columns of the table are not the themes.");
        return lines.Skip(1).ToDictionary(line => line[0], line => line.Skip(1).Select(Parse).ToArray());
    }

    private static Color Parse(string text)
    {
        uint value = uint.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb(text.Length == 8 ? (byte)(value >> 24) : (byte)255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>
    /// For a window that sets no colours itself. In the default theme it keeps those of WPF, as before. It is open only while the
    /// others wait, so the theme cannot change under it.
    /// </summary>
    public static void Follow(Window window)
    {
        if (IsDefault) return;
        window.Foreground = Paint.Text;
        window.Background = Paint.Surface;
    }

    // ----- The title of a window -----

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    /// <summary>The title belongs to Windows: it is told to be dark in a dark theme. Older versions of Windows do not know this and answer with an error, which changes nothing.</summary>
    private static void PaintTitle(Window window)
    {
        const int useDarkMode = 20;
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle != 0) _ = DwmSetWindowAttribute(handle, useDarkMode, Current.IsDark ? 1 : 0, sizeof(int));
    }
}

/// <summary>
/// The default theme shows what is switched off by making it pale, as it always did. On other backgrounds pale words cannot be
/// read, so the other themes have colours for it. Styles are bound to this object.
/// </summary>
public sealed class ThemeState : INotifyPropertyChanged
{
    public static ThemeState Now { get; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Refresh() => PropertyChanged?.Invoke(this, new(null));

    public bool IsDefault => Themes.IsDefault;
    public bool IsDark => Themes.Current.IsDark;
    /// <summary>How much is seen of a button, of a field and of a row that are off.</summary>
    public double OffButton => Themes.IsDefault ? 0.48 : 1;
    public double OffField => Themes.IsDefault ? 0.6 : 1;
    public double OffRow => Themes.IsDefault ? 0.5 : 1;
    /// <summary>Selected text: in the default theme as Windows does it.</summary>
    public Brush Selection => Themes.IsDefault ? SystemColors.HighlightBrush : Paint.Selection;
    public double SelectionOpacity => Themes.IsDefault ? 0.4 : 1;
    /// <summary>A folder without found items during a search.</summary>
    public double Dimmed => Themes.IsDefault ? 0.55 : 1;
}
