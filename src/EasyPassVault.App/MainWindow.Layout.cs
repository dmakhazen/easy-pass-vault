using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// Window geometry, the Compact / Wide view and the draggable borders between the three areas.
// Reading and writing the settings file is done by WindowLayoutStore; this part only applies the numbers.
public partial class MainWindow
{
    private string layoutPath = Path.Combine(AppContext.BaseDirectory, WindowLayout.FileName);
    private WindowLayout layout = new();
    private bool compact;
    private bool shown;
    private (bool Compact, bool EditorOnly)? appliedAreas;

    private static WindowLayout.Area Screens => new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
        SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    private void RestoreWindowLayout()
    {
        layout = FirstStart.Load(layoutPath).Normalize(Screens);
        compact = layout.Compact;
        itemSort = layout.DefaultItemSort;
        ApplyWindowSize();
        if (layout.Left is { } left && layout.Top is { } top)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        if (layout.Maximized) WindowState = WindowState.Maximized;
        ApplyViewMode();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        shown = true;
    }

    private void ApplyWindowSize()
    {
        MinWidth = compact ? WindowLayout.MinCompactWidth : WindowLayout.MinWideWidth;
        MinHeight = compact ? WindowLayout.MinHeight : 640;
        if (WindowState != WindowState.Normal) return;
        Width = compact ? layout.CompactWidth : layout.Width;
        Height = compact ? layout.CompactHeight : layout.Height;
        var screens = Screens;
        if (double.IsFinite(Left) && Left + Width > screens.Left + screens.Width)
            Left = Math.Max(screens.Left, screens.Left + screens.Width - Width);
    }

    /// <summary>Copies the current size, position and area widths into <see cref="layout"/>.</summary>
    private void RememberWindowLayout()
    {
        double width = Width, height = Height, left = Left, top = Top;
        if (WindowState != WindowState.Normal)
        {
            Rect restore = RestoreBounds;
            if (restore.IsEmpty) width = height = left = top = double.NaN;
            else (width, height, left, top) = (restore.Width, restore.Height, restore.Left, restore.Top);
        }
        if (double.IsFinite(width) && double.IsFinite(height))
            layout = compact ? layout with { CompactWidth = width, CompactHeight = height }
                : layout with { Width = width, Height = height };
        if (double.IsFinite(left) && double.IsFinite(top)) layout = layout with { Left = left, Top = top };
        RememberColumns();
        layout = layout with { Compact = compact, Maximized = WindowState == WindowState.Maximized };
    }

    private void RememberColumns()
    {
        if (appliedAreas is { Compact: false })
            layout = layout with { FoldersWidth = FoldersColumn.Width.Value, ListWidth = ListColumn.Width.Value };
    }

    private void SaveWindowLayout()
    {
        // A window that was never shown (startup check, offscreen tests) has nothing worth remembering.
        if (shown) WindowLayoutStore.Save(layoutPath, layout);
    }

