#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs;

/// <summary>Deterministic rotation candidates and optional perimeter symmetry reduction.</summary>
public static class RotationCandidates
{
    /// <summary>
    /// Returns policy radians first, followed, for Automatic only, by the rotation aligning
    /// the minimum bounding rectangle and its three right-angle turns. Uses the same 0.1
    /// chord tolerance and polygon rotating-calipers implementation as Fill's rotation analysis.
    /// Results satisfy <see cref="RotationPolicy.Allows"/>, are normalized to [0, 2π), and
    /// deduplicated with a circular tolerance of 1e-7 radians, preserving first occurrence.
    /// Empty, open, non-finite or degenerate perimeters fall back to policy angles.
    /// The default policy sweep cap is 720 base samples; limit truncates the combined list,
    /// keeping policy angles (the four right angles for Automatic) first. Zero returns empty.
    /// The perimeter is not modified.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The limit is negative.</exception>
    public static IReadOnlyList<double> ForShape(
        RotationPolicy policy, Shape perimeter, int limit = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(perimeter);
        if (limit < 0)
            throw new ArgumentOutOfRangeException(nameof(limit));
        var angles = new List<double>(policy.EnumerateAngles());
        if (policy.Kind == RotationPolicyKind.Automatic && limit > angles.Count)
        {
            try
            {
                if (IsUsable(perimeter))
                {
                    var polygon = perimeter.ToPolygonWithTolerance(0.1);
                    // Polygon.FindBestRotation computes the convex hull and invokes RotatingCalipers.
                    var rectangle = polygon.FindBestRotation();
                    if (double.IsFinite(rectangle.Area) && rectangle.Area > 0)
                        for (var turn = 0; turn < 4; turn++)
                            policy.AddAngle(angles, -rectangle.Angle + turn * (System.Math.PI / 2));
                }
            }
            catch (Exception exception) when (exception is ArgumentException
                or InvalidOperationException or NotSupportedException or ArithmeticException)
            {
                // Shape-derived candidates are optional for unreadable geometry.
            }
        }
        return angles.Take(limit).ToArray();
    }

    /// <summary>
    /// Keeps the first angle for each distinct flattened perimeter, ignoring translation
    /// by moving each outline to its minimum X/Y corner. Angles are radians, normalized to
    /// [0, 2π), deduplicated with a circular tolerance of 1e-7 radians and kept in input order.
    /// Non-finite angles are omitted. No new orientations are introduced; callers requiring
    /// a policy should supply its legal candidates. The perimeter is cloned before rotation.
    /// Outlines are flattened with chord tolerance tolerance/4 and match when walking both
    /// from the same point stays within tolerance all the way round.
    /// This compares only the perimeter, not cutouts or marks.
    /// </summary>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Tolerance is not finite and positive.</exception>
    /// <exception cref="ArgumentException">The perimeter is not usable closed geometry.</exception>
    public static IReadOnlyList<double> DistinctOutlines(
        Shape perimeter, IEnumerable<double> angles, double tolerance = 1e-5)
    {
        ArgumentNullException.ThrowIfNull(perimeter);
        ArgumentNullException.ThrowIfNull(angles);
        if (!double.IsFinite(tolerance) || tolerance <= 0 || tolerance / 4 == 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance));
        if (!IsUsable(perimeter))
            throw new ArgumentException("A usable closed perimeter is required.", nameof(perimeter));

