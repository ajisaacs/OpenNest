using System;
using System.ComponentModel;
using System.Linq;
using System.Text;
using ModelContextProtocol.Server;
using OpenNest.Desktop;
using OpenNest.Math;

namespace OpenNest.Mcp.Tools
{
    [McpServerToolType]
    public class SetupTools
    {
        private readonly NestSession _session;

        public SetupTools(NestSession session)
        {
            _session = session;
        }

        private const string QuadrantHelp = "1=TopRight, 2=TopLeft, 3=BottomLeft, 4=BottomRight";

        [McpServerTool(Name = "create_plate", Title = "Create Plate", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Add an empty plate to the session's nest. Omitted settings come from the nest's plate defaults (see new_nest and "
                + "update_nest), and the plate gets the nest's clamps for its size. Returns its index, work area and clamps."
        )]
        public string CreatePlate(
            [Description("Plate width, the Y extent (default: the nest's)")] double? width = null,
            [Description("Plate length, the X extent (default: the nest's)")] double? length = null,
            [Description("Spacing between parts (default: the nest's)")] double? partSpacing = null,
            [Description("Edge spacing on all sides (default: the nest's, which may differ per side)")] double? edgeSpacing = null,
            [Description("Quadrant 1-4 (default: the nest's). " + QuadrantHelp)] int? quadrant = null,
            [Description("Material name (optional): sets the nest's material, which applies to every plate; use update_nest to also set the grade and thickness")]
                string material = null
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            var edit = new PlateEdit
            {
                Width = width,
                Length = length,
                PartSpacing = partSpacing,
                EdgeSpacing = edgeSpacing,
                Quadrant = quadrant,
            };
            var plate = _session.Nest.PlateDefaults.CreateNew();
            var values = edit.Over(PlateEditValues.FromPlate(plate));
            if ((edit.Refusal() ?? PlateEdit.RoomRefusal(values)) is { } refusal)
                return refusal + " No plate was created.";

            values.ApplyTo(plate);
            var planNotes = string.IsNullOrEmpty(material) ? "" : ChangeMaterial(new Material(material));
            _session.Nest.Plates.Add(plate);

            var index = _session.Nest.Plates.Count - 1;
            return $"Created plate {index}: {plate.Size.Width:F1} x {plate.Size.Length:F1}{Environment.NewLine}"
                + DescribeSettings(plate) + planNotes;
        }

        // A plan made for another material is not the one to apply or post now.
        private string ChangeMaterial(Material material)
        {
            var before = _session.Nest.Material;
            _session.Nest.Material = material;
            return (before?.Name ?? "") == (material.Name ?? "") && (before?.Grade ?? "") == (material.Grade ?? "")
                ? ""
                : SessionEdits.AfterJobChange(_session);
        }

        [McpServerTool(Name = "update_plate", Title = "Update Plate", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Change one plate's size, spacing, quadrant, quantity or grain, as the desktop's Edit Plate does. Omitted settings "
                + "keep their value. Clamps follow the new size. Refuses a new size or quadrant on a plate with parts, "
                + "cut-offs, grain marks placed by hand or an outline. New spacing moves no part. Lists each change, old -> new."
        )]
        public string UpdatePlate(
            [Description("Index of the plate")] int plateIndex,
            [Description("Plate width, the Y extent")] double? width = null,
            [Description("Plate length, the X extent")] double? length = null,
            [Description("Spacing between parts")] double? partSpacing = null,
            [Description("Edge spacing on every side not given on its own")] double? edgeSpacing = null,
            [Description("Left edge spacing")] double? leftSpacing = null,
            [Description("Bottom edge spacing")] double? bottomSpacing = null,
            [Description("Right edge spacing")] double? rightSpacing = null,
            [Description("Top edge spacing")] double? topSpacing = null,
            [Description("Quadrant 1-4. " + QuadrantHelp)] int? quadrant = null,
            [Description("How many times the plate is cut, 1 or more")] int? quantity = null,
            [Description("Material grain direction in degrees; 0 runs along the plate's length")] double? grainAngle = null
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetUnconsumedPlate(plateIndex, out var plate, out var plateError))
                return plateError;

            var edit = new PlateEdit
            {
                Width = width,
                Length = length,
                PartSpacing = partSpacing,
                EdgeSpacing = edgeSpacing,
                LeftSpacing = leftSpacing,
                BottomSpacing = bottomSpacing,
                RightSpacing = rightSpacing,
                TopSpacing = topSpacing,
                Quadrant = quadrant,
                Quantity = quantity,
                GrainAngle = grainAngle,
            };
            var current = PlateEditValues.FromPlate(plate);
            var values = edit.Over(current);
            if ((edit.Refusal() ?? PlateEdit.RoomRefusal(values) ?? FrameRefusal(plate, current, values)) is { } refusal)
                return refusal + " Nothing changed.";

            var before = PlateEdit.Describe(plate);
            values.ApplyTo(plate);
            if (grainAngle is { } degrees)
                plate.GrainAngle = Angle.ToRadians(degrees);
            // A repeated layout cut fewer times no longer uses all the empty sheets it stood for.
            _session.TrimStockCopies(plate);
            _session.Nest.UpdateDrawingQuantities();

            var changes = before.Zip(PlateEdit.Describe(plate))
                .Where(pair => pair.First.Value != pair.Second.Value)
                .Select(pair => $"  {pair.First.Label}: {pair.First.Value} -> {pair.Second.Value}")
                .ToList();
            return changes.Count == 0
                ? $"Nothing changed: plate {plateIndex} already has these settings."
                : $"Updated plate {plateIndex}:{Environment.NewLine}{string.Join(Environment.NewLine, changes)}"
                    + $"{Environment.NewLine}Now:{Environment.NewLine}{DescribeSettings(plate)}";
        }

