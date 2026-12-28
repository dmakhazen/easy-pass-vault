using System.Windows;
using System.Windows.Media;

namespace EasyPassVault.App;

/// <summary>One line of the tree of versions inside one row: from lane to lane, over the whole row or a half of it.</summary>
internal sealed record LaneLine(int From, int To, LanePart Part, bool Hot, bool Dashed);
internal enum LanePart { Below, Through, Above }

/// <summary>Draws the piece of the tree that belongs to one row: the lines and the dot of the version.</summary>
internal sealed class VersionLanes : FrameworkElement
{
    private const double Step = 14, Left = 12, Middle = 15;
    private static readonly Brush HotInk = Paint.AccentMark, CoolInk = Paint.LaneQuiet, DraftInk = Paint.LaneDraft;

    public required IReadOnlyList<LaneLine> Lines { get; init; }
    public required int Lane { get; init; }
    public bool Hot { get; init; }
    public bool Current { get; init; }
    public bool Draft { get; init; }

    public static double WidthOf(int lanes) => Left + (lanes - 1) * Step + 10;

    protected override void OnRender(DrawingContext drawing)
    {
        double X(int lane) => Left + lane * Step;
        double height = ActualHeight;
        foreach (var line in Lines.OrderBy(line => line.Hot))
        {
            var pen = new Pen(line.Hot ? HotInk : CoolInk, 2);
            if (line.Dashed) pen.DashStyle = new DashStyle([2, 1.6], 0);
            Point from = new(X(line.From), line.Part == LanePart.Below ? Middle : -2), to = new(X(line.To), line.Part == LanePart.Above ? Middle : height + 2); // Over the gap between rows.
            if (line.From == line.To) { drawing.DrawLine(pen, from, to); continue; }
            var curve = new StreamGeometry();
            using (var draw = curve.Open())
            {
                draw.BeginFigure(from, false, false);
                draw.BezierTo(new(from.X, to.Y - 3), new(to.X + 6, to.Y), to, true, false);
            }
            drawing.DrawGeometry(null, pen, curve);
        }
        var ink = Draft ? DraftInk : Hot ? HotInk : CoolInk;
        var outline = new Pen(ink, 2);
        if (Draft) outline.DashStyle = new DashStyle([1, 1], 0);
        double radius = Current ? 6 : 4;
        drawing.DrawEllipse(Current ? ink : Paint.LaneInside, outline, new Point(X(Lane), Middle), radius, radius);
    }
}
