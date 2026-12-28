using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using EasyPassVault.Core;
using Path = System.Windows.Shapes.Path;

namespace EasyPassVault.App;

// The formats of the vault (window-vault-formats.html): the question when a file of the former format is opened, the button for
// those who said "Not now", the table in "Version" and the window about a file that is newer than the program. All of them are made from the list
// in VaultFormats, nothing here names a format or what it has. They use the small window of MainWindow.Update.cs.
public partial class MainWindow
{
    /// <summary>The file was written by a newer version: everything is shown and copied, nothing is edited.</summary>
    private bool LookOnly => session is { IsViewOnly: true };
    /// <summary>The open item is only to look at: it is deleted, or the whole file is.</summary>
    private bool ReadingOpen => DeletedOpen || LookOnly && draft is not null && oldShown is null;
    /// <summary>What the open vault can hold; without one everything.</summary>
    private VaultFeatures Features => session?.Features ?? VaultFeatures.All;

    private void InitFormats()
    {
        FormatButton.Click += (_, _) => AskForFormat();
        FormatStrip.Click += (_, _) => AskForFormat();
        SettingsFormatButton.Click += async (_, _) => { if (await LeaveSettings()) AskForFormat(); };
    }

    private void ApplyFormatTexts()
    {
        FormatButton.Content = FormatStrip.Content = SettingsFormatButton.Content = T("Обновить формат");
        SettingsFormatText.Text = T("Серые настройки доступны в формате {0}").Replace("{0}", VaultFormats.Latest.Name);
        ShowFormat();
    }