    private void SetCompact(bool value)
    {
        if (value == compact) return;
        RememberWindowLayout();
        compact = value;
        if (compact && WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        ApplyWindowSize();
        ApplyViewMode();
        UpdateVaultHeader();
    }

    private void ApplyViewMode()
    {
        Visibility wideOnly = compact ? Visibility.Collapsed : Visibility.Visible;
        Visibility compactOnly = compact ? Visibility.Visible : Visibility.Collapsed;
        SaveShortcut.Visibility = SaveFillingShortcut1.Visibility = SaveFillingShortcut2.Visibility = LockLabel.Visibility =
            GeneratorLabel.Visibility = wideOnly;
        LockIcon.Visibility = BackButton.Visibility = OldBack.Visibility = compactOnly;
        if (!searchStrip) CompactFolderPicker.Visibility = compactOnly;
        LockButton.Style = GeneratePasswordButton.Style = (Style)FindResource(compact ? "HeaderIcon" : "Header");
        HeaderBar.Padding = new Thickness(compact ? 12 : 16, 0, compact ? 12 : 16, 0);
        HeaderName.Margin = compact ? new Thickness(9, 0, 2, 0) : new Thickness(14, 0, 6, 0);
        EditorFields.Margin = OldFields.Margin = compact ? new Thickness(16, 12, 2, 14) : new Thickness(26, 18, 10, 20); // Beside them is the place of the scroll bar.
        TitleField.FontSize = OldTitle.FontSize = compact ? 19 : 22;
        RefreshHistory();
        ShowSaving(); // The window with the steps, if it is open, has another place in the other view.
        CloseExpiry();
        UpdateTitleMarks();
        CloseChanges();
        ApplyOtpViewMode();
        ShowFormat();
        ApplyAreas();
    }

    /// <summary>Wide: folders, list and editor side by side. Compact: the list, or the opened item in its place.</summary>
    private void ApplyAreas()
    {
        ApplyOtpArea();
        var wanted = (compact, compact && draft is not null);
        if (appliedAreas == wanted) { ApplySearchStrip(); return; }
        RememberColumns();
        appliedAreas = wanted;
        bool editorOnly = wanted.Item2;
        FoldersPane.Visibility = FoldersSplitter.Visibility = ListSplitter.Visibility =
            compact ? Visibility.Collapsed : Visibility.Visible;
        ApplySearchStrip();
        EditorPane.Visibility = compact && !editorOnly ? Visibility.Collapsed : Visibility.Visible;
        var star = new GridLength(1, GridUnitType.Star);
        var none = new GridLength(0);
        if (compact)
        {
            FoldersColumn.MinWidth = RestColumn.MinWidth = ListColumn.MinWidth = EditorColumn.MinWidth = 0;
            FoldersColumn.Width = none;
            ListColumn.Width = editorOnly ? none : star;
            EditorColumn.Width = editorOnly ? star : none;
            return;
        }
        FoldersColumn.MinWidth = WindowLayout.MinFoldersWidth;
        ListColumn.MinWidth = WindowLayout.MinListWidth;
        EditorColumn.MinWidth = WindowLayout.MinEditorWidth;
        FoldersColumn.Width = new GridLength(layout.FoldersWidth);
        ListColumn.Width = new GridLength(layout.ListWidth);
        EditorColumn.Width = star;
        RestColumn.MinWidth = layout.ListWidth + WindowLayout.MinEditorWidth;
        // The window may still have its previous (compact) size here: fit only after the next layout pass.
        Dispatcher.BeginInvoke(FitColumns, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Keeps the editor at least at its minimum width after a drag or a window resize.</summary>
    private void FitColumns()
    {
        if (appliedAreas is not { Compact: false }) return;
        double folders = FoldersColumn.Width.Value, list = ListColumn.Width.Value;
        if (Workspace.ActualWidth > 0)
            (folders, list) = WindowLayout.FitColumns(Workspace.ActualWidth, folders, list);
        if (folders != FoldersColumn.Width.Value) FoldersColumn.Width = new GridLength(folders);
        if (list != ListColumn.Width.Value) ListColumn.Width = new GridLength(list);
        // The folder border may take room from the editor only, never push the list out of the window.
        RestColumn.MinWidth = list + WindowLayout.MinEditorWidth;
    }

    private void SplitterDragCompleted(object sender, DragCompletedEventArgs e) => FitColumns();
    private void WorkspaceSizeChanged(object sender, SizeChangedEventArgs e) => FitColumns();

    private void MenuClick(object sender, RoutedEventArgs e)
    {
        MainMenu.PlacementTarget = sender as UIElement ?? MenuButton; // The first start screen has its own button.
        MainMenu.IsOpen = true;
    }

    // The order is a view setting: it never reaches the vault.
    private void ApplySortTexts()
    {
        SortByName.Content = T("А→Я");
        SortByDate.Content = T("По дате");
        SortByName.IsChecked = itemSort == ItemSort.NameAscending;
        SortByDate.IsChecked = itemSort == ItemSort.ModifiedNewest;
        System.Windows.Automation.AutomationProperties.SetName(SortByName, T("Сортировка") + ": " + T("А→Я"));
        System.Windows.Automation.AutomationProperties.SetName(SortByDate, T("Сортировка") + ": " + T("По дате"));
        FolderSortButton.Content = T(layout.FolderSort == FolderSort.NameDescending ? "Я→А" : "А→Я");
    }

    private void SortByNameClick(object sender, RoutedEventArgs e) => SetItemSort(ItemSort.NameAscending);
    private void SortByDateClick(object sender, RoutedEventArgs e) => SetItemSort(ItemSort.ModifiedNewest);

    /// <summary>Until the program is closed; the setting stays as it is.</summary>
    private void SetItemSort(ItemSort sort)
    {
        bool changed = !busy && sort != itemSort;
        if (changed) itemSort = sort;
        ApplySortTexts(); // A click on the chosen button must not uncheck it.
        if (!changed || session is null) return;
        RefreshLists();
        UpdateSearchMarks(center: false);
    }

    private void SetFolderSort(FolderSort sort)
    {
        if (busy || sort == layout.FolderSort) return;
        layout = layout with { FolderSort = sort };
        ApplySortTexts();
        if (session is not null) RefreshLists();
    }

    private void FolderSortClick(object sender, RoutedEventArgs e) =>
        SetFolderSort(layout.FolderSort == FolderSort.NameDescending ? FolderSort.NameAscending : FolderSort.NameDescending);

    private void CompactFolderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && ((ComboBox)sender).SelectedItem is FolderInfo folder) SelectFolder(folder.Id);
    }

    private void BackToListClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        // Edits stay staged in pendingItems, exactly as when another folder is selected.
        draft = original = null;
        RefreshLists();
        ShowDraft();
        // The search is still on: the caret goes back to it, and Enter goes on from the item that was open.
        if (Searching) { UpdateSearchMarks(center: false); Search.Focus(); Search.CaretIndex = Search.Text.Length; }
    }
}
