using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Estimating;
using OpenNest.IO;

namespace OpenNest.Desktop.Estimating;

/// <summary>
/// Times and prices a nest per plate and per drawing for a cost estimate: machine time by kind,
/// each drawing's share of the sheets, and money from the shop rates. A plate without a current
/// cutting plan is planned headless on an in-memory copy of the nest (<see cref="NestSnapshot"/>), as MCP
/// <c>plan_cutting</c> and <c>apply_cutting_plan</c> plan, so the user's nest is never changed or
/// stamped. See docs/nest-estimates.md.
/// </summary>
public static partial class NestEstimator
{
    /// <summary>Estimates <paramref name="nest"/>; runs on the caller's thread.</summary>
    /// <exception cref="ArgumentException">
    /// <see cref="NestEstimateOptions.CutParameters"/> are not in the nest's units.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">A plate index is not in the nest.</exception>
    public static NestEstimate Estimate(Nest nest, NestEstimateOptions options = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(nest);
        options ??= new NestEstimateOptions();
        var indices = PlateIndices(nest, options.PlateIndices);
        var process = CutTimeProcess.For(options.Machine, nest);
        var parameters = CutParametersFor(nest, options.CutParameters, options.Machine);
        var warnings = new List<string>();
        var shopRates = options.ShopRates;
        if (shopRates == null)
        {
            shopRates = LoadShopRates(out var ratesStatus);
            if (ratesStatus == ShopRatesStatus.Invalid)
                warnings.Add("The shop rates could not be read, so no money was estimated.");
        }
        var rates = RatesFor(shopRates, nest, options.Machine);
        if (rates.HourlyRate == null)
            warnings.Add(MachineName(nest, options.Machine) is { } machineName
                ? $"The shop rates have no hourly rate for machine '{machineName}', so machine and setup costs were not estimated."
                : "The nest has no machine, so there is no hourly rate: machine and setup costs were not estimated.");
        if (EfficiencyWarning(shopRates, nest, options.Machine) is { } efficiency)
            warnings.Add(efficiency);
        var unpriced = new List<int>();
        var limits = UnloadLimitsFor(shopRates);
        var unloads = new Dictionary<Drawing, PartUnload>(ReferenceEqualityComparer.Instance);

        // Plates needing a plan are planned on one copy of the whole nest; the original is only read.
        Nest copy = null;
        string copyError = null;
        var drawingOf = new Dictionary<Drawing, Drawing>(ReferenceEqualityComparer.Instance);
        var unmatched = new HashSet<int>();
        if (options.PlanUnplanned && indices.Any(i => NeedsPlan(nest.Plates[i])))
        {
            try
            {
                copy = CopyOf(nest, drawingOf, unmatched);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                copyError = $"The nest could not be copied for planning: {ex.Message}";
            }
        }

        // The nest posts as one program, the sheets fed in turn, so setup is paid once and
        // spread over the nest's plates by sheet area times copies; a plate without parts takes none.
        // Weighing against every plate, not only the estimated ones, keeps a subset to its own share.
        var setupWeight = nest.Plates.Sum(SetupWeight);

        // Every part of a drawing unloads the same way; a copy's drawing is judged as its original.
        Drawing Original(Drawing drawing) => drawingOf.TryGetValue(drawing, out var original) ? original : drawing;
        PartUnload UnloadOf(Drawing drawing)
        {
            drawing = Original(drawing);
            if (!unloads.TryGetValue(drawing, out var unload))
            {
                unload = UnloadFor(nest, drawing, limits, options.Machine, options.Materials);
                unloads.Add(drawing, unload);
            }
            return unload;
        }

        var plates = new List<PlateEstimate>(indices.Count);
        foreach (var index in indices)
        {
            token.ThrowIfCancellationRequested();
            var original = nest.Plates[index];
            var timed = original;
            var verified = false;
            string note;
            PlateEstimatePlan plan;
            var status = PlatePlanStatus.Of(original);
            if (status.State is PlatePlanState.Ready or PlatePlanState.Unverified)
            {
                plan = PlateEstimatePlan.Planned;
                verified = status.State == PlatePlanState.Ready;
                note = verified ? null : "The plate's plan is unverified.";
            }
            else if (original.Parts.Count == 0)
            {
                plan = PlateEstimatePlan.Unplanned;
                note = "The plate has no parts.";
            }
            else if (IsSequenced(original))
            {
                // Re-planning would change the order and leads that would be posted.
                var (withLeadIns, count) = LeadIns(original);
                if (withLeadIns == count)
                {
                    plan = PlateEstimatePlan.AsSequenced;
                    note = "Timed as sequenced, not planned: every part has lead-ins but Plan Cutting was not applied.";
                }
                else
                {
                    plan = PlateEstimatePlan.Unplanned;
                    note = $"it has no plan and only {withLeadIns} of {count} parts have lead-ins, so it was timed as "
                        + "sequenced, not re-planned";
                    warnings.Add($"Plate {index + 1}: timed without a cutting plan ({note}), "
                        + "so leads are missing and the time is low.");
                }
            }
            else
            {
                if (!options.PlanUnplanned)
                    note = UnplannedReason(status, "planning was not requested");
                else if (copy == null)
                    note = copyError;
                else if (unmatched.Contains(index))
                    note = "its drawings could not be matched by name to the copy made for planning";
                else
                {
                    var outcome = PlanCopy(copy, copy.Plates[index], index, options, parameters, token);
                    note = outcome.Note;
                    verified = outcome.Verified;
                    if (outcome.Installed)
                        timed = copy.Plates[index];
                }
                plan = ReferenceEquals(timed, original) ? PlateEstimatePlan.Unplanned : PlateEstimatePlan.PlannedForEstimate;
                if (plan == PlateEstimatePlan.Unplanned)
                    warnings.Add($"Plate {index + 1}: timed without a cutting plan ({note.TrimEnd('.')}), "
                        + "so leads are missing and the time is low.");
            }

            PlateTimeBreakdown time = null;
            try
            {
                time = PlateTimeBreakdown.From((options.Simulate ?? CutSimulation.Build)(timed, parameters), timed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add($"Plate {index + 1} could not be timed: {ex.Message}");
            }

            var material = PlateMaterialShare.From(timed);
            var sheet = SheetCostFor(nest, original, shopRates, options.Machine, options.Materials);
            if (sheet.Amount == null)
                unpriced.Add(index + 1);
            var chargeFullSheet = ChargesFullSheet(nest, original, options.Machine);
            var remnant = rates.SalvageRate > 0 && !chargeFullSheet
                ? PlateRemnant.Expected(timed, RemnantMinimum(shopRates, nest))?.Box.Area() ?? 0
                : 0;
            var estimate = new PlateEstimate(index, timed.Quantity, plan, verified, note, time, material)
            {
                Cost = PlateCostBreakdown.From(material, time, sheet, rates, chargeFullSheet, remnant,
                    setupWeight > 0 ? System.Math.Clamp(SetupWeight(original) / setupWeight, 0, 1) : 0,
                    part => UnloadOf(part.BaseDrawing).Handling, part => UnloadOf(part.BaseDrawing).Pounds),
            };
            plates.Add(estimate);
        }

        var table = options.Machine?.TableType ?? MachineTableType.TwoPallet;
        plates = WithIdle(plates, table, rates, warnings);

        if (unpriced.Count > 0)
            warnings.Add($"{(unpriced.Count == 1 ? "Plate" : "Plates")} {string.Join(", ", unpriced)} "
                + $"{(unpriced.Count == 1 ? "has" : "have")} no sheet cost (no plate cost, nest default sheet cost, or price "
                + $"per {WeightUnitHelper.GetLongString(rates.WeightUnit)} with a density for {MaterialName(nest)}), so material cost was not estimated.");

        if (rates.PackingPerPound > 0 && plates.Any(p => p.Cost is { PackingCost: null }))
            warnings.Add($"Some parts' weight is unknown (no density for {MaterialName(nest)} or no thickness), "
                + "so packing, and with it handling, was not estimated.");
        if (rates.LaborRate == null && plates.Any(p => p.Cost is { LoadCost: null } or { UnloadCost: null }))
            warnings.Add("The shop rates have no usable labor rate, so handling (sheet loading and part unloading) was not estimated.");
        else if (rates.LaborRate == 0 && plates.Any(p => p.Cost is { } cost && cost.LoadMinutes + cost.UnloadMinutes > 0))
            warnings.Add("Labor rate is 0: loading and unloading are not charged separately.");

        var drawings = Drawings(nest, plates, drawingOf, warnings, UnloadOf);
        if (limits.TwoPeoplePounds > 0 || limits.CranePounds > 0)
        {
            foreach (var drawing in drawings)
            {
                if (drawing.NestedQuantity > 0 && drawing.Unload is { Overridden: false, Pounds: null })
                    warnings.Add($"{drawing.Drawing.Name}: its weight is unknown (no density for {MaterialName(nest)} "
                        + "or no thickness), so the weight limits could not judge how it is unloaded.");
            }
        }
        return new NestEstimate(parameters, process, plates, drawings, warnings, rates, limits, table);
    }

    /// <summary>
    /// The shop rates as the desktop reads them: the nest server's in Database mode (the last
    /// copy read while it cannot be reached), else this PC's file; read only, never creating a
    /// file. A missing or unreadable document gives no rates. Each call reads storage.json and, in
    /// Database mode, the server afresh (refreshing this PC's cached copy of its shared settings),
    /// so a front end that estimates repeatedly keeps one <see cref="MachineSettingsSource"/> and
    /// passes its rates in <see cref="NestEstimateOptions.ShopRates"/> instead.
    /// </summary>
    public static ShopRates LoadShopRates(out ShopRatesStatus status)
    {
        using var shared = SharedSettingsSource.FromStorageFile();
        return new MachineSettingsSource(shared, new MachineUserSettingsFile(UserSettingsFile.DefaultPath))
            .LoadShopRates(out status);
    }

    /// <summary>
    /// The plain rates for <paramref name="nest"/>: the hourly rate of its machine
    /// (<paramref name="machine"/>'s name, else the nest's saved machine name; no hourly rate when
    /// the shop rates have none above zero), the markup, setup minutes, when the remnant credit
    /// is enabled its salvage rate, and the labor rate with the handling minutes it pays for. A labor
    /// rate of zero (which is also how <see cref="ShopRates"/> reads one not set) charges no separate
    /// labor, so handling money is zero; there is none (handling money unknown) only when the rate
    /// is negative or not a number. The machine's packing rate, when above zero, charges every part
    /// by its weight. Setup minutes are the machine's own when it sets them (zero included), else the
    /// shop-wide value. A machine's stored efficiency is never applied
    /// (<see cref="EfficiencyWarning"/>).
    /// </summary>
    public static CostRates RatesFor(ShopRates shopRates, Nest nest, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(shopRates);
        ArgumentNullException.ThrowIfNull(nest);
        var rate = shopRates.FindMachine(MachineName(nest, machine));
        return new CostRates
        {
            HourlyRate = rate is { HourlyRate: > 0 } ? rate.HourlyRate : null,
            MaterialMarkup = double.IsFinite(shopRates.MaterialMarkup) && shopRates.MaterialMarkup > 0 ? shopRates.MaterialMarkup : 1,
            SetupMinutes = rate?.SetupMinutes is { } machineSetup && double.IsFinite(machineSetup) && machineSetup >= 0
                ? machineSetup
                : double.IsFinite(shopRates.SetupMinutes) && shopRates.SetupMinutes > 0 ? shopRates.SetupMinutes : 0,
            SalvageRate = shopRates.RemnantCredit is { Enabled: true } credit && double.IsFinite(credit.SalvageRate)
                ? System.Math.Clamp(credit.SalvageRate, 0, 1)
                : 0,
            LaborRate = double.IsFinite(shopRates.LaborRate) && shopRates.LaborRate >= 0 ? shopRates.LaborRate : null,
            LoadMinutes = Positive(shopRates.Handling?.LoadMinutesPerSheet),
            OnePersonUnloadMinutes = Positive(shopRates.Handling?.OnePersonMinutes),
            TwoPeopleUnloadMinutes = Positive(shopRates.Handling?.TwoPeopleMinutes),
            CraneUnloadMinutes = Positive(shopRates.Handling?.CraneMinutes),
            PackingPerPound = Positive(rate?.PackingPerPound),
            WeightUnit = shopRates.WeightUnit,
        };
    }

    /// <summary>
    /// A notice when the shop rates for <paramref name="nest"/>'s machine (<paramref name="machine"/>'s
    /// name, else the nest's saved machine name) still hold an older version's efficiency other
    /// than 1 (<see cref="MachineRate.StoredEfficiency"/>), which estimates no longer apply; null
    /// otherwise. It is informational: it does not change <see cref="NestEstimate.IsComplete"/>.
    /// </summary>
    public static string EfficiencyWarning(ShopRates shopRates, Nest nest, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var name = MachineName(nest, machine);
        return shopRates?.FindMachine(name) is { } rate ? ShopRatesEdit.EfficiencyNotice(name, rate) : null;
    }

    /// <summary>The shop rates' limits that pick a part's unload class (each zero when off).</summary>
    public static UnloadLimits UnloadLimitsFor(ShopRates shopRates)
    {
        ArgumentNullException.ThrowIfNull(shopRates);
        var handling = shopRates.Handling;
        return new UnloadLimits
        {
            TwoPeoplePounds = Positive(handling?.TwoPeoplePounds),
            CranePounds = Positive(handling?.CranePounds),
            FlimsyRatio = Positive(handling?.FlimsyRatio),
        };
    }

    /// <summary>
    /// How <paramref name="drawing"/>'s parts are unloaded in <paramref name="nest"/>: its
    /// <see cref="Drawing.UnloadOverride"/> when set, else by <paramref name="limits"/> from the part's
    /// weight (<see cref="Drawing.Area"/> × nest thickness × the density a sheet is weighed with,
    /// see <see cref="SheetCostFor"/>) and its long side (the bounding box of its material, marks
    /// left out, as drawn) over the nest thickness.
    /// </summary>
    public static PartUnload UnloadFor(Nest nest, Drawing drawing, UnloadLimits limits, MachineConfig machine,
        IEnumerable<MaterialConfig> materials = null)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(limits);
        var pounds = SheetCost.SheetPounds(drawing.Area, nest.Thickness, nest.Units, DensityOf(nest, machine, materials));
        // Marks are not material: an etched label drawn apart from the part does not lengthen it.
        var material = drawing.Program == null
            ? new List<Geometry.Entity>()
            : Converters.ConvertProgram.ToGeometry(drawing.Program).Where(e => SpecialLayers.IsMaterial(e.Layer)).ToList();
        var box = material.Count == 0 ? null : Geometry.BoundingBox.GetBoundingBox(material);
        var longSide = box == null ? 0 : System.Math.Max(box.Width, box.Length);
        return PartUnload.Classify(pounds, longSide, nest.Thickness, limits, drawing.UnloadOverride);
    }

