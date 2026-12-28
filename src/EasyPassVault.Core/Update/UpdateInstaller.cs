using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace EasyPassVault.Core;

/// <summary>
/// Replaces the program. Everything happens in the folder "easy-pass-vault.update" next to it:
///   1. the running program downloads the archive, checks it, takes the new program out, checks it again and starts it once for a trial;
///   2. it starts the new program from that folder with <see cref="FinishArgument"/> and closes;
///   3. the new program waits for that, copies itself next to the old one and renames the copy over it.
/// The rename is one operation of Windows: at every moment there is a whole program under the usual name, the former or the new one.
/// The former is kept until the new one has started. A running program is never replaced: it reads parts of itself from its file.
/// </summary>
/// <param name="stage">For fault-injection tests: called before every step.</param>
/// <param name="run">For tests: starts a program with arguments.</param>
/// <param name="freeSpace">For tests: the free bytes on the disk of a folder.</param>
public sealed class UpdateInstaller(string program, Action<string>? stage = null, Func<string, string[], Process?>? run = null, Func<string, long?>? freeSpace = null) : IDisposable
{
    /// <summary>--finish-update, the number of the old process, the path of the program. A former version starts a newer one with it: keep it as it is.</summary>
    public const string FinishArgument = "--finish-update";
    /// <summary>--updated-from and the former version.</summary>
    public const string UpdatedArgument = "--updated-from";
    /// <summary>--update-failed and the name of an <see cref="UpdateProblem"/>.</summary>
    public const string FailedArgument = "--update-failed";
    public const string TrialArgument = "--verify-startup";
    private const string Download = "download.zip", Previous = "previous.exe", Next = "next.tmp", Lock = "lock", Texts = "files";

    private readonly string program = Path.GetFullPath(program);
    private readonly Func<string, string[], Process?> run = run ?? Run;
    private FileStream? hold, guard;

