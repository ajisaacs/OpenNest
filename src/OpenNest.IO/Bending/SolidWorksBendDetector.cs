using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ACadSharp;
using ACadSharp.Entities;
using OpenNest.Bending;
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

        private static readonly Regex BendNoteRegex = new Regex(
            @"(?<direction>UP|DOWN|DN)\s+(?<angle>\d+(\.\d+)?)[^A-Z\d]*R\s*(?<radius>\d+(\.\d+)?)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(1)
        );

        private static readonly Regex MTextFormatRegex = new Regex(
            @"\\[fHCTQWASpOoLlKk][^;]*;|\\P|[{}]|%%[dDpPcC]",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(1)
        );

        private static readonly Regex UnicodeEscapeRegex = new Regex(
            @"\\U\+([0-9A-Fa-f]{4})",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(1)
        );

        private static readonly Regex WhitespaceRegex = new Regex(
            @"\s+",
            RegexOptions.None,
            TimeSpan.FromSeconds(1)
        );

        public List<Bend> DetectBends(CadDocument document)
        {
            var bendLines = FindBendLines(document);
            var bendNotes = FindBendNotes(document);

            if (bendLines.Count == 0)
                return new List<Bend>();

            var bends = new List<Bend>();

            foreach (var line in bendLines)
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

            var edges = FindLayerZeroEdges(document);
            return bends
                .Where((bend, i) => !IsTracedEdge(bend, bendLines[i], edges))
                .Where(b => !b.Radius.HasValue || b.Radius.Value <= MaxBendRadius)
                .ToList();
        }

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
            var noteText = StripMTextFormatting(note.Value);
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

        private List<ACadSharp.Entities.Line> FindBendLines(CadDocument document)
        {
            return DxfDrawingSpace
                .Find(document)
                .Entities.OfType<ACadSharp.Entities.Line>()
                .Where(IsBendLine)
                .ToList();
        }

        /// <summary>
        /// A bend line as SolidWorks flat-pattern exports draw it: a center-type line
        /// (<c>CENTER</c>, <c>CENTERX2</c>, ...) on the <c>BEND</c> layer or on layer 0, where
        /// exporters that put everything on one layer mark bends only by linetype. DXF import
        /// treats these lines as bend geometry, never as cut geometry.
        /// </summary>
        internal static bool IsBendLine(ACadSharp.Entities.Line line) =>
            (line.Layer?.Name == "BEND" || IsOnLayerZero(line)) && HasCenterLineType(line);

        internal static bool IsOnLayerZero(ACadSharp.Entities.Entity entity) =>
            entity.Layer?.Name == "0";

        internal static bool HasCenterLineType(ACadSharp.Entities.Entity entity) =>
            entity.LineType?.Name?.Contains("CENTER") == true;

        private static List<OpenNest.Geometry.Line> FindLayerZeroEdges(CadDocument document) =>
            DxfDrawingSpace
                .Find(document)
                .Entities.OfType<ACadSharp.Entities.Line>()
                .Where(line => IsOnLayerZero(line) && !IsBendLine(line))
                .Select(line => line.ToOpenNest())
                .ToList();

        private List<MText> FindBendNotes(CadDocument document)
        {
            return DxfDrawingSpace
                .Find(document)
                .Entities.OfType<MText>()
                .Where(t => GetBendDirection(t.Value) != BendDirection.Unknown)
                .ToList();
        }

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

            if (match.Success)
            {
                if (
                    double.TryParse(
                        match.Groups["radius"].Value,
                        NumberStyles.Any,
                        CultureInfo.InvariantCulture,
                        out var radius
                    )
                )
                    bend.Radius = radius;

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
        }

        private static string StripMTextFormatting(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            // Convert \U+XXXX DXF unicode escapes to actual characters
            var result = UnicodeEscapeRegex.Replace(
                text,
                m =>
                {
                    var codePoint = int.Parse(
                        m.Groups[1].Value,
                        NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture
                    );
                    return char.ConvertFromUtf32(codePoint);
                }
            );

            // Replace known DXF special characters
            result = result
                .Replace("%%d", "°")
                .Replace("%%D", "°")
                .Replace("%%p", "±")
                .Replace("%%P", "±")
                .Replace("%%c", "⌀")
                .Replace("%%C", "⌀");

            // Strip MText formatting codes and braces
            result = MTextFormatRegex.Replace(result, " ");

            // Collapse multiple spaces
            return WhitespaceRegex.Replace(result.Trim(), " ");
        }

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
