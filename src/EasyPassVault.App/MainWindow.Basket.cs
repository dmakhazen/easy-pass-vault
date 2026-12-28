using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// The basket (window-delete-undo.html): deleted entries and files under the folders, the pane that shows one of them only to look at,
// and the strip under the list with what was deleted since the last save. Deleting, returning and deleting for good are ordinary unsaved
// edits. Only a save counts the days; nothing is deleted by opening a vault or by looking at the basket.
public partial class MainWindow
{
    private const string BasketId = "basket"; // Folder ids are hexadecimal, so this one is free, like OtpSectionId.

    /// <summary>Items of the basket that go back: the folder of each.</summary>
    private readonly Dictionary<string, string> returnedItems = [];
    /// <summary>Items that are deleted for good, as they were in the file, without passwords.</summary>
    private readonly Dictionary<string, VaultItem> purgedItems = [];
    /// <summary>Those of <see cref="purgedItems"/> that go because the user does not keep deleted things any more: they can still be returned.</summary>
    private readonly HashSet<string> purgedBySetting = [];
    private bool deletedShown; // The pane holds a deleted item: its password must not stay there afterwards.
    private Action? askYes;

    private int BasketDays => layout.BasketDays ?? WindowLayout.DefaultBasketDays;
    private BasketOptions BasketTerms => new(BasketDays, layout.BasketDays is not null, T("Корзина"));
    private bool KeepsDeleted => session is { HasBasket: true } && BasketDays > 0;
    private bool BasketOpen => folderId == BasketId;
    private bool AskOpen => AskLayer.Visibility == Visibility.Visible;
    private int ReturnedOnly => returnedItems.Keys.Count(id => !pendingItems.ContainsKey(id));

    /// <summary>What lies in the basket after the unsaved edits.</summary>
    private List<BasketItem> BasketNow(VaultSession vault)
    {
        var items = vault.Basket.Where(item => !returnedItems.ContainsKey(item.Item.Id) && !purgedItems.ContainsKey(item.Item.Id)).ToList();
        if (KeepsDeleted) items.AddRange(deletedItems.Values.Select(item => new BasketItem(item, DateTime.UtcNow, BasketDays)));
        return items;
    }

    /// <summary>The items that go back, in their new folders, with the edits made since.</summary>
    private IEnumerable<VaultItem> ReturnedNow(VaultSession vault) => returnedItems.Count == 0 ? [] : vault.Basket.Where(item => returnedItems.ContainsKey(item.Item.Id))
        .Select(item => pendingItems.TryGetValue(item.Item.Id, out var pending) ? pending.Item.WithoutPassword() : item.Item with { FolderId = returnedItems[item.Item.Id] });

    private bool IsDeleted(string id) => deletedItems.ContainsKey(id) || purgedItems.ContainsKey(id) ||
        session is { } vault && !returnedItems.ContainsKey(id) && vault.Basket.Any(item => item.Item.Id == id);
    private bool DeletedOpen => draft is not null && oldShown is null && IsDeleted(draft.Id);

    /// <summary>Where an item goes back: the folder it was in, and the root when that one is gone. The root is always there and is named on the button.</summary>
    private FolderInfo ReturnFolder(VaultSession vault, VaultItem item)
    {
        var folders = CurrentFolders(vault);
        return folders.FirstOrDefault(folder => folder.Id == item.FolderId) ?? vault.Folders.FirstOrDefault(folder => deletedItems.ContainsKey(item.Id) && folder.Id == item.FolderId) ?? folders[0];
    }

    private string FolderTitle(FolderInfo folder) => folder.ParentId is null ? T("Корень хранилища") : folder.DisplayName;

    // ----- The row under the folders, the list, the strip -----

