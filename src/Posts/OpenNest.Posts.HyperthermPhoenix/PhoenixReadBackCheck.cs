using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using static OpenNest.Posts.HyperthermPhoenix.PhoenixFormatter;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Compares a finished program, read back by <see cref="PhoenixProgramReader"/>, with the plate
    /// it was posted from, so a program that would cut something else is refused before it is
    /// written. What the plate should cut, and which side of each cut the part is on, is worked out
    /// here from its contours, not taken from the writer. It does not check the process values,
    /// feeds or retracts.
    /// </summary>
    internal static class PhoenixReadBackCheck
    {
        private const double SamePoint = 1e-6;
        private const double ClosedGap = 0.001;

        // An arc's ends and center each move by up to .0007 when rounded to 3 decimals.
        private const double LengthTolerance = 0.01;

        // Longer than any arc whose direction rounding can lose, which is posted as a line.
        private const double SliverLength = 0.003;

        private sealed record ExpectedCut(string PartName, bool IsMark, Vector Pierce, KerfType Compensation,
            IReadOnlyList<ExpectedMove> Moves);

        private sealed record ExpectedMove(Motion Motion, Vector Start, bool HeadLocked);

        /// <summary>Refuses <paramref name="program"/> unless it cuts <paramref name="plate"/>.</summary>
        public static void EnsureMatches(Plate plate, string program, string plateName)
        {
            List<PhoenixReadCut> read;
            try
            {
                read = PhoenixProgramReader.Read(program);
            }
            catch (FormatException ex)
            {
                throw Refusal($"{plateName}, {ex.Message}");
            }

            var expected = ExpectedCuts(plate);
            for (var i = 0; i < System.Math.Min(expected.Count, read.Count); i++)
                if (Difference(expected[i], read[i]) is { } difference)
                    throw Refusal($"{plateName}, cut {i + 1} (part \"{expected[i].PartName}\", line {read[i].Line}) {difference}");

            if (expected.Count != read.Count)
                throw Refusal($"{plateName} has {read.Count} cuts and marks, not {expected.Count}");
        }

        // ----- comparing -----

        /// <summary>How the program's cut differs from the plate's, or null when it does not.</summary>
        private static string Difference(ExpectedCut expected, PhoenixReadCut read)
        {
            if (expected.IsMark != read.IsMark)
                return expected.IsMark ? "cuts an etch mark" : "etches a cut";
            if (!Same(Rounded(expected.Pierce), read.Pierce))
                return $"pierces at {Text(read.Pierce)}, not {Text(expected.Pierce)}";
            if (expected.Compensation != read.Compensation)
                return $"has compensation {read.Compensation}, not {expected.Compensation}";

            var position = read.Pierce;
            var next = 0;
            foreach (var move in expected.Moves)
            {
                var used = MovesFor(move, position, read.Moves, next);
                if (used == null)
                    return $"does not follow the part to {Text(move.Motion.EndPoint)}";
                if (move.HeadLocked && read.Moves.Skip(next).Take(used.Value).Any(m => m.HeightOn))
                    return "runs past the plate's edge with height control on";
                next += used.Value;
                position = Rounded(move.Motion.EndPoint);
            }
            return next == read.Moves.Count ? null : "has moves the part does not";
        }

        /// <summary>
        /// How many of the program's moves from <paramref name="next"/> make this move: none when it
        /// rounds to no motion, four for a full circle. Null when they do not make it.
        /// </summary>
        private static int? MovesFor(ExpectedMove move, Vector position, IReadOnlyList<PhoenixReadMove> read, int next)
        {
            var end = Rounded(move.Motion.EndPoint);
            var arc = move.Motion as ArcMove;
            var sweep = arc?.SweepFrom(move.Start) ?? 0;
            if (Same(end, position) && sweep <= System.Math.PI)
                return 0;
            if (next >= read.Count)
                return null;

            var length = arc == null ? 0 : sweep * arc.CenterPoint.DistanceTo(move.Start);
            if (read[next].Motion is not ArcMove)
                return Same(read[next].Motion.EndPoint, end) && length <= SliverLength ? 1 : null;
            return arc == null ? null : ArcsFor(arc, move.Start, length, position, end, read, next);
        }

        private static int? ArcsFor(ArcMove arc, Vector start, double length, Vector position, Vector end,
            IReadOnlyList<PhoenixReadMove> read, int next)
        {
            const int QuarterArcs = 4;
            var total = 0.0;
            for (var count = 1; count <= QuarterArcs && next + count <= read.Count; count++)
            {
                if (read[next + count - 1].Motion is not ArcMove posted
                    || posted.Rotation != arc.Rotation
                    || !Same(posted.CenterPoint, Rounded(arc.CenterPoint))
                    || count == 1 && Same(posted.EndPoint, end) && !arc.SurvivesRounding(start, posted, position))
                    return null;

                total += posted.CenterPoint.DistanceTo(position) * posted.SweepFrom(position);
                position = posted.EndPoint;
                if (Same(position, end) && System.Math.Abs(total - length) <= LengthTolerance)
                    return count;
            }
            return null;
        }

        // ----- what the plate should cut -----

        /// <summary>The plate's cuts in posting order: every part's marks, then every part's cuts.</summary>
        private static List<ExpectedCut> ExpectedCuts(Plate plate)
        {
            var cuts = plate.CutParts.SelectMany(PartCuts).ToList();
            return cuts.Where(cut => cut.IsMark).Concat(cuts.Where(cut => !cut.IsMark)).ToList();
        }

        private static IEnumerable<ExpectedCut> PartCuts(Part part)
        {
            var name = part.BaseDrawing?.Name ?? "";
            var contours = PostContours.Extract(part);
            var whole = part.BaseDrawing?.IsCutOff == true ? new List<PostContour>() : WholeContours(part, contours);
            foreach (var contour in contours)
            {
                var source = whole.FirstOrDefault(w => ReferenceEquals(w, contour) || SharesAMove(w, contour));
                var closed = source != null && IsClosed(source);
                var cutsMaterial = contour.Cuts.Any(m => !IsLeadOut(m));
                // After a tab on the closing edge, the lead-out alone cuts nothing of the part.
                if (closed && !cutsMaterial && contour.LeadIn == null)
                    continue;

                var compensation = closed && cutsMaterial ? source.Kerf : KerfType.None;
                yield return new ExpectedCut(name, contour.IsMark, contour.Pierce, compensation, Moves(contour));
            }
        }

        /// <summary>
        /// The part's contours with their tabs filled in, so each has its real outline, winding and
        /// role. Contours with nothing left to cut are not among them.
        /// </summary>
        private static List<PostContour> WholeContours(Part part, List<PostContour> posted)
        {
            var program = DisplayPerimeterTail.ForPosting(part.Program, DisplayPerimeterTail.PartName(part));
            if (!HasSuppressedMoves(program))
                return posted;

            var filled = PostContours.Flatten(WithoutTabs(program), part.Location)
                .Where(contour => posted.Any(p => SharesAMove(contour, p)))
                .ToList();
            PostContours.Classify(filled, DisplayPerimeterTail.HasTail(part.Program));
            return filled;
        }

        private static bool HasSuppressedMoves(Program program) =>
            program.Codes.Any(code => code is Motion { Suppressed: true }
                || code is SubProgramCall { Program: { } sub } && HasSuppressedMoves(sub));

        private static Program WithoutTabs(Program program)
        {
            var copy = (Program)program.Clone();
            FillTabs(copy);
            return copy;
        }

        private static void FillTabs(Program program)
        {
            foreach (var code in program.Codes)
            {
                if (code is Motion motion)
                    motion.Suppressed = false;
                else if (code is SubProgramCall { Program: { } sub })
                    FillTabs(sub);
            }
        }

        /// <summary>Whether a tabbed piece came from this whole contour.</summary>
        private static bool SharesAMove(PostContour whole, PostContour piece)
        {
            var moves = Moves(whole);
            return Moves(piece).Any(p => moves.Any(w =>
                w.Motion.GetType() == p.Motion.GetType()
                && Same(w.Start, p.Start)
                && Same(w.Motion.EndPoint, p.Motion.EndPoint)));
        }

        private static bool IsClosed(PostContour contour)
        {
            var start = contour.LeadInExtra.LastOrDefault()?.EndPoint ?? contour.LeadIn?.EndPoint ?? contour.Pierce;
            return contour.Cuts.Any(m => !IsLeadOut(m) && m.EndPoint.DistanceTo(start) <= ClosedGap);
        }

        private static bool IsLeadOut(Motion motion) =>
            motion is LinearMove { Layer: LayerType.Leadout } or ArcMove { Layer: LayerType.Leadout };

        private static List<ExpectedMove> Moves(PostContour contour)
        {
            var moves = new List<ExpectedMove>();
            var start = contour.Pierce;
            void Add(Motion motion, bool headLocked)
            {
                moves.Add(new ExpectedMove(motion, start, headLocked));
                start = motion.EndPoint;
            }

            if (contour.LeadIn != null)
                Add(contour.LeadIn, false);
            foreach (var motion in contour.LeadInExtra)
                Add(motion, false);
            for (var i = 0; i < contour.Cuts.Count; i++)
                Add(contour.Cuts[i], contour.HeadLocks.LastOrDefault(change => change.Before <= i).Lock);
            return moves;
        }

        // ----- points -----

        private static Vector Rounded(Vector point) => new(Round(point.X), Round(point.Y));

        private static bool Same(Vector a, Vector b) => a.DistanceTo(b) <= SamePoint;

        private static string Text(Vector point) => $"({point.X:0.###}, {point.Y:0.###})";

        private static InvalidOperationException Refusal(string difference) =>
            new($"The {PhoenixProgramWriter.PostName} program was not written: read back, it does not cut what the "
                + $"nest holds: {difference}. Check the values in the post settings; if they are right, this is a "
                + "fault in the post.");
    }
}
