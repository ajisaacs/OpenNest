using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Diagnostics;

/// <summary>
/// Placed cut-off segments that cut into a part's material. Cut-offs are trimmed around the parts
/// when they are regenerated, so a crossing means parts were added or moved since. The placed
/// segment is checked, because it is what posts. Material is each part's clean nesting material
/// without the room its etch marks claim (a cut-off may cross a label etched apart from its part),
/// with its cutouts taken out, and a cut counts only where it runs deeper than
/// <see cref="SpacingOutline.SpacingSlack"/>: a line along an edge, or one ending on it, is clear.
/// </summary>
internal static class CutOffCrossingReview
{
    private const double Depth = SpacingOutline.SpacingSlack;

    // Decimal places Clipper keeps, finer than the depth.
    private const int Precision = 6;

    /// <param name="unreadable">Part numbers the overlap check already reported as incomplete.</param>
    internal static void Add(Plate plate, int plateNumber, IReadOnlyList<Part> parts, IReadOnlyList<int> partNumbers,
        IReadOnlySet<int> unreadable, List<PostVerificationFinding> findings, CancellationToken cancellationToken)
    {
        var profiles = new Dictionary<(Program, long), ShapeProfile>();
        var regions = new Dictionary<ShapeProfile, PathsD>();
        for (var index = 0; index < plate.Parts.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cutOff = plate.Parts[index];
            if (cutOff?.BaseDrawing?.IsCutOff != true || !TryReadCuts(cutOff, out var cuts, cancellationToken))
                continue;
            for (var i = 0; i < parts.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var part = parts[i];
                if (unreadable.Contains(partNumbers[i]) || !cuts.Any(cut => Reaches(cut, part.BoundingBox)))
                    continue;
                try
                {
                    if (Crossing(cuts, MaterialOf(part, profiles, regions), part.Location) is { } crossing)
                        findings.Add(new(PostVerificationKind.CutOffCrossing, plateNumber, index + 1, partNumbers[i],
                            $"This cut-off cuts into '{part.BaseDrawing.Name}'. Parts were added or moved since it was "
                            + "trimmed; regenerate the cut-off, or move it or the part, before posting.")
                        { Location = crossing });
                }
                catch (Exception exception) when (IsInvalid(exception))
                {
                    findings.Add(new(PostVerificationKind.Incomplete, plateNumber, index + 1, partNumbers[i],
                        "Cut-off crossing check: " + exception.Message));
                }
            }
        }
    }

    // A program that cannot be read is already reported by the rapid check.
    private static bool TryReadCuts(Part cutOff, out List<Line> cuts, CancellationToken cancellationToken)
    {
        cuts = new List<Line>();
        try
        {
            foreach (var move in ExecutionMotionReader.Read(cutOff.Program, cutOff.Location, null, cancellationToken).Motions)
                if (!move.Rapid && move.Start is { } start)
                    cuts.Add(new Line(start, move.End));
            return cuts.Count > 0;
        }
        catch (Exception exception) when (IsInvalid(exception))
        {
            return false;
        }
    }

    /// <summary>The part's material around its own origin, less the depth a cut may graze; null for a part with none.</summary>
    private static PathsD MaterialOf(Part part, Dictionary<(Program, long), ShapeProfile> profiles,
        Dictionary<ShapeProfile, PathsD> regions)
    {
        if (PartSpacingReview.Profile(part, profiles, marksClaimRoom: false) is not { } profile)
            return null;
        if (!regions.TryGetValue(profile, out var region))
        {
            var material = ClipperBridge.ToRegion(profile, NativeContours.ChordTolerance, circumscribe: true);
            region = Clipper.InflatePaths(material, -Depth, JoinType.Miter, EndType.Polygon, precision: Precision);
            regions[profile] = region;
        }
        return region;
    }

    /// <summary>The middle of the longest stretch of <paramref name="cuts"/> inside <paramref name="material"/>, or null.</summary>
    private static Vector? Crossing(List<Line> cuts, PathsD material, Vector location)
    {
        if (material == null || material.Count == 0)
            return null;
        var clipper = new ClipperD(Precision);
        clipper.AddOpenSubject(new PathsD(cuts.Select(cut => new PathD
        {
            ToPoint(cut.StartPoint - location), ToPoint(cut.EndPoint - location),
        })));
        clipper.AddClip(material);
        var inside = new PathsD();
        if (!clipper.Execute(ClipType.Intersection, FillRule.NonZero, new PathsD(), inside))
            throw new InvalidOperationException("the cut-off could not be compared with the part's material.");
        var longest = inside.Where(path => path.Count > 1)
            .Select(path => (Start: ToVector(path[0]), End: ToVector(path[^1])))
            .OrderByDescending(stretch => stretch.Start.DistanceTo(stretch.End))
            .FirstOrDefault();
        return longest.Start.DistanceTo(longest.End) > Depth
            ? (longest.Start + longest.End) * 0.5 + location
            : null;
    }

    private static PointD ToPoint(Vector point) => new(point.X, point.Y);

    private static Vector ToVector(PointD point) => new(point.x, point.y);

    private static bool Reaches(Line cut, Box bounds) =>
        System.Math.Min(cut.StartPoint.X, cut.EndPoint.X) <= bounds.Right
        && System.Math.Max(cut.StartPoint.X, cut.EndPoint.X) >= bounds.Left
        && System.Math.Min(cut.StartPoint.Y, cut.EndPoint.Y) <= bounds.Top
        && System.Math.Max(cut.StartPoint.Y, cut.EndPoint.Y) >= bounds.Bottom;

    private static bool IsInvalid(Exception exception) => exception is
        ArgumentException or InvalidOperationException or NotSupportedException or ArithmeticException;
}
