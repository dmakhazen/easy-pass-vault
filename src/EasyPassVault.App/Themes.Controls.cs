using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace EasyPassVault.App;

// Menus, tooltips, lists, check boxes, sliders and scroll bars are drawn by WPF, which has names of its own for their colours. These
// names get our brushes. The names are those of PresentationFramework.Fluent.
internal static partial class Themes
{
    private static readonly (SolidColorBrush Paint, string[] Keys)[] ControlColors =
    [
        (Paint.Text, ["TextFillColorPrimaryBrush", "ContextMenuForeground", "MenuBarForeground", "ToolTipForeground", "ToolTipForegroundBrush", "ComboBoxForeground", "ComboBoxForegroundPointerOver", "ComboBoxForegroundPressed",
            "ComboBoxForegroundFocused", "ComboBoxForegroundFocusedPressed", "ComboBoxDropDownForeground", "ComboBoxItemForeground", "ComboBoxItemForegroundSelected", "CheckBoxForegroundUnchecked", "RadioButtonForeground", "WindowForeground", "ButtonForeground", "ButtonForegroundPointerOver",
            "ListBoxItemForeground", "TreeViewItemForeground", "TextControlForeground", "TextControlForegroundFocused", "TextControlForegroundPointerOver",
            "LabelForeground", "ExpanderHeaderForeground", "ToggleButtonForeground", "ListViewItemForeground", "ListBoxItemSelectedForegroundThemeBrush"]),
        (Paint.TextMuted, ["TextFillColorSecondaryBrush", "TextFillColorTertiaryBrush", "ComboBoxDropDownGlyphForeground", "ComboBoxDropDownGlyphForegroundFocused", "ComboBoxDropDownGlyphForegroundFocusedPressed",
            "ComboBoxEditableDropDownGlyphForeground", "ScrollBarButtonArrowForeground", "ButtonForegroundPressed",
            "TextControlPlaceholderForeground", "TextControlButtonForeground", "TextControlButtonForegroundPointerOver", "TextControlButtonForegroundPressed"]),
        (Paint.DisabledInk, ["TextFillColorDisabledBrush", "ComboBoxForegroundDisabled", "ComboBoxDropDownGlyphForegroundDisabled", "CheckBoxForegroundUncheckedDisabled", "CheckBoxCheckGlyphForegroundDisabled",
            "RadioButtonForegroundDisabled", "ButtonForegroundDisabled", "AccentTextFillColorDisabledBrush", "ControlStrongStrokeColorDisabledBrush", "CheckBoxCheckBackgroundStrokeUncheckedDisabled"]),
        (Paint.Popup, ["ContextMenuBackground", "FlyoutBackground", "ToolTipBackground", "ToolTipBackgroundBrush", "ComboBoxDropDownBackground", "SolidBackgroundFillColorTertiaryBrush", "SolidBackgroundFillColorBaseBrush", "SliderOuterThumbBackground"]),
        (Paint.PopupLine, ["ContextMenuBorderBrush", "FlyoutBorderBrush", "ToolTipBorderBrush", "ComboBoxDropDownBorderBrush", "SurfaceStrokeColorFlyoutBrush", "SurfaceStrokeColorDefaultBrush", "MenuPopupBrush"]),
        (Paint.Line, ["SeparatorBorderBrush", "DividerStrokeColorDefaultBrush", "ComboBoxBorderBrushDisabled", "ButtonBorderBrushDisabled"]),
        (Paint.MenuHover, ["SubtleFillColorSecondaryBrush", "FrameMenuItemBackgroundSelected", "SubtleFillColorTertiaryBrush", "MenuBarItemBackgroundPointerOver", "MenuBarItemBackgroundMousePointer", "MenuBarItemBackgroundSelected", "ComboBoxDropDownBackgroundPointerOver", "ComboBoxDropDownBackgroundPointerPressed",
            "ComboBoxFocusedDropDownBackgroundPointerPressed", "ComboBoxItemBackgroundSelected", "ListBoxItemUnselectedBackgroundPointerOverThemeBrush", "TextControlButtonBackgroundPointerOver", "TextControlButtonBackgroundPressed", "ScrollBarTrackFillPointerOver"]),
        (Paint.ControlPlain, ["ComboBoxBackground", "ComboBoxBackgroundPointerOver", "ComboBoxBackgroundPressed", "ControlFillColorDefaultBrush", "ControlFillColorSecondaryBrush", "ControlFillColorTertiaryBrush", "ControlFillColorInputActiveBrush"]),
        (Paint.Field, ["CheckBoxCheckBackgroundFillUnchecked", "CheckBoxCheckBackgroundFillUncheckedPointerOver", "CheckBoxCheckBackgroundFillUncheckedPressed", "RadioButtonOuterEllipseFill", "RadioButtonOuterEllipseFillPointerOver", "RadioButtonOuterEllipseFillPressed",
            "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused"]),
        (Paint.DisabledBack, ["ComboBoxBackgroundDisabled", "ControlFillColorDisabledBrush"]),
        (Paint.FieldLine, ["ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver", "ComboBoxBorderBrushPressed", "ControlStrongStrokeColorDefaultBrush", "CheckBoxCheckBackgroundStrokeUnchecked", "CheckBoxCheckBackgroundStrokeUncheckedPointerOver",
            "CheckBoxCheckBackgroundStrokeUncheckedPressed", "SliderTrackFill", "SliderTrackFillPointerOver", "SliderTickBarFill", "RadioButtonOuterEllipseStroke", "ControlStrongFillColorDefaultBrush",
            "RadioButtonOuterEllipseStrokePointerOver", "TextControlBorderBrush", "TextControlBorderBrushPointerOver"]),
        (Paint.ScrollThumb, ["ScrollBarThumbFill", "ThumbBackground"]),
        (Paint.Accent, ["AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush", "AccentFillColorSelectedTextBackgroundBrush", "ComboBoxItemPillFillBrush", "ComboBoxBorderBrushFocused",
            "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPressed",
            "SliderThumbBackground", "SliderThumbBackgroundPointerOver", "TextControlBorderBrushFocused",
            "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke", "RadioButtonCheckOuterEllipseCheckedFillPointerOver", "RadioButtonOuterEllipseCheckedStrokePointerOver", "RadioButtonCheckOuterEllipseCheckedFillPressed", "RadioButtonCheckOuterEllipseCheckedStrokePressed", "ProgressBarForeground", "ToggleButtonBackgroundChecked", "TreeViewItemSelectionIndicatorForeground", "ListViewItemPillFillBrush", "TextControlFocusedBorderBrush"]),
        (Paint.OnAccent, ["TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush", "CheckBoxCheckGlyphForeground", "CheckBoxCheckGlyphForegroundPressed", "TextOnAccentFillColorSelectedTextBrush",
            "RadioButtonCheckGlyphFill", "ToggleButtonForegroundChecked"]),
        (Paint.AccentInk, ["AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush", "FocusStrokeColorOuterBrush", "KeyboardFocusBorderColorBrush",
            "HyperlinkForeground", "HyperlinkForegroundPointerOver"]),
        (Paint.Surface, ["FocusStrokeColorInnerBrush", "WindowBackground", "ApplicationBackgroundBrush"])
    ];