    /// <summary>The parts of the window that this format does not have.</summary>
    private void ShowFormat()
    {
        static Visibility When(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        bool former = session is { CanUpgrade: true }, edits = !LookOnly;
        FormatButton.Visibility = When(former && !compact);
        FormatStrip.Visibility = When(former && compact);
        SettingsFormatLine.Visibility = When(former);
        OtpSectionButton.Visibility = OtpSectionLine.Visibility = When(Features.Codes);
        HistoryButton.Visibility = OldHistory.Visibility = When(Features.History);
        ExpiryLabelText.Visibility = ExpiryLine.Visibility = When(Features.Expiry);
        VersionsMenuItem.Visibility = When(session is not null && Features.Versions);
        AddFolderButton.Visibility = OldRestore.Visibility = When(edits);
        ListButtons.IsEnabled = edits;
        if (!edits) ListButtons.Visibility = BasketClear.Visibility = Visibility.Collapsed;
        OtpMenuRename.Visibility = OtpMenuDelete.Visibility = OtpMenuLine.Visibility = When(edits);
    }

    /// <summary>"v.12"; empty for a format without numbers.</summary>
    private static string NumberOf(VaultSession vault, int? version = null) => vault.Features.Versions ? VersionName(version ?? vault.Version) : "";

    /// <summary>Puts the number into the text, or takes its place out of it: "копия {0} записана" becomes "копия записана".</summary>
    private static string WithNumber(string text, string number)
    {
        if (number.Length > 0) return text.Replace("{0}", number);
        text = Regex.Replace(text.Replace("{0}", ""), @"[ \u00A0]{2,}", " ");
        text = Regex.Replace(text, @"([:：])\s*[,，、]\s*", "$1 ");
        return Regex.Replace(Regex.Replace(text, @"\s+([,.，。])", "$1"), @"^[\s,:;，：.。]+|[\s,:;，：]+$", "");
    }

    // ----- The question -----

    /// <summary>After opening. The question comes by itself once for a file; later there is the button.</summary>
    private void TellAboutFormat()
    {
        if (session is not { } vault) return;
        if (vault.IsNewerFormat) { Status.Text = T("Хранилище открыто для просмотра"); ShowUpdate(UpdateView.NewerFormat); return; }
        if (vault.CanUpgrade && !layout.RecentVaults.IsFormatAsked(vault.FilePath)) AskForFormat();
    }

    private void AskForFormat()
    {
        if (busy || UpdateOpen || session is not { CanUpgrade: true }) return;
        CloseChanges(); CloseExpiry(); ShowCopyBox(false);
        ShowUpdate(UpdateView.Format);
    }

    /// <summary>"Not now", the cross and Esc: the file stays as it is and is not asked about again.</summary>
    private void RefuseFormat()
    {
        if (session is { } vault && !layout.RecentVaults.IsFormatAsked(vault.FilePath))
        {
            layout = layout with { RecentVaults = layout.RecentVaults.WithFormatAsked(vault.FilePath) };
            WindowLayoutStore.Save(layoutPath, layout);
        }
        Status.Text = T("Формат не изменён");
    }

    private async Task UpgradeFormat()
    {
        if (busy || session is not { CanUpgrade: true } vault) return;
        CloseUpdate();
        updateFocusBefore = null;
        bool due = introductionDue;
        introductionDue = false; // Not over the reasons why the update did not work: then it comes with the next opening.
        await SaveVault(null, upgrade: true);
        if (vault.CanUpgrade || session != vault) return;
        // If an older file ever takes its place again, the question comes again.
        if (layout.RecentVaults.IsFormatAsked(vault.FilePath)) { layout = layout with { RecentVaults = layout.RecentVaults.WithFormatAsked(vault.FilePath, asked: false) }; WindowLayoutStore.Save(layoutPath, layout); }
        // Fields appear that were not read before, for example the date of an entry.
        if (draft is not null && GetVisibleItems(vault).Any(item => item.Id == draft.Id)) LoadDraft(vault, draft.Id);
        string said = Status.Text;
        UpdateVaultHeader();
        RefreshLists();
        ShowDraft();
        ForgetEditorUndo(); // Ctrl+Z would take the date back out of its field.
        RefreshSettings();
        Status.Text = said;
        introductionDue = due;
        Introduce();
    }

    private void ShowFormatOffer(VaultSession vault)
    {
        var formats = VaultFormats.All.Where(format => format.Number > vault.Format.Number).ToList();
        string main = System.IO.Path.GetFileName(vault.DamagedMain ?? vault.EditsPath);
        List<UIElement> parts =
        [
            Quiet(T("Файл в формате {0}. Новый формат: {1}.").Replace("{0}", vault.Format.Name).Replace("{1}", VaultFormats.Latest.Name)),
            Subhead("Появятся"), Columns(formats.SelectMany(format => format.Added)),
            Subhead("Записи, пароли, тексты и вложения останутся"),
            Files((main, T("формат {0}").Replace("{0}", ShortName(VaultFormats.Latest)), Paint.FileNew), (System.IO.Path.GetFileName(vault.FormerFormatPath), T("прежний файл, {0}").Replace("{0}", ShortName(vault.Format)), Paint.FileFormer))
        ];
        if (NeedsSaveDecision) parts.Add(Below(T("Несохранённые правки ({0}) тоже сохранятся.").Replace("{0}", PendingCount.ToString(UiCulture))));
        parts.Add(Below(T("Не изменяйте этот файл в программе 0.27 и старше: прежние версии текстов могут пропасть.")));
        Box(UpdateView.Format, parts, [Answer("Не сейчас", "Plain", LeaveUpdate), Answer("Обновить формат", "Primary", () => _ = UpgradeFormat())], title: "Обновить формат хранилища?");
    }

    private void ShowNewerFormat(VaultSession vault)
    {
        string known = VaultFormats.All.Count > 1 ? T("{0} и {1}").Replace("{0}", string.Join(", ", VaultFormats.All.SkipLast(1).Select(ShortName))).Replace("{1}", ShortName(VaultFormats.Latest)) : ShortName(VaultFormats.Latest);
        string file = vault.NewerFormatNumber is { } number ? T("Файл в формате {0}.").Replace("{0}", VaultFormats.NameOf(number)) : T("Номер формата этого файла прочитать не удалось.");
        Box(UpdateView.NewerFormat, [Quiet(file + " " + T("Программа {0} работает с {1}. Пароли можно посмотреть и скопировать, сохранить изменения нельзя.").Replace("{0}", AppVersionText).Replace("{1}", known))],
            [Answer("Открыть для просмотра", "Plain", LeaveUpdate), Answer("Обновить программу", "Primary", () => { CloseUpdate(); AppVersionClick(this, new RoutedEventArgs()); })], title: "Формат хранилища новее программы");
    }

    private static string ShortName(VaultFormat format) => "v" + format.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // ----- The table in "Version" -----

    /// <summary>What every format has; the one of the open vault is marked.</summary>
    private StackPanel FormatTable()
    {
        int? open = session is { } vault ? vault.IsNewerFormat ? 0 : vault.Format.Number : null;
        var table = new Grid();
        table.ColumnDefinitions.Add(new());
        foreach (var _ in VaultFormats.All) table.ColumnDefinitions.Add(new() { Width = new GridLength(compact ? 104 : 138) });
        Row([new TextBlock { Text = T("Что есть"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, .. VaultFormats.All.Select(format =>
        {
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = format.Name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            if (format.Number == open) name.Children.Add(new TextBlock { Text = T("открыт сейчас"), FontSize = 12, Foreground = NowInk, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            return (UIElement)name;
        })], head: true);
        foreach (var feature in VaultFormats.All.SelectMany(format => format.Added))
            Row([new TextBlock { Text = T(VaultFormats.NameOf(feature)), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, .. VaultFormats.All.Select(format =>
            {
                bool has = format.Has(feature);
                UIElement mark = has ? Tick() : new TextBlock { Text = T("нет"), Foreground = Paint.TextMissing, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(mark, format.Name + ", " + T(VaultFormats.NameOf(feature)) + ": " + T(has ? "есть" : "нет"));
                return mark;
            })]);
        var place = new StackPanel { Tag = "version-extra" };
        place.Children.Add(Subhead("Форматы хранилища"));
        place.Children.Add(new Border { Child = table, BorderBrush = Paint.ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 9, 0, 0), ClipToBounds = true });
        if (session is { IsNewerFormat: true, NewerFormatNumber: { } number }) place.Children.Add(Below(T("Открытый файл в формате {0}. Для него нужна более новая программа.").Replace("{0}", VaultFormats.NameOf(number))));
        return place;

        void Row(UIElement[] cells, bool head = false)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            for (int column = 0; column < cells.Length; column++)
            {
                bool mine = column > 0 && VaultFormats.All[column - 1].Number == open, last = column == cells.Length - 1;
                var cell = new Border
                {
                    Child = cells[column], Background = mine ? Paint.GoodBack : head ? Paint.Panel : Brushes.Transparent, BorderBrush = LineBrush, BorderThickness = new Thickness(column == 0 ? 0 : 1, row == 0 ? 0 : 1, 0, 0),
                    Padding = column == 0 ? new Thickness(11, 6, 8, 6) : new Thickness(4, 6, 4, 6), CornerRadius = head ? new CornerRadius(column == 0 ? 8 : 0, last ? 8 : 0, 0, 0) : default
                };
                TextElement.SetFontSize(cell, 13.5);
                Grid.SetRow(cell, row); Grid.SetColumn(cell, column);
                table.Children.Add(cell);
            }
        }
    }

    // ----- Parts -----

    private TextBlock Subhead(string text) => new() { Text = T(text), FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
    private static TextBlock Below(string text) { var words = Quiet(text); words.Margin = new Thickness(0, 12, 0, 0); return words; }

    private static Path Tick() => new() { Data = Geometry.Parse("M3,8.5 L6.5,12 L13,4.5"), Stroke = Paint.AccentMark, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The new features in two columns, in a narrow window in one.</summary>
    private Grid Columns(IEnumerable<VaultFeature> features)
    {
        var all = features.ToList();
        int columns = compact ? 1 : 2;
        var list = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        for (int n = 0; n < columns; n++) list.ColumnDefinitions.Add(new());
        for (int n = 0; n < all.Count; n++)
        {
            if (n % columns == 0) list.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var line = new DockPanel { Margin = new Thickness(0, 3, n % columns == columns - 1 ? 0 : 14, 3) };
            var tick = Tick();
            tick.Margin = new Thickness(0, 2, 9, 0); tick.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(tick, Dock.Left);
            line.Children.Add(tick);
            line.Children.Add(new TextBlock { Text = T(VaultFormats.NameOf(all[n])), FontSize = 14, TextWrapping = TextWrapping.Wrap });
            Grid.SetRow(line, n / columns); Grid.SetColumn(line, n % columns);
            list.Children.Add(line);
        }
        return list;
    }

    /// <summary>The two files there will be: the updated one and the former one.</summary>
    private static Border Files(params (string Name, string Note, Brush Color)[] files)
    {
        var rows = new StackPanel();
        for (int n = 0; n < files.Length; n++)
        {
            var (name, note, color) = files[n];
            var row = new DockPanel();
            var picture = new Path { Data = Geometry.Parse("M4,0 H20 L30,10 V36 A4,4 0 0 1 26,40 H4 A4,4 0 0 1 0,36 V4 A4,4 0 0 1 4,0 Z"), Fill = color, Stretch = Stretch.Uniform, Width = 18, Height = 22, Margin = new Thickness(0, 0, 13, 0), VerticalAlignment = VerticalAlignment.Center };
            var words = new TextBlock { Text = note, FontSize = 13.5, Foreground = n == 0 ? NowInk : QuietInk, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(picture, Dock.Left); DockPanel.SetDock(words, Dock.Right);
            row.Children.Add(picture); row.Children.Add(words);
            row.Children.Add(new TextBlock { Text = name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            rows.Children.Add(new Border { Child = row, Padding = new Thickness(13, 9, 13, 9), Background = n == 0 ? Paint.GoodBack : Brushes.Transparent, BorderBrush = LineBrush, BorderThickness = new Thickness(0, n == 0 ? 0 : 1, 0, 0), CornerRadius = n == 0 ? new CornerRadius(8, 8, 0, 0) : default });
        }
        return new Border { Child = rows, BorderBrush = Paint.ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 9, 0, 0) };
    }
}
