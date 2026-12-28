using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EasyPassVault.Core;

namespace EasyPassVault.App;

// "Vault size" (window-vault-size.html): what takes up the space in the file. It opens from the settings and stays above them.
// The numbers are those of the saved file. The only edit made here is "Delete history…": like in the settings, it waits for "Save".
public partial class MainWindow
{
    private const int LinesShown = 3; // The largest ones; the others are one line. Four are all shown: the fourth would be that line.

    private readonly VaultSizeView sizeView = new();
    private Grid sizeOverlay = null!;
    private IInputElement? sizeFocusBefore;
    /// <summary>What was counted for the open file: thrown away when the vault is saved or closed.</summary>
    private (VaultSession Vault, string Hash, Task<VaultSize> Count)? counted;
    private CancellationTokenSource? countCancel;

    private bool VaultSizeOpen => sizeOverlay.Visibility == Visibility.Visible;

    private void InitVaultSize()
    {
        sizeOverlay = new Grid { Visibility = Visibility.Collapsed, Background = Paint.Shade };
        sizeOverlay.Children.Add(sizeView);
        Root.Children.Insert(Root.Children.IndexOf(SettingsOverlay) + 1, sizeOverlay);
        sizeView.T = T;
        sizeView.Closed += CloseVaultSize;
        sizeView.ItemChosen += async id =>
        {
            CloseVaultSize();
            if (!await LeaveSettings()) return;
            if (IsDeleted(id)) ShowInBasket(id); else ShowItem(id);
        };
        sizeView.ForgetPressed += AskToForgetInSize;
        sizeView.ForgetConfirmed += () => { ForgetHistory(); ShowVaultSize(); };
    }

    /// <summary>"Vault size" in the settings; without an open vault there is nothing to show.</summary>
    private void VaultSizeRow()
    {
        if (session is not { } vault) return;
        var look = new Button { Tag = "size", Content = T("Посмотреть"), Padding = new Thickness(13, 5, 13, 5), Margin = new Thickness(0) };
        look.Click += (_, _) => _ = OpenVaultSize();
        long size = vault.FileSize;
        if (historyForgotten)
        {
            // The size without the history is known only after counting.
            var count = CountVaultSize(vault);
            if (count.IsCompletedSuccessfully) size = count.Result.WithoutHistory().Total;
            else if (!count.IsCompleted) _ = RefreshWhenCounted(count);
        }
        Row(Section("Хранилище"), "Размер хранилища", FormatSize(size), null, look, changed: false);
    }

    private async Task RefreshWhenCounted(Task count)
    {
        try { await count; } catch (Exception) { return; } // The row then shows the size of the file.
        RefreshSettings();
    }

    private string FormatSize(long bytes) => VersionsWindow.FormatSize(bytes, T, UiCulture);

    private Task<VaultSize> CountVaultSize(VaultSession vault)
    {
        string hash = vault.Image.Hash;
        if (counted is { } known && ReferenceEquals(known.Vault, vault) && known.Hash == hash && !known.Count.IsFaulted && !known.Count.IsCanceled) return known.Count;
        ForgetVaultSize();
        var work = vault.CountSize();
        var cancel = countCancel = new CancellationTokenSource();
        var count = Task.Run(() => work.Count(cancel.Token), cancel.Token);
        counted = (vault, hash, count);
        return count;
    }

    private void ForgetVaultSize()
    {
        countCancel?.Cancel();
        countCancel = null;
        counted = null;
    }

    private async Task OpenVaultSize()
    {
        if (busy || VaultSizeOpen || session is not { } vault) return;
        sizeFocusBefore = Keyboard.FocusedElement;
        sizeOverlay.Visibility = Visibility.Visible;
        sizeView.Begin(FormatSize(vault.FileSize), Path.GetFileName(vault.FilePath));
        var count = CountVaultSize(vault);
        var disk = FindOnDisk(vault);
        try
        {
            await Task.WhenAny(count, Task.Delay(150)); // Usually it is ready at once and the words would only flash.
            if (!count.IsCompleted && VaultSizeOpen) sizeView.ShowCounting();
            await count;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception)
        {
            if (!VaultSizeOpen) return;
            CloseVaultSize();
            ShowError(T("Операция не выполнена."));
            return;
        }
        if (!VaultSizeOpen || !ReferenceEquals(session, vault)) return;
        ShowVaultSize();
        var lines = await disk;
        if (VaultSizeOpen && ReferenceEquals(session, vault)) sizeView.ShowDisk(lines);
    }

