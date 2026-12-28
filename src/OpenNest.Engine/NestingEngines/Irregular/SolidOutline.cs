#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.NestingEngines.Irregular;

/// <summary>
/// Parts without their cutouts. Irregular never places a part inside another's cutout (the
/// pipeline fills those before it), so holes change nothing it may do, yet every pair search,
/// Lattice pattern and spacing test it makes reads each of them: a perforated plate took nearly
/// twice as long as its outline alone. Layouts are still checked on the job's own geometry.
/// </summary>
internal static class SolidOutline
{
    private const double SameSize = 1e-9;

    /// <summary>One outline per snapshot, so caches keyed by the snapshot are shared between
    /// solves of the same job geometry as they are for a part without cutouts.</summary>
    private static readonly ConditionalWeakTable<PartGeometrySnapshot, PartGeometrySnapshot>
        outlines = new();

    /// <summary>The part with its closed cutouts removed, or the part itself when it has none or
    /// when removing them would change its outline in any way.</summary>
    public static NestJobPart Of(NestJobPart part)
    {
        var outline = outlines.GetValue(part.Geometry, WithoutCutouts);
        return ReferenceEquals(outline, part.Geometry)
            ? part
            : new NestJobPart(part.Id, outline, part.Quantity, part.Priority, part.Rotation)
            {
                AllowCommonLine = part.AllowCommonLine,
            };
    }

    private static PartGeometrySnapshot WithoutCutouts(PartGeometrySnapshot geometry)
    {
        var whole = JobPartGeometry.TryRead(geometry);
        if (whole == null || whole.Cutouts.Count == 0)
            return geometry;
        var outline = PartGeometrySnapshot.FromProgram(KeepOutline(geometry, whole.Perimeter));
        return JobPartGeometry.TryRead(outline) is { Cutouts.Count: 0 } solid
            && SamePerimeter(solid, whole)
            ? outline
            : geometry;
    }

    /// <summary>The program less every run of cuts between rapids that closes on itself away from
    /// the perimeter. A run with any other layer (a lead, a tab, a mark) is kept.</summary>
    private static Program KeepOutline(PartGeometrySnapshot geometry, Shape perimeter)
    {
        var kept = new Program(Mode.Absolute);
        var position = new Vector();
        var start = position;
        var run = new List<Motion>();
        foreach (var motion in geometry.Motions)
        {
            var offset = geometry.Mode == Mode.Incremental ? position : new Vector();
            position = new Vector(motion.X, motion.Y) + offset;
            if (motion.Type == CodeType.RapidMove)
            {
                Flush();
                start = position;
                continue;
            }
            run.Add(motion.Type == CodeType.ArcMove
                ? new ArcMove(position, new Vector(motion.CenterX, motion.CenterY) + offset,
                    motion.Rotation)
                {
                    Layer = motion.Layer,
                    Suppressed = motion.Suppressed,
                }
                : new LinearMove(position)
                {
                    Layer = motion.Layer,
                    Suppressed = motion.Suppressed,
                });
        }
        Flush();
        return kept;

        void Flush()
        {
            if (run.Count > 0 && !IsCutout(start, run, perimeter))
            {
                kept.Codes.Add(new RapidMove(start));
                kept.Codes.AddRange(run);
            }
            run.Clear();
        }
    }

    private static bool IsCutout(Vector start, List<Motion> run, Shape perimeter) =>
        run.All(m => !m.Suppressed && LayerOf(m) == LayerType.Cut)
        && run[^1].EndPoint.DistanceTo(start) <= Tolerance.ChainTolerance
        && perimeter.ClosestPointTo(start).DistanceTo(start) > Tolerance.ChainTolerance;

    private static LayerType LayerOf(Motion motion) => motion switch
    {
        ArcMove arc => arc.Layer,
        LinearMove line => line.Layer,
        _ => LayerType.Display,
    };

    private static bool SamePerimeter(JobPartGeometry a, JobPartGeometry b) =>
        Same(a.Bounds.Left, b.Bounds.Left) && Same(a.Bounds.Bottom, b.Bounds.Bottom)
        && Same(a.Bounds.Right, b.Bounds.Right) && Same(a.Bounds.Top, b.Bounds.Top)
        && a.Perimeter.Entities.Count == b.Perimeter.Entities.Count
        && System.Math.Abs(a.Perimeter.Area() - b.Perimeter.Area())
            <= SameSize * System.Math.Abs(b.Perimeter.Area());

    private static bool Same(double a, double b) => System.Math.Abs(a - b) <= SameSize;
}
