using System.Windows;

namespace EasyPassVault.App;

// The explanation of the length of a master password: from the card of the start screen and from the window of a new vault.
public partial class MainWindow
{
    // A field, so the tests need no window.
    private Action<Window> showPasswordHelp = window => window.ShowDialog();

    private PasswordWords PasswordWords => new(T, UiCulture);

    private void AskAboutPassword()
    {
        if (busy) return;
        OpenPasswordHelp(T("Насколько надёжен мой пароль?"), this);
        FocusWelcomePassword(); // What was typed is still there.
    }

    private void OpenPasswordHelp(string question, Window over)
    {
        var window = new PasswordHelpWindow(PasswordWords, question, ActualWidth is > 0 and < 600, OpenAddress);
        if (over.IsLoaded) window.Owner = over; // Without a window on the screen nothing can belong to it.
        showPasswordHelp(window);
    }
}
