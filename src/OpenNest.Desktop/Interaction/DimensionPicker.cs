using System;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Interaction;

/// <summary>
/// Picks what to dimension by clicking <see cref="Targets"/>, for the plate view's
/// <see cref="DimensionTool"/> and the CAD Converter. Click a line, then empty space for its
/// length, a second line for the distance between them, or a snap point (an end, middle or
/// center) for its perpendicular distance from the line extended; anywhere on a circle or arc
/// measures to its tangent point or center, whichever is nearest the pointer. Click a circle for
/// its diameter or an arc for its radius, or then a line for the distance between them, from the
/// curve's center or the tangent point it was clicked at. Once measured, the dimension follows the
/// pointer and a click places it. The owner keeps the placed dimensions.
/// </summary>
public sealed class DimensionPicker
{
    /// <summary>How near the pointer a snap point is picked, in pixels.</summary>
    public const double SnapPixels = 8;

    /// <summary>How near the pointer a line, arc or circle is picked, in pixels.</summary>
    public const double HitPixels = 6;

    /// <summary>
    /// How far a radius or diameter label stays from its curve and center, in pixels.
    /// </summary>
    public const double RadialMinimumPixels = 12;

    public const string IdleHint = "click a line, circle or arc";
    public const string SecondHint =
        "click a point or a second line, or empty space for its length";
    public const string PlaceHint = "click to place the dimension";
    public const string CurveHint =
        "click to place the dimension, or click a line for its distance";

    // How large a curve's radius must be, in pixels, for a click on it to tell its tangent
    // points from the rest of it; on a smaller one every click means the center.
    private const double TangentRadiusPixels = 3 * SnapPixels;

    private readonly Func<double, double> pixelsToWorld;
    private DimensionTargets targets = DimensionTargets.None;
    private DimensionPick measured;
    private Vector tracked;
    private Vector curvePoint;
    private double? tangentTolerance;
    private string refusal;

    /// <param name="pixelsToWorld">Maps a length in pixels to a world length.</param>
    public DimensionPicker(Func<double, double> pixelsToWorld)
    {
        this.pixelsToWorld = pixelsToWorld;
    }

    /// <summary>The geometry to pick from; setting it drops the pick in progress.</summary>
    public DimensionTargets Targets
    {
        get => targets;
        set
        {
            targets = value;
            Reset();
        }
    }

    /// <summary>Whether a pick is in progress: something was clicked and nothing placed yet.</summary>
    public bool IsPicking => First != null || measured != null;

    /// <summary>The line picked first, while the second pick is awaited.</summary>
    public Line First { get; private set; }

    /// <summary>The line, arc or circle the next click picks, or null.</summary>
    public Entity HoverEntity { get; private set; }

    /// <summary>The snap point the next click picks, or null.</summary>
    public DimensionSnap? HoverSnap { get; private set; }

    /// <summary>The dimension a click would place at the pointer, or null.</summary>
    public DimensionLayout Preview { get; private set; }

    /// <summary>What the next click does, or why the last one was refused.</summary>
    public string Hint => refusal ?? StepHint();

    /// <summary>
    /// How far a radius or diameter label stays from its curve and center, in world units.
    /// </summary>
    public double RadialMinimum => pixelsToWorld(RadialMinimumPixels);

    /// <summary>Drops the pick in progress and everything shown for the pointer.</summary>
    public void Reset()
    {
        First = null;
        measured = null;
        refusal = null;
        HoverEntity = null;
        HoverSnap = null;
        Preview = null;
    }

    /// <summary>Shows what a click at <paramref name="world"/> would pick or place.</summary>
    public void Track(Vector world)
    {
        tracked = world;
        var entity = (Entity)null;
        var snap = (DimensionSnap?)null;
        if (First != null)
            (entity, snap) = SecondPickAt(world);
        else if (measured?.Curve != null)
            (entity, snap) = LineFromCurveAt(world);
        else if (measured == null)
            entity = targets.EntityAt(world, pixelsToWorld(HitPixels));
        if (!ReferenceEquals(entity, HoverEntity) || !Equals(snap, HoverSnap))
            refusal = null;
        HoverEntity = entity;
        HoverSnap = snap;
        Preview = PreviewAt(world);
    }

    /// <summary>Passes over the geometry under the pointer: something the owner drew covers it.</summary>
    public void ClearHover() => HoverEntity = null;

    /// <summary>Takes a click where the pointer was last tracked.</summary>
    /// <returns>What the click placed there, or null.</returns>
    public DimensionPick Press()
    {
        if (LineCandidate() is { } distance)
        {
            measured = distance;
            return null;
        }
        if (measured != null)
        {
            var placed = Preview is { IsValid: true } ? measured : null;
            Reset();
            return placed;
        }
        if (First != null)
            return PickSecond();
        PickFirst();
        return null;
    }

