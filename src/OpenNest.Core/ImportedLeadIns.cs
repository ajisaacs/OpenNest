using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Converters;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest;

/// <summary>One drawing's imported lead-ins and the placed parts that use the drawing.</summary>
/// <param name="Drawing">The drawing.</param>
/// <param name="Cutouts">Cutouts with a lead-in line drawn as cut geometry.</param>
/// <param name="OutsideContours">Outside contours with one.</param>
/// <param name="Parts">Placed parts using the drawing.</param>
/// <param name="PlateNumbers">Display numbers of the plates holding those parts, ascending.</param>
public sealed record ImportedLeadInDrawing(Drawing Drawing, int Cutouts, int OutsideContours, int Parts,
    IReadOnlyList<int> PlateNumbers)
{
    public int Contours => Cutouts + OutsideContours;

    /// <summary>One line of operator text: the drawing, what was found and where it is placed.</summary>
    public string Describe()
    {
        var found = new List<string>();
        if (Cutouts > 0)
            found.Add(Count(Cutouts, "cutout"));
        if (OutsideContours > 0)
            found.Add(Count(OutsideContours, "outside contour"));
        var placed = Parts == 0
            ? "not placed"
            : $"{Count(Parts, "part")} on {(PlateNumbers.Count == 1 ? "plate" : "plates")} {string.Join(", ", PlateNumbers)}";
        return $"{Drawing.Name}: {string.Join(" and ", found)} ({placed})";
    }

    private static string Count(int value, string noun) => $"{value} {noun}{(value == 1 ? string.Empty : "s")}";
}

/// <summary>The drawings of a nest that carry imported lead-ins.</summary>
public sealed record ImportedLeadInSummary(IReadOnlyList<ImportedLeadInDrawing> Drawings)
{
    public bool Any => Drawings.Count > 0;

    public int Contours => Drawings.Sum(drawing => drawing.Contours);

    public int Parts => Drawings.Sum(drawing => drawing.Parts);
}

/// <summary>
/// Finds and removes lead-ins that arrived as cut geometry: a contour whose program cuts a
/// straight line from a pierce point in scrap to the contour, goes all the way around and cuts
/// the same line back. Such a line is part of the contour to everything that reads the drawing,
/// so removing applied lead-ins leaves it, and the contour touches itself where the line meets
/// it. Only that exact shape is removed; see docs/imported-lead-ins.md for what is left alone.
/// </summary>
public static class ImportedLeadIns
{
    /// <summary>Two points this close are one point; a cut this close to the lead-in touches it.</summary>
    private const double Touch = Tolerance.Epsilon;

    /// <summary>
    /// Length of the lead-in, measured back from the contour, that is not tested against the two
    /// moves it meets: they leave that point at an angle, so they are near it there by nature.
    /// </summary>
    private const double FootReach = Tolerance.ChainTolerance;

    /// <summary>A shorter line is not a lead-in, and its direction is not reliable.</summary>
    private const double MinimumLength = 4 * FootReach;

    /// <summary>Flattening of arcs for the inside/outside tests.</summary>
    private const double ChordTolerance = Shape.DefaultChordTolerance;

    private const double MinimumLoopArea = 1e-9;

    /// <summary>
    /// The drawings in <paramref name="nest"/> with imported lead-ins and the parts that use
    /// them. Changes nothing.
    /// </summary>
    public static ImportedLeadInSummary Find(Nest nest) => Scan(nest, remove: false);

    /// <summary>
    /// Removes every imported lead-in from the nest's drawings and rebuilds the parts placed
    /// from them where they are. A rebuilt part has the drawing's clean program, so lead-ins
    /// applied to it are gone, locked ones included. Its plate's plan and post stamps are
    /// superseded: neither records program content, so the plate could otherwise read as
    /// planned or posted for the old contours once lead-ins sit at the same poses again.
    /// Other drawings and their parts keep their program instances. Returns what was removed.
    /// </summary>
    public static ImportedLeadInSummary Remove(Nest nest) => Scan(nest, remove: true);

    /// <summary>The number of contours in <paramref name="program"/> with an imported lead-in.</summary>
    public static int Count(Program program) => FindSpurs(program).Count;

    /// <summary>
    /// Removes the imported lead-ins from <paramref name="program"/> in place and returns how
    /// many contours changed. Each rapid now goes straight to the contour and leaves from it;
    /// no other position in the program moves. A caller holding the program in a drawing must
    /// call <see cref="Drawing.ProgramChanged"/> afterwards.
    /// </summary>
    public static int Remove(Program program)
    {
        var spurs = FindSpurs(program);
        RemoveSpurs(program, spurs);
        return spurs.Count;
    }

