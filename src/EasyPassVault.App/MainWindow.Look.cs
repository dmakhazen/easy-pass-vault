using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// "Language and appearance" (window-themes-2.html, window-fonts.html): the language, the theme, the font, the view of the window and
// the order of the list. Everything acts and is written at once, so there is nothing to apply. It also works without a vault.
public partial class MainWindow
{
    private Canvas lookOverlay = null!;
    private Border lookBox = null!;
    private StackPanel lookRows = null!;
    private ScrollViewer lookScroll = null!;
    private TextBlock lookTitle = null!;
    private Button lookClose = null!;
    private IInputElement? lookFocusBefore;

    private bool LookOpen => lookOverlay.Visibility == Visibility.Visible;

    private void InitLook()
    {
        Themes.Apply(layout.Theme);
        PaintWindow();
        Themes.Changed += Repaint;
        Closed += (_, _) => Themes.Changed -= Repaint;

        lookTitle = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        lookClose = new Button { Content = "×", Style = (Style)FindResource("Mini"), Width = 30, Height = 30, Padding = new Thickness(0), FontSize = 17 };
        lookClose.Click += (_, _) => CloseLook();
        DockPanel.SetDock(lookClose, Dock.Right);
        var head = new DockPanel();
        head.Children.Add(lookClose);
        head.Children.Add(lookTitle);
        var top = new Border { Child = head, Background = Paint.PanelHead, BorderBrush = Paint.Line, BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(9, 9, 0, 0), Padding = new Thickness(16, 6, 8, 6) };
        DockPanel.SetDock(top, Dock.Top);
        lookRows = new StackPanel();
        lookScroll = new ScrollViewer { Content = lookRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var page = new DockPanel();
        page.Children.Add(top);
        ScrollRoom.SetIsKept(lookScroll, true);
        page.Children.Add(lookScroll);
        lookBox = new Border { Child = page, Background = Paint.Surface, BorderBrush = Paint.PopupLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Effect = Marks.Shadow(34, 10, 0.24) };
        lookOverlay = new Canvas { Visibility = Visibility.Collapsed, Background = System.Windows.Media.Brushes.Transparent };
        KeyboardNavigation.SetTabNavigation(lookOverlay, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(lookOverlay, KeyboardNavigationMode.Cycle);
        lookOverlay.Children.Add(lookBox);
        lookOverlay.MouseDown += (_, e) => { if (ReferenceEquals(e.OriginalSource, lookOverlay)) { e.Handled = true; CloseLook(); } };
        lookOverlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || Keyboard.FocusedElement is ComboBoxItem or ComboBox { IsDropDownOpen: true }) return;
            e.Handled = true;
            CloseLook();
        };
        Root.Children.Insert(Root.Children.IndexOf(SettingsOverlay), lookOverlay);
        Root.SizeChanged += (_, _) => PlaceLook();
    }

    private void LookClick(object sender, RoutedEventArgs e)
    {
        if (busy || LookOpen || SettingsOpen || UpdateOpen || ImportOpen) return;
        CloseChanges(); CloseExpiry(); ShowCopyBox(false);
        lookFocusBefore = Keyboard.FocusedElement;
        lookOverlay.Visibility = Visibility.Visible;
        BuildLook();
        lookScroll.ScrollToTop();
        PlaceLook();
        lookClose.Focus();
    }

    private void CloseLook()
    {
        if (!LookOpen) return;
        lookOverlay.Visibility = Visibility.Collapsed;
        lookRows.Children.Clear();
        (lookFocusBefore ?? MenuButton).Focus();
        lookFocusBefore = null;
    }

    private void PlaceLook()
    {
        if (!LookOpen) return;
        double side = compact ? 3 : 18, top = compact ? HeaderBar.ActualHeight + 4 : HeaderBar.ActualHeight + 6;
        lookBox.Width = Math.Max(200, Math.Min(436, Root.ActualWidth - 2 * side));
        Canvas.SetLeft(lookBox, Math.Max(side, Root.ActualWidth - side - lookBox.Width));
        Canvas.SetTop(lookBox, top);
        lookBox.MaxHeight = Math.Max(200, Root.ActualHeight - top - 16);
    }

