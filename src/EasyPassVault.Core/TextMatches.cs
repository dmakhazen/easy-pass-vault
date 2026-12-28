using System.Text;

namespace EasyPassVault.Core;

/// <summary>One occurrence of a query: its place in the original text. It may be shorter or longer than the query.</summary>
public readonly record struct TextMatch(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// What is searched for. With <paramref name="BothAlphabets"/> a query of two or more characters also finds the same
/// letters written in the other alphabet: "tg" finds "ТГ", "яндекс" finds "Yandex". A plain string is searched as typed.
/// </summary>
public readonly record struct TextQuery(string? Text, bool BothAlphabets = false)
{
    public bool IsEmpty => string.IsNullOrEmpty(Text);
    public static implicit operator TextQuery(string? text) => new(text);
}

/// <summary>
/// Where a search query occurs in a text: for filtering, the yellow marks and the "next match" button. Display only.
/// Case is ignored. For both alphabets the two sides are spelled in Latin letters by one fixed table, letter by letter.
/// </summary>
public static class TextMatches
{
    private const string Cyrillic = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя";
    private static readonly string[] Latin =
    [
        "a", "b", "v", "g", "d", "e", "e", "zh", "z", "i", "y", "k", "l", "m", "n", "o", "p", "r", "s", "t", "u", "f", "h", "c",
        "ch", "sh", "sch", "", "y", "", "e", "yu", "ya"
    ];

    /// <summary>
    /// Occurrences of <paramref name="search"/> in <paramref name="text"/>, left to right and without overlaps.
    /// An empty query or text has no matches.
    /// </summary>
    public static IReadOnlyList<TextMatch> Find(string? text, TextQuery search, int limit = int.MaxValue)
    {
        var found = new List<TextMatch>();
        if (string.IsNullOrEmpty(text) || search.Text is not { Length: > 0 } query) return found;
        string needle = search.BothAlphabets ? Spell(query) : "";
        // A single letter would light up half of the text in the other alphabet, so it is searched for as typed.
        if (query.Length < 2 || needle.Length < 2)
        {
            for (int index = 0; found.Count < limit; index += query.Length)
            {
                index = text.IndexOf(query, index, StringComparison.OrdinalIgnoreCase);
                if (index < 0) break;
                found.Add(new(index, query.Length));
            }
            return found;
        }

        char[] spelled = System.Buffers.ArrayPool<char>.Shared.Rent(text.Length * 3);
        int[] sources = System.Buffers.ArrayPool<int>.Shared.Rent(text.Length * 3 + 1); // For every spelled letter: the character of the text it came from.
        try
        {
            int length = Spell(text, spelled, sources);
            sources[length] = text.Length;
            // A match takes whole characters: "s" is not a part of "ш", though it is spelled "sh".
            bool Whole(int position) => position == 0 || sources[position] != sources[position - 1];
            for (int index = 0; found.Count < limit;)
            {
                int next = spelled.AsSpan(index, length - index).IndexOf(needle);
                if (next < 0) break;
                index += next;
                int end = index + needle.Length;
                if (!Whole(index) || !Whole(end)) { index++; continue; }
                found.Add(new(sources[index], sources[end] - sources[index]));
                index = end;
            }
            return found;
        }
        finally
        {
            System.Buffers.ArrayPool<char>.Shared.Return(spelled, clearArray: true);
            System.Buffers.ArrayPool<int>.Shared.Return(sources);
        }
    }

    /// <summary>Whether the text contains the query by the same rules; an empty query is in every text.</summary>
    public static bool Contains(string text, TextQuery search) => search.Text is not { Length: > 0 } query ||
        text.Contains(query, StringComparison.OrdinalIgnoreCase) || (search.BothAlphabets && MayContain(text, query) && Find(text, search, 1).Count > 0);

    // The spelling of every letter up to the end of the Cyrillic block: up to three characters in one number, the first one lowest.
    private static readonly ulong[] Spelling = Enumerable.Range(0, 0x500).Select(code =>
    {
        string spelled = Spell(((char)code).ToString());
        ulong packed = (ulong)spelled.Length << 48;
        for (int n = 0; n < spelled.Length; n++) packed |= (ulong)spelled[n] << (16 * n);
        return packed;
    }).ToArray();

    /// <summary>A quick look without the places of the letters: false when the spelled query is not in the spelled text at all.</summary>
    private static bool MayContain(string text, string query)
    {
        string needle = Spell(query);
        if (query.Length < 2 || needle.Length < 2) return false; // Searched for as typed, and that was not found.
        char[] spelled = System.Buffers.ArrayPool<char>.Shared.Rent(text.Length * 3);
        try
        {
            return spelled.AsSpan(0, Spell(text, spelled, null)).IndexOf(needle) >= 0;
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(spelled, clearArray: true); }
    }

    /// <summary>Spells the text into the array, which must have three places for every letter; returns how many were taken.</summary>
    private static int Spell(string text, char[] spelled, int[]? sources)
    {
        int length = 0;
        for (int n = 0; n < text.Length; n++)
        {
            char letter = text[n];
            ulong packed = letter < Spelling.Length ? Spelling[letter] : char.ToLowerInvariant(letter) | 1UL << 48;
            for (int left = (int)(packed >> 48); left > 0; left--, packed >>= 16)
            {
                if (sources is not null) sources[length] = n;
                spelled[length++] = (char)packed;
            }
        }
        return length;
    }

    private const string LatinKeys = "`qwertyuiop[]asdfghjkl;'zxcvbnm,./";
    private const string RussianKeys = "ёйцукенгшщзхъфывапролджэячсмитьбю.";

    /// <summary>
    /// The query as it would be typed on the same keys with the other keyboard layout: "щкфсду" gives "oracle", "gjxnf"
    /// gives "почта". Null when nothing changes or the query is shorter than two characters.
    /// </summary>
    public static string? InOtherLayout(string query)
    {
        if (query.Length < 2) return null;
        string typed = query.ToLowerInvariant();
        // The full stop and the comma are on both layouts, so the letters decide which one was on.
        bool russian = typed.Any(letter => letter is >= 'а' and <= 'я' or 'ё');
        var (from, to) = russian ? (RussianKeys, LatinKeys) : (LatinKeys, RussianKeys);
        string other = string.Concat(typed.Select(letter => from.IndexOf(letter) is >= 0 and var key ? to[key] : letter));
        return other == typed ? null : other;
    }

    private static string Spell(string text)
    {
        var spelled = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char letter = char.ToLowerInvariant(text[i]);
            int known = letter < 128 ? -1 : Cyrillic.IndexOf(letter);
            if (known >= 0) spelled.Append(Latin[known]);
            else if (letter == 'x') spelled.Append("ks");
            else spelled.Append(letter == 'w' ? 'v' : letter);
        }
        return spelled.ToString();
    }
}
