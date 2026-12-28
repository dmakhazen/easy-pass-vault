using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The screen "File V12 does not open" (versions-mockup.html): the typed password has opened past files next to it, so it is the
// file that is damaged. The found versions stay decrypted only while this screen is shown.
public partial class MainWindow
{
    private sealed record DamagedVault(string Path, int Known, IReadOnlyList<VaultSession> Past);

    private DamagedVault? damagedVault;

    private void ShowDamaged(DamagedVault found)
    {
        damagedVault = found;
        closedAfterMinutes = 0; // The words about closing by time were about something else.
        Welcome.Visibility = Visibility.Collapsed;
        DamagedPane.Visibility = Visibility.Visible;
        VaultName.Text = T("Хранилище не открыто");
        Status.Text = "";
        string fileName = Path.GetFileName(found.Path), shown = found.Known > 0 ? VersionName(found.Known) : fileName;
        // Windows was stopped while the file was replaced, and at least one of the two files was decrypted and is whole. That the data
        // is intact is said only then; if neither opens, it is a damaged file like any other.
        bool unfinished = !File.Exists(found.Path) && found.Past.Any(past => past.IsOfUnfinishedSave), unsure = found.Past.All(past => past.MayBeOtherVault);
        // Neither the file nor a broken save of it: somebody has deleted, moved or renamed it.
        bool missing = !File.Exists(found.Path) && !unfinished, onlyFormer = found.Past.All(past => past.IsFormerFile);
        if (unfinished || missing) shown = fileName;
        DamagedTitle.Text = T(unfinished ? "Сохранение файла {0} прервалось" : missing ? "Файл {0} не найден" : "Файл {0} не открывается").Replace("{0}", shown);
        DamagedText.Text = T(unfinished ? "Программа или компьютер остановились во время сохранения. Данные целы. Откройте последнюю версию, она снова станет файлом {0}."
            : missing && onlyFormer ? "Рядом есть прежний файл: программа сохранила его перед обновлением формата. Более поздних правок в нём нет."
            : missing ? "Введённый главный пароль подошёл к копиям, которые лежат рядом. Откройте копию, которая читается: при сохранении программа запишет её содержимое в файл {0}."
            : unsure ? "Пароль неверный или файл повреждён. Этот пароль подошёл к файлам с похожим названием. Это могут быть другие хранилища."
            : "Введённый главный пароль подошёл к предыдущим копиям хранилища. Значит, пароль верный, а файл {0} повреждён. Откройте копию, которая читается.").Replace("{0}", shown);
        DamagedRows.Children.Clear();
        DamagedRows.Children.Add(DamagedRow(found.Known > 0 && !unfinished && !missing ? VersionName(found.Known) : "—", fileName, unfinished || missing ? T("файл не найден") : unsure ? "" : T("Повреждён. Программа его не меняет и не удаляет"), WasInk, new Border
        {
            Background = Paint.BadBack, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = T("не читается"), FontSize = 12, Foreground = WasInk }, Visibility = unfinished || missing ? Visibility.Collapsed : Visibility.Visible
        }));
        foreach (var past in found.Past)
        {
            string saved = past.LastSavedAt is { } at ? at.ToLocalTime().ToString("g", UiCulture) : "";
            string about = past.MayBeOtherVault ? T("возможно, другое хранилище") : past.Features.Versions && found.Known > past.Version ? Older(found.Known - past.Version) : "";
            var open = new Button { Content = (T("Открыть") + " " + NumberOf(past)).Trim(), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)FindResource(past == found.Past[0] && !past.MayBeOtherVault ? "Primary" : "Plain") };
            open.Click += (_, _) => OpenPastVersion(past);
            DamagedRows.Children.Add(DamagedRow(past.Features.Versions ? VersionName(past.Version) : "—", Path.GetFileName(past.FilePath), Join(saved, T("читается"), past.IsFormerFile ? T("прежний файл, {0}").Replace("{0}", ShortName(past.Format)) : "", about).Replace(" · ", " \u200E·\u200E ") /* in Arabic the date and the number would run together */, QuietInk, open));
        }
    }

    private static Border DamagedRow(string version, string name, string info, Brush infoInk, FrameworkElement action)
    {
        var row = new DockPanel();
        var number = new TextBlock { Text = version, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = NowInk, MinWidth = 44, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(number, Dock.Left);
        action.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(number);
        row.Children.Add(action);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name });
        text.Children.Add(new TextBlock { Text = info, FontSize = 12, Foreground = infoInk, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(text);
        return new Border { Child = row, Background = Paint.Field, BorderBrush = LineBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8) };
    }

    private void OpenPastVersion(VaultSession past)
    {
        if (busy || damagedVault is null) return;
        CloseDamaged(keep: past);
        // A file of an unfinished save gets the main name back, another vault is simply opened, and a file
        // that is gone is not there: nothing damaged is left to speak of.
        bool ordinary = past.FinishReplacement() || past.DamagedMain is not { } main || !File.Exists(main);
        session = past;
        EnterWorkspace();
        TellAboutFormat();
        if (!ordinary && !past.IsNewerFormat) Status.Text = WithNumber(T("Открыта предыдущая копия {0}. Повреждённый файл останется рядом"), NumberOf(past));
    }

    /// <summary>The decrypted versions that were not chosen do not stay in memory.</summary>
    private void CloseDamaged(VaultSession? keep = null)
    {
        if (damagedVault is not { } shown) return;
        damagedVault = null;
        foreach (var past in shown.Past) if (!ReferenceEquals(past, keep)) past.Dispose();
        DamagedPane.Visibility = Visibility.Collapsed;
        DamagedRows.Children.Clear();
        DamagedTitle.Text = DamagedText.Text = "";
    }

    private void DamagedPasswordClick(object sender, RoutedEventArgs e)
    {
        if (busy || damagedVault is not { } shown) return;
        CloseDamaged();
        welcomePath = shown.Path;
        Welcome.Visibility = Visibility.Visible;
        UpdateVaultHeader();
        UpdateWelcome();
        FocusWelcomePassword();
    }

    private void DamagedOtherFileClick(object sender, RoutedEventArgs e)
    {
        DamagedPasswordClick(sender, e);
        OpenClick(sender, e);
    }

    private int PastFilesKept => layout is { VersionInFileName: true, KeepPastFiles: true } ? layout.PastFiles : 0;
}
