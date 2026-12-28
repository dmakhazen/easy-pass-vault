namespace EasyPassVault.Core;

/// <summary>A line of the old or the new text with its number, counted from 1.</summary>
public readonly record struct DiffLine(int Number, string Text) { public override string ToString() => nameof(DiffLine); }

/// <summary>One changed place: the lines that were there and the lines that are there now.</summary>
public sealed record DiffPlace(IReadOnlyList<DiffLine> Was, IReadOnlyList<DiffLine> Now);

/// <summary>What changed between two texts, line by line. Only for showing: nothing is applied from it.</summary>
public static class TextDiff
{
    // Larger pieces are first divided at lines that occur once in both texts, so a long text never takes long.
    private const long MaxCells = 4_000_000;

    public static IReadOnlyList<DiffPlace> Compare(string was, string now)
    {
        string[] a = Lines(was), b = Lines(now);
        var pairs = CommonLines(a, b);
        pairs.Add((a.Length, b.Length));
        var places = new List<DiffPlace>();
        int i = 0, j = 0;
        foreach (var (nextA, nextB) in pairs)
        {
            if (nextA > i || nextB > j)
                places.Add(new(Enumerable.Range(i, nextA - i).Select(n => new DiffLine(n + 1, a[n])).ToList(), Enumerable.Range(j, nextB - j).Select(n => new DiffLine(n + 1, b[n])).ToList()));
            (i, j) = (nextA + 1, nextB + 1);
        }
        return places;
    }

    /// <summary>The numbers, from 0, of the lines that stayed, in both texts from top to bottom.</summary>
    internal static List<(int A, int B)> CommonLines(string[] a, string[] b)
    {
        var pairs = new List<(int A, int B)>();
        Match(a, 0, a.Length, b, 0, b.Length, pairs);
        return pairs;
    }

    /// <summary>The part of two versions of a line that differs: where it starts and how long it is in each. Whole lines if almost nothing is common.</summary>
    public static (int Start, int WasLength, int NowLength) Inside(string was, string now)
    {
        int start = 0, end = 0, shorter = Math.Min(was.Length, now.Length);
        while (start < shorter && was[start] == now[start]) start++;
        while (end < shorter - start && was[^(end + 1)] == now[^(end + 1)]) end++;
        // Never between the two halves of one character.
        if (start > 0 && char.IsHighSurrogate(was[start - 1])) start--;
        if (end > 0 && char.IsLowSurrogate(was[^end])) end--;
        return start + end < 4 ? (0, was.Length, now.Length) : (start, was.Length - start - end, now.Length - start - end);
    }

    private static string[] Lines(string text) => text.Length == 0 ? [] : text.ReplaceLineEndings("\n").Split('\n');

    private static void Match(string[] a, int fromA, int toA, string[] b, int fromB, int toB, List<(int, int)> pairs)
    {
        while (fromA < toA && fromB < toB && a[fromA] == b[fromB]) pairs.Add((fromA++, fromB++));
        int tail = 0;
        while (toA - tail > fromA && toB - tail > fromB && a[toA - tail - 1] == b[toB - tail - 1]) tail++;
        (toA, toB) = (toA - tail, toB - tail);
        if (fromA < toA && fromB < toB)
        {
            if ((long)(toA - fromA) * (toB - fromB) <= MaxCells) Longest(a, fromA, toA, b, fromB, toB, pairs);
            else
            {
                foreach (var (anchorA, anchorB) in Anchors(a, fromA, toA, b, fromB, toB))
                {
                    Match(a, fromA, anchorA, b, fromB, anchorB, pairs);
                    pairs.Add((anchorA, anchorB));
                    (fromA, fromB) = (anchorA + 1, anchorB + 1);
                }
                // What is left after the last anchor has no common unique lines when it is still large: it stays one place.
                if ((long)(toA - fromA) * (toB - fromB) <= MaxCells) Match(a, fromA, toA, b, fromB, toB, pairs);
            }
        }
        for (int n = 0; n < tail; n++) pairs.Add((toA + n, toB + n));
    }

    /// <summary>The longest common sequence of lines.</summary>
    private static void Longest(string[] a, int fromA, int toA, string[] b, int fromB, int toB, List<(int, int)> pairs)
    {
        int rows = toA - fromA, columns = toB - fromB;
        var length = new int[(rows + 1) * (columns + 1)];
        for (int i = rows - 1; i >= 0; i--)
            for (int j = columns - 1; j >= 0; j--)
                length[i * (columns + 1) + j] = a[fromA + i] == b[fromB + j] ? length[(i + 1) * (columns + 1) + j + 1] + 1
                    : Math.Max(length[(i + 1) * (columns + 1) + j], length[i * (columns + 1) + j + 1]);
        for (int i = 0, j = 0; i < rows && j < columns;)
        {
            if (a[fromA + i] == b[fromB + j]) pairs.Add((fromA + i++, fromB + j++));
            else if (length[(i + 1) * (columns + 1) + j] >= length[i * (columns + 1) + j + 1]) i++;
            else j++;
        }
    }

    /// <summary>Lines that occur exactly once in both pieces and keep their order (patience diff).</summary>
    private static List<(int A, int B)> Anchors(string[] a, int fromA, int toA, string[] b, int fromB, int toB)
    {
        static Dictionary<string, int> Unique(string[] lines, int from, int to)
        {
            var places = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int n = from; n < to; n++) places[lines[n]] = places.ContainsKey(lines[n]) ? -1 : n;
            return places;
        }
        var inB = Unique(b, fromB, toB);
        var common = Unique(a, fromA, toA).Where(line => line.Value >= 0 && inB.GetValueOrDefault(line.Key, -1) >= 0)
            .Select(line => (A: line.Value, B: inB[line.Key])).OrderBy(pair => pair.A).ToList();
        // The longest increasing sequence of places in the new text.
        var ends = new List<int>();
        var previous = new int[common.Count];
        for (int n = 0; n < common.Count; n++)
        {
            int low = 0, high = ends.Count;
            while (low < high) { int middle = (low + high) / 2; if (common[ends[middle]].B < common[n].B) low = middle + 1; else high = middle; }
            previous[n] = low == 0 ? -1 : ends[low - 1];
            if (low == ends.Count) ends.Add(n); else ends[low] = n;
        }
        var result = new List<(int, int)>();
        for (int n = ends.Count == 0 ? -1 : ends[^1]; n >= 0; n = previous[n]) result.Add(common[n]);
        result.Reverse();
        return result;
    }
}
