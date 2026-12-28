using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace EasyPassVault.App;

/// <summary>The languages as buttons in two columns, or in five where <see cref="Wide"/> is set and there is room for them.</summary>
public partial class LanguagePicker : UserControl
{
    private const double RoomForFive = 480, Gap = 6;
    private int columns;

    public LanguagePicker() => InitializeComponent();

    /// <summary>Five columns when they fit: the screen with the recent files.</summary>
    public bool Wide { get; set; }

    /// <summary>The number of the pressed language in the list given to <see cref="Show"/>.</summary>
    public event Action<int>? Picked;

    /// <param name="names">The languages by their own names, in the order of the buttons.</param>
    public void Show(string heading, IReadOnlyList<string> names, int chosen)
    {
        Heading.Text = heading;
        if (Buttons.Children.Count != names.Count)
        {
            Buttons.Children.Clear();
            for (int i = 0; i < names.Count; i++)
            {
                int index = i;
                var button = new ToggleButton { Content = names[i], Style = (Style)FindResource("StartLanguage") };
                if (Wide) button.FontSize = 13;
                AutomationProperties.SetName(button, names[i]);
                button.Click += (_, _) => Picked?.Invoke(index);
                Buttons.Children.Add(button);
            }
            columns = 0;
            Place(ActualWidth);
        }
        for (int i = 0; i < names.Count; i++) ((ToggleButton)Buttons.Children[i]).IsChecked = i == chosen;
    }

    private void PickerSizeChanged(object sender, SizeChangedEventArgs e) => Place(e.NewSize.Width);

    private void Place(double width)
    {
        int wanted = Wide && width >= RoomForFive ? 5 : 2;
        if (wanted == columns || Buttons.Children.Count == 0) return;
        columns = wanted;
        Buttons.ColumnDefinitions.Clear();
        Buttons.RowDefinitions.Clear();
        // "Bahasa Indonesia" is the longest and always in the last column: in the row of five the others give it some room.
        for (int i = 0; i < columns; i++)
            Buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = columns == 5 && i == 4 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < Buttons.Children.Count; i++)
        {
            int column = i % columns, row = i / columns;
            if (column == 0) Buttons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(Buttons.Children[i], column);
            Grid.SetRow(Buttons.Children[i], row);
            // Equal shares of the gap keep the buttons of the two columns equally wide.
            double share = Gap / columns;
            ((FrameworkElement)Buttons.Children[i]).Margin = columns == 5
                ? new Thickness(0, row == 0 ? 0 : Gap, column == 4 ? 0 : Gap, 0)
                : new Thickness(column * share, row == 0 ? 0 : Gap, (columns - 1 - column) * share, 0);
        }
    }
}
