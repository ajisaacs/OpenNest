using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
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

        /// <summary>The header line naming what posted the program (<see cref="PostSource"/>); null for none.</summary>
        public string SourceComment { get; init; }
        // The rounded position the control is at, and the unrounded point it stands for.
        private Vector _position;
        private Vector _source;
        private int _contourNumber;
        private bool _previousWasHole;
        // Whether height control is on: an M50 turns it off, an M51 back on.
        private bool _heightOn;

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

            TableSize.EnsureFits(nest, _config.MaxTableX, _config.MaxTableY);
            DisplayPerimeterTail.EnsurePostable(nest);
            // Checks the markers are well formed; this post has no raise code to write for them.
            HeadRaise.EnsurePostable(nest, true, PostName);
            EnsureNoHeadRaise(nest);
            EnsureLeadFeeds(nest);
            // Shared cuts and remainders need per-contour handling this post does not write.
            CommonLineCuts.EnsurePostable(nest, new PhoenixPostProcessor(_config));

            var material = nest.Material?.Name ?? "";
            var process = _config.Find(material, nest.Thickness, nest.CutProcess);
            // Never another amperage than the one the nest asks for.
            if (process == null && _config.Find(material, nest.Thickness) != null)
                throw new InvalidOperationException(
                    $"This nest is set to cut with process {nest.CutProcess}, but the Hypertherm "
                        + $"Phoenix post's process table has no such row for {Describe(material)} "
                        + $"at {nest.Thickness.ToString("0.####", CultureInfo.InvariantCulture)} "
                        + "in. Pick a process in Nest > Edit, or add the row in the post settings."
                );
            process = process
                ?? throw new InvalidOperationException(
                    $"No Hypertherm Phoenix process for {Describe(material)} at "
                        + $"{nest.Thickness.ToString("0.####", CultureInfo.InvariantCulture)} in. "
                        + "Add a process for this material and thickness to the Hypertherm "
                        + "Phoenix post's process table in the post settings."
                );
            EnsureCommonLinesFit(nest, process);
            var hasMarks = PostedPlates(nest)
                .SelectMany(p => p.CutParts)
                .SelectMany(PartCuts)
                .Any(c => c.Contour.IsMark);
            PhoenixProcessCheck.EnsurePostable(process, _config, hasMarks);
            return process;
        }

        /// <summary>
        /// Refuses common lines placed for another kerf than the process cuts: their parts sit one
        /// kerf apart, so another amperage would cut them to the wrong size.
        /// </summary>
        private static void EnsureCommonLinesFit(Nest nest, PhoenixProcess process)
        {
            var group = nest.Plates.SelectMany(p => p.CommonLines).FirstOrDefault(g => !g.FitsKerf(process.Kerf));
            if (group == null)
                return;
            var placed = group.Kerf.ToString("0.###", CultureInfo.InvariantCulture);
            var cuts = process.Kerf.ToString("0.###", CultureInfo.InvariantCulture);
            var amps = process.Amps.ToString("0.###", CultureInfo.InvariantCulture);
            throw new InvalidOperationException(
                $"The common lines were placed for a {placed} in kerf, but the {amps} A process cuts "
                    + $"{cuts} in wide, so the parts would come out the wrong size. Pick the process they "
                    + "were placed for in Nest > Edit, or place the common lines again."
            );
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

        /// <summary>
        /// Refuses a lead whose feed % is outside 10-100 % (only a hand-edited nest holds one):
        /// the post cannot tell what feed the operator meant for it.
        /// </summary>
        private static void EnsureLeadFeeds(Nest nest)
        {
            foreach (var part in nest.Plates.SelectMany(p => p.CutParts))
            {
                var lead = AllCodes(part?.Program)
                    .Where(LeadFeed.IsLeadMove)
                    .Cast<Motion>()
                    .FirstOrDefault(m => !LeadFeed.IsValid(m.FeedPercent));
                if (lead == null)
                    continue;
                var percent = lead.FeedPercent.ToString("0.###", CultureInfo.InvariantCulture);
                throw new InvalidOperationException(
                    $"{DisplayPerimeterTail.PartName(part)} has a lead at {percent} % feed, but a "
                        + "lead's feed must be 10-100 %. In Plan Cutting, Replan and Apply to "
                        + "place its leads again."
                );
            }
        }

        private static IEnumerable<ICode> AllCodes(Program program)
        {
            if (program == null)
                yield break;
            foreach (var code in program.Codes)
            {
                if (code is SubProgramCall { Program: { } sub })
                {
                    foreach (var inner in AllCodes(sub))
                        yield return inner;
                }
                else
                    yield return code;
            }
        }

        public void Write(Nest nest, Plate plate, PhoenixProcess process, DateTime date,
            TextWriter w)
        {
            _position = Vector.Zero;
            _source = Vector.Zero;
            _contourNumber = 0;
            _previousWasHole = false;
            _heightOn = true;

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
            {
                var newPart = i == 0 || cuts[i].Part != cuts[i - 1].Part;
                WriteContour(cuts[i], process, retracts[i], newPart, w);
            }

            Line(w, "M19");
            Line(w, "M50");
            Line(w, "M02");
        }

        private void WriteHeader(Nest nest, Plate plate, PhoenixProcess process,
            DateTime date, TextWriter w)
        {
            Line(w, $"({Comment(nest.Name)})");
            Line(w, $"(DATE : {date.ToString("MM-dd-yy", CultureInfo.InvariantCulture)})");
            if (SourceComment != null)
                Line(w, $"({SourceComment})");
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
        private void WriteContour(Cut cut, PhoenixProcess process, bool retract, bool newPart,
            TextWriter w)
        {
            var (contour, cutOff, role, _) = cut;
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
            // A hole after a hole: the height sensor is turned off before the process block too,
            // always in the PEP form; M50 N only ever follows M07 (as ProNest and PEP write it).
            if (isHole && _previousWasHole)
                HeightOff("M50 (HS OFF)", w);
            _previousWasHole = isHole;
            WriteProcess(posted, w);
            if (compensation != null)
                Line(w, compensation);
            // ProNest forces an IHS on a new part's first cut (CFF [HS CODE], l.10677).
            Line(w, newPart && process.ForceIhsOnNewPart ? "M07 HS" : "M07");
            if (isHole)
            {
                // A True Hole turns height off with M50 N where the chart's Disable AHC is 2
                // (CFF [AHCOFF], l.8171-8183).
                HeightOff(posted.HoleHeightOffCode, w);
                if (posted.FreezeHoles && posted.HoleHeightOffCode != "M50 N")
                    HeightOff("M50 N", w);
            }

            var externalFeed = external && feeds;
            var leadIns = LeadIns(contour).ToList();
            // A lead held below full feed runs at that share of its contour's own cut feed: the
            // outside feed, or the hole's (size-class or True Hole) feed.
            var leadInPercent = leadIns.Count > 0 ? leadIns[0].FeedPercent : LeadFeed.Full;
            if (externalFeed && leadIns.Count > 0)
            {
                var leadFeed = Feed(LeadFeedOf(process.ExternalFeed, leadInPercent));
                Line(w, $"F{leadFeed} (External Lead-in Feedrate)");
            }
            // A hole's feed comes before its lead-in, as ProNest writes it: the lead-in runs at
            // the cut chart's Lead In Feedrate, else the profile's feed (CFF [GET FEEDRATE],
            // l.7694-7736). A True Hole with its own lead-in feed gets the hole feed after it,
            // as does a lead-in held below full feed (a True Hole's own lead-in feed wins).
            var leadInFeed = isHole && holeFeeds && leadIns.Count > 0
                ? posted.LeadInFeed ?? SlowLeadFeed(holeFeed, leadInPercent)
                : null;
            var holeFeedWord = $"F{Feed(holeFeed)} (Contour {_contourNumber} Internal Feedrate)";
            if (leadInFeed is { } leadIn)
                Line(w, $"F{Feed(leadIn)} (Internal Lead-in Feedrate)");
            else if (isHole && holeFeeds)
                Line(w, holeFeedWord);
            foreach (var motion in leadIns)
                WriteMotion(motion, w);
            if (leadInFeed != null)
                Line(w, holeFeedWord);

            if (externalFeed)
            {
                var feed = Feed(process.ExternalFeed);
                Line(w, $"F{feed} (Contour {_contourNumber} External Feedrate)");
            }

            // Early Off and Head Freeze go where the path returns to the contour's start, ahead
            // of any overcut and the lead-out. An Early Off of 0 is off.
            // A tab piece short of the contour's end gets neither.
            var closed = role == null ? ClosingIndex(contour, ContourStart(contour))
                : role.Last ? ClosingIndex(contour, role.LoopStart ?? ContourStart(contour))
                : -1;
            var freeze = (isHole || external) && feeds && closed >= 0
                && closed < contour.Cuts.Count;
            var earlyOff = System.Math.Abs(posted.EarlyOff ?? 0);
            // A lead-out held below full feed gets its own feed word before its first move.
            var leadOut = -1;
            for (var i = 0; i < contour.Cuts.Count && leadOut < 0; i++)
            {
                if (LayerOf(contour.Cuts[i]) == LayerType.Leadout)
                    leadOut = i;
            }
            var cutFeed = externalFeed ? process.ExternalFeed
                : isHole && holeFeeds ? holeFeed
                : (double?)null;
            var leadOutFeed = cutFeed is { } contourFeed && leadOut >= 0
                ? SlowLeadFeed(contourFeed, contour.Cuts[leadOut].FeedPercent)
                : null;
            for (var i = 0; i <= contour.Cuts.Count; i++)
            {
                if (i == closed)
                {
                    if (isHole && feeds && Round(earlyOff) > 0)
                        HeightOff($"M50 H-{Value(earlyOff)} (Early Off)", w);
                    if (freeze)
                        HeightOff("M50 (Head Freeze External)", w);
                }
                // A cut-off's overcut past the plate edge runs with the head height frozen.
                foreach (var (_, locks) in contour.HeadLocks.Where(change => change.Before == i))
                {
                    if (locks)
                        HeightOff("M50 N", w);
                    else
                        HeightOn("M51(FREEZE OFF)", w);
                }
                if (i == contour.Cuts.Count)
                    break;
                if (i == leadOut && leadOutFeed is { } slow)
                    Line(w, $"F{Feed(slow)} (Lead-out Feedrate)");
                WriteMotion(contour.Cuts[i], w);
            }

            Line(w, retract && !open && !cutOff ? "M08 RT" : "M08");
            Line(w, "G40");
            // A cut that turned height control off turns it back on after its M08 / G40, once,
            // as ProNest's post does (CFF torch off, kerf off, then [FORCE AHCON]: l.10897-10908,
            // l.8157-8168). A head-locked cut-off already did, after its locked stretch.
            if (isHole && posted.FreezeHoles)
                HeightOn("M51(FREEZE OFF)", w);
            HeightOn("M51 (HS ON)", w);
            // A slow lead-out leaves its feed active; put the cut's feed back so a later cut that
            // writes no feed word (cut-off, open cut, hole without feed words) never runs slow.
            if (leadOutFeed != null && cutFeed is { } restore)
                Line(w, $"F{Feed(restore)} (Restore Feedrate)");
        }

        /// <summary>The feed a lead held at <paramref name="percent"/> runs at.</summary>
        private static double LeadFeedOf(double cutFeed, double percent) =>
            SlowLeadFeed(cutFeed, percent) ?? cutFeed;

        /// <summary>A slower lead's feed; null at full feed (the cut feed applies).</summary>
        private static double? SlowLeadFeed(double cutFeed, double percent) =>
            percent < LeadFeed.Full ? cutFeed * percent / 100 : null;

        /// <summary>Writes an M50 variant: height control is off until the next M51.</summary>
        private void HeightOff(string code, TextWriter w)
        {
            Line(w, code);
            _heightOn = false;
        }

        /// <summary>Writes the M51 only when height control is off; never two in a row.</summary>
        private void HeightOn(string code, TextWriter w)
        {
            if (_heightOn)
                return;
            Line(w, code);
            _heightOn = true;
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
        /// A piece's <see cref="LoopStart"/> is where its closed contour starts; only the
        /// <see cref="Last"/> piece (the one whose path reaches the contour's end) gets Early
        /// Off and Head Freeze.
        /// </summary>
        private sealed record Role(KerfType Kerf, bool IsPerimeter, double? Size,
            Vector? LoopStart = null, bool Last = false);

        private sealed record Cut(PostContour Contour, bool CutOff, Role Role, Part Part = null)
        {
            /// <summary>
            /// An open cut: not closed and not a piece of a closed contour, or a tab piece that
            /// is only a lead-in (it cuts nothing of the part, so it gets no side).
            /// </summary>
            public bool IsOpen => Role == null
                ? PhoenixProgramWriter.IsOpen(Contour)
                : !HasCutMoves(Contour);
        }

        /// <summary>Whether the contour has a move beyond its lead-in and lead-out.</summary>
        private static bool HasCutMoves(PostContour contour) =>
            contour.Cuts.Any(m => LayerOf(m) != LayerType.Leadout);

        private static IEnumerable<Cut> PartCuts(Part part)
        {
            var contours = PostContours.Extract(part);
            var cutOff = part.BaseDrawing?.IsCutOff == true;
            var roles = cutOff ? new Dictionary<PostContour, Role>() : TabRoles(part, contours);
            // A tab piece that is only a lead-out (a tab on the closing edge ahead of the
            // lead-out) cuts nothing new: it is not pierced at all.
            return contours
                .Where(c => !roles.ContainsKey(c) || c.LeadIn != null || HasCutMoves(c))
                .Select(c => new Cut(c, cutOff, roles.GetValueOrDefault(c), part));
        }

        /// <summary>
        /// Roles for the pieces tabs split the part's closed contours into. Pieces run in
        /// program order: each ends where a tab (a run of suppressed moves) starts and the next
        /// is pierced, with no lead-in, where that tab ends; a run whose last piece ends at the
        /// first piece's start, or at a tab on the contour's closing edge, is one closed
        /// contour. Its winding gives every piece the side, and the part's perimeters are picked
        /// again with these contours whole (a closed contour Core took for the other kind gets its
        /// own role). A piece of a closed contour that cannot be rejoined is refused: its
        /// side cannot be proven.
        /// </summary>
        private static Dictionary<PostContour, Role> TabRoles(Part part,
            List<PostContour> contours)
        {
            var roles = new Dictionary<PostContour, Role>();
            var gaps = new TabGapSet();
            if (part.Program != null)
                TabGaps(part.Program, part.Location, gaps);
            if (gaps.Stops.Count == 0)
                return roles;

            static bool Near(List<Vector> points, Vector v) =>
                points.Any(p => p.DistanceTo(v) <= 0.001);
            bool Closes(List<PostContour> run) =>
                gaps.Closings.Any(c => c.Stop.DistanceTo(ContourEnd(run[^1])) <= 0.001
                    && c.Start.DistanceTo(ContourStart(run[0])) <= 0.001);

            var runs = new List<List<PostContour>>();
            List<PostContour> run = null;
            foreach (var contour in contours.Where(c => !c.IsMark && c.Kerf != KerfType.None))
            {
                var resumed = run != null && contour.LeadIn == null
                    && Near(gaps.Resumes, contour.Pierce);
                if (!resumed)
                {
                    run = new List<PostContour>();
                    runs.Add(run);
                }
                run.Add(contour);
                if (!Near(gaps.Stops, ContourEnd(contour)) || Closes(run))
                    run = null;
            }

            var loops = runs
                .Where(r => Closes(r) || r.Count > 1
                    && ContourStart(r[0]).DistanceTo(ContourEnd(r[^1])) <= 0.001)
                .Select(r => (Pieces: r, Points: r.SelectMany(LoopPoints).ToList()))
                .Where(l => System.Math.Abs(SignedArea(l.Points)) > 1e-9)
                .ToList();

            var closed = contours
                .Where(c => !c.IsMark && c.Kerf != KerfType.None && !IsOpen(c))
                .ToList();
            var perimeters = WholePerimeters(part, contours,
                loops.Select(l => l.Pieces.SelectMany(p => ContourWinding.OutlineOf(p).Points).ToList())
                    .Concat(closed.Select(c => ContourWinding.OutlineOf(c).Points)).ToList());
            for (var i = 0; i < loops.Count; i++)
            {
                var (pieces, points) = loops[i];
                var perimeter = perimeters[i];
                var clockwise = SignedArea(points) < 0;
                var kerf = clockwise == perimeter ? KerfType.Left : KerfType.Right;
                var width = points.Max(p => p.X) - points.Min(p => p.X);
                var height = points.Max(p => p.Y) - points.Min(p => p.Y);
                var size = perimeter ? (double?)null : System.Math.Max(width, height);
                var start = ContourStart(pieces[0]);
                var last = pieces.LastOrDefault(HasCutMoves) ?? pieces[^1];
                foreach (var piece in pieces)
                    roles[piece] = new Role(kerf, perimeter, size, start, piece == last);
            }

            EnsureTabsResolved(part, contours, roles, gaps);

            for (var i = 0; i < closed.Count; i++)
            {
                var contour = closed[i];
                var perimeter = perimeters[loops.Count + i];
                if (contour.IsPerimeter == perimeter || roles.ContainsKey(contour))
                    continue;
                var flipped = contour.Kerf == KerfType.Left ? KerfType.Right : KerfType.Left;
                roles[contour] = new Role(flipped, perimeter, null);
            }
            return roles;
        }

        /// <summary>
        /// Which of the part's whole closed contours are perimeters, by the rule Core uses for
        /// untabbed ones: the largest, and any other that none holds. A supplied blank's cutouts
        /// and a common-line member's closed contours are all holes.
        /// </summary>
        private static bool[] WholePerimeters(Part part, List<PostContour> contours,
            List<List<Vector>> outlines)
        {
            if (outlines.Count == 0 || DisplayPerimeterTail.HasTail(part.Program)
                || contours.Any(c => c.RemainderWinding != null))
                return new bool[outlines.Count];

            var areas = outlines.Select(BoxArea).ToList();
            var largest = areas.IndexOf(areas.Max());
            var perimeters = SeparateOutlines.Find(
                outlines.Select(points => new OutlinePath(points, true)).ToList(), largest);
            perimeters[largest] = true;
            return perimeters;
        }

        /// <summary>
        /// Refuses the part when a piece a tab split from a closed contour was not rejoined into
        /// that contour: the post cannot tell which side to compensate it.
        /// </summary>
        private static void EnsureTabsResolved(Part part, List<PostContour> contours,
            Dictionary<PostContour, Role> roles, TabGapSet gaps)
        {
            static bool Near(List<Vector> points, Vector v) =>
                points.Any(p => p.DistanceTo(v) <= 0.001);
            var unresolved = contours.Any(c => !c.IsMark && c.Kerf != KerfType.None
                && !roles.ContainsKey(c) && IsOpen(c)
                && (Near(gaps.ClosedTabPoints, ContourEnd(c))
                    || c.LeadIn == null && Near(gaps.ClosedTabPoints, c.Pierce)));
            if (unresolved)
                throw new InvalidOperationException(
                    $"{DisplayPerimeterTail.PartName(part)} has a tabbed contour the {PostName} "
                        + "post cannot rejoin, so it cannot tell which side to compensate the "
                        + "contour's pieces. Move the tab off the contour's closing edge or out "
                        + "of the hole call, or remove it, then post again."
                );
        }

        /// <summary>
        /// Where the part's tabs start and end, sheet coordinates: the position before a run of
        /// suppressed moves (<see cref="Stops"/>) and the end of the run when a cut follows it
        /// (<see cref="Resumes"/>). A run on a contour's closing edge, followed by a rapid or
        /// nothing, is a <see cref="Closings"/> gap back to the contour's start (its first point
        /// after the lead-in). <see cref="ClosedTabPoints"/> are the tab ends of contours whose
        /// path, tabs included, returns to its start.
        /// </summary>
        private sealed class TabGapSet
        {
            public List<Vector> Stops { get; } = new();
            public List<Vector> Resumes { get; } = new();
            public List<(Vector Stop, Vector Start)> Closings { get; } = new();
            public List<Vector> ClosedTabPoints { get; } = new();
        }

        /// <summary>
        /// Walks the program as <see cref="PostContours"/> does, hole calls recursing with their
        /// offset added, and records the tab gaps in <paramref name="gaps"/>.
        /// </summary>
        private static void TabGaps(Program program, Vector origin, TabGapSet gaps)
        {
            if (program == null)
                return;
            var codes = program.Codes;
            if (program.Mode == Mode.Incremental)
            {
                var clone = (Program)program.Clone();
                clone.Mode = Mode.Absolute;
                codes = clone.Codes;
            }

            var position = Vector.Zero;
            Vector? start = null;
            var stop = Vector.Zero;
            var inTab = false;
            var closed = false;
            var points = new List<Vector>();

            void EndContour()
            {
                if (inTab && start is { } s && position.DistanceTo(s) <= 0.001)
                {
                    gaps.Closings.Add((stop, s + origin));
                    closed = true;
                }
                if (closed)
                    gaps.ClosedTabPoints.AddRange(points);
                points.Clear();
                start = null;
                inTab = false;
                closed = false;
            }

            foreach (var code in codes)
            {
                if (code is SubProgramCall call)
                {
                    EndContour();
                    TabGaps(call.Program, origin + call.Offset, gaps);
                    continue;
                }
                if (code is not Motion motion)
                    continue;
                if (motion is RapidMove)
                {
                    EndContour();
                    position = motion.EndPoint;
                    continue;
                }

                var layer = LayerOf(motion);
                if (start == null && layer != LayerType.Leadin)
                    start = position;
                if (motion.Suppressed)
                {
                    if (!inTab)
                    {
                        stop = position + origin;
                        gaps.Stops.Add(stop);
                        points.Add(stop);
                    }
                    inTab = true;
                }
                else if (inTab)
                {
                    gaps.Resumes.Add(position + origin);
                    points.Add(position + origin);
                    inTab = false;
                }
                if (layer != LayerType.Leadin && layer != LayerType.Leadout
                    && start is { } first && motion.EndPoint.DistanceTo(first) <= 0.001)
                    closed = true;
                position = motion.EndPoint;
            }
            EndContour();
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
        /// The index of the move after the one that first returns the path to
        /// <paramref name="start"/>, the contour's start (an overcut or the lead-out follows
        /// it); for a path that never returns, the first lead-out move, or the move count.
        /// </summary>
        private static int ClosingIndex(PostContour contour, Vector start)
        {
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
                    sweep += arc.SweepFrom(from);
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
                    var sweep = arc.SweepFrom(from);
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
        /// One arc block. An arc that rounding turns into something else (its rounded end is its
        /// rounded start, or level with it) is written another way: a real full or near-full
        /// circle (sweep over half a turn) as four 90-degree blocks, a sliver of an arc as a line.
        /// </summary>
        private void WriteArc(ArcMove arc, TextWriter w)
        {
            var code = arc.Rotation == RotationType.CW ? "G02" : "G03";
            var start = _position;
            var posted = new ArcMove(Rounded(arc.EndPoint), Rounded(arc.CenterPoint), arc.Rotation);
            if (posted.EndPoint != start && arc.SurvivesRounding(_source, posted, start))
            {
                Line(w, $"{code}{ArcWords(arc.EndPoint, arc.CenterPoint)}");
                return;
            }
            if (arc.SweepFrom(_source) <= System.Math.PI)
            {
                WriteMotion(new LinearMove(arc.EndPoint), w);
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
