using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

/// <summary>
/// The checks draw the window of the program without showing it. But an Application opens its first window by itself as soon as messages are
/// read: a second, real window came to the screen, one for every part that ran. It took the mouse and the keys of whoever worked at the
/// computer, and the program under test counted them as its use. The keys got into it even without a window.
/// </summary>
internal static class NoWindow
{
    public static Application Start(Assembly program)
    {
        var keyboard = typeof(InputManager).GetField("_primaryKeyboardDevice", BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingFieldException("WPF keeps the keyboard elsewhere now: find where, or the checks read the real keys.");
        keyboard.SetValue(InputManager.Current, new Untouched(InputManager.Current));
        var app = (Application)Activator.CreateInstance(program.GetType("EasyPassVault.App.App")!)!;
        app.GetType().GetMethod("InitializeComponent")!.Invoke(app, null);
        // The property does not take null.
        var first = typeof(Application).GetField("_startupUri", BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingFieldException("WPF keeps the first window elsewhere now: find where, or the checks open windows on the screen.");
        first.SetValue(app, null);
        return app;
    }

    /// <summary>
    /// A keyboard on which nothing is pressed. The one of WPF asks Windows, so somebody typing with Shift made an Enter of the checks a
    /// Shift+Enter. The keys the checks press are events of their own and do not come from here.
    /// </summary>
    private sealed class Untouched(InputManager input) : KeyboardDevice(input) { protected override KeyStates GetKeyStatesFromSystem(Key key) => KeyStates.None; }

    /// <summary>What this process shows on the screen now.</summary>
    public static string[] Shown() => [.. PresentationSource.CurrentSources.OfType<HwndSource>().Where(source => IsWindowVisible(source.Handle)).Select(source => source.RootVisual?.ToString() ?? "a window")];

    public static void Check() { if (Shown() is { Length: > 0 } shown) throw new Exception("The checks have opened a window on the screen: " + string.Join(", ", shown)); }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
}
