using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace EasyPassVault.Core;

/// <summary>What a save does, in this order. The steps after <see cref="Replace"/> exist only when there is something to do.</summary>
public enum SaveStep { Write, Verify, Replace, KeepPrevious, RemovePrevious, RemoveOld }

/// <param name="Waiting">The file is held by another program and the step is tried again.</param>
public readonly record struct SaveProgress(SaveStep Step, bool Waiting = false);

public enum SaveFailure { Unknown, DiskFull, Busy, AccessDenied, Unavailable, NotVerified }

/// <summary>A save that failed before the new file became the main one: the previous file is as it was.</summary>
public sealed class SaveException(SaveFailure reason, SaveStep step, Exception? inner = null) : VaultException(MessageOf(reason), inner)
{
    public SaveFailure Reason { get; } = reason;
    public SaveStep Step { get; } = step;
    /// <summary>The Windows error code, for a reason that could not be recognized.</summary>
    public int ErrorCode => InnerException is null ? 0 : InnerException.HResult;
    /// <summary>
    /// Set only when Windows stopped halfway through replacing the file and the previous name could not be given back:
    /// where the previous file is now.
    /// </summary>
    public string? PreviousIsAt { get; init; }
    /// <summary>Set when it was the copy of the former file that could not be written, before an update of the format: its path.</summary>
    public string? FormerCopy { get; init; }

    public static string MessageOf(SaveFailure reason) => reason switch
    {
        SaveFailure.DiskFull => "На диске закончилось место.",
        SaveFailure.Busy => "Файл занят другой программой.",
        SaveFailure.AccessDenied => "Нет доступа: Windows не разрешает записать файл в эту папку.",
        SaveFailure.Unavailable => "Папка или диск недоступны.",
        SaveFailure.NotVerified => "Новый файл не прошёл проверку: прочиталось не то, что записывалось.",
        _ => "Причину определить не удалось."
    };
}