    /// <summary>Called with every refresh of the lists, before the rows are shown.</summary>
    private void RefreshBasket(VaultSession vault, IReadOnlyList<BasketItem> basket)
    {
        bool seen = KeepsDeleted || basket.Count > 0; // What another program or another computer has put there is never out of sight.
        BasketArea.Visibility = seen ? Visibility.Visible : Visibility.Collapsed;
        BasketButton.Tag = BasketOpen && !Searching ? "Selected" : null;
        Marks.Dim(BasketButton, Searching);
        BasketName.Text = T("Корзина");
        BasketName.FontWeight = BasketOpen && !Searching ? FontWeights.SemiBold : FontWeights.Normal;
        BasketCount.Text = basket.Count.ToString(UiCulture);
        AutomationProperties.SetName(BasketButton, T("Корзина") + ": " + basket.Count.ToString(UiCulture));
        bool open = BasketOpen && !Searching;
        ListButtons.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        BasketClear.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        BasketClear.Content = T("Очистить корзину");
        BasketClear.IsEnabled = basket.Count > 0;
        BasketEmpty.Text = T("Корзина пуста.");
        BasketEmpty.Visibility = open && basket.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        FreshRows.Children.Clear();
        var fresh = deletedItems.Values.Concat(purgedItems.Values.Where(item => purgedBySetting.Contains(item.Id))).ToList();
        FreshDeleted.Visibility = fresh.Count > 0 && !open ? Visibility.Visible : Visibility.Collapsed;
        if (FreshDeleted.Visibility == Visibility.Visible) foreach (var item in fresh) FreshRows.Children.Add(FreshRow(item));
    }

    private DockPanel FreshRow(VaultItem item)
    {
        var row = new DockPanel { MinHeight = 33 };
        var back = new Button { Content = T("Вернуть"), Style = (Style)FindResource("Mini"), FontSize = 13, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(back, T("Вернуть") + ": " + TitleOf(item));
        back.Click += (_, _) => ReturnItem(item.Id);
        DockPanel.SetDock(back, Dock.Right);
        row.Children.Add(back);
        var words = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = TitleOf(item) };
        string[] text = T("Удалено: {0}").Split("{0}");
        words.Inlines.Add(text[0]);
        words.Inlines.Add(new System.Windows.Documents.Run(TitleOf(item)) { FontWeight = FontWeights.SemiBold });
        words.Inlines.Add(text[^1]);
        row.Children.Add(words);
        return row;
    }

    /// <summary>The second line of a row in the basket.</summary>
    private string BasketLine(VaultSession vault, BasketItem item) => vault.DaysLeft(item, BasketTerms) switch
    {
        null => T("Удалено в другой программе"), 0 => T("Удалится при сохранении"),
        int days => Plural(days, "Удалится через {0} день", "Удалится через {0} дня", "Удалится через {0} дней")
    };

    /// <summary>The basket stands right under the last folder; when there are many, the folders scroll and it stays in sight.</summary>
    private void FolderAreaSizeChanged(object sender, SizeChangedEventArgs e) => FolderList.MaxHeight = Math.Max(60, FolderArea.ActualHeight - BasketArea.ActualHeight);

    private void BasketClick(object sender, RoutedEventArgs e) => SelectFolder(BasketId);

    /// <summary>Opens the basket with the item selected.</summary>
    private void ShowInBasket(string id)
    {
        if (busy || session is not { } vault || BasketNow(vault).All(item => item.Item.Id != id)) return;
        SelectFolder(BasketId);
        ItemList.SelectedItem = ItemList.Items.OfType<VaultItem>().FirstOrDefault(item => item.Id == id);
    }

    // ----- One deleted item -----

