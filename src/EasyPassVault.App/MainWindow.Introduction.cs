using System.Windows;
using System.Windows.Input;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The first opening of a vault (window-onboarding-final.html). It is shown once for each vault on this computer, the mark is in the
// settings of the program: the file of the vault is not touched. It comes after every other question.
public partial class MainWindow
{
    // Fields, so the tests can leave it out where it is not looked at, and need not wait for the pictures.
    private bool introduces = true;
    private Func<bool> picturesMove = () => SystemParameters.ClientAreaAnimation;

    private bool introductionDue; // The present file of a vault was opened or made just now, not a former version of it.
    private IntroductionView? introduction;
    private IInputElement? introductionFocusBefore;

    private bool IntroductionOpen => introduction is not null;

    private void Introduce()
    {
        if (!introductionDue || UpdateOpen || AskOpen || SaveFailureOpen) return;
        introductionDue = false;
        // What cannot be saved, a former file and a copy opened instead of a damaged file are not the vault itself.
        if (!introduces || session is not { IsViewOnly: false, DamagedMain: null, IsKeptOriginal: false } vault) return;
        string number = vault.Folders[0].Id;
        if (layout.IsIntroduced(number)) return;
        CloseLook(); CloseChanges(); CloseExpiry(); ShowCopyBox(false);
        introductionFocusBefore = Keyboard.FocusedElement;
        introduction = new IntroductionView(Introduction.For(layout, vault.Features), T, picturesMove);
        introduction.Left += CloseIntroduction;
        IntroductionLayer.Children.Add(introduction);
        IntroductionLayer.Visibility = Visibility.Visible;
        introduction.FocusNext();
        // Shown is shown: neither "Skip" nor closing the program makes it come again. If the settings cannot be written, it does.
        layout = layout.WithIntroduced(number);
        WindowLayoutStore.Save(layoutPath, layout);
    }

    private void CloseIntroduction()
    {
        introductionDue = false;
        if (introduction is null) return;
        introduction = null;
        IntroductionLayer.Visibility = Visibility.Collapsed;
        IntroductionLayer.Children.Clear();
        if (introductionFocusBefore is not UIElement { IsVisible: true } before || !before.Focus()) MenuButton.Focus();
        introductionFocusBefore = null;
    }

    /// <summary>The arrows and Esc. True when the key did something.</summary>
    private bool IntroductionKey(KeyEventArgs e)
    {
        if (introduction is not { } shown || Keyboard.Modifiers != ModifierKeys.None) return false;
        switch (e.Key)
        {
            case Key.Right: shown.Go(1); break; // On the last step it does nothing: only "Done" closes the window.
            case Key.Left: shown.Go(-1); break;
            case Key.Escape: CloseIntroduction(); break;
            case Key.Enter when e.IsRepeat: break; // The key that sent the password may still be held down.
            default: return false;
        }
        e.Handled = true;
        return true;
    }
}
