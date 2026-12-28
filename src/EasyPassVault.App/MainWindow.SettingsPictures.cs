using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The small examples under the settings, "Now" and "After" in the questions, and the explanation of the history
// (window-settings-final.html). All names and values in them are made up; nothing is taken from the vault.
public partial class MainWindow
{
    private enum ChipKind { Plain, New, Gone }

    private static readonly Brush ChipLine = Paint.ChipLine, GoneLine = Paint.BadLineStrong, OldPart = Paint.PictureOld;
    private static readonly Geometry FileIcon = Geometry.Parse("M4,2 H9.5 L12.5,5 V14 H4 Z M9.5,2 V5 H12.5");

    // ----- Parts -----

    private static WrapPanel Line(params UIElement[] parts)
    {
        var line = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        foreach (var part in parts) { if (part is FrameworkElement { Margin: { Left: 0, Right: 0 } } one) one.Margin = new Thickness(0, 1, 5, 1); line.Children.Add(part); }
        return line;
    }

    private static TextBlock Words(string text) => new() { Text = text, FontSize = 12, Foreground = QuietInk, VerticalAlignment = VerticalAlignment.Center };
    private static TextBlock Words(params Inline[] text) { var block = Words(""); block.Inlines.AddRange(text); return block; }
    private static Path Drawing(Geometry data, double size = 13) => new() { Data = data, Stroke = TextBrush, StrokeThickness = 1.2, Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };

    private static FrameworkElement Chip(string text, ChipKind kind = ChipKind.Plain, bool file = false) => Chip(new TextBlock { Text = text }, kind, file);

