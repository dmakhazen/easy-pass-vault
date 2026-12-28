using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>The choice of the theme, a part of the window "Language and appearance". It acts at once.</summary>
internal partial class ThemePicker : UserControl
{
    private readonly List<RadioButton> choices = [];
    private bool setting;

    public event Action<string>? Chosen;

    public ThemePicker(string selected, Func<string, string> T)
    {
        InitializeComponent();
        Heading.Text = T("Тема");
        LightName.Text = T("Светлые");
        DarkName.Text = T("Тёмные");
        foreach (var theme in ThemeNames.All)
        {
            string name = theme.Id == ThemeNames.Default ? T(theme.Name) : theme.Name;
            var words = new DockPanel();
            var picture = Picture(theme.Id);
            DockPanel.SetDock(picture, Dock.Left);
            words.Children.Add(picture);
            words.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, LineHeight = 15, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, VerticalAlignment = VerticalAlignment.Center });
            var choice = new RadioButton { Tag = theme.Id, GroupName = "UiTheme", Style = (Style)FindResource("ThemeChoice"), Content = words };
            AutomationProperties.SetName(choice, name);
            choice.Checked += (_, _) => { if (!setting) Chosen?.Invoke(theme.Id); };
            (theme.IsDark ? Dark : Light).Children.Add(choice);
            choices.Add(choice);
        }
        setting = true;
        choices.First(choice => (string)choice.Tag == ThemeNames.Known(selected).Id).IsChecked = true;
        setting = false;
    }

    public string Selected => (string)choices.First(choice => choice.IsChecked == true).Tag;

    /// <summary>A window of the program in the colours of the theme, whatever the present one is.</summary>
    private static Border Picture(string theme)
    {
        Brush Ink(string name) { var brush = new SolidColorBrush(Themes.ColorOf(theme, name)); brush.Freeze(); return brush; }
        var grid = new Grid();
        grid.RowDefinitions.Add(new() { Height = new GridLength(8) }); grid.RowDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new() { Width = new GridLength(34, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new() { Width = new GridLength(66, GridUnitType.Star) });
        void Add(FrameworkElement part, int row, int column, int columns = 1) { Grid.SetRow(part, row); Grid.SetColumn(part, column); Grid.SetColumnSpan(part, columns); grid.Children.Add(part); }
        Border Bar(string name, double height, Thickness margin, double part = 1) => new() { Background = Ink(name), Height = height, CornerRadius = new CornerRadius(1), Margin = margin, Width = part == 1 ? double.NaN : 24 * part, HorizontalAlignment = part == 1 ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
        Add(new Border { Background = Ink(nameof(Paint.Surface)), BorderBrush = Ink(nameof(Paint.Line)), BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(3, 3, 0, 0) }, 0, 0, 2);
        var tree = new Border { Background = Ink(nameof(Paint.Panel)), BorderBrush = Ink(nameof(Paint.Line)), BorderThickness = new Thickness(0, 0, 1, 0), CornerRadius = new CornerRadius(0, 0, 0, 3), Child = Bar(nameof(Paint.PictureChosen), 5, new Thickness(2, 5, 2, 0)) };
        ((Border)tree.Child).VerticalAlignment = VerticalAlignment.Top;
        Add(tree, 1, 0);
        var text = new StackPanel { Margin = new Thickness(4, 4, 4, 0) };
        text.Children.Add(Bar(nameof(Paint.TextStrong), 3, new Thickness()));
        text.Children.Add(Bar(nameof(Paint.Accent), 6, new Thickness(0, 3, 0, 0), 0.7));
        Add(text, 1, 1);
        return new Border { Child = grid, Width = 50, Height = 34, Margin = new Thickness(0, 0, 9, 0), Background = Ink(nameof(Paint.Surface)), BorderBrush = Ink(nameof(Paint.CardLine)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
    }

    private void ChoicesKeyDown(object sender, KeyEventArgs e)
    {
        int step = e.Key switch { Key.Right or Key.Down => 1, Key.Left or Key.Up => -1, _ => 0 };
        if (step == 0 || Keyboard.FocusedElement is not RadioButton { Tag: string id }) return;
        e.Handled = true;
        Move(id, step);
    }

    /// <summary>The arrows go through all themes in a circle and choose each one, like in the list of fonts.</summary>
    internal void Move(string from, int step)
    {
        int index = choices.FindIndex(choice => (string)choice.Tag == from);
        var next = choices[(index + step + choices.Count) % choices.Count];
        next.IsChecked = true;
        next.Focus();
    }
}
