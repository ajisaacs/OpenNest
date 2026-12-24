using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.CNC
{
    /// <summary>
    /// Turns a plate's recorded moves into a timed timeline: numbers the contours, drops
    /// etch-only contours the post would skip, sorts contours into holes and outsides, and
    /// times each move at its feed, with acceleration when a motion profile is set.
    /// </summary>
    internal static class ContourTiming
    {
        public static List<CutSimulationStep> Finish(List<CutSimulationStep> steps, Plate plate, CutParameters parameters)
        {
            NumberContours(steps);

            if (parameters.SkipScribe && RemoveScribeContours(ref steps))
                NumberContours(steps);

            ClassifyHoles(steps, plate);

            var holeFeed = parameters.HoleFeedrate is > 0 ? parameters.HoleFeedrate.Value : parameters.Feedrate;
            var etchFeed = parameters.EtchFeedrate is > 0 ? parameters.EtchFeedrate.Value : parameters.Feedrate;
            foreach (var step in steps)
            {
                step.NominalSpeed = step.Kind switch
                {
                    CutSimulationStepKind.Rapid => Speed(parameters.RapidTravelRate, parameters.Units),
                    CutSimulationStepKind.Cut when step.IsHole => Speed(holeFeed, parameters.Units),
                    CutSimulationStepKind.Scribe => Speed(etchFeed, parameters.Units),
                    CutSimulationStepKind.Pierce => 0,
                    _ => Speed(parameters.Feedrate, parameters.Units),
                };
                // A lead runs at its own share of its contour's feed (100 off leads).
                if (step.Kind == CutSimulationStepKind.Cut)
                    step.NominalSpeed *= step.FeedPercent / CuttingStrategy.LeadFeed.Full;
                step.Duration = step.Kind == CutSimulationStepKind.Pierce
                    ? parameters.PierceTime
                    : step.NominalSpeed > 0 && step.Length > 0
                        ? TimeSpan.FromSeconds(step.Length / step.NominalSpeed)
                        : TimeSpan.Zero;
            }

            if (parameters.Motion != null)
                MotionPlanner.Plan(steps, parameters.Motion);

            if (parameters.HeadRaiseTime is { } raise && raise > TimeSpan.Zero)
            {
                foreach (var step in steps)
                {
                    if (!step.HeadRaised)
                        continue;
                    step.RaiseTime = raise;
                    step.Duration += raise;
                }
            }

            var clock = TimeSpan.Zero;
            foreach (var step in steps)
            {
                step.StartTime = clock;
                clock += step.Duration;
            }
            return steps;
        }

        // Inch rates are per minute, millimeter rates per second, as Timing.CalculateTime reads them.
        private static double Speed(double rate, Units units) =>
            rate <= 0 ? 0 : units == Units.Millimeters ? rate : rate / 60;

        /// <summary>
        /// A contour starts where the torch goes down after travel: at a pierce, at a scribe
        /// after travel, on a new part, or where cutting switches to scribing or back.
        /// </summary>
        private static void NumberContours(List<CutSimulationStep> steps)
        {
            var contour = -1;
            CutSimulationStep previous = null;
            foreach (var step in steps)
            {
                if (step.Kind == CutSimulationStepKind.Rapid)
                {
                    step.ContourIndex = -1;
                }
                else
                {
                    var starts = previous == null
                        || previous.Kind == CutSimulationStepKind.Rapid
                        || step.Kind == CutSimulationStepKind.Pierce
                        || previous.PartIndex != step.PartIndex
                        || previous.Kind != CutSimulationStepKind.Pierce && previous.Kind != step.Kind;
                    if (starts)
                        contour++;
                    step.ContourIndex = contour;
                }
                previous = step;
            }
        }

        /// <summary>
        /// Leaves out contours that only scribe, as the CI Fiber post does by default, along with
        /// the travel to them; travel is then rejoined around the gap. True when any were removed.
        /// </summary>
        private static bool RemoveScribeContours(ref List<CutSimulationStep> steps)
        {
            var scribeOnly = steps
                .Where(s => s.ContourIndex >= 0)
                .GroupBy(s => s.ContourIndex)
                .Where(g => g.All(s => s.Kind == CutSimulationStepKind.Scribe))
                .Select(g => g.Key)
                .ToHashSet();
            if (scribeOnly.Count == 0)
                return false;

            var kept = new List<CutSimulationStep>();
            foreach (var step in steps)
            {
                if (!scribeOnly.Contains(step.ContourIndex))
                {
                    kept.Add(step);
                    continue;
                }
                // Drop the travel that led to the skipped contour.
                while (kept.Count > 0 && kept[^1].Kind == CutSimulationStepKind.Rapid)
                    kept.RemoveAt(kept.Count - 1);
            }

            var joined = new List<CutSimulationStep>(kept.Count);
            var at = Vector.Zero;
            foreach (var step in kept)
            {
                if (step.Kind == CutSimulationStepKind.Rapid)
                {
                    if (at.DistanceTo(step.End) > Math.Tolerance.Epsilon)
                        joined.Add(Travel(at, step.End, step.PartIndex, step.HeadRaised));
                    at = step.End;
                    continue;
                }
                if (at.DistanceTo(step.Start) > Math.Tolerance.Epsilon)
                    joined.Add(Travel(at, step.Start, step.PartIndex));
                joined.Add(step);
                at = step.End;
            }

            steps = joined;
            return true;
        }

        private static CutSimulationStep Travel(Vector from, Vector to, int partIndex, bool headRaised = false) =>
            new()
            {
                HeadRaised = headRaised,
                Kind = CutSimulationStepKind.Rapid,
                PartIndex = partIndex,
                Start = from,
                End = to,
                Length = from.DistanceTo(to),
            };

        /// <summary>
        /// Matches the posts' perimeter choice (<see cref="Posting.ContourWinding.Perimeters"/>):
        /// in each part, the contour enclosing the largest
        /// bounding box is an outside, whichever way it is wound and even when it stops short of
        /// its start (a tab), and so is a separate closed outline. Every other contour is a hole,
        /// open pieces included, as is every cutout of a supplied blank; a cut-off's
        /// lines are outsides. Lead moves are left out, as the post samples from the lead-in's end.
        /// </summary>
        private static void ClassifyHoles(List<CutSimulationStep> steps, Plate plate)
        {
            var contours = steps
                .Where(s => s.ContourIndex >= 0)
                .GroupBy(s => s.ContourIndex)
                .Select(g => (Index: g.Key, Steps: g.ToList(), Moves: g.Where(s => s.Kind == CutSimulationStepKind.Cut).ToList()))
                .Where(c => c.Moves.Count > 0)
                .ToList();

            foreach (var partContours in contours.GroupBy(c => c.Moves[0].PartIndex))
            {
                var part = partContours.Key < plate.Parts.Count ? plate.Parts[partContours.Key] : null;
                var ordered = partContours.ToList();
                var outsides = Outsides(part, ordered.Select(c => c.Moves).ToList());
                for (var i = 0; i < ordered.Count; i++)
                {
                    foreach (var step in ordered[i].Steps)
                        step.IsHole = !outsides[i] && step.Kind != CutSimulationStepKind.Scribe;
                }
            }
        }

        // Which of one part's contours are outsides.
        private static bool[] Outsides(Part part, List<List<CutSimulationStep>> contours)
        {
            if (part?.BaseDrawing?.IsCutOff == true)
                return Enumerable.Repeat(true, contours.Count).ToArray();
            if (part?.Program is { } program && !ReferenceEquals(DisplayPerimeterTail.WithoutTail(program), program))
                return new bool[contours.Count];

            var largest = LargestContour(contours);
            var paths = contours.Select(OutlineOf).ToList();
            var outsides = Posting.SeparateOutlines.Find(paths, largest);
            if (largest >= 0)
                outsides[largest] = true;
            return outsides;
        }

        private static int LargestContour(List<List<CutSimulationStep>> contours)
        {
            var largest = -1;
            var largestArea = 0.0;
            for (var i = 0; i < contours.Count; i++)
            {
                var points = SamplePoints(contours[i], System.Math.PI / 2);
                if (!EnclosesArea(points))
                    continue;
                var area = BoundingBoxArea(points);
                if (largest < 0 || area > largestArea)
                {
                    largest = i;
                    largestArea = area;
                }
            }
            return largest;
        }

        private static Posting.OutlinePath OutlineOf(List<CutSimulationStep> moves)
        {
            var points = SamplePoints(moves, Posting.SeparateOutlines.ArcStep);
            var ends = moves.Where(m => m.Layer is not (LayerType.Leadin or LayerType.Leadout)).Select(m => m.End);
            return new Posting.OutlinePath(points, points.Count > 0 && ends.Any(end => end.DistanceTo(points[0]) <= 0.001));
        }

        private static List<Vector> SamplePoints(List<CutSimulationStep> moves, double maxStep)
        {
            var points = new List<Vector>();
            foreach (var move in moves.Where(m => m.Layer is not (LayerType.Leadin or LayerType.Leadout)))
            {
                if (points.Count == 0)
                    points.Add(move.Start);
                if (move.IsArc)
                {
                    var samples = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Abs(move.Sweep) / maxStep));
                    for (var i = 1; i < samples; i++)
                        points.Add(move.PointAt((double)i / samples));
                }
                points.Add(move.End);
            }
            return points;
        }

        // The shoelace closes the path back to its start, as the post's does.
        private static bool EnclosesArea(List<Vector> points)
        {
            if (points.Count < 3)
                return false;
            var area = 0.0;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                area += a.X * b.Y - b.X * a.Y;
            }
            return System.Math.Abs(area / 2) > 1e-9;
        }

        private static double BoundingBoxArea(List<Vector> points)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var p in points)
            {
                minX = System.Math.Min(minX, p.X);
                minY = System.Math.Min(minY, p.Y);
                maxX = System.Math.Max(maxX, p.X);
                maxY = System.Math.Max(maxY, p.Y);
            }
            return (maxX - minX) * (maxY - minY);
        }
    }
}
