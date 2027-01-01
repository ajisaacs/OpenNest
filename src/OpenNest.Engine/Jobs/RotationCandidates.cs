#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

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
        var result = new List<double>();
        var outlines = new List<List<Vector>>();
        foreach (var angle in candidates)
        {
            var rotated = (Shape)perimeter.Clone();
            rotated.Rotate(angle);
            var points = rotated.ToPolygonWithTolerance(tolerance / 4).Vertices;
            var corner = new Vector(points.Min(p => p.X), points.Min(p => p.Y));
            var outline = points.Select(p => p - corner).ToList();
            if (outlines.Any(previous => Matches(previous, outline, tolerance)))
                continue;
            outlines.Add(outline);
            result.Add(angle);
        }
        return result;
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