        var candidates = new List<double>();
        foreach (var angle in angles)
            RotationPolicy.Automatic.AddAngle(candidates, angle);
        return FirstTurns(candidates, TurnsOf(perimeter, candidates, tolerance));
    }

    /// <summary>
    /// How <paramref name="perimeter"/> repeats among <paramref name="angles"/>, one turn per
    /// angle. Only turning counts: a part with one line of symmetry looks different at every
    /// angle. No turn repeats another when the perimeter is null or cannot be read.
    /// </summary>
    internal static OutlineTurn[] OutlineTurns(Shape? perimeter, IReadOnlyList<double> angles) =>
        perimeter != null && IsUsable(perimeter)
            ? TurnsOf(perimeter, angles, Tolerance.Epsilon)
            : angles.Select((_, index) => new OutlineTurn(index, Vector.Zero)).ToArray();

    /// <summary>Whether two perimeters are usable and the same curve in the same place.</summary>
    internal static bool SamePlace(Shape first, Shape second, double tolerance) =>
        IsUsable(first) && IsUsable(second) && Matches(
            first.ToPolygonWithTolerance(tolerance / 4).Vertices,
            second.ToPolygonWithTolerance(tolerance / 4).Vertices, tolerance);

    private static List<double> FirstTurns(IReadOnlyList<double> angles, OutlineTurn[] turns) =>
        angles.Where((_, index) => turns[index].First == index).ToList();

    private static OutlineTurn[] TurnsOf(
        Shape perimeter, IReadOnlyList<double> angles, double tolerance)
    {
        PolygonAreaMoments.TryCompute(
            perimeter.ToPolygonWithTolerance(tolerance / 4).Vertices, out var moments);
        // An outline off by the tolerance can move a thin part's centroid far more than that.
        var length = perimeter.Length;
        var centroidTolerance = tolerance * (2 + length * length / perimeter.Area());
        var turned = angles
            .Select(angle => new TurnedOutline(
                perimeter, moments.Centroid, centroidTolerance, angle))
            .ToArray();
        var turns = new OutlineTurn[turned.Length];
        for (var index = 0; index < turned.Length; index++)
        {
            var first = 0;
            while (first < index && (turns[first].First != first
                || !turned[first].Matches(turned[index], tolerance)))
                first++;
            turns[index] = new OutlineTurn(first, turned[index].Corner);
        }
        return turns;
    }

    /// <summary>One angle's outline: the index of the first angle giving the same outline (its
    /// own when none before it does) and its minimum X/Y corner, turned about the origin.</summary>
    internal readonly record struct OutlineTurn(int First, Vector Corner);

    /// <summary>The perimeter at one angle, flattened only once its box and its centroid's place
    /// in the box match another angle's: most parts never repeat, and those cost no more.</summary>
    private sealed class TurnedOutline
    {
        private readonly Shape shape;
        private readonly Box box;
        private readonly Vector centroid;
        private readonly double centroidTolerance;
        private List<Vector>? corners;

        public TurnedOutline(
            Shape perimeter, Vector centroid, double centroidTolerance, double angle)
        {
            this.centroidTolerance = centroidTolerance;
            shape = (Shape)perimeter.Clone();
            shape.Rotate(angle);
            box = shape.BoundingBox;
            this.centroid = centroid.Rotate(angle) - Corner;
        }

        public Vector Corner => new(box.Left, box.Bottom);

        public bool Matches(TurnedOutline other, double tolerance) =>
            System.Math.Abs(box.Length - other.box.Length) <= 2 * tolerance
            && System.Math.Abs(box.Width - other.box.Width) <= 2 * tolerance
            && centroid.DistanceTo(other.centroid) <= centroidTolerance
            && RotationCandidates.Matches(Corners(tolerance), other.Corners(tolerance), tolerance);

        private List<Vector> Corners(double tolerance)
        {
            if (corners != null)
                return corners;
            var points = shape.ToPolygonWithTolerance(tolerance / 4).Vertices;
            var corner = new Vector(points.Min(p => p.X), points.Min(p => p.Y));
            return corners = points.Select(p => p - corner).ToList();
        }
    }

    private static bool IsUsable(Shape perimeter)
    {
        if (perimeter.Entities == null || perimeter.Entities.Count == 0)
            return false;
        foreach (var entity in perimeter.Entities)
        {
            var finite = entity switch
            {
                Line line => IsFinite(line.StartPoint) && IsFinite(line.EndPoint),
                Arc arc => IsFinite(arc.Center) && double.IsFinite(arc.Radius) && arc.Radius > 0
                    && double.IsFinite(arc.StartAngle) && double.IsFinite(arc.EndAngle),
                Circle circle => IsFinite(circle.Center)
                    && double.IsFinite(circle.Radius) && circle.Radius > 0,
                _ => false,
            };
            if (!finite || !double.IsFinite(entity.Length) || entity.Length <= 0)
                return false;
        }
        return perimeter.IsClosed() && double.IsFinite(perimeter.Area()) && perimeter.Area() > 0;
    }

    private static bool IsFinite(Vector point) => double.IsFinite(point.X) && double.IsFinite(point.Y);

    /// <summary>
    /// Whether two closed outlines wound the same way are the same curve: starting where
    /// <paramref name="first"/> starts, walking both the same share of the way round stays within
    /// <paramref name="tolerance"/> at every corner of either. Corners lying on the other's edges
    /// are not enough, as all of a channel's do after a half turn.
    /// </summary>
    internal static bool Matches(List<Vector> first, List<Vector> second, double tolerance)
    {
        if (System.Math.Abs(first.Max(p => p.X) - second.Max(p => p.X)) > tolerance
            || System.Math.Abs(first.Max(p => p.Y) - second.Max(p => p.Y)) > tolerance)
            return false;

        var walked = new ClosedPath(first);
        var other = new ClosedPath(second);
        return other.SharesNear(first[0], tolerance)
            .Any(start => walked.Follows(other, start, tolerance)
                && other.Follows(walked, -start, tolerance));
    }

    /// <summary>A closed outline by the share of its length walked from its first corner.</summary>
    private sealed class ClosedPath
    {
        private readonly List<Vector> corners;

        /// <summary>Share walked at each corner, then 1 back at the first.</summary>
        private readonly double[] shares;

        public ClosedPath(List<Vector> corners)
        {
            this.corners = corners;
            shares = new double[corners.Count + 1];
            for (var index = 0; index < corners.Count; index++)
                shares[index + 1] = shares[index] + corners[index].DistanceTo(Corner(index + 1));
            var length = shares[^1];
            for (var index = 0; index < shares.Length; index++)
                shares[index] /= length;
        }

        /// <summary>Whether every corner is where <paramref name="other"/> is after the same walk
        /// begun at its share <paramref name="start"/>.</summary>
        public bool Follows(ClosedPath other, double start, double tolerance)
        {
            for (var index = 0; index < corners.Count; index++)
                if (corners[index].DistanceTo(other.PointAt(start + shares[index])) > tolerance)
                    return false;
            return true;
        }

        /// <summary>The shares at which the outline passes <paramref name="point"/>.</summary>
        public IEnumerable<double> SharesNear(Vector point, double tolerance)
        {
            for (var index = 0; index < corners.Count; index++)
            {
                var edge = Corner(index + 1) - corners[index];
                var lengthSquared = edge.X * edge.X + edge.Y * edge.Y;
                if (lengthSquared == 0)
                    continue;
                var delta = point - corners[index];
                var fraction = System.Math.Clamp(
                    (delta.X * edge.X + delta.Y * edge.Y) / lengthSquared, 0, 1);
                if (point.DistanceTo(corners[index] + edge * fraction) <= tolerance)
                    yield return shares[index] + fraction * (shares[index + 1] - shares[index]);
            }
        }

        private Vector PointAt(double share)
        {
            share -= System.Math.Floor(share);
            var found = Array.BinarySearch(shares, share);
            var index = System.Math.Min(found >= 0 ? found : ~found - 1, corners.Count - 1);
            var span = shares[index + 1] - shares[index];
            var fraction = span == 0 ? 0 : (share - shares[index]) / span;
            return corners[index] + (Corner(index + 1) - corners[index]) * fraction;
        }

        private Vector Corner(int index) => corners[index % corners.Count];
    }
}