    // A shop-rate minute count or limit: zero unless finite and above zero.
    private static double Positive(double? value) => value is { } v && double.IsFinite(v) && v > 0 ? v : 0;

    // The density a sheet of the nest is weighed with: the nest material's, else the catalogs'.
    private static double DensityOf(Nest nest, MachineConfig machine, IEnumerable<MaterialConfig> materials)
    {
        var material = nest.Material;
        return material?.Density is > 0 and var own && double.IsFinite(own)
            ? own
            : MaterialDensityLookup.Resolve(material?.Name, material?.Grade, machine, materials);
    }

    /// <summary>
    /// What one sheet of <paramref name="plate"/> costs, in order: its own <see cref="Plate.Cost"/>;
    /// the nest's default sheet cost when the plate is the default size (either way round); its
    /// weight (sheet area × nest thickness × density, as the nest report weighs sheets: the nest
    /// material's density, else the catalogs' for its name and grade) times the shop's price per
    /// pound for the nest's material and grade; else <see cref="SheetCost.None"/>.
    /// </summary>
    public static SheetCost SheetCostFor(Nest nest, Plate plate, ShopRates shopRates, MachineConfig machine,
        IEnumerable<MaterialConfig> materials = null)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(plate);
        var material = nest.Material;
        var nestDefault = nest.PlateDefaults.Cost is { } cost && SameSize(plate.Size, nest.PlateDefaults.Size, nest.Units)
            ? cost
            : (double?)null;
        var pounds = SheetCost.SheetPounds(plate.Area(), nest.Thickness, nest.Units, DensityOf(nest, machine, materials));
        var price = shopRates?.FindMaterialPrice(material?.Name, material?.Grade)?.PricePerPound;
        return SheetCost.Resolve(plate.Cost, nestDefault, pounds, price);
    }

    /// <summary>
    /// Whether <paramref name="plate"/>'s whole sheet goes to its parts with no remnant credit:
    /// its own <see cref="Plate.ChargeFullSheet"/>, else true when it is not a stocked sheet
    /// (<see cref="IsStockedSheet"/> is false), else false.
    /// </summary>
    public static bool ChargesFullSheet(Nest nest, Plate plate, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(plate);
        return plate.ChargeFullSheet ?? IsStockedSheet(nest, plate, machine) == false;
    }

    /// <summary>
    /// Whether <paramref name="plate"/> is a sheet the shop stocks, judged from the Plate Sizes the
    /// machine lists for the nest's material and thickness: null (unknown) when there is no
    /// machine or it lists sizes for no grade of that material in that thickness. A graded nest's
    /// sheet is stocked when its size, either way round, is one of that grade's sizes (so false
    /// when only other grades list sizes: a grade the shop does not stock). An ungraded nest's
    /// sheet is stocked when any grade lists its size.
    /// </summary>
    public static bool? IsStockedSheet(Nest nest, Plate plate, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(plate);
        var name = nest.Material?.Name;
        if (machine == null || string.IsNullOrWhiteSpace(name))
            return null;
        var gradeSizes = machine.GetGrades(name)
            .Select(grade => MachineCuttingDefaults.PlateOptionsFor(machine, grade.Name, grade.Grade, nest.Thickness, nest.Units))
            .Where(sizes => sizes.Count > 0)
            .ToList();
        if (gradeSizes.Count == 0)
            return null;
        // Without a grade, any grade's sizes count; never only the first grade's.
        var sizes = string.IsNullOrWhiteSpace(nest.Material.Grade)
            ? gradeSizes.SelectMany(options => options)
            : MachineCuttingDefaults.PlateOptionsFor(machine, nest);
        return sizes.Any(option => SameSize(plate.Size, new Geometry.Size(option.Width, option.Length), nest.Units));
    }

    // Either way round, within a hundredth of an inch.
    private static bool SameSize(Geometry.Size a, Geometry.Size b, Units units)
    {
        var tolerance = units == Units.Millimeters ? 0.254 : 0.01;
        bool Near(double x, double y) => System.Math.Abs(x - y) <= tolerance;
        return Near(a.Width, b.Width) && Near(a.Length, b.Length) || Near(a.Width, b.Length) && Near(a.Length, b.Width);
    }

    // The shop's minimum remnant side (inches) in the nest's units.
    private static double RemnantMinimum(ShopRates shopRates, Nest nest) =>
        (shopRates.RemnantCredit?.MinimumDimension ?? 0) * (nest.Units == Units.Millimeters ? 25.4 : 1);

    private static string MachineName(Nest nest, MachineConfig machine) =>
        !string.IsNullOrWhiteSpace(machine?.Name) ? machine.Name
        : !string.IsNullOrWhiteSpace(nest.Machine?.Name) ? nest.Machine.Name
        : null;

    private static string MaterialName(Nest nest)
    {
        var material = nest.Material;
        var text = $"{material?.Name} {material?.Grade}".Trim();
        return text.Length == 0 ? "the nest's material (none is set)" : text;
    }

    /// <summary>
    /// The parameters an estimate times <paramref name="nest"/> with: <paramref name="baseParameters"/>
    /// (or <see cref="CutParameters.Default"/>'s values in the nest's units) with
    /// <paramref name="machine"/>'s acceleration, rapid speed, head raise time and process rates for the nest's
    /// thickness, and etch timed (<see cref="CutParameters.SkipScribe"/> false). Without a machine every other value is
    /// the base's.
    /// </summary>
    /// <exception cref="ArgumentException">The base parameters are not in the nest's units.</exception>
    public static CutParameters CutParametersFor(Nest nest, CutParameters baseParameters, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(nest);
        if (baseParameters != null && baseParameters.Units != nest.Units)
            throw new ArgumentException(
                $"The cut parameters are in {baseParameters.Units}, the nest in {nest.Units}.", nameof(baseParameters));
        var source = baseParameters ?? CutParameters.Default;
        var parameters = new CutParameters
        {
            Feedrate = source.Feedrate,
            HoleFeedrate = source.HoleFeedrate,
            EtchFeedrate = source.EtchFeedrate,
            RapidTravelRate = CutTimeEntry.Rapid(machine, nest.Units) ?? source.RapidTravelRate,
            PierceTime = source.PierceTime,
            LeadInLength = source.LeadInLength,
            PostProcessor = source.PostProcessor,
            Units = nest.Units,
            Motion = machine == null ? source.Motion : machine.GetMotionOrPlaceholder().ToProfile(machine.Units, nest.Units),
            HeadRaiseTime = CutTimeEntry.HeadRaise(machine) ?? source.HeadRaiseTime,
            SkipScribe = false,
        };
        return CutTimeProcess.For(machine, nest) is { } process ? process.Apply(parameters) : parameters;
    }

    private static IReadOnlyList<int> PlateIndices(Nest nest, IReadOnlyList<int> requested)
    {
        if (requested == null)
            return Enumerable.Range(0, nest.Plates.Count).Where(i => nest.Plates[i].Parts.Count > 0).ToList();
        foreach (var index in requested)
        {
            if (index < 0 || index >= nest.Plates.Count)
                throw new ArgumentOutOfRangeException(nameof(requested), index, $"The nest has no plate {index}.");
        }
        return requested.Distinct().Order().ToList();
    }

    private static bool NeedsPlan(Plate plate) =>
        plate.Parts.Count > 0 && !IsSequenced(plate)
        && PlatePlanStatus.Of(plate).State is PlatePlanState.NotPlanned or PlatePlanState.OutOfDate;

    // No plan stamp, but parts already carry lead-ins (imported, older or hand-sequenced): timed as
    // it would be posted. A stamped plate whose lead-ins were all cleared, or that is out of date,
    // is planned instead.
    private static bool IsSequenced(Plate plate) => plate.CuttingPlan == null && LeadIns(plate).WithLeadIns > 0;

    // Lead-ins over the parts PlatePlanStatus counts: every part but the cut-offs.
    private static (int WithLeadIns, int Count) LeadIns(Plate plate)
    {
        var parts = Uncut(plate);
        return (parts.Count(part => part.HasManualLeadIns), parts.Count);
    }

    private static string UnplannedReason(PlatePlanStatus status, string why) =>
        status.State == PlatePlanState.OutOfDate ? $"its plan is out of date and {why}" : $"it has no plan and {why}";

    // A detached copy read back from the nest's own archive, with every plate kept so indexes match.
    // Each copied drawing maps back to the original by name (a nest's drawing names are distinct),
    // not by part position: cut-offs are regenerated on read and may move. A plate whose drawings
    // do not all match one original each, or whose part count differs, goes in unmatched and is
    // not planned.
    private static Nest CopyOf(Nest nest, Dictionary<Drawing, Drawing> drawingOf, HashSet<int> unmatched)
    {
        var copy = NestSnapshot.Capture(nest).Restore();
        if (copy.Plates.Count != nest.Plates.Count)
            throw new InvalidOperationException("The copy has a different number of plates.");

        var byName = new Dictionary<string, Drawing>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        void Add(Drawing drawing)
        {
            if (drawing == null || drawing.IsCutOff)
                return;
            var name = drawing.Name ?? "";
            if (!byName.TryAdd(name, drawing) && !ReferenceEquals(byName[name], drawing))
                ambiguous.Add(name);
        }
        foreach (var drawing in nest.Drawings)
            Add(drawing);
        foreach (var part in nest.Plates.SelectMany(plate => plate.Parts))
            Add(part?.BaseDrawing);

        for (var i = 0; i < nest.Plates.Count; i++)
        {
            var parts = Uncut(nest.Plates[i]);
            var copied = Uncut(copy.Plates[i]);
            if (parts.Count != copied.Count)
            {
                unmatched.Add(i);
                continue;
            }
            foreach (var part in copied)
            {
                var name = part.BaseDrawing.Name ?? "";
                if (ambiguous.Contains(name) || !byName.TryGetValue(name, out var original))
                {
                    unmatched.Add(i);
                    break;
                }
                drawingOf.TryAdd(part.BaseDrawing, original);
            }
        }
        return copy;
    }

    private static List<Part> Uncut(Plate plate) =>
        plate.Parts.Where(part => part?.BaseDrawing is { IsCutOff: false }).ToList();

    private static double SetupWeight(Plate plate)
    {
        if (!plate.Parts.Any(part => part.BaseDrawing is { IsCutOff: false }))
            return 0;
        var weight = plate.Area() * plate.Quantity;
        return double.IsFinite(weight) && weight > 0 ? weight : 0;
    }

    private sealed record PlanOutcome(bool Installed, bool Verified, string Note);

    // Plans one plate of the copy and installs the plan there, accepting its warnings: the copy is
    // only timed, never posted.
    private static PlanOutcome PlanCopy(Nest copy, Plate plate, int index, NestEstimateOptions options,
        CutParameters cutTimes, CancellationToken token)
    {
        var settings = options.CuttingParameters ?? plate.CuttingParameters ?? MachineSettings(options.Machine, copy);
        if (settings == null)
            return new(false, false,
                "no cutting settings: the plate has none saved and the nest's machine has no leads for its thickness");
        try
        {
            var batch = CuttingPlanBatch.Capture([plate], settings, preservePartOrder: false, [index + 1], token,
                units: copy.Units, cutTimes: cutTimes);
            var proposal = batch.Plan(token: token);
            token.ThrowIfCancellationRequested();
            if (!proposal.CanApplyWithWarnings)
                return new(false, false, "Plan Cutting found no usable plan: "
                    + (proposal.DiagnosticRows().FirstOrDefault()?.Message ?? "no reason given"));
            var commit = proposal.Apply(acceptWarnings: true, token);
            if (commit.Status == CuttingCommitStatus.Canceled)
                throw new OperationCanceledException(token);
            if (commit.Status != CuttingCommitStatus.Applied)
                return new(false, false, $"the plan could not be installed ({commit.Status}): {commit.Message}");
            return proposal.CanApply
                ? new(true, true, null)
                : new(true, false, "Planned for the estimate with warnings: the plan is unverified.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(false, false, $"Plan Cutting failed: {ex.Message}");
        }
    }

    private static CuttingParameters MachineSettings(MachineConfig machine, Nest nest)
    {
        var parameters = new CuttingParameters();
        return MachineCuttingDefaults.ApplyTo(parameters, machine, nest) ? parameters : null;
    }

    // The estimated plates' sheets in cut order (plate order, each plate's copies together): each
    // plate's cost gains the machine idle its loading and unloading causes on the machine's table
    // (MachineIdle). On two pallets an untimed plate's cut counts as zero (PalletIdle), so the idle
    // beside it is an upper bound and a warning names the plates it touches, rather than leaving
    // their costs unknown; on a single table the idle is the handling itself, whatever the cut.
    private static List<PlateEstimate> WithIdle(List<PlateEstimate> plates, MachineTableType table, CostRates rates,
        List<string> warnings)
    {
        var sheets = new List<PalletSheet>();
        foreach (var plate in plates)
        {
            var quantity = plate.Cost?.Quantity ?? 0;
            for (var copy = 0; copy < quantity; copy++)
                sheets.Add(new PalletSheet(plate.Time?.Total, rates.LoadMinutes, plate.Cost.UnloadMinutes / quantity));
        }
        var idle = MachineIdle.For(table, sheets);

        var result = new List<PlateEstimate>(plates.Count);
        var approximate = new List<int>();
        var next = 0;
        foreach (var plate in plates)
        {
            if (plate.Cost == null)
            {
                result.Add(plate);
                continue;
            }
            var load = 0.0;
            var unload = 0.0;
            var isApproximate = false;
            for (var copy = 0; copy < plate.Cost.Quantity; copy++, next++)
            {
                load += idle[next].Load;
                unload += idle[next].Unload;
                isApproximate |= idle[next].Approximate;
            }
            if (isApproximate)
                approximate.Add(plate.PlateIndex + 1);
            result.Add(plate with { Cost = plate.Cost.WithIdle(load, unload, rates) });
        }

        if (approximate.Count > 0)
        {
            // Only untimed plates with handling beside them in the chain (as PalletIdle counts it).
            var untimed = new List<int>();
            var sheet = 0;
            foreach (var plate in plates)
            {
                var causes = false;
                for (var copy = 0; copy < (plate.Cost?.Quantity ?? 0); copy++, sheet++)
                {
                    causes |= sheets[sheet].Cut == null && sheet + 1 < sheets.Count
                        && ((sheet > 0 && sheets[sheet - 1].UnloadMinutes > 0) || sheets[sheet + 1].LoadMinutes > 0);
                }
                if (causes)
                    untimed.Add(plate.PlateIndex + 1);
            }
            warnings.Add($"The machine idle of {(approximate.Count == 1 ? "plate" : "plates")} {string.Join(", ", approximate)} "
                + $"is approximate: {(untimed.Count == 1 ? "plate" : "plates")} {string.Join(", ", untimed)} could not be timed, "
                + $"so the handling beside {(untimed.Count == 1 ? "it" : "them")} was counted as all wait and the idle may be high.");
        }
        return result;
    }

    private static List<DrawingEstimate> Drawings(Nest nest, List<PlateEstimate> plates,
        Dictionary<Drawing, Drawing> drawingOf, List<string> warnings, Func<Drawing, PartUnload> unloadOf)
    {
        Drawing Original(Drawing drawing) => drawingOf.TryGetValue(drawing, out var original) ? original : drawing;

        // Placed copies over the whole nest, not only the estimated plates, decide what is unplaced.
        var placed = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
        foreach (var plate in nest.Plates)
        {
            foreach (var part in plate.Parts)
            {
                if (part.BaseDrawing is { IsCutOff: false } drawing)
                    placed[drawing] = placed.GetValueOrDefault(drawing) + plate.Quantity;
            }
        }

        var totals = new Dictionary<Drawing, Totals>(ReferenceEqualityComparer.Instance);
        var order = new List<Drawing>();
        Totals For(Drawing drawing)
        {
            if (!totals.TryGetValue(drawing, out var total))
            {
                total = new Totals();
                totals.Add(drawing, total);
                order.Add(drawing);
            }
            return total;
        }

        foreach (var estimate in plates)
        {
            var quantity = estimate.Quantity;
            foreach (var share in estimate.Material.Parts)
            {
                var total = For(Original(share.Part.BaseDrawing));
                total.Nested += quantity;
                total.Sheets += share.Share * quantity;
            }
            foreach (var part in estimate.Cost?.Parts ?? [])
            {
                var total = For(Original(part.Part.BaseDrawing));
                total.Material += part.Material;
                total.Machine += part.Machine;
                total.Setup += part.Setup;
                total.Load += part.Load;
                total.Unload += part.Unload;
                total.Packing += part.Packing;
                total.Idle += part.Idle;
            }
            if (estimate.Time == null)
                continue;
            foreach (var part in estimate.Time.Parts)
            {
                var total = For(Original(part.Part.BaseDrawing));
                total.Time = total.Time.Plus(part.Own, quantity);
                total.CutOffs += part.CutOffShare * quantity;
                total.Clamps += part.ClampShare * quantity;
            }
        }

        foreach (var drawing in nest.Drawings)
        {
            if (!drawing.IsCutOff && drawing.Quantity.Required > placed.GetValueOrDefault(drawing))
                For(drawing);
        }

        var position = nest.Drawings.Select((drawing, i) => (drawing, i))
            .ToDictionary(x => x.drawing, x => x.i, ReferenceEqualityComparer.Instance);
        var result = new List<DrawingEstimate>(order.Count);
        foreach (var drawing in order.OrderBy(d => position.TryGetValue(d, out var i) ? i : int.MaxValue))
        {
            var total = totals[drawing];
            var required = drawing.Quantity.Required;
            var unplaced = System.Math.Max(0, required - placed.GetValueOrDefault(drawing));
            if (unplaced > 0)
                warnings.Add($"{drawing.Name}: {unplaced} of {required} required not placed.");
            if (!(drawing.Area > 0) || !double.IsFinite(drawing.Area))
                warnings.Add($"{drawing.Name} has no area, so it takes no share of the sheet, cut-offs or clamps.");
            var priced = total.Nested > 0;
            result.Add(new DrawingEstimate(drawing, required, total.Nested, unplaced, total.Time, total.CutOffs,
                total.Clamps, total.Sheets)
            {
                MaterialCost = priced ? total.Material : null,
                MachineCost = priced ? total.Machine : null,
                SetupCost = priced ? total.Setup : null,
                LoadCost = priced ? total.Load : null,
                UnloadCost = priced ? total.Unload : null,
                PackingCost = priced ? total.Packing : null,
                IdleCost = priced ? total.Idle : null,
                Unload = unloadOf(drawing),
            });
        }
        return result;
    }

    private sealed class Totals
    {
        public int Nested;
        public double Sheets;
        public CutTimeTotals Time = new();
        public TimeSpan CutOffs;
        public TimeSpan Clamps;

        // Null once any instance's value is unknown.
        public double? Material = 0;
        public double? Machine = 0;
        public double? Setup = 0;
        public double? Load = 0;
        public double? Unload = 0;
        public double? Packing = 0;
        public double? Idle = 0;
    }
}
