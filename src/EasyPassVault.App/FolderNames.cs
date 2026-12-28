using System.IO;
using System.Runtime.InteropServices;

namespace EasyPassVault.App;

/// <summary>The names of folders as Explorer shows them: "Документы › Личное", "Флешка (E:) › Архив".</summary>
internal static class FolderNames
{
    /// <summary>Asks Windows about the disk: not on the thread of the window.</summary>
    public static string[] Of(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(path), start = Path.GetPathRoot(full) ?? "";
        if (start.Length == 0 || start.StartsWith(@"\\", StringComparison.Ordinal)) return [full]; // A folder of the network keeps its whole name.
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (string known in new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), profile.Length > 0 ? Path.Combine(profile, "Downloads") : "" })
            if (known.Length > start.Length && (full + "\\").StartsWith(known + "\\", StringComparison.OrdinalIgnoreCase)) start = known;
        string rest = full.Length > start.Length ? full[start.Length..] : "";
        return [ShownBy(start) is { Length: > 0 } name ? name : start.TrimEnd('\\'), .. rest.Split('\\', StringSplitOptions.RemoveEmptyEntries)];
    }

    private static string ShownBy(string path)
    {
        const uint displayName = 0x200;
        var info = new FileInfoOfShell();
        return SHGetFileInfo(path, 0, ref info, Marshal.SizeOf<FileInfoOfShell>(), displayName) != 0 ? info.Name : "";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoOfShell
    {
        public nint Icon; public int IconIndex; public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref FileInfoOfShell info, int size, uint what);
}
