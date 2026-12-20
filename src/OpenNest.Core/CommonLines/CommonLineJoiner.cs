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
                return Failed("The plate has no kerf for its material and thickness, so parts cannot share a common line.");
            if (!double.IsFinite(maxGap) || maxGap < kerf)
                maxGap = kerf;
            var selected = parts.Where(part => part != null && !part.BaseDrawing.IsCutOff).Distinct().ToList();
            if (selected.Any(part => !plate.Parts.Contains(part)))
                return Failed("Every part in a common line must be on the plate.");

            var units = UnitsOf(plate, selected);
            if (units.Sum(unit => unit.Count) < 2)
                return Failed("Select at least two parts to share a common line.");

            var startLocations = LocationsOf(units.SelectMany(unit => unit));
            CommonLineJoinResult Undo(string failure)
            {
                MoveTo(startLocations);
                return Failed(failure);
            }

            // Anchor the unit nearest the plate origin, then join the rest, nearest first, to
            // whatever is already placed.
            var fit = CommonLineTolerances.For(plate.Units);
            var first = units.OrderBy(unit => unit.Min(part => part.BoundingBox.Left + part.BoundingBox.Bottom)).First();
            var joined = new List<Part>(first);
            var remaining = units.Where(unit => unit != first).ToList();
            while (remaining.Count > 0)
            {
                if (NearestJoin(remaining, joined, kerf, maxGap, fit) is not { } next)
                {
                    var names = string.Join(", ", remaining.SelectMany(unit => unit).Select(part => part.BaseDrawing.Name).Distinct());
                    return Undo($"No straight edge of {names} faces another selected part within {maxGap:0.###}. "
                        + "Place the parts edge to edge first.");
                }
                foreach (var part in next.Unit)
                    part.Offset(next.Offset);
                joined.AddRange(next.Unit);
                remaining.Remove(next.Unit);
            }

            var check = CommonLineGeometry.Check(new CommonLineGroup(joined, kerf) { Units = plate.Units });
            if (!check.IsIntact)
            {
                var problem = check.Problems[0];
                return Undo($"'{problem.Part.BaseDrawing.Name}' {problem.Message}");
            }
            if (Obstruction(plate, joined, startLocations, kerf) is { } obstruction)
                return Undo($"Cannot join: after joining, {obstruction} Nothing was moved. "
                    + "Make room around the parts, then join again.");
            return new(plate.JoinCommonLine(joined, kerf), null);
        }

        private static CommonLineJoinResult Failed(string failure) => new(null, failure);

        // The parts to join as units that move as one: a part already in a group brings its
        // whole group; any other part is a unit of its own.
        private static List<List<Part>> UnitsOf(Plate plate, IEnumerable<Part> selected)
        {
            var units = new List<List<Part>>();
            foreach (var part in selected)
            {
                if (units.Any(unit => unit.Contains(part)))
                    continue;
                units.Add(plate.CommonLineGroupOf(part) is { } group ? group.Members.ToList() : new List<Part> { part });
            }
            return units;
        }

        // The remaining unit with the shortest move that joins one of its parts to a joined part,
        // and that move; null when no remaining part faces a joined one.
        private static (List<Part> Unit, Vector Offset)? NearestJoin(List<List<Part>> remaining, List<Part> joined,
            double kerf, double maxGap, CommonLineTolerances fit)
        {
            var joins =
                from unit in remaining
                from candidate in unit
                from anchor in joined
                let offset = CommonLineGeometry.JoinOffset(anchor, candidate, kerf, maxGap, fit)
                where offset != null
                select ((List<Part> Unit, Vector Offset)?)(unit, offset.Value);
            return joins.OrderBy(join => join.Value.Offset.DistanceTo(Vector.Zero)).FirstOrDefault();
        }

        // The first problem a moved part has where it lands that it did not have where it started:
        // material over another part or a clamp, a gap inside the part spacing of a part outside
        // the group (members are held to the kerf), or a place off the plate or inside its edge
        // spacing. Checked by the plate's own overlap, spacing and edge scans. Null when clear.
        private static string Obstruction(Plate plate, List<Part> joined,
            Dictionary<Part, Vector> startLocations, double kerf)
        {
            var moved = joined.Where(part => part.Location.DistanceTo(startLocations[part]) > 0).ToHashSet();
            if (moved.Count == 0)
                return null;

            // Only parts near where the moved parts land can have a new finding with them.
            var reach = System.Math.Max(plate.PartSpacing, 0) + kerf;
            var landed = moved.Select(part => part.BoundingBox).ToList();
            var neighbors = plate.Parts.Where(part => part != null && !joined.Contains(part)
                    && part.BaseDrawing?.IsCutOff != true
                    && landed.Any(box => Near(box, part.BoundingBox, reach)))
                .ToList();
            // The joined parts come first, so their scan ids are 0 to joined.Count - 1.
            var scanned = joined.Concat(neighbors).ToList();

            var after = Findings(plate, scanned, joined.Count, moved, kerf);
            if (after.Count == 0)
                return null;
            var endLocations = LocationsOf(joined);
            MoveTo(startLocations);
            var before = Findings(plate, scanned, joined.Count, moved, kerf);
            MoveTo(endLocations);
            return after.FirstOrDefault(finding => !before.ContainsKey(finding.Key)).Value;
        }

        // Each problem involving a moved part, keyed so the same problem matches before and after.
        // The first joinedCount parts of the scan are the group's members.
        private static Dictionary<string, string> Findings(Plate plate, List<Part> scanned, int joinedCount,
            HashSet<Part> moved, double kerf)
        {
            var (report, material) = Scan(plate, scanned, joinedCount, kerf);
            var parts = new ScannedParts(scanned, moved);
            var found = new Dictionary<string, string>();

            foreach (var pair in report.Pairs.Where(pair => parts.Involve(pair.PartAId, pair.PartBId)))
            {
                var (mover, other) = parts.MoverFirst(pair.PartAId, pair.PartBId);
                found.TryAdd($"overlap {pair.PartAId} {pair.PartBId}",
                    $"{parts.Name(mover)} overlaps {parts.Name(other)}.");
            }

            foreach (var pair in report.ClampFindings.Where(pair => parts.Moved(pair.PartAId)))
            {
                var clamp = material.Clamps[ClampFindingSlot.OrdinalOf(pair.PartBId)];
                found.TryAdd($"clamp {pair.PartAId} {clamp.Ordinal}",
                    $"{parts.Name(pair.PartAId)} overlaps clamp '{clamp.Id}'.");
            }

            foreach (var pair in report.SpacingPairs.Where(pair => parts.Involve(pair.PartAId, pair.PartBId)))
            {
                var (mover, other) = parts.MoverFirst(pair.PartAId, pair.PartBId);
                found.TryAdd($"spacing {pair.PartAId} {pair.PartBId}",
                    $"{parts.Name(mover)} is {pair.Gap:0.###} from {parts.Name(other)}, "
                    + $"inside the {plate.PartSpacing:0.###} part spacing.");
            }

            foreach (var edge in report.EdgeFindings.Where(edge => parts.Moved(edge.PartId)))
                found.TryAdd($"edge {edge.PartId} {edge.OffPlate}", $"{edge.Message.TrimEnd('.')}.");

            var issues = report.Issues.Concat(report.SpacingIssues)
                .Where(issue => parts.Involve(issue.PartAId, issue.PartBId ?? -1));
            foreach (var issue in issues)
                found.TryAdd($"issue {issue.PartAId} {issue.PartBId}",
                    $"{parts.Name(issue.PartAId)} cannot be checked for collisions ({issue.Message.TrimEnd('.')}).");

            return found;
        }

        // The plate's overlap, clamp, spacing and edge scan of the scanned parts (with the material it
        // read), the group's members held to the kerf instead of the part spacing.
        private static (PlateOverlapReport Report, PlateOverlapSnapshot Material) Scan(Plate plate,
            List<Part> scanned, int joinedCount, double kerf)
        {
            var spacing = new Dictionary<(int, int), double>(PartSpacingReview.CommonLinePairs(plate, scanned));
            for (var i = 0; i < joinedCount; i++)
                for (var j = i + 1; j < joinedCount; j++)
                    spacing[(i, j)] = kerf;
            var material = PlateOverlapAnalyzer.Capture(scanned, ClampZoneFrame.ToPlacement(plate).ToArray());
            var report = PlateOverlapAnalyzer.Analyze(new PlateOverlapSnapshot(
                material.Parts.ToList(), material.Issues.ToList(), material.Clamps.ToList(), null,
                plate.PartSpacing, spacing, SheetFrameOf(plate)));
            return (report, material);
        }

        // The plate's sheet frame, or null for an unusable sheet size: the edge check then has
        // nothing to hold the parts to.
        private static PlateEdgeReview.SheetFrame SheetFrameOf(Plate plate)
        {
            try
            {
                return PlateEdgeReview.SheetFrame.Of(plate);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        // Names and roles of the scanned parts by their scan id.
        private readonly record struct ScannedParts(List<Part> Parts, HashSet<Part> MovedParts)
        {
            public bool Moved(int id) => id >= 0 && id < Parts.Count && MovedParts.Contains(Parts[id]);

            public bool Involve(int a, int b) => Moved(a) || Moved(b);

            // The moved part first, so the message names the part that would collide.
            public (int Mover, int Other) MoverFirst(int a, int b) => Moved(a) ? (a, b) : (b, a);

            public string Name(int id) => $"'{Parts[id].BaseDrawing.Name}'";
        }

        private static bool Near(Box a, Box b, double reach) =>
            a.Left <= b.Right + reach && b.Left <= a.Right + reach
            && a.Bottom <= b.Top + reach && b.Bottom <= a.Top + reach;

        private static Dictionary<Part, Vector> LocationsOf(IEnumerable<Part> parts) =>
            parts.ToDictionary(part => part, part => part.Location);

        private static void MoveTo(Dictionary<Part, Vector> locations)
        {
            foreach (var (part, location) in locations)
                if (part.Location != location)
                    part.Offset(location - part.Location);
        }
    }
}
