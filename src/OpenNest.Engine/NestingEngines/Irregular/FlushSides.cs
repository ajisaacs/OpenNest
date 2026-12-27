#nullable enable
using System.Linq;
using Clipper2Lib;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.NestingEngines.Irregular;

/// <summary>
/// Footprints on a sheet without part spacing, where straight sides must touch. No material lies
/// past a part's exact box, so footprints cut to it keep parts apart as well as whole ones do, and
/// the flattening margin stays on every curve inside it. The box is rounded outward to Clipper's
/// grid, which leaves neighbors up to two grid units apart but never overlapping: closing those
/// gaps (<see cref="Jobs.Placement.SeamCloser"/>) only draws a row together.
/// </summary>
internal static class FlushSides
{
    private static readonly double GridUnits = System.Math.Pow(10, NoFitCache.Precision);

    /// <summary>How far past a grid line, in grid units, a side still counts as on it.</summary>
    private const double OnGrid = 1e-4;

    /// <summary>Whether every sheet of the job is a rectangle without part spacing.</summary>
    public static bool Apply(NestJob job) =>
        job.Plates.Count > 0 && job.Plates.All(s => s.PartSpacing <= 0 && s.Outline == null);

    /// <summary>The part of <paramref name="footprint"/> inside the box.</summary>
    public static PathD Cut(PathD footprint, Box box)
    {
        var sides = new RectD(-Outward(-box.Left), -Outward(-box.Bottom), Outward(box.Right),
            Outward(box.Top));
        return Clipper.Intersect(new PathsD { footprint }, new PathsD { sides.AsPath() },
                FillRule.NonZero, NoFitCache.Precision)
            .OrderByDescending(p => System.Math.Abs(Clipper.Area(p))).First();
    }

    private static double Outward(double side) =>
        System.Math.Ceiling(side * GridUnits - OnGrid) / GridUnits;
}
