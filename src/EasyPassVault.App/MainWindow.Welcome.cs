using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// Start screen with the recently opened vault files (IdeaWelcome.dc.html) and the list of versions of the open
// vault (IdeaVersions.dc.html). Of a vault only its full path, the time it was opened and its version number are remembered.
public partial class MainWindow
{
    private sealed record RecentRow(string Path, string Name, string Info, string Warning, Brush NameBrush, Brush WarningBrush) { public override string ToString() => Join(Name, Info, Warning); }

    private static readonly Brush MissingBrush = Paint.TextMissing;
    private static readonly Brush WarningBrush = Paint.WarnInk;
    private static readonly Brush TextBrush = Paint.Text;

    /// <summary>The file shown in the start card. Null means the most recently opened one.</summary>
    private string? welcomePath;

    // A field, so the tests can replace it: a test must not start Explorer.
    private Action<string> showInExplorer = path =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();

    private string? WelcomeCardPath => welcomePath ?? layout.RecentVaults.FirstOrDefault()?.Path;

    /// <summary>Puts the vault file first in the recent list and writes the settings file at once.</summary>
    private void RememberRecent(VaultSession vault)
    {
        layout = layout with { RecentVaults = layout.RecentVaults.Touch(vault.FilePath, DateTime.UtcNow, vault.Version) };
        WindowLayoutStore.Save(layoutPath, layout);
    }

    /// <summary>
    /// After a save: notes the new version. A new file takes the place of the previous one in the list, otherwise a few
    /// saves would push all the other vaults out of it. A file that stays for good, in another folder, stays in the list too.
    /// </summary>
    private void RememberSaved(string previousPath, VaultSession vault, bool keepPrevious)
    {
        layout = layout with { RecentVaults = RecentVaultList.Same(previousPath, vault.FilePath)
            ? layout.RecentVaults.WithVersion(vault.FilePath, vault.Version)
            : (keepPrevious ? layout.RecentVaults : layout.RecentVaults.Remove(previousPath)).Touch(vault.FilePath, DateTime.UtcNow, vault.Version) };
        WindowLayoutStore.Save(layoutPath, layout);
    }

    private (bool Exists, string? Newer) Inspect(string path)
    {
        try
        {
            if (!File.Exists(path)) return (VaultSession.IsKeptElsewhere(path), null); // It opens: its contents have another name.
            // The number inside a closed file cannot be read. It is the one seen when the file was open here, or the one
            // of its name; without both nothing is said here, opening the vault tells for sure.
            int known = Math.Max(VaultVersions.Parse(path).Number, layout.RecentVaults.FirstOrDefault(item => RecentVaultList.Same(item.Path, path))?.Version ?? 0);
            return (true, known == 0 ? null : VaultVersions.FindNewer(path, known));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (File.Exists(path), null);
        }
    }

