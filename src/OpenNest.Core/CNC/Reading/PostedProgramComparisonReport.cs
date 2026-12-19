using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace OpenNest.CNC.Reading;

/// <summary>Writes a <see cref="PostedProgramComparisonResult"/> as plain text or CSV.</summary>
public static class PostedProgramComparisonReport
{
    /// <summary>How many rows each contour list shows in the text report; the CSV has them all.</summary>
    public const int TextListLimit = 200;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>
    /// A report for a terminal: totals, sheets, the contour-matching summary, pairs that differ in
    /// condition, compensation or direction, and the contours only one program cuts.
    /// <paramref name="extraRows"/> adds rows the caller computed elsewhere (such as estimated cut
    /// time) to the end of the totals table.
    /// </summary>
    public static string ToText(
        PostedProgramComparisonResult r,
        IReadOnlyList<(string Label, string A, string B)> extraRows = null)
    {
        ArgumentNullException.ThrowIfNull(r);
        var text = new StringBuilder();
        var unit = UnitsHelper.GetShortString(r.Units);

        text.AppendLine("Posted program comparison");
        text.AppendLine($"  A: {r.LabelA}{Describe(r.A)}{HashOf(r.A)}");
        text.AppendLine($"  B: {r.LabelB}{Describe(r.B)}{HashOf(r.B)}");
        text.AppendLine(Format($"  Units: {unit}    Match tolerance: {r.Tolerance:0.####} {unit}"));
        text.AppendLine();

        if (r.Notes.Count > 0)
        {
            text.AppendLine("Notes");
            foreach (var note in r.Notes)
                text.AppendLine($"  - {note}");
            text.AppendLine();
        }

        AppendTotals(text, r, unit, extraRows);
        AppendSheets(text, r);
        AppendMatching(text, r, unit);
        AppendDifferences(text, r);
        AppendUnmatched(text, $"Only in A ({r.LabelA})", r.UnmatchedA);
        AppendUnmatched(text, $"Only in B ({r.LabelB})", r.UnmatchedB);
        return text.ToString();
    }

    /// <summary>
    /// One row per matched pair, then one per contour only one program cuts, with invariant-culture
    /// numbers. Sheet, rank and cut numbers are 1-based.
    /// </summary>
    public static string ToCsv(PostedProgramComparisonResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(",",
            "Sheet", "Status", "PartA", "PartB", "LineA", "LineB", "CutA", "CutB", "KindA", "KindB",
            "Closed", "CenterX", "CenterY", "LengthA", "LengthB",
            "PierceAX", "PierceAY", "PierceBX", "PierceBY", "PierceDistance",
            "LeadinA", "LeadinB", "WindingA", "WindingB", "SameDirection",
            "CompensationA", "CompensationB", "ConditionA", "ConditionB", "RankA", "RankB", "RankDifference"));

