using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.CNC.Reading;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Labels;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// Reads a finished program back and compares its motion with the plates it was posted from,
    /// so a program that would cut something else is refused before it is written. What the plates
    /// should cut is worked out here from their contours, not taken from the writer. It does not
    /// check the cutting conditions, or what the machine's macros do.
    /// </summary>
    public sealed class CIFiberReadBackCheck
    {
        private const double HeaderTolerance = 0.001;
        private const double LiftTolerance = 0.001;

        private readonly CIFiberPostConfig _config;
        private readonly double _pointTolerance;
        private readonly double _lengthTolerance;

        public CIFiberReadBackCheck(CIFiberPostConfig config)
        {
            _config = config;
            // A point is off by up to half the last decimal; an arc center also by its start's.
            var lastDecimal = System.Math.Pow(10, -System.Math.Max(0, config.PostedAccuracy));
            _pointTolerance = 2 * lastDecimal;
            _lengthTolerance = 20 * lastDecimal;
        }

        private sealed record Move(Motion Motion, double Length);

        private sealed record Cut(string PartName, Vector Pierce, PostedCompensation Compensation, bool Raised,
            List<Move> Moves, IReadOnlyList<(int Before, bool Lock)> HeadLocks)
        {
            /// <summary>The nest's part; null for a cut read from the program.</summary>
            public Part Part { get; init; }

            public bool IsMark { get; init; }

            /// <summary>The head lifts fully before and after it (<see cref="CIFiberShortTravels"/>).</summary>
            public bool KeepsFullLift { get; init; }

            /// <summary>The lift after the cut in millimeters, when it is not the material's.</summary>
            public double? LiftAfter { get; init; }
        }

        /// <summary>
        /// Refuses <paramref name="program"/> unless it cuts <paramref name="plates"/>, in order,
        /// each as often as its quantity.
        /// </summary>
        public void EnsureMatches(Nest nest, IReadOnlyList<Plate> plates, string program)
        {
            var expected = plates
                .Select(plate => WithLowLifts(ExpectedCuts(plate, LockDistance(nest)), nest.Units)).ToList();
            if (expected.All(cuts => cuts.Count == 0))
                return;

            var read = Read(program);
            EnsureHeaderMatches(nest, read);
            if (read.Sheets.Count != plates.Count)
                throw Refusal($"it has {read.Sheets.Count} sheet layouts, not {plates.Count}");

            for (var i = 0; i < plates.Count; i++)
            {
                EnsureSheetMatches(plates[i], read.Sheets[i], $"sheet layout {i + 1}");
                EnsureCutsMatch(expected[i], ReadCuts(read.Sheets[i]), $"sheet layout {i + 1}");
            }
        }

        private PostedProgram Read(string program)
        {
            try
            {
                return new CIFiberProgramReader(_config).Read(new StringReader(program), "");
            }
            catch (PostedProgramReadException ex)
            {
                throw Refusal(ex.Message.TrimEnd('.'), ex);
            }
        }

        private void EnsureHeaderMatches(Nest nest, PostedProgram read)
        {
            if (_config.InchUnitCode != _config.MetricUnitCode && read.Units != nest.Units)
                throw Refusal($"it is in {read.Units}, not {nest.Units}");
            if (!Same(read.Thickness, nest.Thickness, HeaderTolerance))
                throw Refusal($"its thickness is {read.Thickness:0.####}, not {nest.Thickness:0.####}");
        }

        private static void EnsureSheetMatches(Plate plate, PostedSheet sheet, string where)
        {
            if (!Same(sheet.Length, plate.Size.Length, HeaderTolerance)
                || !Same(sheet.Width, plate.Size.Width, HeaderTolerance))
                throw Refusal($"{where} is {sheet.Length:0.###} x {sheet.Width:0.###}, "
                    + $"not {plate.Size.Length:0.###} x {plate.Size.Width:0.###}");

            var quantity = System.Math.Max(plate.Quantity, 1);
            if (sheet.Quantity != quantity)
                throw Refusal($"{where} is cut {sheet.Quantity} times, not {quantity}");
        }

        private void EnsureCutsMatch(List<Cut> expected, List<Cut> read, string where)
        {
            for (var i = 0; i < System.Math.Min(expected.Count, read.Count); i++)
                if (Difference(expected[i], read[i]) is { } difference)
                    throw Refusal($"{where}, cut {i + 1} (part \"{expected[i].PartName}\") {difference}");

            if (expected.Count != read.Count)
                throw Refusal($"{where} has {read.Count} cuts, not {expected.Count}");
        }

        /// <summary>How the program's cut differs from the nest's, or null when it does not.</summary>
        private string Difference(Cut expected, Cut read)
        {
            if (!Near(expected.Pierce, read.Pierce))
                return $"pierces at {Text(read.Pierce)}, not {Text(expected.Pierce)}";
            if (expected.Compensation != read.Compensation)
                return $"has compensation {read.Compensation}, not {expected.Compensation}";
            // An extra raise is harmless; a missing one leaves the head lower than the settings ask for.
            if (_config.HasHeadRaiseCode() && expected.Raised && !read.Raised)
                return "does not raise the head before its rapid";
            // Leaving the material's lift is always safe; another only where the settings and the travel allow it.
            if (read.LiftAfter is { } lift && !(System.Math.Abs(lift - (expected.LiftAfter ?? double.NaN)) <= LiftTolerance))
                return "sets a head lift after it that the post settings and the travel do not allow";
            if (!expected.HeadLocks.SequenceEqual(read.HeadLocks))
                return "does not lock and unlock the head height where it should at the far sheet edge";
            if (expected.Moves.Count != read.Moves.Count)
                return $"has {read.Moves.Count} moves, not {expected.Moves.Count}";

            for (var i = 0; i < expected.Moves.Count; i++)
                if (!SameMove(expected.Moves[i], read.Moves[i]))
                    return $"does not follow the part at move {i + 1}, to {Text(expected.Moves[i].Motion.EndPoint)}";
            return null;
        }

        private bool SameMove(Move expected, Move read)
        {
            if (!Near(expected.Motion.EndPoint, read.Motion.EndPoint)
                || !Same(expected.Length, read.Length, _lengthTolerance))
                return false;

            return (expected.Motion, read.Motion) switch
            {
                (ArcMove a, ArcMove b) => a.Rotation == b.Rotation && Near(a.CenterPoint, b.CenterPoint),
                // An arc too short to survive rounding is posted as a line.
                (ArcMove, LinearMove) => expected.Length <= _pointTolerance,
                (_, ArcMove) => false,
                _ => true,
            };
        }

        // ----- what the plates should cut -----

        /// <summary>The plate's cuts in posting order: grain marks, then each part's marks and cuts.</summary>
        private List<Cut> ExpectedCuts(Plate plate, double lockDistance)
        {
            var cuts = new List<Cut>();
            if (!_config.SkipScribe && GrainMarks.PostPart(plate) is { } grain)
                cuts.AddRange(PostContours.Extract(grain).Select(mark => ExpectedCut(grain, mark, mark.Raised)));

            // A raise planned for a mark that is left out moves to the next cut.
            var raise = false;
            // The rapid away from a reversed cut-off starts at the far edge, which was not planned.
            var leavesFarEdge = false;
            foreach (var part in plate.CutParts)
            {
                if (IsCutTowardFarEdge(part))
                {
                    cuts.Add(CutTowardFarEdge(part));
                    raise = false;
                    leavesFarEdge = true;
                    continue;
                }

                var marks = new List<Cut>();
                var through = new List<Cut>();
                foreach (var contour in PostContours.Extract(part))
                {
                    raise |= contour.Raised;
                    if (contour.IsMark && _config.SkipScribe)
                        continue;
                    (contour.IsMark ? marks : through).Add(ExpectedCut(part, contour, raise));
                    raise = false;
                }
                if (_config.HasHeadHeightLockCodes() && part.BaseDrawing?.IsCutOff == true)
                    through = LockedInsideEdge(through, PostContours.Extract(part), lockDistance);
                var written = marks.Concat(through).ToList();
                if (leavesFarEdge && written.Count > 0)
                {
                    written[0] = written[0] with { Raised = true };
                    leavesFarEdge = false;
                }
                cuts.AddRange(written);
                // Planned from the far edge but too short for it: cut once, ending there.
                leavesFarEdge |= written.Count == 1 && part.BaseDrawing?.IsCutOff == true
                    && CutOff.StartsAtFarEdge(part.Program);
            }
            return WithMotion(cuts);
        }

        /// <summary>The cuts with the lower lift on those followed by a short, clear travel.</summary>
        private List<Cut> WithLowLifts(List<Cut> cuts, Units units)
        {
            var steps = cuts.Select(cut => new CIFiberShortTravels.Step(cut.Part, cut.Pierce,
                cut.Moves.Select(move => move.Motion).ToList(), cut.Raised, cut.IsMark, cut.KeepsFullLift)).ToList();
            var low = CIFiberShortTravels.LowLifts(steps, _config, units);
            return cuts.Select((cut, i) => low[i]
                ? cut with { LiftAfter = CIFiberShortTravels.LiftMillimeters(_config) }
                : cut).ToList();
        }

        /// <summary>
        /// Whether a cut-off segment planned from the far sheet edge must be cut toward it: without
        /// head-height lock codes nothing may start at that edge.
        /// </summary>
        private bool IsCutTowardFarEdge(Part part) =>
            !_config.HasHeadHeightLockCodes() && part.BaseDrawing?.IsCutOff == true
                && CutOff.StartsAtFarEdge(part.Program);

        /// <summary>
        /// The planned segment's unlocked line, from the far edge to its near end, cut backward. Its
        /// arrival is not the planned one, so the head must be raised for it.
        /// </summary>
        private static Cut CutTowardFarEdge(Part part)
        {
            var planned = PostContours.Extract(part).Single(contour => contour.UnlockedCuts().Any());
            var farEdge = planned.Pierce;
            var nearEnd = planned.UnlockedCuts().Single().EndPoint;
            return new Cut(part.BaseDrawing.Name ?? "", nearEnd, PostedCompensation.None, true,
                Moves(nearEnd, [new LinearMove(farEdge)]), [])
            { Part = part, KeepsFullLift = true };
        }

        /// <summary>The configured lock distance, in the nest's units.</summary>
        private double LockDistance(Nest nest) =>
            _config.HeadHeightLockDistance * (nest.Units == Units.Millimeters ? MillimetersPerInch : 1.0);

        private const double MillimetersPerInch = 25.4;

        /// <summary>
        /// The cuts a segment with a locked overcut must make: from its near end to the overcut's end,
        /// locked from the lock point on. Started at the far edge, it is two cuts out from that point;
        /// too short to hold the point, it is one locked cut.
        /// </summary>
        private static List<Cut> LockedInsideEdge(List<Cut> cuts, List<PostContour> planned, double lockDistance)
        {
            if (planned.All(contour => contour.HeadLocks.Count == 0))
                return cuts;

            var fromFarEdge = planned.Count == 2;
            var near = fromFarEdge ? planned[1].Cuts[0].EndPoint : planned[0].Pierce;
            var edge = fromFarEdge ? planned[0].Pierce : planned[0].Cuts[0].EndPoint;
            var beyond = planned[0].Cuts[^1].EndPoint;

            Cut Expect(Cut cut, Vector pierce, (int, bool) change, params Motion[] moves) =>
                cut with { Pierce = pierce, Moves = Moves(pierce, moves), HeadLocks = [change] };

            var unlocked = near.DistanceTo(edge) - lockDistance;
            if (unlocked <= OpenNest.Math.Tolerance.Epsilon)
                return [Expect(cuts[0] with { Raised = cuts[0].Raised || fromFarEdge }, near, (0, true), new LinearMove(beyond))];

            var lockPoint = near + (beyond - near) * (unlocked / near.DistanceTo(beyond));
            return fromFarEdge
                ? [Expect(cuts[0], lockPoint, (0, true), new LinearMove(beyond)),
                    Expect(cuts[1], lockPoint, (0, false), new LinearMove(near))]
                : [Expect(cuts[0], near, (1, true), new LinearMove(lockPoint), new LinearMove(beyond))];
        }

        private Cut ExpectedCut(Part part, PostContour contour, bool raised)
        {
            var isCutOff = part.BaseDrawing?.IsCutOff == true;
            var compensation = contour.IsMark || isCutOff || contour.IsCommonLine ? PostedCompensation.None
                : contour.Kerf == KerfType.Right ? PostedCompensation.Right
                : PostedCompensation.Left;

            // A mark is etched from where its lead-in ends.
            var pierce = contour.IsMark ? CIFiberContourSize.StartOf(contour) : contour.Pierce;
            var motions = new List<Motion>();
            if (!contour.IsMark)
            {
                if (contour.LeadIn != null)
                    motions.Add(contour.LeadIn);
                motions.AddRange(contour.LeadInExtra);
            }
            var withoutLockedCuts = isCutOff && !_config.HasHeadHeightLockCodes();
            motions.AddRange(withoutLockedCuts ? contour.UnlockedCuts() : contour.Cuts);

            return new Cut(part.BaseDrawing?.Name ?? "", pierce, compensation, raised,
                Moves(pierce, motions), [])
            {
                Part = part,
                IsMark = contour.IsMark,
                KeepsFullLift = CIFiberShortTravels.KeepsFullLift(part, contour),
            };
        }

        // ----- what the program cuts -----

        private List<Cut> ReadCuts(PostedSheet sheet) =>
            WithMotion(sheet.Parts.SelectMany(part => part.Cuts.Select(cut =>
                new Cut(part.Name, cut.Pierce, cut.Compensation, cut.RaisedBefore, Moves(cut.Pierce, cut.Moves),
                    cut.HeadLocks)
                { LiftAfter = cut.LiftAfter })));

        // ----- motion -----

        private static List<Move> Moves(Vector start, IEnumerable<Motion> motions)
        {
            var moves = new List<Move>();
            foreach (var motion in motions)
            {
                moves.Add(new Move(motion, Length(start, motion)));
                start = motion.EndPoint;
            }
            return moves;
        }

        private static double Length(Vector start, Motion motion)
        {
            if (motion is not ArcMove arc)
                return start.DistanceTo(motion.EndPoint);

            return arc.CenterPoint.DistanceTo(start) * arc.SweepFrom(start);
        }

        private static List<Cut> WithMotion(IEnumerable<Cut> cuts) => cuts.Where(cut => cut.Moves.Count > 0).ToList();

        private bool Near(Vector a, Vector b) => a.DistanceTo(b) <= _pointTolerance;

        private static bool Same(double a, double b, double tolerance) => System.Math.Abs(a - b) <= tolerance;

        private static string Text(Vector point) => $"({point.X:0.####}, {point.Y:0.####})";

        private static InvalidOperationException Refusal(
            string difference, Exception cause = null) =>
            new("The Cincinnati CI Fiber program was not written: read back, it does not cut what the nest holds: "
                + $"{difference}. Check the macros and codes in the post settings; "
                + "if they are right, this is a fault in the post.",
                cause);
    }
}
