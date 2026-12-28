using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>
/// The choice of the font (window-fonts.html), a part of the window "Language and appearance". Every name is written in its own
/// font, letters that are easy to mix up are below in the chosen one. A choice acts at once: see <see cref="MainWindow.CreateFontPicker"/>.
/// </summary>
internal partial class FontPicker : UserControl
{
    private const string Letters = "0Oo 1lI 5S 8B";
    private bool setting;

    public event Action<string>? Chosen;

    public FontPicker(string selected, Func<string, string> T)
    {
        InitializeComponent();
        Heading.Text = T("Шрифт");
        SimilarName.Text = T("Похожие знаки");
        AutomationProperties.SetName(Choices, Heading.Text);
        foreach (string name in FontNames.All)
        {
            var choice = new RadioButton
            {
                Tag = name, Style = (Style)FindResource("FontChoice"), Margin = new Thickness(2.5), GroupName = "UiFont", FontFamily = UiFonts.Of(name),
                Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis }
            };
            if (name == "JetBrains Mono") choice.FontSize = 13; // The widest one.
            AutomationProperties.SetName(choice, name);
            choice.Checked += (_, _) => { if (!setting) Chosen?.Invoke(name); };
            Choices.Children.Add(choice);
        }
        // A little apart, so the letters are compared one by one.
        foreach (char letter in Letters) Similar.Children.Add(new TextBlock { Text = letter.ToString(), FontSize = 17, Margin = new Thickness(0, 0, 1, 0) });
        AutomationProperties.SetName(Similar, Letters);
        Select(selected);
    }

    public string Selected => (string)Choices.Children.OfType<RadioButton>().First(choice => choice.IsChecked == true).Tag;

    /// <summary>Shows the font that is in use. Nothing is chosen by this.</summary>
    public void Select(string name)
    {
        setting = true;
        Choices.Children.OfType<RadioButton>().First(choice => (string)choice.Tag == FontNames.Known(name)).IsChecked = true;
        setting = false;
    }

    private void ChoicesKeyDown(object sender, KeyEventArgs e)
    {
        int step = e.Key switch { Key.Right or Key.Down => 1, Key.Left or Key.Up => -1, _ => 0 };
        if (step == 0 || Keyboard.FocusedElement is not RadioButton { Tag: string name }) return;
        e.Handled = true;
        Move(name, step);
    }

    /// <summary>The arrows go through all fonts in a circle and choose each one, like in any group of radio buttons.</summary>
    internal void Move(string from, int step)
    {
        var next = (RadioButton)Choices.Children[(Array.IndexOf(FontNames.All, from) + step + FontNames.All.Length) % FontNames.All.Length];
        next.IsChecked = true;
        next.Focus();
    }
}
