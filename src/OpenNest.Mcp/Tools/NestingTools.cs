using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CommonLines;
using OpenNest.Desktop;
using OpenNest.Engine;
using OpenNest.Engine.Fill;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Engine.NestingEngines;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Labels;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    [McpServerToolType]
    public class NestingTools
    {
        private readonly NestSession _session;
        private readonly MachineSettingsSource _machines;

        private const string FillStrategies =
            "Placement strategy: Lattice (default; lattice fill of repeated copies), Strip, "
            + "Vertical Remnant (keeps a right-side drop), "
            + "Horizontal Remnant (keeps a top-side drop)";

        /// <summary>The time limit of a whole-job solve; shared by the tools that run one.</summary>
        internal const string TimeLimitHelp =
            "Optional wall-clock limit in seconds: the search stops then and keeps the best valid layout found so far "
            + "(Default and Irregular keep improving it until the limit). Omit to search to the end, which on a job of "
            + "a few hundred parts can take minutes. With a limit, results depend on how fast the machine is.";

        /// <summary>Built-in engines with what each suits; a test keeps this in step with the registry.</summary>
        private const string JobEngines =
            "Whole-job engine. Default (used when omitted): suits any job; runs Irregular, Rectangles, Circles and Raster "
            + "(plus Vertical Remnant and Horizontal Remnant on a job of one part) and keeps the cheapest valid layout. "
            + "Irregular: irregular profiles; no-fit-polygon packing into notches and gaps, best-fit pairs. "
            + "Rectangles: plain and near-rectangular parts; packs each part as its bounding box, fastest. "
            + "Circles: round parts (blanks, washers, flanges); packs each part as its enclosing circle; places nothing when any part is not round. "
            + "Raster: a fast first plan of irregular parts, packed on a fine grid; Default's quick first plan. "
            + "FlatBar: flat bar, parts about as wide as the bar; each stock cut as one row of parts along its length, shaped ends nested together; not run by Default. "
            + "Lattice: many copies of few drawings; lattice fill with pairs and rectangle best-fit. "
            + "Strip: Lattice variant laying mixed drawings in strips. "
            + "Vertical Remnant, Horizontal Remnant: Lattice variants keeping a right-side "
            + "or top-side drop. "
            + "Plug-ins loaded from Engines/ use their class name.";

        /// <param name="machines">Where the machine's kerf for common lines comes from; null knows only the plates' own.</param>
        public NestingTools(NestSession session, MachineSettingsSource machines = null)
        {
            _session = session;
            _machines = machines;
        }

        internal const string FillRegionConflictMessage =
            "Error: give either area or remnants, not both. Nothing committed.";

        [McpServerTool(Name = "fill_plate", Title = "Fill Plate", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [Description(
            "Fill a plate with a single session drawing: the whole plate by default, one rectangle with area, "
                + "or each empty remnant region with remnants (area and remnants cannot be combined). Parts that would hit the "
                + "plate's own parts, clamps, grain marks or edges are left out and counted. Cut-offs are trimmed again. "
                + "Returns parts added and utilization."
        )]
        public string FillPlate(
            [Description("Index of the plate to fill")] int plateIndex,
            [Description("Name of the drawing to fill with")] string drawingName,
            [Description("Maximum quantity to place (0 = unlimited); with remnants, the maximum per remnant")]
                int quantity = 0,
            [Description(FillStrategies)]
                string engine = null,
            [Description("Optional rectangle to fill instead of the whole plate, as inspect_plate prints a remnant: x, y of its lower-left corner, width along Y and length along X, in nest units. Clipped to the work area")]
                FillAreaInput area = null,
            [Description("Fill each empty remnant region the plate's parts leave instead of the whole plate")]
                bool remnants = false
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (area != null && remnants)
                return FillRegionConflictMessage;
            if (!_session.TryGetUnconsumedPlate(plateIndex, out var plate, out var error)
                || !_session.TryGetDrawing(drawingName, out var drawing, out error))
                return error;
            var strategy = ResolveStrategy(engine);
            if (strategy == null)
                return EngineError(engine);
            if (OutlinedSheetRefusal(plate) is { } refusal)
                return refusal;

            if (remnants)
                return FillRemnants(plateIndex, plate, drawing, quantity, strategy);
            if (area == null)
                return FillRegion(plate, drawing, quantity, strategy, plate.WorkArea(), $"plate {plateIndex}");
            if (!TryClip(area, plate.WorkArea(), out var region, out error))
                return error;
            return FillRegion(plate, drawing, quantity, strategy, region,
                $"area ({region.X:F1},{region.Y:F1} {region.Width:F1}x{region.Length:F1}) on plate {plateIndex}");
        }

        /// <summary>The part of <paramref name="area"/> inside the work area; false with the refusal when there is none.</summary>
        private static bool TryClip(FillAreaInput area, Box work, out Box region, out string error)
        {
            region = null;
            error = null;
            if (!new[] { area.X, area.Y, area.Width, area.Length }.All(double.IsFinite) || area.Width <= 0 || area.Length <= 0)
            {
                error = "Error: area needs numbers for x and y and a width and length greater than zero. Nothing committed.";
                return false;
            }
            var left = System.Math.Max(area.X, work.Left);
            var bottom = System.Math.Max(area.Y, work.Bottom);
            var length = System.Math.Min(area.X + area.Length, work.Right) - left;
            var width = System.Math.Min(area.Y + area.Width, work.Top) - bottom;
            if (length > OpenNest.Math.Tolerance.Epsilon && width > OpenNest.Math.Tolerance.Epsilon)
            {
                region = new Box(left, bottom, length, width);
                return true;
            }
            error = $"Error: the area lies outside the plate's work area, X {NestServerText.Number(work.Left)} to "
                + $"{NestServerText.Number(work.Right)}, Y {NestServerText.Number(work.Bottom)} to "
                + $"{NestServerText.Number(work.Top)}. Nothing committed.";
            return false;
        }

        private string FillRegion(Plate plate, Drawing drawing, int quantity, string strategy, Box region, string target)
        {
            var layout = FillWithinLimits(strategy, plate, drawing, quantity, region);
            var after = SessionEdits.AddParts(_session, plate, layout.Parts);

            var sb = new StringBuilder();
            sb.AppendLine($"Fill {target} with '{drawing.Name}' ({strategy}): {Outcome(layout.Parts.Count)}");
            AppendAdded(sb, plate, layout);
            return sb.Append(after).ToString();
        }

        private static string Outcome(int added) => added > 0 ? "success" : "nothing placed";

        private static void AppendAdded(StringBuilder sb, Plate plate, CertifiedLayout layout)
        {
            sb.AppendLine($"  Parts added: {layout.Parts.Count}");
            sb.AppendLine($"  Total parts: {plate.Parts.Count(part => !part.BaseDrawing.IsCutOff)}");
            sb.AppendLine($"  Utilization: {plate.Utilization():P1}");
            AppendLeftOut(sb, layout.Overruled, layout.Dropped);
        }

        /// <summary>
        /// Parts certified clear of everything on their plate, with how many of the strategy's own
        /// broke the rotation limits and how many were dropped because they were not clear.
        /// </summary>
        private sealed record CertifiedLayout(List<Part> Parts, int Overruled, int Dropped);

        /// <summary>
        /// A strategy's fill, held to the drawing's rotation limits and to what is on the plate. The
        /// strategies do not look at the parts there, and also place pairs and quick layouts that
        /// ignore the limits; when that breaks them, the parts that keep them or a plain lattice
        /// that does is placed, whichever holds more once certified.
        /// </summary>
        private static CertifiedLayout FillWithinLimits(string strategy, Plate plate, Drawing drawing, int quantity, Box area)
        {
            var item = Limited(new NestItem { Drawing = drawing, Quantity = quantity });
            var own = Certified(plate, area,
                PlateFillService.FillItem(strategy, plate, item, area, null, CancellationToken.None));
            if (own.Overruled == 0)
                return own;
            var lattice = PlateFillService.FillWithinRotation(
                plate, item, RotationLimits.Of(drawing), area, Array.Empty<Part>(), CancellationToken.None);
            return lattice.Count > own.Parts.Count ? new CertifiedLayout(lattice, own.Overruled, 0) : own;
        }

        /// <summary>As <see cref="FillWithinLimits"/> for a pack: copies that broke the limits go in lattices beside the rest.</summary>
        private static CertifiedLayout PackWithinLimits(string strategy, Plate plate, List<NestItem> items)
        {
            var packed = Certified(plate, plate.WorkArea(),
                PlateFillService.PackArea(strategy, plate, plate.WorkArea(), items, null, CancellationToken.None));
            var parts = packed.Parts;
            if (packed.Dropped > 0)
                PackFreeAreas(strategy, plate, items, parts);
            if (packed.Overruled == 0)
                return packed;
            foreach (var item in items.Where(item => RotationLimits.Of(item.Drawing).Kind != RotationPolicyKind.Automatic))
            {
                var missing = item.Quantity - parts.Count(part => ReferenceEquals(part.BaseDrawing, item.Drawing));
                if (missing > 0)
                    parts.AddRange(PlateFillService.FillWithinRotation(plate, item.WithQuantity(missing),
                        RotationLimits.Of(item.Drawing), plate.WorkArea(), parts, CancellationToken.None));
            }
            return packed;
        }

        // A pack starts in the corner of its area, so on an occupied plate the missing copies are
        // packed again into the free rectangles beside its parts, largest first.
        private static void PackFreeAreas(string strategy, Plate plate, List<NestItem> items, List<Part> parts)
        {
            foreach (var area in FreeAreas(plate, plate.WorkArea()).ToList())
            {
                var missing = items
                    .Select(item => item.WithQuantity(item.Quantity - parts.Count(part => ReferenceEquals(part.BaseDrawing, item.Drawing))))
                    .Where(item => item.Quantity > 0)
                    .ToList();
                if (missing.Count == 0)
                    return;
                var packed = WithinLimits(PlateFillService.PackArea(strategy, plate, area, missing, null, CancellationToken.None), out _);
                parts.AddRange(PlateFillService.CertifyClear(plate, area, packed, parts));
            }
        }

        private static CertifiedLayout Certified(Plate plate, Box area, List<Part> proposed)
        {
            var allowed = WithinLimits(proposed, out var overruled);
            var clear = PlateFillService.CertifyClear(plate, area, allowed);
            return new CertifiedLayout(clear, overruled, allowed.Count - clear.Count);
        }

        private static List<Part> WithinLimits(List<Part> parts, out int overruled)
        {
            var allowed = parts.Where(part => RotationLimits.Of(part.BaseDrawing).Allows(part.Rotation)).ToList();
            overruled = parts.Count - allowed.Count;
            return allowed;
        }

        // The strategies read a range of 0 to 0 as free to turn; a full turn is the same pose and is not.
        private static NestItem Limited(NestItem item)
        {
            if (item.Drawing.Constraints is not { StepAngle: not 0 } limits)
                return item;
            var turn = limits.StartAngle == 0 && limits.EndAngle == 0 ? OpenNest.Math.Angle.TwoPI : 0;
            item.StepAngle = limits.StepAngle;
            item.RotationStart = limits.StartAngle + turn;
            item.RotationEnd = limits.EndAngle + turn;
            return item;
        }

        private static void AppendLeftOut(StringBuilder sb, int overruled, int dropped)
        {
            if (overruled > 0)
                sb.AppendLine("  Rotation limits ruled out the strategy's own layout, so a simpler one that keeps them was placed. "
                    + "On an empty plate autonest_plate may place more.");
            if (dropped > 0)
                sb.AppendLine($"  Left out {dropped} part(s) of the strategy's layout that were not clear of the plate's parts, "
                    + "clamps, grain marks or edges. fill_plate with remnants fills the free space around them.");
        }

        private string FillRemnants(int plateIndex, Plate plate, Drawing drawing, int quantity, string strategy)
        {
            var remnants = RemnantFinder.FromPlate(plate).FindRemnants();
            if (remnants.Count == 0)
                return $"No remnant areas found on plate {plateIndex}. Nothing placed.";

            var sb = new StringBuilder();
            sb.AppendLine($"Found {remnants.Count} remnant area(s) on plate {plateIndex}");
            var (added, overruled, dropped) = (0, 0, 0);
            var after = "";
            for (var i = 0; i < remnants.Count; i++)
            {
                var layout = FillRemnant(plate, drawing, quantity, strategy, remnants[i], ref after);
                added += layout.Parts.Count;
                overruled += layout.Overruled;
                dropped += layout.Dropped;
                sb.AppendLine($"  Remnant {i}: {InspectionTools.DescribeArea(remnants[i])} -> "
                    + (layout.Parts.Count > 0 ? $"{layout.Parts.Count} parts" : "0 parts (no fit left)"));
            }
            sb.AppendLine($"Total parts added: {added}{(added > 0 ? "" : ", nothing placed")}");
            sb.AppendLine($"Utilization: {plate.Utilization():P1}");
            AppendLeftOut(sb, overruled, dropped);
            return sb.Append(after).ToString();
        }

        /// <summary>
        /// Fills what is still free of <paramref name="remnant"/>, up to <paramref name="quantity"/>
        /// parts (0 for no limit). Remnants overlap and each fill leaves smaller ones, so the free
        /// rectangles are found again after every fill until none takes another part.
        /// </summary>
        private CertifiedLayout FillRemnant(Plate plate, Drawing drawing, int quantity, string strategy, Box remnant, ref string after)
        {
            var parts = new List<Part>();
            var tried = new HashSet<(double, double, double, double)>();
            var (overruled, dropped) = (0, 0);
            while (quantity <= 0 || parts.Count < quantity)
            {
                var free = FreeAreas(plate, remnant).FirstOrDefault(box =>
                    box.Area() >= drawing.Area && !tried.Contains((box.X, box.Y, box.Length, box.Width)));
                if (free == null)
                    break;
                tried.Add((free.X, free.Y, free.Length, free.Width));
                var layout = FillWithinLimits(strategy, plate, drawing, quantity > 0 ? quantity - parts.Count : 0, free);
                overruled += layout.Overruled;
                dropped += layout.Dropped;
                parts.AddRange(layout.Parts);
                after += SessionEdits.AddParts(_session, plate, layout.Parts);
            }
            return new CertifiedLayout(parts, overruled, dropped);
        }

        private static IEnumerable<Box> FreeAreas(Plate plate, Box region) =>
            new RemnantFinder(region, RemnantFinder.FromPlate(plate).Obstacles).FindRemnants().OrderByDescending(box => box.Area());

        [McpServerTool(Name = "pack_plate", Title = "Pack Plate", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
        [Description(
            "Pack multiple session drawings onto a plate using bin-packing. Each item's quantity is how many to place in this call. "
            + "Parts that would hit the plate's own parts, clamps, grain marks or edges are left out and counted. Cut-offs are trimmed again."
        )]
        public string PackPlate(
            [Description("Index of the plate")] int plateIndex,
            [Description("Drawings to pack: [{\"drawing\": exact session drawing name, \"quantity\": how many to place "
                + "in this call (default 1; 0 places none)}]")]
                SessionDrawingInput[] items,
            [Description(FillStrategies)]
                string engine = null
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetUnconsumedPlate(plateIndex, out var plate, out var plateError))
                return plateError;

            if (items == null || items.Length == 0)
                return ItemsRequiredMessage;

            var strategy = ResolveStrategy(engine);
            if (strategy == null)
                return EngineError(engine);
            if (OutlinedSheetRefusal(plate) is { } refusal)
                return refusal;

            var parsed = ParseItems(items);
            if (parsed.error != null)
                return parsed.error;

            var layout = PackWithinLimits(strategy, plate, parsed.items);
            var after = SessionEdits.AddParts(_session, plate, layout.Parts);

            var sb = new StringBuilder();
            sb.AppendLine($"Pack plate {plateIndex} ({strategy}): {Outcome(layout.Parts.Count)}");
            AppendAdded(sb, plate, layout);
            AppendMixSummary(sb, parsed.items, layout.Parts);
            return sb.Append(after).ToString();
        }

        [McpServerTool(Name = "autonest_plate", Title = "Auto Nest Plate", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Validated whole-job nesting onto an empty single sheet without cut-offs, clear of its clamps and of the grain marks placed by hand on it. Each item's quantity is how many to place in this call. Invalid results are discarded unless allowInvalid is explicitly true; unrepresentable or multiple-sheet results are always rejected.")]
        public string AutoNestPlate(
            [Description("Index of the empty plate")] int plateIndex,
            [Description("Drawings to nest: [{\"drawing\": exact session drawing name, \"quantity\": how many to place "
                + "in this call, 1 or more (default 1)}]")]
                SessionDrawingInput[] items,
            [Description(JobEngines)] string engine = null,
            [Description("Explicitly keep representable layouts despite validation violations")] bool allowInvalid = false,
            CancellationToken cancellationToken = default
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetUnconsumedPlate(plateIndex, out var plate, out var plateError))
                return plateError;
            if (plate.CutOffs.Count > 0)
                return "Error: autonest needs a plate without cut-offs: they would be trimmed around a layout planned without them. "
                    + "Take them off with remove_cutoffs first, or use fill_plate. Nothing committed.";
            if (plate.Parts.Count > 0)
                return "Error: autonest cannot use an occupied plate. Use fill_plate with area or remnants for existing obstacles.";
            if (items == null || items.Length == 0)
                return ItemsRequiredMessage;

            var engineName = string.IsNullOrWhiteSpace(engine) ? _session.DefaultEngineName : engine.Trim();
            var parsed = ParseItems(items);
            if (parsed.error != null)
                return parsed.error;
            if (parsed.items.Any(item => item.Quantity <= 0))
                return "Error: autonest quantities must be positive";

            NestPipelineResult result;
            var kerf = CommonLineKerfFor(plate);
            try
            {
                result = NestPipeline.Run(new NestPipelineRequest(
                    engineName, parsed.items, NestStockBuilder.SinglePlate(plate),
                    new NestJobOptions { CommonLineUsage = _session.Nest.CommonLineUsage, CommonLineKerf = kerf }), token: cancellationToken);
            }
            catch (NotSupportedException)
            {
                return UnknownEngineMessage(engineName);
            }

            var sb = new StringBuilder();
            foreach (var violation in result.Violations)
                sb.AppendLine($"Violation: {violation}");
            foreach (var unplaced in result.Unplaced)
                sb.AppendLine($"Unplaced: {unplaced.Describe()}");
            if (!result.CanKeep || result.Raw.Plates.Count > 1 || (!result.IsValid && !allowInvalid))
            {
                sb.AppendLine(result.Raw.Plates.Count > 1
                    ? "Error: multiple result sheets cannot be merged onto one target, even with allowInvalid. Nothing committed."
                    : !result.CanKeep
                        ? "Error: result cannot be represented faithfully, even with allowInvalid. Nothing committed."
                        : "Error: invalid result discarded. Set allowInvalid to explicitly keep its violations. Nothing committed.");
                return sb.ToString();
            }

            cancellationToken.ThrowIfCancellationRequested();
            var proposed = result.Plates.SingleOrDefault();
            var totalPlaced = proposed?.Parts.Count ?? 0;
            NestPipelineCommit.ApplyToPlates(result, () => plate, allowInvalid, cancellationToken);
            var after = SessionEdits.Finish(_session, new[] { plate });
            sb.AppendLine($"AutoNest plate {plateIndex} ({engineName} engine): {(totalPlaced > 0 ? "success" : "no parts placed")}");
            sb.AppendLine($"  Parts placed: {totalPlaced}");
            sb.AppendLine($"  Total parts: {plate.Parts.Count}");
            sb.AppendLine($"  Utilization: {plate.Utilization():P1}");
            if (totalPlaced > 0)
                AppendRemovedClamps(sb, plate);
            AppendCommonLines(sb, parsed.items, new[] { plate }, kerf);
            AppendMixSummary(sb, parsed.items, proposed == null ? Enumerable.Empty<Part>() : proposed.Parts);
            return sb.Append(after).ToString();
        }

        [McpServerTool(Name = "autonest_job", Title = "Auto Nest Job", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Complete requested drawing quantities across physical sheets. Each item's quantity is the total wanted in the whole session, not how many to add: copies already nested on any plate are subtracted and only the rest is placed. The selected empty plate supplies common settings and its clamps, kept clear on every sheet; optional sheets offer finite sizes and quantities. An incomplete or invalid proposal changes nothing.")]
        public string AutoNestJob(
            [Description("Index of an empty plate to use as the stock template")] int plateIndex,
            [Description("Drawings to complete: [{\"drawing\": exact session drawing name, \"quantity\": total wanted in "
                + "the whole session, 1 or more (default 1); copies already nested are subtracted}]")]
                SessionDrawingInput[] items,
            [Description(JobEngines)] string engine = null,
            [Description("Use only already-created empty plates with matching dimensions, spacing and clamps; do not add sheets")] bool noNewPlates = false,
            [Description("Optional finite physical sheet stock: width, length, available quantity and optional positive per-sheet cost in common units. Specify costs for every row or omit all. Incompatible with noNewPlates.")] SheetStockInput[] sheets = null,
            [Description(TimeLimitHelp)] double? timeLimitSeconds = null,
            IProgress<ProgressNotificationValue> progress = null,
            CancellationToken cancellationToken = default
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (timeLimitSeconds is double seconds && !(seconds > 0 && seconds <= DeadlineNestingEngine.MaxLimit.TotalSeconds))
                return "Error: timeLimitSeconds must be a positive number of seconds. Nothing committed.";
            if (!_session.TryGetUnconsumedPlate(plateIndex, out var template, out var plateError))
                return plateError;
            if (!template.IsBlank || template.CutOffs.Count != 0)
                return "Error: stock template must be empty and have no cutoff definitions or grain marks placed by hand (every sheet copies its stock; use autonest_plate to nest around a plate's marks). Nothing committed.";
            if (sheets != null && noNewPlates)
                return "Error: sheets cannot be combined with noNewPlates. Nothing committed.";
            var (offered, inventory, sheetsError) = BuildStock(template, sheets);
            if (sheetsError != null)
                return sheetsError;
            if (items == null || items.Length == 0)
                return ItemsRequiredMessage;
            var parsed = ParseItems(items);
            if (parsed.error != null)
                return parsed.error;
            if (parsed.items.Any(item => item.Quantity <= 0))
                return "Error: whole-job quantities must be positive";

            var existing = _session.AllPlates();
            if (existing.Any(p => p.Parts.Count > 0 && p.Quantity <= 0))
                return "Error: an occupied plate has a nonpositive quantity. Nothing committed.";
            var remaining = new List<NestItem>(parsed.items.Count);
            var counts = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
            foreach (var item in parsed.items)
            {
                var nested = existing.Sum(p => (long)p.Parts.Count(part => part.IsProduced && ReferenceEquals(part.BaseDrawing, item.Drawing)) * p.Quantity);
                if (nested > item.Quantity)
                    return $"Error: drawing '{item.Drawing.Name}' already exceeds requested quantity ({nested} > {item.Quantity}). Nothing committed.";
                counts[item.Drawing] = nested;
                if (nested < item.Quantity)
                    remaining.Add(item.WithQuantity((int)(item.Quantity - nested)));
            }
            if (remaining.Count == 0)
                return "Job already complete: all requested quantities are present. Nothing committed.";

            var available = new List<Plate> { template };
            available.AddRange(existing.Where(p => !ReferenceEquals(p, template)
                && !_session.IsConsumedStockPlate(p)
                && p.IsBlank && p.CutOffs.Count == 0 && SameStock(p, template, offered[0])));
            var demand = remaining.Sum(item => (long)item.Quantity);
            if (demand > int.MaxValue)
                return "Error: total remaining demand exceeds the supported sheet limit. Nothing committed.";
            var limit = noNewPlates ? System.Math.Min(available.Count, (int)demand)
                : sheets != null ? (int)System.Math.Min(inventory, demand) : (int)demand;
            var engineName = string.IsNullOrWhiteSpace(engine) ? _session.DefaultEngineName : engine.Trim();
            if (NestingEngineRegistry.ResolveName(engineName) == null)
                return $"Error: unknown whole-job engine '{engineName}'. Nothing committed. Available: {string.Join(", ", NestingEngineRegistry.AvailableEngines.Select(e => e.Name))}";
            NestPipelineResult result;
            var kerf = CommonLineKerfFor(template);
            var timeLimit = timeLimitSeconds is double limitSeconds ? TimeSpan.FromSeconds(limitSeconds) : (TimeSpan?)null;
            try
            {
                using var notifier = new JobProgressNotifier(progress, $"Auto Nest ({engineName})", timeLimit);
                INestingEngine solver = NestingEngineRegistry.Create(engineName);
                if (timeLimit is TimeSpan bound)
                    solver = new DeadlineNestingEngine(solver, bound);
                result = NestPipeline.Run(solver, engineName, new NestPipelineRequest(engineName, remaining,
                    noNewPlates ? NestStockBuilder.FromTemplate(template, null, available.Count) : offered,
                    new NestJobOptions(maxPlates: limit)
                    {
                        // The nest's choices, as Auto Nest in the desktops uses them.
                        PartOrientation = _session.Nest.PartOrientation,
                        CommonLineUsage = _session.Nest.CommonLineUsage,
                        CommonLineKerf = kerf,
                    }), notifier, cancellationToken);
            }
            catch (NotSupportedException ex)
            {
                return $"Error: whole-job request unsupported: {ex.Message}. Nothing committed.";
            }
            catch (TimeoutException ex)
            {
                return $"Error: {ex.Message} Nothing committed. Allow more time or try another engine.";
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!result.CanKeep || !result.IsValid)
                return "Error: invalid whole-job proposal. Nothing committed. " + string.Join("; ", result.Violations);

            var placed = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
            foreach (var sheet in result.Plates)
                foreach (var part in sheet.Parts)
                    placed[part.BaseDrawing] = placed.GetValueOrDefault(part.BaseDrawing) + sheet.Quantity;
            if (remaining.Any(item => placed.GetValueOrDefault(item.Drawing) != item.Quantity))
            {
                var summary = string.Join(", ", remaining.Select(item =>
                    $"{item.Drawing.Name}: {placed.GetValueOrDefault(item.Drawing)}/{item.Quantity} newly placed"));
                var reasons = string.Join("; ", result.Unplaced.Select(u => u.Describe()));
                return $"Error: incomplete whole-job proposal ({result.StopReason}); {summary}. Unplaced: {reasons}. Nothing committed. A solver's no-placement result does not prove geometric impossibility.";
            }
            if (result.Raw.Plates.Count > limit)
                return "Error: proposal exceeds the allowed sheet count. Nothing committed.";

            var costSummary = NestCostSummary.FromAccepted(result);

            // Build the entire target map before attaching a single part. Indexes in a mixed
            // stock proposal are solver ordinals, not indexes into the session's empty plates.
            var usedTargets = new HashSet<Plate>(ReferenceEqualityComparer.Instance);
            var layouts = result.Plates.Where(p => p.Parts.Count > 0).ToList();
            var targets = new List<(Plate plate, bool created, string stockId)>();
            foreach (var proposed in layouts)
            {
                var stock = OfferedFor(proposed, offered);
                var target = new[] { template }.Concat(existing.Where(p => !ReferenceEquals(p, template)))
                    .FirstOrDefault(p => !usedTargets.Contains(p)
                        && !_session.IsConsumedStockPlate(p)
                        && p.IsBlank && p.CutOffs.Count == 0
                        && SameStock(p, template, stock));
                var created = target == null;
                if (created && noNewPlates)
                    return "Error: no compatible empty target for the proposed layout. Nothing committed.";
                target ??= new Plate(proposed.Stock.Size)
                {
                    GrainAngle = template.GrainAngle,
                    CuttingParameters = template.CuttingParameters,
                };
                usedTargets.Add(target);
                targets.Add((target, created, stock.Id));
            }
            // Reserve physical copies separately from display-layout targets. Do this
            // only after mapping every layout, so a repeat cannot steal a residual's
            // target. A rejected/canceled proposal reserves nothing and deletes nothing.
            var reservations = new List<List<Plate>>();
            foreach (var proposed in layouts)
            {
                var stock = OfferedFor(proposed, offered);
                var copies = existing.Where(p => !usedTargets.Contains(p)
                    && !_session.IsConsumedStockPlate(p)
                    && p.IsBlank && p.CutOffs.Count == 0
                    && SameStock(p, template, stock))
                    .Take(proposed.Quantity - 1).ToList();
                if (noNewPlates && copies.Count != proposed.Quantity - 1)
                    return "Error: insufficient unused physical stock for the repeated layout. Nothing committed.";
                usedTargets.UnionWith(copies);
                reservations.Add(copies);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var next = 0;
            NestPipelineCommit.ApplyToPlates(result, () =>
            {
                var (target, created, _) = targets[next++];
                if (created)
                    _session.Nest.Plates.Add(target);
                return target;
            }, token: cancellationToken);
            for (var i = 0; i < targets.Count; i++)
                _session.ReserveStockCopies(targets[i].plate, reservations[i]);
            foreach (var item in parsed.items)
                item.Drawing.Quantity.Required = item.Quantity;
            if (sheets != null)
            {
                _session.Nest.PlateOptions = offered.Select(s => new PlateOption
                { Width = s.Size.Width, Length = s.Size.Length, Cost = s.Cost ?? 0 }).ToList();
            }
            var lines = new StringBuilder();
            lines.AppendLine($"Cost basis={costSummary.Basis}, gross total={costSummary.GrossTotal}, estimated salvage credit={costSummary.SalvageCredit}, net score={costSummary.NetScore}");
            foreach (var usage in costSummary.Stock)
                lines.AppendLine($"  {usage.StockId}: used={usage.Used}, supplied cost={usage.Cost?.ToString() ?? "unspecified"}, gross subtotal={usage.GrossSubtotal}");
            lines.AppendLine($"Whole job complete: {result.Raw.Plates.Count} sheet(s) placed in {result.Plates.Count} layout(s), {targets.Count(t => t.created)} new layout(s) created.");
            if (sheets != null)
            {
                foreach (var stock in offered)
                {
                    var used = targets.Where(t => t.stockId == stock.Id).Sum(t => t.plate.Quantity);
                    lines.AppendLine($"  {stock.Id} ({stock.Size.Width}x{stock.Size.Length}): used={used}, remaining={stock.Quantity - used}, reused={targets.Count(t => !t.created && t.stockId == stock.Id)}, created={targets.Count(t => t.created && t.stockId == stock.Id)} (layout counts)");
                }
                foreach (var (target, _, stockId) in targets)
                    lines.AppendLine($"  plate {_session.AllPlates().FindIndex(p => ReferenceEquals(p, target))} -> {stockId}");
            }
            foreach (var (target, _, _) in targets)
                AppendRemovedClamps(lines, target);
            AppendCommonLines(lines, parsed.items, targets.Select(t => t.plate), kerf);
            foreach (var item in parsed.items)
                lines.AppendLine($"  {item.Drawing.Name}: requested={item.Quantity}, already={counts[item.Drawing]}, newly placed={placed.GetValueOrDefault(item.Drawing)}, remaining=0");
            lines.Append(SessionEdits.Finish(_session, targets.Select(t => t.plate).ToList()));
            return lines.ToString();
        }

        /// <summary>
        /// The stock a job offers: the template itself without limit, or each of
        /// <paramref name="sheets"/> with the template's settings and its clamps for that size.
        /// </summary>
        private static (IReadOnlyList<NestPlateStock> stock, long total, string error) BuildStock(
            Plate template, SheetStockInput[] sheets)
        {
            if (sheets == null)
                return (NestStockBuilder.FromTemplate(template, null), 0, null);
            if (sheets.Length == 0)
                return (null, 0, "Error: sheets must contain at least one stock size. Nothing committed.");
            var options = new List<PlateOption>(sheets.Length);
            var priced = sheets.Any(s => s?.Cost != null);
            long total = 0;
            for (var i = 0; i < sheets.Length; i++)
            {
                var row = sheets[i];
                if (row == null || !double.IsFinite(row.Width) || !double.IsFinite(row.Length)
                    || !double.IsFinite(row.Width * row.Length)
                    || row.Width <= 0 || row.Length <= 0 || row.Quantity <= 0
                    || row.Length <= template.EdgeSpacing.Left + template.EdgeSpacing.Right
                    || row.Width <= template.EdgeSpacing.Top + template.EdgeSpacing.Bottom)
                    return (null, 0, $"Error: sheets[{i}] requires finite positive usable dimensions and a positive physical quantity. Nothing committed.");
                if (row.Cost is double cost && (!double.IsFinite(cost) || cost <= 0)
                    || priced && row.Cost == null)
                    return (null, 0, $"Error: sheets[{i}] requires a finite positive cost; specify costs on every row or omit all. Nothing committed.");
                var duplicate = options.FindIndex(o => o.Width == row.Width && o.Length == row.Length);
                if (duplicate >= 0)
                    return (null, 0, $"Error: sheets[{i}] duplicates sheets[{duplicate}] size. Nothing committed.");
                total += row.Quantity;
                if (total > int.MaxValue)
                    return (null, 0, "Error: total sheet inventory exceeds the supported sheet limit. Nothing committed.");
                options.Add(new PlateOption
                {
                    Id = $"stock-{i}",
                    Width = row.Width,
                    Length = row.Length,
                    Quantity = row.Quantity,
                    Cost = row.Cost ?? 0,
                });
            }
            return (NestStockBuilder.FromTemplate(template, options), total, null);
        }

        /// <summary>
        /// The stock <paramref name="proposed"/> was cut from, by size (no two offered sizes are the
        /// same): a sheet whose clamps were taken off as a last resort has a stock id of its own.
        /// </summary>
        private static NestPlateStock OfferedFor(ProposedPlate proposed, IReadOnlyList<NestPlateStock> offered) =>
            offered.First(stock => SameSize(stock.Size, proposed.Stock.Size));

        /// <summary>
        /// Whether <paramref name="plate"/> is a sheet of <paramref name="stock"/>, offered from
        /// <paramref name="template"/>: a plate with other clamps, another outline or other
        /// settings would lose them to the layout.
        /// </summary>
        private static bool SameStock(Plate plate, Plate template, NestPlateStock stock)
        {
            var own = NestStockBuilder.FromTemplate(plate, null)[0];
            return SameSize(own.Size, stock.Size)
                && own.PartSpacing == stock.PartSpacing && own.EdgeSpacing.Equals(stock.EdgeSpacing)
                && own.Quadrant == stock.Quadrant && Equals(own.Outline, stock.Outline)
                && Equals(plate.ClampRail, template.ClampRail)
                && GrainMarks.SameKeepOuts(own.ClampZones, stock.ClampZones)
                && plate.GrainAngle == template.GrainAngle
                && SameCuttingParameters(plate.CuttingParameters, template.CuttingParameters);
        }

        private static bool SameSize(Size a, Size b) => a.Width == b.Width && a.Length == b.Length;

        private static bool SameCuttingParameters(CuttingParameters a, CuttingParameters b) =>
            a == null || b == null
                ? a == null && b == null
                : string.Equals(CuttingParametersSerializer.Serialize(a), CuttingParametersSerializer.Serialize(b),
                    StringComparison.Ordinal);

        /// <summary>
        /// The kerf common lines on sheets like <paramref name="template"/> are cut with: its own
        /// cutting settings', unless they are for another job, else the machine's for this one.
        /// Zero, for no common lines, when the nest wants none or neither gives a kerf.
        /// </summary>
        private double CommonLineKerfFor(Plate template)
        {
            if (_session.Nest.CommonLineUsage == CommonLineUsage.Off)
                return 0;
            var own = template.CuttingParameters;
            if (own != null && _machines?.CuttingSettingsMismatch(own, _session.Nest) == null && CommonLineKerf.Of(own) is > 0 and var kerf)
                return kerf;
            return CommonLineKerf.Of(_machines?.SavedMachineCuttingSettings(_session.Nest, out _)?.Parameters);
        }

        private void AppendCommonLines(StringBuilder sb, IEnumerable<NestItem> items, IEnumerable<Plate> plates, double kerf)
        {
            if (_session.Nest.CommonLineUsage == CommonLineUsage.Off || !items.Any(item => item.Drawing.AllowCommonLine))
                return;
            sb.AppendLine(kerf > 0
                ? $"  Common lines: {plates.Sum(plate => plate.CommonLines.Count)} group(s) at kerf {NestServerText.Number(kerf)}"
                : "  Common lines: none, because no kerf is known: neither the plate's cutting settings nor the nest's machine "
                    + "gives one for this material and thickness.");
        }

        // Nothing fit with every clamp in place, so the operator has to pull these before cutting.
        private void AppendRemovedClamps(StringBuilder sb, Plate plate)
        {
            if (plate.RemovedClamps.Count == 0)
                return;
            var index = _session.AllPlates().FindIndex(p => ReferenceEquals(p, plate));
            sb.AppendLine($"  Clamps taken off plate {index} so its parts fit: "
                + string.Join(", ", plate.RemovedClamps.OrderBy(id => id, StringComparer.Ordinal)));
        }

        private static void AppendMixSummary(StringBuilder sb, IReadOnlyList<NestItem> items, IEnumerable<Part> newlyPlaced)
        {
            var counts = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
            foreach (var part in newlyPlaced)
                counts[part.BaseDrawing] = counts.TryGetValue(part.BaseDrawing, out var n) ? n + 1 : 1;

            var placed = new int[items.Count];
            sb.AppendLine("  Requested mix (new placements only):");
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                placed[i] = counts.GetValueOrDefault(item.Drawing);
                var remaining = item.Quantity - placed[i];
                sb.AppendLine($"    [{i}] {item.Drawing.Name}: requested={item.Quantity}, placed={placed[i]}, remaining={remaining}");
            }

            if (placed.All(count => count == 0))
                sb.AppendLine("  Mix: zero progress for all requested drawings.");
            else if (items.Where((item, i) => item.Quantity > placed[i]).Any())
                sb.AppendLine("  Warning: remaining demand in this call; place the outstanding quantities on another sheet before treating the job as complete.");
            else
                sb.AppendLine("  Mix: requested quantities placed in this call.");
        }

        /// <summary>
        /// Resolves the requested fill strategy; an omitted name means Fill. Returns null when the
        /// name is not a single-plate placement strategy.
        /// </summary>
        private static string ResolveStrategy(string engine) => EngineNameResolver.Classify(engine).FillStrategy;

        internal const string OutlinedSheetMessage =
            "Error: Fill strategies need a rectangular sheet. Use autonest_plate or autonest_job "
            + "with engine Irregular. Nothing committed.";

        /// <summary>
        /// The fill tools' refusal for an outlined sheet, naming the MCP tools that can nest it;
        /// null when the plate is rectangular.
        /// </summary>
        private static string OutlinedSheetRefusal(Plate plate) =>
            PlateFillService.Refusal(plate) == null ? null : OutlinedSheetMessage;

        private static string EngineError(string engine)
        {
            var classified = EngineNameResolver.Classify(engine);
            return classified.IsJobEngine
                ? $"Error: engine '{classified.Name}' is a whole-job engine; this tool supports: {string.Join(", ", PlateFillService.BuiltInStrategies)}. Use autonest_plate for whole-job engines."
                : UnknownEngineMessage(classified.Name);
        }

        private static string UnknownEngineMessage(string engineName) =>
            $"Error: unknown engine '{engineName}'. Fill strategies: {string.Join(", ", PlateFillService.BuiltInStrategies)}; jobs engines: {string.Join(", ", NestingEngineRegistry.AvailableEngines.Select(e => e.Name))}";

        internal const string ItemsRequiredMessage = "Error: items is required";

        /// <summary>
        /// The nest items <paramref name="requested"/> names, each drawing by its exact session name;
        /// null and an error for an empty list, an entry without a name, a negative quantity, or a
        /// name that no drawing, several drawings or an earlier entry has.
        /// </summary>
        private (List<NestItem> items, string error) ParseItems(SessionDrawingInput[] requested)
        {
            if (requested == null || requested.Length == 0)
                return (null, ItemsRequiredMessage);

            for (var i = 0; i < requested.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(requested[i]?.Drawing))
                    return (null, $"Error: items[{i}] needs a drawing name");
                if (requested[i].Quantity < 0)
                    return (null, $"Error: negative quantity '{requested[i].Quantity}' is not supported");
            }

            var items = new List<NestItem>();
            var seen = new HashSet<Drawing>(ReferenceEqualityComparer.Instance);

            foreach (var input in requested)
            {
                var name = input.Drawing;
                var matches = _session.AllDrawings().Where(d => d.Name == name).ToArray();
                if (matches.Length == 0)
                    return (null, NestSession.DrawingNotFound(name));
                if (matches.Length > 1)
                    return (null, $"Error: ambiguous drawing name '{name}' matches multiple drawings");
                var drawing = matches[0];
                if (!seen.Add(drawing))
                    return (null, $"Error: duplicate drawing '{name}' in request");

                items.Add(new NestItem
                {
                    Drawing = drawing,
                    Quantity = input.Quantity,
                    Priority = drawing.Priority,
                    StepAngle = drawing.Constraints?.StepAngle ?? 0,
                    RotationStart = drawing.Constraints?.StartAngle ?? 0,
                    RotationEnd = drawing.Constraints?.EndAngle ?? 0,
                });
            }

            return (items, null);
        }
    }
}
