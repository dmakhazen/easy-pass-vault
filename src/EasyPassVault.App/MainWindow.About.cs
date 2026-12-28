using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// "About": the version, the author, the license without a warranty, the source code of exactly this version (GPL 3, section 6) and
// the licenses of the libraries. All texts are inside the program, so they are there also without the files next to it.
public partial class MainWindow
{
    /// <param name="Name">A name that is the same in every language, or a text to translate.</param>
    /// <param name="Resource">The text inside the program: see EasyPassVault.App.csproj.</param>
    private sealed record LicenseText(string Name, string Resource, string? Detail = null);

    private static readonly LicenseText OwnLicense = new("GNU GPL 3", "LICENSE"), OwnName = new("Название и значок программы", "TRADEMARKS.md");
    private static readonly LicenseText[] OtherTexts =
    [
        new("Чужой код в программе и его лицензии", "THIRD_PARTY_NOTICES.md"),
        new("KeePassLib", "KeePassLib-LICENSE", "GNU GPL 2"),
        new("KeePassLib", "KeePassLib-CHANGES.md", "изменения"),
        new(".NET", "dotnet-LICENSE.txt", "MIT"),
        new(".NET", "dotnet-THIRD-PARTY-NOTICES.txt", "чужой код"),
        new("ASP.NET Core", "aspnetcore-THIRD-PARTY-NOTICES.txt", "чужой код"),
        new(".NET Library License", "dotnet-LIBRARY-LICENSE.txt")
    ];

    private LicenseText? aboutText;

    private void AboutClick(object sender, RoutedEventArgs e) { if (!busy && !UpdateOpen) ShowAbout(null); }

    internal static string ReadLicense(string name)
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("EasyPassVault.Texts." + name) ?? throw new InvalidOperationException("Missing in the program: " + name);
        return new StreamReader(stream).ReadToEnd();
    }

    private string NameOf(LicenseText text) => T(text.Name) + (text.Detail is null ? "" : " · " + T(text.Detail));

    private void ShowAbout(LicenseText? text)
    {
        aboutText = text;
        if (text is not null)
        {
            var words = new TextBox
            {
                Text = ReadLicense(text.Resource), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12.5, Margin = new Thickness(22, 18, 22, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(10, 8, 10, 8), Height = Math.Clamp(Root.ActualHeight - 210, 180, 470)
            };
            AutomationProperties.SetName(words, NameOf(text));
            Box(UpdateView.About, [], [Answer("Назад", "Plain", () => ShowAbout(null))], title: NameOf(text), width: 720, fixedBody: words);
            return;
        }

        var name = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock { Text = "Easy Pass Vault", FontSize = 18, FontWeight = FontWeights.SemiBold });
        name.Children.Add(Quiet(T("Версия {0}").Replace("{0}", AppVersionText)));
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new Image { Source = BrandIcon.Source, Width = 44, Height = 44 });
        head.Children.Add(name);

        var table = new Grid();
        table.ColumnDefinitions.Add(new() { Width = GridLength.Auto, MinWidth = 96 }); table.ColumnDefinitions.Add(new());
        void Line(string label, params UIElement[] parts)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var title = new TextBlock { Text = T(label), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = NowInk, Margin = new Thickness(0, row == 0 ? 0 : 10, 16, 0) };
            var values = new StackPanel { Margin = new Thickness(0, row == 0 ? 0 : 10, 0, 0) };
            foreach (var part in parts) values.Children.Add(part);
            Grid.SetRow(title, row); Grid.SetRow(values, row); Grid.SetColumn(values, 1);
            table.Children.Add(title); table.Children.Add(values);
        }
        TextBlock Plain(string text) => new() { Text = text, FontSize = 13.5, TextWrapping = TextWrapping.Wrap };
        Uri source = UpdateSource.GitHub.Source(appVersion);
        Line("Автор", Plain("dmakhazen"));
        Line("Лицензия", Plain(T("GNU GPL версии 3 или новее. Программа распространяется без каких-либо гарантий.")), Link(T("Текст лицензии"), null, () => ShowAbout(OwnLicense)), Link(NameOf(OwnName), null, () => ShowAbout(OwnName)));
        Line("Исходный код", Link(T("Исходный код версии {0} на GitHub").Replace("{0}", AppVersionText), source.AbsoluteUri, () => OpenAddress(source)));
        Line("Чужой код", [.. OtherTexts.Select(item => Link(NameOf(item), null, () => ShowAbout(item)))]);
        var body = new Border { Child = table, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 14, 0, 0), Margin = new Thickness(0, 16, 0, 0) };
        Box(UpdateView.About, [head, body], [Answer("Закрыть", "Primary", LeaveUpdate)], title: "О программе");
    }

    private Button Link(string text, string? hint, Action click)
    {
        var button = new Button { Style = (Style)FindResource("TextButton"), Foreground = NowInk, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = hint, Margin = new Thickness(0, 1, 0, 3),
            Content = new TextBlock { Text = text, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, TextDecorations = TextDecorations.Underline } };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }
}
