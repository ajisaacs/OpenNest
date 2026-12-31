using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using OpenNest.Bending;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.IO.Bending
{
    public class SolidWorksBendDetector : IBendDetector
    {
        public string Name => "SolidWorks";

        public double MaxBendRadius { get; set; } = 4.0;

        // Pieces of one bend split by a cutout lie on one line within these.
        private const double CollinearAngleTolerance = 0.01; // radians
        private const double CollinearDistanceTolerance = 0.01;

        // The radius is a mixed number, a fraction, a decimal or a whole number. Without one, the
        // angle needs its degree sign.
        private static readonly Regex BendNoteRegex = new Regex(
            @"(?<direction>UP|DOWN|DN)\s+(?<angle>\d+(\.\d+)?)"
                + @"(?:[^A-Z\d]*R\s*(?<radius>\d+[\s-]+\d+/\d+|\d+/\d+|\d*\.\d+|\d+)|\s*°)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(1)
        );

        private static readonly Regex WhitespaceRegex = new Regex(
            @"\s+",
            RegexOptions.None,
            TimeSpan.FromSeconds(1)
        );

        public List<Bend> DetectBends(CadDocument document)
        {
            var entities = DxfDrawingSpace.Find(document).Entities.ToList();
            var read = ReadBends(entities);
            if (read.Count == 0)
                return new List<Bend>();

            var edges = FindLayerZeroEdges(entities, read.Select(r => r.Line).ToHashSet());
            var bends = read
                .Where(r => !IsTracedEdge(r.Bend, r.Line, edges))
                .Select(r => r.Bend)
                .Where(b => !b.Radius.HasValue || b.Radius.Value <= MaxBendRadius);
            return WithoutRepeats(bends);
        }

        /// <summary>
        /// The lines of <paramref name="source"/> that mark bends. DXF import treats them as bend
        /// geometry, never as cut geometry.
        /// </summary>
        internal static HashSet<ACadSharp.Entities.Line> FindBendLines(
            IEnumerable<ACadSharp.Entities.Entity> source
        ) => ReadBends(source).Select(r => r.Line).ToHashSet();

        private static List<(ACadSharp.Entities.Line Line, Bend Bend)> ReadBends(
            IEnumerable<ACadSharp.Entities.Entity> source
        )
        {
            var lines = source.OfType<ACadSharp.Entities.Line>().Where(MayBeBendLine).ToList();
            if (lines.Count == 0)
                return [];

            var bendNotes = FindBendNotes(source);
            var bends = new List<Bend>();

            foreach (var line in lines)
            {
                var start = new Vector(line.StartPoint.X, line.StartPoint.Y);
                var end = new Vector(line.EndPoint.X, line.EndPoint.Y);

                var bend = new Bend
                {
                    StartPoint = start,
                    EndPoint = end,
                    Direction = BendDirection.Unknown,
                };

                var note = FindClosestBendNote(start, end, bendNotes);
                if (note != null)
                    ApplyNote(bend, note);

                bends.Add(bend);
            }

            MatchNotesInSplitBendGaps(bends, bendNotes);
            PropagateCollinearBendNotes(bends);

            return lines
                .Zip(bends)
                .Where(pair => IsMarkedAsBend(pair.First) || pair.Second.Angle.HasValue)
                .ToList();
        }

        // Some drawings draw a bend line twice, one over the other.
        private static List<Bend> WithoutRepeats(IEnumerable<Bend> bends)
        {
            var kept = new List<Bend>();
            foreach (var bend in bends)
            {
                if (!kept.Exists(other => IsSameLine(other, bend)))
                    kept.Add(bend);
            }
            return kept;
        }

        private static bool IsSameLine(Bend a, Bend b) =>
            (a.StartPoint == b.StartPoint && a.EndPoint == b.EndPoint)
            || (a.StartPoint == b.EndPoint && a.EndPoint == b.StartPoint);

        /// <summary>
        /// A line on layer 0 is a bend only by its linetype, which a sketch line left over the
        /// outline can share. One lying on a cut edge of the same layer is not a bend, unless a
        /// note says it is; import still leaves it out of the cut geometry, as the edge under
        /// it is already there.
        /// </summary>
        private static bool IsTracedEdge(
            Bend bend,
            ACadSharp.Entities.Line line,
            List<OpenNest.Geometry.Line> edges
        ) =>
            bend.NoteText == null
            && IsOnLayerZero(line)
            && TracedEdge.Covers(edges, bend.StartPoint, bend.EndPoint);

        private static void ApplyNote(Bend bend, MText note)
        {
            var noteText = NoteText(note);
            bend.Direction = GetBendDirection(noteText);
            bend.NoteText = noteText;
            bend.SourceNoteHandle = note.Handle;
            ParseBendNote(noteText, bend);
        }

        /// <summary>
        /// A bend split by a cutout is several collinear lines, and SolidWorks centers its one
        /// note on the whole bend, which can put it in the cutout's gap, away from every piece.
        /// Collinear bends that found no note are measured as one line from end to end, and a
        /// note no other bend claimed that sits on that span is applied to every piece.
        /// </summary>
        private static void MatchNotesInSplitBendGaps(List<Bend> bends, List<MText> notes)
        {
            var claimed = bends
                .Where(b => b.SourceNoteHandle.HasValue)
                .Select(b => b.SourceNoteHandle.Value)
                .ToHashSet();
            var unclaimed = notes.Where(n => !claimed.Contains(n.Handle)).ToList();
            var grouped = new HashSet<Bend>();

            foreach (var bend in bends)
            {
                if (unclaimed.Count == 0)
                    return;

                if (bend.NoteText != null || grouped.Contains(bend))
                    continue;

                var pieces = UnnotedCollinearPieces(bend, bends, grouped);
                grouped.UnionWith(pieces);

                if (pieces.Count < 2 || !TrySpanOf(pieces, out var spanStart, out var spanEnd))
                    continue;

                var note = FindClosestBendNote(spanStart, spanEnd, unclaimed);
                if (note == null)
                    continue;

                foreach (var piece in pieces)
                    ApplyNote(piece, note);
                unclaimed.Remove(note);
            }
        }

        private static List<Bend> UnnotedCollinearPieces(
            Bend bend,
            List<Bend> bends,
            HashSet<Bend> grouped
        ) =>
            bends
                .Where(other =>
                    other.NoteText == null
                    && !grouped.Contains(other)
                    && AreCollinear(other, bend, CollinearAngleTolerance, CollinearDistanceTolerance)
                )
                .ToList();

        /// <summary>
        /// The end-to-end extent of collinear pieces, measured along the first piece.
        /// </summary>
        private static bool TrySpanOf(List<Bend> pieces, out Vector spanStart, out Vector spanEnd)
        {
            var origin = pieces[0].StartPoint;
            var end = pieces[0].EndPoint;
            var length = origin.DistanceTo(end);
            spanStart = spanEnd = origin;
            if (length < 1e-9)
                return false;

            var direction = (end - origin) / length;
            var offsets = pieces
                .SelectMany(p => new[] { p.StartPoint, p.EndPoint })
                .Select(point => (point - origin).DotProduct(direction))
                .ToList();

            spanStart = origin + direction * offsets.Min();
            spanEnd = origin + direction * offsets.Max();
            return true;
        }

        /// <summary>
        /// For bends without a note (e.g. split by a cutout), copy angle/radius/direction
        /// from a collinear bend that does have a note.
        /// </summary>
        private static void PropagateCollinearBendNotes(List<Bend> bends)
        {

            foreach (var bend in bends)
            {
                if (!string.IsNullOrEmpty(bend.NoteText))
                    continue;

                foreach (var other in bends)
                {
                    if (string.IsNullOrEmpty(other.NoteText))
                        continue;

                    if (!AreCollinear(bend, other, CollinearAngleTolerance, CollinearDistanceTolerance))
                        continue;

                    bend.Direction = other.Direction;
                    bend.Angle = other.Angle;
                    bend.Radius = other.Radius;
                    bend.NoteText = other.NoteText;
                    bend.SourceNoteHandle = other.SourceNoteHandle;
                    break;
                }
            }
        }

        private static bool AreCollinear(
            Bend a,
            Bend b,
            double angleTolerance,
            double distanceTolerance
        )
        {
            var angleA = a.StartPoint.AngleTo(a.EndPoint);
            var angleB = b.StartPoint.AngleTo(b.EndPoint);

            // Normalize angle difference to [0, PI) since opposite directions are still collinear
            var diff = System.Math.Abs(angleA - angleB) % System.Math.PI;
            if (diff > angleTolerance && System.Math.PI - diff > angleTolerance)
                return false;

            // Perpendicular distance from midpoint of A to the infinite line through B
            var midA = new Vector(
                (a.StartPoint.X + a.EndPoint.X) / 2.0,
                (a.StartPoint.Y + a.EndPoint.Y) / 2.0
            );

            var dx = b.EndPoint.X - b.StartPoint.X;
            var dy = b.EndPoint.Y - b.StartPoint.Y;
            var len = System.Math.Sqrt(dx * dx + dy * dy);

            if (len < 1e-9)
                return false;

            // 2D cross product gives signed perpendicular distance * length
            var vx = midA.X - b.StartPoint.X;
            var vy = midA.Y - b.StartPoint.Y;
            var perp = System.Math.Abs(vx * dy - vy * dx) / len;

            return perp <= distanceTolerance;
        }

        /// <summary>
        /// A line drawn as SolidWorks draws bends: a center-type line on the <c>BEND</c> layer or
        /// on layer 0, where exporters that put everything on one layer mark bends only by
        /// linetype.
        /// </summary>
        private static bool MayBeBendLine(ACadSharp.Entities.Line line) =>
            (IsOnBendLayer(line) || IsOnLayerZero(line))
            && line.LineType?.Name?.Contains("CENTER", StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>
        /// Whether the line is a bend with or without a note. Flat patterns draw bends on layer 0
        /// as <c>CENTER</c>, <c>CENTERX2</c>, ...; SolidWorks drawings as <c>SLD-Center</c>,
        /// which they use for the centerlines of holes and views as well, so one of those is a
        /// bend only when a bend note gives its angle.
        /// </summary>
        private static bool IsMarkedAsBend(ACadSharp.Entities.Line line) =>
            IsOnBendLayer(line) || HasCenterLineType(line);

        private static bool IsOnBendLayer(ACadSharp.Entities.Entity entity) =>
            entity.Layer?.Name == "BEND";

        internal static bool IsOnLayerZero(ACadSharp.Entities.Entity entity) =>
            entity.Layer?.Name == "0";

        internal static bool HasCenterLineType(ACadSharp.Entities.Entity entity) =>
            entity.LineType?.Name?.Contains("CENTER") == true;

        private static List<OpenNest.Geometry.Line> FindLayerZeroEdges(
            IEnumerable<ACadSharp.Entities.Entity> source,
            HashSet<ACadSharp.Entities.Line> bendLines
        ) =>
            source
                .OfType<ACadSharp.Entities.Line>()
                .Where(line => IsOnLayerZero(line) && !bendLines.Contains(line))
                .Select(line => line.ToOpenNest())
                .ToList();

        private static List<MText> FindBendNotes(IEnumerable<ACadSharp.Entities.Entity> source) =>
            source
                .OfType<MText>()
                .Where(t => GetBendDirection(t.Value) != BendDirection.Unknown)
                .ToList();

        private static BendDirection GetBendDirection(string text)
        {
            if (string.IsNullOrEmpty(text))
                return BendDirection.Unknown;

            var upper = text.ToUpperInvariant();

            if (upper.Contains("UP"))
                return BendDirection.Up;

            if (upper.Contains("DOWN") || upper.Contains("DN"))
                return BendDirection.Down;

            return BendDirection.Unknown;
        }

        private static void ParseBendNote(string text, Bend bend)
        {
            var normalized = text.ToUpperInvariant().Replace("SHARP", "R0");
            var match = BendNoteRegex.Match(normalized);

            if (!match.Success)
                return;

            bend.Radius = DimensionText.Parse(match.Groups["radius"].Value)?.Value;
            if (
                double.TryParse(
                    match.Groups["angle"].Value,
                    NumberStyles.Any,
                    CultureInfo.InvariantCulture,
                    out var angle
                )
            )
                bend.Angle = angle;
        }

        // On one line, since a note may be broken anywhere.
        private static string NoteText(MText note) =>
            WhitespaceRegex.Replace(DrawingText.FromMText(note.Value), " ").Trim();

        private static MText FindClosestBendNote(Vector lineStart, Vector lineEnd, List<MText> notes)
        {
            if (notes.Count == 0)
                return null;

            MText closest = null;
            var closestDist = double.MaxValue;

            foreach (var note in notes)
            {
                var notePos = new Vector(note.InsertPoint.X, note.InsertPoint.Y);

                var geomLine = new OpenNest.Geometry.Line(lineStart, lineEnd);
                var perpPoint = geomLine.ClosestPointTo(notePos);
                var dist = notePos.DistanceTo(perpPoint);

                var maxAcceptable = note.Height * 2.0;
                if (dist > maxAcceptable)
                    continue;

                if (dist < closestDist)
                {
                    closestDist = dist;
                    closest = note;
                }
            }

            return closest;
        }
    }
}
