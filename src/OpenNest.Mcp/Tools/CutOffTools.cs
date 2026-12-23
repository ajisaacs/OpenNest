using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using ModelContextProtocol.Server;
using OpenNest.CutOffs;
using OpenNest.Desktop;
using OpenNest.Desktop.Interaction;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// The session's sheet cut-offs: the desktop's Automatic Scrap Cutoffs and Sheet Cut-Off, and
    /// deleting cut-offs (docs/automatic-scrap-cutoffs.md).
    /// </summary>
    [McpServerToolType]
    public class CutOffTools
    {
        private const string HeadLockHelp =
            "Lock the head height and cut this far past the far sheet edge; 0 for no lock (default: the choice last made in the desktop on this PC)";

        private readonly NestSession _session;
        private readonly MachineSettingsSource _machines;

        /// <param name="session">The open nest.</param>
        /// <param name="machines">Where the machine's cut-off settings come from; null uses the built-in ones.</param>
        public CutOffTools(NestSession session, MachineSettingsSource machines = null)
        {
            _session = session;
            _machines = machines;
        }

        [McpServerTool(Name = "auto_cutoffs", Title = "Automatic Scrap Cut-Offs", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Add automatic scrap cut-offs to one plate or every occupied plate, as the desktop's Automatic Scrap Cutoffs does: "
                + "strips across the used length, and separators that keep a large enough tail or top band whole. Existing cut-offs "
                + "stay. All plates or none: a blocked plate or an irregular sheet refuses the call. Uses the machine's cut-off "
                + "clearance and overtravel. Lengths in nest units. Reports each plate's new cut-offs and notices; plan cutting afterwards."
        )]
        public string AutoCutOffs(
            [Description("Index of the plate, or -1 for every occupied plate")] int plateIndex = -1,
            [Description("Nominal strip spacing along the sheet length (default 35 in or 889 mm)")] double? spacing = null,
            [Description("Shortest strip a line may be shifted to make (default: half the spacing)")] double? minimumStrip = null,
            [Description("Shortest tail, and narrowest top band, to keep whole (default 12 in or 304.8 mm)")] double? minimumTail = null,
            [Description(HeadLockHelp)] double? headLockOvercut = null,
            [Description("Only report what would be added")] bool dryRun = false
        ) => OfflineNotice.AddTo(PlanAutomatic(plateIndex, spacing, minimumStrip, minimumTail, headLockOvercut, dryRun), _machines);

        private string PlanAutomatic(int plateIndex, double? spacing, double? minimumStrip, double? minimumTail,
            double? headLockOvercut, bool dryRun)
        {
            if (!dryRun && SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!TryGetOccupied(plateIndex, out var plates, out var error))
                return error;

            var dialog = new AutomaticCutOffSession(plates[0], _session.Nest.Units);
            AutomaticCutOffOptions options;
            CutOffSettings settings;
            try
            {
                var spacingText = Text(spacing) ?? dialog.DefaultSpacingText;
                options = dialog.ParseOptions(spacingText,
                    Text(minimumStrip) ?? AutomaticCutOffSession.MinimumStripFor(spacingText),
                    Text(minimumTail) ?? dialog.DefaultMinimumTailText);
                settings = SettingsWith(dialog, headLockOvercut);
            }
            catch (ArgumentException ex)
            {
                return $"Error: {MessageOf(ex)} Nothing changed.";
            }

            if (!TryPlan(plates, options, settings, out var plans, out error))
                return error;
            if (plans.Any(plan => plan.HasBlockingDiagnostics))
                return $"{Describe(dialog, plates, plans)}Error: blocked by the issues above. Nothing changed.";

            var added = plans.Sum(plan => plan.Definitions.Count);
            if (dryRun)
                return $"Dry run: {added} cut-off(s) would be added. Nothing changed.{Environment.NewLine}{Describe(dialog, plates, plans)}";
            if (added == 0)
                return $"No new cut-offs are needed. Nothing changed.{Environment.NewLine}{Describe(dialog, plates, plans)}";

            try
            {
                plans = AutomaticCutOffBatch.Apply(plates, options, settings);
            }
            catch (InvalidOperationException ex)
            {
                return $"Error: {NestServerText.Echo(ex.Message)}";
            }
            var changed = plates.Where((_, i) => plans[i].Definitions.Count > 0).ToList();
            return $"Added {added} cut-off(s) to {changed.Count} plate(s).{Environment.NewLine}"
                + Describe(dialog, plates, plans) + SessionEdits.Finish(_session, changed);
        }

        // Plate by plate, so a refusal names the plate by the index the tools use.
        private bool TryPlan(IReadOnlyList<Plate> plates, AutomaticCutOffOptions options, CutOffSettings settings,
            out IReadOnlyList<AutomaticCutOffPlan> plans, out string error)
        {
            var planned = new List<AutomaticCutOffPlan>(plates.Count);
            plans = planned;
            error = null;
            foreach (var plate in plates)
            {
                try
                {
                    planned.Add(AutomaticCutOffPlanner.Create(plate, options, settings));
                }
                catch (ArgumentException ex)
                {
                    error = $"Error: plate {IndexOf(plate)}: {MessageOf(ex)} Nothing changed.";
                    return false;
                }
            }
            return true;
        }

        private string Describe(AutomaticCutOffSession dialog, IReadOnlyList<Plate> plates, IReadOnlyList<AutomaticCutOffPlan> plans)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < plates.Count; i++)
            {
                var plan = plans[i];
                sb.AppendLine($"Plate {IndexOf(plates[i])}: {plan.Definitions.Count} new cut-off(s), parts use "
                    + $"{NestServerText.Number(plan.UsedSpan)} of {NestServerText.Number(plates[i].Size.Length)} {dialog.Unit}, "
                    + (plan.HasSeparatedTail ? $"tail kept {NestServerText.Number(plan.TailLength)} {dialog.Unit}" : "no tail kept"));
                foreach (var cutOff in plan.Definitions)
                    sb.AppendLine($"  {Describe(cutOff)}");
                var notices = dialog.DiagnosticLines(plan);
                if (notices.Length > 0)
                    sb.AppendLine($"  {NestServerText.Echo(notices)}");
            }
            return sb.ToString();
        }

        [McpServerTool(Name = "add_cutoff", Title = "Add Cut-Off", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Add one straight sheet cut-off, trimmed around the parts, as the desktop's Sheet Cut-Off does. Positions are plate "
                + "coordinates, as inspect_plate shows parts, in nest units. Without limits the line runs from its start edge to "
                + "the first cut-off it crosses. Uses the machine's cut-off clearance and overtravel. Refuses a position or limit off "
                + "the sheet, a line on an existing cut-off and one that would cut nothing. check_nest reports clamps it crosses."
        )]
        public string AddCutOff(
            [Description("Index of the plate")] int plateIndex,
            [Description("vertical (across the sheet at an X) or horizontal (along the sheet at a Y)")] string axis,
            [Description("X of a vertical line, Y of a horizontal one")] double position,
            [Description("Where the line starts along its axis (default: the sheet edge)")] double? startLimit = null,
            [Description("Where the line ends along its axis (default: the sheet edge)")] double? endLimit = null,
            [Description("Run across other cut-offs instead of stopping at the first one; limits imply it")] bool fullLength = false,
            [Description(HeadLockHelp)] double? headLockOvercut = null
        ) => OfflineNotice.AddTo(Add(plateIndex, axis, position, (startLimit, endLimit), fullLength, headLockOvercut), _machines);

        private string Add(int plateIndex, string axisText, double position, (double? Start, double? End) limits,
            bool fullLength, double? headLockOvercut)
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetUnconsumedPlate(plateIndex, out var plate, out var plateError))
                return plateError;
            if (!NestServerText.TryParseName<CutOffAxis>(axisText, out var axis))
                return $"Error: unknown axis {NestServerText.Quoted(axisText)}. Use vertical or horizontal. Nothing changed.";
            if (PositionRefusal(plate, axis, position, limits) is { } refusal)
                return $"Error: {refusal} Nothing changed.";

            CutOffSettings settings;
            try
            {
                settings = SettingsWith(new AutomaticCutOffSession(plate, _session.Nest.Units), headLockOvercut);
            }
            catch (ArgumentException ex)
            {
                return $"Error: {MessageOf(ex)} Nothing changed.";
            }

            var center = plate.BoundingBox(includeParts: false).Center;
            var point = axis == CutOffAxis.Vertical ? new Vector(position, center.Y) : new Vector(center.X, position);
            var limited = limits.Start != null || limits.End != null;
            var (cutOff, notice) = CutOffEdits.NewCutOff(plate, point, axis, fullLength || limited, settings);
            if (limited)
                (cutOff.StartLimit, cutOff.EndLimit) = limits;
            var existing = plate.CutOffs.ToList().FindIndex(other => OnSameLine(plate, cutOff, other));
            if (existing >= 0)
                return $"Error: cut-off {existing} already runs along this line. Nothing changed.";
            cutOff.Regenerate(plate, settings);
            if (cutOff.SegmentPrograms().Count == 0)
                return "Error: the line would cut nothing: the parts, or the end of the material, leave no piece long enough. Nothing changed.";

            CutOffEdits.Add(plate, cutOff, settings, SessionEdits.NoHistory);
            return $"Added cut-off {plate.CutOffs.IndexOf(cutOff)} to plate {plateIndex}: {DescribePlaced(plate, cutOff)}{Environment.NewLine}"
                + (notice == null ? "" : notice + Environment.NewLine)
                + SessionEdits.Finish(_session, new[] { plate });
        }

        private static string PositionRefusal(Plate plate, CutOffAxis axis, double position, (double? Start, double? End) limits)
        {
            var across = SheetSpan(plate, axis == CutOffAxis.Vertical ? CutOffAxis.Horizontal : CutOffAxis.Vertical);
            var along = SheetSpan(plate, axis);
            if (!(position > across.Low + Tolerance.Epsilon && position < across.High - Tolerance.Epsilon))
                return $"the position must lie on the sheet, between {NestServerText.Number(across.Low)} and {NestServerText.Number(across.High)}.";
            var (from, to) = (limits.Start ?? along.Low, limits.End ?? along.High);
            return from >= along.Low && to <= along.High && to - from > Tolerance.Epsilon
                ? null
                : $"the limits must run upward between {NestServerText.Number(along.Low)} and {NestServerText.Number(along.High)}.";
        }

        // Where the sheet lies along lines of the axis, in plate coordinates.
        private static (double Low, double High) SheetSpan(Plate plate, CutOffAxis axis)
        {
            var sheet = plate.BoundingBox(includeParts: false);
            return axis == CutOffAxis.Vertical ? (sheet.Bottom, sheet.Top) : (sheet.Left, sheet.Right);
        }

        // Two lines at one position whose stretches overlap would cut the same metal twice.
        private static bool OnSameLine(Plate plate, CutOff a, CutOff b)
        {
            if (a.Axis != b.Axis || !PositionOf(a).IsEqualTo(PositionOf(b)))
                return false;
            var (low, high) = SheetSpan(plate, a.Axis);
            var start = System.Math.Max(a.StartLimit ?? low, b.StartLimit ?? low);
            var end = System.Math.Min(a.EndLimit ?? high, b.EndLimit ?? high);
            return end - start > Tolerance.Epsilon;
        }

        [McpServerTool(Name = "remove_cutoffs", Title = "Remove Cut-Offs", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Remove cut-offs from a plate, by the indexes inspect_plate lists or all of them; automatic and manual ones alike. "
                + "The indexes of the ones left shift down. No part moves."
        )]
        public string RemoveCutOffs(
            [Description("Index of the plate")] int plateIndex,
            [Description("Cut-off indexes from inspect_plate; not with all")] int[] indexes = null,
            [Description("Remove every cut-off on the plate")] bool all = false
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetPlate(plateIndex, out var plate, out var plateError))
                return plateError;
            var given = indexes is { Length: > 0 };
            if (given == all)
                return "Error: give either indexes or all=true. Nothing changed.";
            if (given && indexes.Any(index => index < 0 || index >= plate.CutOffs.Count))
                return $"Error: plate {plateIndex} has {plate.CutOffs.Count} cut-off(s), numbered from 0. Nothing changed.";
            if (plate.CutOffs.Count == 0)
                return $"Plate {plateIndex} has no cut-offs. Nothing changed.";

            var removed = all ? plate.CutOffs.ToList() : indexes.Distinct().Select(index => plate.CutOffs[index]).ToList();
            foreach (var cutOff in removed)
                plate.CutOffs.Remove(cutOff);
            // Also takes the removed cut-offs' pieces off the plate.
            plate.RegenerateCutOffs(plate.CutOffSettings ?? new CutOffSettings());
            return $"Removed {removed.Count} cut-off(s) from plate {plateIndex}; {plate.CutOffs.Count} left.{Environment.NewLine}"
                + SessionEdits.Finish(_session, new[] { plate });
        }

        /// <summary>A cut-off's axis, position and limits, with the pieces it is cut in on <paramref name="plate"/>.</summary>
        internal static string DescribePlaced(Plate plate, CutOff cutOff)
        {
            var pieces = CutOffSegments.Of(plate, cutOff)
                .Select(piece => $"{NestServerText.Number(piece.Start)} to {NestServerText.Number(piece.End)}")
                .ToList();
            return $"{Describe(cutOff)}, cut {(pieces.Count == 0 ? "nowhere" : string.Join(", ", pieces))}";
        }

        private static string Describe(CutOff cutOff) =>
            $"{(cutOff.Axis == CutOffAxis.Vertical ? "vertical at X" : "horizontal at Y")} {NestServerText.Number(PositionOf(cutOff))}, "
            + $"from {Limit(cutOff.StartLimit)} to {Limit(cutOff.EndLimit)}"
            + (cutOff.HeadLockOvercut > 0 ? $", head locked {NestServerText.Number(cutOff.HeadLockOvercut)} past the far edge" : "");

        private static string Limit(double? limit) => limit is { } value ? NestServerText.Number(value) : "edge";

        private static double PositionOf(CutOff cutOff) =>
            cutOff.Axis == CutOffAxis.Vertical ? cutOff.Position.X : cutOff.Position.Y;

        private CutOffSettings SettingsWith(AutomaticCutOffSession dialog, double? headLockOvercut)
        {
            var settings = SessionEdits.NewCutOffSettings(_session.Nest, _machines);
            return headLockOvercut is { } overcut
                ? dialog.WithHeadLock(settings, overcut != 0, Text(overcut))
                : settings;
        }

        private bool TryGetOccupied(int plateIndex, out IReadOnlyList<Plate> plates, out string error)
        {
            plates = _session.AllPlates();
            if (plateIndex != -1)
            {
                if (!_session.TryGetUnconsumedPlate(plateIndex, out var plate, out error))
                    return false;
                plates = new[] { plate };
            }
            plates = plates.Where(plate => plate.Parts.Any(part => !part.BaseDrawing.IsCutOff)).ToList();
            error = plates.Count > 0 ? null
                : plateIndex == -1 ? "Error: no plate has parts. Nothing changed."
                : $"Error: plate {plateIndex} has no parts. Nothing changed.";
            return error == null;
        }

        private int IndexOf(Plate plate) => _session.Nest.Plates.IndexOf(plate);

        // The dialog's rules read text in the current culture.
        private static string Text(double? value) => value?.ToString(CultureInfo.CurrentCulture);

        // Without the "(Parameter 'x')" .NET appends.
        private static string MessageOf(ArgumentException ex) =>
            ex.ParamName == null ? ex.Message : ex.Message.Replace($" (Parameter '{ex.ParamName}')", "");
    }
}
