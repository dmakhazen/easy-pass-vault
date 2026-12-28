using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace EasyPassVault.App;

/// <summary>Words that are marked and things that are off, in every theme.</summary>
internal static class Marks
{
    /// <summary>Words found by a search on a yellow or an orange back.</summary>
    public static Run Found(string text, Brush? back = null) => new(text) { Background = back ?? Paint.Hit, Style = (Style)Application.Current.FindResource("MarkedWords") };

    /// <summary>
    /// Shows that something is off. The default theme makes it pale, as it always was: <paramref name="opacity"/>. In the others
    /// pale words could not be read, so the words and the drawings take the colours for that.
    /// </summary>
    public static void Off(UIElement element, bool off, double opacity)
    {
        element.Opacity = off && Themes.IsDefault ? opacity : 1;
        if (off && !Themes.IsDefault) Fade(element);

        static void Fade(DependencyObject part)
        {
            switch (part)
            {
                case Control: return; // It has a look of its own when it is off.
                case TextBlock block: block.Foreground = Paint.DisabledInk; break;
                case TextElement text: text.Foreground = Paint.DisabledInk; text.Background = null; break;
                case Border { Background: not null } box: box.Background = Paint.DisabledBack; box.BorderBrush = Paint.ChipLine; break;
                case Shape shape: if (shape.Stroke is not null) shape.Stroke = Paint.DisabledInk; if (shape.Fill is not null) shape.Fill = Paint.DisabledBack; break;
            }
            foreach (var child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>()) Fade(child);
        }
    }

    /// <summary>The shadow under a window inside the window.</summary>
    public static DropShadowEffect Shadow(double blur, double depth, double opacity)
    {
        var shadow = new DropShadowEffect { BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity };
        BindingOperations.SetBinding(shadow, DropShadowEffect.ColorProperty, new Binding(nameof(SolidColorBrush.Color)) { Source = Paint.Shadow });
        return shadow;
    }

    /// <summary>A part of a gradient that has a colour of the theme.</summary>
    public static GradientStop Stop(SolidColorBrush color, double at)
    {
        var stop = new GradientStop { Offset = at };
        BindingOperations.SetBinding(stop, GradientStop.ColorProperty, new Binding(nameof(SolidColorBrush.Color)) { Source = color });
        return stop;
    }

    /// <summary>The same for a button of the list of folders while a search is on: its words take the colour of the button.</summary>
    public static void Dim(Control button, bool dim)
    {
        button.Opacity = dim && Themes.IsDefault ? 0.55 : 1;
        if (dim && !Themes.IsDefault) button.Foreground = Paint.DisabledInk; else button.ClearValue(Control.ForegroundProperty);
    }
}
