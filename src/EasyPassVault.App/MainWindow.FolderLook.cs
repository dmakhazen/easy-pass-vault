using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// Colours and icons of folders (window-folder-colors.html): the parts of the folder menu that choose them. A choice is an
// ordinary unsaved edit of the folder. The menu stays open, so colours can be tried one after another.
public partial class MainWindow
{
    private static readonly Dictionary<string, string> FolderColorNames = new()
    {
        ["green"] = "Зелёный", ["blue"] = "Синий", ["violet"] = "Фиолетовый", ["pink"] = "Розовый", ["red"] = "Красный", ["orange"] = "Оранжевый", ["gray"] = "Серый"
    };

    private readonly Dictionary<string, ToggleButton> folderColorChoices = [], folderIconChoices = [];
    private readonly TextBlock folderColorTitle = new(), folderIconTitle = new();
    private readonly MenuItem folderColorOff = new() { StaysOpenOnClick = true }, folderColorAbove = new() { StaysOpenOnClick = true };
    /// <summary>Everything in the menu about the look of a folder: the root has none.</summary>
    private FrameworkElement[] folderLookParts = [];

    private static FolderState StateOf(FolderInfo folder) => new(folder.DisplayName, folder.ParentId ?? "", folder.Color, folder.Icon);

    private void InitFolderLook()
    {
        var styles = new ResourceDictionary { Source = new Uri("/easy-pass-vault;component/FolderLookStyles.xaml", UriKind.Relative) };
        Style Style(string key) => (Style)styles[key]!;
        folderColorTitle.Style = folderIconTitle.Style = Style("FolderMenuTitle");

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 3, 2, 6) };
        foreach (string color in FolderLooks.Colors)
        {
            var choice = new ToggleButton { Style = Style("FolderColorChoice"), Margin = new Thickness(0, 0, 5, 0) };
            choice.SetResourceReference(BackgroundProperty, FolderGlyph.BrushOf(color));
            choice.Click += (_, _) => ChooseFolderColor(color);
            folderColorChoices[color] = choice;
            colors.Children.Add(choice);
        }
        var icons = new WrapPanel { Width = 8 * 31, Margin = new Thickness(3, 2, 3, 3), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (string icon in FolderLooks.Icons)
        {
            var choice = new ToggleButton { Style = Style("FolderIconChoice"), Content = new FolderGlyph { Icon = icon, Width = 18, Height = 18 } };
            choice.Click += (_, _) => ChooseFolderIcon(icon);
            folderIconChoices[icon] = choice;
            icons.Children.Add(choice);
        }
        MenuItem Part(TextBlock title, Panel choices)
        {
            var part = new StackPanel();
            part.Children.Add(title);
            part.Children.Add(choices);
            return new MenuItem { Style = Style("FolderMenuPart"), Header = part };
        }
        folderColorOff.Click += (_, _) => ClearFolderColor();
        folderColorAbove.Click += (_, _) => TakeColorFromAbove();
        folderLookParts = [new Separator(), Part(folderColorTitle, colors), folderColorOff, folderColorAbove, new Separator(), Part(folderIconTitle, icons)];
        // After "Rename", before the line above "Delete folder".
        int place = FolderMenu.Items.IndexOf(FolderMenuRename) + 1;
        foreach (var part in folderLookParts) FolderMenu.Items.Insert(place++, part);
        FolderMenu.Closed += (_, _) => { if (FolderMenu.PlacementTarget is Button more) more.Tag = null; };
    }

    /// <summary>"⋯" keeps its spot while the menu is open, and the menu stands to the right of it: the tree stays in sight.</summary>
    private void MarkFolderMenu(UIElement target)
    {
        bool more = target is Button;
        FolderMenu.HorizontalOffset = more ? 9 : 0;
        FolderMenu.VerticalOffset = more ? -2 : 0;
        if (target is Button button) button.Tag = "Open";
    }

    /// <summary>The selected folder as it is now and the one above it. Null: nothing is selected, or it is the root.</summary>
    private (FolderInfo Folder, FolderInfo Above)? LookedAt =>
        displayedFolders.FirstOrDefault(folder => folder.Id == folderId) is { ParentId: { } parentId } folder ? (folder, displayedFolders.First(above => above.Id == parentId)) : null;

    /// <summary>Keeps the menu in step with the selected folder and with the language.</summary>
    private void UpdateFolderLook()
    {
        FolderMenuDelete.Opacity = FolderMenuDelete.IsEnabled || !Themes.IsDefault ? 1 : 0.5; // Its own red does not turn pale by itself.
        FolderMenuDelete.Foreground = FolderMenuDelete.IsEnabled || Themes.IsDefault ? Paint.BadInk : Paint.DisabledInk;
        var look = session is { HasFolderLooks: true, IsViewOnly: false } ? LookedAt : null;
        foreach (var part in folderLookParts) part.Visibility = look is null ? Visibility.Collapsed : Visibility.Visible;
        if (look is not var (folder, above)) return;
        folderColorTitle.Text = T("Цвет папки");
        folderIconTitle.Text = T("Значок папки");
        void Show(Dictionary<string, ToggleButton> choices, string chosen, Func<string, string> name)
        {
            foreach (var (word, choice) in choices)
            {
                choice.IsChecked = word == chosen;
                choice.ToolTip = T(name(word));
                AutomationProperties.SetName(choice, T(name(word)));
            }
        }
        Show(folderColorChoices, folder.ShownColor, color => FolderColorNames[color]);
        Show(folderIconChoices, folder.ShownIcon, FolderGlyph.NameOf);
        foreach (var choice in folderIconChoices.Values)
        {
            ((FolderGlyph)choice.Content).Color = folder.ShownColor;
            choice.SetResourceReference(ForegroundProperty, FolderGlyph.BrushOf(folder.ShownColor));
        }
        folderColorOff.Header = T("Убрать цвет");
        folderColorOff.IsEnabled = folder.ShownColor != FolderLooks.NoColor;
        folderColorAbove.Header = T("Как у папки «{0}»").Replace("{0}", Shorten(above.DisplayName, 30)).Replace("_", "__"); // "_" would mark a key of the menu.
        folderColorAbove.Visibility = above.ShownColor == FolderLooks.NoColor ? Visibility.Collapsed : Visibility.Visible;
        folderColorAbove.IsEnabled = folder.Color is not null;
    }

    private void ChooseFolderColor(string color) => EditFolderLook((folder, _) => folder with { Color = color }, folder => T("Папка «{0}»: {1} цвет").Replace("{1}", T(FolderColorNames[color]).ToLower(UiCulture)));
    private void ChooseFolderIcon(string icon) => EditFolderLook((folder, _) => folder with { Icon = icon == FolderLooks.OrdinaryIcon ? null : icon }, _ => T("Папка «{0}»: значок «{1}»").Replace("{1}", T(FolderGlyph.NameOf(icon))));
    private void ClearFolderColor() => EditFolderLook((folder, above) => folder with { Color = FolderLooks.WithoutColor(above) }, _ => T("Папка «{0}»: без цвета"));
    private void TakeColorFromAbove() => EditFolderLook((folder, _) => folder with { Color = null }, above => T("Папка «{0}»: цвет как у папки «{1}»").Replace("{1}", above.DisplayName));

    /// <param name="status">Gets the folder above; "{0}" is the name of the edited one.</param>
    private void EditFolderLook(Func<FolderState, FolderInfo, FolderState> edit, Func<FolderInfo, string> status)
    {
        if (busy || session is not { HasFolderLooks: true, IsViewOnly: false } vault || LookedAt is not var (folder, above)) { UpdateFolderLook(); return; }
        StageFolder(vault, folder.Id, edit(StateOf(folder), above));
        // The open item stays open: its folder only looks different.
        RefreshLists();
        UpdateSaveState();
        Status.Text = status(above).Replace("{0}", folder.DisplayName);
    }

    /// <summary>
    /// When only colours or icons differ, the rows stay and take them: the tree keeps its place and "⋯" its menu.
    /// False: the tree has to be built again.
    /// </summary>
    private bool KeepTree(FolderInfo[] folders)
    {
        static FolderInfo Plain(FolderInfo folder) => new(folder.Id, folder.Name, folder.ParentId, folder.LeafName);
        if (displayedFolders.SequenceEqual(folders)) return true;
        if (!displayedFolders.Select(Plain).SequenceEqual(folders.Select(Plain))) return false;
        foreach (var folder in folders) folderNodes[folder.Id].Tag = folder;
        displayedFolders = folders;
        return true;
    }

    // ----- In the list of unsaved edits and in the history -----

    private FolderGlyph GlyphOf(string id)
    {
        // A deleted folder is only in the file.
        var folder = session is { } vault ? CurrentFolders(vault).Concat(FolderLooks.Resolve(vault.Folders)).FirstOrDefault(folder => folder.Id == id) : null;
        return new() { Icon = folder?.ShownIcon ?? FolderLooks.OrdinaryIcon, Color = folder?.ShownColor ?? FolderLooks.NoColor, Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    private IEnumerable<ChangedField> LookChanges(VaultSession vault, FolderInfo was, string id)
    {
        var before = FolderLooks.Resolve(vault.Folders);
        var after = CurrentFolders(vault);
        var now = after.First(folder => folder.Id == id);
        if (was.Color != now.Color) yield return new(FieldKind.Short, T("Цвет"), ColorWords(was, before), ColorWords(now, after));
        if (was.Icon != now.Icon) yield return new(FieldKind.Short, T("Значок"), IconWords(was), IconWords(now));

        string ColorWords(FolderInfo folder, IReadOnlyList<FolderInfo> all) =>
            folder.Color is null && all.First(above => above.Id == folder.ParentId) is { ShownColor: not FolderLooks.NoColor } above ? T("как у папки «{0}»").Replace("{0}", above.DisplayName)
            : folder.Color is null or FolderLooks.NoColor ? T("без цвета") : FolderColorNames.TryGetValue(folder.Color, out string? name) ? T(name) : folder.Color;
        string IconWords(FolderInfo folder) => folder.Icon is null ? T(FolderGlyph.NameOf(FolderLooks.OrdinaryIcon)) : FolderLooks.Icons.Contains(folder.Icon) ? T(FolderGlyph.NameOf(folder.Icon)) : folder.Icon;
    }

    /// <summary>A folder can be moved or renamed and get another look in one save: it is one line.</summary>
    private string FolderActionText(JournalEntry entry)
    {
        string? look = (entry.Fields.Contains('c'), entry.Fields.Contains('i')) switch
        {
            (true, true) => T("изменены цвет и значок"), (true, false) => T("изменён цвет папки"), (false, true) => T("изменён значок папки"), _ => null
        };
        string? place = entry.Action switch { JournalAction.Moved => T("папка перемещена"), JournalAction.Edited when look is not null => null, _ => T("папка переименована") };
        return string.Join(", ", new[] { place, look }.OfType<string>());
    }
}
