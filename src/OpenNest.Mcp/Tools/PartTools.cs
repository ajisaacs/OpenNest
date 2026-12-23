using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using ModelContextProtocol.Server;
using OpenNest.CutOffs;
using OpenNest.Desktop.Interaction;
using OpenNest.Desktop.Rendering;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Mcp.Database;
using OpenNest.Undo;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Moving, turning, removing and adding single parts through the desktops' plate edits
    /// (<see cref="PlateEdits"/>). A placement is tried on a copy of the plate and checked by the
    /// whole-job layout rules (<see cref="NestLayoutCheck.EditViolations"/>) before the plate changes.
    /// </summary>
    [McpServerToolType]
    public class PartTools
    {
        private const string AllowInvalidHelp = "Do it even though it breaks placement rules, and list what it breaks";

        private readonly NestSession _session;

        public PartTools(NestSession session)
        {
            _session = session;
        }

        [McpServerTool(Name = "move_part", Title = "Move or Rotate Part", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Move and/or rotate one part on its plate. Refused, changing nothing, when it would then overlap a part, break part or "
                + "edge spacing, touch a clamp or grain mark, or turn past its drawing's rotation limits, unless allowInvalid. "
                + "Problems between other parts do not count. A common-line part moves with its whole group. Locked lead-ins stay "
                + "with their part. Refuses display-only parts and cut-off pieces. Cut-offs are trimmed again. Nest units."
        )]
        public string MovePart(
            [Description("Index of the plate")] int plateIndex,
            [Description("Index of the part, as inspect_plate with includeParts lists it")] int partIndex,
            [Description("Distance to move in X; not with x")] double? dx = null,
            [Description("Distance to move in Y; not with y")] double? dy = null,
            [Description("New X of the left edge of the part's bounding box")] double? x = null,
            [Description("New Y of the bottom edge of the part's bounding box")] double? y = null,
            [Description("Degrees to turn it counterclockwise from how it lies, before the move; the lower-left corner stays")] double rotate = 0,
            [Description(AllowInvalidHelp)] bool allowInvalid = false
        )
        {
            if (!TryGetEditable(plateIndex, out var plate, out var error) || !TryGetPart(plateIndex, plate, partIndex, out var part, out error))
                return error;
            var move = new PartMove(dx, dy, x, y, rotate);
            if (move.Refusal() is { } refusal)
                return $"Error: {refusal} Nothing changed.";

            var violations = Violations(plate, trial =>
            {
                var copy = CopyOf(plate, trial, part);
                move.Apply(trial, copy);
                return PlateSelection.WithCommonLineGroup(trial, copy).ToList();
            }, move.Turns);
            if (violations.Count > 0 && !allowInvalid)
                return Refused(violations);

            var before = Pose(part);
            var movers = PlateSelection.WithCommonLineGroup(plate, part).Count();
            move.Apply(plate, part);
            SessionEdits.RebuildCutOffs(plate);
            return $"Moved part {partIndex} '{part.BaseDrawing.Name}' on plate {plateIndex}: {before} -> {Pose(part)}{Environment.NewLine}"
                + (movers > 1 ? $"Its common-line group moved with it: {movers} parts.{Environment.NewLine}" : "")
                + After(plate, part, violations);
        }

        [McpServerTool(Name = "place_part", Title = "Place Part", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Add one copy of a session drawing to a plate at a position. Refused, changing nothing, when it would overlap a part, "
                + "break part or edge spacing, touch a clamp or grain mark, or break the drawing's rotation limits, unless "
                + "allowInvalid. It may exceed the drawing's required quantity; the answer gives both. The part goes last in the "
                + "cut order. Cut-offs are trimmed again. Nest units."
        )]
        public string PlacePart(
            [Description("Exact name of the session drawing")] string drawing,
            [Description("Index of the plate")] int plateIndex,
            [Description("X of the left edge of the part's bounding box")] double x,
            [Description("Y of the bottom edge of the part's bounding box")] double y,
            [Description("Rotation of the drawing in degrees, counterclockwise")] double rotation = 0,
            [Description(AllowInvalidHelp)] bool allowInvalid = false
        )
        {
            if (!TryGetEditable(plateIndex, out var plate, out var error) || !_session.TryGetDrawing(drawing, out var source, out error))
                return error;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(rotation))
                return "Error: x, y and rotation must be numbers. Nothing changed.";

            var part = Part.CreateAtOrigin(source, Angle.ToRadians(rotation));
            part.Offset(x, y);
            var violations = Violations(plate, trial =>
            {
                var copy = (Part)part.Clone();
                trial.Parts.Add(copy);
                return new[] { copy };
            }, turned: true);
            if (violations.Count > 0 && !allowInvalid)
                return Refused(violations);

            plate.Parts.Add(part);
            SessionEdits.RebuildCutOffs(plate);
            return $"Placed '{source.Name}' on plate {plateIndex}: {Pose(part)}{Environment.NewLine}"
                + $"Quantity: required {source.Quantity.Required}, nested {source.Quantity.Nested}{Environment.NewLine}"
                + After(plate, part, violations);
        }

        [McpServerTool(Name = "remove_parts", Title = "Remove Parts", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Remove parts from a plate, by index or every copy of one drawing. The indexes of the parts left shift down. Refuses "
                + "display-only parts, cut-off pieces (use remove_cutoffs) and part of a common-line group: a group is removed "
                + "whole. Cut-offs are trimmed again. clear_plate empties a plate."
        )]
        public string RemoveParts(
            [Description("Index of the plate")] int plateIndex,
            [Description("Part indexes, as inspect_plate with includeParts lists them; not with drawing")] int[] partIndexes = null,
            [Description("Exact drawing name: remove all its copies from this plate")] string drawing = null
        )
        {
            if (!TryGetEditable(plateIndex, out var plate, out var error))
                return error;
            if (partIndexes is { Length: > 0 } == (drawing != null))
                return "Error: give either partIndexes or drawing. Nothing changed.";
            if (!TryGetDoomed(plateIndex, plate, partIndexes, drawing, out var doomed, out error))
                return error;
            var partners = doomed.SelectMany(part => PlateSelection.WithCommonLineGroup(plate, part)).Except(doomed).ToList();
            if (partners.Count > 0)
                return "Error: a common-line group is removed whole; it also holds part(s) "
                    + $"{string.Join(", ", partners.Select(plate.Parts.IndexOf).Order())}. Nothing changed.";

            new PlateEdits(new SessionPlateHost(plate, doomed)).Delete();
            return $"Removed {doomed.Count} part(s) from plate {plateIndex}: "
                + string.Join(", ", doomed.GroupBy(part => part.BaseDrawing.Name).Select(group => $"{group.Key} x{group.Count()}"))
                + $"; {plate.Parts.Count(part => part.IsProduced)} left.{Environment.NewLine}"
                + SessionEdits.Finish(_session, new[] { plate });
        }

        private static bool TryGetDoomed(int plateIndex, Plate plate, int[] partIndexes, string drawing, out List<Part> doomed, out string error)
        {
            doomed = new List<Part>();
            error = null;
            if (drawing != null)
            {
                doomed = plate.Parts.Where(part => part.IsProduced && part.BaseDrawing.Name == drawing).ToList();
                if (doomed.Count == 0)
                    error = $"Error: plate {plateIndex} has no part of drawing '{drawing}' to remove. Nothing changed.";
                return error == null;
            }
            foreach (var index in partIndexes.Distinct())
            {
                if (!TryGetPart(plateIndex, plate, index, out var part, out error))
                    return false;
                doomed.Add(part);
            }
            return true;
        }

        private bool TryGetEditable(int plateIndex, out Plate plate, out string error)
        {
            plate = null;
            error = SessionEdits.ReadOnlyRefusal(_session);
            return error == null && _session.TryGetUnconsumedPlate(plateIndex, out plate, out error);
        }

        private static bool TryGetPart(int plateIndex, Plate plate, int partIndex, out Part part, out string error)
        {
            part = partIndex >= 0 && partIndex < plate.Parts.Count ? plate.Parts[partIndex] : null;
            error = part == null ? $"Error: plate {plateIndex} has no part {partIndex}; its part list has {plate.Parts.Count} entries, from 0. Nothing changed."
                : part.BaseDrawing.IsCutOff ? $"Error: part {partIndex} is a piece of a cut-off; use the cut-off tools. Nothing changed."
                : part.DisplayOnly ? $"Error: part {partIndex} is display only and is never edited. Nothing changed."
                : null;
            return error == null;
        }

        /// <summary>
        /// What <paramref name="edit"/> breaks when made on a copy of <paramref name="plate"/>; it
        /// returns the parts it placed or moved there. <paramref name="turned"/> also holds them to
        /// their drawings' rotation limits.
        /// </summary>
        private static IReadOnlyList<string> Violations(Plate plate, Func<Plate, IReadOnlyList<Part>> edit, bool turned)
        {
            var trial = plate.CopyLayout();
            try
            {
                var edited = edit(trial);
                var found = new List<string>();
                if (turned)
                    found.AddRange(edited.Where(part => !RotationLimits.Of(part.BaseDrawing).Allows(part.Rotation))
                        .Select(part => $"'{part.BaseDrawing.Name}' may not lie at {RotationLimits.Degrees(part.Rotation)} degrees; "
                            + $"its rotation limits are {RotationLimits.Describe(part.BaseDrawing)}"));
                found.AddRange(NestLayoutCheck.EditViolations(trial, edited));
                return found;
            }
            finally
            {
                // The copy's parts counted as nested copies of their drawings.
                trial.Parts.Clear();
            }
        }

        // A copied plate keeps the parts' order; only cut-off pieces may differ.
        private static Part CopyOf(Plate plate, Plate copy, Part part)
        {
            var rank = plate.Parts.Where(other => !other.BaseDrawing.IsCutOff).ToList().IndexOf(part);
            return copy.Parts.Where(other => !other.BaseDrawing.IsCutOff).ElementAt(rank);
        }

        private static string Refused(IReadOnlyList<string> violations) =>
            Listed("Breaks", violations) + "Error: the part cannot go there. Pass allowInvalid=true to do it anyway. Nothing changed.";

        private static string Listed(string label, IEnumerable<string> violations) =>
            string.Concat(violations.Select(violation => $"{label}: {violation}{Environment.NewLine}"));

        private string After(Plate plate, Part part, IReadOnlyList<string> violations) =>
            Listed("Warning, breaks", violations)
            + $"It is now part {plate.Parts.IndexOf(part)} of {plate.Parts.Count}.{Environment.NewLine}"
            + SessionEdits.Finish(_session, new[] { plate });

        private static string Pose(Part part)
        {
            var box = part.BoundingBox;
            return $"({NestServerText.Number(box.Left)}, {NestServerText.Number(box.Bottom)}) at {RotationLimits.Degrees(part.Rotation)} degrees";
        }

        /// <summary>One move_part request: a turn, then a move by a distance or to a position in each direction.</summary>
        private readonly record struct PartMove(double? Dx, double? Dy, double? X, double? Y, double Rotate)
        {
            public bool Turns => Rotate % 360 != 0;

            public string Refusal()
            {
                if (new[] { Dx, Dy, X, Y, Rotate }.Any(value => value is { } number && !double.IsFinite(number)))
                    return "distances, positions and degrees must be numbers.";
                if (Dx != null && X != null || Dy != null && Y != null)
                    return "give a distance or a position for each direction, not both.";
                return Dx is null or 0 && Dy is null or 0 && X == null && Y == null && !Turns
                    ? "give a distance (dx, dy), a position (x, y) or rotate."
                    : null;
            }

            /// <summary>Moves <paramref name="part"/>, with its common-line group, as selecting it in the desktop does.</summary>
            public void Apply(Plate plate, Part part)
            {
                var edits = new PlateEdits(new SessionPlateHost(plate, new[] { part }));
                if (Turns)
                    edits.Rotate(Angle.ToRadians(Rotate));
                var corner = part.BoundingBox.Location;
                edits.NudgeBy(X - corner.X ?? Dx ?? 0, Y - corner.Y ?? Dy ?? 0);
            }
        }

        /// <summary>A plate and a selection on it for the desktops' edits, with no view and no undo history.</summary>
        private sealed class SessionPlateHost : IPlateToolHost
        {
            public SessionPlateHost(Plate plate, IEnumerable<Part> selected)
            {
                Plate = plate;
                Selection = new PlateSelection { Plate = plate };
                Selection.Select(selected);
            }

            public Plate Plate { get; }

            public PlateSelection Selection { get; }

            public PlateHitTester HitTester => null;

            public ViewTransform View => null;

            public CutOffSettings CutOffSettings => Plate.CutOffSettings ?? new CutOffSettings();

            public bool EditsLocked => false;

            public void Invalidate() { }

            public ChangeScope BeginChange(string label, object coalesceKey = null) => SessionEdits.NoHistory(label);
        }
    }
}
