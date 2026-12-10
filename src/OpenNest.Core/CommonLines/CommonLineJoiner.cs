using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Clamps;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.CommonLines
{
    /// <summary>The outcome of <see cref="CommonLineJoiner.Join"/>: the group made, or why not.</summary>
    public sealed record CommonLineJoinResult(CommonLineGroup Group, string Failure)
    {
        public bool Succeeded => Group != null;
    }

    /// <summary>
    /// Slides parts together one kerf apart along their best facing straight edges and groups them
    /// for common-line cutting. Parts already in a group move with their whole group, which joins
    /// the new one. Nothing moves unless every part finds a partner, the result is an intact
    /// group, and no moved part lands on another part, inside the part spacing of a part outside
    /// the group, on a clamp, or off the plate or inside its edge spacing.
    /// </summary>
    public static class CommonLineJoiner
    {
        /// <param name="maxGap">How far apart facing edges may start (or overlap) and still be joined.</param>
        public static CommonLineJoinResult Join(Plate plate, IReadOnlyList<Part> parts, double kerf, double maxGap)
        {
            ArgumentNullException.ThrowIfNull(plate);
            ArgumentNullException.ThrowIfNull(parts);
            if (!double.IsFinite(kerf) || kerf <= 0)
                return new(null, "The plate has no kerf for its material and thickness, so parts cannot share a common line.");
            if (!double.IsFinite(maxGap) || maxGap < kerf)
                maxGap = kerf;
            var selected = parts.Where(part => part != null && !part.BaseDrawing.IsCutOff).Distinct().ToList();
            if (selected.Any(part => !plate.Parts.Contains(part)))
                return new(null, "Every part in a common line must be on the plate.");

            // A part already in a group brings its whole group, which moves as one unit.
            var units = new List<List<Part>>();
            foreach (var part in selected)
            {
                if (units.Any(unit => unit.Contains(part)))
                    continue;
                units.Add(plate.CommonLineGroupOf(part) is { } group ? group.Members.ToList() : new List<Part> { part });
            }
            if (units.Sum(unit => unit.Count) < 2)
                return new(null, "Select at least two parts to share a common line.");

            var start = units.SelectMany(unit => unit).ToDictionary(part => part, part => part.Location);
            // Anchor the unit nearest the plate origin; join the rest to whatever is placed.
            var placed = units.OrderBy(unit => unit.Min(part => part.BoundingBox.Left + part.BoundingBox.Bottom)).First();
            var anchored = new List<Part>(placed);
            var remaining = units.Where(unit => unit != placed).ToList();
            while (remaining.Count > 0)
            {
                var best = remaining
                    .SelectMany(unit => unit.SelectMany(candidate => anchored.Select(anchor =>
                        (Unit: unit, Offset: CommonLineGeometry.JoinOffset(anchor, candidate, kerf,
                            maxGap, CommonLineTolerances.For(plate.Units))))))
                    .Where(choice => choice.Offset != null)
                    .OrderBy(choice => choice.Offset!.Value.DistanceTo(Vector.Zero))
                    .FirstOrDefault();
                if (best.Unit == null)
                {
                    Restore(start);
                    var names = string.Join(", ", remaining.SelectMany(unit => unit).Select(part => part.BaseDrawing.Name).Distinct());
                    return new(null, $"No straight edge of {names} faces another selected part within {maxGap:0.###}. "
                        + "Place the parts edge to edge first.");
                }
                foreach (var part in best.Unit)
                    part.Offset(best.Offset!.Value);
                anchored.AddRange(best.Unit);
                remaining.Remove(best.Unit);
            }

            var trial = new CommonLineGroup(anchored, kerf) { Units = plate.Units };
            var check = CommonLineGeometry.Check(trial);
            if (!check.IsIntact)
            {
                Restore(start);
                return new(null, $"'{check.Problems[0].Part.BaseDrawing.Name}' {check.Problems[0].Message}");
            }
            if (Obstruction(plate, anchored, start, kerf) is { } obstruction)
            {
                Restore(start);
                return new(null, $"Cannot join: after joining, {obstruction} Nothing was moved. "
                    + "Make room around the parts, then join again.");
            }
            return new(plate.JoinCommonLine(anchored, kerf), null);
        }

        // The first problem a moved part has where it lands that it did not have where it started:
        // material over another part or a clamp, a gap inside the part spacing of a part outside
        // the group (members are held to the kerf), or a place off the plate or inside its edge
        // spacing. Checked by the plate's own overlap, spacing and edge scans. Null when clear.
        private static string Obstruction(Plate plate, List<Part> joined,
            Dictionary<Part, Vector> start, double kerf)
        {
            var moved = joined.Where(part => part.Location.DistanceTo(start[part]) > 0).ToHashSet();
            if (moved.Count == 0)
                return null;
            var reach = System.Math.Max(plate.PartSpacing, 0) + kerf;
            // Neighbors of where the moved parts land: a finding with any other part cannot be new.
            var boxes = moved.Select(part => part.BoundingBox).ToList();
            var neighbors = plate.Parts.Where(part => part != null && !joined.Contains(part)
                    && part.BaseDrawing?.IsCutOff != true
                    && boxes.Any(box => Near(box, part.BoundingBox, reach)))
                .ToList();
            var parts = joined.Concat(neighbors).ToList();
            var after = Findings(plate, parts, joined, moved, kerf);
            if (after.Count == 0)
                return null;
            var end = joined.ToDictionary(part => part, part => part.Location);
            Restore(start);
            var before = Findings(plate, parts, joined, moved, kerf);
            Restore(end);
            return after.FirstOrDefault(finding => !before.ContainsKey(finding.Key)).Value;
        }

        // Each problem involving a moved part, keyed so the same problem matches before and after.
        private static Dictionary<string, string> Findings(Plate plate, List<Part> parts,
            List<Part> joined, HashSet<Part> moved, double kerf)
        {
            var pairs = new Dictionary<(int, int), double>(
                PartSpacingReview.CommonLinePairs(plate, parts));
            for (var i = 0; i < joined.Count; i++)
                for (var j = i + 1; j < joined.Count; j++)
                    pairs[(i, j)] = kerf;
            PlateEdgeReview.SheetFrame frame = null;
            try
            {
                frame = PlateEdgeReview.SheetFrame.Of(plate);
            }
            catch (ArgumentException)
            {
                // An unusable sheet size: the edge check has nothing to hold the parts to.
            }
            var clamps = ClampZoneFrame.ToPlacement(plate).ToArray();
            var material = PlateOverlapAnalyzer.Capture(parts, clamps);
            var report = PlateOverlapAnalyzer.Analyze(new PlateOverlapSnapshot(
                material.Parts.ToList(), material.Issues.ToList(), material.Clamps.ToList(), null,
                plate.PartSpacing, pairs, frame));

            bool Moved(int id) => id >= 0 && id < parts.Count && moved.Contains(parts[id]);
            string Name(int id) => $"'{parts[id].BaseDrawing.Name}'";
            // The moved part first, so the message names the part that would collide.
            (int Mover, int Other) Order(int a, int b) => Moved(a) ? (a, b) : (b, a);
            var found = new Dictionary<string, string>();
            bool Involves(int a, int b) => Moved(a) || Moved(b);
            foreach (var pair in report.Pairs.Where(pair => Involves(pair.PartAId, pair.PartBId)))
            {
                var (mover, other) = Order(pair.PartAId, pair.PartBId);
                found.TryAdd($"overlap {pair.PartAId} {pair.PartBId}",
                    $"{Name(mover)} overlaps {Name(other)}.");
            }
            foreach (var pair in report.ClampFindings.Where(pair => Moved(pair.PartAId)))
            {
                var clamp = material.Clamps[ClampFindingSlot.OrdinalOf(pair.PartBId)];
                found.TryAdd($"clamp {pair.PartAId} {clamp.Ordinal}",
                    $"{Name(pair.PartAId)} overlaps clamp '{clamp.Id}'.");
            }
            var spacing = report.SpacingPairs.Where(pair => Involves(pair.PartAId, pair.PartBId));
            foreach (var pair in spacing)
            {
                var (mover, other) = Order(pair.PartAId, pair.PartBId);
                found.TryAdd($"spacing {pair.PartAId} {pair.PartBId}",
                    $"{Name(mover)} is {pair.Gap:0.###} from {Name(other)}, "
                    + $"inside the {plate.PartSpacing:0.###} part spacing.");
            }
            foreach (var edge in report.EdgeFindings.Where(edge => Moved(edge.PartId)))
                found.TryAdd($"edge {edge.PartId} {edge.OffPlate}",
                    $"{edge.Message.TrimEnd('.')}.");
            var issues = report.Issues.Concat(report.SpacingIssues)
                .Where(issue => Involves(issue.PartAId, issue.PartBId ?? -1));
            foreach (var issue in issues)
                found.TryAdd($"issue {issue.PartAId} {issue.PartBId}",
                    $"{Name(issue.PartAId)} cannot be checked for collisions "
                    + $"({issue.Message.TrimEnd('.')}).");
            return found;
        }

        private static bool Near(Box a, Box b, double reach) =>
            a.Left <= b.Right + reach && b.Left <= a.Right + reach
            && a.Bottom <= b.Top + reach && b.Bottom <= a.Top + reach;

        private static void Restore(Dictionary<Part, Vector> start)
        {
            foreach (var (part, location) in start)
                if (part.Location != location)
                    part.Offset(location - part.Location);
        }
    }
}
