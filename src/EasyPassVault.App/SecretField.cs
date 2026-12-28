using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EasyPassVault.App;

/// <summary>A field for a new master password: how many characters it has, and an eye that shows it.</summary>
internal sealed class SecretField : Grid
{
    private const string Eye = "M1,8 C3,4.6 5.4,3 8,3 C10.6,3 13,4.6 15,8 C13,11.4 10.6,13 8,13 C5.4,13 3,11.4 1,8 Z M5.7,8 A2.3,2.3 0 1 1 10.3,8 A2.3,2.3 0 1 1 5.7,8 Z", Crossed = Eye + " M2.5,14 L13.5,2";
    private readonly PasswordWords words;
    private readonly PasswordBox hidden;
    // No undo: it would keep every state of the password. The input of Chinese and the like is off, as in a password field.
    private readonly TextBox visible = new() { Visibility = Visibility.Collapsed, IsUndoEnabled = false, FontFamily = new FontFamily("Consolas, Courier New"), Margin = new Thickness(0) };
    private readonly TextBlock counter = new() { FontSize = 12, Foreground = Paint.TextMuted, VerticalAlignment = VerticalAlignment.Center };
    private readonly Path eye = new() { Width = 16, Height = 16, Stroke = Paint.TextMuted, StrokeThickness = 1.3 };
    private readonly Button show = new() { Width = 28, Height = 26, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent };
    private readonly Border mark = new() { BorderBrush = Paint.BadFill, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private bool copying;

    public event Action? Changed;

    public SecretField(PasswordWords words, PasswordBox hidden, string name)
    {
        (this.words, this.hidden) = (words, hidden);
        hidden.Margin = new Thickness(0);
        MinHeight = 37; // The dots and the letters are not equally high: nothing below moves when the password is shown.
        System.Windows.Input.InputMethod.SetIsInputMethodEnabled(visible, false);
        AutomationProperties.SetName(hidden, name); AutomationProperties.SetName(visible, name);
        show.Content = eye;
        show.Click += (_, _) => { Show(!IsShown); Focus(); };
        var tray = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        tray.Children.Add(new Border { Child = counter, Background = Paint.Track, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        tray.Children.Add(show);
        // The words of the counter are longer in some languages: the password never goes under them.
        tray.SizeChanged += (_, _) => hidden.Padding = visible.Padding = new Thickness(8, 8, tray.ActualWidth + 12, 8);
        foreach (UIElement part in new UIElement[] { hidden, visible, mark, tray }) Children.Add(part);
        hidden.PasswordChanged += (_, _) => Copy(() => { if (IsShown) visible.Text = hidden.Password; });
        visible.TextChanged += (_, _) => { if (IsShown) Copy(() => hidden.Password = visible.Text); };
        Show(false); Count();
    }

    public bool IsShown => visible.Visibility == Visibility.Visible;

    /// <summary>A red frame, also while the field has the focus.</summary>
    public bool IsMarked { set => mark.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    private void Copy(Action copy)
    {
        if (copying) return;
        copying = true;
        try { copy(); } finally { copying = false; }
        Count();
        Changed?.Invoke();
    }

    private void Count() => counter.Text = words.Characters(Look(hidden, Core.MasterPassword.CountCharacters));

    public void Show(bool shown)
    {
        copying = true;
        try { visible.Text = shown ? hidden.Password : ""; } finally { copying = false; }
        visible.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        hidden.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
        eye.Data = Geometry.Parse(shown ? Crossed : Eye);
        string action = words.T(shown ? "Скрыть пароль" : "Показать пароль");
        show.ToolTip = action; AutomationProperties.SetName(show, action);
    }

    public new void Focus()
    {
        if (IsShown) { visible.Focus(); visible.CaretIndex = visible.Text.Length; } else hidden.Focus();
    }

    /// <summary>Another password in the field, already on the screen.</summary>
    public void Put(string password) { hidden.Password = password; Show(true); }

    public delegate T Reader<T>(ReadOnlySpan<char> password);

    /// <summary>Looks at the password without making a text of it that would stay in memory.</summary>
    public static T Look<T>(PasswordBox box, Reader<T> read)
    {
        using var secure = box.SecurePassword;
        var letters = new char[secure.Length];
        nint copy = Marshal.SecureStringToGlobalAllocUnicode(secure);
        try { Marshal.Copy(copy, letters, 0, letters.Length); return read(letters); }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(copy); Array.Clear(letters); }
    }
}
