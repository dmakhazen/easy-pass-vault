using System.Text.RegularExpressions;

namespace EasyPassVault.Core;

/// <summary>
/// The files of a save that was broken off: the program was killed or the computer went off. <see cref="AtomicVaultFile"/> gives
/// them names nobody else uses: {vault}.kdbx.{32 hex digits}.tmp is the new file, and with ".old.tmp" after that the previous
/// contents. Here they are only found by name; what is inside decides what happens to them, see <see cref="VaultSession"/>.
/// </summary>
internal static partial class SaveLeftovers
{
    /// <param name="Main">The file name of the vault it was written for.</param>
    /// <param name="Save">The same for the two files of one save.</param>
    /// <param name="IsOld">The previous contents, which Windows had already taken away from the main name.</param>
    internal sealed record Leftover(string Path, string Main, string Save, bool IsOld);

    [GeneratedRegex(@"^(?<main>.+\.kdbx)\.(?<save>[0-9a-f]{32})\.tmp(?<old>\.old\.tmp)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    private static Leftover? Parse(string path) => Name().Match(System.IO.Path.GetFileName(path)) is { Success: true } match
        ? new(path, match.Groups["main"].Value, match.Groups["save"].Value, match.Groups["old"].Success) : null;

    public static bool IsOf(string path, string main) => Parse(path) is { } leftover && leftover.Main.Equals(System.IO.Path.GetFileName(main), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(System.IO.Path.GetDirectoryName(path), System.IO.Path.GetDirectoryName(main), StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<Leftover> List(string directory) => Directory.EnumerateFiles(directory, "*.tmp").Select(Parse).OfType<Leftover>().ToList();
    public static IReadOnlyList<Leftover> Of(string main) => List(System.IO.Path.GetDirectoryName(main)!).Where(leftover => IsOf(leftover.Path, main)).ToList();
}
