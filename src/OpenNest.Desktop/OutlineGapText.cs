using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenNest.Desktop;

/// <summary>What both desktops tell the user about drawings whose outlines do not close.</summary>
public static class OutlineGapText
{
    /// <summary>The menu item, the Plan Cutting button and the title of their messages.</summary>
    public const string FixCommand = "Fix Drawing";

    private const int MaximumLines = 8;

    /// <summary>The Drawings list's warning for <paramref name="gaps"/>, or null when there are none.</summary>
    public static string Warning(IReadOnlyList<OutlineGap> gaps, Units units) => gaps.Count switch
    {
        0 => null,
        1 => $"Open outline: {Length(gaps[0].Size, units)} gap",
        _ => $"{gaps.Count} open outlines",
    };

    /// <summary>The warning's tooltip: what it means and what to do.</summary>
    public static string Tip(IReadOnlyList<OutlineGap> gaps, Units units) => gaps.Count == 0
        ? null
        : $"{Warning(gaps, units)}. Plan Cutting can't cut this drawing until its outline closes. "
            + (gaps.Any(gap => gap.CanFix) ? $"Right-click it and choose {FixCommand}." : "Fix it in CAD.");

    /// <summary>What Fix Drawing asks before it closes the gaps in <paramref name="reports"/>.</summary>
    public static string Question(IReadOnlyList<OutlineGapReport> reports, Units units)
    {
        ArgumentNullException.ThrowIfNull(reports);
        var fixes = reports.SelectMany(report => report.Gaps.Where(gap => gap.CanFix)
            .Select(gap => $"{report.Drawing.Name}: move the end at {Point(gap.End)} by {Length(gap.Size, units)}")).ToList();
        var left = reports.SelectMany(report => report.Gaps.Where(gap => !gap.CanFix)
            .Select(gap => Describe(report.Drawing, gap, units))).ToList();
        var updated = reports.Sum(report => report.UpdatedParts);
        var kept = reports.Sum(report => report.KeptParts);

        var paragraphs = new List<string> { $"Close {Count(fixes.Count, "gap")}?", Lines(fixes) };
        paragraphs.Add(updated == 0
            ? "No parts move."
            : $"{Count(updated, "placed part")} will use the closed outline. No parts move.");
        if (kept > 0)
            paragraphs.Add($"{Count(kept, "part")} with lead-ins will not change. Plan their cutting again; "
                + "unlock any locked lead-ins first.");
        if (left.Count > 0)
            paragraphs.Add("These will still be open:\n" + Lines(left));
        if (reports.Any(report => report.Drawing.Library != null))
            paragraphs.Add("The Drawing Library's copy keeps the gap until you save the fixed drawing there.");
        return string.Join("\n\n", paragraphs);
    }

    /// <summary>What Fix Drawing says when it can close none of <paramref name="report"/>'s gaps.</summary>
    public static string CannotFix(OutlineGapReport report, Units units)
    {
        ArgumentNullException.ThrowIfNull(report);
        return "OpenNest can't close these gaps:\n\n"
            + Lines(report.Gaps.Select(gap => Describe(report.Drawing, gap, units)).ToList());
    }

    /// <summary>A gap's size without an exponent: "0.00001 in".</summary>
    private static string Length(double size, Units units)
    {
        var text = size < 0.001
            ? size.ToString("0.000000", CultureInfo.CurrentCulture).TrimEnd('0')
            : size.ToString("0.####", CultureInfo.CurrentCulture);
        return $"{text} {UnitsHelper.GetShortString(units)}";
    }

    private static string Describe(Drawing drawing, OutlineGap gap, Units units) =>
        $"{drawing.Name}: {Length(gap.Size, units)} at {Point(gap.End)}. {gap.Refusal}";

    private static string Point(Geometry.Vector point) =>
        string.Create(CultureInfo.CurrentCulture, $"X {point.X:0.###}, Y {point.Y:0.###}");

    private static string Lines(IReadOnlyList<string> lines) => string.Join("\n",
        lines.Count <= MaximumLines
            ? lines
            : lines.Take(MaximumLines).Append($"... and {lines.Count - MaximumLines} more."));

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
