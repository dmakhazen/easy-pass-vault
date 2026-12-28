using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EasyPassVault.Core;
using Microsoft.Win32;

namespace EasyPassVault.App;

// "Import codes" (window-import-otp-final.html): one-time codes from Google Authenticator and other programs, with a camera, a
// picture, a text or a file. Everything read goes into one list and stays in memory. Only "Save codes" makes the chosen ones
// edits of the vault and saves it like "Save" does. The window itself is built in MainWindow.OtpImportView.cs.
public partial class MainWindow
{
    private enum ImportWay { Camera, SecondCamera, MicrosoftCamera, OpenCvCamera, Picture, Text }
    private enum ImportCamera { Off, On, Read, Done, Failed }

    // Fields, so the tests need no camera, network, clipboard or dialogs.
    private Func<ImportWay, ICamera> openCamera = null!;
    private CameraLibraryStore cameraLibraries = new(Path.Combine(AppContext.BaseDirectory, CameraLibraryStore.FolderName));
    private Func<string?> pickImportFile = null!;
    private Action clearClipboard = Clipboard.Clear;

    private ImportWay importWay;
    private ImportCamera importCamera;
    private CameraScanner? importScanner;
    private CancellationTokenSource? importCameraStop; // The camera thread stops waiting for the window at once.
    private string importCameraText = "", importError = "";
    private OtpImportList? importList;
    private readonly HashSet<OtpImportCode> importLeftOut = [];
    private OtpMigrationProgress importProgress = new();
    private string? importFile; // The last file with keys: after the import the user is asked to delete it.
    private bool importPasted, importDeleteLibraries = true;
    private string importText = ""; // What is typed into the field and not read yet. The field itself is built anew after every change.
    private CancellationTokenSource? importDownload;
    private double importDownloaded;
    private Task importCleanup = Task.CompletedTask;
    private IInputElement? importFocusBefore;
    private TaskCompletionSource<bool>? importLeaving; // Somebody waits for the window to be closed: true when it was.

    // After the import: the new rows are marked, and what is left outside of the vault is told about.
    private readonly HashSet<string> importedCodes = [];
    private string? importedFile;
    private bool importedFromClipboard;

    private bool ImportOpen => OtpImportOverlay.Visibility == Visibility.Visible;
    private OtpImportCode[] ImportChosen => importList is null ? [] : importList.Codes.Where(code => code.State == OtpImportState.New && !importLeftOut.Contains(code)).ToArray();
    private bool ImportTyped => !string.IsNullOrWhiteSpace(importText);
    private bool ImportWaits => ImportOpen && (ImportChosen.Length > 0 || ImportTyped);
    private static CameraLibrary? LibraryOf(ImportWay way) => way switch { ImportWay.MicrosoftCamera => CameraLibrary.Microsoft, ImportWay.OpenCvCamera => CameraLibrary.OpenCv, _ => null };

    private void InitOtpImport()
    {
        openCamera = way => way switch
        {
            ImportWay.SecondCamera => DirectShowCamera.Open(),
            ImportWay.MicrosoftCamera => WindowsRuntimeCamera.Open(LibraryPath(CameraLibrary.Microsoft, 0), LibraryPath(CameraLibrary.Microsoft, 1), cameraLibraries.Lock(CameraLibrary.Microsoft)),
            ImportWay.OpenCvCamera => OpenCvCamera.Open(LibraryPath(CameraLibrary.OpenCv, 0), cameraLibraries.Lock(CameraLibrary.OpenCv)),
            _ => MediaFoundationCamera.Open()
        };
        pickImportFile = () =>
        {
            var dialog = new OpenFileDialog { CheckFileExists = true, Title = T("Выбрать файл"), Filter = "JSON, TXT|*.json;*.txt|*.*|*.*" };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        };
        importCleanup = Task.Run(() => cameraLibraries.DeleteMarked(CameraLibrary.Microsoft, CameraLibrary.OpenCv));
        string LibraryPath(CameraLibrary library, int file) => cameraLibraries.PathOf(library, library.Files[file]);
    }

    private void OtpImportClick(object sender, RoutedEventArgs e) => OpenOtpImport();

