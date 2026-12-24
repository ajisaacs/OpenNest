using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest;

/// <summary>One contour of a drawing whose end misses its start, so Plan Cutting refuses it.</summary>
/// <param name="Start">Where the contour starts, in the drawing's own coordinates.</param>
/// <param name="End">Where it ends.</param>
/// <param name="Refusal">Why the gap is not closed automatically, or null when it can be.</param>
public sealed record OutlineGap(Vector Start, Vector End, string Refusal)
{
    /// <summary>How far the contour's end would move onto its start.</summary>
    public double Size => Start.DistanceTo(End);

    public bool CanFix => Refusal == null;
}

/// <summary>What closing a drawing's gaps changes, or changed.</summary>
/// <param name="Gaps">Every gap found, closed or not.</param>
/// <param name="UpdatedParts">Placed parts that take the closed outline.</param>
/// <param name="KeptParts">Placed parts with lead-ins, left as they are.</param>
public sealed record OutlineGapReport(Drawing Drawing, IReadOnlyList<OutlineGap> Gaps, int UpdatedParts, int KeptParts);

/// <summary>
/// Finds drawings whose outlines do not close and closes the small gaps when asked to. A gap within
/// source rounding (<see cref="IncrementalClosureDrift"/>) or the planner's closure tolerance is no
/// gap here, since Plan Cutting closes it on its own copy. See docs/outline-gaps.md.
/// </summary>
public static class OutlineGaps
{
    private const double InchLimit = 0.001;
    private const double MillimeterLimit = 0.025;

    /// <summary>The last cut must be this many times longer than the gap, or moving its end bends it.</summary>
    private const double MinimumCutRatio = 10;

    /// <summary>The widest gap that is closed automatically, in <paramref name="units"/>.</summary>
    public static double Limit(Units units) => units == Units.Millimeters ? MillimeterLimit : InchLimit;

