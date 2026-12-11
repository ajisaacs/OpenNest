using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenNest.Data;

namespace OpenNest.Mcp.Database;

/// <summary>
/// The text the nest server tools answer with: error lines, one-line descriptions of drawings
/// and sets, and the listings of a set, a release and a nest's layout.
/// </summary>
internal static class NestServerText
{
    public const string SheetSizesHelp =
        "Optional candidate sheet sizes as WIDTHxLENGTH in the nest's units, e.g. [\"60x120\",\"72x144\"]. "
        + "Each size is tried alone and, for two or more, all together as plate options; the layout leaving the "
        + "fewest parts unplaced, then using the fewest sheets, then the least sheet area, is kept. "
        + "Omit to nest on the nest defaults' plate size and options, as the desktop does.";

    public static string Error(string message) => "Error: " + message;

    public static string Blank(string text) => string.IsNullOrWhiteSpace(text) ? "(none)" : text;

    public static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    public static string Material(string name, string grade, double thickness, Units units) =>
        string.Join(" ", new[] { name, grade, $"{Number(thickness)} {(units == Units.Millimeters ? "mm" : "in")}" }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

    public static string Size(DrawingGeometrySummary geometry) =>
        geometry is { IsMeasured: true } ? $" | {Number(geometry.Length)} x {Number(geometry.Width)}" : "";

    public static string Quoted(string text) => string.IsNullOrEmpty(text) ? "(blank)" : $"\"{text}\"";

    public static string Similar(IEnumerable<string> names)
    {
        var list = names.Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        return list.Count == 0 ? "" : " Similar: " + string.Join(", ", list) + ".";
    }

    // A search result: the page's position in the matches, then one line per record.
    public static string FormatPage<T>(IBrowsePage page, IEnumerable<T> items, string noun, Func<T, string> describe)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{page.ItemCount} of {page.Total} {noun} (offset {page.Offset}):");
        foreach (var item in items)
            sb.AppendLine("- " + describe(item));
        return sb.ToString();
    }

    public static string DescribeDrawing(DrawingLibraryRecord d) =>
        $"{d.Name} | id {d.Id} rev {d.Revision} | customer {Blank(d.Customer)} | "
        + $"{Material(d.MaterialName, d.MaterialGrade, d.Thickness, d.Units)} {d.CutType.ToString().ToLowerInvariant()}"
        + Size(d.Geometry) + (d.Archived ? " | archived" : "");

    public static string DescribeSet(DrawingSetRecord s) =>
        $"{s.Name} | id {s.Id} rev {s.Revision} | customer {Blank(s.Customer)} | {s.MemberCount} member(s)"
        + (s.Archived ? " | archived" : "");

    public static string FormatSet(DrawingSetRecord set)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{set.Name} | id {set.Id} | revision {set.Revision} | customer {Blank(set.Customer)}{(set.Archived ? " | archived" : "")}");
        sb.AppendLine($"Saved {set.SavedAt:yyyy-MM-dd HH:mm} by {Blank(set.SavedBy)}");
        if (set.Notes.Length > 0)
            sb.AppendLine($"Notes: {set.Notes}");
        sb.AppendLine($"Members ({set.Members.Count}), quantity per kit:");
        foreach (var member in set.Members)
            sb.AppendLine(member.Drawing == null
                ? $"- x{member.Quantity} drawing {member.DrawingId} (not in the library)"
                : $"- x{member.Quantity} {DescribeDrawing(member.Drawing)}");
        return sb.ToString();
    }

    public static string FormatRelease(SetReleaseRecord release)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Release {release.Id} | {release.ReleasedAt:yyyy-MM-dd HH:mm} by {Blank(release.ReleasedBy)}"
            + (release.IsUndone ? $" | undone {release.UndoneAt:yyyy-MM-dd HH:mm} by {Blank(release.UndoneBy)}" : ""));
        if (release.Notes.Length > 0)
            sb.AppendLine($"Notes: {release.Notes}");
        foreach (var line in release.Sets)
            sb.AppendLine($"Set {Blank(line.SetName)} (id {line.SetId} rev {line.SetRevision}) x {line.Quantity}");
        foreach (var line in release.Drawings)
            sb.AppendLine($"Drawing {Blank(line.DrawingName)} (id {line.DrawingId}) x {line.Quantity}");
        foreach (var nest in release.Nests)
            sb.AppendLine($"Nest {nest.Nest?.Name ?? "?"} | id {nest.NestId} | {nest.Kind} | revision {(nest.RevisionBefore is { } before ? before + " -> " : "")}{nest.RevisionAfter}"
                + $" | {Material(nest.MaterialName, nest.MaterialGrade, nest.Thickness, nest.Units)}"
                + (nest.Undo is { } undo ? $" | undo: {undo}" : ""));
        return sb.ToString();
    }

    public static void AppendLayout(StringBuilder sb, Nest nest, string indent)
    {
        var trial = SheetSizeTrials.Measure(nest, null, nest.Plates.Count > 0, "");
        if (nest.Plates.Count == 0)
            sb.AppendLine($"{indent}Not nested: no sheets.");
        else
        {
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "{0}Sheets: {1} physical, {2:0.##} sq total, {3:P1} used", indent, trial.Sheets, trial.SheetArea, trial.Utilization));
            for (var i = 0; i < nest.Plates.Count; i++)
            {
                var plate = nest.Plates[i];
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}  Plate {1}: {2} x{3}, {4} part(s) each, {5:P1} used{6}", indent, i + 1,
                    SheetSizes.Format(plate.Size), plate.Quantity, plate.Parts.Count(p => !p.BaseDrawing.IsCutOff),
                    plate.Utilization(),
                    plate.StockItemCodes.Count > 0 ? $", ledger {string.Join(",", plate.StockItemCodes)}" : ""));
            }
        }
        var drawings = nest.Drawings.Where(d => !d.IsCutOff).ToList();
        sb.AppendLine($"{indent}Parts: {drawings.Sum(d => d.Quantity.Required)} required, {drawings.Sum(d => System.Math.Min(d.Quantity.Nested, d.Quantity.Required))} nested");
        var unplaced = drawings.Where(d => d.Quantity.Remaining > 0).ToList();
        if (unplaced.Count > 0)
            sb.AppendLine($"{indent}Unplaced: " + string.Join(", ", unplaced.Select(d => $"{d.Name} x{d.Quantity.Remaining}")));
    }
}