    private void OpenOtpImport()
    {
        if (busy || session is not { Features.Codes: true, IsViewOnly: false } vault || !otpOpen || ImportOpen) return;
        CloseOtpAdd(); CloseOtpDialog(); CloseChanges(); ShowCopyBox(false);
        ForgetImported();
        importFocusBefore = Keyboard.FocusedElement;
        importList = new(CurrentCodes(vault).Select(code => code.Key).OfType<OtpKey>());
        importWay = ImportWay.Camera;
        importCamera = ImportCamera.Off;
        importCameraText = importError = "";
        // A library that is still here was kept by the user on purpose.
        importDeleteLibraries = !cameraLibraries.IsInstalled(CameraLibrary.Microsoft) && !cameraLibraries.IsInstalled(CameraLibrary.OpenCv);
        RefreshOtp(vault);
        OtpImportOverlay.Visibility = Visibility.Visible;
        BuildImport();
        FocusImport("close");
    }

    /// <summary>Everything read is forgotten and the camera is off, whatever the reason for closing.</summary>
    private void CloseOtpImport()
    {
        if (!ImportOpen) return;
        var camera = importScanner?.Finished ?? Task.CompletedTask;
        StopCamera();
        importDownload?.Cancel();
        OtpImportOverlay.Visibility = Visibility.Collapsed;
        ClearImportView();
        importList = null;
        importLeftOut.Clear();
        importProgress = new();
        importFile = null;
        importPasted = false;
        importCameraText = importError = importText = "";
        if (importDeleteLibraries) importCleanup = RemoveLibraries(camera, cameraLibraries);
        importFocusBefore?.Focus();
        importFocusBefore = null;
        LeaveImportWith(true);
    }

    /// <summary>What was read and not saved or typed and not read, for a vault that is put aside. The camera and the libraries are not kept.</summary>
    private sealed record ImportForm(OtpImportList List, OtpImportCode[] LeftOut, OtpMigrationProgress Progress, ImportWay Way, string? File, bool Pasted, bool DeleteLibraries, string Text) { public override string ToString() => nameof(ImportForm); }

    private ImportForm? TakeImportForm() => ImportWaits ? new(importList!, [.. importLeftOut], importProgress, importWay, importFile, importPasted, importDeleteLibraries, importText) : null;

    private void ReturnImportForm(ImportForm form)
    {
        OpenOtpImport();
        if (!ImportOpen) return;
        (importList, importProgress, importWay, importFile, importPasted, importDeleteLibraries, importText) = (form.List, form.Progress, form.Way, form.File, form.Pasted, form.DeleteLibraries, form.Text);
        importLeftOut.UnionWith(form.LeftOut);
        BuildImport();
        FocusImport("close");
    }

    private static Task RemoveLibraries(Task camera, CameraLibraryStore store) => Task.Run(async () =>
    {
        await camera.ConfigureAwait(false);
        foreach (var library in new[] { CameraLibrary.Microsoft, CameraLibrary.OpenCv })
        {
            bool deleted = false;
            for (int i = 0; i < 20 && !(deleted = store.Uninstall(library)); i++) await Task.Delay(100).ConfigureAwait(false);
            if (!deleted) store.DeleteLater(library);
        }
    });

    private void LeaveImportWith(bool left)
    {
        var waiting = importLeaving;
        importLeaving = null;
        waiting?.TrySetResult(left);
    }

    /// <summary>Closes the window, with a question when codes were read and not saved, or a text was typed and not read. False: it stays open.</summary>
    private Task<bool> LeaveOtpImport()
    {
        if (!ImportOpen) return Task.FromResult(true);
        LeaveImportWith(false);
        StopCamera();
        if (!ImportWaits) { CloseOtpImport(); return Task.FromResult(true); }
        var waiting = importLeaving = new TaskCompletionSource<bool>();
        BuildImportCentre();
        AskToLeaveImport();
        return waiting.Task;
    }

