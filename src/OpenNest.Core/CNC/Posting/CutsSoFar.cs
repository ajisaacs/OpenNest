using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.CNC.Posting;

/// <summary>
/// The cuts made so far on one sheet, to tell whether a straight travel passes over any of them.
/// It errs toward yes: a part's open cuts, which may be one outline cut in pieces around its tabs,
/// count as the whole box around them. Lead-ins and lead-outs are left out, since they only slit
/// scrap. It knows the path of the beam only, not the width of the head.
/// </summary>
public sealed class CutsSoFar
{
    // How far an arc's length may be from its move's before it is not the same arc.
    private const double ArcLengthTolerance = 1e-3;

    // How near a cut must come back to its start to be closed: rounded programs miss it slightly.
    private const double ClosingTolerance = 1e-3;

    private readonly List<Outline> closed = new();

    // The box around each part's open cuts.
    private readonly Dictionary<Part, Outline> open = new();

    private sealed record Outline(IReadOnlyList<PostVerificationGeometry.Curve> Curves)
    {
        internal PostVerificationGeometry.Extent Extent { get; } = Curves.Aggregate(
            PostVerificationGeometry.Extent.None, (extent, curve) => extent.Union(curve.Extent));
    }

    /// <summary>Adds a cut of <paramref name="part"/>, pierced at <paramref name="pierce"/>.</summary>
    public void Add(Part part, Vector pierce, IEnumerable<Motion> moves)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(moves);

        var curves = new List<PostVerificationGeometry.Curve>();
        var position = pierce;
        foreach (var move in moves)
        {
            if (PostContours.LayerOf(move) is not (LayerType.Leadin or LayerType.Leadout))
                curves.Add(CurveOf(position, move));
            position = move.EndPoint;
        }
        if (curves.Count == 0)
            return;

        if (IsClosed(curves))
        {
            curves.Add(Line(curves[^1].End, curves[0].Start));
            closed.Add(new Outline(curves));
            return;
        }

        var extent = new Outline(curves).Extent;
        open[part] = BoxAround(open.TryGetValue(part, out var others) ? extent.Union(others.Extent) : extent);
    }

    /// <summary>
    /// Whether the cut ends where it starts and is there at no other joint. Every other cut is
    /// treated as open, which only blocks more: one cut twice round would read as empty inside, and
    /// one that merely passes near its start may be a piece between two tabs.
    /// </summary>
    private static bool IsClosed(List<PostVerificationGeometry.Curve> curves)
    {
        var start = curves[0].Start;
        return curves.FindIndex(curve => curve.End.DistanceTo(start) <= ClosingTolerance) == curves.Count - 1;
    }

    /// <summary>
    /// Whether the straight travel touches a cut or runs inside one. Leaving outward from the end of
    /// a cut does not count as touching it.
    /// </summary>
    public bool PassesOver(Vector from, Vector to)
    {
        var travel = Line(from, to).Extent;
        return closed.Concat(open.Values).Any(outline => !outline.Extent.IsClearOf(travel)
            && PostVerificationGeometry.Crosses(from, to, outline.Curves, CancellationToken.None));
    }

    /// <summary>
    /// The move as a curve. An arc whose ends are not on one circle, or round to the wrong sweep, is
    /// also added whole, as a box around its circle, and its chord stands in for it.
    /// </summary>
    private PostVerificationGeometry.Curve CurveOf(Vector start, Motion move)
    {
        if (move is not ArcMove arc)
            return Line(start, move.EndPoint);
        if (ExactArc(start, arc) is { } curve)
            return curve;

        // A box of its own: two halves of one circle have the same box, and would cancel out in one outline.
        var center = arc.CenterPoint;
        var radius = System.Math.Max(start.DistanceTo(center), arc.EndPoint.DistanceTo(center));
        closed.Add(BoxAround(new PostVerificationGeometry.Extent(
            center.X - radius, center.Y - radius, center.X + radius, center.Y + radius)));
        return Line(start, arc.EndPoint);
    }

    private static PostVerificationGeometry.Curve ExactArc(Vector start, ArcMove arc)
    {
        try
        {
            var curve = PostVerificationGeometry.Curve.Create(start, arc.EndPoint, arc.CenterPoint,
                arc.Rotation == RotationType.CW);
            var length = start.DistanceTo(arc.CenterPoint) * arc.SweepFrom(start);
            return System.Math.Abs(curve.Length - length) <= ArcLengthTolerance ? curve : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Outline BoxAround(PostVerificationGeometry.Extent extent)
    {
        var corners = new[]
        {
            new Vector(extent.MinX, extent.MinY), new Vector(extent.MaxX, extent.MinY),
            new Vector(extent.MaxX, extent.MaxY), new Vector(extent.MinX, extent.MaxY),
        };
        return new Outline(corners.Select((corner, i) => Line(corner, corners[(i + 1) % corners.Length])).ToList());
    }

    private static PostVerificationGeometry.Curve Line(Vector start, Vector end) =>
        PostVerificationGeometry.Curve.Create(start, end, null, false);
}