    /// <summary>After a change of the language as well: all words are here.</summary>
    private void BuildLook()
    {
        lookTitle.Text = T("Язык и внешний вид");
        AutomationProperties.SetName(lookBox, lookTitle.Text);
        lookClose.ToolTip = T("Закрыть");
        AutomationProperties.SetName(lookClose, T("Закрыть"));
        lookRows.Children.Clear();

        var languageName = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        languageName.Children.Add(new StartIcon { Data = (System.Windows.Media.Geometry)FindResource("GlobeIcon"), Fill = Paint.TextStrong, Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center });
        languageName.Children.Add(new TextBlock { Text = T("Язык"), FontSize = 13.5, Foreground = Paint.TextStrong, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        LookRow(languageName, LanguageBox());

        var themes = new ThemePicker(layout.Theme, T);
        themes.Chosen += SetTheme;
        LookBlock(themes);
        LookBlock(CreateFontPicker());

        LookRow(LookName("Вид окна"), Segments("look-view", "Вид окна", [true, false], compact, narrow => T(narrow ? "Компактно" : "Широко"), PickView));
        LookRow(LookName("Сортировка по умолчанию"), Segments("look-sort", "Сортировка по умолчанию", [ItemSort.NameAscending, ItemSort.ModifiedNewest], layout.DefaultItemSort, sort => T(sort == ItemSort.NameAscending ? "А→Я" : "По дате"), PickSort));
    }

    private TextBlock LookName(string text) => new() { Text = T(text), FontSize = 13.5, Foreground = Paint.TextStrong, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    private void LookRow(FrameworkElement name, FrameworkElement choice)
    {
        var row = new DockPanel();
        choice.VerticalAlignment = VerticalAlignment.Center;
        choice.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(choice, Dock.Right);
        row.Children.Add(choice);
        row.Children.Add(name);
        LookBlock(row, 8);
    }

    private void LookBlock(UIElement block, double top = 10) => lookRows.Children.Add(new Border { Child = block, BorderBrush = Paint.LineSoft, BorderThickness = new Thickness(0, lookRows.Children.Count == 0 ? 0 : 1, 0, 0), Padding = new Thickness(compact ? 8 : 16, top, compact ? 0 : 2, 8) }); // Beside them is the place of the scroll bar.

    private ComboBox LanguageBox()
    {
        var box = new ComboBox { Tag = "look-language", MinWidth = 150, ItemsSource = Languages.Select(item => item.Name).ToArray(), SelectedIndex = language };
        AutomationProperties.SetName(box, T("Язык"));
        void Pick() { if (box.SelectedIndex >= 0 && box.SelectedIndex != language) PickLanguage(box.SelectedIndex); }
        // While the list is open the choice is not made yet, and the row must not be built again under it.
        box.SelectionChanged += (_, _) => { if (!box.IsDropDownOpen) Pick(); };
        box.DropDownClosed += (_, _) => Pick();
        return box;
    }

    // ----- The choices: each acts and is written at once -----

    private void Remember(WindowLayout changed) { layout = changed; WindowLayoutStore.Save(layoutPath, layout); }

    private void PickLanguage(int index)
    {
        Remember(layout with { Language = Languages[index].Culture });
        SetLanguage(index);
        if (LookOpen) { BuildLook(); FindTagged(lookRows, "look-language")?.Focus(); }
    }

    private void SetTheme(string id)
    {
        Remember(layout with { Theme = ThemeNames.Known(id).Id });
        Themes.Apply(id);
    }

    private void PickView(bool narrow)
    {
        SetCompact(narrow);
        Remember(layout with { Compact = compact });
        if (LookOpen) { BuildLook(); PlaceLook(); FindTagged(lookRows, "look-view" + (narrow ? "0" : "1"))?.Focus(); }
    }

    private void PickSort(ItemSort sort)
    {
        Remember(layout with { DefaultItemSort = sort });
        itemSort = sort;
        ApplySortTexts();
        if (session is not null) RefreshLists();
        if (LookOpen) { BuildLook(); FindTagged(lookRows, "look-sort" + (sort == ItemSort.NameAscending ? "0" : "1"))?.Focus(); }
    }

    /// <summary>What has no colour of its own takes it from the window: in the default theme from the style of WPF, as before.</summary>
    private void PaintWindow()
    {
        if (Themes.IsDefault) { ClearValue(ForegroundProperty); ClearValue(BackgroundProperty); }
        else { Foreground = Paint.Text; Background = Paint.Surface; }
    }

    /// <summary>The shared brushes have changed by themselves. Here is only what chooses its look by the theme when it is built.</summary>
    private void Repaint()
    {
        PaintWindow();
        oldHeaderBrush.BeginAnimation(System.Windows.Media.SolidColorBrush.ColorProperty, null);
        oldHeaderBrush.Color = OldHeaderColor;
        UpdateFolderLook();
        if (session is not null) RefreshLists();
        Dispatcher.BeginInvoke(() => markupView?.Update(), DispatcherPriority.Loaded);
    }
}
