using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using ModelContextProtocol.Server;
using OpenNest.Desktop;
using OpenNest.Diagnostics;

namespace OpenNest.Mcp.Tools
{
    /// <summary>The desktop's Nest > Validate Nest for the session: the pre-post review without a post (docs/post-verification.md).</summary>
    [McpServerToolType]
    public class ValidationTools
    {
        private readonly NestSession _session;

        public ValidationTools(NestSession session)
        {
            _session = session;
        }

        [McpServerTool(Name = "check_nest", Title = "Check Nest", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "Read-only: check one plate or all without posting, as the desktop's Validate Nest does: overlaps, part and edge "
                + "spacing, clamps, missing lead-ins, rapid crossings, cut order, pierce zones, common lines and part support. Also "
                + "each plate's cutting plan status and each drawing's required and nested quantity. An INCOMPLETE check is not a "
                + "clear one. post_nest still runs its own check, which adds what depends on the post. In the findings, plates and "
                + "parts are numbered from 1 (Plate 1 is plateIndex 0)."
        )]
        public string CheckNest(
            [Description("Index of the plate, or -1 for every plate")] int plateIndex = -1,
            CancellationToken cancellationToken = default
        )
        {
            if (plateIndex != -1 && !_session.TryGetPlate(plateIndex, out _, out var plateError))
                return plateError;
            var nest = _session.Nest;
            var indexes = plateIndex == -1 ? Enumerable.Range(0, nest.Plates.Count).ToList() : new List<int> { plateIndex };
            if (!indexes.Any(index => nest.Plates[index].Parts.Count > 0))
                return plateIndex == -1 ? "Error: no plate has parts; nothing to check." : $"Error: plate {plateIndex} has no parts; nothing to check.";

            var report = plateIndex == -1
                ? PostVerificationAnalyzer.Analyze(nest, cancellationToken)
                : PostVerificationAnalyzer.AnalyzePlate(nest, plateIndex, cancellationToken);

            var sb = new StringBuilder();
            sb.AppendLine($"Result: {Outcome(report)}");
            sb.Append(report.ToDisplayText("Nest check"));
            sb.AppendLine("Left to post_nest, which knows the post: whether it keeps this cut order, cut-off overcuts it cannot "
                + "write, and rapids it joins by leaving etch marks out.");
            sb.AppendLine("Cutting plans:");
            foreach (var index in indexes.Where(index => nest.Plates[index].Parts.Count > 0))
                sb.AppendLine($"  Plate {index + 1} (plateIndex {index}): {PlatePlanStatus.Of(nest.Plates[index]).Text}");
            AppendQuantities(sb, nest);
            return sb.ToString();
        }

        private static string Outcome(PostVerificationReport report)
        {
            if (report.Findings.Any(finding => finding.Kind == PostVerificationKind.Incomplete))
                return $"INCOMPLETE, not clear: some checks could not be made. {report.Findings.Count} finding(s).";
            return report.HasWarnings ? $"{report.Findings.Count} warning(s)." : "no warnings.";
        }

        // Counted from the plates, so a check changes no stored quantity.
        private static void AppendQuantities(StringBuilder sb, Nest nest)
        {
            sb.AppendLine("Quantities, all plates:");
            foreach (var drawing in nest.Drawings.Where(drawing => !drawing.IsCutOff))
            {
                var nested = nest.Plates.Sum(plate =>
                    plate.Quantity * plate.Parts.Count(part => part.IsProduced && ReferenceEquals(part.BaseDrawing, drawing)));
                var difference = nested - drawing.Quantity.Required;
                sb.AppendLine($"  {drawing.Name}: required {drawing.Quantity.Required}, nested {nested}"
                    + (difference == 0 ? "" : difference > 0 ? $" ({difference} over)" : $" ({-difference} short)"));
            }
        }
    }
}