    private void CloseVaultSize()
    {
        if (!VaultSizeOpen) return;
        sizeOverlay.Visibility = Visibility.Collapsed;
        sizeView.Clear();
        RefreshSettings(); // The history may be deleted by now.
        (SettingsOpen ? FindTagged(SettingsRows, "size") : sizeFocusBefore)?.Focus();
        sizeFocusBefore = null;
    }

    private VaultSize? SizeNow => counted is { Count: { IsCompletedSuccessfully: true } count } ? historyForgotten ? count.Result.WithoutHistory() : count.Result : null;

    private void ShowVaultSize()
    {
        if (session is not { } vault || SizeNow is not { } size) return;
        var rows = new[] { SizePart.Attachments, SizePart.History, SizePart.Files, SizePart.Entries }.OrderByDescending(size.Of).Append(SizePart.Other)
            .Where(part => Shown(part) > 0).Select(part => new SizeRow(part, PartName(part), Shown(part), FormatSize(Shown(part)), Percent(Shown(part), size.Total), PartLines(vault, size, part))).ToList();
        // A format without a history does not name it; the versions another program keeps in the file are a part of the rest.
        long Shown(SizePart part) => vault.Features.History ? size.Of(part) : part switch { SizePart.History => 0, SizePart.Other => size.Of(part) + size.Of(SizePart.History), _ => size.Of(part) };
        sizeView.CanForget = !vault.IsViewOnly;
        sizeView.Show(FormatSize(size.Total), rows, historyForgotten ? null : rows[0].Part);
        sizeView.ShowNote(T(historyForgotten ? "История удалится, когда вы нажмёте «Сохранить» в главном окне. Размер показан уже без неё."
            : PendingCount > 0 ? "Несохранённые правки здесь не учтены." : ""));
    }

    private string Percent(long bytes, long total)
    {
        double share = bytes * 100.0 / total;
        return share < 1 ? "<1%" : Math.Round(share, MidpointRounding.AwayFromZero).ToString("0", UiCulture) + "%";
    }

    private string PartName(SizePart part) => T(part switch
    {
        SizePart.Attachments => "Вложения", SizePart.History => "История", SizePart.Files => "Файлы", SizePart.Entries => "Записи", _ => "Остальное"
    });

    private List<SizeLine> PartLines(VaultSession vault, VaultSize size, SizePart part)
    {
        string Titled(string title, ItemKind kind) => string.IsNullOrWhiteSpace(title) ? T(kind == ItemKind.Text ? "Новый файл" : "Новая запись") : title;
        // An item deleted among the unsaved edits is still in the file, but there is nothing to open.
        // What lies in the basket is counted like everything else and opens there.
        var basket = BasketNow(vault).Select(item => item.Item.Id).ToHashSet();
        string? ToOpen(IEnumerable<string> ids) => ids.FirstOrDefault(id => !IsDeleted(id) || basket.Contains(id));
        switch (part)
        {
            case SizePart.Attachments:
                return Largest(size.Attachments, file => file.Size, file => new(file.Name, Owners(file), FormatSize(file.Size), ToOpen(file.Owners.Select(owner => owner.Id))),
                    count => Plural(count, "ещё {0} вложение", "ещё {0} вложения", "ещё {0} вложений"));
            case SizePart.Files:
                var folders = vault.Folders.ToDictionary(folder => folder.Id, folder => folder.ParentId is null ? T("Корень хранилища") : folder.DisplayName);
                return Largest(size.Files, file => file.Size, file => new(Titled(file.Title, ItemKind.Text), folders.GetValueOrDefault(file.FolderId, T("Корзина")), FormatSize(file.Size), ToOpen([file.Id])),
                    count => Plural(count, "ещё {0} файл", "ещё {0} файла", "ещё {0} файлов"));
            case SizePart.History:
                var history = new List<SizeLine>();
                if (size.FormerAttachmentCount > 0) history.Add(new(T("Старые вложения"), Plural(size.FormerAttachmentCount, "{0} файл", "{0} файла", "{0} файлов"), FormatSize(size.FormerAttachmentBytes)));
                history.Add(new(T("Старые пароли и тексты"), Plural(size.FormerVersionCount, "{0} версия", "{0} версии", "{0} версий"), FormatSize(size.FormerVersionBytes)));
                return history;
            case SizePart.Entries:
                return [new(Plural(size.EntryCount, "{0} запись", "{0} записи", "{0} записей"), T("названия, логины, пароли, заметки"), FormatSize(size.EntryBytes))];
            default:
                return [new(T("Папки, коды OTP, список действий"), "", FormatSize(size.Of(SizePart.Other) + (vault.Features.History ? 0 : size.Of(SizePart.History))))];
        }

        List<SizeLine> Largest<TThing>(IReadOnlyList<TThing> things, Func<TThing, long> bytes, Func<TThing, SizeLine> line, Func<int, string> others)
        {
            int own = things.Count > LinesShown + 1 ? LinesShown : things.Count;
            var lines = things.Take(own).Select(line).ToList();
            if (own < things.Count) lines.Add(new(others(things.Count - own), "", FormatSize(things.Skip(own).Sum(bytes))));
            return lines;
        }
        // One file in several entries is in the vault once: two of them are named, the others are a number.
        string Owners(SizedAttachment file) => string.Join(", ", file.Owners.Take(2).Select(owner => Titled(owner.Title, owner.Kind))) +
            (file.Owners.Count > 2 ? " +" + (file.Owners.Count - 2).ToString(UiCulture) : "");
    }