    private void PickFirst()
    {
        if (HoverEntity is Line line)
            First = line;
        else if (HoverEntity != null && DimensionBuilder.IsRadialTarget(HoverEntity))
        {
            measured = DimensionPick.OfCurve(HoverEntity);
            curvePoint = tracked;
            tangentTolerance = Radius(HoverEntity) >= pixelsToWorld(TangentRadiusPixels)
                ? pixelsToWorld(SnapPixels)
                : null;
        }
    }

    /// <summary>
    /// The line under the pointer and the point of the picked curve it would be measured from:
    /// the tangent point the curve was clicked at, else its center. Null for both when there is
    /// no line, or it has no distance from that point.
    /// </summary>
    private (Entity Entity, DimensionSnap? Snap) LineFromCurveAt(Vector world)
    {
        if (targets.EntityAt(world, pixelsToWorld(HitPixels)) is not Line line)
            return (null, null);
        var snap = targets.CurvePointFrom(line, measured.Curve, curvePoint, tangentTolerance);
        return snap == null ? (null, null) : (line, snap);
    }

    private static double Radius(Entity curve) =>
        curve is Circle circle ? circle.Radius : ((Arc)curve).Radius;

    /// <summary>The distance between the picked curve and the line under the pointer, or null.</summary>
    private DimensionPick LineCandidate() =>
        measured?.Curve != null && HoverEntity is Line line && HoverSnap is { } snap
            ? DimensionPick.ToPoint(line, snap)
            : null;

    private DimensionPick PickSecond()
    {
        var candidate = Candidate();
        if (candidate == null)
        {
            // Empty space: the first line's length, placed where clicked.
            var length = DimensionPick.OfLength(First);
            Reset();
            return length;
        }
        if (!candidate.Distance.IsValid)
            refusal = candidate.Distance.Error;
        else
        {
            measured = candidate;
            First = null;
        }
        return null;
    }

    /// <summary>
    /// The measurement between the first line and what the pointer is on, or null.
    /// </summary>
    private DimensionPick Candidate()
    {
        if (HoverSnap is { } snap)
            return DimensionPick.ToPoint(First, snap);
        if (HoverEntity is Line line)
            return DimensionPick.Between(First, line);
        return null;
    }

    /// <summary>
    /// What the first line would be measured to at <paramref name="world"/>: a point near the
    /// pointer, else the line under it, else the nearest tangent point or center of the circle
    /// or arc under it. Points on the first line (extended) measure nothing and are passed over.
    /// </summary>
    private (Entity Entity, DimensionSnap? Snap) SecondPickAt(Vector world)
    {
        if (targets.SnapFrom(First, world, pixelsToWorld(SnapPixels)) is { } near)
            return (null, near);
        var entity = targets.EntityAt(world, pixelsToWorld(HitPixels));
        if (entity is Line)
            return (ReferenceEquals(entity, First) ? null : entity, null);
        return (null, entity == null ? null : targets.CurveSnapFrom(First, entity, world));
    }

    private DimensionLayout PreviewAt(Vector world)
    {
        if (measured != null)
            return (LineCandidate() ?? measured).LayoutAt(world, RadialMinimum);
        if (First == null)
            return null;
        var candidate = Candidate() ?? DimensionPick.OfLength(First);
        return candidate.Distance.IsValid ? candidate.LayoutAt(world, RadialMinimum) : null;
    }

    private string StepHint()
    {
        if (measured != null)
        {
            if (LineCandidate() != null)
                return $"click the line for its distance from the {SnapName(HoverSnap.Value.Kind)}";
            return measured.Curve != null ? CurveHint : PlaceHint;
        }
        if (First != null)
        {
            if (HoverSnap is { } snap)
                return $"click the {SnapName(snap.Kind)} for its distance from the line";
            return HoverEntity != null
                ? "click the line for the distance between the lines"
                : SecondHint;
        }
        return HoverEntity switch
        {
            Line => "click the line",
            Circle => "click the circle",
            Arc arc => arc.IsFullCircle() ? "click the circle" : "click the arc",
            _ => IdleHint,
        };
    }

    private static string SnapName(DimensionSnapKind kind) => kind switch
    {
        DimensionSnapKind.Endpoint => "endpoint",
        DimensionSnapKind.Midpoint => "midpoint",
        DimensionSnapKind.Tangent => "tangent point",
        _ => "center",
    };
}