    public static string FolderOf(string program) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(program))!, Path.GetFileNameWithoutExtension(program) + ".update");
    private string Folder => FolderOf(program);
    /// <summary>The new program has the usual name already here.</summary>
    private string Fresh => Path.Combine(Folder, Path.GetFileName(program));

    // ----- The running program -----

    /// <summary>Everything that can be known before the download: whether the program may be replaced and whether there is room.</summary>
    public void Prepare(UpdateManifest manifest)
    {
        try
        {
            stage?.Invoke("prepare");
            if (!File.Exists(program) || File.Exists(Path.ChangeExtension(program, ".dll"))) throw new UpdateException(UpdateProblem.NotPublished);
            // Another window may have updated the program already.
            if (VersionOf(program) is { } onDisk && onDisk >= manifest.Version) throw new UpdateException(UpdateProblem.NotNewer);
            if (File.GetAttributes(program).HasFlag(FileAttributes.ReadOnly)) throw new UpdateException(UpdateProblem.NoAccess);
            if (OthersRun(program)) throw new UpdateException(UpdateProblem.OtherWindow);
            // The cleaning after the start of the program may have the folder for a moment; another window has it for long.
            for (var watch = Stopwatch.StartNew(); (hold = TakeLock(program, create: true)) is null; Thread.Sleep(100))
                if (watch.Elapsed > TimeSpan.FromSeconds(3)) throw new UpdateException(UpdateProblem.OtherWindow);
            SweepFor(program);
            // The archive and the new program at first; later the new one, its copy and the former one.
            long former = new FileInfo(program).Length, needed = Math.Max(manifest.Size + manifest.ProgramSize, 2 * manifest.ProgramSize + former) + 16 * 1024 * 1024;
            if ((freeSpace ?? FreeSpace)(Folder) is { } free && free < needed) throw new UpdateException(UpdateProblem.NoSpace) { Needed = needed, Free = free };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException) { Dispose(); throw UpdateException.OfDisk(ex); }
    }

    /// <summary>Downloads and checks. When it returns, the new program lies ready, checked and tried.</summary>
    /// <param name="downloaded">Called once the whole archive has come and its signature data fit.</param>
    public async Task Fetch(UpdateClient client, UpdateManifest manifest, Action<long>? progress, Action? downloaded, CancellationToken cancel)
    {
        try
        {
            stage?.Invoke("download");
            // Nobody else may open the file until it is unpacked; Windows deletes it when it is closed, also after a crash.
            using (var archive = new FileStream(Path.Combine(Folder, Download), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 128 * 1024, FileOptions.DeleteOnClose))
            {
                await client.Download(manifest, archive, progress, cancel).ConfigureAwait(false);
                await archive.FlushAsync(cancel).ConfigureAwait(false);
                downloaded?.Invoke();
                stage?.Invoke("check");
                archive.Position = 0;
                if (archive.Length != manifest.Size || UpdateManifest.HashOf(archive) != manifest.Hash) throw new UpdateException(UpdateProblem.WrongFile);
                stage?.Invoke("unpack");
                archive.Position = 0;
                UpdateArchive.Extract(archive, manifest, Fresh, Path.Combine(Folder, Texts));
            }
            stage?.Invoke("check-program");
            // Read back from the disk, and held so that nobody changes it before it is started.
            guard = new FileStream(Fresh, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (guard.Length != manifest.ProgramSize || UpdateManifest.HashOf(guard) != manifest.ProgramHash) throw new UpdateException(UpdateProblem.WrongFile);
            if (VersionOf(Fresh) != manifest.Version) throw new UpdateException(UpdateProblem.BadArchive);
            stage?.Invoke("trial");
            await Try(cancel).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw UpdateException.OfDisk(ex); }
    }

    private async Task Try(CancellationToken cancel)
    {
        Process? trial;
        try { trial = run(Fresh, [TrialArgument]); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new UpdateException(UpdateProblem.WontStart, ex); }
        if (trial is null) return;
        using (trial)
        {
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            waiting.CancelAfter(TimeSpan.FromSeconds(90)); // An antivirus may look at a new program for a while.
            try { await trial.WaitForExitAsync(waiting.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { trial.Kill(); trial.WaitForExit(5000); cancel.ThrowIfCancellationRequested(); throw new UpdateException(UpdateProblem.WontStart); }
            if (trial.ExitCode != 0) throw new UpdateException(UpdateProblem.WontStart);
        }
    }

    /// <summary>Starts the new program, which waits for this one to close and takes its place. After it this program must close.</summary>
    public void Launch()
    {
        try
        {
            stage?.Invoke("launch");
            if (OthersRun(program)) throw new UpdateException(UpdateProblem.OtherWindow);
            run(Fresh, [FinishArgument, Environment.ProcessId.ToString(CultureInfo.InvariantCulture), program])?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new UpdateException(UpdateProblem.WontStart, ex); }
        launched = true;
    }

    private bool launched;

    /// <summary>Lets go of the files. Without <see cref="Launch"/> nothing of the update stays.</summary>
    public void Dispose()
    {
        guard?.Dispose(); guard = null;
        if (hold is null) return;
        if (!launched) SweepFor(program);
        hold.Dispose(); hold = null;
        if (!launched) RemoveFolder(Folder);
    }

    // ----- The new program, started from the folder of the update -----

    /// <summary>Takes the place of the former program and starts it from there. If anything goes wrong, the former one stays and is started again.</summary>
    /// <param name="self">The path of the new program.</param>
    /// <returns>Null when the new program is in its place.</returns>
    public static UpdateProblem? Finish(int oldProcess, string program, string self, Action<string>? stage = null, Func<string, string[], Process?>? run = null, TimeSpan? patience = null)
    {
        run ??= Run;
        TimeSpan wait = patience ?? TimeSpan.FromSeconds(20);
        try { program = Path.GetFullPath(program); self = Path.GetFullPath(self); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return UpdateProblem.Failed; }
        string folder = FolderOf(program);
        // Only the program next to the folder of the update, only an older one, only this same program.
        if (!Same(self, Path.Combine(folder, Path.GetFileName(program))) || !File.Exists(program) || IsLink(folder)) return UpdateProblem.Failed;
        if (VersionOf(self) is not { } mine || VersionOf(program) is not { } former || mine <= former || ProductOf(self) != ProductOf(program)) return UpdateProblem.NotNewer;
        if (!HasClosed(oldProcess, program, wait * 3)) return UpdateProblem.OtherWindow; // It is still open and says so itself.

        string previous = Path.Combine(folder, Previous), next = Path.Combine(folder, Next);
        UpdateProblem? problem = null;
        bool replaced = false;
        FileStream? hold = null;
        try
        {
            stage?.Invoke("lock");
            hold = Retry(wait, () => TakeLock(program, create: true) ?? throw new IOException("The update is held by another window."));
            stage?.Invoke("keep-previous");
            CopyChecked(program, previous);
            stage?.Invoke("copy");
            CopyChecked(self, next);
            stage?.Invoke("replace");
            if (OthersRun(program)) throw new UpdateException(UpdateProblem.OtherWindow);
            Retry(wait, () => { File.Move(next, program, overwrite: true); return true; });
            replaced = true;
            stage?.Invoke("texts");
            RenewTexts(folder, Path.GetDirectoryName(program)!);
            stage?.Invoke("start");
            using var started = run(program, [UpdatedArgument, former.ToString(3)]);
            // A program that breaks down at once is not a program: the former one comes back.
            if (started is not null && started.WaitForExit(4000) && started.ExitCode != 0) throw new UpdateException(UpdateProblem.WontStart);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or UpdateException)
        {
            problem = ex is System.ComponentModel.Win32Exception or InvalidOperationException ? UpdateProblem.WontStart : UpdateException.OfDisk(ex).Problem;
            if (replaced) try { Retry(wait, () => { File.Move(previous, program, overwrite: true); return true; }); } catch (Exception back) when (back is IOException or UnauthorizedAccessException) { }
        }
        finally { hold?.Dispose(); }
        try { run(program, [FailedArgument, problem.ToString()!])?.Dispose(); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return problem;
    }

    // ----- Afterwards -----

    /// <summary>Deletes what an update has left. Waits a little: the program that has finished the update may still be closing.</summary>
    public static async Task CleanUp(string program, TimeSpan? patience = null)
    {
        string folder = FolderOf(program);
        for (var watch = Stopwatch.StartNew(); Directory.Exists(folder) && !IsLink(folder); await Task.Delay(500).ConfigureAwait(false))
        {
            try
            {
                if (TakeLock(program, create: false) is { } hold) { using (hold) SweepFor(program); RemoveFolder(folder); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or UpdateException) { }
            if (watch.Elapsed > (patience ?? TimeSpan.FromSeconds(30))) return;
        }
    }

    // ----- Files -----

    /// <summary>Only the names an update makes. What cannot be deleted now is deleted at the next start.</summary>
    private static void SweepFor(string program) => Sweep(FolderOf(program), Path.GetFileName(program));
    private static void Sweep(string folder, string name)
    {
        foreach (string file in new[] { Download, Next, Previous, name })
            try { File.Delete(Path.Combine(folder, file)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        string texts = Path.Combine(folder, Texts);
        try { if (Directory.Exists(texts)) Directory.Delete(texts, recursive: !IsLink(texts)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void RemoveFolder(string folder)
    { try { Directory.Delete(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

    /// <summary>One update at a time. Null: another window has it.</summary>
    private static FileStream? TakeLock(string program, bool create)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        string folder = FolderOf(program);
        if (create) Directory.CreateDirectory(folder);
        if (IsLink(folder)) throw new UpdateException(UpdateProblem.NoAccess); // Somebody leads the files to another place.
        try { return new FileStream(Path.Combine(folder, Lock), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (IOException ex) when (ex.HResult == sharingViolation) { return null; }
    }

    private static bool IsLink(string folder) => Directory.Exists(folder) && File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint);

    private static void CopyChecked(string from, string to)
    {
        File.Delete(to);
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        using (var copy = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { source.CopyTo(copy); copy.Flush(flushToDisk: true); }
        source.Position = 0;
        using var written = new FileStream(to, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (UpdateManifest.HashOf(source) != UpdateManifest.HashOf(written)) throw new UpdateException(UpdateProblem.WrongFile);
    }

    /// <summary>An antivirus or an indexer may hold a new file for a moment.</summary>
    private static T Retry<T>(TimeSpan patience, Func<T> action)
    {
        for (var watch = Stopwatch.StartNew(); ; Thread.Sleep(250))
            try { return action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && watch.Elapsed < patience) { }
    }

    /// <summary>
    /// The texts of the archive replace the former ones, but only where they lie next to the program already: a program that
    /// was put somewhere alone stays alone. A failure here changes nothing for the program: it has the same texts inside.
    /// </summary>
    private static void RenewTexts(string folder, string target)
    {
        try
        {
            string texts = Path.Combine(folder, Texts), source = Path.Combine(target, "SOURCE.txt");
            if (!Directory.Exists(texts) || IsLink(texts) || !File.Exists(source) || !File.ReadLines(source).FirstOrDefault("").StartsWith("Easy Pass Vault ", StringComparison.Ordinal)) return;
            foreach (string file in Directory.GetFiles(texts, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetRelativePath(texts, file), to = Path.Combine(target, name);
                if (!UpdateArchive.IsKnown(name.Replace(Path.DirectorySeparatorChar, '/'))) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Null when Windows does not tell, for example for a network folder: then a full disk is noticed while writing.</summary>
    private static long? FreeSpace(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace; }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    public static Version? VersionOf(string program) => UpdateVersion.Parse(FileVersionInfo.GetVersionInfo(program).ProductVersion);
    private static string? ProductOf(string program) => FileVersionInfo.GetVersionInfo(program).ProductName;

    // ----- Processes -----

    private static Process? Run(string file, string[] arguments)
    {
        // The current folder is the one of the program: the folder of the update must stay free to be deleted.
        string folder = Path.GetDirectoryName(file)!;
        var start = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = folder.EndsWith(".update", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(folder)! : folder };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start);
    }

    private static bool HasClosed(int id, string program, TimeSpan patience)
    {
        try
        {
            using var old = Process.GetProcessById(id);
            // The number may belong to another program by now.
            return PathOf(id) is not { } path || !Same(path, program) || old.WaitForExit(patience);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return true; }
    }

    /// <summary>Whether this very file runs in another process. An unknown process with the same name counts: it is safer not to replace the program.</summary>
    public static bool OthersRun(string program)
    {
        bool found = false;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program)))
            using (process)
                if (process.Id != Environment.ProcessId && (PathOf(process.Id) is not { } path ? !Gone(process) : Same(path, program))) found = true;
        return found;
    }

    /// <summary>A process that is just closing has no path any more: it gets a moment.</summary>
    private static bool Gone(Process process)
    {
        try { return process.WaitForExit(500); }
        catch (System.ComponentModel.Win32Exception) { return false; }
        catch (InvalidOperationException) { return true; }
    }

    private static string? PathOf(int id)
    {
        const int queryLimitedInformation = 0x1000;
        nint handle = OpenProcess(queryLimitedInformation, false, id);
        if (handle == 0) return null;
        try
        {
            var path = new StringBuilder(32768);
            int length = path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")] private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
