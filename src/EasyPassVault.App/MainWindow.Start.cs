using System.Windows;
using System.Windows.Automation;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The parts both start screens share: the languages and the link to the source code (window-start-language.html, 1;
// window-start-github.html, 8 and 11). The first screen itself is FirstStartView, the one with recent files is MainWindow.Welcome.cs.
public partial class MainWindow
{
    // The order of the buttons: English first, then as in the settings.
    private static readonly int[] StartLanguages = Enumerable.Range(0, Languages.Length).OrderBy(index => index switch { 1 => -1, _ => index }).ToArray();

    private void InitStart()
    {
        WelcomeIntro.LanguagePicked += PickStartLanguage;
        WelcomeIntro.LinkPressed += OpenLink;
        WelcomeLanguages.Picked += PickStartLanguage;
    }

    private void UpdateStartTexts()
    {
        string[] names = StartLanguages.Select(index => Languages[index].Name).ToArray();
        int chosen = Array.IndexOf(StartLanguages, language);
        WelcomeIntro.Show(T, names, chosen);
        WelcomeLanguages.Show(T("Язык"), names, chosen);
        SourceLink.Content = T("Исходный код на GitHub");
        SourceLink.ToolTip = StartLinks.SourceShown;
        AutomationProperties.SetName(SourceLink, T("Исходный код на GitHub"));
    }

    /// <summary>The screen changes at once, and the choice is written at once: the program may be closed without opening a vault.</summary>
    private void PickStartLanguage(int button)
    {
        int index = StartLanguages[button];
        if (busy || index == language) { UpdateStartTexts(); return; } // A click on the chosen button must not uncheck it.
        PickLanguage(index);
    }

    private void SourceLinkClick(object sender, RoutedEventArgs e) => OpenLink(StartLinks.Source);

    /// <summary>The page opens in the browser of the user; the program itself sends nothing.</summary>
    private void OpenLink(string address) => OpenSite(new Uri(address));
}