    private static FrameworkElement Chip(TextBlock text, ChipKind kind = ChipKind.Plain, bool file = false)
    {
        text.FontSize = 12;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Foreground = kind switch { ChipKind.New => Paint.OnAccent, ChipKind.Gone => WasInk, _ => TextBrush };
        if (kind == ChipKind.Gone) text.TextDecorations = TextDecorations.Strikethrough;
        UIElement inside = text;
        if (file)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Drawing(FileIcon);
            icon.Stroke = text.Foreground;
            icon.Margin = new Thickness(0, 0, 4, 0);
            row.Children.Add(icon);
            row.Children.Add(text);
            inside = row;
        }
        var box = new Border { Child = inside, CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
            Background = kind switch { ChipKind.New => Paint.AccentDeep, ChipKind.Gone => Brushes.Transparent, _ => Paint.Surface }, BorderBrush = kind switch { ChipKind.New => Paint.AccentDeep, ChipKind.Gone => Brushes.Transparent, _ => ChipLine } };
        if (kind != ChipKind.Gone) return box;
        var dashed = new Grid { VerticalAlignment = VerticalAlignment.Center };
        dashed.Children.Add(new Rectangle { Stroke = GoneLine, StrokeThickness = 1, StrokeDashArray = [3, 2], RadiusX = 5, RadiusY = 5 });
        dashed.Children.Add(box);
        return dashed;
    }

    /// <summary>Text with the first letters marked, as the search marks them.</summary>
    private static TextBlock MarkedWord(string found, string rest)
    {
        var text = new TextBlock();
        text.Inlines.Add(Marks.Found(found));
        text.Inlines.Add(new Run(rest));
        return text;
    }

    private FrameworkElement SearchField(string text)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Drawing((Geometry)FindResource("SearchIcon"), 12);
        icon.Margin = new Thickness(0, 0, 5, 0);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        return new Border { Child = row, MinWidth = 84, Background = Paint.Surface, BorderBrush = Paint.HelpRing, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 2, 9, 2), VerticalAlignment = VerticalAlignment.Center };
    }

    private static T1 Pale<T1>(T1 element, bool pale) where T1 : UIElement { Marks.Off(element, pale, 0.42); return element; }
    private static string V(int version) => "v" + version.ToString(CultureInfo.InvariantCulture);

    // ----- Under the settings -----

    private StackPanel AttachmentPicture(int limit)
    {
        var rows = new StackPanel();
        foreach (var (name, kilobytes) in new[] { ("скан.pdf", 800), ("видео.mp4", 20 * 1024) })
        {
            bool stays = limit < 0 || kilobytes <= limit * 1024;
            string size = kilobytes < 1024 ? T("{0} КБ").Replace("{0}", kilobytes.ToString(UiCulture)) : T("{0} МБ").Replace("{0}", (kilobytes / 1024).ToString(UiCulture));
            rows.Children.Add(Line(Chip(T(name) + " " + size, stays ? ChipKind.Plain : ChipKind.Gone), Words(T(stays ? "останется в истории" : "не останется"))));
        }
        return rows;
    }

    private WrapPanel AlphabetsPicture(bool on) => Line(SearchField("tg"), Words("→"), Chip(MarkedWord("TG", " " + T("рабочий"))), on ? Chip(MarkedWord("ТГ", " " + T("личный"))) : Chip("ТГ " + T("личный"), ChipKind.Gone));
    private WrapPanel KeyboardPicture(bool on) => Pale(Line(SearchField("щкфсду"), Words("→"), Chip(MarkedWord("Oracle", ""))), !on);

    private WrapPanel FormerPicture(bool on) => Pale(Line(SearchField("sample-user"), Words("→"), Chip(T("Почта Example")),
        new Border { Background = (Brush)FindResource("PendingSaveBackground"), CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = "v.4", FontSize = 12, Foreground = WarningBrush } }), !on);

    private WrapPanel SavingPicture(SaveView view)
    {
        StackPanel Way(UIElement picture, string caption, bool chosen)
        {
            var way = new StackPanel { Margin = new Thickness(0, 2, 14, 0) };
            way.Children.Add(picture);
            way.Children.Add(Words(T(caption)));
            return Pale(way, !chosen);
        }
        var button = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 3, 14, 4), HorizontalAlignment = HorizontalAlignment.Left,
            Background = new LinearGradientBrush([Marks.Stop(Paint.PictureFilled, 0.6), Marks.Stop(Paint.PictureRest, 0.6)], 0),
            Child = new TextBlock { Text = T("Сохранить"), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Paint.OnAccent } };
        var steps = new StackPanel();
        foreach (string step in new[] { "✓ " + T("Новый файл записан"), "✓ " + T("Файл проверен"), "… " + T("Замена старого файла") }) steps.Children.Add(new TextBlock { Text = step, FontSize = 12 });
        var box = new Border { Child = steps, BorderBrush = ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Background = Paint.Surface, Padding = new Thickness(9, 3, 9, 4), HorizontalAlignment = HorizontalAlignment.Left };
        var both = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        both.Children.Add(Way(button, "на кнопке", view == SaveView.Button));
        both.Children.Add(Way(box, "в окошке", view == SaveView.Steps));
        return both;
    }

    private StackPanel NamePicture(bool on)
    {
        var rows = new StackPanel();
        void Add(string label, TextBlock name, bool chosen)
        {
            var words = Words(T(label));
            words.MinWidth = 72;
            rows.Children.Add(Pale(Line(words, Chip(name)), !chosen));
        }
        var numbered = new TextBlock();
        numbered.Inlines.AddRange(new Inline[] { new Run("demo-vault"), Marks.Found("_v12"), new Run(".kdbx") });
        Add("Включено", numbered, on);
        Add("Выключено", new TextBlock { Text = "demo-vault.kdbx" }, !on);
        return rows;
    }

    /// <summary>What lies in the folder: the vault and its previous copies.</summary>
    private Border FilesPicture(bool versionInName, int copies)
    {
        var grid = new Grid();
        foreach (var width in new[] { 18.0, 142.0 }) grid.ColumnDefinitions.Add(new() { Width = new GridLength(width) });
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        void Add(string name, string what, bool main)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var icon = Drawing(FileIcon);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            var file = new TextBlock { Text = name, FontSize = 12, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 1, 6, 1) };
            var words = Words(what);
            foreach (var (element, column) in new (UIElement, int)[] { (icon, 0), (file, 1), (words, 2) }) { Grid.SetRow(element, row); Grid.SetColumn(element, column); if (element != icon || name.Length > 0) grid.Children.Add(element); }
            if (name.Length == 0) Grid.SetColumn(words, 1);
        }
        Add(versionInName ? "demo-vault_v12.kdbx" : "demo-vault.kdbx", T("хранилище"), true);
        for (int n = 0; n < Math.Min(copies, 3); n++) Add($"demo-vault_{V(11 - n)}.kdbx", T("копия"), false);
        if (copies > 3) Add("", T("и ещё {0}").Replace("{0}", (copies - 3).ToString(UiCulture)), false);
        return new Border { Child = grid, BorderBrush = ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Background = Paint.Surface, Padding = new Thickness(9, 4, 12, 4), Margin = new Thickness(0, 5, 0, 1), HorizontalAlignment = HorizontalAlignment.Left };
    }

    private WrapPanel CountPicture(int count)
    {
        var parts = new List<UIElement>();
        void Copies(int from, int to) { for (int n = from; n <= to; n++) parts.Add(Chip(V(n))); }
        string Goes(int n) => T("{0} удалится").Replace("{0}", V(n));
        if (count <= 5) { parts.Add(Chip(V(11 - count), ChipKind.Gone)); Copies(12 - count, 11); }
        else if (count == 10) { parts.Add(Chip(V(1), ChipKind.Gone)); Copies(2, 3); parts.Add(Words("…")); Copies(10, 11); }
        else { Copies(1, 2); parts.Add(Words("…")); Copies(10, 11); }
        parts.Add(Chip(V(12), ChipKind.New));
        parts.Add(Words(count <= 5 ? Goes(11 - count) : count == 10 ? Goes(1) : T("пока ничего не удаляется")));
        return Line([.. parts]);
    }

    private WrapPanel DiskPicture(Choices set)
    {
        string name = set.NameVersion ? "demo-vault_v12.kdbx" : "demo-vault.kdbx";
        return Pale(Line(Chip(name, file: true), Words(DriveName(VaultDrive() ?? @"C:\")), Words("→"), Chip(name, file: true), Words(DriveName(set.Folder ?? @"E:\"))), !set.Disk);
    }

    /// <summary>"disk E:" or "network folder".</summary>
    private string DriveName(string path) => VaultCopying.IsNetwork(path) ? T("сетевая папка") : T("диск {0}").Replace("{0}", DriveLetter(path));
    private static string DriveLetter(string path) => (System.IO.Path.GetPathRoot(path) ?? "").TrimEnd('\\', '/');

    // ----- "Now" and "After" -----

    /// <summary>What lies in the basket with the first number of days and is left with the second.</summary>
    private WrapPanel BasketRow(int from, int to)
    {
        var parts = new List<UIElement> { Words(T("удалено")) };
        foreach (var (days, text) in new[] { (2, "2 дня назад"), (15, "15 дней назад"), (60, "60 дней назад") })
            if (days <= from) parts.Add(Chip(T(text), days > to ? ChipKind.Gone : ChipKind.Plain));
        return Line([.. parts]);
    }

    private Grid NowAndAfter(UIElement now, UIElement after)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(8), new GridLength(1, GridUnitType.Star) }) grid.ColumnDefinitions.Add(new() { Width = width });
        void Add(string title, UIElement picture, Brush back, int column)
        {
            var side = new StackPanel();
            side.Children.Add(new TextBlock { Text = T(title), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
            side.Children.Add(picture);
            var box = new Border { Child = side, Background = back, CornerRadius = new CornerRadius(7), Padding = new Thickness(11, 8, 8, 9) };
            Grid.SetColumn(box, column);
            grid.Children.Add(box);
        }
        Add("Сейчас", now, Paint.GoodBack, 0);
        Add("После", after, Paint.BadBack, 2);
        return grid;
    }

    private static WrapPanel HistoryRow(bool stops) => Line([Chip("v.7"), Chip("v.8"), Chip("v.9"), .. stops ? new UIElement[] { Chip("v.10", ChipKind.Gone), Chip("v.11", ChipKind.New) } : [Chip("v.10", ChipKind.New)]]);

    /// <summary>One square is one former version, the dark one is the present. Of a great many only the first are drawn.</summary>
    private WrapPanel Squares(int gone, int left)
    {
        const int most = 100;
        var line = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        Rectangle Square(Brush? fill, bool dashed) => new() { Width = 11, Height = 11, RadiusX = 2, RadiusY = 2, Margin = new Thickness(0, 0, 3, 3), Fill = fill, Stroke = dashed ? Paint.GoneDash : null, StrokeThickness = dashed ? 1 : 0, StrokeDashArray = dashed ? [2, 1.5] : null };
        for (int n = 0; n < Math.Min(gone, most); n++) line.Children.Add(Square(null, true));
        for (int n = 0; n < Math.Min(left, most); n++) line.Children.Add(Square(OldPart, false));
        if (Math.Max(gone, left) > most) { var more = Words("+" + (Math.Max(gone, left) - most).ToString(UiCulture)); more.Margin = new Thickness(0, -3, 4, 0); line.Children.Add(more); }
        line.Children.Add(Square(NowInk, false));
        return line;
    }

    private WrapPanel LimitRow(int limit)
    {
        string Size(string text, int size) => T(text).Replace("{0}", size.ToString(UiCulture));
        ChipKind Kind(double megabytes) => limit < 0 || megabytes <= limit ? ChipKind.Plain : ChipKind.Gone;
        return Line(Chip("scan.pdf " + Size("{0} КБ", 800), Kind(0.8)), Chip("photo.png " + Size("{0} МБ", 4), Kind(4)), Chip("archive.zip " + Size("{0} МБ", 20), Kind(20)));
    }

    /// <param name="most">How many there are before the change: the rest of them is crossed out.</param>
    private WrapPanel FilesRow(int count, int most)
    {
        var parts = new List<UIElement>();
        for (int n = 0; n < Math.Min(5, most); n++) parts.Add(Chip(V(11 - n), n < count ? ChipKind.Plain : ChipKind.Gone, file: true));
        if (most > 5) parts.Add(count > 5 ? Words("+" + (count - 5).ToString(UiCulture)) : Words(new Run("+" + (most - 5).ToString(UiCulture)) { TextDecorations = TextDecorations.Strikethrough }));
        return Line([.. parts]);
    }

    /// <summary>The next save with previous copies and without: those already made stay, the replaced version does not.</summary>
    private WrapPanel KeptRow(bool stops) => Line([Chip(V(10), file: true), Chip(V(11), file: true), .. stops ? new UIElement[] { Chip(V(12), ChipKind.Gone, file: true), Chip(V(13), ChipKind.New) } : [Chip(V(12), ChipKind.New)]]);

    private StackPanel DiskRow(bool after)
    {
        var rows = new StackPanel();
        rows.Children.Add(Line(Words(T("хранилище")), Chip(after ? "v14" : "v13", ChipKind.New)));
        rows.Children.Add(after ? Line(Words(T("копия")), Chip("v13"), new FitText { Child = Words(T("больше не обновляется")) }) : Line(Words(T("копия")), Chip("v13", ChipKind.New)));
        return rows;
    }

    // ----- "History": what it is -----

    private void ShowHistoryHelp()
    {
        if (settingsDraft is null) return;
        var set = SettingsNew;
        string Day(int day, int month) => new DateTime(2026, month, day).ToString("dd.MM", CultureInfo.InvariantCulture);

        var list = new StackPanel();
        list.Children.Add(new Border { Background = Paint.Panel, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(6, 6, 0, 0), Padding = new Thickness(10, 4, 10, 4),
            Child = new TextBlock { Text = T("Запись «Почта»"), FontSize = 12, FontWeight = FontWeights.SemiBold } });
        var versionsShown = new[] { ("v.12", Day(27, 12), "новый пароль"), ("v.10", Day(3, 12), "добавлена заметка"), ("v.8", Day(12, 11), "запись создана") };
        for (int n = 0; n < versionsShown.Length; n++)
        {
            var (version, day, what) = versionsShown[n];
            var row = new Grid { MinHeight = 29, Margin = new Thickness(10, 0, 10, 0) };
            foreach (var width in new[] { new GridLength(20), new GridLength(40), new GridLength(46), new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new() { Width = width });
            // The line goes from the middle of the first dot to the middle of the last one.
            row.RowDefinitions.Add(new()); row.RowDefinitions.Add(new());
            foreach (int half in new[] { 0, 1 })
                if (!(n == 0 && half == 0) && !(n == versionsShown.Length - 1 && half == 1)) { var stem = new Rectangle { Width = 2, Fill = ChipLine, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(5, 0, 0, 0) }; Grid.SetRow(stem, half); row.Children.Add(stem); }
            var dot = new Ellipse { Width = 12, Height = 12, HorizontalAlignment = HorizontalAlignment.Left, Fill = n == 0 ? NowInk : Paint.Surface, Stroke = n == 0 ? NowInk : OldPart, StrokeThickness = 2 };
            var cells = new List<FrameworkElement> { dot, new TextBlock { Text = version, FontSize = 13, FontWeight = FontWeights.SemiBold }, Words(day), new TextBlock { Text = T(what), FontSize = 13, TextWrapping = TextWrapping.Wrap } };
            if (n == 0) cells.Add(new Border { Background = Paint.GoodBack, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 1, 7, 2), Child = new TextBlock { Text = T("нынешняя"), FontSize = 12, Foreground = NowInk } });
            for (int column = 0; column < cells.Count; column++) { cells[column].VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(cells[column], column); Grid.SetRowSpan(cells[column], 2); row.Children.Add(cells[column]); }
            list.Children.Add(row);
        }

        StackPanel Under(string caption, FrameworkElement chip) { var part = new StackPanel { Margin = new Thickness(0, 0, 10, 0) }; part.Children.Add(Words(caption)); chip.HorizontalAlignment = HorizontalAlignment.Left; part.Children.Add(chip); return part; }
        var compare = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
        compare.Children.Add(Under("v.10", Chip(T("старый пароль"))));
        compare.Children.Add(new TextBlock { Text = "→", Foreground = QuietInk, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 10, 2) });
        compare.Children.Add(Under("v.12, " + T("нынешняя"), Chip(T("новый пароль"), ChipKind.New)));
        // A picture of the button, not the button itself.
        compare.Children.Add(new Border { Background = Paint.Control, BorderBrush = Paint.ControlLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom, Child = new TextBlock { Text = T("Восстановить {0}").Replace("{0}", "v.10"), FontSize = 12 } });

        var bullets = new StackPanel();
        foreach (string text in new[] { set.History ? T("Хранится {0} версий каждой записи и каждого файла, более старые удаляются.").Replace("{0}", set.Versions.ToString(UiCulture)) : T("Сейчас история выключена: новые версии не добавляются."),
            T("История лежит внутри файла хранилища и зашифрована вместе с ним."), T("Если удалить запись, удалится и её история.") })
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 2) };
            var bullet = new TextBlock { Text = "•", Width = 16 };
            DockPanel.SetDock(bullet, Dock.Left);
            row.Children.Add(bullet);
            row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            bullets.Children.Add(row);
        }

        Border Block(string? text, UIElement picture, bool first = false)
        {
            var block = new StackPanel();
            if (text is not null) block.Children.Add(DialogText(T(text)));
            block.Children.Add(picture);
            return new Border { Child = block, BorderBrush = LineBrush, BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, first ? 0 : 11, 0, 0), Margin = new Thickness(0, first ? 0 : 12, 0, 0) };
        }
        ShowSettingsDialog(T("История записей и файлов"),
        [
            Block("Каждое сохранённое изменение записи или файла — новая версия. Старые версии остаются.", new Border { Child = list, BorderBrush = ChipLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 7, 0, 0) }, first: true),
            Block("Старую версию можно открыть, сравнить с нынешней и восстановить. Кнопка «История» находится над записью или файлом.", compare),
            Block("Если восстановить старую версию и изменить её, появится новая ветка. Версия v.12 при этом остаётся.", BranchPicture()),
            Block(null, bullets)
        ], [DialogButton("Понятно", "Primary", BackToSettings)], focus: 0);
    }

    /// <summary>v.8 — v.10 — v.12, and v.14 on a branch from v.10.</summary>
    private Canvas BranchPicture()
    {
        var canvas = new Canvas { Width = 300, Height = 92, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        canvas.Children.Add(new Path { Data = Geometry.Parse("M20,24 H172 M96,24 V50 Q96,70 116,70 H172"), Stroke = Paint.PictureLane, StrokeThickness = 2 });
        void Dot(double x, double y, bool now) { var dot = new Ellipse { Width = 14, Height = 14, Fill = now ? NowInk : Paint.Surface, Stroke = now ? NowInk : OldPart, StrokeThickness = 2 }; Canvas.SetLeft(dot, x - 7); Canvas.SetTop(dot, y - 7); canvas.Children.Add(dot); }
        void Name(string text, double x, double y, bool bold = false) { var name = new TextBlock { Text = text, FontSize = 12, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal }; Canvas.SetLeft(name, x); Canvas.SetTop(name, y); canvas.Children.Add(name); }
        foreach (var (x, name) in new[] { (20.0, "v.8"), (96.0, "v.10"), (172.0, "v.12") }) { Dot(x, 24, false); Name(name, x - name.Length * 3, 0); }
        Dot(172, 70, true);
        Name("v.14 " + T("нынешняя"), 184, 61, bold: true);
        System.Windows.Automation.AutomationProperties.SetName(canvas, T("Если восстановить старую версию и изменить её, появится новая ветка. Версия v.12 при этом остаётся."));
        return canvas;
    }
}