    /// <summary>The gaps in <paramref name="drawing"/>'s outlines, in program order. Changes nothing.</summary>
    public static IReadOnlyList<OutlineGap> Find(Drawing drawing, Units units)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        return FindOpenRuns(drawing).Select(run => Describe(run, drawing, units)).ToList();
    }

    /// <summary>What <see cref="Fix"/> would do to <paramref name="drawing"/> and its parts.</summary>
    public static OutlineGapReport Preview(Drawing drawing, IEnumerable<Plate> plates, Units units)
    {
        ArgumentNullException.ThrowIfNull(plates);
        var gaps = Find(drawing, units);
        var parts = PartsOf(drawing, plates).ToList();
        var kept = parts.Count(KeepsProgram);
        return new OutlineGapReport(drawing, gaps, parts.Count - kept, kept);
    }

    /// <summary>
    /// Closes every gap of <paramref name="drawing"/> that can be fixed by moving the end of the
    /// contour's last cut onto its start, and gives the parts placed from it the closed outline where
    /// they are. Parts with lead-ins keep their programs. Returns what was found and changed.
    /// </summary>
    public static OutlineGapReport Fix(Drawing drawing, IEnumerable<Plate> plates, Units units)
    {
        ArgumentNullException.ThrowIfNull(plates);
        var allPlates = plates.ToList();
        var report = Preview(drawing, allPlates, units);
        if (!report.Gaps.Any(gap => gap.CanFix))
            return report with { UpdatedParts = 0 };

        // A new instance, never an edit in place: caches are keyed on the program.
        var program = (Program)drawing.Program.Clone();
        foreach (var run in FindOpenRuns(drawing).Where(run => Describe(run, drawing, units).CanFix))
            Close(program, run);
        drawing.Program = program;

        foreach (var plate in allPlates)
        {
            var parts = PartsOf(drawing, [plate]).Where(part => !KeepsProgram(part)).ToList();
            foreach (var part in parts)
                part.Update();
            if (parts.Count > 0)
                ImportedLeadIns.AfterRebuild(plate, outlineChanged: false);
        }

        return report;
    }

    private static IEnumerable<Part> PartsOf(Drawing drawing, IEnumerable<Plate> plates) =>
        plates.SelectMany(plate => plate.Parts).Where(part => ReferenceEquals(part.BaseDrawing, drawing));

    // Its lead-ins were placed on the outline as it was; the user reviews or replans them.
    private static bool KeepsProgram(Part part) => part.HasManualLeadIns || part.LeadInsLocked;

    /// <summary>An unclosed chain of cuts: the indexes of its codes and its ends.</summary>
    /// <param name="LastStart">Where the last cut starts.</param>
    /// <param name="NextIndex">The index of the first motion or call after the run, or the code count.</param>
    private sealed record OpenRun(int First, int Last, int NextIndex, Vector Start, Vector LastStart, Vector End,
        bool Incremental, IReadOnlyList<ICode> Codes)
    {
        public Motion LastCut => (Motion)Codes[Last];

        public ICode Next => NextIndex < Codes.Count ? Codes[NextIndex] : null;

        /// <summary>A stored arc center, relative to where the last cut starts.</summary>
        public Vector ToLastStart(Vector center) => Incremental ? center : center - LastStart;
    }

    private static List<OpenRun> FindOpenRuns(Drawing drawing)
    {
        if (drawing.IsCutOff || drawing.Program == null)
            return [];
        var open = ReadOpenRuns(drawing.Program);
        if (open.Count == 0)
            return open;

        // What planning closes or trims by itself is no gap. Neither step moves a contour's start.
        var planned = (Program)drawing.Program.Clone();
        IncrementalClosureDrift.Close(planned);
        SeamOvercut.Trim(planned);
        var stillOpen = ReadOpenRuns(planned);
        return open.Where(run => stillOpen.Any(other => other.Start.DistanceTo(run.Start) <= Tolerance.Epsilon)).ToList();
    }

    /// <summary>Reads material chains as <see cref="LeadMaterialSnapshot"/> does: a chain ends when it
    /// closes, or at any move that bounds no material.</summary>
    private static List<OpenRun> ReadOpenRuns(Program program)
    {
        var runs = new List<OpenRun>();
        var incremental = program.Mode == Mode.Incremental;
        var position = Vector.Zero;
        var lastStart = Vector.Zero;
        var start = Vector.Zero;
        var first = -1;
        var last = -1;
        for (var index = 0; index < program.Codes.Count; index++)
        {
            var code = program.Codes[index];
            if (code is SubProgramCall)
            {
                Finish(index);
                // Where an absolute program continues after a call is not known here.
                if (!incremental)
                    return runs;
                continue;
            }
            if (code is not Motion motion)
                continue;
            if (!BoundsMaterial(motion))
            {
                Finish(index);
                position = End(motion);
                continue;
            }

            if (first < 0)
            {
                first = index;
                start = position;
            }
            last = index;
            lastStart = position;
            position = End(motion);
            if (NominalContourClosure.IsClosed(start, position))
                first = -1;
        }
        Finish(program.Codes.Count);
        return runs;

        Vector End(Motion motion) => incremental ? position + motion.EndPoint : motion.EndPoint;

        void Finish(int next)
        {
            if (first >= 0)
                runs.Add(new OpenRun(first, last, next, start, lastStart, position, incremental, program.Codes));
            first = -1;
        }
    }

    private static bool BoundsMaterial(Motion motion)
    {
        LayerType? layer = motion switch
        {
            LinearMove line => line.Layer,
            ArcMove arc => arc.Layer,
            _ => null,
        };
        return !motion.Suppressed
            && layer is LayerType.Cut or LayerType.Display or LayerType.Tab or LayerType.DisplayPerimeter;
    }

    private static OutlineGap Describe(OpenRun run, Drawing drawing, Units units) =>
        new(run.Start, run.End, Refusal(run, drawing, units));

    private static string Refusal(OpenRun run, Drawing drawing, Units units)
    {
        // The sum of moves can land a hair over the limit.
        if (!(run.Start.DistanceTo(run.End) <= Limit(units) + NominalContourClosure.Tolerance))
            return "The gap is too wide to close safely. Check the drawing in CAD for a missing line.";
        if (drawing.CutPins is { Count: > 0 })
            return "The drawing has pinned lead-ins. Fix the outline in CAD.";
        if (HasVariables(run.LastCut) || run.Next is not null and not RapidMove
            || run.Next is RapidMove rapid && HasVariables(rapid))
            return "The program around the gap can't be edited safely. Fix the outline in CAD.";
        return MovesCleanly(run) ? null : "The cut beside the gap is too short to adjust. Fix the outline in CAD.";
    }

    private static bool HasVariables(Motion motion) => motion.VariableRefs is { Count: > 0 };

    private static bool MovesCleanly(OpenRun run)
    {
        var gap = run.Start.DistanceTo(run.End);
        if (run.LastCut is not ArcMove arc)
            return run.LastStart.DistanceTo(run.Start) >= MinimumCutRatio * gap;

        var center = run.ToLastStart(arc.CenterPoint);
        if (run.First == run.Last)
            return IsNearlyFullCircle(center, run.End - run.Start, arc.Rotation, gap);
        if (run.LastStart.DistanceTo(run.Start) < MinimumCutRatio * gap)
            return false;

        // The center of a nearly full circle swings far when its end moves a little; refuse one that does.
        var moved = IncrementalClosureDrift.RecenterArc(center, run.Start - run.LastStart);
        return center.DistanceTo(moved) <= MinimumCutRatio * gap;
    }

    // One arc ending beside its own start is either a whole circle that falls short or a speck.
    private static bool IsNearlyFullCircle(Vector center, Vector end, RotationType rotation, double gap)
    {
        var fromCenter = end - center;
        var turn = center.Y * fromCenter.X - center.X * fromCenter.Y;
        var fallsShort = rotation == RotationType.CCW ? turn < 0 : turn > 0;
        return fallsShort && center.DistanceTo(Vector.Zero) >= MinimumCutRatio * gap;
    }

    /// <summary>Ends the run's last cut on the run's start; nothing after it moves.</summary>
    private static void Close(Program program, OpenRun run)
    {
        var last = (Motion)program.Codes[run.Last];
        var correction = run.Start - run.End;
        if (last is ArcMove arc && run.First != run.Last)
        {
            var center = IncrementalClosureDrift.RecenterArc(run.ToLastStart(arc.CenterPoint), run.Start - run.LastStart);
            arc.CenterPoint = run.Incremental ? center : center + run.LastStart;
        }
        last.EndPoint += correction;
        if (run.Incremental && run.NextIndex < program.Codes.Count)
            ((Motion)program.Codes[run.NextIndex]).EndPoint -= correction;
    }
}
