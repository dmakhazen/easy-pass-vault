using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EasyPassVault.Core;

namespace EasyPassVault.App;

/// <summary>A layer that only draws: lies under or over the text box and never takes the mouse.</summary>
public sealed class MarkupLayer : FrameworkElement
{
    internal Action<DrawingContext>? Draw;
    public MarkupLayer() { IsHitTestVisible = false; ClipToBounds = true; Focusable = false; }
    protected override void OnRender(DrawingContext dc) => Draw?.Invoke(dc);
}

/// <summary>
/// Shows "# " lines as a green band and "---" lines as a thin line with three dots (MdBand.dc.html) without touching
/// the text: the plain <see cref="TextBox"/> keeps editing, selection, undo, IME and plain-text clipboard as before.
/// A layer under the box draws its background and the bands; a layer over it covers the lines the caret is not on,
/// drawing the heading without its "# " and the separator without its "---". The caret's line (and any selected line)
/// is left to the text box, so its marks are visible and edited as ordinary characters. Dates at the ends of lines,
/// "[до 10.01.2027]", are covered with labels in the same way.
/// </summary>
internal sealed class TextMarkupView
{
    private static readonly Brush FieldBrush = Paint.Field;
    private static readonly Brush BandBrush = Paint.Band;
    private static readonly Brush BandText = Paint.OnBand;
    private static readonly Brush DotBrush = Paint.RuleDot;
    private static readonly Pen RulePen = new(Paint.Rule, 1);
    private static readonly Brush HitBrush = Paint.Hit;
    private static readonly Brush CurrentHitBrush = Paint.HitCurrent;
    private static readonly Pen CurrentHitPen = new(Paint.HitCurrentLine, 1);
    private const int MaxHits = 1000;

    private readonly TextBox box;
    private readonly MarkupLayer under, over;
    private readonly List<Mark> marks = [];
    private readonly List<(Rect Area, bool Current, string Text)> hits = [];
    private IReadOnlyList<TextMatch> matches = [];
    private TextQuery query;
    private int currentHit = -1;
    private bool scheduled;

    private sealed record Mark(MarkupKind Kind, Rect Line, double TextLeft, bool Active, string Text, int TextStart) { public override string ToString() => nameof(Mark); }

    /// <summary>A date at the end of a line, drawn as a small label over its text "[до 10.01.2027]".</summary>
    private sealed record Label(ExpiryMark Mark, Rect Area, Brush Back, FormattedText Text, IReadOnlyList<Rect> Covers);
    private static readonly Brush[] LabelBacks = [Paint.GoodBack, Paint.WarnBack, Paint.BadBack];
    private static readonly Brush[] LabelInks = [Paint.AccentInk, Paint.WarnInk, Paint.BadInk];
    private static readonly Brush PointedBrush = Paint.Pointed;
    private readonly List<Label> labels = [];
    private readonly List<Rect> pointed = [];
    private IReadOnlyList<int> pointedLines = [];
    private Func<DateOnly, (string Text, string Short, ExpiryTone Tone)>? describeDate;

