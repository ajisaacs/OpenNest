#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenNest.Geometry;

namespace OpenNest.Engine.Jobs;

/// <summary>
/// The copies someone stacking a sheet's parts would have to turn (see docs/part-orientation.md).
/// Copies of a part type lie the same way when their material, cutouts included, matches after the
/// turn, so a plain rectangle turned half a turn is not turned at all. On each sheet the copies
/// outside the type's most common orientation are the turned ones.
/// </summary>
public static class OrientationMix
{
    /// <summary>Rotations closer than this, in radians, are the same orientation without comparing material.</summary>
    private const double AngleTolerance = 1e-7;

    private static readonly ConditionalWeakTable<PartGeometrySnapshot, Classes> Cache = new();

    /// <summary>
    /// The orientation class of <paramref name="geometry"/> turned by <paramref name="rotation"/>
    /// radians: equal for two rotations exactly when the turned material matches. Classes are
    /// numbered in the order first seen, per geometry, for the life of the geometry.
    /// </summary>
    public static int ClassOf(PartGeometrySnapshot geometry, double rotation)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        return Cache.GetValue(geometry, g => new Classes(g)).Of(rotation);
    }

    /// <summary>Copies on one sheet outside their type's most common orientation there.</summary>
    public static int Turned(IEnumerable<(PartGeometrySnapshot Geometry, double Rotation)> parts) =>
        TurnedByType(parts).Sum(t => t.Turned);

    /// <summary>Turned copies of a whole-job result, summed over its sheets.</summary>
    public static int Turned(NestJob job, NestJobResult result)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(result);
        var parts = job.Parts.ToDictionary(p => p.Id, StringComparer.Ordinal);
        return result.Plates.Sum(plate => Turned(plate.Placements
            .Where(p => parts.ContainsKey(p.PartId))
            .Select(p => (parts[p.PartId].Geometry, p.Rotation))));
    }

    private static IEnumerable<(PartGeometrySnapshot Geometry, int Turned)> TurnedByType(
        IEnumerable<(PartGeometrySnapshot Geometry, double Rotation)> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        foreach (var type in parts.GroupBy(p => p.Geometry, ReferenceEqualityComparer.Instance))
        {
            var geometry = (PartGeometrySnapshot)type.Key!;
            var counts = type.GroupBy(p => ClassOf(geometry, p.Rotation)).Select(c => c.Count()).ToList();
            var turned = counts.Sum() - counts.Max();
            if (turned > 0)
                yield return (geometry, turned);
        }
    }

    /// <summary>The orientation classes of one geometry, found as rotations are asked about.</summary>
    private sealed class Classes
    {
        private readonly object gate = new();
        private readonly JobPartGeometry? material;
        private readonly double tolerance;

        /// <summary>Rotations already classed, normalized to [0, 2π).</summary>
        private readonly List<(double Rotation, int Class)> seen = new();

        /// <summary>One material outline per class, moved to its minimum corner: perimeter first, then cutouts.</summary>
        private readonly List<List<List<Vector>>> outlines = new();

        public Classes(PartGeometrySnapshot geometry)
        {
            material = JobPartGeometry.TryRead(geometry);
            var bounds = material?.Bounds;
            // Differences a person stacking parts cannot see: a few thousandths on a small part.
            tolerance = bounds == null ? 0.002
                : System.Math.Max(0.002, 1e-4 * System.Math.Max(bounds.Width, bounds.Length));
        }

        public int Of(double rotation)
        {
            var angle = Normalize(rotation);
            lock (gate)
            {
                foreach (var (known, @class) in seen)
                    if (Angle.Distance(known, angle) <= AngleTolerance)
                        return @class;

                var outline = Outline(angle);
                var found = -1;
                if (outline != null)
                    for (var index = 0; index < outlines.Count && found < 0; index++)
                        if (Same(outlines[index], outline))
                            found = index;
                if (found < 0)
                {
                    found = outlines.Count;
                    // An unreadable geometry still gets a class per rotation; its outline list
                    // stays empty so it never matches another.
                    outlines.Add(outline ?? new List<List<Vector>>());
                }
                seen.Add((angle, found));
                return found;
            }
        }

        private List<List<Vector>>? Outline(double angle)
        {
            if (material == null)
                return null;
            var contours = new List<List<Vector>>();
            foreach (var shape in material.Cutouts.Prepend(material.Perimeter))
            {
                var turned = (Shape)shape.Clone();
                turned.Rotate(angle);
                contours.Add(turned.ToPolygonWithTolerance(tolerance / 4).Vertices.ToList());
            }
            var corner = new Vector(contours[0].Min(p => p.X), contours[0].Min(p => p.Y));
            return contours.Select(c => c.Select(p => p - corner).ToList()).ToList();
        }

        /// <summary>Perimeters match and every cutout matches one of the other's.</summary>
        private bool Same(List<List<Vector>> first, List<List<Vector>> second)
        {
            if (first.Count != second.Count || first.Count == 0)
                return false;
            if (!RotationCandidates.Matches(first[0], second[0], tolerance))
                return false;
            var unmatched = second.Skip(1).ToList();
            foreach (var cutout in first.Skip(1))
            {
                var match = unmatched.FindIndex(other => RotationCandidates.Matches(cutout, other, tolerance));
                if (match < 0)
                    return false;
                unmatched.RemoveAt(match);
            }
            return true;
        }

        private static double Normalize(double rotation)
        {
            var turn = 2 * System.Math.PI;
            var angle = rotation % turn;
            return angle < 0 ? angle + turn : angle;
        }
    }

    private static class Angle
    {
        /// <summary>Circular distance between two angles in [0, 2π).</summary>
        public static double Distance(double a, double b)
        {
            var d = System.Math.Abs(a - b);
            return System.Math.Min(d, 2 * System.Math.PI - d);
        }
    }
}
