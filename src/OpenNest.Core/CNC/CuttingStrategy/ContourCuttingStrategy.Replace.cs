using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.CNC.CuttingStrategy
{
    public partial class ContourCuttingStrategy
    {
        /// <summary>
        /// Moves one contour's entry in a program that already cuts the part (planned or placed
        /// by hand) to <paramref name="point"/>, as <see cref="ApplySingle"/> leads it, and keeps
        /// every other code: the other contours' leads, the contour order, scribes, break cuts and
        /// head-raise markers. Only the clicked contour's run, from its arrival to the next one, is
        /// replaced, in its place in the order.
        /// </summary>
        /// <param name="cutProgram">The part's current cutting program; it is not changed.</param>
        /// <param name="cleanProgram">The part's clean program in the same frame, giving its contours.</param>
        /// <returns>The new incremental-or-absolute program (the input's mode), or null when the contour is not cut as exactly one closed
        /// run of <paramref name="cutProgram"/> (a tabbed cutout, a common-line perimeter cut in
        /// pieces, or a program that does not cut it), so the caller leads the part afresh.</returns>
        public Program ReplaceSingle(Program cutProgram, Program cleanProgram, Vector point, Entity entity,
            ContourType contourType)
        {
            var (_, profile, _, _) = PrepareGeometry(cleanProgram);
            var (target, matchedEntity) = FindTargetShape(profile, point, entity);
            if (target == null || !target.IsClosed() || IsTabbedCutout(target))
                return null;

            var result = (Program)cutProgram.Clone();
            var mode = result.Mode;
            result.Mode = Mode.Absolute;
            // Prepared hole registration numbers a new sub-program Count + 1.
            CompactSubPrograms(result);

            var runs = ContourRuns(result.Codes);
            var cutting = runs.Where(run => CutsOnly(result, run, target)).ToList();
            if (cutting.Count != 1 || HasInnerCodes(result.Codes, cutting[0]))
                return null;
            var replaced = cutting[0];
            var previous = runs.FindIndex(run => run.End == replaced.Start) is var at and >= 0 ? runs[at] : (ContourRun?)null;
            var previousInSlug = previous is { } before && EndsInSlug(result, before, profile.Perimeter);

            var emitted = result.Codes.Count;
            var leftInSlug = EmitContour(result, target, point, matchedEntity,
                target == profile.Perimeter ? ContourType.External : DetectContourType(target),
                exactCirclePrograms: true);
            var codes = result.Codes.GetRange(emitted, result.Codes.Count - emitted);
            result.Codes.RemoveRange(emitted, codes.Count);
            result.Codes.RemoveRange(replaced.Arrival, replaced.End - replaced.Arrival);
            result.Codes.InsertRange(replaced.Arrival, codes);

            // The rapids out of and into the moved contour are new: mark them as a planned
            // emission would. The later one first, so the earlier index still holds.
            MarkArrival(result, replaced.Arrival + codes.Count, leftInSlug ? replaced.Arrival : null);
            MarkArrival(result, replaced.Start, previousInSlug ? previous.Value.Arrival : null);
            CompactSubPrograms(result);

            result.Mode = mode;
            return result;
        }

        /// <summary>
        /// One contour's codes in an absolute program: the markers ahead of its arrival from
        /// <see cref="Start"/>, the arrival (a rapid or a hole's sub-program call) at
        /// <see cref="Arrival"/>, and its cut up to <see cref="End"/>, where the next run begins.
        /// </summary>
        private readonly record struct ContourRun(int Start, int Arrival, int End);

        private static List<ContourRun> ContourRuns(List<ICode> codes)
        {
            var arrivals = Enumerable.Range(0, codes.Count)
                .Where(index => codes[index] is RapidMove or SubProgramCall).ToList();
            var starts = arrivals
                .Select((arrival, n) => LeadingMarkers(codes, n == 0 ? 0 : arrivals[n - 1] + 1, arrival)).ToList();
            return arrivals
                .Select((arrival, n) => new ContourRun(starts[n], arrival, n + 1 < starts.Count ? starts[n + 1] : codes.Count))
                .ToList();
        }

        // Where the non-motion codes directly ahead of the arrival at `index` begin: they mark
        // that arrival (a head raise), so they stay with it.
        private static int LeadingMarkers(List<ICode> codes, int floor, int index)
        {
            var start = index;
            while (start > floor && codes[start - 1] is not (Motion or SubProgramCall))
                start--;
            return start;
        }

        // A run that holds a code other than a motion after its arrival is not plain lead and cut:
        // replacing it would drop that code, so the contour is not moved.
        private static bool HasInnerCodes(List<ICode> codes, ContourRun run)
        {
            for (var index = run.Arrival + 1; index < run.End; index++)
                if (codes[index] is not Motion)
                    return true;
            return false;
        }

        // Whether the run cuts something and every cut it makes lies on the shape.
        private static bool CutsOnly(Program program, ContourRun run, Shape shape)
        {
            var piece = new Program(Mode.Absolute);
            piece.Codes.AddRange(program.Codes.GetRange(run.Arrival, run.End - run.Arrival));
            var cuts = piece.ToGeometry().Where(IsContourCut).ToList();
            return cuts.Count > 0 && cuts.All(cut => SamplePoints(cut).All(p => OnShape(shape, p)));
        }

        // A move along a contour: emitted cuts are on the display layer, leads and marks are not.
        private static bool IsContourCut(Entity entity) =>
            entity.Layer != SpecialLayers.Rapid && entity.Layer != SpecialLayers.Leadin
            && entity.Layer != SpecialLayers.Leadout && entity.Layer != SpecialLayers.Scribe
            && entity.Layer != SpecialLayers.Break;

        private static IEnumerable<Vector> SamplePoints(Entity entity) => entity switch
        {
            Line line => [line.StartPoint, line.MidPoint, line.EndPoint],
            Arc arc => [arc.StartPoint(), arc.MidPoint(), arc.EndPoint()],
            Circle circle => [circle.Center + new Vector(circle.Radius, 0), circle.Center - new Vector(circle.Radius, 0)],
            _ => [],
        };

        private static bool OnShape(Shape shape, Vector point) =>
            shape.ClosestPointTo(point, out _).DistanceTo(point) < Tolerance.Epsilon;

        // Whether the run is a cutout left by a lead-out, so its exit starts in its slug.
        private static bool EndsInSlug(Program program, ContourRun run, Shape perimeter)
        {
            if (program.Codes[run.Arrival] is SubProgramCall call)
                return call.Program?.Codes.Any(IsLeadOut) == true;
            var last = program.Codes.GetRange(run.Arrival, run.End - run.Arrival).LastOrDefault(code => code is Motion);
            return last != null && IsLeadOut(last) && !CutsOnly(program, run, perimeter);
        }

        private static bool IsLeadOut(ICode code) =>
            code is LinearMove { Layer: LayerType.Leadout } or ArcMove { Layer: LayerType.Leadout };

        /// <summary>
        /// Marks the arrival whose markers start at <paramref name="markers"/> as Plan Cutting marks
        /// its own: head up when it leaves the slug of the cutout cut from
        /// <paramref name="slugFrom"/> once, and with the safety raise when it is longer than
        /// <see cref="CuttingParameters.LongRapidRaiseDistance"/>. A mark already there is kept.
        /// </summary>
        private void MarkArrival(Program program, int markers, int? slugFrom)
        {
            var arrival = markers;
            while (arrival < program.Codes.Count && program.Codes[arrival] is not (Motion or SubProgramCall))
                arrival++;
            if (arrival >= program.Codes.Count || program.Codes[arrival] is not (RapidMove or SubProgramCall))
                return;
            var existing = Enumerable.Range(markers, arrival - markers)
                .FirstOrDefault(index => HeadRaise.IsMarker(program.Codes[index]), -1);
            if (existing >= 0 && HeadRaise.IsSafetyMarker(program.Codes[existing]))
                return;

            if (IsLongArrival(program, arrival))
            {
                if (existing >= 0)
                    program.Codes[existing] = new Comment(HeadRaise.SafetyMarker);
                else
                    program.Codes.Insert(markers, new Comment(HeadRaise.SafetyMarker));
            }
            else if (existing < 0 && slugFrom is { } cut
                && RaisesArrival(program, arrival, SlugExit.After(program, cut), heatJump: false))
                program.Codes.Insert(markers, new Comment(HeadRaise.Marker));
        }

        // A rapid within the part longer than the safety-raise distance; the part's first arrival
        // is the rapid between parts, which Plan Cutting marks.
        private bool IsLongArrival(Program program, int arrival)
        {
            var limit = Parameters.LongRapidRaiseDistance;
            if (limit <= 0 || !program.Codes.Take(arrival).Any(code => code is Motion or SubProgramCall))
                return false;
            var from = Converters.ConvertMode.EndPosition(program.HeadCopy(arrival));
            return FirstArrival(program, arrival) is { } to && from.DistanceTo(to) > limit;
        }

        // Drops the sub-programs no call uses (a replaced hole's) and numbers the rest 1..n in
        // the order they are first called, so a new one is numbered past them.
        private static void CompactSubPrograms(Program program)
        {
            var calls = program.Codes.OfType<SubProgramCall>().Where(call => call.Program != null).ToList();
            var order = calls.Select(call => call.Program).Distinct<Program>(ReferenceEqualityComparer.Instance).ToList();
            program.SubPrograms.Clear();
            for (var index = 0; index < order.Count; index++)
                program.SubPrograms.Add(index + 1, order[index]);
            foreach (var call in calls)
                call.Id = order.FindIndex(sub => ReferenceEquals(sub, call.Program)) + 1;
        }
    }
}