    private string OpenedText(string path) =>
        layout.RecentVaults.FirstOrDefault(item => RecentVaultList.Same(item.Path, path)) is { } recent
            ? T("открыт {0}").Replace("{0}", recent.OpenedUtc.ToLocalTime().ToString("g", UiCulture)) : "";

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrEmpty(part)));

    /// <summary>Without recent files: the first start screen. Otherwise the card of the last (or chosen) file and the other recent ones.</summary>
    private void UpdateWelcome()
    {
        string? card = WelcomeCardPath;
        bool hasCard = card is not null;
        UpdateStartTexts();
        WelcomeIntro.Visibility = hasCard ? Visibility.Collapsed : Visibility.Visible;
        WelcomeRecent.Visibility = hasCard ? Visibility.Visible : Visibility.Collapsed;
        WelcomeOpenButton.Content = T("Открыть другой файл");
        WelcomeCreateButton.Content = T("Создать хранилище");
        RecentQuestion.Content = MasterPasswordView.Question(T("Насколько надёжен мой пароль?"), _ => AskAboutPassword());
        if (card is null)
        {
            OtherRecentList.ItemsSource = null;
            ShowClosedByTime();
            return;
        }

        var (exists, newer) = Inspect(card);
        int number = VaultVersions.Parse(card).Number;
        RecentName.Text = Path.GetFileName(card);
        RecentName.Foreground = exists ? TextBrush : MissingBrush;
        RecentName.ToolTip = RecentInfo.ToolTip = card;
        // The folder goes last: a long path is cut at the end, the time and the marks stay visible.
        RecentInfo.Text = Join(!exists ? T("файл не найден") : !File.Exists(card) ? T(VaultSession.HasUnfinishedSave(card) ? "сохранение прервалось" : "файл не найден") : newer is not null ? T("есть версия новее") : number > 0 ? T("самая новая") : null,
            OpenedText(card), Path.GetDirectoryName(card));
        RecentInfo.Foreground = !exists ? MissingBrush : newer is not null || !File.Exists(card) ? WarningBrush : (Brush)FindResource("Secondary");
        RecentCard.BorderBrush = exists ? (Brush)FindResource("Green") : Paint.Line;
        RecentLatestBadge.Visibility = exists && layout.RecentVaults.FirstOrDefault() is { } last && RecentVaultList.Same(last.Path, card)
            ? Visibility.Visible : Visibility.Collapsed;
        RecentPasswordRow.Visibility = exists ? Visibility.Visible : Visibility.Collapsed;
        RecentRemoveButton.Visibility = !File.Exists(card) && !VaultSession.HasUnfinishedSave(card) && layout.RecentVaults.Contains(card) ? Visibility.Visible : Visibility.Collapsed;
        if (!exists) RecentPassword.Clear();

        var others = layout.RecentVaults.Where(item => !RecentVaultList.Same(item.Path, card)).Select(item =>
        {
            var (otherExists, otherNewer) = Inspect(item.Path);
            return new RecentRow(item.Path, Path.GetFileName(item.Path), Join(OpenedText(item.Path), Path.GetDirectoryName(item.Path)),
                !otherExists ? T("файл не найден") : !File.Exists(item.Path) ? T(VaultSession.HasUnfinishedSave(item.Path) ? "сохранение прервалось" : "файл не найден") : otherNewer is not null ? T("есть версия новее") : "",
                otherExists ? TextBrush : MissingBrush, otherExists ? WarningBrush : MissingBrush);
        }).ToList();
        OtherRecentList.ItemsSource = others;
        WelcomeButtons.Margin = new Thickness(-4, others.Count > 0 ? 2 : 8, -4, 0); // A row above has a gap of its own.
        OtherRecentTitle.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowClosedByTime();
    }

    private void FocusWelcomePassword()
    {
        if (session is null && !UpdateOpen && RecentPasswordRow.Visibility == Visibility.Visible && WelcomeRecent.Visibility == Visibility.Visible)
            Dispatcher.BeginInvoke(() => RecentPassword.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OtherRecentClick(object sender, RoutedEventArgs e)
    {
        if (busy || sender is not FrameworkElement { DataContext: RecentRow row }) return;
        welcomePath = row.Path;
        RecentPassword.Clear();
        UpdateWelcome();
        FocusWelcomePassword();
    }

    private void RecentRemoveClick(object sender, RoutedEventArgs e)
    {
        if (busy || WelcomeCardPath is not { } card) return;
        layout = layout with { RecentVaults = layout.RecentVaults.Remove(card) };
        WindowLayoutStore.Save(layoutPath, layout);
        welcomePath = null;
        UpdateWelcome();
    }

    private void RecentPasswordChanged(object sender, RoutedEventArgs e) =>
        RecentPasswordHint.Visibility = RecentPassword.SecurePassword.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private async void RecentPasswordKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        await OpenRecent();
    }

    private async void RecentOpenClick(object sender, RoutedEventArgs e) => await OpenRecent();

    /// <summary>Opens the file of the start card with the typed password. The field is cleared before the attempt.</summary>
    private async Task<bool> OpenRecent()
    {
        if (busy || session is not null || WelcomeCardPath is not { } path) return false;
        string password = RecentPassword.Password;
        RecentPassword.Clear();
        if (password.Length == 0)
        {
            Status.Text = T("Введите главный пароль");
            FocusWelcomePassword();
            return false;
        }
        if (hiddenVault is not null) return await ResumeVault(password);
        if (await OpenVault(path, password)) return true;
        UpdateWelcome();
        FocusWelcomePassword();
        return false;
    }

    // A field, so the tests can look at the window without showing it.
    private Func<Window, bool> showVersionsWindow = null!;

    private async void VersionsClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { } vault) return;
        var window = CreateVersionsWindow(vault);
        if (window is null) return;
        if (!showVersionsWindow(window) || window.ChosenPath is not { } chosen) return;
        await OpenOtherVersion(chosen);
    }

    private VersionsWindow? CreateVersionsWindow(VaultSession vault)
    {
        IReadOnlyList<VaultVersions.VersionFile> files;
        string? next = null;
        try
        {
            files = VaultVersions.List(vault.FilePath, vault.Version);
            // The name after the next save. With the setting off, saving creates no files.
            if (layout.VersionInFileName)
                next = VaultVersions.PathFor(Path.GetDirectoryName(vault.FilePath)!, VaultVersions.Parse(vault.FilePath).BaseName,
                    VaultVersions.Next(Math.Max(vault.Version, vault.KnownVersion), VaultVersions.LatestNumber(vault.FilePath)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultException or OverflowException)
        {
            ShowError(T("Операция не выполнена. Проверьте доступ к файлу, свободное место и доступность носителя. Исходное хранилище не перезаписывалось после ошибки чтения."));
            return null;
        }
        return new VersionsWindow(vault.FilePath, files, next, T, UiCulture, path =>
        {
            try { showInExplorer(path); return true; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            { return false; }
        });
    }

    /// <summary>
    /// Another version was chosen: close the open vault (with the usual question about unsaved changes) and show
    /// the start screen with that file in the card. The master password is typed again, never reused.
    /// </summary>
    private async Task<bool> OpenOtherVersion(string path)
    {
        if (!await LockVault()) return false;
        welcomePath = Path.GetFullPath(path);
        RecentPassword.Clear();
        UpdateWelcome();
        FocusWelcomePassword();
        return true;
    }
}
