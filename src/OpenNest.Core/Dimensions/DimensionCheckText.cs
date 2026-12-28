using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// The wording of a dimension check, shared by every front end that shows one.
    /// </summary>
    public static class DimensionCheckText
    {
        public const string NoDimensions = "There are no dimensions here to check.";

        public static string Status(DimensionFinding finding)
        {
            var status = finding.Status switch
            {
                DimensionStatus.Matches when finding.Scale is { } scale =>
                    $"{DrawnSize(scale)} size (drawn at {DimensionScale.LabelOf(scale)})",
                DimensionStatus.Matches => "Matches",
                DimensionStatus.Differs => $"Differs{AtScale(finding)}",
                DimensionStatus.NotToScale => "Not to scale",
                DimensionStatus.Shortened => "View is shortened with break lines",
                _ => $"Not verified: {finding.Reason}",
            };
            return finding.IsReference ? $"{status} (reference)" : status;
        }

        /// <summary>
        /// The one line for a scale: what cutting its views as drawn would give, and how to
        /// make them full size.
        /// </summary>
        public static string Status(DimensionScale scale) =>
            $"Drawn at {scale.Label}, so it would be cut at {DrawnSize(scale.Ratio).ToLowerInvariant()} "
            + "size. Use Tools > Scale... to make it full size";

        // "Half", "Double" or "0.25 times": what is drawn against the size its dimensions state.
        private static string DrawnSize(double scale) =>
            DimensionScale.LabelOf(scale) switch
            {
                "1:2" => "Half",
                "2:1" => "Double",
                _ => $"{DimensionScale.DrawnSizeOf(scale)} times",
            };

        // The size drawn is listed beside what the drawing says. When the file states a scale
        // for the dimension, it is compared at that scale instead.
        private static string AtScale(DimensionFinding finding) =>
            finding is { Drawn: { } drawn, Measured: { } measured }
            && drawn > 0
            && DimensionScale.IsScale(measured / drawn)
                ? $": {finding.MeasuredText} at {DimensionScale.LabelOf(measured / drawn)}"
                : "";

        /// <summary>"6 dimensions", how many are drawn to a scale.</summary>
        public static string Counted(DimensionScale scale) =>
            scale.Count == 1 ? "1 dimension" : $"{scale.Count} dimensions";

        /// <summary>
        /// What a drawing is flagged for, such as "2 dimensions differ, drawn at 1:2, view
        /// shortened"; null
        /// when it is not flagged.
        /// </summary>
        public static string Flagged(DimensionCheckResult result)
        {
            var parts = new List<string>();
            if (Differing(result) is { } differing)
                parts.Add(differing);
            if (result.Scales.Count > 0)
                parts.Add($"drawn at {Listed(result.Scales.Select(s => s.Label).ToList())}");
            if (result.Shortened > 0)
                parts.Add("view shortened");
            return parts.Count > 0 ? string.Join(", ", parts) : null;
        }

        /// <summary>"2 dimensions differ", or null when none does.</summary>
        public static string Differing(DimensionCheckResult result) =>
            result.Differing switch
            {
                0 => null,
                1 => "1 dimension differs",
                var count => $"{count} dimensions differ",
            };

        // "1:2", "1:2 and 1:4", "2:1, 1:2 and 1:4".
        private static string Listed(IReadOnlyList<string> items) =>
            items.Count == 1
                ? items[0]
                : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";

        /// <summary>
        /// One line for the whole drawing. Nothing verified is said outright, so an unchecked
        /// drawing never reads as a clear one.
        /// </summary>
        public static string Summary(DimensionCheckResult result)
        {
            var total = result.Findings.Count;
            if (total == 0)
                return NoDimensions;
            if (result.Verified == 0 && result.Shortened == 0)
                return total == 1
                    ? "The file's 1 dimension could not be verified."
                    : $"None of the file's {total} dimensions could be verified.";

            var scaled = result.Scales.Sum(scale => scale.Count);
            var matching = result.Verified - result.Differing - scaled;
            var parts = new List<string> { matching == 1 ? "1 matches" : $"{matching} match" };
            if (scaled > 0)
                parts.Add($"{scaled} not full size");
            if (result.Differing > 0)
                parts.Add(result.Differing == 1 ? "1 differs" : $"{result.Differing} differ");
            if (result.Shortened > 0)
                parts.Add($"{result.Shortened} across a shortened view");
            if (result.NotVerified > 0)
                parts.Add($"{result.NotVerified} not verified");
            var counted = total == 1 ? "1 dimension" : $"{total} dimensions";
            return $"{counted}: {string.Join(", ", parts)}. "
                + "Values are compared at the precision the drawing shows.";
        }

        /// <summary>
        /// The question asked before flagged drawings are accepted; null when none of
        /// <paramref name="drawings"/> is flagged.
        /// </summary>
        public static string AcceptQuestion(
            IEnumerable<(string Name, DimensionCheckResult Result)> drawings
        )
        {
            var lines = drawings
                .Where(d => d.Result.Issues > 0)
                .Select(d => $"    {d.Name}: {Flagged(d.Result)}")
                .ToList();
            if (lines.Count == 0)
                return null;

            var subject = lines.Count == 1
                ? "This drawing's dimensions do not agree with its geometry:"
                : "These drawings' dimensions do not agree with their geometry:";
            return $"{subject}\n\n{string.Join("\n", lines)}\n\n"
                + "Parts are cut as drawn, not as dimensioned. Accept anyway?";
        }
    }
}
