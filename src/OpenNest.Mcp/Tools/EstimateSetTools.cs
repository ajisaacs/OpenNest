using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Desktop.Estimating;
using OpenNest.Engine.Jobs;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    /// <summary>A session drawing and how many of it, with the material group values it lacks.</summary>
    public sealed class SetDrawingInput
    {
        /// <summary>The session drawing's exact name.</summary>
        public string Drawing { get; set; }

        public int Quantity { get; set; } = 1;

        public string Material { get; set; }

        public string Grade { get; set; }

        public double? Thickness { get; set; }

        /// <summary>laser, waterjet or plasma.</summary>
        public string CutType { get; set; }
    }

    /// <summary>
    /// A quote of drawings and quantities: a dry run of Make Nests (<see cref="NestEstimator.EstimateSet"/>)
    /// that groups, nests, plans and prices them on throwaway nests and returns JSON. It changes
    /// neither the session nor the nest server: library sets and drawings are only read, and
    /// nothing is saved, released or numbered. Like estimate_nest, the one file it may write is
    /// this PC's cached copy of the server's shared settings.
    /// </summary>
    [McpServerToolType]
    public class EstimateSetTools
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        private readonly NestSession _session;
        private readonly MachineSettingsSource _settings;
        private readonly ShopRatesLookup _rates;
        private readonly NestServerContext _server;

        /// <param name="settings">Where the nest defaults and machines are read from, never written.</param>
        /// <param name="rates">The shop rates; null reads the stored ones.</param>
        /// <param name="server">The nest server for library sets and drawings; null or one with an error in File mode.</param>
        public EstimateSetTools(NestSession session, MachineSettingsSource settings, ShopRatesLookup rates = null,
            NestServerContext server = null)
        {
            _session = session;
            _settings = settings;
            _rates = rates;
            _server = server;
        }

        [McpServerTool(Name = "estimate_set")]
        [Description(
            "Quote a set of drawings: a dry run of Make Nests that saves nothing. The drawings are grouped as Make "
                + "Nests groups them (material, grade, thickness, units, cut type), each group is nested fresh (never merged "
                + "into a Draft nest, as Make Nests may) on a throwaway "
                + "nest made from the nest defaults with the desktop's engine, on the machine's Plate Sizes for its "
                + "material and thickness (else the nest defaults' plate) unless sheetSizes are given, then planned on a "
                + "copy and timed and priced as estimate_nest does. Drawings come from the session (loaded nest or "
                + "imported, by exact name) and, in Database mode, from the library (sets and drawings by id or exact "
                + "name; the server is only read). A session drawing's material, grade and thickness come from the "
                + "input, else its library link, else its own material, else the session nest's. Returns JSON: "
                + "isComplete (false with any unplaced part, refused or failed group, or unplanned plate), totals, each "
                + "drawing's requested, placed and unplaced quantity with time, money and sheet share per piece, and each "
                + "group with its key, sheets and the estimate_nest JSON of its nest (null when it was not nested). Times "
                + "in seconds; money is null where a rate or sheet cost is missing, and the totals' time, sheets and money "
                + "are null when a group was refused or failed to nest.")]
        public async Task<string> EstimateSet(
            [Description("Session drawings: [{\"drawing\": exact name, \"quantity\": n, \"material\"?, \"grade\"?, \"thickness\"?, \"cutType\"?: laser|waterjet|plasma}] (optional)")]
                SetDrawingInput[] drawings = null,
            [Description("Library sets (Database mode): [{\"set\": id or exact name, \"quantity\": kits}] (optional)")]
                ReleaseSetInput[] sets = null,
            [Description("Library drawings (Database mode): [{\"drawing\": id or exact name, \"quantity\": n}] (optional)")]
                DrawingQuantityInput[] libraryDrawings = null,
            [Description("Include archived library drawings (default false: they are left out)")] bool includeArchived = false,
            [Description("Sheet sizes for every group as WIDTHxLENGTH in the group's units, e.g. [\"60x120\"]: one is the "
                + "only sheet, several are offered together. Omit for Make Nests' stock.")]
                string[] sheetSizes = null,
            [Description("Time limit per Auto Nest solve in seconds, keeping the best valid layout by then (optional; "
                + "Default and Irregular then search for the whole limit)")]
                double? timeLimitSeconds = null,
            [Description("Whole-job engine name (optional; default: the engine last chosen on the desktop)")] string engine = null,
            [Description("Machine to nest, time and price on, by id or exact name (optional; default: the nest defaults' "
                + "machine). Its Plate Sizes, leads and process rates and its shop-rate hourly rate are used instead; "
                + "the stored nest defaults are not changed")]
                string machine = null,
            [Description("Outside feed in the drawings' units (in/min or mm/s); the machine's process rate wins")]
                double? feedrate = null,
            [Description("Hole feed; the machine's process rate wins")] double? holeFeedrate = null,
            [Description("Etch feed; the machine's process rate wins")] double? etchFeedrate = null,
            [Description("Rapid traverse rate")] double? rapidFeedrate = null,
            [Description("Pierce time in seconds; the machine's process rate wins")] double? pierceSeconds = null,
            [Description("Absolute path to a cutting settings JSON file for planning; omit for the machine's leads")]
                string cuttingParametersPath = null,
            CancellationToken cancellationToken = default)
        {
            var warnings = new List<string>();
            var items = new List<SetEstimateItem>();
            foreach (var input in drawings ?? Array.Empty<SetDrawingInput>())
            {
                var (item, error) = SessionItem(input);
                if (item == null)
                    return error;
                items.Add(item);
            }
            SetEstimateLibrary library = null;
            NestServerLookup lookup = null;
            if ((sets?.Length ?? 0) + (libraryDrawings?.Length ?? 0) > 0)
            {
                if (_server == null || _server.Error != null)
                    return "Error: " + (_server?.Error ?? "Library sets and drawings need Database mode.");
                lookup = new NestServerLookup(_server);
                try
                {
                    var (lines, error) = await lookup.LibraryLinesAsync(sets, libraryDrawings, includeArchived,
                        cancellationToken);
                    if (lines == null)
                        return "Error: " + error;
                    library = lines;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return "Error: the library could not be read: " + ex.Message;
                }
            }
            if (items.Count == 0 && library == null)
                return "Error: give at least one session drawing, set or library drawing to estimate.";

            var sizes = SheetSizes.Parse(sheetSizes, out var sizeError);
            if (sizes == null)
                return "Error: " + sizeError;
            if (timeLimitSeconds is double limit && !(limit > 0 && double.IsFinite(limit)))
                return "Error: timeLimitSeconds must be a positive number of seconds.";
            string engineName = null;
            if (!string.IsNullOrWhiteSpace(engine))
            {
                engineName = NestingEngineRegistry.ResolveName(engine.Trim());
                if (engineName == null)
                    return $"Error: Unknown engine '{engine}'. Available: "
                        + string.Join(", ", NestingEngineRegistry.AvailableEngines.Select(e => e.Name)) + ".";
            }

            // Make Nests' groups decide which units the feeds and leads meet and which packages are read:
            // a refused group is not nested, so it needs neither.
            SetReleasePlan plan;
            try
            {
                plan = NestEstimator.PlanSet(items, library);
            }
            catch (ArgumentException ex)
            {
                return "Error: " + ex.Message;
            }
            var nested = plan.Groups.Where(g => g.CanRelease).ToList();
            var units = nested.Select(g => g.Units).Distinct().ToList();
            CutParameters feeds = null;
            if (feedrate != null || holeFeedrate != null || etchFeedrate != null || rapidFeedrate != null || pierceSeconds != null)
            {
                if (units.Count > 1)
                    return "Error: feeds are in one unit system, but the groups to nest are in inches and millimeters; omit the feeds.";
                feeds = EstimateTools.Feeds(units.FirstOrDefault(), feedrate, holeFeedrate, etchFeedrate, rapidFeedrate,
                    pierceSeconds, out var feedError);
                if (feeds == null)
                    return feedError;
            }
            var cutting = EstimateTools.Cutting(cuttingParametersPath, out var cuttingError);
            if (cuttingError != null)
                return cuttingError;
            if (cutting != null && units.Count > 1)
                return "Error: the cutting settings file has no units, but the groups to nest are in inches and millimeters; "
                    + "omit cuttingParametersPath.";

            if (library != null)
            {
                var libraryIds = library.Sets.SelectMany(l => l.Set.Members.Select(m => m.DrawingId))
                    .Concat(library.Drawings.Select(d => d.Drawing.Id)).ToHashSet();
                try
                {
                    var (packages, packageWarnings, error) = await lookup.LibraryPackagesAsync(
                        nested.SelectMany(g => g.Items).Select(i => i.Drawing).Where(r => libraryIds.Contains(r.Id)),
                        cancellationToken);
                    if (packages == null)
                        return "Error: " + error;
                    library = library with { Packages = packages };
                    warnings.AddRange(packageWarnings);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return "Error: the library could not be read: " + ex.Message;
                }
            }

            var defaults = _settings.LoadSavedNestDefaults(out var defaultsStatus);
            if (defaultsStatus == NestDefaultsStatus.Invalid)
                warnings.Add("The nest defaults could not be read, so built-in defaults were used.");
            var machines = _settings.LoadSavedMachines();
            if (!string.IsNullOrWhiteSpace(machine))
            {
                var (chosen, machineError) = FindMachine(machines, machine.Trim());
                if (chosen == null)
                    return "Error: " + machineError;
                // A copy, so the throwaway nests get this machine and the stored defaults stay as they are.
                defaults = defaults.ConvertedTo(defaults.Units);
                defaults.MachineId = chosen.Id;
            }
            ShopRates shopRates = null;
            if (_rates != null)
            {
                shopRates = _rates.Load(out var ratesStatus);
                if (ratesStatus == ShopRatesStatus.Invalid)
                    warnings.Add("The shop rates could not be read, so no money was estimated.");
            }

            SetEstimate estimate;
            try
            {
                estimate = NestEstimator.EstimateSet(items, library, new SetEstimateOptions
                {
                    NestDefaults = defaults,
                    Machines = machines,
                    SupportGrid = _settings.LoadSupportGridSettings,
                    EngineName = engineName,
                    TimeLimit = timeLimitSeconds is double seconds ? TimeSpan.FromSeconds(seconds) : null,
                    SheetSizes = sizes,
                    Estimate = new NestEstimateOptions
                    {
                        CutParameters = feeds,
                        CuttingParameters = cutting,
                        ShopRates = shopRates,
                    },
                }, null, cancellationToken);
            }
            catch (ArgumentException ex)
            {
                return "Error: " + ex.Message;
            }
            warnings.AddRange(estimate.Warnings);
            return JsonSerializer.Serialize(Describe(estimate, warnings), JsonOptions);
        }

        private (SetEstimateItem Item, string Error) SessionItem(SetDrawingInput input)
        {
            if (string.IsNullOrWhiteSpace(input?.Drawing))
                return (null, "Error: every session drawing needs a name.");
            var drawing = _session.GetDrawing(input.Drawing.Trim());
            if (drawing == null)
                return (null, $"Error: no session drawing is named '{input.Drawing}'. Session drawings: "
                    + string.Join(", ", _session.AllDrawings().Where(d => !d.IsCutOff).Select(d => d.Name)) + ".");
            CutType? cutType = null;
            if (!string.IsNullOrWhiteSpace(input.CutType))
            {
                if (!Enum.TryParse<CutType>(input.CutType.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                    return (null, $"Error: cut type '{input.CutType}' is not laser, waterjet or plasma.");
                cutType = parsed;
            }
            if (input.Thickness is double thickness && !(thickness > 0 && double.IsFinite(thickness)))
                return (null, $"Error: the thickness of '{input.Drawing}' must be a positive number.");

            // What the drawing and its library link lack comes from the session's nest. An empty
            // session's nest gives nothing: it names no material or grade, has no thickness, and is in
            // inches, which an unlinked drawing defaults to anyway.
            var nest = _session.Nest;
            var link = drawing.Library;
            var unnamed = Blank(link?.MaterialName) && Blank(drawing.Material?.Name);
            return (new SetEstimateItem(drawing, input.Quantity)
            {
                MaterialName = input.Material ?? (unnamed ? nest.Material?.Name : null),
                MaterialGrade = input.Grade ?? (unnamed && Blank(link?.MaterialGrade) && Blank(drawing.Material?.Grade)
                    ? nest.Material?.Grade : null),
                Thickness = input.Thickness ?? (link is { Thickness: > 0 } || !(nest.Thickness > 0) ? null : (double?)nest.Thickness),
                Units = link != null ? null : nest.Units,
                CutType = cutType,
            }, null);
        }

        private static bool Blank(string text) => string.IsNullOrWhiteSpace(text);

        // A machine on file by id, else by exact name (case ignored); an ambiguous name asks for the id.
        internal static (MachineConfig Machine, string Error) FindMachine(IReadOnlyList<MachineConfig> machines, string key)
        {
            if (Guid.TryParse(key, out var id))
            {
                var byId = machines.FirstOrDefault(m => m.Id == id);
                if (byId != null)
                    return (byId, null);
            }
            var named = machines.Where(m => string.Equals(m.Name?.Trim(), key, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 1)
                return (named[0], null);
            var list = string.Join(", ", machines.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(m => $"{m.Name} ({m.Id:D})"));
            return named.Count > 1
                ? (null, $"{named.Count} machines are named '{key}'; use an id: {list}.")
                : (null, $"no machine is named '{key}'. Machines: {list}.");
        }

        private static object Describe(SetEstimate estimate, List<string> warnings) => new
        {
            isComplete = estimate.IsComplete,
            totals = new
            {
                seconds = estimate.Total is TimeSpan total ? EstimateTools.Seconds(total) : (double?)null,
                sheets = estimate.Sheets,
                unplaced = estimate.UnplacedQuantity,
                handlingSeconds = estimate.HandlingTime is TimeSpan handling ? EstimateTools.Seconds(handling) : (double?)null,
                idleSeconds = estimate.IdleTime is TimeSpan idle ? EstimateTools.Seconds(idle) : (double?)null,
                cost = new
                {
                    sheets = EstimateTools.Money(estimate.SheetsCost),
                    remnantCredit = EstimateTools.Money(estimate.RemnantCredit),
                    material = EstimateTools.Money(estimate.MaterialCost),
                    machine = EstimateTools.Money(estimate.MachineCost),
                    setup = EstimateTools.Money(estimate.SetupCost),
                    packing = EstimateTools.Money(estimate.PackingCost),
                    handling = EstimateTools.Money(estimate.HandlingCost),
                    idle = EstimateTools.Money(estimate.IdleCost),
                    total = EstimateTools.Money(estimate.TotalCost),
                },
            },
            drawings = estimate.Drawings.Select(d => new
            {
                name = d.Name,
                group = d.GroupKey,
                requested = d.RequestedQuantity,
                placed = d.PlacedQuantity,
                unplaced = d.UnplacedQuantity,
                sheetEquivalents = EstimateTools.Round(d.SheetEquivalents),
                perPiece = new
                {
                    seconds = EstimateTools.Seconds(d.TimePerPiece),
                    cost = EstimateTools.Money(d.CostPerPiece),
                    sheetEquivalents = EstimateTools.Round(d.SheetEquivalentsPerPiece),
                },
            }),
            groups = estimate.Groups.Select(g => new
            {
                key = g.Key,
                material = g.MaterialName,
                grade = g.MaterialGrade,
                thickness = g.Thickness,
                units = g.Units == Units.Millimeters ? "mm" : "in",
                cutType = g.CutType.ToString().ToLowerInvariant(),
                isComplete = g.IsComplete,
                refusal = g.Refusal.Length == 0 ? null : g.Refusal,
                error = g.Error.Length == 0 ? null : g.Error,
                note = g.Note.Length == 0 ? null : g.Note,
                nested = g.IsNested,
                engine = g.EngineName,
                sheets = g.Sheets,
                unplaced = g.UnplacedQuantity,
                estimate = g.Estimate == null ? null : EstimateTools.Describe(g.Nest, g.Estimate, g.Estimate.Warnings.ToList()),
            }),
            warnings,
        };
    }
}
