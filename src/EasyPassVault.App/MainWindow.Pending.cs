using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// Every edit of the vault waits for "Save": fields, texts, attachments, dates, moved and deleted items, one-time codes and
// folders. Until then only these collections change, the file does not. SaveChanges writes them all in one operation.
public partial class MainWindow
{
    /// <summary>Deleted items as they were in the file, without passwords: for the list of changes only.</summary>
    private readonly Dictionary<string, VaultItem> deletedItems = [];
    /// <summary>Folders whose name, place or existence differs from the file. State: null when deleted. Original: null when new.</summary>
    private readonly Dictionary<string, (FolderState? State, FolderInfo? Original)> pendingFolders = [];

    /// <summary>"Delete…" in the settings: all former versions go away with the next save.</summary>
    private bool historyForgotten;

    // Fields, so the tests can answer the question and see an error without a window on the screen.
    private Func<string, string, bool> askYesNo = null!;
    private Action<string> reportError = null!;

    private int PendingCount => pendingItems.Count + deletedItems.Count + purgedItems.Count + ReturnedOnly + pendingFolders.Count + pendingCodes.Count + (historyForgotten ? 1 : 0);

    private void InitPending()
    {
        askYesNo = (message, title) => MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        showVersionsWindow = window => { window.Owner = this; return window.ShowDialog() == true; };
        reportError = message => MessageBox.Show(this, message, "easy-pass-vault", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private VaultChanges PendingChanges => new()
    {
        Items = pendingItems.Values.Select(pending => pending.Item).ToArray(),
        DeletedItems = deletedItems.Keys.ToArray(),
        PurgedItems = purgedItems.Keys.ToArray(),
        ReturnedItems = new Dictionary<string, string>(returnedItems),
        Codes = PendingCodeChanges,
        ForgetHistory = historyForgotten,
        Restored = restoredVersions.Where(pair => pendingItems.ContainsKey(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value.Key),
        Folders = pendingFolders.Select(pair => new FolderChange(pair.Key, pair.Value.State)).ToArray()
    };

    private void ClearPending()
    {
        pendingItems.Clear();
        restoredVersions.Clear();
        returnedValues.Clear();
        deletedItems.Clear();
        purgedItems.Clear();
        purgedBySetting.Clear();
        returnedItems.Clear();
        pendingFolders.Clear();
        pendingCodes.Clear();
        historyForgotten = false;
        formerQuery = null;
        ForgetVaultSize();
        changeOrder.Clear();
    }

    /// <summary>The folders as they will be after saving; the first is the root.</summary>
    private IReadOnlyList<FolderInfo> CurrentFolders(VaultSession vault) => FolderLooks.Resolve(pendingFolders.Count == 0 ? vault.Folders
        : VaultFolders.Apply(vault.Folders, pendingFolders.Select(pair => new FolderChange(pair.Key, pair.Value.State))));

    // ----- The history of versions -----

    /// <summary>Until "Save" the versions are still in the file: giving up the edits gives them back.</summary>
    private void ForgetHistory()
    {
        if (busy || session is null || LookOnly || session.FormerVersions == 0) return;
        historyForgotten = true;
        ForgetFormerSearch();
        restoredVersions.Clear(); // There will be no version to switch back to; the returned values stay as an edit.
        if (oldShown is not null) ShowPresent(); else RefreshLists();
        UpdateSaveState();
        RefreshHistory();
        Status.Text = T("Прежние версии удалены. До сохранения файл не изменится");
    }

    // ----- Folders -----

    /// <summary>A folder that came back to what it is in the file is not an edit any more.</summary>
    private void StageFolder(VaultSession vault, string id, FolderState? state)
    {
        var original = pendingFolders.TryGetValue(id, out var pending) ? pending.Original : vault.Folders.FirstOrDefault(folder => folder.Id == id);
        if (state is null ? original is null : original is not null && state == StateOf(original)) pendingFolders.Remove(id);
        else pendingFolders[id] = (state, original);
    }

    private void AddFolder(string name, string parentId)
    {
        if (busy || session is not { IsViewOnly: false } vault || string.IsNullOrWhiteSpace(name)) return;
        StageFolder(vault, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), new(name.Trim(), parentId));
        FoldersEdited("Папка добавлена. Нажмите «Сохранить», чтобы записать в файл");
        folderNodes[parentId].IsExpanded = true;
    }

    private void RenameFolder(string id, string name)
    {
        if (busy || session is not { IsViewOnly: false } vault || string.IsNullOrWhiteSpace(name)) return;
        var folder = CurrentFolders(vault).First(folder => folder.Id == id);
        if (folder.ParentId is null) return;
        StageFolder(vault, id, StateOf(folder) with { Name = name.Trim() });
        FoldersEdited("Папка переименована. Нажмите «Сохранить», чтобы записать в файл");
    }

    private void MoveFolder(string id, string destinationId)
    {
        if (busy || session is not { IsViewOnly: false } vault) return;
        var folders = CurrentFolders(vault);
        if (!VaultFolders.CanMove(folders, id, destinationId)) return;
        StageFolder(vault, id, StateOf(folders.First(folder => folder.Id == id)) with { ParentId = destinationId });
        folderId = id;
        FoldersEdited("Папка перемещена. Нажмите «Сохранить», чтобы записать в файл");
    }

    private void DeleteFolder(string id)
    {
        if (busy || session is not { IsViewOnly: false } vault) return;
        StageFolder(vault, id, null);
        folderId = "";
        FoldersEdited("Папка удалена. До сохранения файл не изменится");
    }

    private void FoldersEdited(string status)
    {
        draft = original = null; // Edits of the open item stay staged.
        RefreshLists();
        ShowDraft();
        Status.Text = T(status);
    }

    /// <summary>
    /// An edit is taken back in the editor, and the folder the item had in the file is deleted among the unsaved edits:
    /// the folder comes back too, otherwise the item would have no place.
    /// </summary>
    private bool RestoreFolder(string id)
    {
        bool restored = false;
        for (string? next = id; next is not null && pendingFolders.TryGetValue(next, out var pending) && pending.State is null; next = pending.Original!.ParentId)
        {
            pendingFolders.Remove(next);
            restored = true;
        }
        return restored;
    }

    // ----- Items -----

    /// <summary>The open item leaves the lists. One that was never saved disappears, another one waits for "Save".</summary>
    private void DeleteOpenItem()
    {
        if (busy || session is not { IsViewOnly: false } vault || draft is null) return;
        string title = TitleOf(draft);
        bool saved = original is not null;
        pendingItems.Remove(draft.Id);
        // One that has just been taken out of the basket goes back there, with its former date.
        if (saved && !returnedItems.Remove(draft.Id)) deletedItems[draft.Id] = vault.GetItem(draft.Id).WithoutPassword();
        draft = original = null;
        RefreshLists();
        ShowDraft();
        Status.Text = saved ? T("Удалено: «{0}». Файл хранилища изменится после «Сохранить»").Replace("{0}", title) : T("Элемент удалён. До сохранения файл не изменится");
    }
}
