using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using ModelContextProtocol.Server;
using OpenNest.Desktop;
using OpenNest.Math;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// The rules a session drawing is nested and cut by, as the desktop's Drawing Properties and
    /// Auto Nest's rotation columns set them, and deleting a drawing. The nest server's drawing
    /// library is never touched.
    /// </summary>
    [McpServerToolType]
    public class DrawingTools
    {
        /// <summary>The finest rotation step taken, in degrees: 36,000 poses in a full turn.</summary>
        private const double MinimumStep = 0.01;

        private readonly NestSession _session;

        public DrawingTools(NestSession session)
        {
            _session = session;
        }

        [McpServerTool(Name = "update_drawing", Title = "Update Session Drawing", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Change a drawing's rules in the session's nest: required quantity, priority, cut first, common lines, formed, "
                + "tread side, name, customer and rotation limits. Omitted fields keep their value; with none given it only shows them. The nesting tools "
                + "obey the limits; parts already placed stay as they lie and are counted when outside new limits. Lists each change, "
                + "old -> new. The drawing library is not changed (update_library_drawing does that)."
        )]
        public string UpdateDrawing(
            [Description("Exact name of the session drawing")] string drawing,
            [Description("Copies the nest needs in all, 0 or more")] int? quantity = null,
            [Description("Nesting priority; higher is placed first, and drawings start at 10")] int? priority = null,
            [Description("Cut its parts before all others")] bool? cutFirst = null,
            [Description("Allow common-line pairs; also needs the nest's commonLineUsage")] bool? allowCommonLine = null,
            [Description("Formed (bent or rolled) after cutting")] bool? formed = null,
            [Description("For tread plate, the side the tread is on as the drawing is shown: NotSet, Up or Down")] TreadSide? treadSide = null,
            [Description("New name; refused when another drawing has it")] string name = null,
            [Description("Customer; empty clears it")] string customer = null,
            [Description("Smallest allowed rotation in degrees counterclockwise; alone, the only one allowed")] double? rotationStart = null,
            [Description("Largest allowed rotation in degrees (default: rotationStart); needs rotationStep")] double? rotationEnd = null,
            [Description("Degrees between the allowed rotations, counted from rotationStart")] double? rotationStep = null,
            [Description("Also allow each allowed rotation turned 180 degrees (default with new limits: false)")] bool? allow180 = null,
            [Description("Remove the rotation limits; not with the other rotation settings")] bool anyRotation = false
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetDrawing(drawing, out var found, out var error))
                return error;
            var newName = name?.Trim();
            if (ValueRefusal(found, newName, quantity, priority) is { } refusal)
                return refusal + " Nothing changed.";
            var request = new RotationRequest(rotationStart, rotationEnd, rotationStep, allow180, anyRotation);
            if (!request.TryRead(found.Constraints, out var limits, out error))
                return $"Error: {error} Nothing changed.";

            var before = Describe(found);
            var cutFirstBefore = found.CutFirst;
            var properties = new DrawingProperties(found, _session.Nest);
            properties.Quantity = quantity ?? properties.Quantity;
            properties.Priority = priority ?? properties.Priority;
            properties.CutFirst = cutFirst ?? properties.CutFirst;
            properties.AllowCommonLine = allowCommonLine ?? properties.AllowCommonLine;
            properties.Formed = formed ?? properties.Formed;
            properties.TreadSide = treadSide ?? properties.TreadSide;
            properties.Name = newName ?? properties.Name;
            properties.Customer = customer?.Trim() ?? properties.Customer;
            Apply(properties, limits);

            var changes = before.Zip(Describe(found))
                .Where(pair => pair.First.Value != pair.Second.Value)
                .Select(pair => $"  {pair.First.Label}: {pair.First.Value} -> {pair.Second.Value}")
                .ToList();
            if (changes.Count == 0)
                return $"Nothing changed. '{found.Name}' has:{Environment.NewLine}"
                    + Lines(before.Select(field => $"  {field.Label}: {field.Value}"));
            return $"Updated '{found.Name}'; not saved.{Environment.NewLine}{Lines(changes)}"
                + (limits == null ? "" : OutsideLimits(found))
                + (found.CutFirst == cutFirstBefore ? "" : SessionEdits.DropCuttingProposal(_session));
        }

        // The nest finds its drawings by a hash of their name, so a renamed one is taken out first;
        // putting it back takes the same place in the list.
        private void Apply(DrawingProperties properties, NestConstraints limits)
        {
            var drawing = properties.Drawing;
            var renamed = properties.Name != drawing.Name;
            if (renamed)
                _session.Nest.Drawings.Remove(drawing);
            DrawingCommands.ApplyProperties(properties, SessionEdits.NoHistory);
            if (renamed)
                _session.Nest.Drawings.Add(drawing);
            // A new object: pieces split from one drawing share theirs.
            drawing.Constraints = limits ?? drawing.Constraints;
        }

        private string ValueRefusal(Drawing drawing, string name, int? quantity, int? priority)
        {
            if (quantity is < 0 or > DrawingProperties.MaxQuantity)
                return $"Error: quantity must be 0 to {DrawingProperties.MaxQuantity}.";
            if (priority is < DrawingProperties.MinPriority or > DrawingProperties.MaxPriority)
                return $"Error: priority must be {DrawingProperties.MinPriority} to {DrawingProperties.MaxPriority}.";
            if (name != null && name != drawing.Name && _session.GetDrawing(name) != null)
                return $"Error: the nest already has a drawing named {NestServerText.Quoted(name)}.";
            return NestServerText.BlankNameRefusal(name);
        }

        private string OutsideLimits(Drawing drawing)
        {
            var limits = RotationLimits.Of(drawing);
            var outside = _session.Nest.Plates.Sum(plate =>
                plate.Parts.Count(part => ReferenceEquals(part.BaseDrawing, drawing) && !limits.Allows(part.Rotation)));
            return outside == 0 ? "" : $"  {outside} placed part(s) lie outside the new rotation limits and were left there.{Environment.NewLine}";
        }

        private static IReadOnlyList<(string Label, string Value)> Describe(Drawing drawing) => new[]
        {
            ("Name", drawing.Name),
            ("Customer", NestServerText.Blank(drawing.Customer)),
            ("Required quantity", drawing.Quantity.Required.ToString()),
            ("Priority", drawing.Priority.ToString()),
            ("Cut first", YesNo(drawing.CutFirst)),
            ("Allow common line", YesNo(drawing.AllowCommonLine)),
            ("Formed", YesNo(drawing.IsFormed)),
            ("Tread side", DrawingProperties.TreadSideChoices[(int)drawing.TreadSide]),
            ("Rotation (degrees)", RotationLimits.Describe(drawing)),
        };

        private static string YesNo(bool value) => value ? "yes" : "no";

        private static string Lines(IEnumerable<string> lines) => string.Concat(lines.Select(line => line + Environment.NewLine));

        [McpServerTool(Name = "remove_drawing", Title = "Remove Session Drawing", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Remove a drawing from the session's nest. Refused while plates hold parts of it, unless removeParts is true: then those "
                + "parts go too, on every plate, as the desktop's Delete Drawing does. The drawing library is not changed."
        )]
        public string RemoveDrawing(
            [Description("Exact name of the session drawing")] string drawing,
            [Description("Also remove all its parts from every plate, display-only ones included")] bool removeParts = false
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetDrawing(drawing, out var found, out var error))
                return error;
            var plates = _session.Nest.Plates.Where(plate => plate.Parts.Any(part => ReferenceEquals(part.BaseDrawing, found))).ToList();
            var parts = plates.Sum(plate => plate.Parts.Count(part => ReferenceEquals(part.BaseDrawing, found)));
            if (parts > 0 && !removeParts)
                return $"Error: {plates.Count} plate(s) hold {parts} part(s) of '{found.Name}'. Pass removeParts=true to remove them "
                    + "with the drawing. Nothing changed.";

            DrawingCommands.DeleteDrawing(_session.Nest, found, SessionEdits.NoHistory);
            foreach (var plate in plates)
                SessionEdits.RebuildCutOffs(plate);
            return $"Removed drawing '{found.Name}'" + (parts > 0 ? $" and its {parts} part(s) on {plates.Count} plate(s)" : "")
                + $"; {_session.Nest.Drawings.Count} drawing(s) left.{Environment.NewLine}"
                + SessionEdits.Finish(_session, plates);
        }

        /// <summary>The rotation settings of one update_drawing call, in degrees.</summary>
        private readonly record struct RotationRequest(double? Start, double? End, double? Step, bool? Allow180, bool Any)
        {
            /// <summary>
            /// The limits asked for, null to leave <paramref name="current"/>; false with the reason
            /// when they cannot be used.
            /// </summary>
            public bool TryRead(NestConstraints current, out NestConstraints limits, out string error)
            {
                limits = null;
                error = null;
                if (Any)
                {
                    if (Start != null || End != null || Step != null || Allow180 != null)
                        error = "anyRotation cannot be combined with the other rotation settings.";
                    else
                        limits = new NestConstraints();
                    return error == null;
                }
                if (Start is not { } start)
                {
                    if (End != null || Step != null)
                        error = "rotation limits need rotationStart.";
                    else if (Allow180 is { } turned && current is { StepAngle: not 0 })
                        limits = Limits(current.StartAngle, current.EndAngle, current.StepAngle, turned);
                    else if (Allow180 != null)
                        error = "allow180 needs rotation limits; this drawing may take any rotation.";
                    return error == null;
                }

                var end = End ?? start;
                var single = end == start;
                if (!double.IsFinite(start) || !double.IsFinite(end) || end < start || end - start > 360)
                    error = "rotationEnd must be at or after rotationStart, within one full turn.";
                else if (!single && Step == null)
                    error = "a range of rotations needs rotationStep.";
                else if (Step is { } step && !(step >= MinimumStep && step <= 360))
                    error = $"rotationStep must be {NestServerText.Number(MinimumStep)} to 360 degrees.";
                else
                    // A zero step means any rotation, so one angle is a range of one with a full turn's step.
                    limits = Limits(Angle.ToRadians(start), Angle.ToRadians(end),
                        single ? Angle.TwoPI : Angle.ToRadians(Step.Value), Allow180 ?? false);
                return error == null;
            }

            private static NestConstraints Limits(double start, double end, double step, bool allow180) => new()
            {
                StartAngle = start,
                EndAngle = end,
                StepAngle = step,
                Allow180Equivalent = allow180,
            };
        }
    }
}