    public TextMarkupView(TextBox box, MarkupLayer under, MarkupLayer over)
    {
        this.box = box; this.under = under; this.over = over;
        under.Draw = DrawUnder;
        over.Draw = DrawOver;
        box.TextChanged += (_, _) => Schedule();
        box.SelectionChanged += (_, _) => Schedule();
        box.GotKeyboardFocus += (_, _) => Schedule();
        box.LostKeyboardFocus += (_, _) => Schedule();
        box.SizeChanged += (_, _) => Schedule();
        box.IsVisibleChanged += (_, _) => Schedule();
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Schedule()));
    }

    /// <summary>Headings and separators found by the last update, for tests: kind and whether the marks are hidden.</summary>
    internal IReadOnlyList<(MarkupKind Kind, bool Hidden)> Shown => marks.Select(mark => (mark.Kind, !mark.Active)).ToArray();

    /// <summary>
    /// The search query to mark yellow in the text and the number of the match to mark stronger (-1: none).
    /// Drawing only: the text, the selection and the caret are not touched.
    /// </summary>
    internal void SetSearch(TextQuery query, int current)
    {
        if (this.query == query && currentHit == current) return;
        this.query = query; currentHit = current;
        Schedule();
    }

    /// <summary>The first line of the current match in the text box's coordinates, as of the last update.</summary>
    internal Rect? CurrentHit => hits.Where(hit => hit.Current).Select(hit => (Rect?)hit.Area).FirstOrDefault();

    /// <summary>The number of marked pieces as of the last update, for tests.</summary>
    internal int HitAreas => hits.Count;

    /// <summary>How dates are worded; null draws no labels, as in a JSON file, and the marks stay ordinary text.</summary>
    internal void SetDates(Func<DateOnly, (string Text, string Short, ExpiryTone Tone)>? describe)
    {
        if (describeDate is null && describe is null) return;
        describeDate = describe;
        Schedule();
    }

    /// <summary>
    /// Shows labels on the caret's line too, until the user goes on editing, and gives the lines that begin at these
    /// positions a background: the ones the date window is open for, or the one jumped to.
    /// </summary>
    internal void StartPointing(IReadOnlyList<int> lineStarts)
    {
        IsPointing = true;
        pointedLines = lineStarts;
        Schedule();
    }

    internal void EndPointing()
    {
        if (!IsPointing) return;
        IsPointing = false;
        pointedLines = [];
        Schedule();
    }

    internal bool IsPointing { get; private set; }

    /// <summary>The label under a point of the text box; none on the line being edited, where the mark is shown as text.</summary>
    internal (ExpiryMark Mark, Rect Area)? LabelAt(Point point) =>
        labels.Where(label => label.Area.Contains(point)).Select(label => ((ExpiryMark, Rect)?)(label.Mark, label.Area)).FirstOrDefault();

    /// <summary>Labels as of the last update, for tests.</summary>
    internal IReadOnlyList<(string Text, Rect Area, ExpiryMark Mark)> Labels => labels.Select(label => (label.Text.Text, label.Area, label.Mark)).ToArray();

    /// <summary>The rectangle of a line in the text box's coordinates.</summary>
    internal Rect LineArea(int lineStart)
    {
        Rect first = box.GetRectFromCharacterIndex(lineStart);
        Rect last = box.GetRectFromCharacterIndex(TextMarkup.LineEnd(box.Text, lineStart));
        return first.IsEmpty || last.IsEmpty ? Rect.Empty : new Rect(first.X, first.Top, Math.Max(0, box.ActualWidth - first.X - 8), Math.Max(0, last.Bottom - first.Top));
    }

    /// <summary>Line positions are known only after layout, so the layers are redrawn after it.</summary>
    private void Schedule()
    {
        if (scheduled) return;
        scheduled = true;
        box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Update);
    }

    internal void Update()
    {
        scheduled = false;
        marks.Clear();
        hits.Clear();
        labels.Clear();
        pointed.Clear();
        matches = [];
        try { Collect(); CollectHits(); CollectLabels(); }
        catch (InvalidOperationException) { marks.Clear(); hits.Clear(); labels.Clear(); pointed.Clear(); } // Layout not ready: draw plain text, the next change redraws.
        under.InvalidateVisual();
        over.InvalidateVisual();
    }

    private void Collect()
    {
        if (box.ActualWidth <= 0) return;
        string text = box.Text;
        var lines = TextMarkup.Parse(text);
        if (lines.Count == 0) return;
        if (!box.IsArrangeValid) box.UpdateLayout();
        bool focused = box.IsKeyboardFocusWithin;
        int selectionStart = box.SelectionStart, selectionEnd = selectionStart + box.SelectionLength;
        foreach (var line in lines)
        {
            Rect first = box.GetRectFromCharacterIndex(line.Start);
            if (first.IsEmpty) continue;
            Rect last = box.GetRectFromCharacterIndex(line.Start + line.Length - 1, true);
            double bottom = last.IsEmpty ? first.Bottom : Math.Max(first.Bottom, last.Bottom);
            bool active = focused && selectionStart <= line.Start + line.Length && selectionEnd >= line.Start;
            // The date of a heading is not a part of its words: the label is drawn after them.
            int wordsEnd = line.Kind == MarkupKind.Heading && describeDate is not null && ExpiryMarks.At(text, line.Start) is { } date
                ? Math.Max(date.BodyEnd, line.Start + TextMarkup.HeadingPrefix.Length) : line.Start + line.Length;
            string shown = line.Kind == MarkupKind.Heading ? text[(line.Start + TextMarkup.HeadingPrefix.Length)..wordsEnd] : "";
            marks.Add(new(line.Kind, new Rect(first.X, first.Top, 0, Math.Max(0, bottom - first.Top)), first.X, active, shown,
                line.Start + (line.Kind == MarkupKind.Heading ? TextMarkup.HeadingPrefix.Length : 0)));
        }
    }

    private ScrollViewer? outer; // The field grows with its text and is scrolled by the pane around it.

    /// <summary>
    /// The part of the text that is seen, with some lines around it. Asking the box for the place of a letter is slow in a long
    /// text, so only the matches in this part are placed; the pane tells when it is scrolled.
    /// </summary>
    private (int Start, int End) Seen()
    {
        if (outer is null)
        {
            for (DependencyObject? parent = VisualTreeHelper.GetParent(box); parent is not null && outer is null; parent = VisualTreeHelper.GetParent(parent)) outer = parent as ScrollViewer;
            if (outer is null) return (0, int.MaxValue);
            outer.ScrollChanged += (_, e) => { if (e.OriginalSource == outer && !query.IsEmpty && (e.VerticalChange != 0 || e.ViewportHeightChange != 0)) Schedule(); };
        }
        if (!outer.IsAncestorOf(box) || outer.ViewportHeight <= 0) return (0, int.MaxValue);
        const double around = 300;
        double top = -box.TranslatePoint(new Point(), outer).Y - around, bottom = top + outer.ViewportHeight + 2 * around;
        int start = top <= 0 ? 0 : box.GetCharacterIndexFromPoint(new Point(1, Math.Min(top, box.ActualHeight - 1)), true);
        int end = bottom >= box.ActualHeight ? int.MaxValue : box.GetCharacterIndexFromPoint(new Point(box.ActualWidth - 1, Math.Max(1, bottom)), true);
        return (Math.Max(0, start), end < 0 ? int.MaxValue : end);
    }

    /// <summary>One rectangle per line of every match of the query that is seen; a match wrapped by the box gives several.</summary>
    private void CollectHits()
    {
        if (query.IsEmpty || box.ActualWidth <= 0) return;
        string text = box.Text;
        matches = TextMatches.Find(text, query, MaxHits);
        if (matches.Count == 0) return;
        if (!box.IsArrangeValid) box.UpdateLayout();
        var (start, end) = Seen();
        for (int number = 0; number < matches.Count; number++)
        {
            if (number != currentHit && (matches[number].End < start || matches[number].Start > end)) continue;
            Rect area = Rect.Empty;
            int from = matches[number].Start;
            void Add(int to) => hits.Add((area, number == currentHit, text[from..to].TrimEnd('\r', '\n')));
            for (int index = matches[number].Start; index < matches[number].End; index++)
            {
                if (text[index] is '\r' or '\n') continue;
                Rect left = box.GetRectFromCharacterIndex(index), right = box.GetRectFromCharacterIndex(index, true);
                if (left.IsEmpty || right.IsEmpty) continue;
                var glyph = new Rect(new Point(Math.Min(left.X, right.X), left.Top), new Point(Math.Max(left.X, right.X), left.Bottom));
                if (!area.IsEmpty && Math.Abs(area.Top - glyph.Top) < 0.5) { area.Union(glyph); continue; }
                if (!area.IsEmpty) Add(index);
                area = glyph;
                from = index;
            }
            if (!area.IsEmpty) Add(matches[number].End);
        }
    }

    /// <summary>
    /// A label for every date, except on the lines the caret or the selection touches and where the search found something
    /// inside the mark: there the text itself is seen. The label takes the place of the mark, so nothing moves.
    /// </summary>
    private void CollectLabels()
    {
        if (box.ActualWidth <= 0 || (describeDate is null && pointedLines.Count == 0)) return;
        string text = box.Text;
        if (!box.IsArrangeValid) box.UpdateLayout();
        foreach (int line in pointedLines.Where(line => line <= text.Length))
            if (LineArea(line) is { IsEmpty: false } area) pointed.Add(area);
        if (describeDate is null) return;
        bool focused = box.IsKeyboardFocusWithin && !IsPointing;
        int selectionStart = box.SelectionStart, selectionEnd = selectionStart + box.SelectionLength;
        double dpi = VisualTreeHelper.GetDpi(over).PixelsPerDip, right = Inner.Right - 2;
        foreach (var mark in ExpiryMarks.Parse(text))
        {
            int lineEnd = TextMarkup.LineEnd(text, mark.End);
            if (focused && selectionStart <= lineEnd && selectionEnd >= mark.LineStart) continue;
            if (matches.Any(match => match.Start < mark.End && match.End > mark.Start)) continue;
            Rect first = box.GetRectFromCharacterIndex(mark.Start), last = box.GetRectFromCharacterIndex(mark.End - 1, true);
            if (first.IsEmpty || last.IsEmpty) continue;
            var (words, brief, tone) = describeDate(mark.Date);
            // A mark typed with an ordinary space may be broken into two lines: both parts are covered, the label is on the second.
            var covers = new List<Rect>();
            if (Math.Abs(first.Top - last.Top) > 0.5)
            {
                covers.Add(new(first.X - 1, first.Top, Math.Max(0, right + 1 - first.X), first.Height));
                first = box.GetRectFromCharacterIndex(box.GetCharacterIndexFromLineIndex(box.GetLineIndexFromCharacterIndex(mark.End - 1)));
                if (first.IsEmpty || first.Top != last.Top) continue; // Three parts: a very narrow box, the text stays as it is.
            }
            double left = first.X, width = last.X - first.X;
            bool heading = TextMarkup.IsHeading(text.AsSpan(mark.LineStart, lineEnd - mark.LineStart));
            var label = Words(words);
            if (heading && marks.FirstOrDefault(m => m.TextStart == mark.LineStart + TextMarkup.HeadingPrefix.Length) is { } band)
                left = Math.Max(left, band.TextLeft + Format(band.Text, FontWeights.SemiBold, 10000, dpi).WidthIncludingTrailingWhitespace + 8);
            if (left + label.Width + 12 > right) label = Words(brief);
            left = Math.Max(0, Math.Min(left, right - label.Width - 12));
            // At least as wide as the mark it hides.
            var area = new Rect(left, first.Top, Math.Max(label.Width + 12, Math.Min(width, right - left)), first.Height);
            // The letters of the mark are covered, a little wider than they are. A heading has already covered its own.
            if (heading) covers.Clear(); else covers.Add(new(Math.Min(first.X, left) - 1, first.Top, Math.Min(Math.Max(area.Right, last.X) + 2, right + 1) - Math.Min(first.X, left) + 1, first.Height));
            labels.Add(new(mark, area, LabelBacks[(int)tone], label, covers));

            FormattedText Words(string value) => new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(box.FontFamily, box.FontStyle, FontWeights.Normal, box.FontStretch), 12, LabelInks[(int)tone], dpi);
        }
    }

    private static void DrawHit(DrawingContext dc, Rect area, bool current) =>
        dc.DrawRoundedRectangle(current ? CurrentHitBrush : HitBrush, current ? CurrentHitPen : null, area, 2, 2);

    private (double Left, double Right) Inner => (box.BorderThickness.Left + 1, box.ActualWidth - box.BorderThickness.Right - 1);

    private Rect Band(Mark mark)
    {
        var (left, right) = Inner;
        double x = Math.Max(left + 1, mark.TextLeft - 5);
        return new Rect(x, mark.Line.Top, Math.Max(0, right - 2 - x), mark.Line.Height);
    }

    private void DrawUnder(DrawingContext dc)
    {
        if (box.ActualWidth <= 0) return;
        var border = box.BorderThickness;
        dc.DrawRoundedRectangle(FieldBrush, null, new Rect(border.Left, border.Top,
            Math.Max(0, box.ActualWidth - border.Left - border.Right), Math.Max(0, box.ActualHeight - border.Top - border.Bottom)), 5, 5);
        foreach (var mark in marks.Where(mark => mark.Kind == MarkupKind.Heading))
            dc.DrawRoundedRectangle(BandBrush, null, Band(mark), 5, 5);
        foreach (var area in pointed) dc.DrawRoundedRectangle(PointedBrush, null, area, 3, 3);
        foreach (var hit in hits) DrawHit(dc, hit.Area, hit.Current);
    }

    private void DrawOver(DrawingContext dc)
    {
        var (left, right) = Inner;
        double dpi = VisualTreeHelper.GetDpi(over).PixelsPerDip;
        foreach (var mark in marks.Where(mark => !mark.Active))
        {
            if (mark.Kind == MarkupKind.Heading)
            {
                Rect band = Band(mark);
                dc.DrawRoundedRectangle(BandBrush, null, band, 5, 5);
                var formatted = Format(mark.Text, FontWeights.SemiBold, right - mark.TextLeft - 4, dpi);
                // A wrapped heading must stay inside its own lines: fall back to the box's own weight, then cut.
                if (formatted.Height > band.Height + 0.5) formatted = Format(mark.Text, box.FontWeight, right - mark.TextLeft - 4, dpi);
                dc.PushClip(new RectangleGeometry(band));
                // The heading is redrawn here without its "# ", so its matches are marked on the redrawn text.
                for (int number = 0; number < matches.Count; number++)
                {
                    int start = matches[number].Start - mark.TextStart, length = matches[number].Length;
                    if (start < 0 || start + length > mark.Text.Length) continue;
                    if (formatted.BuildHighlightGeometry(new Point(mark.TextLeft, mark.Line.Top), start, length) is { } shape)
                        DrawHit(dc, shape.Bounds, number == currentHit);
                }
                if (!Themes.IsDefault)
                    foreach (var match in matches.Where(match => match.Start >= mark.TextStart && match.End <= mark.TextStart + mark.Text.Length)) formatted.SetForegroundBrush(Paint.OnHit, match.Start - mark.TextStart, match.Length);
                dc.DrawText(formatted, new Point(mark.TextLeft, mark.Line.Top));
                dc.Pop();
            }
            else
            {
                dc.DrawRectangle(FieldBrush, null, new Rect(left, mark.Line.Top, Math.Max(0, right - left), mark.Line.Height));
                double y = Math.Floor(mark.Line.Top + mark.Line.Height / 2) + 0.5;
                double start = mark.TextLeft, end = right - 4, middle = Math.Round((start + end) / 2);
                if (end - start < 60) continue;
                dc.DrawLine(RulePen, new Point(start, y), new Point(middle - 18, y));
                dc.DrawLine(RulePen, new Point(middle + 18, y), new Point(end, y));
                foreach (double dot in new[] { middle - 10, middle, middle + 10 })
                    dc.DrawEllipse(DotBrush, null, new Point(dot, y), 2, 2);
            }
        }
        // The box draws its text in one colour, which cannot be read on yellow in a dark theme: the found words are drawn again.
        if (!Themes.IsDefault)
            foreach (var hit in hits.Where(hit => !marks.Any(mark => !mark.Active && mark.Kind == MarkupKind.Heading && mark.Line.Top < hit.Area.Bottom - 1 && mark.Line.Bottom > hit.Area.Top + 1)))
            {
                DrawHit(dc, hit.Area, hit.Current);
                var word = Format(hit.Text, box.FontWeight, 100000, dpi);
                word.SetForegroundBrush(Paint.OnHit);
                dc.DrawText(word, hit.Area.TopLeft);
            }
        DrawLabels(dc);
    }

    private void DrawLabels(DrawingContext dc)
    {
        foreach (var label in labels)
        {
            foreach (var cover in label.Covers) dc.DrawRectangle(pointed.Any(area => area.IntersectsWith(cover) && area.Top < cover.Bottom - 1 && area.Bottom > cover.Top + 1) ? PointedBrush : FieldBrush, null, cover);
            dc.DrawRoundedRectangle(label.Back, null, new Rect(label.Area.X, label.Area.Top + 0.5, label.Area.Width, Math.Max(0, label.Area.Height - 1)), 5, 5);
            dc.DrawText(label.Text, new Point(label.Area.X + (label.Area.Width - label.Text.Width) / 2, label.Area.Top + (label.Area.Height - label.Text.Height) / 2));
        }
    }

    private FormattedText Format(string text, FontWeight weight, double width, double dpi) =>
        new(text, CultureInfo.CurrentUICulture, box.FlowDirection,
            new Typeface(box.FontFamily, box.FontStyle, weight, box.FontStretch), box.FontSize, BandText, dpi)
        { MaxTextWidth = Math.Max(1, width) };

}
