using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.CNC.Reading;

/// <summary>
/// Compares two posted programs for the same layout, such as another nesting system's program
/// and this post's: their totals per sheet, and contour by contour where each pierces, which way
/// and in what order it cuts and with what condition and compensation.
/// </summary>
/// <remarks>
/// Sheets are paired by index. Contours are matched within a sheet by their cut geometry,
/// whatever point each starts at and whichever way it runs: first by their corners and arc
/// centers (after joining straight runs and same-center arcs split only by a start point), then,
/// for what is left, by centroid, bounding box and length. Both passes look candidates up in a
/// grid, so a sheet with thousands of contours compares in a fraction of a second.
/// </remarks>
public static class PostedProgramComparison
{
    private const string NoCondition = "(none)";

    public static PostedProgramComparisonResult Compare(
        PostedProgram a,
        PostedProgram b,
        PostedProgramComparisonOptions options = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        options ??= new PostedProgramComparisonOptions();

        var units = a.Units;
        var tolerance = options.MatchTolerance ?? PostedProgramComparisonOptions.DefaultTolerance(units);
        if (!(tolerance > 0))
            tolerance = Tolerance.Epsilon;

        var scaleB = ScaleBetween(b.Units, units);
        var (labelA, labelB) = Labels(a, b, options);
        var notes = new List<string>();
        AddProgramNotes(a, b, labelA, labelB, scaleB, notes);

        var result = new PostedProgramComparisonResult
        {
            A = a,
            B = b,
            LabelA = labelA,
            LabelB = labelB,
            Units = units,
            Tolerance = tolerance,
            ScaleB = scaleB,
            Notes = notes,
        };

        var totalsA = new PostedProgramStats();
        var totalsB = new PostedProgramStats();
        var runA = new PostedProgramStats();
        var runB = new PostedProgramStats();
        var sheets = new List<PostedSheetComparison>();
        var pairs = new List<PostedContourPair>();
        var onlyA = new List<PostedContour>();
        var onlyB = new List<PostedContour>();

        var sheetCount = System.Math.Max(a.Sheets.Count, b.Sheets.Count);
        for (var i = 0; i < sheetCount; i++)
        {
            var sheetA = i < a.Sheets.Count ? a.Sheets[i] : null;
            var sheetB = i < b.Sheets.Count ? b.Sheets[i] : null;
            var statsA = sheetA != null ? SheetStats(sheetA, 1) : new PostedProgramStats();
            var statsB = sheetB != null ? SheetStats(sheetB, scaleB) : new PostedProgramStats();
            totalsA.Add(statsA, 1);
            totalsB.Add(statsB, 1);
            if (sheetA != null)
                runA.Add(statsA, System.Math.Max(sheetA.Quantity, 0));
            if (sheetB != null)
                runB.Add(statsB, System.Math.Max(sheetB.Quantity, 0));

            AddSheetNotes(i, sheetA, sheetB, labelA, labelB, scaleB, tolerance, notes);

            var contoursA = sheetA != null ? Contours(sheetA, i, 1, tolerance) : new List<Contour>();
            var contoursB = sheetB != null ? Contours(sheetB, i, scaleB, tolerance) : new List<Contour>();
            var sheetPairs = Match(contoursA, contoursB, tolerance);
            var order = Rank(sheetPairs);

            sheets.Add(new PostedSheetComparison
            {
                Index = i,
                SheetA = sheetA,
                SheetB = sheetB,
                StatsA = statsA,
                StatsB = statsB,
                Matched = sheetPairs.Count,
                NearMatched = sheetPairs.Count(pair => pair.Match == PostedContourMatch.Near),
                OnlyA = contoursA.Count(contour => !contour.Matched),
                OnlyB = contoursB.Count(contour => !contour.Matched),
                Order = order,
            });

            pairs.AddRange(sheetPairs);
            onlyA.AddRange(contoursA.Where(contour => !contour.Matched).Select(contour => contour.Public));
            onlyB.AddRange(contoursB.Where(contour => !contour.Matched).Select(contour => contour.Public));
            result.ContoursA += contoursA.Count;
            result.ContoursB += contoursB.Count;
        }

        result.TotalsA = totalsA;
        result.TotalsB = totalsB;
        result.RunTotalsA = runA;
        result.RunTotalsB = runB;
        result.Sheets = sheets;
        result.Pairs = pairs;
        result.UnmatchedA = onlyA;
        result.UnmatchedB = onlyB;
        result.NearMatched = pairs.Count(pair => pair.Match == PostedContourMatch.Near);
        result.ConditionDifferences = pairs.Count(pair => !pair.SameCondition);
        result.CompensationDifferences = pairs.Count(pair => !pair.SameCompensation);
        result.DirectionDifferences = pairs.Count(pair => !pair.SameDirection);
        result.PiercesMoved = pairs.Count(pair => pair.PierceMoved);
        result.MaxPierceDistance = pairs.Count == 0 ? 0 : pairs.Max(pair => pair.PierceDistance);
        result.LeadinDifferences = pairs.Count(pair =>
            System.Math.Abs(pair.A.LeadinLength - pair.B.LeadinLength) > tolerance);
        result.Order = Combine(sheets.Select(sheet => sheet.Order));
        return result;
    }