        // Parts, cut-offs and marks are placed in the sheet's own frame, which a new size or quadrant moves.
        private static string FrameRefusal(Plate plate, PlateEditValues current, PlateEditValues values)
        {
            if (values.Quadrant == current.Quadrant && values.Size.Width == current.Size.Width
                && values.Size.Length == current.Size.Length)
                return null;
            if (!plate.IsBlank || plate.CutOffs.Count > 0)
                return "Error: a plate with parts, cut-offs or grain marks placed by hand keeps its size and quadrant.";
            return plate.Outline != null
                ? "Error: this plate's size comes from its outline; use set_plate_outline."
                : null;
        }

        private static string DescribeSettings(Plate plate)
        {
            var work = plate.WorkArea();
            var sb = new StringBuilder();
            sb.AppendLine($"  Quadrant: {plate.Quadrant}");
            sb.AppendLine($"  Part spacing: {plate.PartSpacing:F2}");
            sb.AppendLine(
                $"  Edge spacing: L={plate.EdgeSpacing.Left:F2} B={plate.EdgeSpacing.Bottom:F2} R={plate.EdgeSpacing.Right:F2} T={plate.EdgeSpacing.Top:F2}"
            );
            sb.AppendLine($"  Work area: {work.Width:F1} x {work.Length:F1}");
            sb.AppendLine($"  Clamps: {PlateEdit.ClampsText(plate)}");
            return sb.ToString();
        }

        [McpServerTool(Name = "delete_plate", Title = "Delete Empty Plate", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description("Delete an empty plate without parts or cutoff definitions. Later plate indices shift down by one.")]
        public string DeletePlate([Description("Index of the empty plate to delete")] int plateIndex)
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            var oldCount = _session.AllPlates().Count;
            if (!_session.TryDeleteEmptyPlate(plateIndex, out var reason))
                return $"Error: {reason}; no plates changed";

            var sb = new StringBuilder();
            sb.AppendLine($"Deleted plate {plateIndex}. Plates: {oldCount} -> {oldCount - 1}.");
            for (var oldIndex = plateIndex + 1; oldIndex < oldCount; oldIndex++)
                sb.AppendLine($"  {oldIndex} -> {oldIndex - 1}");
            sb.AppendLine("Use inspect_plate with the new indices before further operations.");
            return sb.ToString();
        }

        [McpServerTool(Name = "clear_plate", Title = "Clear Plate", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Remove all parts from a plate. Its cut-offs stay and are cut whole again. Returns how many parts were removed.")]
        public string ClearPlate([Description("Index of the plate to clear")] int plateIndex)
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetPlate(plateIndex, out var plate, out var plateError))
                return plateError;

            var count = plate.Parts.Count(part => !part.BaseDrawing.IsCutOff);
            plate.Parts.Clear();
            SessionEdits.RebuildCutOffs(plate);
            return $"Cleared plate {plateIndex}: removed {count} parts{Environment.NewLine}"
                + (plate.CutOffs.Count > 0
                    ? $"{plate.CutOffs.Count} cut-off(s) kept, cut whole again; remove_cutoffs takes them off.{Environment.NewLine}"
                    : "")
                + SessionEdits.Finish(_session, new[] { plate });
        }
    }
}
