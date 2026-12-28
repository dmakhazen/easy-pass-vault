using System.Diagnostics;
using KeePassLib;

namespace EasyPassVault.Core;

/// <summary>The latest former version of an item that has the query.</summary>
/// <param name="Key">The key of the version, as in <see cref="ItemVersion"/>.</param>
/// <param name="Field">Where the query is: t title, l login, u site, n note or text, a the name of an attachment; the first of them in this order.</param>
/// <param name="Line">The line with the query; for attachments their names, also of those that were too large to stay in the history.</param>
public sealed record FormerFind(string Id, string Key, int Number, DateTime SavedAt, char Field, string Line)
{
    /// <summary>Not the line with the text of the user.</summary>
    public override string ToString() => nameof(FormerFind);
}

/// <summary>
/// The search through former versions, by the same fields and rules as the list: never through passwords. The texts are put
/// together once, when they are first needed, and stay in memory until this object is dropped. It reads the vault as it was
/// when it was made: a save makes a new one. It may be used from another thread, so a long history does not hold the window.
/// </summary>
public sealed class FormerSearch
{
    private readonly record struct Version(string Key, int Number, DateTime SavedAt, string Title, string Login, string Site, string Text, string[] Files) { public override string ToString() => nameof(Version); }

    private sealed class Source(PwEntry entry)
    {
        private List<Version>? versions;
        public string Id { get; } = entry.Uuid.ToHexString();

        /// <summary>From the newest to the oldest. A version whose text cannot be put together cannot be shown either, so it is left out.</summary>
        public List<Version> Versions
        {
            get
            {
                lock (this)
                    return versions ??= VaultHistory.InOrder(VaultHistory.Read(entry)).Where(node => !node.IsCurrent && node.Text is not null).Reverse()
                        .Select(node => new Version(node.Key, node.Number, node.SavedAt, node.Source.Strings.ReadSafe(PwDefs.TitleField),
                            node.Source.Strings.ReadSafe(PwDefs.UserNameField), node.Source.Strings.ReadSafe(PwDefs.UrlField), node.Text!,
                            node.Source.Binaries.Select(pair => pair.Key).Concat(VaultHistory.Skipped(node.Source).Select(file => file.Name)).ToArray())).ToList();
            }
        }
    }

    private readonly Source[] sources;
    internal FormerSearch(IEnumerable<PwEntry> entries) => sources = entries.Where(entry => entry.History.UCount > 0).Select(entry => new Source(entry)).ToArray();

    public Run Find(TextQuery query) => new(this, query);

    /// <summary>How many times the query is in the note or the text of the version.</summary>
    public int CountInText(FormerFind find, TextQuery query, int most) =>
        sources.FirstOrDefault(source => source.Id == find.Id)?.Versions.Where(version => version.Key == find.Key).Select(version => TextMatches.Find(version.Text, query, most).Count).FirstOrDefault() ?? 0;

    /// <summary>One search. It can be done in parts: a short one at once, the rest of a long one in the background.</summary>
    public sealed class Run
    {
        private readonly Source[] sources;
        private readonly TextQuery query;
        private readonly List<FormerFind> found = [];
        private int next;

        internal Run(FormerSearch search, TextQuery query) => (sources, this.query) = (search.sources, query);

        /// <summary>Complete only after <see cref="Continue"/> has returned true.</summary>
        public IReadOnlyList<FormerFind> Found => found;

        /// <summary>Goes on for about <paramref name="time"/>, or to the end when it is null. True: everything was looked through.</summary>
        public bool Continue(TimeSpan? time = null, CancellationToken cancel = default)
        {
            var watch = Stopwatch.StartNew();
            for (; next < sources.Length; next++)
            {
                cancel.ThrowIfCancellationRequested();
                if (time is { } limit && watch.Elapsed >= limit) return false;
                var source = sources[next];
                foreach (var version in source.Versions)
                {
                    cancel.ThrowIfCancellationRequested();
                    var (field, text) = TextMatches.Contains(version.Title, query) ? ('t', version.Title) : TextMatches.Contains(version.Login, query) ? ('l', version.Login)
                        : TextMatches.Contains(version.Site, query) ? ('u', version.Site) : TextMatches.Contains(version.Text, query) ? ('n', version.Text)
                        : version.Files.Where(name => TextMatches.Contains(name, query)).ToArray() is { Length: > 0 } files ? ('a', string.Join(", ", files)) : (' ', "");
                    if (field == ' ') continue;
                    found.Add(new(source.Id, version.Key, version.Number, version.SavedAt, field, LineOf(text)));
                    break;
                }
            }
            return true;
        }

        private string LineOf(string text)
        {
            int at = TextMatches.Find(text, query, 1) is [var match] ? match.Start : 0;
            int start = at == 0 ? 0 : text.LastIndexOfAny(['\n', '\r'], at - 1) + 1, end = text.IndexOfAny(['\n', '\r'], at);
            return text[start..(end < 0 ? text.Length : end)].Trim();
        }
    }
}