    private static ImportedLeadInSummary Scan(Nest nest, bool remove)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var found = new Dictionary<Drawing, List<Spur>>(ReferenceEqualityComparer.Instance);
        var order = new List<Drawing>();
        foreach (var drawing in nest.Drawings)
        {
            if (drawing == null || drawing.IsCutOff || drawing.Program == null)
                continue;
            var spurs = FindSpurs(drawing.Program);
            if (spurs.Count == 0)
                continue;
            found.Add(drawing, spurs);
            order.Add(drawing);
        }

        var parts = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
        var plates = new Dictionary<Drawing, SortedSet<int>>(ReferenceEqualityComparer.Instance);
        if (remove)
        {
            // A new instance, never an edit in place: caches and parts keyed on the old program
            // must not read the changed one.
            foreach (var drawing in order)
            {
                var program = (Program)drawing.Program.Clone();
                RemoveSpurs(program, found[drawing]);
                drawing.Program = program;
            }
        }

        for (var index = 0; index < nest.Plates.Count; index++)
        {
            var plate = nest.Plates[index];
            if (plate == null)
                continue;
            var rebuilt = false;
            var outlineChanged = false;
            foreach (var part in plate.Parts)
            {
                var drawing = part.BaseDrawing;
                if (drawing == null || !found.TryGetValue(drawing, out var spurs))
                    continue;
                parts[drawing] = parts.GetValueOrDefault(drawing) + 1;
                if (!plates.TryGetValue(drawing, out var numbers))
                    plates.Add(drawing, numbers = new SortedSet<int>());
                numbers.Add(index + 1);
                if (!remove)
                    continue;
                // Update keeps the pose: the program's origin has not moved.
                part.Update();
                rebuilt = true;
                outlineChanged |= spurs.Any(spur => !spur.Cutout);
            }

            if (rebuilt)
                AfterRebuild(plate, outlineChanged);
        }

