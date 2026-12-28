using KeePassLib;
using KeePassLib.Collections;
using KeePassLib.Security;
using KeePassLib.Utility;

namespace EasyPassVault.Core;

/// <summary>
/// Whether the vault read back from a new file is the one that had to be saved: folders, entries, files, attachments,
/// one-time codes (they are entries too), histories, dates and the custom data with the version of the vault.
/// </summary>
public static class VaultComparison
{
    public static bool Same(PwDatabase expected, PwDatabase actual) => Same(expected.CustomData, actual.CustomData) &&
        expected.RecycleBinEnabled == actual.RecycleBinEnabled && expected.RecycleBinUuid.Equals(actual.RecycleBinUuid) && Same(expected.RootGroup, actual.RootGroup);

    private static bool Same(PwGroup a, PwGroup b) => a.Uuid.Equals(b.Uuid) && Same(a.Name, b.Name) && Same(a.Notes, b.Notes) && Same(a.CustomData, b.CustomData) &&
        a.Entries.UCount == b.Entries.UCount && a.Groups.UCount == b.Groups.UCount &&
        a.Entries.Zip(b.Entries).All(pair => Same(pair.First, pair.Second)) && a.Groups.Zip(b.Groups).All(pair => Same(pair.First, pair.Second));

    private static bool Same(PwEntry a, PwEntry b) => a.Uuid.Equals(b.Uuid) && Same(a.CustomData, b.CustomData) &&
        a.Expires == b.Expires && Same(a.ExpiryTime, b.ExpiryTime) && Same(a.LastModificationTime, b.LastModificationTime) && Same(a.LocationChanged, b.LocationChanged) &&
        a.Strings.UCount == b.Strings.UCount && a.Strings.All(pair => b.Strings.Get(pair.Key) is { } other && Same(pair.Value, other)) &&
        a.Binaries.UCount == b.Binaries.UCount && a.Binaries.All(pair => b.Binaries.Get(pair.Key) is { } other && pair.Value.Equals(other, false)) &&
        a.History.UCount == b.History.UCount && a.History.Zip(b.History).All(pair => Same(pair.First, pair.Second));

    // A password is compared exactly. A note, for example, is protected only in memory: the file holds it as plain XML text.
    private static bool Same(ProtectedString expected, ProtectedString read) => expected.Equals(read, false) || !read.IsProtected && Same(expected.ReadString(), read.ReadString());

    private static bool Same(StringDictionaryEx a, StringDictionaryEx b) => a.Count == b.Count && a.All(pair => b.Get(pair.Key) is { } other && Same(pair.Value, other));

    // KDBX keeps whole seconds.
    private static bool Same(DateTime a, DateTime b) => a.Ticks / TimeSpan.TicksPerSecond == b.Ticks / TimeSpan.TicksPerSecond;

    /// <summary>
    /// Plain texts go through XML, which cannot hold control characters and reads every line break as "\n". That is not
    /// a damaged file: without this a name with such a character could never be saved.
    /// </summary>
    private static bool Same(string? a, string? b) => a == b || Plain(a) == Plain(b);
    internal static string Plain(string? text) => string.IsNullOrWhiteSpace(text) ? "" : StrUtil.SafeXmlString(text).Replace("\r\n", "\n").Replace('\r', '\n');
}
