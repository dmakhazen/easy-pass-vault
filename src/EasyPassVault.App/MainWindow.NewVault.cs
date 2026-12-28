using System.IO;
using System.Windows;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// "Create vault": where the file is kept and what it is called, then the master password. "Back" returns to the first window with
// its folder and name. Nothing is written until the password is given, and nothing that exists is replaced.
public partial class MainWindow
{
    // Fields, so the tests need no window on the screen, choose a folder of theirs and know the names of the folders.
    private Action<NewVaultWindow> showNewVault = window => window.ShowDialog();
    private Func<Window, string, string?> chooseVaultFolder = null!;
    private string documentsFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private Func<string, string[]> folderNames = FolderNames.Of;
    private string? keptPassword; // Only after the vault could not be made, until the window for it is open again.

    private void InitNewVault() => chooseVaultFolder = (over, folder) =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Выбрать другую папку") };
        if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
        return dialog.ShowDialog(over) == true ? dialog.FolderName : null;
    };

    private async void CreateClick(object sender, RoutedEventArgs e) => await CreateVault();

    private async Task CreateVault()
    {
        if (busy || session is not null) return;
        string folder = documentsFolder, name = NewVaultFolder.DefaultName;
        var problem = NewVaultProblem.None;
        try
        {
            while (true)
            {
                var place = new NewVaultWindow(this, T, folder, name, layout.VersionInFileName, PastFilesKept, problem, chooseVaultFolder, folderNames);
                showNewVault(place);
                if (!place.Accepted) return;
                (folder, name, problem) = (place.ChosenFolder, place.VaultName, NewVaultProblem.None);

                string? password = AskNewPassword(out bool back);
                if (back) continue;
                if (password is null) return;

                VaultSession? created = null;
                bool done = await Run(T("Сохраняю и шифрую…"), () =>
                {
                    // While the password was thought of, the folder may have gone and a file of that name may have come.
                    var now = NewVaultFolder.Read(folder);
                    problem = now.Check(name);
                    if (problem != NewVaultProblem.None) return;
                    try { created = VaultSession.Create(now.PathFor(name, layout.VersionInFileName), password); }
                    catch (UnauthorizedAccessException) { problem = NewVaultProblem.NoAccess; }
                    catch (DirectoryNotFoundException) { problem = NewVaultProblem.NoFolder; }
                });
                if (created is null)
                {
                    keptPassword = password;
                    if (done) Status.Text = T("Операция не выполнена.");
                    continue;
                }
                session = created;
                EnterWorkspace();
                introductionDue = true;
                Introduce();
                return;
            }
        }
        finally { keptPassword = null; }
    }

    private string? AskNewPassword(out bool back)
    {
        var window = new PromptWindow(this, T("Новое хранилище"), T("Придумайте главный пароль. Восстановить забытый пароль нельзя."), T, isSecret: true, confirm: true, words: PasswordWords, explain: OpenPasswordHelp);
        window.OfferBack(T("Назад"));
        if (keptPassword is { } typed) window.Put(typed);
        keptPassword = null; // From here on it lives in the fields, and they are cleared when the window is closed.
        string? password = Ask(window, secret: true);
        back = password is null && window.WentBack;
        return password;
    }
}