    private static double ScaleBetween(Units from, Units to)
    {
        if (from == to)
            return 1;
        return to == Units.Millimeters ? 25.4 : 1 / 25.4;
    }

    private static (string, string) Labels(
        PostedProgram a,
        PostedProgram b,
        PostedProgramComparisonOptions options)
    {
        var labelA = !string.IsNullOrWhiteSpace(options.LabelA) ? options.LabelA
            : !string.IsNullOrWhiteSpace(a.SourceName) ? a.SourceName : "A";
        var labelB = !string.IsNullOrWhiteSpace(options.LabelB) ? options.LabelB
            : !string.IsNullOrWhiteSpace(b.SourceName) ? b.SourceName : "B";
        if (string.Equals(labelA, labelB, StringComparison.Ordinal))
        {
            labelA += " (A)";
            labelB += " (B)";
        }
        return (labelA, labelB);
    }

    private static void AddProgramNotes(
        PostedProgram a,
        PostedProgram b,
        string labelA,
        string labelB,
        double scaleB,
        List<string> notes)
    {
        if (a.Units != b.Units)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture,
                $"{labelB} is in {UnitsHelper.GetLongString(b.Units)}; its figures are converted to {UnitsHelper.GetLongString(a.Units)}."));
        }
        if (a.Sheets.Count != b.Sheets.Count)
            notes.Add($"Sheet counts differ: {labelA} has {a.Sheets.Count}, {labelB} has {b.Sheets.Count}.");
        if (!string.Equals(a.MaterialCode, b.MaterialCode, StringComparison.OrdinalIgnoreCase))
            notes.Add($"Material codes differ: {labelA} \"{a.MaterialCode}\", {labelB} \"{b.MaterialCode}\".");
        if (!string.Equals(a.AssistGas, b.AssistGas, StringComparison.OrdinalIgnoreCase))
            notes.Add($"Assist gases differ: {labelA} \"{a.AssistGas}\", {labelB} \"{b.AssistGas}\".");
        var thicknessB = b.Thickness * scaleB;
        if (System.Math.Abs(a.Thickness - thicknessB) > Tolerance.Epsilon)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture,
                $"Thicknesses differ: {labelA} {a.Thickness:0.####}, {labelB} {thicknessB:0.####}."));
        }
    }

    private static void AddSheetNotes(
        int index,
        PostedSheet sheetA,
        PostedSheet sheetB,
        string labelA,
        string labelB,
        double scaleB,
        double tolerance,
        List<string> notes)
    {
        if (sheetA == null || sheetB == null)
        {
            var label = sheetA == null ? labelA : labelB;
            notes.Add($"Sheet {index + 1}: only in {(sheetA == null ? labelB : labelA)}; {label} has no sheet {index + 1}.");
            return;
        }

        var lengthB = sheetB.Length * scaleB;
        var widthB = sheetB.Width * scaleB;
        if (System.Math.Abs(sheetA.Length - lengthB) > tolerance
            || System.Math.Abs(sheetA.Width - widthB) > tolerance)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture,
                $"Sheet {index + 1}: sizes differ: {labelA} {sheetA.Length:0.###} x {sheetA.Width:0.###}, {labelB} {lengthB:0.###} x {widthB:0.###}."));
        }
        if (sheetA.Quantity != sheetB.Quantity)
            notes.Add($"Sheet {index + 1}: quantities differ: {labelA} {sheetA.Quantity}, {labelB} {sheetB.Quantity}.");
    }

    // ---- Sheet figures ----

    private static PostedProgramStats SheetStats(PostedSheet sheet, double scale)
    {
        var stats = new PostedProgramStats { Sheets = 1 };
        stats.Parts = sheet.Parts.Count(part => !part.IsSheetCuts);

        Vector? previousEnd = null;
        foreach (var cut in sheet.Cuts)
        {
            stats.Cuts++;
            stats.CutsByKind[cut.Kind] = stats.CutsByKind.GetValueOrDefault(cut.Kind) + 1;
            var condition = string.IsNullOrWhiteSpace(cut.Condition) ? NoCondition : cut.Condition;
            stats.CutsByCondition[condition] = stats.CutsByCondition.GetValueOrDefault(condition) + 1;
            if (cut.Kind == PostedCutKind.Mark)
                stats.EtchMarks++;
            else
                stats.Pierces++;
            if (cut.RaisedBefore)
                stats.HeadRaises++;

            var pierce = cut.Pierce * scale;
            if (previousEnd is Vector end)
            {
                var rapid = end.DistanceTo(pierce);
                stats.RapidLength += rapid;
                stats.Rapids++;
                if (!cut.RaisedBefore && rapid > stats.LongestUnraisedRapid)
                    stats.LongestUnraisedRapid = rapid;
            }
            else
            {
                stats.FirstRapidLength += pierce.DistanceTo(Vector.Zero);
            }

            var current = pierce;
            foreach (var move in cut.Moves)
            {
                var segment = Segment.From(current, move, scale);
                current = segment.End;
                switch (PostedCut.LayerOf(move))
                {
                    case LayerType.Cut:
                        stats.CutLength += segment.Length;
                        break;
                    case LayerType.Leadin:
                        stats.LeadinLength += segment.Length;
                        break;
                    case LayerType.Leadout:
                        stats.LeadoutLength += segment.Length;
                        break;
                    case LayerType.Scribe:
                        stats.EtchLength += segment.Length;
                        break;
                }
            }
            previousEnd = current;
        }

        return stats;
    }

    // ---- Contours ----

    private static List<Contour> Contours(PostedSheet sheet, int sheetIndex, double scale, double tolerance)
    {
        var contours = new List<Contour>();
        var index = 0;
        foreach (var part in sheet.Parts)
        {
            foreach (var cut in part.Cuts)
                contours.Add(Contour.Build(sheetIndex, index++, part, cut, scale, tolerance));
        }
        return contours;
    }

    private static List<PostedContourPair> Match(List<Contour> a, List<Contour> b, double tolerance)
    {
        var pairs = new List<PostedContourPair>();
        if (a.Count == 0 || b.Count == 0)
            return pairs;

        // Exact: same corners and arc centers. Identical geometry has bounding-box centers well
        // within twice the tolerance of each other.
        var radius = 2 * tolerance;
        var grid = new SpatialGrid(radius);
        for (var i = 0; i < b.Count; i++)
            grid.Add(b[i].Center, i);

        foreach (var contour in a)
        {
            Contour best = null;
            var bestDistance = double.MaxValue;
            foreach (var j in grid.Near(contour.Center))
            {
                var candidate = b[j];
                if (candidate.Matched)
                    continue;
                var distance = contour.Center.DistanceTo(candidate.Center);
                if (distance > radius || distance >= bestDistance)
                    continue;
                if (!contour.SameShape(candidate, tolerance))
                    continue;
                best = candidate;
                bestDistance = distance;
            }
            if (best != null)
                pairs.Add(Pair(contour, best, PostedContourMatch.Exact, tolerance));
        }

        // Near: whatever is left, by centroid, bounding box and length.
        var nearGrid = new SpatialGrid(radius);
        for (var i = 0; i < b.Count; i++)
        {
            if (!b[i].Matched)
                nearGrid.Add(b[i].Centroid, i);
        }
        foreach (var contour in a)
        {
            if (contour.Matched)
                continue;
            Contour best = null;
            var bestDistance = double.MaxValue;
            foreach (var j in nearGrid.Near(contour.Centroid))
            {
                var candidate = b[j];
                if (candidate.Matched)
                    continue;
                var distance = contour.Centroid.DistanceTo(candidate.Centroid);
                if (distance > radius || distance >= bestDistance)
                    continue;
                if (!contour.NearlySameShape(candidate, tolerance))
                    continue;
                best = candidate;
                bestDistance = distance;
            }
            if (best != null)
                pairs.Add(Pair(contour, best, PostedContourMatch.Near, tolerance));
        }

        pairs.Sort((x, y) => x.A.CutIndex.CompareTo(y.A.CutIndex));
        return pairs;
    }

    private static PostedContourPair Pair(Contour a, Contour b, PostedContourMatch match, double tolerance)
    {
        a.Matched = true;
        b.Matched = true;
        var pierceDistance = a.Public.Pierce.DistanceTo(b.Public.Pierce);
        return new PostedContourPair
        {
            A = a.Public,
            B = b.Public,
            Match = match,
            PierceDistance = pierceDistance,
            PierceMoved = pierceDistance > tolerance,
            SameDirection = a.SameDirection(b),
            SameCompensation = a.Public.Cut.Compensation == b.Public.Cut.Compensation,
            SameCondition = string.Equals(
                a.Public.Cut.Condition ?? "",
                b.Public.Cut.Condition ?? "",
                StringComparison.OrdinalIgnoreCase),
        };
    }

    // Cut order is the order of the cuts' lines in the file: a reader that groups a file's cuts by
    // part (one written with no part markers) lists them out of file order. Programs built by hand
    // carry no lines and keep their list order.
    private static PostedOrderAgreement Rank(List<PostedContourPair> pairs)
    {
        var rank = 1;
        foreach (var pair in pairs.OrderBy(pair => pair.A.Cut.FirstLine).ThenBy(pair => pair.A.CutIndex))
            pair.RankA = rank++;
        rank = 1;
        foreach (var pair in pairs.OrderBy(pair => pair.B.Cut.FirstLine).ThenBy(pair => pair.B.CutIndex))
            pair.RankB = rank++;

        var order = new PostedOrderAgreement { Pairs = pairs.Count };
        if (pairs.Count == 0)
            return order;

        double sumAbs = 0;
        double sumSquares = 0;
        foreach (var pair in pairs)
        {
            var difference = System.Math.Abs(pair.RankDifference);
            if (difference == 0)
                order.SameRank++;
            sumAbs += difference;
            sumSquares += (double)difference * difference;
            order.MaxAbsRankDifference = System.Math.Max(order.MaxAbsRankDifference, difference);
        }
        order.MeanAbsRankDifference = sumAbs / pairs.Count;
        double n = pairs.Count;
        if (pairs.Count >= 2)
            order.Spearman = 1 - 6 * sumSquares / (n * (n * n - 1));
        return order;
    }

    private static PostedOrderAgreement Combine(IEnumerable<PostedOrderAgreement> orders)
    {
        var combined = new PostedOrderAgreement();
        double sumAbs = 0;
        double spearmanSum = 0;
        var spearmanWeight = 0;
        foreach (var order in orders)
        {
            combined.Pairs += order.Pairs;
            combined.SameRank += order.SameRank;
            sumAbs += order.MeanAbsRankDifference * order.Pairs;
            combined.MaxAbsRankDifference = System.Math.Max(combined.MaxAbsRankDifference, order.MaxAbsRankDifference);
            if (order.Spearman is double spearman)
            {
                spearmanSum += spearman * order.Pairs;
                spearmanWeight += order.Pairs;
            }
        }
        if (combined.Pairs > 0)
            combined.MeanAbsRankDifference = sumAbs / combined.Pairs;
        if (spearmanWeight > 0)
            combined.Spearman = spearmanSum / spearmanWeight;
        return combined;
    }

    // ---- Geometry ----

    /// <summary>A line or arc from a start point, in the comparison's units.</summary>
    private readonly struct Segment
    {
        public Vector Start { get; init; }
        public Vector End { get; init; }
        public bool IsArc { get; init; }
        public Vector ArcCenter { get; init; }
        public double Radius { get; init; }

        /// <summary>Signed sweep in radians: positive counterclockwise.</summary>
        public double Sweep { get; init; }

        public LayerType Layer { get; init; }

        public double Length => IsArc ? Radius * System.Math.Abs(Sweep) : Start.DistanceTo(End);

        public static Segment From(Vector start, Motion move, double scale)
        {
            var end = move.EndPoint * scale;
            if (move is ArcMove arc)
            {
                var center = arc.CenterPoint * scale;
                var radius = (center.DistanceTo(start) + center.DistanceTo(end)) / 2;
                var startAngle = PortableMath.Atan2(start.Y - center.Y, start.X - center.X);
                var endAngle = PortableMath.Atan2(end.Y - center.Y, end.X - center.X);
                double sweep;
                if (start.DistanceTo(end) <= Tolerance.Epsilon)
                {
                    sweep = Angle.TwoPI;
                }
                else
                {
                    sweep = arc.Rotation == RotationType.CCW ? endAngle - startAngle : startAngle - endAngle;
                    while (sweep <= 0)
                        sweep += Angle.TwoPI;
                    while (sweep > Angle.TwoPI)
                        sweep -= Angle.TwoPI;
                }
                return new Segment
                {
                    Start = start,
                    End = end,
                    IsArc = true,
                    ArcCenter = center,
                    Radius = radius,
                    Sweep = arc.Rotation == RotationType.CCW ? sweep : -sweep,
                    Layer = arc.Layer,
                };
            }

            return new Segment
            {
                Start = start,
                End = end,
                Layer = PostedCut.LayerOf(move),
            };
        }

        public double StartAngle => PortableMath.Atan2(Start.Y - ArcCenter.Y, Start.X - ArcCenter.X);

        /// <summary>Twice the area the segment sweeps about the origin (Green's theorem).</summary>
        public double DoubleArea =>
            IsArc
                ? Radius * Radius * Sweep + ArcCenter.X * (End.Y - Start.Y) - ArcCenter.Y * (End.X - Start.X)
                : Start.X * End.Y - End.X * Start.Y;

        /// <summary>The centroid of the curve itself, weighted by length.</summary>
        public Vector Centroid
        {
            get
            {
                if (!IsArc)
                    return (Start + End) / 2;
                var half = Sweep / 2;
                if (System.Math.Abs(half) < 1e-12)
                    return Start;
                var mid = StartAngle + half;
                var distance = Radius * PortableMath.Sin(half) / half;
                return new Vector(
                    ArcCenter.X + distance * PortableMath.Cos(mid),
                    ArcCenter.Y + distance * PortableMath.Sin(mid));
            }
        }

        public void Extend(ref Vector min, ref Vector max)
        {
            Include(Start, ref min, ref max);
            Include(End, ref min, ref max);
            if (!IsArc)
                return;
            var start = StartAngle;
            var sweep = System.Math.Abs(Sweep);
            for (var quarter = 0; quarter < 4; quarter++)
            {
                var angle = quarter * Angle.HalfPI;
                var offset = Sweep >= 0 ? angle - start : start - angle;
                while (offset < 0)
                    offset += Angle.TwoPI;
                while (offset >= Angle.TwoPI)
                    offset -= Angle.TwoPI;
                if (offset <= sweep)
                {
                    var point = quarter switch
                    {
                        0 => new Vector(ArcCenter.X + Radius, ArcCenter.Y),
                        1 => new Vector(ArcCenter.X, ArcCenter.Y + Radius),
                        2 => new Vector(ArcCenter.X - Radius, ArcCenter.Y),
                        _ => new Vector(ArcCenter.X, ArcCenter.Y - Radius),
                    };
                    Include(point, ref min, ref max);
                }
            }
        }

        private static void Include(Vector point, ref Vector min, ref Vector max)
        {
            min = new Vector(System.Math.Min(min.X, point.X), System.Math.Min(min.Y, point.Y));
            max = new Vector(System.Math.Max(max.X, point.X), System.Math.Max(max.Y, point.Y));
        }
    }

    /// <summary>A key point of a contour's shape; tags keep corners, ends and centers apart.</summary>
    private readonly record struct KeyPoint(int Tag, Vector Point);

    private const int CornerTag = 0;
    private const int CenterTag = 1;
    private const int EndTag = 2;

    private sealed class Contour
    {
        public PostedContour Public { get; private set; }
        public bool Matched { get; set; }
        public Vector Center => Public.Center;
        public Vector Centroid { get; private set; }
        public Vector BoxMin { get; private set; }
        public Vector BoxMax { get; private set; }
        public Vector First { get; private set; }
        public Vector Last { get; private set; }

        /// <summary>Key points sorted by tag, then X.</summary>
        public KeyPoint[] Keys { get; private set; }

        public static Contour Build(
            int sheetIndex,
            int cutIndex,
            PostedPart part,
            PostedCut cut,
            double scale,
            double tolerance)
        {
            var segments = new List<Segment>(cut.Moves.Count);
            var current = cut.Pierce * scale;
            var pierce = current;
            double leadin = 0;
            foreach (var move in cut.Moves)
            {
                var segment = Segment.From(current, move, scale);
                current = segment.End;
                segments.Add(segment);
                if (segment.Layer == LayerType.Leadin)
                    leadin += segment.Length;
            }

            var shape = segments.Where(segment => segment.Layer == LayerType.Cut).ToList();
            if (shape.Count == 0)
            {
                shape = segments
                    .Where(segment => segment.Layer != LayerType.Leadin && segment.Layer != LayerType.Leadout)
                    .ToList();
            }
            if (shape.Count == 0)
                shape = segments;
            shape.RemoveAll(segment => segment.Length <= Tolerance.Epsilon && !segment.IsArc);

            var first = shape.Count > 0 ? shape[0].Start : pierce;
            var last = shape.Count > 0 ? shape[^1].End : pierce;
            var closed = shape.Count > 0 && first.DistanceTo(last) <= tolerance;

            var min = new Vector(double.MaxValue, double.MaxValue);
            var max = new Vector(double.MinValue, double.MinValue);
            double length = 0;
            double doubleArea = 0;
            var weighted = Vector.Zero;
            foreach (var segment in shape)
            {
                segment.Extend(ref min, ref max);
                var segmentLength = segment.Length;
                length += segmentLength;
                weighted += segment.Centroid * segmentLength;
                doubleArea += segment.DoubleArea;
            }
            if (shape.Count == 0)
            {
                min = pierce;
                max = pierce;
            }
            var centroid = length > 0 ? weighted / length : (min + max) / 2;

            var winding = !closed ? PostedWinding.Open
                : doubleArea < 0 ? PostedWinding.Clockwise
                : PostedWinding.CounterClockwise;

            return new Contour
            {
                Public = new PostedContour
                {
                    SheetIndex = sheetIndex,
                    CutIndex = cutIndex,
                    Part = part,
                    Cut = cut,
                    IsClosed = closed,
                    Winding = winding,
                    Length = length,
                    LeadinLength = leadin,
                    Center = (min + max) / 2,
                    Pierce = pierce,
                },
                Centroid = centroid,
                BoxMin = min,
                BoxMax = max,
                First = first,
                Last = last,
                Keys = KeyPoints(shape, closed, first, last, tolerance),
            };
        }

        /// <summary>
        /// Corners (junctions that are not a straight run or one arc split in two), arc centers
        /// and, for an open path, its two ends. A start point that splits an edge is no corner,
        /// so the same contour started elsewhere or cut the other way has the same key points.
        /// </summary>
        private static KeyPoint[] KeyPoints(
            List<Segment> shape,
            bool closed,
            Vector first,
            Vector last,
            double tolerance)
        {
            var keys = new List<KeyPoint>();
            var count = shape.Count;
            if (count == 0)
            {
                keys.Add(new KeyPoint(EndTag, first));
                return keys.ToArray();
            }

            // Junction i joins segment i-1 to segment i (for a closed path, junction 0 joins the
            // last to the first). Each is judged against its own neighbors only, so the result does
            // not depend on where the path starts.
            var corner = new bool[count];
            for (var i = 0; i < count; i++)
            {
                if (!closed && i == 0)
                {
                    corner[i] = true;
                    continue;
                }
                var previous = shape[(i - 1 + count) % count];
                corner[i] = !Continues(previous, shape[i], tolerance);
            }

            if (!closed)
            {
                keys.Add(new KeyPoint(EndTag, first));
                keys.Add(new KeyPoint(EndTag, last));
            }

            var anyCorner = false;
            for (var i = 0; i < count; i++)
            {
                if (!corner[i])
                    continue;
                anyCorner = true;
                if (closed || i > 0)
                    keys.Add(new KeyPoint(CornerTag, shape[i].Start));
                if (shape[i].IsArc)
                    keys.Add(new KeyPoint(CenterTag, shape[i].ArcCenter));
            }
            if (!anyCorner && shape[0].IsArc)
                keys.Add(new KeyPoint(CenterTag, shape[0].ArcCenter));

            keys.Sort((x, y) => x.Tag != y.Tag ? x.Tag.CompareTo(y.Tag) : x.Point.X.CompareTo(y.Point.X));
            return keys.ToArray();
        }

        /// <summary>Whether <paramref name="next"/> carries straight on from <paramref name="previous"/>.</summary>
        private static bool Continues(Segment previous, Segment next, double tolerance)
        {
            if (previous.IsArc != next.IsArc)
                return false;

            if (previous.IsArc)
            {
                return System.Math.Sign(previous.Sweep) == System.Math.Sign(next.Sweep)
                    && previous.ArcCenter.DistanceTo(next.ArcCenter) <= tolerance
                    && System.Math.Abs(previous.Radius - next.Radius) <= tolerance;
            }

            var from = previous.Start;
            var to = next.End;
            var junction = next.Start;
            var direction = to - from;
            var span = direction.DistanceTo(Vector.Zero);
            if (span <= Tolerance.Epsilon)
                return false;
            var incoming = junction - from;
            var outgoing = to - junction;
            if (incoming.DotProduct(direction) <= 0 || outgoing.DotProduct(direction) <= 0)
                return false;
            var offset = System.Math.Abs(direction.X * incoming.Y - direction.Y * incoming.X) / span;
            return offset <= tolerance / 4;
        }

        public bool SameShape(Contour other, double tolerance)
        {
            if (Public.IsClosed != other.Public.IsClosed || Keys.Length != other.Keys.Length)
                return false;
            var lengthSlack = 2 * tolerance + 1e-4 * System.Math.Max(Public.Length, other.Public.Length);
            if (System.Math.Abs(Public.Length - other.Public.Length) > lengthSlack)
                return false;
            return SameBox(other, 2 * tolerance) && KeysMatch(Keys, other.Keys, tolerance);
        }

        public bool NearlySameShape(Contour other, double tolerance)
        {
            if (Public.IsClosed != other.Public.IsClosed)
                return false;
            var slack = 2 * tolerance;
            if (!SameBox(other, slack))
                return false;
            var lengthSlack = System.Math.Max(slack, 0.002 * System.Math.Max(Public.Length, other.Public.Length));
            return System.Math.Abs(Public.Length - other.Public.Length) <= lengthSlack;
        }

        private bool SameBox(Contour other, double slack) =>
            System.Math.Abs(BoxMin.X - other.BoxMin.X) <= slack
            && System.Math.Abs(BoxMin.Y - other.BoxMin.Y) <= slack
            && System.Math.Abs(BoxMax.X - other.BoxMax.X) <= slack
            && System.Math.Abs(BoxMax.Y - other.BoxMax.Y) <= slack;

        public bool SameDirection(Contour other)
        {
            if (Public.IsClosed && other.Public.IsClosed)
                return Public.Winding == other.Public.Winding;
            // Open: the same way when this path's first end is nearer the other's first end.
            return First.DistanceTo(other.First) + Last.DistanceTo(other.Last)
                <= First.DistanceTo(other.Last) + Last.DistanceTo(other.First);
        }

        private static bool KeysMatch(KeyPoint[] a, KeyPoint[] b, double tolerance)
        {
            var used = new bool[b.Length];
            foreach (var key in a)
            {
                var low = LowerBound(b, key.Tag, key.Point.X - tolerance);
                var best = -1;
                var bestDistance = double.MaxValue;
                for (var j = low; j < b.Length; j++)
                {
                    var candidate = b[j];
                    if (candidate.Tag != key.Tag || candidate.Point.X > key.Point.X + tolerance)
                        break;
                    if (used[j])
                        continue;
                    var distance = key.Point.DistanceTo(candidate.Point);
                    if (distance <= tolerance && distance < bestDistance)
                    {
                        best = j;
                        bestDistance = distance;
                    }
                }
                if (best < 0)
                    return false;
                used[best] = true;
            }
            return true;
        }

        private static int LowerBound(KeyPoint[] keys, int tag, double x)
        {
            var low = 0;
            var high = keys.Length;
            while (low < high)
            {
                var mid = (low + high) / 2;
                var key = keys[mid];
                if (key.Tag < tag || (key.Tag == tag && key.Point.X < x))
                    low = mid + 1;
                else
                    high = mid;
            }
            return low;
        }
    }

    /// <summary>Indexes points in square cells one search radius wide.</summary>
    private sealed class SpatialGrid
    {
        private readonly double cell;
        private readonly Dictionary<(long, long), List<int>> cells = new();

        public SpatialGrid(double radius)
        {
            cell = System.Math.Max(radius, 1e-9);
        }

        public void Add(Vector point, int index)
        {
            var key = Key(point);
            if (!cells.TryGetValue(key, out var list))
            {
                list = new List<int>();
                cells[key] = list;
            }
            list.Add(index);
        }

        /// <summary>Every index in the cell of <paramref name="point"/> and its eight neighbors.</summary>
        public IEnumerable<int> Near(Vector point)
        {
            var (x, y) = Key(point);
            for (var dx = -1L; dx <= 1; dx++)
            {
                for (var dy = -1L; dy <= 1; dy++)
                {
                    if (!cells.TryGetValue((x + dx, y + dy), out var list))
                        continue;
                    foreach (var index in list)
                        yield return index;
                }
            }
        }

        private (long, long) Key(Vector point) =>
            ((long)System.Math.Floor(point.X / cell), (long)System.Math.Floor(point.Y / cell));
    }
}
