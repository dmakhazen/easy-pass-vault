using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace EasyPassVault.App;

/// <summary>
/// The window is laid out from left to right in Arabic too. A sentence with a file name, a number, a date or a full stop would be read
/// there in the wrong order, so a text with Arabic letters gets its own direction. It stays in the same place of the window.
/// </summary>
internal static class TextOrder
{
    private static readonly DependencyProperty TurnedProperty = DependencyProperty.RegisterAttached("Turned", typeof(bool), typeof(TextOrder));
    private static bool rightToLeft;
    private static FrameworkElement? root;

    // Menus, tooltips and other windows are not under the root; their texts tell about themselves when they get their place.
    static TextOrder() => EventManager.RegisterClassHandler(typeof(TextBlock), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) => Look((TextBlock)sender)));

    /// <summary>Called with every choice of the language. In the other languages nothing is looked at.</summary>
    public static void Use(bool isRightToLeft, Window window)
    {
        root ??= window.Content as FrameworkElement;
        if (isRightToLeft == rightToLeft || root is null) return;
        rightToLeft = isRightToLeft;
        // A text that takes a whole line keeps its size when its words change, so every layout is followed by a look.
        if (rightToLeft) root.LayoutUpdated += LookAtAll;
        else { root.LayoutUpdated -= LookAtAll; Walk(root); }
    }

    private static void LookAtAll(object? sender, EventArgs e) => Walk(root!);

    private static void Walk(DependencyObject parent)
    {
        if (parent is UIElement { Visibility: not Visibility.Visible } && rightToLeft) return; // It is laid out, and looked at, when it is shown.
        if (parent is TextBlock block) Look(block);
        for (int i = 0, count = VisualTreeHelper.GetChildrenCount(parent); i < count; i++) Walk(VisualTreeHelper.GetChild(parent, i));
    }

    /// <summary>A text put together from parts before its first layout, for example with a bold word, is not told by <see cref="TextBlock.Text"/>.</summary>
    private static string WordsOf(TextBlock block) => block.Text is { Length: > 0 } text ? text
        : LogicalTreeHelper.GetChildren(block).GetEnumerator().MoveNext() ? new TextRange(block.ContentStart, block.ContentEnd).Text : "";

    internal static void Look(TextBlock block)
    {
        bool turned = (bool)block.GetValue(TurnedProperty), wanted = rightToLeft && WordsOf(block).Any(letter => letter is >= '\u0600' and <= '\u06FF');
        if (wanted == turned) return;
        if (!turned && block.ReadLocalValue(FrameworkElement.FlowDirectionProperty) != DependencyProperty.UnsetValue) return; // Codes and keys have a direction of their own.
        block.SetValue(TurnedProperty, wanted);
        if (wanted) block.FlowDirection = FlowDirection.RightToLeft; else block.ClearValue(FrameworkElement.FlowDirectionProperty);
        // Left and right change places with the direction; the text must stay where it was.
        if (block.TextAlignment is TextAlignment.Left or TextAlignment.Right) block.TextAlignment = block.TextAlignment == TextAlignment.Left ? TextAlignment.Right : TextAlignment.Left;
    }
}
