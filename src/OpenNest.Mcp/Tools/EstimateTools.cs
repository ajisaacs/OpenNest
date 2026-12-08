using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using ModelContextProtocol.Server;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Desktop.Estimating;
using OpenNest.Estimating;
using OpenNest.IO;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// A cost estimate's inputs for the session's nest: machine time and sheet use per plate and per
    /// drawing (no money), through <see cref="NestEstimator"/>. Reads the session; never changes it
    /// and never writes to the nest server.
    /// </summary>
    [McpServerToolType]
    public class EstimateTools
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
        };

        private readonly NestSession _session;
        private readonly MachineLookup _machines;

        public EstimateTools(NestSession session, MachineLookup machines)
        {
            _session = session;
            _machines = machines;
        }

        [McpServerTool(Name = "estimate_nest")]
        [Description(
            "Estimate the session's nest for a quote, without money: machine time (cut, pierce, etch, travel, and "
                + "each part's share of cut-offs and clamp removal) and sheet use per plate and per drawing, totals and "
                + "per piece, over every copy of each plate. Feeds come from the nest machine's process rates for the "
                + "nest's material and thickness, else the feeds given here, else built-in defaults; etch is always "
                + "timed. A plate without a current cutting plan is planned on a copy first (the session's nest is never "
                + "changed); one whose parts already have lead-ins is timed as sequenced (asSequenced), and one that "
                + "cannot be planned is timed as it is and marked unplanned (no leads, so its time is low). Returns JSON "
                + "with isComplete (false with unplaced parts, an unplanned plate or an untimed plate), isPlanned and "
                + "warnings. Times are in seconds; "
                + "plate indexes are 0-based as in get_plate_info, while warnings number plates from 1."
        )]
        public string EstimateNest(
            [Description("Index of the plate to estimate, or -1 for every occupied plate")] int plateIndex = -1,
            [Description("Plan plates without a current cutting plan on a copy before timing them")]
                bool planUnplanned = true,
            [Description("Outside feed in the nest's units (in/min or mm/s); the machine's process rate wins")]
                double? feedrate = null,
            [Description("Hole feed; the machine's process rate wins")] double? holeFeedrate = null,
            [Description("Etch feed; the machine's process rate wins")] double? etchFeedrate = null,
            [Description("Rapid traverse rate in the nest's units")] double? rapidFeedrate = null,
            [Description("Pierce time in seconds; the machine's process rate wins")] double? pierceSeconds = null,
            [Description("Absolute path to a cutting settings JSON file for planning; omit to use each plate's saved "
                + "settings, else the machine's leads for the nest's thickness")]
                string cuttingParametersPath = null,
            CancellationToken cancellationToken = default
        )
        {
            var nest = EstimatedNest();
            if (!nest.Plates.Any(p => p.Parts.Count > 0))
                return "Error: no plate has parts; nothing to estimate";

            IReadOnlyList<int> plates = null;
            if (plateIndex != -1)
            {
                if (plateIndex < 0 || plateIndex >= nest.Plates.Count)
                    return $"Error: plate {plateIndex} not found";
                if (nest.Plates[plateIndex].Parts.Count == 0)
                    return $"Error: plate {plateIndex} has no parts to estimate";
                plates = new[] { plateIndex };
            }

            var feeds = CutParameters.Default;
            feeds.Units = nest.Units;
            foreach (var (name, value) in new[] { ("feedrate", feedrate), ("holeFeedrate", holeFeedrate),
                ("etchFeedrate", etchFeedrate), ("rapidFeedrate", rapidFeedrate) })
            {
                if (value is double rate && !(rate > 0 && double.IsFinite(rate)))
                    return $"Error: {name} must be a positive number";
            }
            if (pierceSeconds is double pierce && !(pierce >= 0 && double.IsFinite(pierce)))
                return "Error: pierceSeconds must be zero or more";
            feeds.Feedrate = feedrate ?? feeds.Feedrate;
            feeds.HoleFeedrate = holeFeedrate ?? feeds.HoleFeedrate;
            feeds.EtchFeedrate = etchFeedrate ?? feeds.EtchFeedrate;
            feeds.RapidTravelRate = rapidFeedrate ?? feeds.RapidTravelRate;
            feeds.PierceTime = pierceSeconds is double seconds ? TimeSpan.FromSeconds(seconds) : feeds.PierceTime;

            CuttingParameters cutting = null;
            if (cuttingParametersPath != null)
            {
                try
                {
                    cutting = CuttingParametersSerializer.DeserializeExplicit(File.ReadAllText(cuttingParametersPath));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                    or NotSupportedException or ArgumentException)
                {
                    return $"Error: cannot read cutting settings '{cuttingParametersPath}': {ex.Message}";
                }
            }

            var warnings = new List<string>();
            var machine = _machines?.Find(nest.Machine);
            if (nest.Machine != null && machine == null)
                warnings.Add($"Machine '{nest.Machine.Name}' is not on file: no process rates or acceleration were used.");
            else if (nest.Machine == null)
                warnings.Add("The nest has no machine: no process rates or acceleration were used.");

            var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions
            {
                CutParameters = feeds,
                Machine = machine,
                CuttingParameters = cutting,
                PlanUnplanned = planUnplanned,
                PlateIndices = plates,
            }, cancellationToken);
            warnings.AddRange(estimate.Warnings);

            return JsonSerializer.Serialize(Describe(nest, estimate, warnings), JsonOptions);
        }

        /// <summary>The loaded nest when it is the whole session; otherwise a nest of everything in it.</summary>
        private Nest EstimatedNest() =>
            _session.Nest != null && _session.Plates.Count == 0 && _session.Drawings.Count == 0
                ? _session.Nest
                : _session.Snapshot(null);

        private static object Describe(Nest nest, NestEstimate estimate, List<string> warnings)
        {
            var parameters = estimate.CutParameters;
            return new
            {
                isComplete = estimate.IsComplete,
                isPlanned = estimate.IsPlanned,
                units = nest.Units == Units.Millimeters ? "mm" : "in",
                cutParameters = new
                {
                    feedrate = parameters.Feedrate,
                    holeFeedrate = parameters.HoleFeedrate,
                    etchFeedrate = parameters.EtchFeedrate,
                    rapidFeedrate = parameters.RapidTravelRate,
                    pierceSeconds = parameters.PierceTime.TotalSeconds,
                    acceleration = parameters.Motion != null,
                    processRates = estimate.Process?.Note,
                },
                totals = new
                {
                    seconds = Seconds(estimate.Total),
                    cut = Seconds(estimate.Cut),
                    pierce = Seconds(estimate.Pierce),
                    pierceCount = estimate.PierceCount,
                    etch = Seconds(estimate.Etch),
                    travel = Seconds(estimate.Travel),
                    cutOffs = Seconds(estimate.CutOffs),
                    clamps = Seconds(estimate.Clamps),
                    sheets = estimate.Sheets,
                    unplaced = estimate.UnplacedQuantity,
                },
                drawings = estimate.Drawings.Select(d => new
                {
                    name = d.Drawing.Name,
                    required = d.RequiredQuantity,
                    nested = d.NestedQuantity,
                    unplaced = d.UnplacedQuantity,
                    sheetEquivalents = Round(d.SheetEquivalents),
                    total = Times(d.Total, d.Cut, d.Pierce, d.Etch, d.Travel, d.CutOffShare, d.ClampShare),
                    pierceCount = d.PierceCount,
                    perPiece = new
                    {
                        seconds = Seconds(d.TotalPerPiece),
                        cut = Seconds(d.CutPerPiece),
                        pierce = Seconds(d.PiercePerPiece),
                        pierces = Round(d.PiercesPerPiece),
                        etch = Seconds(d.EtchPerPiece),
                        travel = Seconds(d.TravelPerPiece),
                        cutOffShare = Seconds(d.CutOffSharePerPiece),
                        clampShare = Seconds(d.ClampSharePerPiece),
                        sheetEquivalents = Round(d.SheetEquivalentsPerPiece),
                    },
                }),
                plates = estimate.Plates.Select(p => new
                {
                    index = p.PlateIndex,
                    quantity = p.Quantity,
                    plan = p.Plan switch
                    {
                        PlateEstimatePlan.Planned => "planned",
                        PlateEstimatePlan.PlannedForEstimate => "plannedForEstimate",
                        PlateEstimatePlan.AsSequenced => "asSequenced",
                        _ => "unplanned",
                    },
                    planVerified = p.PlanVerified,
                    planNote = p.PlanNote,
                    utilization = Round(p.Utilization),
                    timed = p.IsTimed,
                    perSheet = p.Time == null ? null : PlateTimes(p.Time),
                    seconds = p.Time == null ? (double?)null : Seconds(p.Time.TotalForQuantity),
                }),
                warnings,
            };
        }

        private static object Times(TimeSpan total, TimeSpan cut, TimeSpan pierce, TimeSpan etch, TimeSpan travel,
            TimeSpan cutOffShare, TimeSpan clampShare) => new
            {
                seconds = Seconds(total),
                cut = Seconds(cut),
                pierce = Seconds(pierce),
                etch = Seconds(etch),
                travel = Seconds(travel),
                cutOffShare = Seconds(cutOffShare),
                clampShare = Seconds(clampShare),
            };

        private static object PlateTimes(PlateTimeBreakdown time) => new
        {
            seconds = Seconds(time.Total),
            cut = Seconds(Sum(time, t => t.Cut)),
            pierce = Seconds(Sum(time, t => t.Pierce)),
            pierceCount = time.Parts.Sum(t => t.PierceCount),
            etch = Seconds(Sum(time, t => t.Etch)),
            travel = Seconds(Sum(time, t => t.Travel)),
            cutOffs = Seconds(time.CutOffs),
            clamps = Seconds(time.Clamps),
        };

        private static TimeSpan Sum(PlateTimeBreakdown time, Func<PartTime, TimeSpan> select) =>
            time.Parts.Aggregate(TimeSpan.Zero, (total, part) => total + select(part));

        private static double Seconds(TimeSpan time) => System.Math.Round(time.TotalSeconds, 3);

        private static double Round(double value) => System.Math.Round(value, 6);
    }
}