    private void AskToForgetInSize()
    {
        if (busy || session is not { FormerVersions: > 0 and var count, Features.History: true, IsViewOnly: false } || historyForgotten || SizeNow is not { } size) return;
        sizeView.Ask(Plural(count, "Удалить {0} прежнюю версию?", "Удалить {0} прежние версии?", "Удалить {0} прежних версий?"),
            T("Это нельзя отменить. Хранилище станет меньше на {0}, когда вы нажмёте «Сохранить». В предыдущих копиях хранилища старые пароли останутся.")
                .Replace("{0}", FormatSize(size.Of(SizePart.History))));
    }

    // ----- Also on the disk -----

    /// <summary>The previous copies and the copy on another disk. A network folder may answer after many seconds, so the window does not wait for it.</summary>
    private async Task<IReadOnlyList<SizeLine>> FindOnDisk(VaultSession vault)
    {
        string path = vault.FilePath;
        int version = vault.Version;
        var copy = CurrentCopy is { Name.Length: > 0 } last ? last : null;
        var (count, bytes, copyBytes, problem) = await Task.Run(() =>
        {
            var past = PreviousCopies(path, version);
            long? there = null;
            try { if (copy is not null && new FileInfo(Path.Combine(copy.Folder, copy.Name)) is { Exists: true } file) there = file.Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return (past.Count, past.Sum(file => file.Size), there, copy is not null && there is null ? VaultCopying.ProblemOf(null, copy.Folder) : CopyProblem.Other);
        });
        var lines = new List<SizeLine>();
        if (count > 0) lines.Add(new(T("Предыдущие копии хранилища"), Plural(count, "{0} файл, та же папка", "{0} файла, та же папка", "{0} файлов, та же папка"), FormatSize(bytes)));
        string? size = copyBytes is { } known ? FormatSize(known) : problem switch
        {
            CopyProblem.DriveMissing => VaultCopying.IsNetwork(copy!.Folder) ? T("сетевая папка недоступна") : T("диск {0} не найден").Replace("{0}", DriveLetter(copy.Folder)),
            CopyProblem.FolderMissing => T("папка не найдена"),
            _ => null // The folder is there and the copy is not: it takes up no space.
        };
        if (size is not null) lines.Add(new(T("Копия на другом носителе"), copy!.Folder, size));
        return lines;
    }

    /// <summary>
    /// The files of the vault next to it, except the open one. When a past version is open, the newer files and the main one
    /// are not previous copies of it.
    /// </summary>
    private static List<VaultVersions.VersionFile> PreviousCopies(string path, int version)
    {
        try
        {
            var files = VaultVersions.List(path, version);
            var open = files.FirstOrDefault(file => file.IsCurrent);
            return files.Where(file => !file.IsCurrent && (file.Number > 0 ? file.Number <= version : open is not null && file.ModifiedUtc <= open.ModifiedUtc)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
