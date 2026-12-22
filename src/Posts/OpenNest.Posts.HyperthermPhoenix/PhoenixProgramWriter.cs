using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using static OpenNest.Posts.HyperthermPhoenix.PhoenixFormatter;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Writes one plate as a Phoenix program: comment header, incremental G91 motion from the
    /// plate origin, and the full process block before every contour. Positions are rounded to
    /// 3 decimals before differencing, so the incremental moves never drift.
    /// </summary>
    internal sealed class PhoenixProgramWriter
    {
        public const string PostName = "Hypertherm Phoenix";

        private readonly PhoenixPostConfig _config;
        // The rounded position the control is at, and the unrounded point it stands for.
        private Vector _position;
        private Vector _source;
        private int _contourNumber;
        private bool _previousWasHole;

        public PhoenixProgramWriter(PhoenixPostConfig config)
        {
            _config = config;
        }

        /// <summary>The plates that get a program: those with parts to cut.</summary>
        public static IReadOnlyList<Plate> PostedPlates(Nest nest) =>
            nest.Plates.Where(p => p.CutParts.Any()).ToList();

        /// <summary>
        /// The nest's process; refuses what this post cannot write, before any output exists.
        /// </summary>
        public PhoenixProcess Validate(Nest nest)
        {
            if (nest.Units == Units.Millimeters)
                throw new InvalidOperationException(
                    "The Hypertherm Phoenix post writes inch programs only; this nest is in "
                        + "millimeters."
                );
            if (PostedPlates(nest).Count == 0)
                throw new InvalidOperationException("The nest has no parts to cut.");

            DisplayPerimeterTail.EnsurePostable(nest);
            // Checks the markers are well formed; this post has no raise code to write for them.
            HeadRaise.EnsurePostable(nest, true, PostName);
            EnsureNoHeadRaise(nest);
            // Shared cuts and remainders need per-contour handling this post does not write.
            CommonLineCuts.EnsurePostable(nest, new PhoenixPostProcessor(_config));

            var material = nest.Material?.Name ?? "";
            var process = _config.Find(material, nest.Thickness)
                ?? throw new InvalidOperationException(
                    $"No Hypertherm Phoenix process for {Describe(material)} at "
                        + $"{nest.Thickness.ToString("0.####", CultureInfo.InvariantCulture)} in. "
                        + "Add a process for this material and thickness to the Hypertherm "
                        + "Phoenix post's process table in the post settings."
                );
            var hasMarks = PostedPlates(nest)
                .SelectMany(p => p.CutParts)
                .SelectMany(PartCuts)
                .Any(c => c.Contour.IsMark);
            PhoenixProcessCheck.EnsurePostable(process, _config, hasMarks);
            return process;
        }

        /// <summary>
        /// Refuses a rapid Plan Cutting marked to raise the head: the control's programs have no
        /// head raise, so the message names what made the mark and the setting that avoids it.
        /// </summary>
        private static void EnsureNoHeadRaise(Nest nest)
        {
            foreach (var part in nest.Plates.SelectMany(p => p.CutParts))
            {
                var codes = part?.Program?.Codes;
                if (codes == null || !codes.Any(HeadRaise.IsMarker))
                    continue;

                var name = DisplayPerimeterTail.PartName(part);
                if (codes.Any(HeadRaise.IsSafetyMarker))
                    throw new InvalidOperationException(
                        $"{name} has rapids Plan Cutting marked for the safety head raise "
                            + "(longer than \"Safety raise rapids over:\"), but the "
                            + $"{PostName} post cannot raise the head. In Plan Cutting, click "
                            + "Leads & Tabs\u2026, set \"Safety raise rapids over:\" under Head "
                            + "raise to 0, then Replan and Apply."
                    );
                throw new InvalidOperationException(
                    $"{name} has a rapid Plan Cutting marked to raise the head over parts "
                        + $"already cut, but the {PostName} post cannot raise the head. In Plan "
                        + "Cutting, clear \"Keep current part order\" and Replan so the rapids "
                        + "avoid cut parts, then Apply."
                );
            }
        }

        private static string Describe(string material) =>
            string.IsNullOrWhiteSpace(material) ? "a nest with no material" : $"'{material}'";

        public void Write(Nest nest, Plate plate, PhoenixProcess process, DateTime date,
            TextWriter w)
        {
            _position = Vector.Zero;
            _source = Vector.Zero;
            _contourNumber = 0;
            _previousWasHole = false;

            WriteHeader(nest, plate, process, date, w);
            var contours = plate.CutParts.SelectMany(PartCuts).ToList();
            var marks = contours.Select(c => c.Contour).Where(c => c.IsMark).ToList();
            if (marks.Count > 0)
            {
                WriteStation(process, w);
                Line(w, "M36T1 (Select Plasma Process)");
                Line(w, "M37T1 (Activate Plasma 1)");
                foreach (var mark in marks)
                    WriteMark(mark, w);
                Line(w, "G40");
            }

            var cuts = contours.Where(c => !c.Contour.IsMark).ToList();
            var retracts = process.RetractToTransferHeight
                ? PhoenixRetractPlanner.Plan(
                    cuts.Select(CutPath).ToList())
                : new bool[cuts.Count];
            for (var i = 0; i < cuts.Count; i++)
                WriteContour(cuts[i], process, retracts[i], w);

            Line(w, "M19");
            Line(w, "M50");
            Line(w, "M02");
        }

        private static void WriteHeader(Nest nest, Plate plate, PhoenixProcess process,
            DateTime date, TextWriter w)
        {
            Line(w, $"({Comment(nest.Name)})");
            Line(w, $"(DATE : {date.ToString("MM-dd-yy", CultureInfo.InvariantCulture)})");
            var material = Comment($"{process.MaterialName}, {process.ThicknessLabel}");
            Line(w, $"(MATERIAL = {material})");
            // The process row's thickness: the one the cut chart runs.
            Line(w, $"(THICKNESS = {Coordinate(process.Thickness)})");
            // The Y extent (width) first, as the machine's own programs write it.
            var size = $"{Size(plate.Size.Width)} X {Size(plate.Size.Length)}";
            Line(w, $"(PLATE SIZE = {size} )");
            Line(w, $"(AMPERAGE = {Value(process.Amps)})");
            Line(w, "G20");
            Line(w, "G91");
            Line(w, "M19 (Cancel All Stations)");
            Line(w, "G92X0.Y0.");
            Line(w, "M51 (HEIGHT SENSOR ON)");
        }

        /// <summary>One etch mark: marker on (M09), its moves at the mark feed, then off.</summary>
        private void WriteMark(PostContour mark, TextWriter w)
        {
            Line(w, $"G00{Delta(mark.Pierce)}");
            Line(w, $"F{Feed(_config.MarkFeed)}");
            Line(w, "M09");
            foreach (var motion in LeadIns(mark).Concat(mark.Cuts))
                WriteMotion(motion, w);
            Line(w, "M10");
        }

        /// <summary>
        /// One cut, always ended by <c>M08</c> (<c>M08 RT</c> when <paramref name="retract"/>
        /// allows it) / <c>G40</c>. Cut-offs and other open cuts get no feed words and never
        /// <c>M08 RT</c>: the control runs them at its cut-chart feed, as the machine's own
        /// programs do.
        /// </summary>
        private void WriteContour(Cut cut, PhoenixProcess process, bool retract, TextWriter w)
        {
            var (contour, cutOff, role) = cut;
            _contourNumber++;
            // An open cut has no inside: no compensation and never a hole, whatever side the
            // contour's kerf names (an open contour has no winding to choose one from). A piece
            // a tab split from a closed contour keeps that contour's side and role.
            var open = cut.IsOpen;
            var compensation = open ? null : CompensationCode(role?.Kerf ?? contour.Kerf);
            var isHole = compensation != null && !(role?.IsPerimeter ?? contour.IsPerimeter);
            var external = !isHole && !open && !cutOff;

            // A hole may switch to the True Hole process; its feed follows its size class.
            var posted = process;
            var holeFeed = 0.0;
            if (isHole && role?.Size is { } pieceSize)
            {
                // A tabbed hole's piece is never a True Hole; its feed follows the whole hole.
                holeFeed = process.InternalFeedFor(pieceSize);
            }
            else if (isHole)
            {
                var (isCircle, size) = HoleSize(contour);
                posted = process.ForHole(isCircle, size);
                holeFeed = posted == process ? process.InternalFeedFor(size) : posted.InternalFeed;
            }
            var feeds = posted.WriteFeeds;
            var holeFeeds = feeds && posted.WriteHoleFeeds;

            Line(w, $"G00{Delta(contour.Pierce)}");
            // A hole after a hole: the height sensor is turned off before the process block too.
            if (isHole && _previousWasHole)
                Line(w, "M50 (HS OFF)");
            _previousWasHole = isHole;
            WriteProcess(posted, w);
            if (compensation != null)
                Line(w, compensation);
            Line(w, "M07");
            if (isHole)
            {
                Line(w, "M50 (HS OFF)");
                if (posted.FreezeHoles)
                    Line(w, "M50 N");
            }

            var externalFeed = external && feeds;
            var leadIns = LeadIns(contour).ToList();
            if (externalFeed && leadIns.Count > 0)
                Line(w, $"F{Feed(process.ExternalFeed)} (External Lead-in Feedrate)");
            foreach (var motion in leadIns)
                WriteMotion(motion, w);

            // A hole's feed comes after its lead-in, as production writes it.
            if (isHole && holeFeeds)
                Line(w, $"F{Feed(holeFeed)} (Contour {_contourNumber} Internal Feedrate)");

            if (externalFeed)
            {
                var feed = Feed(process.ExternalFeed);
                Line(w, $"F{feed} (Contour {_contourNumber} External Feedrate)");
            }

            // Early Off and Head Freeze go where the path returns to the contour's start, ahead
            // of any overcut and the lead-out. An Early Off of 0 is off.
            var closed = ClosingIndex(contour);
            var freeze = (isHole || external) && feeds && closed < contour.Cuts.Count;
            var earlyOff = System.Math.Abs(posted.EarlyOff ?? 0);
            for (var i = 0; i <= contour.Cuts.Count; i++)
            {
                if (i == closed)
                {
                    if (isHole && feeds && Round(earlyOff) > 0)
                        Line(w, $"M50 H-{Value(earlyOff)} (Early Off)");
                    if (freeze)
                        Line(w, "M50 (Head Freeze External)");
                }
                // A cut-off's overcut past the plate edge runs with the head height frozen.
                foreach (var (_, locks) in contour.HeadLocks.Where(change => change.Before == i))
                    Line(w, locks ? "M50 N" : "M51(FREEZE OFF)");
                if (i == contour.Cuts.Count)
                    break;
                WriteMotion(contour.Cuts[i], w);
            }

            Line(w, retract && !open && !cutOff ? "M08 RT" : "M08");
            Line(w, "G40");
            if (isHole && posted.FreezeHoles)
                Line(w, "M51(FREEZE OFF)");
            if (isHole)
                Line(w, "M51 (HS ON)");
        }

        /// <summary>The cut as the retract planner sees it: pierce, end, flattened path.</summary>
        private static PhoenixCutPath CutPath(Cut cut)
        {
            var contour = cut.Contour;
            var path = Flatten(contour.Pierce, LeadIns(contour).Concat(contour.Cuts)).ToList();
            return new PhoenixCutPath(contour.Pierce, path[path.Count - 1], path, cut.CutOff,
                cut.IsOpen);
        }

        /// <summary>
        /// The side and role a contour is posted with when they differ from Core's: a piece a
        /// tab split from a closed contour, or a closed contour that a tabbed outline outranks
        /// as the perimeter. <see cref="Size"/> is the whole hole's size for a tabbed hole piece.
        /// </summary>
        private sealed record Role(KerfType Kerf, bool IsPerimeter, double? Size);

        private sealed record Cut(PostContour Contour, bool CutOff, Role Role)
        {
            /// <summary>An open cut: not closed and not a piece of a closed contour.</summary>
            public bool IsOpen => Role == null && PhoenixProgramWriter.IsOpen(Contour);
        }

        private static IEnumerable<Cut> PartCuts(Part part)
        {
            var contours = PostContours.Extract(part);
            var cutOff = part.BaseDrawing?.IsCutOff == true;
            var roles = cutOff ? new Dictionary<PostContour, Role>() : TabRoles(part, contours);
            return contours.Select(c => new Cut(c, cutOff, roles.GetValueOrDefault(c)));
        }

        /// <summary>
        /// Roles for the pieces tabs split the part's closed contours into. Pieces run in
        /// program order: each ends where a tab (a run of suppressed moves) starts and the next
        /// is pierced, with no lead-in, where that tab ends; a run whose last piece ends at the
        /// first piece's start is one closed contour. Its winding gives every piece the side, and
        /// it is the perimeter when it is the largest closed contour of the part (a closed
        /// contour Core took for the perimeter is then a hole).
        /// </summary>
        private static Dictionary<PostContour, Role> TabRoles(Part part,
            List<PostContour> contours)
        {
            var roles = new Dictionary<PostContour, Role>();
            var (stops, resumes) = TabGaps(part);
            if (resumes.Count == 0)
                return roles;

            static bool Near(List<Vector> points, Vector v) =>
                points.Any(p => p.DistanceTo(v) <= 0.001);

            var runs = new List<List<PostContour>>();
            List<PostContour> run = null;
            foreach (var contour in contours.Where(c => !c.IsMark && c.Kerf != KerfType.None))
            {
                var resumed = run != null && contour.LeadIn == null
                    && Near(resumes, contour.Pierce);
                if (!resumed)
                {
                    run = new List<PostContour>();
                    runs.Add(run);
                }
                run.Add(contour);
                if (!Near(stops, ContourEnd(contour)))
                    run = null;
            }

            var loops = runs
                .Where(r => r.Count > 1
                    && ContourStart(r[0]).DistanceTo(ContourEnd(r[^1])) <= 0.001)
                .Select(r => (Pieces: r, Points: r.SelectMany(LoopPoints).ToList()))
                .Where(l => System.Math.Abs(SignedArea(l.Points)) > 1e-9)
                .ToList();
            if (loops.Count == 0)
                return roles;

            var closedAreas = contours
                .Where(c => !c.IsMark && c.Kerf != KerfType.None && !IsOpen(c))
                .Select(c => BoxArea(LoopPoints(c).ToList()));
            var largest = loops.Select(l => BoxArea(l.Points)).Concat(closedAreas).Max();
            var outline = false;
            foreach (var (pieces, points) in loops)
            {
                var perimeter = BoxArea(points) >= largest;
                outline |= perimeter;
                var clockwise = SignedArea(points) < 0;
                var kerf = clockwise == perimeter ? KerfType.Left : KerfType.Right;
                var width = points.Max(p => p.X) - points.Min(p => p.X);
                var height = points.Max(p => p.Y) - points.Min(p => p.Y);
                var size = perimeter ? (double?)null : System.Math.Max(width, height);
                foreach (var piece in pieces)
                    roles[piece] = new Role(kerf, perimeter, size);
            }

            if (outline)
            {
                foreach (var contour in contours.Where(c => c.IsPerimeter && !roles.ContainsKey(c)
                    && !IsOpen(c)))
                {
                    var flipped = contour.Kerf == KerfType.Left ? KerfType.Right : KerfType.Left;
                    roles[contour] = new Role(flipped, false, null);
                }
            }
            return roles;
        }

        /// <summary>
        /// Where each tab of the part starts and ends: the position before a run of suppressed
        /// moves and the end of the run, when a cut (not a rapid) follows it; sheet coordinates.
        /// </summary>
        private static (List<Vector> Stops, List<Vector> Resumes) TabGaps(Part part)
        {
            var stops = new List<Vector>();
            var resumes = new List<Vector>();
            var program = part.Program;
            if (program == null)
                return (stops, resumes);
            var codes = program.Codes;
            if (program.Mode == Mode.Incremental)
            {
                var clone = (Program)program.Clone();
                clone.Mode = Mode.Absolute;
                codes = clone.Codes;
            }

            var position = Vector.Zero;
            var inTab = false;
            foreach (var code in codes)
            {
                if (code is SubProgramCall)
                {
                    inTab = false;
                    continue;
                }
                if (code is not Motion motion)
                    continue;
                if (motion.Suppressed)
                {
                    if (!inTab)
                        stops.Add(position + part.Location);
                    inTab = true;
                }
                else if (inTab)
                {
                    if (motion is not RapidMove)
                        resumes.Add(position + part.Location);
                    inTab = false;
                }
                position = motion.EndPoint;
            }
            return (stops, resumes);
        }

        /// <summary>Where the contour's cut path starts: the lead-in end, or the pierce.</summary>
        private static Vector ContourStart(PostContour contour) =>
            LeadIns(contour).LastOrDefault()?.EndPoint ?? contour.Pierce;

        /// <summary>Where the contour's cut path ends, its lead-out aside.</summary>
        private static Vector ContourEnd(PostContour contour) =>
            contour.Cuts.LastOrDefault(m => LayerOf(m) != LayerType.Leadout)?.EndPoint
            ?? ContourStart(contour);

        /// <summary>The points of the contour's cut path, lead-in and lead-out aside.</summary>
        private static IEnumerable<Vector> LoopPoints(PostContour contour) =>
            Flatten(ContourStart(contour),
                contour.Cuts.Where(m => LayerOf(m) != LayerType.Leadout));

        private static double SignedArea(List<Vector> points)
        {
            var sum = 0.0;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                sum += a.X * b.Y - b.X * a.Y;
            }
            return sum / 2;
        }

        private static double BoxArea(List<Vector> points) =>
            (points.Max(p => p.X) - points.Min(p => p.X))
            * (points.Max(p => p.Y) - points.Min(p => p.Y));

        /// <summary>
        /// The index of the move after the one that first returns the path to the contour's
        /// start (an overcut or the lead-out follows it); for a path that never returns, the
        /// first lead-out move, or the move count.
        /// </summary>
        private static int ClosingIndex(PostContour contour)
        {
            var start = ContourStart(contour);
            for (var i = 0; i < contour.Cuts.Count; i++)
            {
                if (LayerOf(contour.Cuts[i]) == LayerType.Leadout)
                    return i;
                if (contour.Cuts[i].EndPoint.DistanceTo(start) <= 0.001)
                    return i + 1;
            }
            return contour.Cuts.Count;
        }

        /// <summary>
        /// Whether the hole is a full circle (one centre, 360 degrees, lead-in and lead-out
        /// aside) and its size: the diameter for a circle, else the larger side of its bounds.
        /// </summary>
        private static (bool IsCircle, double Size) HoleSize(PostContour contour)
        {
            var start = LeadIns(contour).LastOrDefault()?.EndPoint ?? contour.Pierce;
            var moves = contour.Cuts.Where(m => LayerOf(m) != LayerType.Leadout).ToList();
            if (moves.Count > 0 && moves.All(m => m is ArcMove))
            {
                var center = ((ArcMove)moves[0]).CenterPoint;
                var from = start;
                var sweep = 0.0;
                foreach (ArcMove arc in moves)
                {
                    if (arc.CenterPoint.DistanceTo(center) > 0.001)
                    {
                        sweep = double.NaN;
                        break;
                    }
                    sweep += Sweep(from, arc);
                    from = arc.EndPoint;
                }
                if (System.Math.Abs(sweep - 2 * System.Math.PI) <= 1e-3)
                    return (true, 2 * start.DistanceTo(center));
            }

            var points = Flatten(start, moves).ToList();
            var width = points.Max(p => p.X) - points.Min(p => p.X);
            var height = points.Max(p => p.Y) - points.Min(p => p.Y);
            return (false, System.Math.Max(width, height));
        }

        private const double ChordAngle = System.Math.PI / 18;

        /// <summary>
        /// The points a run of moves passes from <paramref name="start"/>, arcs sampled every
        /// 10 degrees at most.
        /// </summary>
        private static IEnumerable<Vector> Flatten(Vector start, IEnumerable<Motion> moves)
        {
            yield return start;
            var from = start;
            foreach (var motion in moves)
            {
                if (motion is ArcMove arc)
                {
                    var sweep = Sweep(from, arc);
                    var steps = System.Math.Max(1, (int)System.Math.Ceiling(sweep / ChordAngle));
                    var radius = from.DistanceTo(arc.CenterPoint);
                    var offset = from - arc.CenterPoint;
                    var angle = OpenNest.Math.PortableMath.Atan2(offset.Y, offset.X);
                    var turn = arc.Rotation == RotationType.CW ? -sweep : sweep;
                    for (var k = 1; k < steps; k++)
                    {
                        var a = angle + turn * k / steps;
                        yield return arc.CenterPoint + new Vector(
                            radius * OpenNest.Math.PortableMath.Cos(a),
                            radius * OpenNest.Math.PortableMath.Sin(a));
                    }
                }
                yield return motion.EndPoint;
                from = motion.EndPoint;
            }
        }

        /// <summary>
        /// True when the contour's cut path (lead-in and lead-out excluded) never returns to
        /// where it starts, within the 0.001 in the program resolves.
        /// </summary>
        private static bool IsOpen(PostContour contour)
        {
            var start = LeadIns(contour).LastOrDefault()?.EndPoint ?? contour.Pierce;
            return !contour.Cuts
                .Where(m => LayerOf(m) != LayerType.Leadout)
                .Any(m => m.EndPoint.DistanceTo(start) <= 0.001);
        }

        private static LayerType LayerOf(Motion motion) =>
            motion switch
            {
                LinearMove line => line.Layer,
                ArcMove arc => arc.Layer,
                _ => LayerType.Cut,
            };

        private static IEnumerable<Motion> LeadIns(PostContour contour)
        {
            if (contour.LeadIn != null)
                yield return contour.LeadIn;
            foreach (var motion in contour.LeadInExtra)
                yield return motion;
        }

        // G41 leaves the product right of travel, G42 left of it; open cuts have no side.
        private static string CompensationCode(KerfType kerf) =>
            kerf switch
            {
                KerfType.Left => "G41",
                KerfType.Right => "G42",
                _ => null,
            };

        private static void WriteProcess(PhoenixProcess process, TextWriter w)
        {
            WriteStation(process, w);
            Line(w, $"G59 V600 F{Value(process.ArcVoltage)}");
            Line(w, $"G59 V601 F{Value(process.PierceTime)}");
            Line(w, $"G59 V602 F{Value(process.PierceHeightPercent)}");
            Line(w, $"G59 V603 F{Value(process.CutHeight)}");
            Line(w, $"G59 V604 F{Value(process.TransferHeightPercent)}");
        }

        /// <summary>The process selection V502-V507 and the G43 kerf.</summary>
        private static void WriteStation(PhoenixProcess process, TextWriter w)
        {
            Line(w, "G59 V502 F34");
            Line(w, $"G59 V503 F{process.MaterialCode}");
            Line(w, $"G59 V504 F{Value(process.Amps)}");
            Line(w, $"G59 V505 F{Value(process.GasCode)}");
            Line(w, "G59 V506 F1");
            Line(w, $"G59 V507 F{Value(process.ThicknessCode)}");
            Line(w, $"G43X{Value(process.Kerf)} (Kerf)");
        }

        private void WriteMotion(Motion motion, TextWriter w)
        {
            if (motion is ArcMove arc)
            {
                WriteArc(arc, w);
                return;
            }

            // A move that rounds to no motion is dropped; the next delta still starts from
            // the rounded position, so nothing drifts.
            if (Rounded(motion.EndPoint) == _position)
            {
                _source = motion.EndPoint;
                return;
            }
            var code = motion is RapidMove ? "G00" : "G01";
            Line(w, $"{code}{Delta(motion.EndPoint)}");
        }

        /// <summary>
        /// One arc block. An arc whose rounded end is its rounded start would read as a full
        /// circle on the control: a real full or near-full circle (sweep over half a turn)
        /// becomes four 90-degree blocks, and a sliver of an arc is dropped.
        /// </summary>
        private void WriteArc(ArcMove arc, TextWriter w)
        {
            var code = arc.Rotation == RotationType.CW ? "G02" : "G03";
            var start = _position;
            if (Rounded(arc.EndPoint) != start)
            {
                Line(w, $"{code}{ArcWords(arc.EndPoint, arc.CenterPoint)}");
                return;
            }
            if (Sweep(_source, arc) <= System.Math.PI)
            {
                _source = arc.EndPoint;
                return;
            }

            var radius = start - Rounded(arc.CenterPoint);
            for (var quarter = 0; quarter < 4; quarter++)
            {
                radius = arc.Rotation == RotationType.CW
                    ? new Vector(radius.Y, -radius.X)
                    : new Vector(-radius.Y, radius.X);
                var end = quarter == 3 ? arc.EndPoint : Rounded(arc.CenterPoint) + radius;
                Line(w, $"{code}{ArcWords(end, arc.CenterPoint)}");
            }
        }

        /// <summary>
        /// The angle the arc turns through from <paramref name="start"/>, in (0, 2π]; an arc
        /// ending where it starts is a full circle.
        /// </summary>
        private static double Sweep(Vector start, ArcMove arc)
        {
            if (arc.EndPoint.DistanceTo(start) <= OpenNest.Math.Tolerance.Epsilon)
                return 2 * System.Math.PI;
            var from = start - arc.CenterPoint;
            var to = arc.EndPoint - arc.CenterPoint;
            var sweep = OpenNest.Math.PortableMath.Atan2(to.Y, to.X)
                - OpenNest.Math.PortableMath.Atan2(from.Y, from.X);
            if (arc.Rotation == RotationType.CW)
                sweep = -sweep;
            while (sweep <= 0)
                sweep += 2 * System.Math.PI;
            return sweep;
        }

        private string ArcWords(Vector end, Vector center)
        {
            var offset = Rounded(center) - _position;
            var move = Delta(end);
            return $"{move}I{Coordinate(offset.X)}J{Coordinate(offset.Y)}";
        }

        /// <summary>The X/Y words from the current position to the rounded target.</summary>
        private string Delta(Vector target)
        {
            var end = Rounded(target);
            var delta = end - _position;
            _position = end;
            _source = target;
            return $"X{Coordinate(delta.X)}Y{Coordinate(delta.Y)}";
        }

        private static Vector Rounded(Vector point) => new(Round(point.X), Round(point.Y));
    }
}
