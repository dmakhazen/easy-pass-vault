using System.Windows;

namespace EasyPassVault.App;

/// <summary>
/// The place for a vertical scroll bar beside the content (window-scroll.html, 1): 14 pixels, see App.xaml. Usually it is taken only
/// while there is something to scroll. Where a list grows and shrinks before the eyes of the user it is kept all the time, so nothing moves.
/// </summary>
public static class ScrollRoom
{
    /// <summary>For the scroll area itself, or for a list, a tree or a field that has one inside.</summary>
    public static readonly DependencyProperty IsKeptProperty = DependencyProperty.RegisterAttached("IsKept", typeof(bool), typeof(ScrollRoom), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetIsKept(DependencyObject element) => (bool)element.GetValue(IsKeptProperty);
    public static void SetIsKept(DependencyObject element, bool value) => element.SetValue(IsKeptProperty, value);
}
