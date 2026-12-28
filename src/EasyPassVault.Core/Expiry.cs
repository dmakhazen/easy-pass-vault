using System.Globalization;

namespace EasyPassVault.Core;

/// <summary>How a date is marked: quietly, yellow for the last days including the day itself, red after it.</summary>
public enum ExpiryTone { Calm, Soon, Over }

/// <summary>
/// Dates until which something is valid. A date is valid to the end of that day by the local time. The date is written the
/// same way in every interface language: dd.MM.yyyy.
/// </summary>
public static class Expiry
{
    public const int SoonDays = 14;
    public const string DateFormat = "dd.MM.yyyy";

    /// <summary>0 on the last day, negative after it.</summary>
    public static int DaysLeft(DateOnly date, DateOnly today) => date.DayNumber - today.DayNumber;

    public static ExpiryTone ToneOf(int daysLeft) => daysLeft < 0 ? ExpiryTone.Over : daysLeft <= SoonDays ? ExpiryTone.Soon : ExpiryTone.Calm;

    public static string Format(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    /// <summary>A date typed by hand: one-digit days and months are accepted, days that do not exist are not.</summary>
    public static bool TryParse(string? text, out DateOnly date) =>
        DateOnly.TryParseExact((text ?? "").Trim(), ["dd.MM.yyyy", "d.M.yyyy", "dd.M.yyyy", "d.MM.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out date) &&
        date.Year is >= 2000 and <= 2999;

    /// <summary>The last second of the day in the given zone, as KDBX keeps it: UTC with whole seconds.</summary>
    public static DateTime ToUtc(DateOnly date, TimeZoneInfo zone)
    {
        var end = date.ToDateTime(new TimeOnly(23, 59, 59));
        // Not ConvertTimeToUtc: it refuses the hour that is skipped when the clocks change.
        return DateTime.SpecifyKind(end - zone.GetUtcOffset(end), DateTimeKind.Utc);
    }

    /// <summary>The day of a moment written by another program, which may be any time of the day.</summary>
    public static DateOnly FromUtc(DateTime utc, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));

    /// <summary>The nearest date of an item: its own one or one of its lines. Null without dates.</summary>
    public static DateOnly? Nearest(VaultItem item)
    {
        DateOnly? nearest = item.Expires;
        foreach (var mark in ExpiryMarks.Of(item))
            if (nearest is null || mark.Date < nearest) nearest = mark.Date;
        return nearest;
    }
}

/// <summary>A date at the end of a line of a text.</summary>
/// <param name="LineStart">Where the line begins.</param>
/// <param name="BodyEnd">Where the text of the line ends: before the space in front of the mark.</param>
/// <param name="Start">The bracket that opens the mark.</param>
/// <param name="End">After the bracket that closes it.</param>
public readonly record struct ExpiryMark(int LineStart, int BodyEnd, int Start, int End, DateOnly Date);

/// <summary>
/// The mark "[до 10.01.2027]" at the end of a line. It is a part of the text, the same in every interface language, so the
/// date moves, is copied and is deleted together with its line. Anything that is not exactly such a mark is ordinary text.
/// </summary>
public static class ExpiryMarks
{
    private const string Opening = "[до";
    private const int MarkLength = 15; // "[до", a space, ten characters of the date, "]".

    /// <summary>The mark as it is written: with a no-break space, so a long line is never broken inside it.</summary>
    public static string Stamp(DateOnly date) => $"{Opening}\u00A0{Expiry.Format(date)}]";

    /// <summary>JSON has no place for such marks: they would make the text invalid.</summary>
    public static bool IsAllowed(VaultItem item) =>
        !(item.Kind == ItemKind.Text && item.Title.Trim().EndsWith(".json", StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<ExpiryMark> Of(VaultItem item) => IsAllowed(item) ? Parse(item.Text) : [];

    /// <summary>All marks from top to bottom. The text is searched for "[до" once, so long texts cost little.</summary>
    public static IReadOnlyList<ExpiryMark> Parse(string text)
    {
        List<ExpiryMark>? found = null;
        for (int index = text.IndexOf(Opening, StringComparison.Ordinal); index >= 0; index = text.IndexOf(Opening, index + 1, StringComparison.Ordinal))
        {
            int end = index + MarkLength;
            if (end > text.Length || text[end - 1] != ']' || text[index + 3] is not (' ' or '\u00A0')) continue;
            // Two digits everywhere: this form is written by the program and is easy to tell from other text.
            if (!DateOnly.TryParseExact(text.AsSpan(index + 4, 10), Expiry.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date.Year is < 2000 or > 2999) continue;
            int lineEnd = TextMarkup.LineEnd(text, end);
            if (text.AsSpan(end, lineEnd - end).Trim(" \t\u00A0").Length > 0) continue; // Not at the end of the line.
            int bodyEnd = index > 0 && text[index - 1] is ' ' or '\u00A0' ? index - 1 : index;
            (found ??= []).Add(new(TextMarkup.LineStart(text, index), bodyEnd, index, end, date));
        }
        return found ?? (IReadOnlyList<ExpiryMark>)[];
    }

    /// <summary>The mark of the line that holds the position, if there is one.</summary>
    public static ExpiryMark? At(string text, int position)
    {
        int start = TextMarkup.LineStart(text, position), end = TextMarkup.LineEnd(text, start);
        foreach (var mark in Parse(text[start..end]))
            return new(start, start + mark.BodyEnd, start + mark.Start, start + mark.End, mark.Date);
        return null;
    }

    /// <summary>
    /// The lines a selection touches that may have a date: not empty and not a separator. A selection that ends at the very
    /// beginning of a line does not include it. Each line is given by its start.
    /// </summary>
    public static IReadOnlyList<int> Lines(string text, int selectionStart, int selectionLength)
    {
        var lines = new List<int>();
        int last = Math.Clamp(selectionStart + selectionLength, 0, text.Length);
        for (int start = TextMarkup.LineStart(text, selectionStart); ;)
        {
            int end = TextMarkup.LineEnd(text, start);
            var line = text.AsSpan(start, end - start);
            if (!line.IsWhiteSpace() && !TextMarkup.IsSeparator(line)) lines.Add(start);
            if (end >= text.Length) break;
            start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
            if (start >= last) break;
        }
        return lines;
    }

    /// <summary>Gives the lines a date, replaces the one they have, or removes it (null). Null when nothing changes.</summary>
    public static TextEdit? Set(string text, IReadOnlyList<int> lines, DateOnly? date)
    {
        if (lines.Count == 0) return null;
        int first = lines[0], end = TextMarkup.LineEnd(text, lines[^1]);
        var result = new System.Text.StringBuilder();
        int copied = first;
        foreach (int line in lines)
        {
            int lineEnd = TextMarkup.LineEnd(text, line);
            int bodyEnd = At(text, line) is { } mark ? mark.BodyEnd : lineEnd;
            string body = text[copied..bodyEnd];
            result.Append(date is null && bodyEnd == lineEnd ? body : body.TrimEnd(' ', '\t', '\u00A0'));
            if (date is { } day) result.Append(' ').Append(Stamp(day));
            copied = lineEnd;
        }
        result.Append(text, copied, end - copied);
        string insert = result.ToString();
        return insert == text[first..end] ? null : new(first, end - first, insert, first);
    }

    // ----- Keys near a mark. The mark stays at the end of its line while the text before it is edited. -----

    /// <summary>Where typed text goes when the caret is right after a mark: before it, so the mark stays the last.</summary>
    public static int TypingPosition(string text, int caret) => At(text, caret) is { } mark && caret >= mark.End ? mark.BodyEnd : caret;

    /// <summary>Enter at the end of the text of a line starts a new line after the mark and leaves the date where it was.</summary>
    public static int EnterPosition(string text, int caret) =>
        At(text, caret) is { } mark && mark.BodyEnd > mark.LineStart && caret >= mark.BodyEnd && caret <= mark.Start ? TextMarkup.LineEnd(text, caret) : caret;

    /// <summary>
    /// Backspace right after a mark and Delete right before it remove the whole mark. At the border of two lines they join the
    /// lines, and the mark of the upper line goes to the end of the joined one. Null: the key works as usual.
    /// </summary>
    public static TextEdit? Erase(string text, int caret, bool backspace)
    {
        if (At(text, caret) is { } mark)
        {
            if (backspace ? caret == mark.End : caret == mark.BodyEnd || caret == mark.Start) return new(mark.BodyEnd, TextMarkup.LineEnd(text, caret) - mark.BodyEnd, "", mark.BodyEnd);
        }
        int start = TextMarkup.LineStart(text, caret), end = TextMarkup.LineEnd(text, caret);
        int upperEnd, lower;
        if (backspace && caret == start && start > 0) { lower = start; upperEnd = start - (start > 1 && text[start - 1] == '\n' && text[start - 2] == '\r' ? 2 : 1); }
        else if (!backspace && caret == end && end < text.Length) { upperEnd = end; lower = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1); }
        else return null;
        if (At(text, upperEnd) is not { } upper) return null;
        // The lower line keeps no date of its own: the joined line has one, the nearest place for it is the end.
        int lowerEnd = At(text, lower) is { } own ? own.BodyEnd : TextMarkup.LineEnd(text, lower);
        string joined = text[lower..lowerEnd] + text[upper.BodyEnd..upper.End];
        return new(upper.BodyEnd, TextMarkup.LineEnd(text, lower) - upper.BodyEnd, joined, upper.BodyEnd);
    }
}
