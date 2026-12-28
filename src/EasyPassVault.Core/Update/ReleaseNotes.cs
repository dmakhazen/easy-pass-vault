using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyPassVault.Core;

/// <summary>What is new in one version. A change is a short text in several languages, by their two-letter names.</summary>
public sealed record VersionNotes(
    [property: JsonPropertyName("version"), JsonRequired] string Version,
    [property: JsonPropertyName("changes"), JsonRequired] IReadOnlyList<IReadOnlyDictionary<string, string>> Changes);

/// <summary>
/// The list of changes, src/EasyPassVault.Core/Update/release-notes.json. It is inside the program ("What's new" after an update)
/// and, signed, next to every release ("What's new" before it).
/// </summary>
public static class ReleaseNotes
{
    public const int MaxVersions = 30, MaxChanges = 12, MaxText = 300;

    private static readonly Lazy<IReadOnlyList<VersionNotes>> OfThisProgram = new(() => Parse(UpdateKey.Resource("release-notes.json")));
    public static IReadOnlyList<VersionNotes> BuiltIn => OfThisProgram.Value;

    public static IReadOnlyList<VersionNotes> Parse(string json) =>
        Clean(JsonSerializer.Deserialize<List<VersionNotes>>(json, UpdateManifest.Json) ?? throw new JsonException("No list of changes."));

    /// <summary>Checks the versions and the sizes: the texts are shown in the window as they are.</summary>
    internal static IReadOnlyList<VersionNotes> Clean(IReadOnlyList<VersionNotes> notes)
    {
        if (notes.Count > MaxVersions) throw new JsonException("Too many versions in the list of changes.");
        foreach (var note in notes)
            if (note?.Changes is null || UpdateVersion.Parse(note.Version) is null || note.Changes.Count is 0 or > MaxChanges || note.Changes.Any(change => change is null || change.Count == 0 ||
                change.Values.Any(text => string.IsNullOrWhiteSpace(text) || text.Length > MaxText || text.Any(char.IsControl))))
                throw new JsonException("A wrong entry in the list of changes: " + note?.Version);
        return notes.OrderByDescending(note => UpdateVersion.Parse(note.Version)).ToArray();
    }

    /// <summary>The changes after one version and up to another, the newest first.</summary>
    public static IReadOnlyList<VersionNotes> Between(IReadOnlyList<VersionNotes> notes, Version after, Version upTo) =>
        notes.Where(note => UpdateVersion.Parse(note.Version) is { } version && version > after && version <= upTo).ToArray();

    /// <summary>The text for the language of the interface ("pt-BR" takes "pt"), otherwise the English one.</summary>
    public static string TextFor(IReadOnlyDictionary<string, string> change, string culture) =>
        change.TryGetValue(culture.Split('-')[0], out var own) ? own : change.TryGetValue("en", out var english) ? english : change.Values.First();
}
