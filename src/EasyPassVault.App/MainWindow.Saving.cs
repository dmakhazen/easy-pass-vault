using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// "Save" (versions-mockup.html): the new file is written, checked and only then becomes the main one, see AtomicVaultFile.
// Here is what is seen of it: the button filling with colour or a small window with the steps, and the window with the
// reason when it did not work. Nothing covers the window meanwhile, but it takes no clicks and no keys.
public partial class MainWindow
{
    private enum StepState { Waiting, Now, Done, Failed, Warning }

    /// <summary>One save as it is shown. The titles of the edited items are here only until the window with them is closed.</summary>
    private sealed class SaveRun
    {
        /// <summary>The previous version, or the file when the format has no numbers.</summary>
        public required string From { get; init; }
        /// <summary>What becomes what: the versions, the formats, or only the file.</summary>
        public required string Title { get; init; }
        public bool Upgrade { get; init; }
        /// <summary>After an update of the format: the file as it was.</summary>
        public string? FormerFile { get; set; }
        public required string Summary { get; init; }
        public required string FileName { get; init; }
        public required string PreviousName { get; init; }
        public required List<SaveStep> Steps { get; init; }
        public int PastFiles { get; init; }
        public string? Folder { get; init; }
        public SaveProgress Progress { get; set; }
        public Exception? Failure { get; set; }
        public SaveResult Result { get; set; } = new();
        public bool Done { get; set; }

        public string? LeftoverOf(SaveStep step) => step == SaveStep.KeepPrevious ? Result.NotKept : step is SaveStep.RemovePrevious or SaveStep.RemoveOld ? Result.NotDeleted : null;

        public StepState StateOf(SaveStep step) => step < Progress.Step || Done ? LeftoverOf(step) is not null ? StepState.Warning : StepState.Done
            : step > Progress.Step ? StepState.Waiting : Failure is null ? StepState.Now : StepState.Failed;
    }

    private SaveRun? saveRun;
    private bool saving;
    // A field, so the tests can choose a folder without a window on the screen.
    private Func<string?> chooseFolder = null!;
    private bool SaveFailureOpen => SaveFailureOverlay.Visibility == Visibility.Visible;