    private void ShowDeleted(VaultSession vault, VaultItem item)
    {
        deletedShown = true;
        if (item.Id != oldPasswordOf) (oldPasswordOf, oldPasswordHidden, oldPasswordShown) = (item.Id, false, layout.AlwaysShowPasswords);
        var folder = ReturnFolder(vault, item);
        OldNote.Visibility = Visibility.Collapsed;
        BasketActions.Visibility = LookOnly ? Visibility.Collapsed : Visibility.Visible;
        BasketReturn.Content = new TextBlock { Text = T("Вернуть в «{0}»").Replace("{0}", Shorten(FolderTitle(folder), 40)), TextWrapping = TextWrapping.Wrap };
        BasketPurge.Content = T("Удалить сейчас");
        OldTitle.Text = TitleOf(item);
        OldTitle.ToolTip = TitleOf(item);
        OldFolder.Text = folder.ParentId is null ? T("Корень хранилища") : folder.Name;
        OldFolder.ToolTip = OldFolder.Text;
        int count = historyForgotten ? 0 : vault.HistoryCount(item.Id);
        OldHistoryLabel.Text = " " + T("История · {0}").Replace("{0}", count.ToString(UiCulture));
        OldHistory.IsEnabled = count > 0;
        ShowOldFields(item, '-', []);
    }

    private void HideDeleted()
    {
        OldNote.Visibility = Visibility.Visible;
        BasketActions.Visibility = Visibility.Collapsed;
        OldHistory.IsEnabled = true;
        if (!deletedShown) return;
        deletedShown = false;
        (oldPasswordOf, oldPasswordShown) = (null, false);
        BasketReturn.Content = null; // The name of the folder.
        OldFolder.Text = "";
        OldFolder.ToolTip = null;
        if (oldShown is null) DropOld();
    }

    private void BasketReturnClick(object sender, RoutedEventArgs e) { if (draft is not null) ReturnItem(draft.Id); }

    /// <param name="destination">The folder an item was dropped on; otherwise it goes where it was.</param>
    private void ReturnItem(string id, string? destination = null)
    {
        if (busy || session is not { IsViewOnly: false } vault || !IsDeleted(id)) return;
        FolderInfo folder;
        if (deletedItems.TryGetValue(id, out var item))
        {
            // Nothing has happened in the file yet: the deletion is taken back, and with it the folder if it was deleted after that.
            deletedItems.Remove(id);
            RestoreFolder(item.FolderId);
            folder = CurrentFolders(vault).First(one => one.Id == item.FolderId);
        }
        else
        {
            if (vault.Basket.FirstOrDefault(one => one.Item.Id == id) is not { } there) return; // Deleted for good straight from its folder.
            folder = destination is null ? ReturnFolder(vault, there.Item) : CurrentFolders(vault).First(one => one.Id == destination);
            purgedItems.Remove(id);
            purgedBySetting.Remove(id);
            returnedItems[id] = folder.Id;
        }
        updating = true; Search.Clear(); updating = false;
        LeaveOtpSection();
        folderId = folder.Id;
        LoadDraft(vault, id);
        string title = TitleOf(draft!);
        RefreshLists();
        ShowDraft();
        if (destination is not null && destination != folder.Id) { MoveItemDraft(id, destination); folder = CurrentFolders(vault).First(one => one.Id == destination); }
        Status.Text = T("«{0}» снова в папке «{1}»").Replace("{1}", FolderTitle(folder)).Replace("{0}", title);
    }

    private void BasketPurgeClick(object sender, RoutedEventArgs e)
    {
        if (busy || draft is not { } item) return;
        Ask(T("Удалить «{0}» сейчас?").Replace("{0}", Shorten(TitleOf(item), 80)),
            T(item.Kind == ItemKind.Text ? "После «Сохранить» вернуть этот файл и прежние версии будет нельзя." : "После «Сохранить» вернуть эту запись и прежние версии будет нельзя."), "Удалить сейчас",
            () => Purge([item.Id], T("Удалено из корзины: «{0}». Файл хранилища изменится после «Сохранить»").Replace("{0}", TitleOf(item))));
    }

