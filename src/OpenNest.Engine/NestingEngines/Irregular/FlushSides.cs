#nullable enable
using System.Linq;
using Clipper2Lib;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.NestingEngines.Irregular;

/// <summary>
/// Footprints on a sheet without part spacing, where straight sides must touch. Each is cut to its
/// part's exact box grown by <see cref="Margin"/>, and the flattening margin stays on every curve
/// inside it. Clipper rounds to a grid the parts do not stand on, so sides that met exactly would
/// overlap by that rounding; with the margin, neighbors are packed a hair apart instead, and
/// <see cref="Jobs.Placement.SeamCloser"/> then brings them together.
/// </summary>
internal static class FlushSides
{
    private static readonly double GridUnits = System.Math.Pow(10, NoFitCache.Precision);

    /// <summary>
    /// How far past the part's box a footprint reaches on every side, in grid units and before
    /// rounding outward to the grid. Two footprints keep twice this between their parts on each
    /// axis, which covers all a chosen position can be off its exact no-fit polygon:
    /// <list type="bullet">
    /// <item>1/2 for the neighbor's position, which is off the grid when it stands against the
    /// sheet edge, in a pair or in a block; its no-fit polygon is rounded once moved there;</item>
    /// <item>1/2 more for a pair's or block's member, whose free region is moved by its place in
    /// the piece and rounded again;</item>
    /// <item>2 for the slack around the inner-fit rectangle: a position in it, at least one unit
    /// inside its outer edge (itself rounded up to twice), is moved back to the sheet edge.</item>
    /// </list>
    /// The footprints and no-fit polygons add nothing: cut sides are on the grid, and so are their
    /// sums. Slanted and curved sides keep a footprint's own, larger margin.
    /// </summary>
    private const double Margin = 1.5;

    /// <summary>Whether every sheet of the job is a rectangle without part spacing.</summary>
    public static bool Apply(NestJob job) =>
        job.Plates.Count > 0 && job.Plates.All(Apply);

    /// <summary>Whether the sheet is a rectangle without part spacing.</summary>
    public static bool Apply(NestPlateStock stock) =>
        stock.PartSpacing <= 0 && stock.Outline == null;

    /// <summary>The part of <paramref name="footprint"/> inside the box and its margin.</summary>
    public static PathD Cut(PathD footprint, Box box)
    {
        var sides = new RectD(-Outward(-box.Left), -Outward(-box.Bottom), Outward(box.Right),
            Outward(box.Top));
        return Clipper.Intersect(new PathsD { footprint }, new PathsD { sides.AsPath() },
                FillRule.NonZero, NoFitCache.Precision)
            .OrderByDescending(p => System.Math.Abs(Clipper.Area(p))).First();
    }

    private static double Outward(double side) =>
        System.Math.Ceiling(side * GridUnits + Margin) / GridUnits;
}