    private void InitSaving()
    {
        chooseFolder = () =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Сохранить в другую папку") };
            return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
        };
        PreviewTextInput += (_, e) => { if (saving) e.Handled = true; };
    }

    /// <summary>
    /// Writes all edits: into the open file, or, with the version in file names, into a new file {name}_v{N}.kdbx,
    /// which becomes the open one. The previous contents stay next to it as a past file, if the setting says so.
    /// With a folder: into a new file there, the previous stays. A past version that was opened asks before it becomes the main one.
    /// If it fails, everything stays as it was: the file on the disk, the version and all the edits here.
    /// </summary>
    private Task<bool> SaveChanges(string? folder = null) => SaveVault(folder, upgrade: false);

    /// <param name="upgrade">In the latest format, also without edits; the former file stays beside it: MainWindow.Formats.cs.</param>
    private async Task<bool> SaveVault(string? folder, bool upgrade)
    {
        if (busy || session is not { } vault) return false;
        if (vault.IsViewOnly) { Status.Text = T("Хранилище открыто для просмотра"); return false; }
        if (!NeedsSaveDecision && !upgrade) return true;
        CloseSaveFailure();
        CloseChanges();
        var changes = PendingChanges;
        string previous = vault.FilePath;
        int previousVersion = vault.Version;
        bool older = VaultCopying.IsOlder(vault, CurrentCopy), kept = vault.IsKeptOriginal;
        busy = saving = true;
        SaveBlocker.Visibility = Visibility.Visible;
        Status.Text = T("Сохраняется и проверяется");
        MainFile? main = null;
        Exception? unknown = null;
        var run = saveRun = NewRun(vault, folder, null, upgrade);
        ShowSaving();
        if (folder is null) await Task.Run(() => { try { main = vault.FindMain(); } catch (Exception ex) { unknown = ex; } });
        if (main is not null)
        {
            UpdateVaultHeader(); // The number after saving continues after the one of the main file.
            if (!MayBecomeMain(vault, main))
            {
                busy = saving = false;
                SaveBlocker.Visibility = Visibility.Collapsed;
                CloseSaveSteps();
                ShowSaving();
                Status.Text = T("Не сохранено");
                return false;
            }
            run = saveRun = NewRun(vault, folder, main, upgrade);
            ShowSaving();
        }
        else if (vault.KnownVersion > vault.Version) run = saveRun = NewRun(vault, folder, null, upgrade); // The number continues after a broken save.
        bool? intact = null;
        try
        {
            await Task.Run(() =>
            {
                try
                {
                    if (unknown is not null) throw unknown;
                    var options = new SaveOptions
                    {
                        VersionInName = layout.VersionInFileName, Folder = folder, PastFiles = PastFilesKept, Main = main, History = HistorySettings, Basket = BasketTerms,
                        Progress = progress => Dispatcher.BeginInvoke(() => OnSaveProgress(run, progress))
                    };
                    if (upgrade) (run.FormerFile, run.Result) = vault.Upgrade(changes, options);
                    else run.Result = vault.SaveChanges(changes, options);
                }
                catch (Exception ex)
                {
                    run.Failure = ex;
                    intact = vault.IsFileUnchanged();
                }
            });
        }
        finally
        {
            busy = saving = false;
            SaveBlocker.Visibility = Visibility.Collapsed;
            run.Done = run.Failure is null;
            ShowSaving();
        }
        if (run.Failure is not null)
        {
            UpdateVaultHeader();
            // One emptied item stops all the edits: it is opened, so it is seen which one the reason is about.
            if (run.Failure is VaultException && pendingItems.Values.FirstOrDefault(pending => !pending.Item.HasContent).Item is { } empty) ShowItem(empty.Id);
            ShowSaveFailure(run, intact);
            return false;
        }

        if (draft is not null && pendingItems.ContainsKey(draft.Id)) original = draft;
        ClearPending();
        layout = layout with { Copies = CopiesAfterSave(previous, vault.FilePath, previousVersion, moved: folder is null && !VaultVersions.IsFormerFormat(previous) /* it stays, and so does its copy */, older) };
        RememberSaved(previous, vault, keepPrevious: folder is not null);
        ForgetFormerSearch(); // There are new former versions now.
        UpdateVaultHeader();
        RefreshLists();
        SettleOld();
        UpdateSaveState();
        RefreshHistory();
        string leftover = string.Concat(new[] { SaveStep.KeepPrevious, SaveStep.RemovePrevious }.Where(step => run.LeftoverOf(step) is not null).Select(step => ". " + LeftoverText(run, step)));
        Status.Text = (run.FormerFile is { } former ? T("Формат обновлён до {0}. Прежний файл: {1}").Replace("{0}", ShortName(vault.Format)).Replace("{1}", Path.GetFileName(former))
            : kept ? T("Прежний файл {0} не изменён. Правки сохранены в файле {1}.").Replace("{0}", Path.GetFileName(previous)).Replace("{1}", Path.GetFileName(vault.FilePath))
            : vault.Features.Versions ? T("Сохранено и проверено: {0}").Replace("{0}", VersionName(vault.Version)) : T("Сохранено и проверено")) + leftover;
        // The vault is saved whatever happens to the copy, so nothing here waits for it.
        _ = WriteCopy(vault, announce: true, leftover);
        return true;
    }

    private string LeftoverText(SaveRun run, SaveStep step) =>
        T(step == SaveStep.KeepPrevious ? "Предыдущую копию записать не вышло, прежнее содержимое осталось в файле {0}" : "Прежний файл не удалось удалить, он остался рядом: {0}")
            .Replace("{0}", Path.GetFileName(run.LeftoverOf(step)));

    /// <summary>A past version becomes the main one only when the user says so. After the screen about the damaged file it is already said.</summary>
    private bool MayBecomeMain(VaultSession vault, MainFile main)
    {
        if (main.State == MainState.Missing || main.State == MainState.Unreadable && vault.DamagedMain is not null && !(main.OtherPassword && vault.IsFormerFile)) return true;
        string name = Path.GetFileName(main.Path) + (main.State == MainState.Healthy ? $" ({VersionName(main.Version)})" : "");
        return askYesNo(WithNumber(T(main.State == MainState.Healthy
                ? "Открыта предыдущая копия {0}, а основной файл — {1}. Сделать основным открытый файл с вашими правками? Нынешний основной файл останется рядом как предыдущая копия."
                : "Открыта предыдущая копия {0}. Основной файл {1} этим паролем не открывается: он повреждён или у него другой пароль. Сделать основным открытый файл с вашими правками? Содержимое прежнего файла останется рядом без изменений.")
            .Replace("{1}", name), NumberOf(vault)), T("Сохранить предыдущую копию"));
    }

    /// <summary>How a version is written everywhere in the program: "v.12". File names have their own form, "_v12".</summary>
    private static string VersionName(int version) => "v." + version.ToString(CultureInfo.InvariantCulture);

    private SaveRun NewRun(VaultSession vault, string? folder, MainFile? main, bool upgrade)
    {
        int count = PendingCount;
        string[] titles = [.. ListChanges(vault).Take(4).Select(change => change.Title)];
        bool numbers = vault.Features.Versions, versionInName = numbers && layout.VersionInFileName || main is not null && VaultVersions.Parse(main.Path).Number > 0;
        string next = VersionName(NextVersion(vault)), name = Path.GetFileName(main?.Path ?? vault.EditsPath);
        List<SaveStep> steps = [SaveStep.Write, SaveStep.Verify, SaveStep.Replace];
        if (folder is null && (numbers && PastFilesKept > 0 || main is not null)) steps.Add(SaveStep.KeepPrevious);
        else if (folder is null && versionInName) steps.Add(SaveStep.RemovePrevious);
        if (versionInName) name = Path.GetFileName(VaultVersions.PathFor(".", VaultVersions.Parse(main?.Path ?? vault.FilePath).BaseName, NextVersion(vault)));
        return new()
        {
            Upgrade = upgrade, From = numbers ? VersionName(vault.Version) : Path.GetFileName(vault.FilePath), Title = upgrade ? ShortName(vault.Format) + Arrow + ShortName(VaultFormats.Latest)
                : numbers ? VersionName(vault.Version) + Arrow + next : name, Folder = folder, PreviousName = Path.GetFileName(vault.FilePath),
            FileName = folder is null ? name : Path.Combine(folder, name),
            Steps = steps, PastFiles = PastFilesKept,
            Summary = count == 0 ? T("Обновить формат") : T("Правок: {0}. {1}").Replace("{0}", count.ToString(UiCulture)).Replace("{1}", string.Join(", ", titles.Take(3)) + (count > 3 ? " " + T("и другие") : ""))
        };
    }

    private void OnSaveProgress(SaveRun run, SaveProgress progress)
    {
        if (!ReferenceEquals(run, saveRun) || !saving) return;
        run.Progress = progress;
        if (!run.Steps.Contains(progress.Step)) run.Steps.Add(progress.Step); // Old past files are found only on the way.
        Status.Text = T(progress.Waiting ? "Файл занят другой программой, пробую ещё раз" : "Сохраняется и проверяется");
        ShowSaving();
    }

    // ----- The button and the small window -----

    private void ShowSaving()
    {
        bool button = saving && layout.SaveView == SaveView.Button;
        SaveFilling.Visibility = button ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.Opacity = button ? 0 : 1; // Its place and width stay.
        FillSaveButton(button);

        bool steps = saveRun is { Failure: null } && (saving || StepsBox.Visibility == Visibility.Visible) && layout.SaveView == SaveView.Steps;
        if (!steps) { CloseSaveSteps(); return; }
        var run = saveRun!;
        StepsBox.HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        StepsBox.Width = compact ? double.NaN : 460;
        StepsBox.Margin = compact ? new Thickness(8, 94, 8, 8) : new Thickness(8, 54, 150, 8);
        StepsTitle.Text = T(run.Done ? "Сохранено: {0}" : "Сохранение {0}").Replace("{0}", run.Title);
        StepsSummary.Text = run.Summary;
        StepsClose.Visibility = run.Done ? Visibility.Visible : Visibility.Hidden;
        BuildSteps(StepsList, run);
        StepsBox.Visibility = Visibility.Visible;
    }

    /// <summary>The colour reaches the end only when the file is saved: during the last step a part is still empty.</summary>
    private void FillSaveButton(bool on)
    {
        if (!on) { SaveFillingClip.BeginAnimation(RectangleGeometry.RectProperty, null); SaveFillingClip.Rect = new Rect(); return; }
        var run = saveRun!;
        double width = SaveButton.ActualWidth, height = Math.Max(1, SaveButton.ActualHeight);
        double part = (run.Steps.IndexOf(run.Progress.Step) + 0.7) / run.Steps.Count;
        var target = new Rect(0, 0, width * part, height);
        SaveFillingClip.BeginAnimation(RectangleGeometry.RectProperty, null);
        var from = SaveFillingClip.Rect with { Height = height };
        SaveFillingClip.Rect = target;
        SaveFillingClip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(from, target, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.Stop });
    }

    private void BuildSteps(StackPanel panel, SaveRun run)
    {
        panel.Children.Clear();
        for (int i = 0; i < run.Steps.Count; i++)
        {
            var step = run.Steps[i];
            var state = run.StateOf(step);
            string text = T(step switch
            {
                SaveStep.Write => "Записать новый файл",
                SaveStep.Verify => "Открыть новый файл и проверить, что всё читается",
                SaveStep.Replace => "Сделать новый файл основным",
                SaveStep.KeepPrevious => "Прежний файл {0} оставить рядом",
                SaveStep.RemoveOld => "Удалить лишние предыдущие копии",
                _ => "Удалить прежний файл"
            }).Replace("{0}", run.From);
            string detail = state == StepState.Now && run.Progress.Waiting ? T("Файл занят другой программой, пробую ещё раз")
                : state == StepState.Warning ? LeftoverText(run, step)
                : state == StepState.Failed && run.Failure is SaveException { Reason: SaveFailure.NotVerified } ? T("Проверка не прошла, новый файл удалён")
                : state == StepState.Failed && run.Failure is SaveException { Reason: SaveFailure.Unknown, ErrorCode: not 0 and var code } ? T("Код ошибки Windows: {0}").Replace("{0}", "0x" + code.ToString("X8", CultureInfo.InvariantCulture))
                : step == SaveStep.Write ? run.Failure is SaveException { FormerCopy: { } wanted } ? wanted : run.FileName : step == SaveStep.RemovePrevious ? run.PreviousName
                : step == SaveStep.RemoveOld ? T("Рядом останется предыдущих копий: {0}").Replace("{0}", run.PastFiles.ToString(UiCulture)) : "";
            var (mark, back, ink) = state switch
            {
                StepState.Done => ("✓", (Brush)FindResource("Green"), Paint.OnAccent),
                StepState.Now => ("…", Paint.Surface, Paint.AccentMark),
                StepState.Failed => ("×", Paint.BadFill, Paint.OnBadFill),
                StepState.Warning => ("!", (Brush)FindResource("PendingSaveBackground"), (Brush)FindResource("PendingSaveForeground")),
                _ => ((i + 1).ToString(CultureInfo.InvariantCulture), Paint.Track, QuietInk)
            };
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 6), Tag = state };
            var circle = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = back, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 9, 0),
                BorderBrush = Paint.AccentMark, BorderThickness = new Thickness(state == StepState.Now ? 2 : 0),
                Child = new TextBlock { Text = mark, Foreground = ink, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            DockPanel.SetDock(circle, Dock.Left);
            row.Children.Add(circle);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = state == StepState.Waiting ? QuietInk : TextBrush });
            if (detail.Length > 0) words.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = state == StepState.Warning ? WarningBrush : QuietInk, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(words);
            panel.Children.Add(row);
        }
    }

    private void StepsCloseClick(object sender, RoutedEventArgs e) => CloseSaveSteps();

    private void CloseSaveSteps()
    {
        StepsBox.Visibility = Visibility.Collapsed;
        StepsList.Children.Clear();
        StepsTitle.Text = StepsSummary.Text = "";
    }

    // ----- It did not work -----

    /// <param name="intact">Whether the previous file on the disk is still the one that was opened; null when it cannot be read.</param>
    private void ShowSaveFailure(SaveRun run, bool? intact)
    {
        // A VaultException without a step has a text of its own, for example "the file was changed by another program".
        string reason = run.Failure is VaultException known && (language == 0 || LabelsBySource.ContainsKey(known.Message)) ? T(known.Message)
            : T(SaveException.MessageOf(SaveFailure.Unknown));
        if (run.Failure is SaveException { FormerCopy: not null }) reason = T("Копия прежнего файла не записана.") + " " + reason;
        FailureReason.Text = reason;
        string previous = run.Failure is SaveException { PreviousIsAt: { } at }
            ? T("Прежний файл цел, но теперь называется {0}. Не удаляйте его.").Replace("{0}", Path.GetFileName(at))
            : T(intact == true ? "Файл {0} цел, программа его не меняла." : "Программа не меняла файл {0}.").Replace("{0}", run.From);
        FailurePrevious.Text = previous;
        FailureEdits.Text = Join2(run.Upgrade ? T("Формат не изменён") + "." : "", PendingCount > 0 || !run.Upgrade ? T("Ваши правки остались в окне, их можно сохранить ещё раз.") : "");
        FailureFolder.Visibility = run.Upgrade ? Visibility.Collapsed : Visibility.Visible; // There the vault would be saved in the former format.
        static string Join2(params string[] parts) => string.Join(" ", parts.Where(part => part.Length > 0));
        BuildSteps(FailureSteps, run);
        ShowFailureDetails(false);
        SaveFailureOverlay.Visibility = Visibility.Visible;
        Status.Text = T("Не сохранено") + ". " + reason;
        FailureRetry.Focus();
    }

    private void ShowFailureDetails(bool shown)
    {
        FailureStepsBox.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        FailureDetails.Content = T("Подробнее") + (shown ? " ▴" : " ▾");
    }

    private void FailureDetailsClick(object sender, RoutedEventArgs e) => ShowFailureDetails(FailureStepsBox.Visibility != Visibility.Visible);

    private void CloseSaveFailure()
    {
        if (!SaveFailureOpen) return;
        SaveFailureOverlay.Visibility = Visibility.Collapsed;
        FailureSteps.Children.Clear();
        FailureReason.Text = FailurePrevious.Text = FailureEdits.Text = "";
    }

    private void FailureCloseClick(object sender, RoutedEventArgs e) { CloseSaveFailure(); SaveButton.Focus(); }
    // Once more to the same place: into the open file, or into the folder chosen after the first failure.
    private async void FailureRetryClick(object sender, RoutedEventArgs e) => await RetrySave();
    private async Task RetrySave() { if (saveRun is { Upgrade: true }) { CloseSaveFailure(); await UpgradeFormat(); } else await SaveChanges(saveRun?.Folder); }
    private async void FailureFolderClick(object sender, RoutedEventArgs e) { if (!busy && chooseFolder() is { } folder) await SaveChanges(folder); }

    private void SaveFailureKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; FailureCloseClick(sender, e); }
    }

    /// <summary>The vault is closed: no titles of its items stay in the windows about saving.</summary>
    private void ClearSaving()
    {
        CloseSaveSteps();
        CloseSaveFailure();
        saveRun = null;
    }
}