    private void BasketClearClick(object sender, RoutedEventArgs e)
    {
        if (busy || session is not { } vault || BasketNow(vault) is not { Count: > 0 } items) return;
        string names = string.Join(", ", items.Take(3).Select(item => T("«{0}»").Replace("{0}", Shorten(TitleOf(item.Item), 60)))) + (items.Count > 3 ? " " + T("и ещё {0}").Replace("{0}", (items.Count - 3).ToString(UiCulture)) : "");
        Ask(T("Очистить корзину?"), T("Удалятся навсегда: {0}. После «Сохранить» вернуть их будет нельзя.").Replace("{0}", names), "Очистить",
            () => Purge(items.Select(item => item.Item.Id).ToList(), T("Корзина очищена. Файл хранилища изменится после «Сохранить»")));
    }

    private void Purge(IReadOnlyList<string> ids, string status)
    {
        if (busy || session is not { IsViewOnly: false } vault) return;
        foreach (var item in BasketNow(vault).Where(item => ids.Contains(item.Item.Id))) { deletedItems.Remove(item.Item.Id); purgedItems[item.Item.Id] = item.Item; }
        draft = original = null;
        RefreshLists();
        ShowDraft();
        Status.Text = status;
    }

    /// <summary>
    /// The setting was changed. "No": what was deleted here goes with the next save and can be returned until then; what another
    /// program has deleted stays. Any other number takes that back.
    /// </summary>
    private void ApplyBasketSetting()
    {
        if (session is not { IsViewOnly: false } vault) return;
        foreach (string id in purgedBySetting) purgedItems.Remove(id);
        purgedBySetting.Clear();
        if (KeepsDeleted) return;
        foreach (var item in BasketNow(vault).Where(item => item.DeletedAt is not null)) { purgedItems[item.Item.Id] = item.Item; purgedBySetting.Add(item.Item.Id); }
        if (DeletedOpen) draft = original = null;
    }

    // ----- The question over the window -----

    private void Ask(string title, string text, string yes, Action action)
    {
        AskTitle.Text = title;
        AskText.Text = text;
        AskNo.Content = T("Оставить");
        AskYes.Content = T(yes);
        AutomationProperties.SetName(AskBox, title);
        askYes = action;
        AskLayer.Visibility = Visibility.Visible;
        AskNo.Focus(); // The safe answer.
    }

    private void CloseAsk()
    {
        askYes = null;
        AskLayer.Visibility = Visibility.Collapsed;
        AskTitle.Text = AskText.Text = "";
        AskBox.ClearValue(AutomationProperties.NameProperty);
    }

    /// <summary>The vault is closed: no names of it stay in the parts of the basket.</summary>
    private void ClearBasket()
    {
        CloseAsk();
        FreshRows.Children.Clear();
        FreshDeleted.Visibility = BasketArea.Visibility = BasketClear.Visibility = BasketEmpty.Visibility = Visibility.Collapsed;
        BasketCount.Text = "";
        BasketReturn.Content = null;
        BasketButton.ClearValue(AutomationProperties.NameProperty);
    }

    private void AskNoClick(object sender, RoutedEventArgs e) => CloseAsk();
    private void AskYesClick(object sender, RoutedEventArgs e) { var action = askYes; CloseAsk(); action?.Invoke(); }
    private void AskKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; CloseAsk(); } }

    // ----- Words -----

    /// <summary>What happened to a deleted or returned item, for the history of the vault; null for any other line.</summary>
    private string? BasketActionText(JournalEntry entry)
    {
        bool file = entry.Target == JournalTarget.File;
        return entry switch
        {
            { Action: JournalAction.Moved, WasKey: JournalEntry.FromBasket } => T(file ? "возвращён из корзины" : "возвращена из корзины"),
            { Action: JournalAction.Deleted, Fields: JournalEntry.ToBasket } => T(file ? "перемещён в корзину" : "перемещена в корзину"),
            { Action: JournalAction.Deleted, Fields: JournalEntry.ByTime } => T(file ? "удалён из корзины по сроку" : "удалена из корзины по сроку"),
            { Action: JournalAction.Deleted, Fields: JournalEntry.ForGood } => T(file ? "удалён навсегда" : "удалена навсегда"),
            _ => null
        };
    }
}
