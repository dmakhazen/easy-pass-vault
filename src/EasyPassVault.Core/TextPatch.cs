using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EasyPassVault.Core;

/// <summary>
/// A former text stored as the lines in which it differs from another one, its base. The hash of the base and of the result
/// go along: a patch applied to anything else gives null and never a wrong text. Lines are divided only at "\n", so the
/// result is exact to the character.
/// </summary>
public static class TextPatch
{
    private const string Format = "1";

    public static string HashOf(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Null when the patch would not be smaller than the text itself, or does not give it back exactly.</summary>
    public static string? Make(string from, string wanted)
    {
        string[] a = from.Split('\n'), b = wanted.Split('\n');
        var patch = new StringBuilder().Append(Format).Append('|').Append(HashOf(from)).Append('|').Append(HashOf(wanted));
        int i = 0, j = 0;
        foreach (var (nextA, nextB) in TextDiff.CommonLines(a, b).Append((a.Length, b.Length)))
        {
            if (nextA > i || nextB > j)
            {
                patch.Append(CultureInfo.InvariantCulture, $"\n@{i},{nextA - i},{nextB - j}");
                for (int n = j; n < nextB; n++) patch.Append('\n').Append(b[n]);
                if (patch.Length >= wanted.Length) return null;
            }
            (i, j) = (nextA + 1, nextB + 1);
        }
        string result = patch.ToString();
        return result.Length < wanted.Length && Apply(result, from) == wanted ? result : null;
    }

    /// <summary>The hash of the text the patch starts from; null when this is not a patch.</summary>
    public static string? BaseOf(string patch) => Head(patch)?[1];
    public static string? ResultOf(string patch) => Head(patch)?[2];

    private static string[]? Head(string patch)
    {
        int end = patch.IndexOf('\n');
        string[] head = (end < 0 ? patch : patch[..end]).Split('|');
        return head.Length == 3 && head[0] == Format && head[1].Length == 64 && head[2].Length == 64 ? head : null;
    }

    /// <summary>The former text, or null when the base is another text or the patch is damaged.</summary>
    public static string? Apply(string patch, string from)
    {
        if (Head(patch) is not { } head || HashOf(from) != head[1]) return null;
        string[] a = from.Split('\n'), lines = patch.Split('\n');
        var result = new List<string>(a.Length);
        int at = 0;
        for (int n = 1; n < lines.Length;)
        {
            string[] numbers = lines[n].StartsWith('@') ? lines[n][1..].Split(',') : [];
            if (numbers.Length != 3 || !Number(numbers[0], out int start) || !Number(numbers[1], out int removed) || !Number(numbers[2], out int added) ||
                start < at || removed > a.Length - start || start > a.Length || added > lines.Length - n - 1) return null;
            result.AddRange(a[at..start]);
            result.AddRange(lines[(n + 1)..(n + 1 + added)]);
            at = start + removed;
            n += 1 + added;
        }
        result.AddRange(a[at..]);
        string text = string.Join('\n', result);
        return HashOf(text) == head[2] ? text : null;

        static bool Number(string part, out int value) => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
