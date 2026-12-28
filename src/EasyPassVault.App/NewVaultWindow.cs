using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>
/// "Where should the file with passwords be kept?": the first window of a new vault (window-create-vault-2.html). It only looks at the
/// folder and writes nothing. What is wrong is told under the fields at once, and "Next" is off until it is put right.
/// </summary>
internal sealed class NewVaultWindow : Window
{
    private const double UsualWidth = 640, NarrowWidth = 560;
    private readonly Func<string, string> T;
    private readonly Func<string, string[]> namesOf;
    private readonly bool versions;
    private readonly int nextFiles;
    private readonly NewVaultPicture picture = new();
    private readonly TextBlock shownFolder = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border folderBox = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Background = Paint.Field, MinHeight = 37, Padding = new Thickness(11, 4, 11, 4) };
    private readonly TextBox name = new() { MaxLength = NewVaultFolder.MaxNameLength, Margin = new Thickness(0), MinHeight = 37, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Border mark = new() { BorderBrush = Paint.BadFill, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly TextBlock error = new() { Foreground = Paint.BadInk, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button next, other;
    private NewVaultFolder? read;
    private NewVaultProblem told; // Found while the vault was being made, when this look at the folder does not see it.
    private int reading;
    private bool closed;
    private string shown = ""; // The last of the names of the folder: it is on the picture.

    /// <param name="versions">The version in the name of the file; <paramref name="nextFiles"/>: how many previous files stay beside it.</param>
    /// <param name="found">What went wrong when the vault was being made there.</param>
    public NewVaultWindow(Window? owner, Func<string, string> translate, string folder, string vault, bool versions, int nextFiles, NewVaultProblem found, Func<Window, string, string?> chooseFolder, Func<string, string[]> namesOf)
    {
        UiFonts.Follow(this);
        Themes.Follow(this);
        (T, this.versions, this.nextFiles, this.namesOf, told) = (translate, versions, nextFiles, namesOf, found);
        Owner = owner; Title = T("Новое хранилище"); ChosenFolder = folder;
        Width = owner is { ActualWidth: > 0 and < 600 } ? 450 : UsualWidth + 16; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var parts = new StackPanel();
        var title = new TextBlock { Text = T("Где хранить файл с паролями?"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        parts.Children.Add(title);
        string about = T("Все пароли лежат в одном зашифрованном файле.");
        // By default files are added. Whoever has turned that off is reminded of it, and told what happens instead.
        about += " " + T(!versions ? "По умолчанию программа после каждого сохранения добавляет новый файл, а прежние хранит как копии. Сейчас это выключено в настройках."
            : nextFiles > 0 ? "В эту же папку программа будет добавлять новые файлы после каждого сохранения."
            : "После каждого сохранения новый файл заменяет прежний. По умолчанию программа хранит прежние файлы как копии, сейчас это выключено в настройках.");
        parts.Children.Add(new TextBlock { Text = about, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });

        parts.Children.Add(new TextBlock { Text = T("Папка"), Margin = new Thickness(0, 0, 0, 5) });
        var line = new DockPanel();
        var icon = new StartIcon { Data = Geometry.Parse("M0,3 a3,3 0 0 1 3,-3 h6 l3,3 h9 a3,3 0 0 1 3,3 v11 a3,3 0 0 1 -3,3 H3 a3,3 0 0 1 -3,-3 z"), Units = new Size(24, 20), Fill = Paint.FolderNone, Width = 18, Height = 15, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        line.Children.Add(icon); line.Children.Add(shownFolder);
        folderBox.Child = line;
        other = new Button { Content = T("Выбрать другую папку") };
        other.Click += (_, _) => { if (VaultCopyList.CleanFolder(chooseFolder(this, ChosenFolder)) is { } chosen) { ChosenFolder = chosen; told = NewVaultProblem.None; _ = Read(); } };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        row.Children.Add(other); row.Children.Add(folderBox);
        parts.Children.Add(row);

        parts.Children.Add(new TextBlock { Text = T("Название хранилища"), Margin = new Thickness(0, 0, 0, 5) });
        AutomationProperties.SetName(name, T("Название хранилища"));
        name.Text = vault;
        name.TextChanged += (_, _) => { told = NewVaultProblem.None; Look(); };
        var field = new Grid();
        field.Children.Add(name); field.Children.Add(mark);
        parts.Children.Add(field);

        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        var cancel = new Button { Content = T("Отмена"), IsCancel = true };
        cancel.Click += (_, _) => Close();
        next = new Button { Content = T("Дальше"), IsDefault = true, Style = (Style)FindResource("Primary") };
        next.Click += async (_, _) => await Accept();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(cancel); buttons.Children.Add(next);
        var foot = new DockPanel();
        foot.Children.Add(buttons);
        var place = new Border { Child = error };
        place.SizeChanged += (_, change) => { if (change.WidthChanged) KeepHeight(change.NewSize.Width); };
        foot.Children.Add(place);

        var inside = new StackPanel();
        inside.Children.Add(new Border { Background = Paint.CardGood, Child = picture });
        inside.Children.Add(parts);
        // On a low screen the fields scroll and the buttons stay in sight.
        MaxHeight = SystemParameters.WorkArea.Height;
        var page = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        page.Children.Add(foot);
        page.Children.Add(new ScrollViewer { Content = inside, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = page;
        // In a narrow window the button of the folder and the message have lines of their own.
        void Place(double width)
        {
            bool narrow = width < NarrowWidth; double side = narrow ? 18 : 28;
            picture.Close = narrow;
            picture.Height = picture.HeightFor(width);
            title.FontSize = narrow ? 20 : 23;
            parts.Margin = new Thickness(side, narrow ? 16 : 22, side, 0);
            other.Margin = narrow ? new Thickness(0, 6, 0, 0) : new Thickness(6, 0, 0, 0);
            other.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            DockPanel.SetDock(other, narrow ? Dock.Bottom : Dock.Right);
            foot.Margin = new Thickness(side, 10, side - 3, 18); // The buttons have an empty border of their own.
            DockPanel.SetDock(buttons, narrow ? Dock.Bottom : Dock.Right);
            place.Margin = narrow ? new Thickness(0, 0, 0, 8) : new Thickness(0, 0, 12, 0);
        }
        Place(Width - 16);
        page.SizeChanged += (_, change) => { if (change.WidthChanged) Place(change.NewSize.Width); };

        Closed += (_, _) => closed = true;
        Loaded += (_, _) => { if (next.IsEnabled) next.Focus(); else FocusProblem(); };
        // Whoever comes back from Explorer may have made the folder or taken the file away.
        Activated += (_, _) => { if (read is null) return; told = NewVaultProblem.None; _ = Read(); };
        ShowFolder([System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } last ? last : folder]);
        Look();
        _ = Read();
    }

    public string ChosenFolder { get; private set; }
    public string VaultName => name.Text;
    /// <summary>"Next" was pressed, and the folder was looked at once more.</summary>
    public bool Accepted { get; private set; }

    /// <summary>A disk or a network folder may answer after seconds: the window does not wait for it.</summary>
    private async Task Read()
    {
        int mine = ++reading;
        string folder = ChosenFolder;
        var (found, names) = await Task.Run(() => (NewVaultFolder.Read(folder), namesOf(folder)));
        if (mine != reading || closed) return;
        read = found;
        ShowFolder(names);
        Look();
    }

    private async Task Accept()
    {
        if (!next.IsEnabled) return;
        next.IsEnabled = false;
        int asked = reading + 1;
        await Read();
        if (closed || asked != reading) return;
        if (!next.IsEnabled) { FocusProblem(); return; }
        Accepted = true;
        Close();
    }

    private void ShowFolder(string[] names)
    {
        shown = names[^1];
        shownFolder.Text = string.Join(" › ", names);
        folderBox.ToolTip = ChosenFolder;
        AutomationProperties.SetName(other, T("Выбрать другую папку") + ". " + T("Папка") + ": " + shownFolder.Text);
    }

    private void Look()
    {
        var problem = told != NewVaultProblem.None ? told : read?.Check(name.Text) ?? NewVaultFolder.CheckName(NewVaultFolder.NameOf(name.Text));
        error.Text = TextOf(problem);
        TextOrder.Look(error); // The line keeps its size, so nothing else tells of the new words.
        bool folder = problem is NewVaultProblem.NoFolder or NewVaultProblem.NoAccess;
        folderBox.BorderBrush = folder ? Paint.BadFill : Paint.FieldLine;
        mark.Visibility = problem != NewVaultProblem.None && !folder ? Visibility.Visible : Visibility.Collapsed;
        bool focused = next.IsKeyboardFocused;
        next.IsEnabled = problem == NewVaultProblem.None;
        if (focused && !next.IsEnabled) FocusProblem();
        picture.Show(shown, NewVaultFolder.NameOf(name.Text), versions, versions ? nextFiles : 0, T("сейчас"), T(!versions ? "копии, выключены" : nextFiles > 0 ? "потом" : "по умолчанию, выключено"));
    }

    private void FocusProblem()
    {
        if (mark.Visibility != Visibility.Visible) { other.Focus(); return; }
        name.Focus();
        name.SelectAll();
    }

    private string TextOf(NewVaultProblem problem) => problem switch
    {
        NewVaultProblem.NoName => T("Введите название."),
        NewVaultProblem.BadCharacters => T("В названии нельзя: {0}").Replace("{0}", "\u200E" + string.Join(' ', NewVaultFolder.BadCharacters.ToCharArray()) + "\u200E"),
        NewVaultProblem.BadName => T("Windows не разрешает такое название. Введите другое."),
        NewVaultProblem.Taken => T("В этой папке уже есть хранилище с таким названием."),
        NewVaultProblem.NoFolder => T("Папка не найдена. Выберите другую."),
        NewVaultProblem.NoAccess => T("В эту папку нельзя записать файл. Выберите другую."),
        _ => ""
    };

    /// <summary>The place of the longest message is kept, so the buttons do not move while the user types.</summary>
    private void KeepHeight(double width)
    {
        var probe = new TextBlock { FontFamily = error.FontFamily, FontSize = error.FontSize, TextWrapping = TextWrapping.Wrap };
        double most = 0;
        foreach (var problem in Enum.GetValues<NewVaultProblem>()) { probe.Text = TextOf(problem); probe.Measure(new Size(width, double.PositiveInfinity)); most = Math.Max(most, probe.DesiredSize.Height); }
        error.MinHeight = most;
    }
}
