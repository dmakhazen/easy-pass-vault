using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using EasyPassVault.Core;
using Microsoft.Win32;

namespace EasyPassVault.App;

// Adding a one-time code from a picture with a QR code: Ctrl+V, a chosen file or a dropped one. The picture is read off the
// UI thread and stays in memory. What was found is shown first and becomes an unsaved code only after "Add".
public partial class MainWindow
{
    // Fields, so the tests can replace them: a test must not touch the real clipboard or show dialogs.
    private Func<string?> clipboardText = () => Clipboard.ContainsText() ? Clipboard.GetText() : null;
    private Func<BitmapSource?> clipboardPicture = () => Clipboard.ContainsImage() ? Clipboard.GetImage() : null;
    private Func<string[]?> clipboardFiles = () => Clipboard.ContainsFileDropList() ? Clipboard.GetFileDropList().Cast<string>().ToArray() : null;
    private Func<string?> pickOtpPicture = null!;

    private OtpRow? otpFoundRow;

    private void InitOtpPicture() => pickOtpPicture = () =>
    {
        var dialog = new OpenFileDialog { CheckFileExists = true, Title = T("Выбрать картинку"), Filter = $"{T("Картинка")}|{QrPicture.FileFilter}" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    };

    /// <summary>
    /// Ctrl+V anywhere in the section. True when it was taken here; false leaves it to the text field with the focus.
    /// Text is taken only if it is a key or a link: anything else on the clipboard may be somebody's password.
    /// </summary>
    private bool PasteIntoOtp()
    {
        if (busy || !otpOpen || LookOnly || otpDialog is not (OtpDialogMode.Closed or OtpDialogMode.Add)) return false;
        try
        {
            string? text = clipboardText();
            bool typing = Keyboard.FocusedElement is TextBox;
            bool link = text is not null && OtpInput.IsLink(text);
            if (typing && text is not null && !link) return false;
            if (link || (text is not null && IsOtpKey(text)))
            {
                TextBox key = OpenOtpForm();
                key.Text = text!.Trim();
                key.Focus();
                key.CaretIndex = key.Text.Length;
                return true;
            }
            if (clipboardPicture() is { } picture)
            {
                if (picture.CanFreeze) picture.Freeze(); else picture = new WriteableBitmap(picture).GetAsFrozen() as BitmapSource ?? picture;
                _ = ReadOtpPicture(() => QrPicture.Find(picture));
                return true;
            }
            if (clipboardFiles() is { Length: > 0 } files) { _ = ReadOtpPicture(() => QrPicture.Find(files[0])); return true; }
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            Status.Text = T("Буфер обмена занят другой программой. Повторите копирование.");
            return true;
        }
        if (Keyboard.FocusedElement is TextBox) return false;
        Status.Text = T("В буфере обмена нет картинки, ключа или ссылки otpauth://");
        return true;
    }

    private static bool IsOtpKey(string text)
    {
        if (text.Length > 300) return false;
        try { OtpKey.Parse(text); return true; } catch (VaultException) { return false; }
    }

    /// <summary>The form for adding: the row of the table or, in the compact window, the dialog. Returns its key field.</summary>
    private TextBox OpenOtpForm()
    {
        if (otpDialog != OtpDialogMode.Add && !OtpAdding) OtpAddClick(this, new RoutedEventArgs());
        return otpDialog == OtpDialogMode.Add ? OtpDialogKey : OtpAddKey;
    }

    private void OtpPictureClick(object sender, RoutedEventArgs e)
    {
        if (busy || !otpOpen) return;
        if (pickOtpPicture() is { } path) _ = ReadOtpPicture(() => QrPicture.Find(path));
    }

    private void OtpDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) && !e.Data.GetDataPresent(DataFormats.Bitmap)) return;
        bool accept = !busy && otpOpen && !LookOnly && otpDialog is OtpDialogMode.Closed or OtpDialogMode.Add;
        e.Effects = accept ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OtpDrop(object sender, DragEventArgs e)
    {
        if (busy || !otpOpen || LookOnly || otpDialog is not (OtpDialogMode.Closed or OtpDialogMode.Add)) return;
        Func<QrFindings> find;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) find = () => QrPicture.Find(files[0]);
        else if (e.Data.GetData(DataFormats.Bitmap) is BitmapSource { CanFreeze: true } picture) { picture.Freeze(); find = () => QrPicture.Find(picture); }
        else return;
        e.Handled = true;
        // Explorer waits until Drop returns: reading comes after it.
        Dispatcher.BeginInvoke(async () => await ReadOtpPicture(find));
    }

    private async Task ReadOtpPicture(Func<QrFindings> find)
    {
        QrFindings? findings = null;
        string? problem = null;
        if (!await Run(T("Ищу QR-код…"), () =>
            { try { findings = find(); } catch (VaultException ex) { problem = ex.Message; } })) return;
        if (session is null || !otpOpen) return;
        problem ??= findings!.Problem;
        Status.Text = T("Хранилище открыто");
        if (problem is not null)
        {
            string text = TranslateError(problem);
            OpenOtpForm();
            if (otpDialog == OtpDialogMode.Add) OtpDialogError.Text = text; else OtpAddError.Text = text;
            return;
        }
        if (findings!.Codes.Count == 1) ShowFoundCode(findings.Codes[0]);
        else
        {
            OpenOtpDialog(OtpDialogMode.Choose, null);
            OtpChoiceList.ItemsSource = findings.Codes.Select(code => (Code: code, New: KnownCode(code.Key) is null)).Select(found => new OtpChoice(found.Code,
                (found.Code.Title.Length == 0 ? T("Название") + ": —" : found.Code.Title) + (found.Code.Login.Length == 0 ? "" : $" ({found.Code.Login})") + (found.New ? "" : " · " + T("Уже есть")), found.New)).ToArray();
            ShowOtpChoices((OtpChoice[])OtpChoiceList.ItemsSource);
        }
    }

    private void ShowOtpChoices(OtpChoice[] choices)
    {
        OtpChoiceList.ItemsSource = choices;
        OtpDialogText.Text = T("Найдено кодов: {0}. Какой добавить?").Replace("{0}", choices.Length.ToString(UiCulture));
    }

    private sealed record OtpChoice(OtpInput Input, string Name, bool IsNew) { public override string ToString() => Name; }

    private void OtpChoiceClick(object sender, RoutedEventArgs e)
    {
        if (!busy && sender is FrameworkElement { DataContext: OtpChoice choice }) ShowFoundCode(choice.Input);
    }

    /// <summary>What the picture gave, with the current code: the website asks for it before it turns the sign-in on.</summary>
    private void ShowFoundCode(OtpInput input)
    {
        CloseOtpAdd();
        if (session is { } vault) RefreshOtp(vault);
        OpenOtpDialog(OtpDialogMode.Found, null);
        otpFound = input;
        otpFoundRow = new OtpRow(new("", input.Title, input.Login, input.Key, input.Digits, input.Period, input.Algorithm), T, UiCulture);
        OtpFoundBox.DataContext = otpFoundRow;
        // The link may have no name of the website; then it is asked for, as in the form.
        OtpDialogFields.Visibility = OtpDialogError.Visibility = input.Title.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        OtpDialogTitle.Text = input.Title;
        OtpDialogLogin.Text = input.Login;
        UpdateOtpClock();
        if (KnownCode(input.Key) is { } known)
        {
            OtpDialogError.Text = TellKnown(known);
            OtpDialogError.Visibility = Visibility.Visible;
            OtpDialogFields.Visibility = OtpDialogMain.Visibility = OtpFoundHint.Visibility = OtpDialogReminder.Visibility = Visibility.Collapsed;
            OtpDialogSecond.Content = T("Закрыть");
            OtpDialogSecond.Focus();
            return;
        }
        if (input.Title.Length == 0) OtpDialogTitle.Focus(); else OtpDialogMain.Focus();
    }
}
