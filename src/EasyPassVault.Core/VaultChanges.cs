namespace EasyPassVault.Core;

/// <summary>Where a folder is, what it is called and how it looks after saving.</summary>
public sealed record FolderState(string Name, string ParentId, string? Color = null, string? Icon = null);

/// <summary>One unsaved edit of a folder: its final state, or null when it is deleted. An unknown id is a new folder.</summary>
public sealed record FolderChange(string Id, FolderState? State);

/// <summary>
/// Everything that waits for "Save", written to the file in one operation. Each part tells the final state, not the steps:
/// the order of writing is chosen by <see cref="VaultSession.SaveChanges"/>.
/// </summary>
public sealed record VaultChanges
{
    public IReadOnlyList<VaultItem> Items { get; init; } = [];
    /// <summary>They go to the basket when <see cref="SaveOptions.Basket"/> says so, otherwise they are deleted for good.</summary>
    public IReadOnlyList<string> DeletedItems { get; init; } = [];
    /// <summary>Deleted for good, from the basket or from their folders.</summary>
    public IReadOnlyList<string> PurgedItems { get; init; } = [];
    /// <summary>Out of the basket: the item and the folder it goes to. An item that was edited after that is in <see cref="Items"/> too.</summary>
    public IReadOnlyDictionary<string, string> ReturnedItems { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<OtpChange> Codes { get; init; } = [];
    public IReadOnlyList<FolderChange> Folders { get; init; } = [];

    /// <summary>For an item to which the user has returned a former version before saving: the key of that version.</summary>
    public IReadOnlyDictionary<string, string> Restored { get; init; } = new Dictionary<string, string>();

    /// <summary>Delete all former versions of all entries and files. It is one change, and it comes before all the others.</summary>
    public bool ForgetHistory { get; init; }

    /// <summary>How many things change, however many fields of each: the version of the vault grows by this number.</summary>
    public int Count => Items.Count + DeletedItems.Count + PurgedItems.Count + ReturnedItems.Keys.Count(id => Items.All(item => item.Id != id)) + Codes.Count + Folders.Count + (ForgetHistory ? 1 : 0);
}

public static class VaultFolders
{
    /// <summary>
    /// The folders as they will be after saving: the root first, then parents before their children, with full paths.
    /// The order of the vault is kept, new folders come last on their level.
    /// </summary>
    public static IReadOnlyList<FolderInfo> Apply(IReadOnlyList<FolderInfo> saved, IEnumerable<FolderChange> changes)
    {
        var root = saved[0];
        var states = new List<(string Id, FolderState State)>(saved.Skip(1).Select(folder => (folder.Id, new FolderState(folder.DisplayName, folder.ParentId ?? root.Id, folder.Color, folder.Icon))));
        foreach (var change in changes)
        {
            int index = states.FindIndex(folder => folder.Id == change.Id);
            if (change.State is null) { if (index >= 0) states.RemoveAt(index); }
            else if (index >= 0) states[index] = (change.Id, change.State);
            else states.Add((change.Id, change.State));
        }
        var children = states.ToLookup(folder => folder.State.ParentId);
        var result = new List<FolderInfo> { root };
        void Visit(string parentId, string prefix)
        {
            foreach (var (id, state) in children[parentId])
            {
                string name = prefix.Length == 0 ? state.Name : prefix + " / " + state.Name;
                result.Add(new(id, name, parentId, state.Name, state.Color, state.Icon));
                Visit(id, name);
            }
        }
        Visit(root.Id, "");
        return result;
    }

    /// <summary>Whether a folder may go into another one: not the root, not into itself or its own subfolder.</summary>
    public static bool CanMove(IReadOnlyList<FolderInfo> folders, string id, string destinationId)
    {
        var parents = folders.ToDictionary(folder => folder.Id, folder => folder.ParentId);
        if (!parents.TryGetValue(id, out string? parent) || parent is null || !parents.ContainsKey(destinationId)) return false;
        for (string? current = destinationId; current is not null; current = parents.GetValueOrDefault(current))
            if (current == id) return false;
        return true;
    }
}
