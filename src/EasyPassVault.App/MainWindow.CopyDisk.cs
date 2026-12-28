using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The copy on another disk (window-copy-missing.html). It is written in the background after the vault itself is saved, from the
// encrypted bytes that were already checked. Whatever happens to it, the vault is saved and the window does not wait.
public partial class MainWindow
{
    /// <summary>One attempt. A later save cancels it and starts another one.</summary>
    private sealed class CopyRun(string vault, string folder) { public string Vault { get; set; } = vault; public string Folder { get; } = folder; }

    private CopyRun? copyRun;
    private CancellationTokenSource? copyCancel;
    private Task copyTask = Task.CompletedTask;
    private bool copying, lookingForDisk;
    private CopyProblem? copyProblem; // Why the last attempt did not work; null while nothing is wrong.
    private string copyCheckedAt = "";
    private DispatcherTimer copyTimer = null!;
    private Func<AtomicVaultFile> copyWriter = static () => new(); // A field, so the tests can break the disk.

    private bool CopyBoxOpen => CopyBox.Visibility == Visibility.Visible;
    private string? ActiveCopyFolder => layout.KeepCopy ? layout.CopyFolder : null;
    private VaultCopy? CurrentCopy => session is { IsViewOnly: false } vault && ActiveCopyFolder is { } folder ? layout.Copies.Find(vault.FilePath, folder) : null;
    private bool CopyIsWritten => CurrentCopy is { Hash.Length: > 0 } copy && copy.Hash == session!.Image.Hash;

    private void InitCopy()
    {
        // The disk is looked for only while a copy is owed; the vault may be closed meanwhile, then it waits for the next opening.
        copyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        copyTimer.Tick += (_, _) => _ = LookForDisk();
    }

    /// <param name="older">See <see cref="VaultCopying.IsOlder"/>, asked before the save.</param>
    private VaultCopyList CopiesAfterSave(string previous, string path, int previousVersion, bool moved, bool older)
    {
        if (moved && copyRun is { } run && RecentVaultList.Same(run.Vault, previous)) run.Vault = path;
        return VaultCopying.AfterSave(layout.Copies, previous, path, previousVersion, ActiveCopyFolder, moved, older);
    }

    /// <summary>The vault was opened: the copy that could not be written before is written now, without a window.</summary>
    private void WriteOwedCopy()
    {
        if (session is { } vault && VaultCopying.IsOwed(CurrentCopy, vault.Image)) _ = WriteCopy(vault, announce: false);
    }

    private Task WriteCopy(VaultSession vault, bool announce, string leftover = "")
    {
        if (vault.IsViewOnly || CurrentCopy is not { Owed: true } copy) return Task.CompletedTask;
        copyCancel?.Cancel();
        copyTimer.Stop();
        var run = copyRun = new CopyRun(vault.FilePath, copy.Folder);
        var cancel = copyCancel = new CancellationTokenSource();
        copying = true;
        copyProblem = null;
        var task = copyTask = WriteCopy(run, vault.Image, copyTask, cancel.Token, announce, leftover);
        UpdateStatusLine();
        if (CopyBoxOpen) ShowCopyBox(true);
        return task;
    }