/// <summary>
/// The only place that writes vault files and their copies. A new encrypted file is written next to the old one, read back from the disk,
/// checked, and only then takes its place. Until that moment the old file is not touched, and after a failure the new one
/// is removed. A file held by another program is tried again for <paramref name="busyWait"/>.
/// </summary>
/// <param name="stage">For fault-injection tests: called between the steps, never for handling plaintext.</param>
/// <param name="maxFileBytes">
/// Guards against junk files and runaway memory use; it is not a limit of the KDBX format. Tests may pass a smaller limit.
/// </param>
/// <param name="replaceFile">For tests: replaces <see cref="File.Replace(string, string, string)"/> (new, main, old).</param>
public sealed class AtomicVaultFile(Action<string>? stage = null, long maxFileBytes = AtomicVaultFile.MaxFileBytes, TimeSpan? busyWait = null,
    Action<string, string, string>? replaceFile = null)
{
    public const int MaxFileBytes = 512 * 1024 * 1024;
    public const string TooLargeMessage = "Хранилище стало бы больше 512 МБ. Изменения не записаны, файл на диске не изменён. Удалите крупные вложения и сохраните снова.";
    private const string FileExists = "Файл уже существует. Выберите другое имя; существующее хранилище не перезаписано.";
    private readonly TimeSpan busyWait = busyWait ?? TimeSpan.FromSeconds(15);

    /// <param name="Path">The new main file.</param>
    internal sealed record Written(string Path, SaveResult Result);

    /// <summary>What happens to the files around once the new one is in place. None of it can undo the save.</summary>
    internal sealed record Aftermath
    {
        /// <summary>The name for the contents that were replaced. Null: they are deleted.</summary>
        public string? KeepReplacedAs { get; init; }
        /// <summary>A file next to it that gets the name of a past file, if it still has this hash.</summary>
        public (string Path, byte[] Hash, string KeepAs)? Rename { get; init; }
        /// <summary>The previous file, deleted for good if it still has this hash.</summary>
        public (string Path, byte[] Hash)? Delete { get; init; }
        /// <summary>Past files over the chosen number, the oldest first; each only with its hash.</summary>
        public IReadOnlyList<(string Path, byte[] Hash)> DeleteOld { get; init; } = [];
    }

    /// <summary>Reads a whole vault file. The size is checked before any buffer is allocated.</summary>
    public static byte[] Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 12 or > MaxFileBytes)
            throw new VaultException("Недопустимый размер файла хранилища: он пустой или больше 512 МБ. Файл не расшифровывался и не изменён.");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Creates the file, or replaces it when <paramref name="expectedHash"/> is given and still the hash of the file.</summary>
    /// <param name="verify">Decrypts the bytes that were read back and compares them with what had to be saved.</param>
    internal Written Write(string path, byte[] ciphertext, byte[]? expectedHash, Func<bool> verify, Action<SaveProgress>? progress = null, Aftermath? then = null)
    {
        path = Path.GetFullPath(path);
        return WriteCore(path + ".epv-lock", () => { VerifyUnchanged(path, expectedHash); return path; }, ciphertext,
            replace: expectedHash is not null, verify, then ?? new(), progress);
    }

    /// <summary>Puts the new file in the place of one that cannot be read; that one keeps its contents under another name.</summary>
    internal Written WriteOverUnreadable(string path, byte[] ciphertext, byte[]? expectedHash, Func<bool> verify, Action<SaveProgress>? progress, Aftermath then)
    {
        path = Path.GetFullPath(path);
        return WriteCore(path + ".epv-lock", () =>
        {
            if (expectedHash is not null) VerifyUnchanged(path, expectedHash);
            else if (!File.Exists(path)) throw new VaultException(ChangedMessage);
            return path;
        }, ciphertext, replace: true, verify, then, progress);
    }

    /// <summary>
    /// Writes a brand-new file and never touches existing ones. <paramref name="resolve"/> runs under
    /// <paramref name="lockPath"/>, checks preconditions and returns the destination; it runs again just
    /// before the final move and must return the same destination.
    /// </summary>
    internal Written WriteNew(string lockPath, Func<string> resolve, byte[] ciphertext, Func<bool> verify,
        Aftermath? then = null, Action<SaveProgress>? progress = null)
    {
        string? destination = null;
        return WriteCore(Path.GetFullPath(lockPath), () =>
        {
            string resolved = Path.GetFullPath(resolve());
            if (destination is not null && !string.Equals(destination, resolved, StringComparison.OrdinalIgnoreCase))
                throw new VaultException(VaultVersions.NewerVersionExists);
            if (File.Exists(resolved)) throw new VaultException(FileExists);
            return destination = resolved;
        }, ciphertext, replace: false, verify, then ?? new(), progress);
    }

    private Written WriteCore(string lockPath, Func<string> check, byte[] ciphertext, bool replace, Func<bool> verify,
        Aftermath then, Action<SaveProgress>? progress)
    {
        if (ciphertext.Length > maxFileBytes) throw new VaultException(TooLargeMessage);
        var run = new Attempts(busyWait, progress);
        string? temp = null, path = null;
        FileStream? gate = null;
        try
        {
            run.Begin(SaveStep.Write);
            stage?.Invoke("before-write");
            // A cooperating second instance cannot pass the commit check concurrently.
            gate = run.Try(() => new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                1, FileOptions.DeleteOnClose), lockPath);
            path = run.Try(check);
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       64 * 1024, FileOptions.WriteThrough))
            {
                output.Write(ciphertext);
                output.Flush(flushToDisk: true);
            }
            stage?.Invoke("after-flush");

            run.Begin(SaveStep.Verify);
            // The bytes on the disk are the same as those in memory, so decrypting the ones in memory checks the file.
            if (!run.Try(() => SameOnDisk(temp, ciphertext), temp) || !verify()) throw new SaveException(SaveFailure.NotVerified, SaveStep.Verify);
            stage?.Invoke("after-verify");

            run.Begin(SaveStep.Replace);
            string aside = temp + ".old.tmp";
            run.Try(() =>
            {
                check();
                stage?.Invoke("before-replace");
                if (replace) Replace(temp, path, aside);
                else File.Move(temp, path, overwrite: false);
                return true;
            }, path, temp);

            // The new file is the main one now: whatever happens below, the save is complete.
            string? notDeleted = null, notKept = null;
            if (replace && then.KeepReplacedAs is { } keepAs)
            {
                run.Begin(SaveStep.KeepPrevious);
                // If it does not work the contents stay in the file with the temporary name: they are not deleted.
                if (!run.TryQuietly(() => { stage?.Invoke("before-keep"); File.Move(aside, keepAs, overwrite: false); }, aside)) notKept = aside;
            }
            else if (replace && !run.TryQuietly(() => File.Delete(aside), aside)) notDeleted = aside;
            if (then.Rename is { } rename)
            {
                run.Begin(SaveStep.KeepPrevious);
                if (!run.TryQuietly(() => { stage?.Invoke("before-keep"); WhileUnchanged(rename.Path, rename.Hash, () => File.Move(rename.Path, rename.KeepAs, overwrite: false)); }, rename.Path)) notKept = rename.Path;
            }
            if (then.Delete is { } old && !string.Equals(old.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                run.Begin(SaveStep.RemovePrevious);
                if (!run.TryQuietly(() => { stage?.Invoke("before-delete"); WhileUnchanged(old.Path, old.Hash, () => File.Delete(old.Path)); }, old.Path)) notDeleted = old.Path;
            }
            foreach (var past in then.DeleteOld)
            {
                if (run.Step != SaveStep.RemoveOld) run.Begin(SaveStep.RemoveOld);
                if (!run.TryQuietly(() => { stage?.Invoke("before-delete-old"); WhileUnchanged(past.Path, past.Hash, () => File.Delete(past.Path)); }, past.Path)) notDeleted ??= past.Path;
            }
            return new(path, new(notDeleted, notKept));
        }
        catch (Exception ex) when (ex is not VaultException)
        {
            throw new SaveException(ReasonOf(ex, path, temp), run.Step, ex);
        }
        finally
        {
            // Only the temporary file of this operation, and only while the main file is in its place. The original is never deleted here.
            if (temp is not null && File.Exists(temp) && (!replace || File.Exists(path)))
                new Attempts(TimeSpan.FromSeconds(2), null).TryQuietly(() => File.Delete(temp), temp);
            gate?.Dispose();
        }
    }

    // ----- What a broken save has left -----

    /// <summary>
    /// Runs the action while no copy of the program can be saving <paramref name="main"/>, in either way of naming. False when one is
    /// or the locks cannot be made; it is not waited for.
    /// </summary>
    internal bool UnderLocks(string main, Func<bool> action)
    {
        var gates = new List<FileStream>();
        try
        {
            foreach (string path in new[] { main + ".epv-lock", VaultVersions.LockPath(main) })
                gates.Add(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
            stage?.Invoke("leftover-locks");
            return action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally { foreach (var gate in gates) gate.Dispose(); }
    }

    /// <summary>Gives the file a free name, if it still has this hash.</summary>
    internal bool RenameLeftover(string path, byte[] hash, string name) => new Attempts(TimeSpan.FromSeconds(2), null).TryQuietly(() =>
    {
        stage?.Invoke("before-rename-leftover");
        WhileUnchanged(path, hash, () => File.Move(path, name, overwrite: false));
    }, path) && File.Exists(name);

    /// <param name="hash">Null for a fragment that nothing could read.</param>
    internal bool DeleteLeftover(string path, byte[]? hash) => new Attempts(TimeSpan.Zero, null).TryQuietly(() =>
    {
        stage?.Invoke("before-delete-leftover");
        if (hash is null) File.Delete(path); else WhileUnchanged(path, hash, () => File.Delete(path));
    }, path);

    // ----- The copy on another disk -----

    /// <summary>
    /// Writes the encrypted bytes into <paramref name="folder"/> as <paramref name="name"/>: into a temporary file, which is
    /// read back and compared, and only then gets the name. Nothing is encrypted or decrypted here.
    /// </summary>
    /// <param name="stem">Names the temporary files. They are the same every time, so what is left after a power cut is overwritten by the next copy.</param>
    /// <param name="replaced">The hash of the former copy under this name, which the new one replaces. Null: the name must be free.</param>
    /// <param name="former">The former copy under another name, deleted after the new one is in place, if it still has this hash.</param>
    /// <param name="last">The hash of the former copy, whatever its name.</param>
    /// <returns>False when the former copy could not be deleted now.</returns>
    /// <exception cref="VaultException">The file under this name is not the former copy any more. It stays as it is.</exception>
    internal bool WriteCopy(string folder, string stem, string name, byte[] ciphertext, byte[]? replaced, (string Name, byte[] Hash)? former, byte[]? last, CancellationToken cancel)
    {
        var run = new Attempts(busyWait, null, cancel);
        string path = Path.Combine(folder, name), temp = Path.Combine(folder, stem + ".epv-copy.tmp"), aside = Path.Combine(folder, stem + ".epv-copy.old.tmp");
        FileStream? gate = null;
        try
        {
            run.Begin(SaveStep.Write);
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException();
            gate = run.Try(() => new FileStream(Path.Combine(folder, stem + ".epv-copy.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose));
            stage?.Invoke("copy-write");
            using (var output = run.Try(() => new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough), temp))
            {
                // In pieces: a slow disk must not hold the closing of the program until the end of the file.
                for (int at = 0; at < ciphertext.Length; at += CopyPiece)
                {
                    cancel.ThrowIfCancellationRequested();
                    output.Write(ciphertext, at, Math.Min(CopyPiece, ciphertext.Length - at));
                    stage?.Invoke("copy-piece");
                }
                output.Flush(flushToDisk: true);
            }
            run.Begin(SaveStep.Verify);
            stage?.Invoke("copy-verify");
            if (!run.Try(() => SameOnDisk(temp, ciphertext, cancel), temp)) throw new SaveException(SaveFailure.NotVerified, SaveStep.Verify);

            run.Begin(SaveStep.Replace);
            cancel.ThrowIfCancellationRequested();
            stage?.Invoke("copy-replace");
            // The new copy is verified, so the former one, left under this name by a power cut, is not needed. Nothing else is deleted.
            if (File.Exists(aside) && last is not null && CryptographicOperations.FixedTimeEquals(HashFile(aside), last)) run.Try(() => { File.Delete(aside); return true; }, aside);
            if (File.Exists(aside)) aside = Path.Combine(folder, stem + "." + Guid.NewGuid().ToString("N") + ".epv-copy.old.tmp");
            // Two plain renames work on every file system and network share. Whoever has changed the file meanwhile gets it back.
            if (replaced is not null && !run.Try(() => PutAside(path, replaced, aside), path)) throw new VaultException(ChangedMessage);
            try { run.Try(() => { File.Move(temp, path, overwrite: false); return true; }, temp); }
            catch { if (replaced is not null && !File.Exists(path)) File.Move(aside, path, overwrite: false); throw; }
            if (replaced is not null) run.TryQuietly(() => File.Delete(aside), aside);

            run.Begin(SaveStep.RemovePrevious);
            return former is not { } old || run.TryQuietly(() =>
            {
                stage?.Invoke("copy-delete");
                string file = Path.Combine(folder, old.Name);
                if (File.Exists(file) && PutAside(file, old.Hash, aside)) File.Delete(aside);
            }, Path.Combine(folder, old.Name));
        }
        catch (Exception ex) when (ex is not (VaultException or OperationCanceledException)) { throw new SaveException(ReasonOf(ex, path, temp), run.Step, ex); }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try { gate?.Dispose(); } catch (IOException) { } // The disk may be gone by now.
        }
    }

    /// <summary>Deletes a former copy that was left earlier. True when it is gone or is not that copy any more.</summary>
    internal bool DeleteCopy(string path, string hash) => new Attempts(TimeSpan.Zero, null).TryQuietly(() =>
    {
        string aside = path + ".epv-copy.old.tmp";
        if (File.Exists(path) && PutAside(path, Convert.FromHexString(hash), aside)) File.Delete(aside);
    }, path);

    private const int CopyPiece = 1024 * 1024;

    /// <summary>Renames the file if it has the hash; false when it is another one. No handle is open during the rename: not every file system allows that.</summary>
    private static bool PutAside(string path, byte[] hash, string aside)
    {
        var before = new FileInfo(path);
        if (!before.Exists) return false;
        var (size, time) = (before.Length, before.LastWriteTimeUtc);
        if (!CryptographicOperations.FixedTimeEquals(HashFile(path), hash)) return false;
        File.Move(path, aside, overwrite: false);
        var after = new FileInfo(aside);
        if (after.Length == size && after.LastWriteTimeUtc == time) return true;
        File.Move(aside, path, overwrite: false);
        return false;
    }

    /// <summary>
    /// The old file gets the name <paramref name="aside"/> for a moment. Without such a name Windows may, when it fails
    /// halfway, leave neither the old file nor the new one under the main name.
    /// </summary>
    private void Replace(string temp, string path, string aside)
    {
        try
        {
            if (replaceFile is not null) replaceFile(temp, path, aside);
            else File.Replace(temp, path, aside, ignoreMetadataErrors: false);
        }
        catch (Exception ex) when (!File.Exists(path) && File.Exists(aside))
        {
            try { File.Move(aside, path, overwrite: false); }
            catch (Exception second) when (second is IOException or UnauthorizedAccessException)
            { throw new SaveException(ReasonOf(ex, path, temp), SaveStep.Replace, ex) { PreviousIsAt = aside }; }
            throw;
        }
    }

    /// <summary>
    /// Renames the file or deletes it for good, not into the recycle bin. A file that somebody has changed stays as it is; one
    /// that is gone already needs nothing.
    /// </summary>
    private static void WhileUnchanged(string path, byte[] hash, Action action)
    {
        if (!File.Exists(path)) return;
        // While it is open here nobody else can write into it: what was checked is what gets renamed or deleted.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1024 * 1024);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), hash)) throw new VaultException(ChangedMessage);
        action();
    }

    /// <summary>Compares the file with the bytes, reading past the Windows cache where the disk allows it.</summary>
    private static bool SameOnDisk(string path, byte[] expected, CancellationToken cancel = default)
    {
        const FileOptions noBuffering = (FileOptions)0x20000000; // FILE_FLAG_NO_BUFFERING: reads in whole sectors into aligned memory.
        try { return Compare(noBuffering); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException || Code(ex) is 1 or 50 or 87) { return Compare(FileOptions.SequentialScan); }

        bool Compare(FileOptions options)
        {
            const int sector = 4096, size = 1024 * 1024;
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, options);
            if (RandomAccess.GetLength(file) != expected.Length) return false;
            byte[] buffer = GC.AllocateUninitializedArray<byte>(size + sector, pinned: true);
            int shift = (int)((sector - Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0) % sector) % sector);
            for (long at = 0; at < expected.Length;)
            {
                cancel.ThrowIfCancellationRequested();
                int read = RandomAccess.Read(file, buffer.AsSpan(shift, size), at);
                if (read <= 0 || !buffer.AsSpan(shift, read).SequenceEqual(expected.AsSpan((int)at, Math.Min(read, expected.Length - (int)at)))) return false;
                at += read;
            }
            return true;
        }
    }

    private const string ChangedMessage = "Файл изменён или перемещён другой программой. Изменения не записаны. Сначала откройте актуальную копию.";

    public static void VerifyUnchanged(string path, byte[]? expected)
    {
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new DirectoryNotFoundException();
        if (expected is null)
        {
            if (File.Exists(path)) throw new VaultException(FileExists);
            return;
        }
        if (!IsUnchanged(path, expected)) throw new VaultException(ChangedMessage);
    }

    internal static bool IsUnchanged(string path, byte[] expected) => File.Exists(path) && CryptographicOperations.FixedTimeEquals(HashFile(path), expected);

    // Streams the file: a large vault is hashed without a second copy of it in memory.
    internal static byte[] HashFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024);
        return SHA256.HashData(stream);
    }

    // ----- Why it failed -----

    /// <summary>The Win32 code inside the exception; 0 when there is none.</summary>
    private static int Code(Exception ex) => unchecked((uint)ex.HResult) >> 16 == 0x8007 ? ex.HResult & 0xFFFF : 0;

    // 32, 33: held or locked. 1175–1177: the file could not be replaced, usually because it is held.
    private static bool LooksBusy(Exception ex, string?[] files) => ex is IOException && Code(ex) is 32 or 33 or 1175 or 1176 or 1177 ||
        ex is UnauthorizedAccessException && files.Any(IsHeld);

    /// <summary>Whether some program has the file open. Windows reports that as "access denied" for a file that is replaced or deleted.</summary>
    private static bool IsHeld(string? path)
    {
        if (path is null) return false;
        try { using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); return false; }
        catch (IOException ex) { return Code(ex) is 32 or 33; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>A failure before the writing began, for example while the folder was being listed.</summary>
    internal static SaveException Describe(Exception ex) => new(ReasonOf(ex), SaveStep.Write, ex);

    /// <summary>The disk itself reports broken data: the file is damaged, not busy or forbidden.</summary>
    internal static bool IsDamagedDisk(Exception ex) => ex is IOException && Code(ex) is 23 or 1117 or 1392;

    private static SaveFailure ReasonOf(Exception ex, params string?[] files) => Code(ex) switch
    {
        39 or 112 => SaveFailure.DiskFull,
        32 or 33 => SaveFailure.Busy,
        1175 or 1176 or 1177 => files.Any(IsHeld) ? SaveFailure.Busy : SaveFailure.Unknown,
        3 or 15 or 21 or 53 or 55 or 59 or 64 or 67 or 121 or 433 or 483 or 1117 or 1167 or 1231 or 1232 => SaveFailure.Unavailable,
        5 when files.Any(IsHeld) => SaveFailure.Busy,
        5 or 19 or 65 => SaveFailure.AccessDenied,
        _ => ex is DirectoryNotFoundException or DriveNotFoundException ? SaveFailure.Unavailable : ex is UnauthorizedAccessException ? SaveFailure.AccessDenied : SaveFailure.Unknown
    };

    /// <summary>The current step and the waiting for a held file; all the waiting of one save together is limited.</summary>
    private sealed class Attempts(TimeSpan limit, Action<SaveProgress>? progress, CancellationToken cancel = default)
    {
        private readonly Stopwatch waited = new();
        public SaveStep Step { get; private set; }

        public void Begin(SaveStep step) { Step = step; progress?.Invoke(new(step)); }

        public T Try<T>(Func<T> action, params string?[] files)
        {
            for (int pause = 50; ; pause = Math.Min(pause * 2, 500))
            {
                try
                {
                    T result = action();
                    if (waited.IsRunning) { waited.Stop(); progress?.Invoke(new(Step)); }
                    return result;
                }
                catch (Exception ex) when (LooksBusy(ex, files) && waited.Elapsed < limit)
                {
                    if (!waited.IsRunning) { waited.Start(); progress?.Invoke(new(Step, Waiting: true)); }
                }
                catch { waited.Stop(); throw; }
                cancel.ThrowIfCancellationRequested();
                var left = limit - waited.Elapsed;
                Thread.Sleep(left < TimeSpan.FromMilliseconds(pause) ? TimeSpan.FromMilliseconds(Math.Max(1, left.TotalMilliseconds)) : TimeSpan.FromMilliseconds(pause));
            }
        }

        /// <summary>False when it did not work; nothing is thrown.</summary>
        public bool TryQuietly(Action action, params string?[] files)
        {
            try { return Try(() => { action(); return true; }, files); }
            catch (Exception) { return false; }
        }
    }
}
