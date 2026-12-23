using System.ComponentModel;
using System.Linq;
using System.Text;
using ModelContextProtocol.Server;
using OpenNest.Engine.Fill;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    [McpServerToolType]
    public class InspectionTools
    {
        private readonly NestSession _session;

        public InspectionTools(NestSession session)
        {
            _session = session;
        }

        [McpServerTool(Name = "inspect_plate", Title = "Inspect Plate", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "Read-only: get detailed information about a plate including dimensions, part count, utilization, "
                + "remnants, drawing breakdown and cut-offs (index, axis, position, limits). Optionally list its placed parts (index, drawing name, location, "
                + "rotation, bounding box) and check it for overlapping parts, reported as pairs by part index."
        )]
        public string InspectPlate(
            [Description("Index of the plate")] int plateIndex,
            [Description("Also list the placed parts")] bool includeParts = false,
            [Description("Maximum number of parts to list when includeParts is true (default 50)")]
                int maxParts = 50,
            [Description("Also check the plate for overlapping parts")] bool checkOverlaps = false
        )
        {
            if (!_session.TryGetPlate(plateIndex, out var plate, out var plateError))
                return plateError;

            var sb = new StringBuilder(PlateInfo(plateIndex, plate));
            if (includeParts)
                AppendSection(sb, Parts(plateIndex, plate, maxParts));
            if (checkOverlaps)
                AppendSection(sb, Overlaps(plateIndex, plate));
            return sb.ToString();
        }

        private static void AppendSection(StringBuilder sb, string section)
        {
            sb.Append(section);
            if (!section.EndsWith('\n'))
                sb.AppendLine();
        }

        private string PlateInfo(int plateIndex, Plate plate)
        {
            var work = plate.WorkArea();
            var remnants = RemnantFinder.FromPlate(plate).FindRemnants();

            var sb = new StringBuilder();
            sb.AppendLine($"Plate {plateIndex}:");
            sb.AppendLine($"  Size: {plate.Size.Width:F1} x {plate.Size.Length:F1}");
            sb.AppendLine($"  Quadrant: {plate.Quadrant}");
            sb.AppendLine($"  Thickness: {_session.Nest.Thickness:F2}");
            sb.AppendLine($"  Material: {_session.Nest.Material?.Name}");
            sb.AppendLine($"  Part spacing: {plate.PartSpacing:F2}");
            sb.AppendLine(
                $"  Edge spacing: L={plate.EdgeSpacing.Left:F2} B={plate.EdgeSpacing.Bottom:F2} R={plate.EdgeSpacing.Right:F2} T={plate.EdgeSpacing.Top:F2}"
            );
            sb.AppendLine($"  Work area: {work.X:F1},{work.Y:F1} {work.Width:F1}x{work.Length:F1}");
            var produced = plate.Parts.Where(part => part.IsProduced).ToList();
            sb.AppendLine($"  Parts: {produced.Count}");
            if (plate.Parts.Count(part => part.DisplayOnly) is > 0 and var displayOnly)
                sb.AppendLine($"  Display-only parts: {displayOnly}");
            sb.AppendLine($"  Utilization: {plate.Utilization():P1}");
            sb.AppendLine($"  Quantity: {plate.Quantity}");

            // Drawing breakdown
            if (produced.Count > 0)
            {
                sb.AppendLine("  Drawings:");
                var groups = produced.GroupBy(p => p.BaseDrawing.Name);
                foreach (var group in groups)
                    sb.AppendLine($"    {group.Key}: {group.Count()}{Rotation(group.First().BaseDrawing)}");
            }

            sb.AppendLine($"  Cut-offs: {plate.CutOffs.Count}");
            for (var i = 0; i < plate.CutOffs.Count; i++)
                sb.AppendLine($"    [{i}] {CutOffTools.DescribePlaced(plate, plate.CutOffs[i])}");

            // Remnants
            sb.AppendLine($"  Remnants: {remnants.Count}{(remnants.Count > 0 ? " (x,y of the lower-left corner, width in Y x length in X)" : "")}");
            for (var i = 0; i < remnants.Count; i++)
            {
                sb.AppendLine($"    Remnant {i}: {DescribeArea(remnants[i])}, area={remnants[i].Area():F1}");
            }

            return sb.ToString();
        }

        /// <summary>A rectangle as fill_plate's area takes it: "(x,y) width x length", exact enough to give back.</summary>
        internal static string DescribeArea(Box area) =>
            $"({NestServerText.Number(area.X)},{NestServerText.Number(area.Y)}) "
            + $"{NestServerText.Number(area.Width)}x{NestServerText.Number(area.Length)}";

        private static string Parts(int plateIndex, Plate plate, int limit)
        {
            if (plate.Parts.Count == 0)
                return $"Plate {plateIndex} has no parts";

            var sb = new StringBuilder();
            var pieces = plate.Parts.Count(part => part.BaseDrawing.IsCutOff);
            sb.AppendLine($"Plate {plateIndex}: {plate.Parts.Count - pieces} parts"
                + (pieces > 0 ? $" and {pieces} cut-off piece(s)" : "") + $" (showing up to {limit})");

            var count = System.Math.Min(plate.Parts.Count, limit);

            for (var i = 0; i < count; i++)
            {
                var part = plate.Parts[i];
                var bbox = part.BoundingBox;
                var rotDeg = Angle.ToDegrees(part.Rotation);

                sb.AppendLine(
                    $"  [{i}] {part.BaseDrawing.Name}{Kind(plate, part)}: "
                        + $"loc=({part.Location.X:F2},{part.Location.Y:F2}), "
                        + $"rot={rotDeg:F1} deg, "
                        + $"bbox=({bbox.X:F2},{bbox.Y:F2} {bbox.Width:F2}x{bbox.Length:F2})"
                );
            }

            if (plate.Parts.Count > limit)
                sb.AppendLine($"  ... and {plate.Parts.Count - limit} more");

            return sb.ToString();
        }

        private static string Rotation(Drawing drawing) =>
            RotationLimits.Describe(drawing) is var limits && limits != "any" ? $" (rotation {limits})" : "";

        private static string Kind(Plate plate, Part part) =>
            part.BaseDrawing.IsCutOff ? " (cut-off piece)"
            : part.DisplayOnly ? " (display only)"
            : plate.CommonLineGroupOf(part) != null ? " (common line)"
            : "";

        private static string Overlaps(int plateIndex, Plate plate)
        {
            if (plate.Parts.Count < 2)
                return $"Plate {plateIndex}: no overlaps possible (fewer than 2 parts)";

            var pairs = PartOverlapChecker.FindOverlappingPairs(plate.Parts);

            if (pairs.Count == 0)
                return $"Plate {plateIndex}: no overlapping parts detected";

            var sb = new StringBuilder();
            sb.AppendLine($"Plate {plateIndex}: {pairs.Count} overlapping pair(s) detected!");

            var limit = System.Math.Min(pairs.Count, 20);

            for (var i = 0; i < limit; i++)
            {
                var (first, second) = pairs[i];
                sb.AppendLine(
                    $"  Part {plate.Parts.IndexOf(first)} overlaps part {plate.Parts.IndexOf(second)}"
                );
            }

            if (pairs.Count > limit)
                sb.AppendLine($"  ... and {pairs.Count - limit} more overlapping pairs");

            return sb.ToString();
        }
    }
}