    private async Task WriteCopy(CopyRun run, VaultImage image, Task before, CancellationToken cancel, bool announce, string leftover)
    {
        await before; // Never throws. Two copies at once would write the same file.
        VaultCopy? written = null;
        Exception? failure = null;
        var problem = CopyProblem.Other;
        if (!cancel.IsCancellationRequested && layout.Copies.Find(run.Vault, run.Folder) is { } last)
        {
            var writer = copyWriter();
            await Task.Run(() =>
            {
                try { written = VaultCopying.Write(last, image, cancel, writer); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { failure = ex; problem = VaultCopying.ProblemOf(ex, run.Folder); }
            });
        }
        bool latest = ReferenceEquals(run, copyRun);
        if (written is not null)
        {
            // The vault may have been saved again meanwhile: this file is then the former copy, and a new one is still owed.
            layout = layout with { Copies = layout.Copies.With(written with { Vault = run.Vault, Owed = !latest }) };
            WindowLayoutStore.Save(layoutPath, layout);
        }
        if (!latest) return;
        copying = false;
        if (session is not { } vault || !RecentVaultList.Same(vault.FilePath, run.Vault) || !RecentVaultList.Same(ActiveCopyFolder, run.Folder)) return;
        copyProblem = failure is null ? null : problem;
        if (copyProblem is not null) copyTimer.Start();
        if (announce && (written is not null || failure is not null))
            Status.Text = (written is not null ? WithNumber(T("Хранилище {0} сохранено, копия записана"), NumberOf(vault, image.Version))
                : WithNumber(T("Хранилище {0} сохранено. Копия не записана: {1}"), NumberOf(vault, image.Version)).Replace("{1}", ProblemText(run.Folder))) + leftover;
        UpdateStatusLine();
        // A copy that is written needs no window; one that is open tells the news.
        ShowCopyBox(CopyBoxOpen || announce && failure is not null);
        RefreshSettings();
    }

    private async Task LookForDisk()
    {
        if (lookingForDisk || copying || copyProblem is not (CopyProblem.DriveMissing or CopyProblem.FolderMissing) || ActiveCopyFolder is not { } folder) return;
        lookingForDisk = true;
        bool found;
        try { found = await Task.Run(() => System.IO.Directory.Exists(folder)); } // A network folder may answer after many seconds.
        finally { lookingForDisk = false; }
        if (found && !copying && session is { } vault && copyProblem is not null && RecentVaultList.Same(folder, ActiveCopyFolder)) await WriteCopy(vault, announce: true);
    }

    /// <summary>The program closes: a small copy is finished, a slow one is given up and is written at the next opening.</summary>
    private async Task FinishCopy()
    {
        if (!copying) return;
        busy = true;
        ShowBusy(T("Дописывается копия хранилища"));
        await Task.WhenAny(copyTask, Task.Delay(TimeSpan.FromSeconds(5)));
        copyCancel?.Cancel();
        await Task.WhenAny(copyTask, Task.Delay(TimeSpan.FromSeconds(1)));
        busy = false;
        ShowBusy(null);
    }

    /// <summary>The vault is closed. A copy that is being written goes on.</summary>
    private void ClearCopy()
    {
        copyTimer.Stop();
        copyProblem = null;
        ShowCopyBox(false);
    }

    // ----- Words -----

    /// <summary>For the line under the name of the vault; null when there is nothing to tell about a copy.</summary>
    private string? CopyLabel()
    {
        if (session is null || CurrentCopy is not { } copy) return null;
        string text = CopyIsWritten ? "копия {0} записана" : copying ? "копия {0} записывается" : copy.Owed ? "нет копии {0}" : "";
        return text.Length == 0 ? null : WithNumber(T(text), NumberOf(session));
    }

    private string ProblemText(string folder) => copyProblem switch
    {
        CopyProblem.DriveMissing => VaultCopying.IsNetwork(folder) ? T("сетевая папка недоступна") : T("диск {0} не найден").Replace("{0}", DriveLetter(folder)),
        CopyProblem.FolderMissing => T("папка не найдена"),
        CopyProblem.DiskFull => VaultCopying.IsNetwork(folder) ? T("в сетевой папке нет места") : T("на диске {0} нет места").Replace("{0}", DriveLetter(folder)),
        CopyProblem.AccessDenied => T("нет доступа к папке"),
        CopyProblem.Busy => T("файл копии занят другой программой"),
        _ => T("файл не записался или не прошёл проверку")
    };

    // ----- The small window -----

    private void ShowCopyBox(bool shown)
    {
        bool open = shown && session is not null && !SettingsOpen && PendingCount == 0 && CurrentCopy is not null;
        if (!open)
        {
            if (!CopyBoxOpen) return;
            CopyBox.Visibility = Visibility.Collapsed;
            CopyRows.Children.Clear();
            copyCheckedAt = "";
            UpdateStatusLine();
            return;
        }
        var vault = session!;
        var copy = CurrentCopy!;
        bool written = CopyIsWritten;
        string number = NumberOf(vault);
        CopyTitle.Text = T(written ? "Хранилище и копия записаны" : copying ? "Хранилище сохранено, копия записывается" : "Хранилище сохранено, копия не записана");
        CopyRows.Children.Clear();
        CopyRow("✓", T("Хранилище"), new Run(WithNumber(T("{0}, сохранено и проверено"), number)));
        string place = T("папка {0}").Replace("{0}", copy.Folder);
        if (written) CopyRow("✓", T("Копия"), new Run(WithNumber(T("{0}, записана и проверена, {1}"), number).Replace("{1}", System.IO.Path.Combine(copy.Folder, copy.Name))));
        else if (copying) CopyRow("…", T("Копия"), new Run(place));
        else CopyRow("!", T("Копия"), new Run(ProblemText(copy.Folder)) { FontWeight = FontWeights.SemiBold, Foreground = WarningBrush }, new Run(", " + place));
        if (!written && copy.Name.Length > 0)
            CopyRow("", T("Последняя"), new Run(!vault.Features.Versions ? When(copy.WrittenUtc) : T("{0} от {1}").Replace("{1}", When(copy.WrittenUtc)).Replace("{0}", VersionName(copy.Version)) + (vault.Version > copy.Version ? ", " + Older(vault.Version - copy.Version) : "")));
        bool sameDisk = VaultCopying.SameDrive(vault.FilePath, copy.Folder);
        string later = T("Если раньше закрыть хранилище, она запишется, когда вы откроете его снова.");
        CopyNote.Text = written ? sameDisk ? T("Папка на том же диске {0}, что и хранилище. При поломке диска пропадут оба файла, если эту папку не синхронизирует облако.").Replace("{0}", DriveLetter(copy.Folder)) : ""
            : copying ? "" : copyProblem switch
            {
                CopyProblem.DriveMissing when !VaultCopying.IsNetwork(copy.Folder) => T("Подключите диск {0}, и копия запишется сама.").Replace("{0}", DriveLetter(copy.Folder)) + " " + later,
                CopyProblem.DriveMissing or CopyProblem.FolderMissing => T("Когда папка станет доступна, копия запишется сама.") + " " + later,
                _ => T("Копия запишется после следующего сохранения. Можно попробовать и сейчас.")
            };
        CopyNote.Foreground = written ? WarningBrush : QuietInk;
        CopyNote.Visibility = CopyNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CopyChecked.Text = written || copying || copyCheckedAt.Length == 0 ? "" : T("В {0}: {1}").Replace("{0}", copyCheckedAt).Replace("{1}", ProblemText(copy.Folder));
        CopyChecked.Visibility = CopyChecked.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CopyMain.Content = T(written ? "Готово" : VaultCopying.IsNetwork(copy.Folder) ? "Проверить папку" : "Проверить диск");
        CopyMain.IsEnabled = CopyOther.IsEnabled = !copying;
        CopyOther.Content = T("Другая папка");
        bool first = !CopyBoxOpen;
        CopyBox.Visibility = Visibility.Visible;
        PlaceCopyBox();
        if (first) UpdateStatusLine(); // The arrow turns.
    }

    /// <summary>Under the line it belongs to. The window with the steps of the save, if it is open, stays above it when there is no room side by side.</summary>
    private void PlaceCopyBox()
    {
        if (!CopyBoxOpen) return;
        double top = compact ? HeaderBar.ActualHeight + ChangesStrip.ActualHeight + 4 : 52;
        if (StepsBox.Visibility == Visibility.Visible && (compact || Root.ActualWidth < 1110)) { StepsBox.UpdateLayout(); top = StepsBox.Margin.Top + StepsBox.ActualHeight + 8; }
        CopyBox.Margin = new Thickness(compact ? 8 : 14, top, 8, 8);
        CopyBox.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        CopyBox.Width = compact ? double.NaN : 480;
    }

    private void CopyRow(string mark, string name, params Inline[] text)
    {
        var row = new Grid { MinHeight = 28 };
        foreach (var width in new[] { new GridLength(26), new GridLength(1, GridUnitType.Auto), new GridLength(1, GridUnitType.Star) }) row.ColumnDefinitions.Add(new() { Width = width });
        row.ColumnDefinitions[1].MinWidth = compact ? 82 : 100;
        if (mark.Length > 0)
            row.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Background = mark == "!" ? Paint.WarnMark : (Brush)FindResource("Green"),
                Child = new TextBlock { Text = mark, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = mark == "!" ? Paint.OnWarnMark : Paint.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        var label = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var value = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
        value.Inlines.AddRange(text);
        Grid.SetColumn(label, 1);
        Grid.SetColumn(value, 2);
        row.Children.Add(label);
        row.Children.Add(value);
        CopyRows.Children.Add(new Border { Child = row, BorderBrush = Paint.LineSoft, BorderThickness = new Thickness(0, 1, 0, 0) });
    }

    private void CopyCloseClick(object sender, RoutedEventArgs e) { ShowCopyBox(false); SaveStateButton.Focus(); }

    private void CopyBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; CopyCloseClick(sender, e); }
    }

    private async void CopyMainClick(object sender, RoutedEventArgs e)
    {
        if (busy || copying || session is not { } vault) return;
        if (CopyIsWritten) { CopyCloseClick(sender, e); return; }
        copyCheckedAt = DateTime.Now.ToString("t", UiCulture);
        await WriteCopy(vault, announce: true);
    }

    /// <summary>Another folder from now on. The copy in the former one stays there.</summary>
    private async void CopyOtherClick(object sender, RoutedEventArgs e)
    {
        if (busy || copying || session is not { } vault || VaultCopyList.CleanFolder(chooseCopyFolder()) is not { } folder || session != vault) return;
        copyCheckedAt = "";
        layout = layout with { CopyFolder = folder, Copies = layout.Copies.With((layout.Copies.Find(vault.FilePath, folder) ?? new(vault.FilePath, folder)) with { Owed = true }) };
        WindowLayoutStore.Save(layoutPath, layout);
        await WriteCopy(vault, announce: true);
    }
}