        return new ImportedLeadInSummary(order
            .OrderBy(drawing => drawing.Name, StringComparer.OrdinalIgnoreCase)
            .Select(drawing => new ImportedLeadInDrawing(drawing,
                found[drawing].Count(spur => spur.Cutout),
                found[drawing].Count(spur => !spur.Cutout),
                parts.GetValueOrDefault(drawing),
                plates.TryGetValue(drawing, out var numbers) ? numbers.ToArray() : []))
            .ToArray());
    }

    /// <summary>
    /// Settles a plate whose parts were rebuilt, as Update Drawings does for replaced parts.
    /// </summary>
    internal static void AfterRebuild(Plate plate, bool outlineChanged)
    {
        // As Remove Lead-Ins does: a plan's raises go with the last of its lead-ins.
        if (!plate.Parts.Any(part => part.HasManualLeadIns))
            plate.ClearCutOffRaises();

        // Cut-offs are trimmed to the parts beside them; only a line outside a part reached past it.
        if (outlineChanged && plate.CutOffs.Count > 0)
            plate.RegenerateCutOffs(plate.CutOffSettings ?? new CutOffSettings());

        if (plate.CuttingPlan is { } plan)
            plate.CuttingPlan = plan with { Fingerprint = CuttingPlanStamp.Supersede(plan.Fingerprint) };
        if (plate.PostedLayout is { } posted)
            plate.PostedLayout = CuttingPlanStamp.Supersede(posted);
    }

    /// <summary>A contour's lead-in and lead-out moves, as indexes into the program's codes.</summary>
    internal readonly record struct Spur(int First, int Last, bool Cutout);

    /// <summary>One uninterrupted run of cut moves: the codes between two rapids.</summary>
    private sealed class Run
    {
        public int First;
        public int Last;
        public Vector Start;
        public Vector End;
        public readonly List<Entity> Entities = new();
        public bool Cut = true;
        public bool Material = true;

        /// <summary>True when any move could bound material: it is not a mark or a break cut.</summary>
        public bool MayBound;
        public double Left = double.PositiveInfinity;
        public double Bottom = double.PositiveInfinity;
        public double Right = double.NegativeInfinity;
        public double Top = double.NegativeInfinity;

        /// <summary>The closed loop the run cuts, without any lead-in; null when it cuts none.</summary>
        public Polygon Loop;

        /// <summary>True when the run is a line, a closed loop and the same line back.</summary>
        public bool Spurred;

        /// <summary>Where a spurred run's line meets its loop.</summary>
        public Vector Foot;

        public bool Reaches(double left, double bottom, double right, double top) =>
            Left <= right && Right >= left && Bottom <= top && Top >= bottom;
    }

    internal static List<Spur> FindSpurs(Program program)
    {
        var spurs = new List<Spur>();
        var runs = ReadRuns(program);
        if (runs == null)
            return spurs;

        foreach (var run in runs)
            Classify(run, program);

        // A cut run that is not a closed contour may be a piece of one: an outside contour with
        // its own lead-in, a micro-joint or a gap. Anything within the extent of such runs might
        // be inside a contour this cannot see, so which side of a loop is scrap is unknown there.
        var unread = new Run();
        foreach (var run in runs)
        {
            if (run.Loop != null || !run.MayBound)
                continue;
            unread.Left = System.Math.Min(unread.Left, run.Left);
            unread.Bottom = System.Math.Min(unread.Bottom, run.Bottom);
            unread.Right = System.Math.Max(unread.Right, run.Right);
            unread.Top = System.Math.Max(unread.Top, run.Top);
        }

        foreach (var run in runs)
        {
            if (!run.Spurred)
                continue;

            var pierce = run.Start;
            var foot = run.Foot;
            if (unread.Reaches(run.Left, run.Bottom, run.Right, run.Top)
                || unread.Reaches(pierce.X, pierce.Y, pierce.X, pierce.Y))
                continue;

            // A loop inside an odd number of others is a cutout: its scrap is inside it. Any
            // other loop is an outside contour: its scrap is outside it. A line on the other
            // side runs through the part's material, which makes it a slit, not a lead-in.
            var depth = 0;
            foreach (var other in runs)
                if (!ReferenceEquals(other, run) && other.Loop != null
                    && other.Reaches(foot.X, foot.Y, foot.X, foot.Y) && other.Loop.ContainsPoint(foot))
                    depth++;
            var cutout = depth % 2 == 1;
            if (run.Loop.ContainsPoint(pierce) != cutout)
                continue;

            if (IsClearOfLoop(run, pierce, foot) && IsClearOfOthers(run, runs, pierce, foot))
                spurs.Add(new Spur(run.First, run.Last, cutout));
        }

        return spurs;
    }

    /// <summary>
    /// The program's runs of cut moves with their geometry, or null when the program is not one
    /// this class reads: sub-program calls put geometry where a flat walk cannot see it, and
    /// nothing can be measured against a position that is not a number.
    /// </summary>
    private static List<Run> ReadRuns(Program program)
    {
        if (program == null || program.Codes.Any(code => code is SubProgramCall))
            return null;

        // ToGeometry emits exactly one entity per rapid, linear or arc move of a flat program.
        var geometry = ConvertProgram.ToGeometry(program);
        if (geometry.Count != program.Codes.Count(code => code is Motion))
            return null;

        var runs = new List<Run>();
        var incremental = program.Mode == Mode.Incremental;
        var position = Vector.Zero;
        var entity = 0;
        Run run = null;
        for (var index = 0; index < program.Codes.Count; index++)
        {
            var code = program.Codes[index];
            var motion = code as Motion;
            var start = position;
            if (motion != null)
                position = incremental ? position + motion.EndPoint : motion.EndPoint;
            if (!double.IsFinite(position.X) || !double.IsFinite(position.Y))
                return null;

            if (code is not (LinearMove or ArcMove))
            {
                // A rapid ends the run, and so does anything else between two cuts (a comment,
                // a feed or kerf change): a contour interrupted by one is not read as a whole.
                if (motion != null)
                    entity++;
                run = null;
                continue;
            }

            if (run == null)
                runs.Add(run = new Run { First = index, Start = start });
            var shape = geometry[entity++];
            var layer = code is LinearMove line ? line.Layer : ((ArcMove)code).Layer;
            run.Last = index;
            run.End = position;
            run.Entities.Add(shape);
            run.Cut &= layer == LayerType.Cut && !motion.Suppressed;
            run.Material &= layer is LayerType.Cut or LayerType.Tab or LayerType.DisplayPerimeter;
            run.MayBound |= layer is not (LayerType.Scribe or LayerType.Break or LayerType.CommonLine);
            var box = shape.BoundingBox;
            if (!double.IsFinite(box.Left) || !double.IsFinite(box.Right)
                || !double.IsFinite(box.Bottom) || !double.IsFinite(box.Top))
                return null;
            run.Left = System.Math.Min(run.Left, box.Left - Touch);
            run.Bottom = System.Math.Min(run.Bottom, box.Bottom - Touch);
            run.Right = System.Math.Max(run.Right, box.Right + Touch);
            run.Top = System.Math.Max(run.Top, box.Top + Touch);
        }

        return runs;
    }

    /// <summary>Finds the closed loop a run cuts and whether a retraced line leads into it.</summary>
    private static void Classify(Run run, Program program)
    {
        var count = run.Entities.Count;
        if (run.Cut && count >= 3
            && program.Codes[run.First] is LinearMove leadIn && program.Codes[run.Last] is LinearMove leadOut
            && !HasVariables(leadIn) && !HasVariables(leadOut)
            && run.Entities[0] is Line first && run.Entities[count - 1] is Line last
            && run.Start.DistanceTo(run.End) <= Touch
            && NominalContourClosure.IsClosed(first.EndPoint, last.StartPoint)
            && run.Start.DistanceTo(first.EndPoint) >= MinimumLength)
        {
            run.Loop = LoopOf(run.Entities.GetRange(1, count - 2));
            run.Spurred = run.Loop != null;
            run.Foot = first.EndPoint;
            if (run.Spurred)
                return;
        }

        if (run.Material && run.Start.DistanceTo(run.End) <= Touch)
            run.Loop = LoopOf(run.Entities);
    }

    private static Polygon LoopOf(List<Entity> entities)
    {
        var shape = new Shape();
        shape.Entities.AddRange(entities);
        var polygon = shape.ToPolygonWithTolerance(ChordTolerance);
        return polygon.Vertices.Count >= 4 && polygon.Area() > MinimumLoopArea ? polygon : null;
    }

    /// <summary>
    /// True when the line from <paramref name="pierce"/> meets its own loop only at
    /// <paramref name="foot"/>, and the pierce point is clearly off the loop.
    /// </summary>
    private static bool IsClearOfLoop(Run run, Vector pierce, Vector foot)
    {
        var length = pierce.DistanceTo(foot);
        var beforeFoot = foot + (pierce - foot) * (FootReach / length);
        var last = run.Entities.Count - 2;
        for (var index = 1; index <= last; index++)
        {
            var entity = run.Entities[index];
            // The loop's first and last moves meet the line at its foot.
            var meetsFoot = index == 1 || index == last;
            if (!(Distance(pierce, meetsFoot ? beforeFoot : foot, entity) > Touch)
                || !(Distance(pierce, pierce, entity) > 2 * ChordTolerance))
                return false;
        }

        return true;
    }

    /// <summary>True when the line touches no cut or mark of any other run.</summary>
    private static bool IsClearOfOthers(Run run, List<Run> runs, Vector pierce, Vector foot)
    {
        var left = System.Math.Min(pierce.X, foot.X);
        var right = System.Math.Max(pierce.X, foot.X);
        var bottom = System.Math.Min(pierce.Y, foot.Y);
        var top = System.Math.Max(pierce.Y, foot.Y);
        foreach (var other in runs)
        {
            if (ReferenceEquals(other, run) || !other.Reaches(left, bottom, right, top))
                continue;
            foreach (var entity in other.Entities)
                if (!(Distance(pierce, foot, entity) > Touch))
                    return false;
        }

        return true;
    }

    private static void RemoveSpurs(Program program, IReadOnlyList<Spur> spurs)
    {
        var incremental = program.Mode == Mode.Incremental;

        // Last first, so earlier indexes stay valid. Two contours in a row share the rapid
        // between them, which takes the first one's lead-out and the second one's lead-in.
        foreach (var spur in spurs.OrderByDescending(spur => spur.First))
        {
            var codes = program.Codes;
            var leadOut = (LinearMove)codes[spur.Last];
            var after = spur.Last + 1 < codes.Count ? codes[spur.Last + 1] : null;
            if (after is RapidMove next && IsPlain(next))
            {
                if (incremental)
                    next.EndPoint += leadOut.EndPoint;
                codes.RemoveAt(spur.Last);
            }
            else if (!codes.Skip(spur.Last + 1).Any(code => code is Motion))
            {
                codes.RemoveAt(spur.Last);
            }
            else
            {
                // Something other than a plain rapid follows: travel back without cutting.
                codes[spur.Last] = new RapidMove(leadOut.EndPoint);
            }

            var leadIn = (LinearMove)codes[spur.First];
            var before = spur.First > 0 ? codes[spur.First - 1] : null;
            if (before is RapidMove previous && IsPlain(previous))
            {
                previous.EndPoint = incremental ? previous.EndPoint + leadIn.EndPoint : leadIn.EndPoint;
                codes.RemoveAt(spur.First);
            }
            else
            {
                codes[spur.First] = new RapidMove(leadIn.EndPoint);
            }
        }
    }

    private static bool IsPlain(RapidMove rapid) => !rapid.Suppressed && !HasVariables(rapid);

    private static bool HasVariables(Motion motion) => motion.VariableRefs is { Count: > 0 };

    /// <summary>
    /// The shortest distance from the segment <paramref name="a"/>-<paramref name="b"/> to
    /// <paramref name="entity"/>. An entity this class cannot measure is at distance zero, so
    /// it counts as touching.
    /// </summary>
    private static double Distance(Vector a, Vector b, Entity entity)
    {
        switch (entity)
        {
            case Line line:
                return SegmentDistance(a, b, line.StartPoint, line.EndPoint);

            case Arc arc:
                return RoundDistance(a, b, arc.Center, arc.Radius, arc);

            case Circle circle:
                return RoundDistance(a, b, circle.Center, circle.Radius, null);

            default:
                return 0;
        }
    }

    private static double SegmentDistance(Vector a, Vector b, Vector c, Vector d)
    {
        var side1 = Cross(b - a, c - a);
        var side2 = Cross(b - a, d - a);
        var side3 = Cross(d - c, a - c);
        var side4 = Cross(d - c, b - c);
        if (((side1 > 0 && side2 < 0) || (side1 < 0 && side2 > 0))
            && ((side3 > 0 && side4 < 0) || (side3 < 0 && side4 > 0)))
            return 0;

        return System.Math.Min(
            System.Math.Min(PointToSegment(a, c, d), PointToSegment(b, c, d)),
            System.Math.Min(PointToSegment(c, a, b), PointToSegment(d, a, b)));
    }

    /// <summary>
    /// Distance from a segment to a circle, or to <paramref name="arc"/> on that circle. Along
    /// the segment the distance to the circle is least where it crosses the circle, at its ends
    /// or where it passes nearest the center; an arc adds its own two ends.
    /// </summary>
    private static double RoundDistance(Vector a, Vector b, Vector center, double radius, Arc arc)
    {
        var direction = b - a;
        var lengthSquared = direction.DotProduct(direction);
        var best = System.Math.Min(PointToRound(a, center, radius, arc), PointToRound(b, center, radius, arc));
        best = System.Math.Min(best, PointToRound(ClosestOnSegment(center, a, b), center, radius, arc));
        if (arc != null)
        {
            best = System.Math.Min(best, PointToSegment(arc.StartPoint(), a, b));
            best = System.Math.Min(best, PointToSegment(arc.EndPoint(), a, b));
        }

        if (lengthSquared <= 0)
            return best;

        var offset = a - center;
        var half = offset.DotProduct(direction);
        var discriminant = half * half - lengthSquared * (offset.DotProduct(offset) - radius * radius);
        if (discriminant < 0)
            return best;

        var root = System.Math.Sqrt(discriminant);
        foreach (var t in new[] { (-half - root) / lengthSquared, (-half + root) / lengthSquared })
            if (t >= 0 && t <= 1)
                best = System.Math.Min(best, PointToRound(a + direction * t, center, radius, arc));
        return best;
    }

    private static double PointToRound(Vector point, Vector center, double radius, Arc arc)
    {
        var onCircle = System.Math.Abs(point.DistanceTo(center) - radius);
        if (arc == null || arc.IsFullCircle())
            return onCircle;
        if (point.DistanceTo(center) > 0
            && Angle.IsBetweenRad(center.AngleTo(point), arc.StartAngle, arc.EndAngle, arc.IsReversed))
            return onCircle;
        return System.Math.Min(point.DistanceTo(arc.StartPoint()), point.DistanceTo(arc.EndPoint()));
    }

    private static double PointToSegment(Vector point, Vector a, Vector b) =>
        point.DistanceTo(ClosestOnSegment(point, a, b));

    private static Vector ClosestOnSegment(Vector point, Vector a, Vector b)
    {
        var direction = b - a;
        var lengthSquared = direction.DotProduct(direction);
        if (lengthSquared <= 0)
            return a;
        var t = (point - a).DotProduct(direction) / lengthSquared;
        return a + direction * System.Math.Clamp(t, 0, 1);
    }

    private static double Cross(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
}