    private void OtpImportKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Keyboard.FocusedElement is ComboBoxItem or ComboBox { IsDropDownOpen: true }) return;
        e.Handled = true;
        if (ImportDialogOpen) BackToImport(); else _ = LeaveOtpImport();
    }

    private void ChooseImportWay(ImportWay way)
    {
        if (way == importWay || busy) return;
        StopCamera();
        importDownload?.Cancel();
        importWay = way;
        importCamera = ImportCamera.Off;
        importCameraText = importError = "";
        BuildImportWays();
        BuildImportCentre();
    }

    // ----- The camera -----

    private void StartCamera()
    {
        if (importScanner is not null || busy) return;
        if (importProgress.IsComplete) importProgress.Clear();
        importCamera = ImportCamera.On;
        importCameraText = T("Поднесите QR-код к камере");
        var way = importWay;
        string last = "";
        CameraScanner? scanner = null;
        var stop = (importCameraStop = new CancellationTokenSource()).Token;
        scanner = importScanner = new(() => openCamera(way), frame =>
        {
            // The camera waits for the window: the memory of the picture is used again for the next one.
            Dispatcher.Invoke(() => { if (IsCurrent()) ShowCameraFrame(frame); }, System.Windows.Threading.DispatcherPriority.Render, stop);
        }, texts => Dispatcher.BeginInvoke(() =>
        {
            if (!IsCurrent() || texts[0] == last) return;
            last = texts[0];
            TakeFromCamera(texts);
        }), problem => Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(importScanner, scanner) || !ImportOpen) return;
            importScanner = null;
            importCamera = ImportCamera.Failed;
            importCameraText = T(problem switch
            {
                CameraProblem.NotFound => "Камера не найдена. Подключите камеру или выберите другой способ слева.",
                CameraProblem.NotAllowed => "Windows не разрешает включить камеру. Откройте «Параметры» → «Конфиденциальность и защита» → «Камера» и разрешите доступ классическим приложениям.",
                CameraProblem.Busy => "Камера занята другой программой. Закройте эту программу и включите камеру ещё раз.",
                _ => "Камера не включилась. Выберите другой способ слева."
            });
            BuildImportCentre();
        }));
        BuildImportCentre();
        BuildImportCodes();

        bool IsCurrent() => ReferenceEquals(importScanner, scanner) && !scanner!.IsStopped && ImportOpen;
    }

    private void StopCamera()
    {
        importScanner?.Stop();
        importScanner = null;
        importCameraStop?.Cancel();
        importCameraStop = null;
        ClearCameraFrame();
        if (importCamera is ImportCamera.On or ImportCamera.Read) importCamera = ImportCamera.Off;
    }

    private void TakeFromCamera(IReadOnlyList<string> texts)
    {
        var findings = OtpImportReader.ReadLinks(texts);
        if (findings.IsEmpty) { importCameraText = T("Это QR-код не для входа по коду. Его содержимое не открывалось"); ShowCameraText(); return; }
        TakeImported(findings);
        if (findings.Parts.Count > 0 && !importProgress.IsComplete)
        {
            importCamera = ImportCamera.Read;
            importCameraText = importProgress.NextHelps ? Numbers("Прочитан QR-код {0} из {1}. На телефоне нажмите «Next» (далее)", importProgress.Read, importProgress.Count) : MissingText();
            ShowCameraText();
            BuildImportCodes();
            return;
        }
        StopCamera();
        importCamera = ImportCamera.Done;
        var (read, count) = findings.Parts.Count > 0 ? (importProgress.Read, importProgress.Count) : (1, 1);
        importCameraText = Numbers("Прочитаны все QR-коды: {0} из {1}.", read, count) + "\n" + T("Камера выключена.");
        BuildImportCentre();
        BuildImportCodes();
    }

    private string Numbers(string text, int a, int b) => T(text).Replace("{0}", a.ToString(UiCulture)).Replace("{1}", b.ToString(UiCulture));

    private string MissingText() => Numbers("Прочитано QR-кодов: {0} из {1}. Не хватает: {2}", importProgress.Read, importProgress.Count)
        .Replace("{2}", string.Join(", ", importProgress.Missing.Take(12).Select(number => number.ToString(UiCulture))) + (importProgress.Missing.Count > 12 ? "…" : ""));

    // ----- What was read -----

    private void TakeImported(OtpImportFindings findings)
    {
        if (importList is null) return;
        foreach (var part in findings.Parts) importProgress.Add(part);
        importList.Add(findings.All);
        BuildImportCodes();
    }

    /// <summary>Ctrl+V in the window. True when it was taken here; false leaves it to the field for the text.</summary>
    private bool PasteIntoImport()
    {
        if (busy || !ImportOpen || ImportDialogOpen) return false;
        try
        {
            if (importWay == ImportWay.Text)
            {
                if (Keyboard.FocusedElement is TextBox || clipboardText() is not { } text) return false;
                ReadImportText(text);
                return true;
            }
            if (importWay != ImportWay.Picture) return false;
            if (clipboardPicture() is { } picture)
            {
                if (picture.CanFreeze) picture.Freeze(); else picture = new WriteableBitmap(picture).GetAsFrozen() as BitmapSource ?? picture;
                _ = ReadImportPicture(() => QrPicture.Texts(picture));
            }
            else if (clipboardFiles() is { Length: > 0 } files) _ = ReadImportPicture(() => QrPicture.Texts(files[0]));
            else ShowImportError("В буфере обмена нет картинки");
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { ShowImportError("Буфер обмена занят другой программой. Повторите копирование."); }
        return true;
    }

    private void ReadImportText(string text)
    {
        var findings = OtpImportReader.ReadText(text);
        importError = findings.IsEmpty ? T("Кодов в этом тексте не нашлось") : "";
        if (!findings.IsEmpty) importPasted = true;
        TakeImported(findings);
        if (text == importText) importText = ""; // Not when another text was pasted past the field.
        BuildImportCentre(); // The field is empty again: the keys do not stay on the screen.
        if (importWay == ImportWay.Text) FocusImport("text");
    }

    private void ChooseImportFile()
    {
        if (!busy && pickImportFile() is { } path) ReadImportFile(path);
    }

    private void ReadImportFile(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (file.Length > OtpImportReader.MaxFileBytes) { ShowImportError("Кодов в этом файле не нашлось"); return; }
            using var reader = new StreamReader(file);
            var findings = OtpImportReader.ReadText(reader.ReadToEnd());
            if (findings.IsEmpty) { ShowImportError("Кодов в этом файле не нашлось"); return; }
            importFile = Path.GetFullPath(path);
            importError = "";
            TakeImported(findings);
            BuildImportCentre();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { ShowImportError("Не удалось прочитать файл"); }
    }

    private void ChooseImportPicture()
    {
        if (!busy && pickOtpPicture() is { } path) _ = ReadImportPicture(() => QrPicture.Texts(path));
    }

    private async Task ReadImportPicture(Func<IReadOnlyList<string>> read)
    {
        IReadOnlyList<string> texts = [];
        string? problem = null;
        if (!await Run(T("Ищу QR-код…"), () => { try { texts = read(); } catch (VaultException ex) { problem = ex.Message; } }) || !ImportOpen) return;
        Status.Text = T("Хранилище открыто");
        var findings = OtpImportReader.ReadLinks(texts);
        if (problem is null && findings.IsEmpty) problem = texts.Count == 0 ? "QR-код не найден. Увеличьте страницу или выделите только код" : "Это QR-код не для входа по коду. Его содержимое не открывалось";
        importError = problem is null ? "" : TranslateError(problem);
        TakeImported(findings);
        BuildImportCentre();
        FocusImport("picture");
    }

    private void ShowImportError(string text)
    {
        importError = T(text);
        BuildImportCentre();
    }

    private void OtpImportDragOver(object sender, DragEventArgs e)
    {
        bool file = e.Data.GetDataPresent(DataFormats.FileDrop), accept = !busy && !ImportDialogOpen && (importWay == ImportWay.Picture && (file || e.Data.GetDataPresent(DataFormats.Bitmap)) || importWay == ImportWay.Text && file);
        if (!accept && !file) return; // A text dropped into its field is the field's own work.
        e.Effects = accept ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OtpImportDrop(object sender, DragEventArgs e)
    {
        if (busy || ImportDialogOpen) return;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        // Explorer waits until Drop returns: reading comes after it.
        if (importWay == ImportWay.Text && files is { Length: > 0 }) Dispatcher.BeginInvoke(() => ReadImportFile(files[0]));
        else if (importWay == ImportWay.Picture && files is { Length: > 0 }) Dispatcher.BeginInvoke(async () => await ReadImportPicture(() => QrPicture.Texts(files[0])));
        else if (importWay == ImportWay.Picture && e.Data.GetData(DataFormats.Bitmap) is BitmapSource { CanFreeze: true } picture)
        {
            picture.Freeze();
            Dispatcher.BeginInvoke(async () => await ReadImportPicture(() => QrPicture.Texts(picture)));
        }
        else return;
        e.Handled = true;
    }

    // ----- The libraries for the camera -----

    private async Task DownloadLibrary(CameraLibrary library)
    {
        if (importDownload is not null) return;
        var cancel = importDownload = new CancellationTokenSource();
        importDownloaded = 0;
        importError = "";
        BuildImportCentre();
        string? problem = null;
        var store = cameraLibraries;
        try
        {
            await importCleanup; // The files of the last time may still be going away.
            await Task.Run(() => store.Install(library, part => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(importDownload, cancel)) ShowDownloaded(part); }), cancel.Token));
        }
        catch (OperationCanceledException) { }
        catch (VaultException ex) { problem = ex.Message; }
        finally { importDownload = null; cancel.Dispose(); }
        if (!ImportOpen) { if (importDeleteLibraries) importCleanup = RemoveLibraries(Task.CompletedTask, store); return; }
        if (problem is not null && LibraryOf(importWay) == library) importError = T(problem);
        BuildImportWays();
        BuildImportCentre();
    }

    private async Task DeleteLibrary(CameraLibrary library)
    {
        var camera = importScanner?.Finished ?? Task.CompletedTask;
        StopCamera();
        importCamera = ImportCamera.Off;
        BuildImportCentre();
        await Task.WhenAny(camera, Task.Delay(5000));
        bool deleted = await Task.Run(() => cameraLibraries.Uninstall(library));
        if (!ImportOpen) return;
        importError = deleted ? "" : T("Библиотека ещё занята, удалить её не удалось. Попробуйте ещё раз через минуту.");
        BuildImportWays();
        BuildImportCentre();
    }

    // ----- Saving -----

    private async Task SaveImported()
    {
        if (busy || session is not { } vault || ImportChosen is not { Length: > 0 } chosen) return;
        // Not cleared here: with a text in the field the window stays open and may save more than once. Opening the import clears the marks.
        foreach (var code in chosen)
        {
            string id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            pendingCodes[id] = (new(id, code.Title.Length == 0 ? T("Без названия") : code.Title, code.Login, code.Key, code.Digits, code.Period, code.Algorithm), null);
            importedCodes.Add(id);
        }
        (importedFile, importedFromClipboard) = (importFile, importPasted);
        string added = T("Добавлено кодов: {0}").Replace("{0}", chosen.Length.ToString(UiCulture));
        if (ImportTyped) KeepImport(chosen); else CloseOtpImport();
        OtpSearch.Clear();
        CodesEdited(vault, added);
        // If it does not work, the codes stay among the unsaved edits, and "Save" tries again.
        if (await SaveChanges() && session == vault) ShowGoodStatus(added + ". " + Status.Text);
    }

    /// <summary>A text that is not read yet stays, and the window with it. Codes that were left out stay in the list too; the saved ones do not.</summary>
    private void KeepImport(OtpImportCode[] saved)
    {
        StopCamera();
        importList!.Added(saved);
        BuildImportCentre();
        BuildImportCodes();
        FocusImport(importWay == ImportWay.Text ? "text" : "close");
    }

    /// <summary>The green line at the bottom, until it says something else.</summary>
    private void ShowGoodStatus(string text)
    {
        var changed = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        Status.Text = text;
        StatusLine.Background = (Brush)FindResource("IntactBackground");
        Status.Foreground = (Brush)FindResource("IntactForeground");
        void Reset(object? sender, EventArgs e)
        {
            changed.RemoveValueChanged(Status, Reset);
            StatusLine.Background = Paint.PanelLow;
            Status.Foreground = (Brush)FindResource("Secondary");
        }
        changed.AddValueChanged(Status, Reset);
    }

    private void ForgetImported()
    {
        importedCodes.Clear();
        importedFile = null;
        importedFromClipboard = false;
        RefreshImported(session);
    }

    /// <summary>The file or the clipboard is spoken about only when the codes are in the vault: until then they may still be needed.</summary>
    private void RefreshImported(VaultSession? vault)
    {
        bool saved = vault is not null && importedCodes.Count > 0 && !importedCodes.Any(pendingCodes.ContainsKey) && vault.Codes.Any(code => importedCodes.Contains(code.Id));
        BuildImportNotes(saved ? importedFile : null, saved && importedFromClipboard);
    }

    private void ShowImportedFile()
    {
        try { if (importedFile is not null) showInExplorer(importedFile); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException) { Status.Text = T("Не удалось открыть проводник."); }
    }

    private void ClearImportedClipboard()
    {
        try { clearClipboard(); }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException) { Status.Text = T("Буфер обмена занят другой программой. Повторите копирование."); return; }
        importedFromClipboard = false;
        RefreshImported(session);
        Status.Text = T("Буфер обмена очищен");
    }
}