        foreach (var pair in r.Pairs)
        {
            csv.AppendLine(Row(pair.A, pair.B, pair.Match.ToString(), pair));
        }
        foreach (var contour in r.UnmatchedA)
            csv.AppendLine(Row(contour, null, "OnlyA", null));
        foreach (var contour in r.UnmatchedB)
            csv.AppendLine(Row(null, contour, "OnlyB", null));
        return csv.ToString();
    }

    private static string Row(PostedContour a, PostedContour b, string status, PostedContourPair pair)
    {
        var any = a ?? b;
        var fields = new[]
        {
            (any.SheetIndex + 1).ToString(Invariant),
            status,
            Csv(a?.PartName),
            Csv(b?.PartName),
            a?.Cut.FirstLine.ToString(Invariant) ?? "",
            b?.Cut.FirstLine.ToString(Invariant) ?? "",
            a != null ? (a.CutIndex + 1).ToString(Invariant) : "",
            b != null ? (b.CutIndex + 1).ToString(Invariant) : "",
            a?.Cut.Kind.ToString() ?? "",
            b?.Cut.Kind.ToString() ?? "",
            any.IsClosed ? "true" : "false",
            Number(any.Center.X),
            Number(any.Center.Y),
            a != null ? Number(a.Length) : "",
            b != null ? Number(b.Length) : "",
            a != null ? Number(a.Pierce.X) : "",
            a != null ? Number(a.Pierce.Y) : "",
            b != null ? Number(b.Pierce.X) : "",
            b != null ? Number(b.Pierce.Y) : "",
            pair != null ? Number(pair.PierceDistance) : "",
            a != null ? Number(a.LeadinLength) : "",
            b != null ? Number(b.LeadinLength) : "",
            a?.Winding.ToString() ?? "",
            b?.Winding.ToString() ?? "",
            pair != null ? (pair.SameDirection ? "true" : "false") : "",
            a?.Cut.Compensation.ToString() ?? "",
            b?.Cut.Compensation.ToString() ?? "",
            Csv(a?.Cut.Condition),
            Csv(b?.Cut.Condition),
            pair?.RankA.ToString(Invariant) ?? "",
            pair?.RankB.ToString(Invariant) ?? "",
            pair?.RankDifference.ToString(Invariant) ?? "",
        };
        return string.Join(",", fields);
    }

    private static string Csv(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static string Number(double value) => value.ToString("0.######", Invariant);

    // ---- Text sections ----

    private static string HashOf(PostedProgram program) =>
        string.IsNullOrEmpty(program.Sha256) ? "" : $"  SHA-256 {PostedProgramFiles.Short(program.Sha256)}";

    private static string Describe(PostedProgram program)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(program.Name))
            parts.Add(program.Name);
        if (!string.IsNullOrWhiteSpace(program.MaterialCode))
            parts.Add(program.MaterialCode);
        if (program.Thickness > 0)
            parts.Add(Format($"{program.Thickness:0.####} thick"));
        return parts.Count == 0 ? "" : $"  ({string.Join(", ", parts)})";
    }

    private static void AppendTotals(
        StringBuilder text,
        PostedProgramComparisonResult r,
        string unit,
        IReadOnlyList<(string Label, string A, string B)> extraRows)
    {
        text.AppendLine("Totals: A and B count each layout once; x qty counts every sheet cut");
        var a = r.TotalsA;
        var b = r.TotalsB;
        var runA = r.RunTotalsA;
        var runB = r.RunTotalsB;
        var rows = new List<string[]>
        {
            new[] { "", "A", "B", "B-A", "A x qty", "B x qty" },
            Counts("Sheets", a.Sheets, b.Sheets, runA.Sheets, runB.Sheets),
            Counts("Parts", a.Parts, b.Parts, runA.Parts, runB.Parts),
            Counts("Cuts", a.Cuts, b.Cuts, runA.Cuts, runB.Cuts),
        };
        foreach (var kind in Enum.GetValues<PostedCutKind>())
        {
            rows.Add(Counts($"  {kind}",
                a.CutsByKind.GetValueOrDefault(kind), b.CutsByKind.GetValueOrDefault(kind),
                runA.CutsByKind.GetValueOrDefault(kind), runB.CutsByKind.GetValueOrDefault(kind)));
        }
        rows.Add(new[] { "Cuts by condition", "", "", "", "", "" });
        foreach (var condition in a.CutsByCondition.Keys.Union(b.CutsByCondition.Keys)
                     .OrderBy(key => key, StringComparer.Ordinal))
        {
            rows.Add(Counts($"  {condition}",
                a.CutsByCondition.GetValueOrDefault(condition), b.CutsByCondition.GetValueOrDefault(condition),
                runA.CutsByCondition.GetValueOrDefault(condition), runB.CutsByCondition.GetValueOrDefault(condition)));
        }
        rows.Add(Counts("Pierces", a.Pierces, b.Pierces, runA.Pierces, runB.Pierces));
        rows.Add(Counts("Etch marks", a.EtchMarks, b.EtchMarks, runA.EtchMarks, runB.EtchMarks));
        rows.Add(Lengths($"Cut length ({unit})", a.CutLength, b.CutLength, runA.CutLength, runB.CutLength));
        rows.Add(Lengths($"Lead-in length ({unit})", a.LeadinLength, b.LeadinLength, runA.LeadinLength, runB.LeadinLength));
        rows.Add(Lengths($"Lead-out length ({unit})", a.LeadoutLength, b.LeadoutLength, runA.LeadoutLength, runB.LeadoutLength));
        rows.Add(Lengths($"Etch length ({unit})", a.EtchLength, b.EtchLength, runA.EtchLength, runB.EtchLength));
        rows.Add(Lengths($"Rapid length between cuts ({unit})", a.RapidLength, b.RapidLength, runA.RapidLength, runB.RapidLength));
        rows.Add(Lengths($"Rapid from 0,0 to first pierce ({unit})",
            a.FirstRapidLength, b.FirstRapidLength, runA.FirstRapidLength, runB.FirstRapidLength));
        rows.Add(Counts("Head raises", a.HeadRaises, b.HeadRaises, runA.HeadRaises, runB.HeadRaises));
        rows.Add(new[]
        {
            $"Longest rapid without raise ({unit})",
            Length(a.LongestUnraisedRapid),
            Length(b.LongestUnraisedRapid),
            SignedLength(b.LongestUnraisedRapid - a.LongestUnraisedRapid),
            "(max)",
            "(max)",
        });
        if (extraRows != null)
        {
            foreach (var (label, valueA, valueB) in extraRows)
                rows.Add(new[] { label ?? "", valueA ?? "", valueB ?? "", "", "", "" });
        }

        AppendTable(text, rows);
        text.AppendLine();
    }

    private static string[] Counts(string label, int a, int b, int runA, int runB) => new[]
    {
        label,
        a.ToString(Invariant),
        b.ToString(Invariant),
        SignedCount(b - a),
        runA.ToString(Invariant),
        runB.ToString(Invariant),
    };

    private static string[] Lengths(string label, double a, double b, double runA, double runB) => new[]
    {
        label, Length(a), Length(b), SignedLength(b - a), Length(runA), Length(runB),
    };

    private static void AppendSheets(StringBuilder text, PostedProgramComparisonResult r)
    {
        text.AppendLine("Sheets (each layout once)");
        var rows = new List<string[]>
        {
            new[]
            {
                "#", "Size A", "Size B", "Qty A", "Qty B", "Cuts A", "Cuts B", "Matched", "Only A",
                "Only B", "Cut len A", "Cut len B", "Rapid A", "Rapid B", "Same rank", "Mean |drank|",
            },
        };
        foreach (var sheet in r.Sheets)
        {
            rows.Add(new[]
            {
                (sheet.Index + 1).ToString(Invariant),
                Size(sheet.SheetA, 1),
                Size(sheet.SheetB, r.ScaleB),
                sheet.SheetA?.Quantity.ToString(Invariant) ?? "-",
                sheet.SheetB?.Quantity.ToString(Invariant) ?? "-",
                sheet.StatsA.Cuts.ToString(Invariant),
                sheet.StatsB.Cuts.ToString(Invariant),
                sheet.Matched.ToString(Invariant),
                sheet.OnlyA.ToString(Invariant),
                sheet.OnlyB.ToString(Invariant),
                Length(sheet.StatsA.CutLength),
                Length(sheet.StatsB.CutLength),
                Length(sheet.StatsA.RapidLength),
                Length(sheet.StatsB.RapidLength),
                Percent(sheet.Order.SameRankFraction, sheet.Order.Pairs),
                sheet.Order.Pairs == 0 ? "-" : sheet.Order.MeanAbsRankDifference.ToString("0.00", Invariant),
            });
        }
        AppendTable(text, rows);
        text.AppendLine();
    }

    private static string Size(PostedSheet sheet, double scale) =>
        sheet == null ? "-" : Format($"{sheet.Length * scale:0.###} x {sheet.Width * scale:0.###}");

    private static void AppendMatching(StringBuilder text, PostedProgramComparisonResult r, string unit)
    {
        var matched = r.Pairs.Count;
        text.AppendLine("Contour matching");
        text.AppendLine($"  Matched: {matched} of {r.ContoursA} in A, {matched} of {r.ContoursB} in B"
            + $" ({matched - r.NearMatched} exact, {r.NearMatched} near)");
        text.AppendLine($"  Only in A: {r.UnmatchedA.Count}    Only in B: {r.UnmatchedB.Count}");
        text.AppendLine($"  Condition differs: {r.ConditionDifferences}");
        text.AppendLine($"  Compensation differs: {r.CompensationDifferences}");
        text.AppendLine($"  Direction differs: {r.DirectionDifferences}");
        var meanPierce = matched == 0 ? 0 : r.Pairs.Average(pair => pair.PierceDistance);
        text.AppendLine(Format(
            $"  Pierce moved more than {r.Tolerance:0.####} {unit}: {r.PiercesMoved} (max {r.MaxPierceDistance:0.####}, mean {meanPierce:0.####})"));
        text.AppendLine(Format($"  Lead-in length differs more than {r.Tolerance:0.####} {unit}: {r.LeadinDifferences}"));
        var order = r.Order;
        var spearman = order.Spearman is double rho ? rho.ToString("0.000", Invariant) : "-";
        text.AppendLine(Format(
            $"  Cut order: same rank {order.SameRank} of {order.Pairs} ({Percent(order.SameRankFraction, order.Pairs)}), mean |rank difference| {order.MeanAbsRankDifference:0.00}, max {order.MaxAbsRankDifference}, Spearman {spearman}"));
        text.AppendLine("  (ranks count only matched contours, in each program's cut order on the sheet)");
        text.AppendLine();
    }

    private static void AppendDifferences(StringBuilder text, PostedProgramComparisonResult r)
    {
        var differing = r.Pairs
            .Where(pair => !pair.SameCondition || !pair.SameCompensation || !pair.SameDirection)
            .ToList();
        text.AppendLine($"Matched contours cut differently: {differing.Count} (condition, compensation or direction)");
        if (differing.Count == 0)
        {
            text.AppendLine();
            return;
        }

        var rows = new List<string[]>
        {
            new[]
            {
                "Sheet", "Part A", "Line A", "Line B", "Cond A", "Cond B", "Comp A", "Comp B",
                "Dir A", "Dir B", "Rank A", "Rank B",
            },
        };
        foreach (var pair in differing.Take(TextListLimit))
        {
            rows.Add(new[]
            {
                (pair.A.SheetIndex + 1).ToString(Invariant),
                pair.A.PartName,
                pair.A.Cut.FirstLine.ToString(Invariant),
                pair.B.Cut.FirstLine.ToString(Invariant),
                Blank(pair.A.Cut.Condition),
                Blank(pair.B.Cut.Condition),
                pair.A.Cut.Compensation.ToString(),
                pair.B.Cut.Compensation.ToString(),
                Winding(pair.A.Winding),
                Winding(pair.B.Winding),
                pair.RankA.ToString(Invariant),
                pair.RankB.ToString(Invariant),
            });
        }
        AppendTable(text, rows, 1);
        if (differing.Count > TextListLimit)
            text.AppendLine($"  ... and {differing.Count - TextListLimit} more (see the CSV)");
        text.AppendLine();
    }

    private static void AppendUnmatched(StringBuilder text, string title, IReadOnlyList<PostedContour> contours)
    {
        text.AppendLine($"{title}: {contours.Count}");
        if (contours.Count == 0)
        {
            text.AppendLine();
            return;
        }

        var rows = new List<string[]>
        {
            new[] { "Sheet", "Cut", "Part", "Line", "Kind", "Shape", "Center X", "Center Y", "Length" },
        };
        foreach (var contour in contours.Take(TextListLimit))
        {
            rows.Add(new[]
            {
                (contour.SheetIndex + 1).ToString(Invariant),
                (contour.CutIndex + 1).ToString(Invariant),
                contour.PartName,
                contour.Cut.FirstLine.ToString(Invariant),
                contour.Cut.Kind.ToString(),
                contour.IsClosed ? "closed" : "open",
                contour.Center.X.ToString("0.###", Invariant),
                contour.Center.Y.ToString("0.###", Invariant),
                Length(contour.Length),
            });
        }
        AppendTable(text, rows, 2, 4, 5);
        if (contours.Count > TextListLimit)
            text.AppendLine($"  ... and {contours.Count - TextListLimit} more (see the CSV)");
        text.AppendLine();
    }

    /// <summary>
    /// Two-space indent; the first column and <paramref name="leftColumns"/> left-aligned, the
    /// rest right-aligned.
    /// </summary>
    private static void AppendTable(StringBuilder text, List<string[]> rows, params int[] leftColumns)
    {
        var columns = rows.Max(row => row.Length);
        var widths = new int[columns];
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++)
                widths[i] = System.Math.Max(widths[i], row[i]?.Length ?? 0);
        }

        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var line = new StringBuilder("  ");
            for (var i = 0; i < columns; i++)
            {
                var cell = i < row.Length ? row[i] ?? "" : "";
                if (i > 0)
                    line.Append("  ");
                line.Append(i == 0 || leftColumns.Contains(i) ? cell.PadRight(widths[i]) : cell.PadLeft(widths[i]));
            }
            text.AppendLine(line.ToString().TrimEnd());
            if (index == 0)
                text.AppendLine("  " + new string('-', widths.Sum() + 2 * (columns - 1)));
        }
    }

    private static string Length(double value) => value.ToString("0.000", Invariant);

    private static string SignedLength(double value) =>
        System.Math.Abs(value) < 0.0005 ? "0.000" : value.ToString("+0.000;-0.000", Invariant);

    private static string SignedCount(int value) => value == 0 ? "0" : value.ToString("+0;-0", Invariant);

    private static string Percent(double fraction, int count) =>
        count == 0 ? "-" : (fraction * 100).ToString("0.0", Invariant) + "%";

    private static string Blank(string condition) => string.IsNullOrWhiteSpace(condition) ? "-" : condition;

    private static string Winding(PostedWinding winding) => winding switch
    {
        PostedWinding.Clockwise => "CW",
        PostedWinding.CounterClockwise => "CCW",
        _ => "open",
    };

    private static string Format(FormattableString value) => value.ToString(Invariant);
}
