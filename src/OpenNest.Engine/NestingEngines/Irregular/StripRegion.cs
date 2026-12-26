#nullable enable
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using OpenNest.Geometry;

namespace OpenNest.Engine.NestingEngines.Irregular;

/// <summary>Exact positions of a part in a strip of a sheet, for the passes that shorten a
/// sheet.</summary>
internal static class StripRegion
{
    /// <summary>Same slack as the frontier packer's inner-fit rectangle.</summary>
    private const double FitSlack = 2e-4;

    /// <summary>How much shorter a strip ends than the layout it is to beat, as a share of the
    /// work area along the strip.</summary>
    internal const double Step = 0.005;

    /// <summary>The work area ended one <see cref="Step"/> short of where
    /// <paramref name="parts"/> reach.</summary>
    public static Box Shorter(Box work, PackAxis axis, IReadOnlyList<Placed> parts)
    {
        if (axis == PackAxis.X)
        {
            var right = parts.Max(p => p.Right) - Step * work.Length;
            return new Box(work.Left, work.Bottom, right - work.Left, work.Width);
        }
        var top = parts.Max(p => p.Top) - Step * work.Width;
        return new Box(work.Left, work.Bottom, work.Length, top - work.Bottom);
    }

    public static bool Fits(Orientation o, Box strip) =>
        o.Width <= strip.Length + 1e-9 && o.Height <= strip.Width + 1e-9;

    /// <summary>
    /// The corners of the orientation's free region in the strip: its inner-fit rectangle less the
    /// no-fit polygons of the clamps and the parts placed, each clamped into the rectangle.
    /// </summary>
    public static IEnumerable<PointD> Vertices(Orientation o, Box strip, IReadOnlyList<Placed> placed,
        ClampObstacles? clamps, NoFitCache nfps)
    {
        var minX = strip.Left - o.MinX;
        var maxX = System.Math.Max(minX, strip.Right - o.MaxX);
        var minY = strip.Bottom - o.MinY;
        var maxY = System.Math.Max(minY, strip.Top - o.MaxY);
        var free = new PathsD
        {
            new PathD
            {
                new(minX - FitSlack, minY - FitSlack),
                new(maxX + FitSlack, minY - FitSlack),
                new(maxX + FitSlack, maxY + FitSlack),
                new(minX - FitSlack, maxY + FitSlack),
            },
        };
        // One difference against every blocker at once: the same region as subtracting them
        // in turn, at a fraction of the cost.
        var blocked = new PathsD();
        void Block(Nfp nfp, double dx, double dy)
        {
            if (nfp.Bounds.right + dx < minX - FitSlack || nfp.Bounds.left + dx > maxX + FitSlack
                || nfp.Bounds.bottom + dy < minY - FitSlack || nfp.Bounds.top + dy > maxY + FitSlack)
                return;
            blocked.AddRange(dx == 0 && dy == 0
                ? nfp.Region
                : Clipper.TranslatePaths(nfp.Region, dx, dy));
        }
        for (var i = 0; i < (clamps?.Count ?? 0); i++)
            Block(clamps!.Get(i, o), 0, 0);
        foreach (var part in placed)
            Block(nfps.Get(part.Orientation, o), part.X, part.Y);
        if (blocked.Count > 0)
            free = Clipper.Difference(free, blocked, FillRule.NonZero, NoFitCache.Precision);

        // A sliver thinner than the precision grid is no real room.
        return free.Where(path => path.Count >= 3).SelectMany(path => path)
            .Select(raw => new PointD(System.Math.Clamp(raw.x, minX, maxX),
                System.Math.Clamp(raw.y, minY, maxY)));
    }
}
