using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using ModelContextProtocol.Server;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Estimating;
using OpenNest.IO;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// A cost estimate of the session's nest: machine time, sheet use and money per plate and per
    /// drawing, through <see cref="NestEstimator"/>, priced with the stored shop rates. Reads the
    /// session and never changes it. It never writes to the nest server, a machine or the shop
    /// rates; the one file it may write is this PC's cached copy of the server's shared settings
    /// (%APPDATA%\OpenNest\SharedSettings), which reading them in Database mode refreshes, as the
    /// desktop does, when the copy is more than a couple of minutes old.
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
        private readonly ShopRatesLookup _rates;

        /// <param name="rates">The shop rates; null reads the stored ones on each estimate.</param>
        public EstimateTools(NestSession session, MachineLookup machines, ShopRatesLookup rates = null)
        {
            _session = session;
            _machines = machines;
            _rates = rates;
        }

        [McpServerTool(Name = "estimate_nest", Title = "Estimate Nest", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "Estimate the session's nest for a quote: machine time, sheet use and money per plate and per drawing, "
                + "as totals over every copy of each plate and per piece. Never changes the session or the nest server: "
                + "a plate without a current cutting plan is planned on a copy. Money comes from the stored shop rates "
                + "(no rate inputs); a missing hourly rate or sheet cost gives null money and a warning, never zero. "
                + "Returns JSON. isComplete is false with unplaced parts or an unplanned or untimed plate; an unplanned "
                + "plate was timed without leads, so its time is low. Times are in seconds, and accelerationLoss is "
                + "already inside them. tableType (twoPallet or singleTable, from the nest's machine) decides idle: on "
                + "two pallets the wait when handling outlasts a cut, on a single table every handling minute. "
                + "Plate indexes are 0-based as in inspect_plate; warnings number plates from 1."
        )]
        public string EstimateNest(
            [Description("0-based index of the plate to estimate, or -1 for every occupied plate")] int plateIndex = -1,
            [Description("Plan plates without a current cutting plan on a copy before timing them (default true)")]
                bool planUnplanned = true,
            [Description("Base feeds in the nest's units (in/min or mm/s); the rates the machine sets win, and "
                + "omitted feeds use built-in defaults")]
                FeedsInput feeds = null,
            [Description("Absolute path to a cutting settings JSON file for planning; omit for each plate's saved "
                + "settings, else the machine's leads")]
                string cuttingParametersPath = null,
            CancellationToken cancellationToken = default
        )
        {
            var nest = _session.Nest;
            if (!nest.Plates.Any(p => p.Parts.Count > 0))
                return "Error: no plate has parts; nothing to estimate";

            IReadOnlyList<int> plates = null;
            if (plateIndex != -1)
            {
                if (!_session.TryGetPlate(plateIndex, out var plate, out var plateError))
                    return plateError;
                if (plate.Parts.Count == 0)
                    return $"Error: plate {plateIndex} has no parts to estimate";
                plates = new[] { plateIndex };
            }

            var cutParameters = Feeds(nest.Units, feeds, out var error);
            if (error != null)
                return error;
            var cutting = Cutting(cuttingParametersPath, out error);
            if (error != null)
                return error;

            var warnings = new List<string>();
            var machine = _machines?.Find(nest.Machine);
            if (nest.Machine != null && machine == null)
                warnings.Add($"Machine '{nest.Machine.Name}' is not on file: no process rates, rapid speed, acceleration or head raise time were used.");
            else if (nest.Machine == null)
                warnings.Add("The nest has no machine: no process rates, rapid speed, acceleration or head raise time were used.");

            ShopRates shopRates = null;
            if (_rates != null)
            {
                shopRates = _rates.Load(out var ratesStatus);
                if (ratesStatus == ShopRatesStatus.Invalid)
                    warnings.Add("The shop rates could not be read, so no money was estimated.");
            }

            var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions
            {
                CutParameters = cutParameters,
                Machine = machine,
                CuttingParameters = cutting,
                PlanUnplanned = planUnplanned,
                PlateIndices = plates,
                ShopRates = shopRates,
            }, cancellationToken);
            warnings.AddRange(estimate.Warnings);

            return JsonSerializer.Serialize(Describe(nest, estimate, warnings), JsonOptions);
        }

        /// <summary>
        /// <see cref="CutParameters.Default"/> in <paramref name="units"/> with the feeds
        /// <paramref name="given"/> (null: none); null and an error when one is not a positive number
        /// (pierce: zero or more).
        /// </summary>
        internal static CutParameters Feeds(Units units, FeedsInput given, out string error)
        {
            error = null;
            var feeds = CutParameters.Default;
            feeds.Units = units;
            if (given == null)
                return feeds;
            foreach (var (name, value) in new[] { ("feedrate", given.Feedrate), ("holeFeedrate", given.HoleFeedrate),
                ("etchFeedrate", given.EtchFeedrate), ("rapidFeedrate", given.RapidFeedrate) })
            {
                if (value is double rate && !(rate > 0 && double.IsFinite(rate)))
                {
                    error = $"Error: {name} must be a positive number";
                    return null;
                }
            }
            if (given.PierceSeconds is double pierce && !(pierce >= 0 && double.IsFinite(pierce)))
            {
                error = "Error: pierceSeconds must be zero or more";
                return null;
            }
            feeds.Feedrate = given.Feedrate ?? feeds.Feedrate;
            feeds.HoleFeedrate = given.HoleFeedrate ?? feeds.HoleFeedrate;
            feeds.EtchFeedrate = given.EtchFeedrate ?? feeds.EtchFeedrate;
            feeds.RapidTravelRate = given.RapidFeedrate ?? feeds.RapidTravelRate;
            feeds.PierceTime = given.PierceSeconds is double seconds ? TimeSpan.FromSeconds(seconds) : feeds.PierceTime;
            return feeds;
        }

        /// <summary>Whether <paramref name="feeds"/> sets any feed or the pierce time.</summary>
        internal static bool HasFeeds(FeedsInput feeds) => feeds != null && (feeds.Feedrate != null
            || feeds.HoleFeedrate != null || feeds.EtchFeedrate != null || feeds.RapidFeedrate != null
            || feeds.PierceSeconds != null);

        /// <summary>The cutting settings file at <paramref name="path"/>, or null for none; an error when it cannot be read.</summary>
        internal static CuttingParameters Cutting(string path, out string error)
        {
            error = null;
            if (path == null)
                return null;
            try
            {
                return CuttingParametersSerializer.DeserializeExplicit(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or NotSupportedException or ArgumentException)
            {
                error = $"Error: cannot read cutting settings '{path}': {ex.Message}";
                return null;
            }
        }

        /// <summary>The estimate_nest JSON object for <paramref name="estimate"/> of <paramref name="nest"/>.</summary>
        internal static object Describe(Nest nest, NestEstimate estimate, List<string> warnings)
        {
            var parameters = estimate.CutParameters;
            return new
            {
                isComplete = estimate.IsComplete,
                isPlanned = estimate.IsPlanned,
                units = nest.Units == Units.Millimeters ? "mm" : "in",
                tableType = TableTypeName(estimate.TableType),
                cutParameters = new
                {
                    feedrate = parameters.Feedrate,
                    holeFeedrate = parameters.HoleFeedrate,
                    etchFeedrate = parameters.EtchFeedrate,
                    rapidFeedrate = parameters.RapidTravelRate,
                    pierceSeconds = parameters.PierceTime.TotalSeconds,
                    headRaiseSeconds = parameters.HeadRaiseTime?.TotalSeconds,
                    acceleration = parameters.Motion != null,
                    processRates = estimate.Process?.Note,
                },
                rates = new
                {
                    hourlyRate = estimate.Rates.HourlyRate,
                    materialMarkup = estimate.Rates.MaterialMarkup,
                    setupMinutes = estimate.Rates.SetupMinutes,
                    remnantSalvageRate = estimate.Rates.SalvageRate,
                    laborRate = estimate.Rates.LaborRate,
                    packingPerPound = estimate.Rates.PackingPerPound,
                    shopWeightUnit = WeightUnitHelper.GetShortString(estimate.Rates.WeightUnit),
                    loadMinutesPerSheet = estimate.Rates.LoadMinutes,
                    unloadMinutes = new
                    {
                        onePerson = estimate.Rates.OnePersonUnloadMinutes,
                        twoPeople = estimate.Rates.TwoPeopleUnloadMinutes,
                        crane = estimate.Rates.CraneUnloadMinutes,
                    },
                    unloadLimits = new
                    {
                        twoPeoplePounds = estimate.UnloadLimits.TwoPeoplePounds,
                        cranePounds = estimate.UnloadLimits.CranePounds,
                        flimsyRatio = estimate.UnloadLimits.FlimsyRatio,
                    },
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
                    breakdown = Breakdown(estimate.Breakdown),
                    sheets = estimate.Sheets,
                    unplaced = estimate.UnplacedQuantity,
                    handling = new
                    {
                        loadMinutes = Round(estimate.LoadMinutes),
                        unloadMinutes = Round(estimate.UnloadMinutes),
                    },
                    idleMinutes = estimate.IdleMinutes is { } idleMinutes ? Round(idleMinutes) : (double?)null,
                    cost = new
                    {
                        sheets = Money(estimate.SheetsCost),
                        remnantCredit = Money(estimate.RemnantCredit),
                        material = Money(estimate.MaterialCost),
                        machine = Money(estimate.MachineCost),
                        setup = Money(estimate.SetupCost),
                        load = Money(estimate.LoadCost),
                        unload = Money(estimate.UnloadCost),
                        packing = Money(estimate.PackingCost),
                        handling = Money(estimate.HandlingCost),
                        idle = Money(estimate.IdleCost),
                        total = Money(estimate.TotalCost),
                    },
                },
                drawings = estimate.Drawings.Select(d => new
                {
                    name = d.Drawing.Name,
                    required = d.RequiredQuantity,
                    nested = d.NestedQuantity,
                    unplaced = d.UnplacedQuantity,
                    sheetEquivalents = Round(d.SheetEquivalents),
                    unload = d.Unload == null ? null : new
                    {
                        handling = UnloadHandlingNames.Format(d.Unload.Handling),
                        overridden = d.Unload.Overridden,
                        pounds = d.Unload.Pounds is { } pounds ? Round(pounds) : (double?)null,
                        lengthRatio = d.Unload.LengthRatio is { } ratio ? Round(ratio) : (double?)null,
                    },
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
                    cost = new
                    {
                        material = Money(d.MaterialCost),
                        machine = Money(d.MachineCost),
                        setup = Money(d.SetupCost),
                        load = Money(d.LoadCost),
                        unload = Money(d.UnloadCost),
                        packing = Money(d.PackingCost),
                        handling = Money(d.HandlingCost),
                        idle = Money(d.IdleCost),
                        total = Money(d.TotalCost),
                        perPiece = new
                        {
                            material = Money(d.MaterialCostPerPiece),
                            machine = Money(d.MachineCostPerPiece),
                            setup = Money(d.SetupCostPerPiece),
                            packing = Money(d.PackingCostPerPiece),
                            handling = Money(d.HandlingCostPerPiece),
                            idle = Money(d.IdleCostPerPiece),
                            total = Money(d.TotalCostPerPiece),
                        },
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
                    cost = p.Cost == null ? null : PlateCost(p.Cost),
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
            breakdown = Breakdown(time.Analysis.PerSheet),
        };

        // Time by kind of motion as Calculate Cut Time shows it: cut-offs in their own motions, nothing spread.
        private static object Breakdown(CutTimeTotals t) => new
        {
            outsideCut = Seconds(t.OutsideCut),
            holeCut = Seconds(t.HoleCut),
            leads = Seconds(t.Leads),
            pierce = Seconds(t.Pierce),
            pierceCount = t.PierceCount,
            etch = Seconds(t.Etch),
            travel = Seconds(t.Travel),
            headRaisedTravel = Seconds(t.HeadRaisedTravel),
            headRaiseCount = t.HeadRaiseCount,
            clamps = Seconds(t.Clamps),
            accelerationLoss = Seconds(t.AccelerationLoss),
        };

        private static TimeSpan Sum(PlateTimeBreakdown time, Func<PartTime, TimeSpan> select) =>
            time.Parts.Aggregate(TimeSpan.Zero, (total, part) => total + select(part));

        private static object PlateCost(PlateCostBreakdown cost) => new
        {
            sheetCost = Money(cost.Sheet.Amount),
            basis = cost.Sheet.Basis switch
            {
                SheetCostBasis.PlateCost => "plateCost",
                SheetCostBasis.NestDefault => "nestDefault",
                SheetCostBasis.Weight => "weight",
                _ => "none",
            },
            chargeFullSheet = cost.ChargeFullSheet,
            remnantCredit = Money(cost.RemnantCredit),
            netSheetCost = Money(cost.NetSheetCost),
            material = Money(cost.MaterialCost),
            machine = Money(cost.MachineCost),
            setup = Money(cost.SetupCost),
            loadMinutes = Round(cost.LoadMinutes),
            unloadMinutes = Round(cost.UnloadMinutes),
            load = Money(cost.LoadCost),
            unload = Money(cost.UnloadCost),
            packing = Money(cost.PackingCost),
            handling = Money(cost.HandlingCost),
            idleMinutes = cost.IdleMinutes is { } idleMinutes ? Round(idleMinutes) : (double?)null,
            idle = Money(cost.IdleCost),
            total = Money(cost.TotalCost),
        };

        internal static double? Money(double? money) => money is double value ? System.Math.Round(value, 4) : null;

        internal static double Seconds(TimeSpan time) => System.Math.Round(time.TotalSeconds, 3);

        internal static double Round(double value) => System.Math.Round(value, 6);

        // How the machine's table is fed, which decides the idle: "twoPallet" or "singleTable".
        internal static string TableTypeName(MachineTableType table) =>
            table == MachineTableType.SingleTable ? "singleTable" : "twoPallet";
    }
}
