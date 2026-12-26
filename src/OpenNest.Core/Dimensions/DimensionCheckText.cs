using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// The wording of a dimension check, shared by every front end that shows one.
    /// </summary>
    public static class DimensionCheckText
    {
        public const string NoDimensions = "The file draws no dimensions.";

        public static string Status(DimensionFinding finding)
        {
            var status = finding.Status switch
            {
                DimensionStatus.Matches => "Matches",
                DimensionStatus.Differs => "Differs",
                DimensionStatus.NotToScale => "Not to scale",
                _ => $"Not verified: {finding.Reason}",
            };
            return finding.IsReference ? $"{status} (reference)" : status;
        }

        /// <summary>"2 dimensions differ", or null when none does.</summary>
        public static string Differing(DimensionCheckResult result) =>
            result.Differing switch
            {
                0 => null,
                1 => "1 dimension differs",
                var count => $"{count} dimensions differ",
            };

        /// <summary>
        /// One line for the whole drawing. Nothing verified is said outright, so an unchecked
        /// drawing never reads as a clear one.
        /// </summary>
        public static string Summary(DimensionCheckResult result)
        {
            var total = result.Findings.Count;
            if (total == 0)
                return NoDimensions;
            if (result.Verified == 0)
                return total == 1
                    ? "The file's 1 dimension could not be verified."
                    : $"None of the file's {total} dimensions could be verified.";

            var matching = result.Verified - result.Differing;
            var parts = new List<string> { matching == 1 ? "1 matches" : $"{matching} match" };
            if (result.Differing > 0)
                parts.Add(result.Differing == 1 ? "1 differs" : $"{result.Differing} differ");
            if (result.NotVerified > 0)
                parts.Add($"{result.NotVerified} not verified");
            var counted = total == 1 ? "1 dimension" : $"{total} dimensions";
            return $"{counted}: {string.Join(", ", parts)}. "
                + "Values are compared at the precision the drawing shows.";
        }

        /// <summary>
        /// The question asked before drawings with differing dimensions are accepted; null when
        /// none of <paramref name="drawings"/> has one.
        /// </summary>
        public static string AcceptQuestion(
            IEnumerable<(string Name, DimensionCheckResult Result)> drawings
        )
        {
            var lines = drawings
                .Where(d => d.Result.Differing > 0)
                .Select(d => $"    {d.Name}: {Differing(d.Result)}")
                .ToList();
            if (lines.Count == 0)
                return null;

            var subject = lines.Count == 1
                ? "This drawing has dimensions that differ from its geometry:"
                : "These drawings have dimensions that differ from their geometry:";
            return $"{subject}\n\n{string.Join("\n", lines)}\n\n"
                + "Parts are cut as drawn, not as dimensioned. Accept anyway?";
        }
    }
}
