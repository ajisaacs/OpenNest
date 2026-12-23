using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenNest.Data;
using OpenNest.Engine.NestingEngines;

namespace OpenNest.Mcp.Database;

/// <summary>
/// The text the nest server tools answer with: error lines, one-line descriptions of drawings
/// and sets, and the listings of a set, a release and a nest's layout.
/// </summary>
internal static class NestServerText
{
    public const string SheetSizesHelp =
        "Candidate sheet sizes as WIDTHxLENGTH in the nest's units, e.g. [\"60x120\",\"72x144\"]: each is tried alone "
        + "and all together, and the best layout is kept. Omit for the nest's own plate size and options.";

    public static string Error(string message) => "Error: " + message;

    /// <summary>The refusal for a thickness that is given but is not a number greater than zero; null otherwise.</summary>
    public static string ThicknessRefusal(double? thickness) =>
        thickness is { } t && (!double.IsFinite(t) || t <= 0) ? Error("thickness must be a number greater than zero.") : null;

    /// <summary>The refusal for a time limit that is given but is not a usable number of seconds; null otherwise.</summary>
    public static string TimeLimitRefusal(double? seconds) =>
        seconds is { } s && !(s > 0 && s <= DeadlineNestingEngine.MaxLimit.TotalSeconds)
            ? Error("timeLimitSeconds must be a positive number of seconds.") : null;

    public const string AcceptReadWarningsHelp =
        "Save although parts of the saved nest could not be read (the warnings load_nest lists), which loses them for good";

    /// <summary>
    /// Why a nest read with <paramref name="warnings"/> is not saved over the record it was read
    /// from: what could not be read would be gone from it. Null without warnings or when
    /// <paramref name="accepted"/>.
    /// </summary>
    public static string ReadWarningsRefusal(string name, IReadOnlyList<string> warnings, bool accepted) =>
        accepted || warnings.Count == 0 ? null
            : $"parts of {name} could not be read, and saving over it would lose them for good:{Environment.NewLine}"
                + $"{WarningLines(warnings)}Nothing was saved. Pass acceptReadWarnings: true to save without them.";

    /// <summary>One line for each warning a nest was read with.</summary>
    public static string WarningLines(IEnumerable<string> warnings) =>
        string.Concat(warnings.Select(warning => $"  Warning: {Echo(warning)}{Environment.NewLine}"));

    /// <summary>The refusal for a name that is given but blank; null otherwise.</summary>
    public static string BlankNameRefusal(string name) =>
        name != null && name.Trim().Length == 0 ? Error("name cannot be blank.") : null;

    /// <summary>
    /// A name of an enum such as a status, as the nest server's queries read one (letters only,
    /// case ignored), after dropping spaces, dashes and underscores so "to be cut" reads as ToBeCut.
    /// </summary>
    public static bool TryParseName<T>(string text, out T value) where T : struct, Enum
    {
        value = default;
        var letters = new string((text ?? "").Where(c => c is not (' ' or '-' or '_')).ToArray());
        return letters.Length > 0
            && letters.All(char.IsAsciiLetter)
            && Enum.TryParse(letters, ignoreCase: true, out value)
            && Enum.IsDefined(value);
    }

    public static string NotAStatus(string text) =>
        $"'{text}' is not a status; use Draft, Quote, ToBeCut, HasBeenCut or Superseded.";

    public static string Blank(string text) => string.IsNullOrWhiteSpace(text) ? "(none)" : text;

    public static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    public static string Material(string name, string grade, double thickness, Units units) =>
        string.Join(" ", new[] { name, grade, $"{Number(thickness)} {(units == Units.Millimeters ? "mm" : "in")}" }
            .Where(s => !string.IsNullOrWhiteSpace(s)));

    public static string Size(DrawingGeometrySummary geometry) =>
        geometry is { IsMeasured: true } ? $" | {Number(geometry.Length)} x {Number(geometry.Width)}" : "";

    public static string Quoted(string text) => string.IsNullOrEmpty(text) ? "(blank)" : $"\"{Echo(text)}\"";

    /// <summary>
    /// Free text an answer repeats (notes, comments), with its lines after the first indented, so a
    /// note line that happens to start with <c>Error:</c> never reads as the answer's own failure
    /// line (<see cref="ToolErrorResults.IsErrorText"/>).
    /// </summary>
    public static string Echo(string text) => text.Replace("\n", "\n  ");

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

    public static string DescribeNest(NestRecord n) =>
        $"{n.Name} | id {n.Id} rev {n.Revision} | {NestStatuses.DisplayName(n.Status)} | customer {Blank(n.Customer)} | "
        + $"job {Blank(n.JobNumber)} | {Material(n.Material, n.MaterialGrade, n.Thickness, n.Units)} | "
        + $"{n.PlateCount} plate(s), {n.PartCount} part(s) | saved {n.SavedAt:yyyy-MM-dd HH:mm}";

    public static string FormatSet(DrawingSetRecord set)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{set.Name} | id {set.Id} | revision {set.Revision} | customer {Blank(set.Customer)}{(set.Archived ? " | archived" : "")}");
        sb.AppendLine($"Saved {set.SavedAt:yyyy-MM-dd HH:mm} by {Blank(set.SavedBy)}");
        if (set.Notes.Length > 0)
            sb.AppendLine($"Notes: {Echo(set.Notes)}");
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
            sb.AppendLine($"Notes: {Echo(release.Notes)}");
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
                    SheetSizes.Format(plate.Size), plate.Quantity, plate.Parts.Count(p => p.IsProduced),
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