    /// <summary>One more shared colour: of a brush of WPF that we replaced, with the value it had.</summary>
    private sealed record Replaced(Paint.Tint Tint, Color Usual, SolidColorBrush Paint);

    private static List<Replaced>? replaced;

    /// <summary>
    /// Puts brushes of ours in place of those of WPF, before the first window is made. In the default theme they have the colours that
    /// WPF gave them. A menu that is closed does not hear of changed resources, so the brushes stay and only their colours change.
    /// </summary>
    internal static void DressControls()
    {
        if (replaced is not null || Application.Current is not { } program) return;
        replaced = [];
        foreach (var (paint, keys) in ControlColors)
            foreach (string key in keys)
                switch (program.TryFindResource(key))
                {
                    case SolidColorBrush usual:
                        program.Resources[key] = Shared(new SolidColorBrush(), SolidColorBrush.ColorProperty, usual.Color, usual.Opacity, paint);
                        break;
                    case LinearGradientBrush usual: // The line of a list or of a field: a bit darker at the bottom. In other themes it is of one colour.
                        var own = usual.Clone();
                        foreach (var stop in own.GradientStops) Shared(stop, GradientStop.ColorProperty, stop.Color, 1, paint);
                        program.Resources[key] = own;
                        break;
                }
        PaintControls();

        // The colour of an item of a menu that is off cannot be replaced by its name: a trigger of a style is stronger.
        var item = new Style(typeof(MenuItem), program.TryFindResource(typeof(MenuItem)) as Style);
        item.Triggers.Add(new MultiDataTrigger
        {
            Conditions = { new Condition(new Binding(nameof(UIElement.IsEnabled)) { RelativeSource = RelativeSource.Self }, false), new Condition(new Binding(nameof(ThemeState.IsDefault)) { Source = ThemeState.Now }, false) },
            Setters = { new Setter(Control.ForegroundProperty, Paint.DisabledInk) }
        });
        program.Resources[typeof(MenuItem)] = item;

        T Shared<T>(T target, DependencyProperty property, Color usual, double opacity, SolidColorBrush paint) where T : DependencyObject
        {
            usual.A = (byte)Math.Round(usual.A * opacity);
            var tint = new Paint.Tint();
            BindingOperations.SetBinding(target, property, new Binding(nameof(Paint.Tint.Color)) { Source = tint });
            replaced!.Add(new(tint, usual, paint));
            return target;
        }
    }

    private static void PaintControls()
    {
        if (replaced is not null) foreach (var one in replaced) one.Tint.Color = IsDefault ? one.Usual : one.Paint.Color;
    }
}
