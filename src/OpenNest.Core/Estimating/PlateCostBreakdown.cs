using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Estimating;

/// <summary>Where a sheet's cost came from, in the order it is looked for.</summary>
public enum SheetCostBasis
{
    /// <summary>No cost: the estimate reports only each part's share of the sheet, with no money.</summary>
    None,

    /// <summary>The plate's own <see cref="Plate.Cost"/>.</summary>
    PlateCost,

    /// <summary>The nest's default sheet cost (<see cref="Nest.PlateSettings.Cost"/>).</summary>
    NestDefault,

    /// <summary>The sheet's weight times the material's price per pound.</summary>
    Weight,
}

/// <summary>
/// What one sheet costs (money) and where that came from; <see cref="Amount"/> is null when the
/// <see cref="Basis"/> is <see cref="SheetCostBasis.None"/>.
/// </summary>
public sealed record SheetCost(double? Amount, SheetCostBasis Basis)
{
    private const double CubicInchesPerCubicMillimeter = 1 / 16387.064;

    public static SheetCost None { get; } = new(null, SheetCostBasis.None);

    /// <summary>
    /// The first usable cost, in order: <paramref name="plateCost"/>, <paramref name="nestDefault"/>
    /// (each a finite amount of zero or more), then <paramref name="sheetPounds"/> times
    /// <paramref name="pricePerPound"/> (both positive and finite); otherwise <see cref="None"/>.
    /// </summary>
    public static SheetCost Resolve(double? plateCost, double? nestDefault, double? sheetPounds, double? pricePerPound)
    {
        if (plateCost is { } plate && IsAmount(plate))
            return new SheetCost(plate, SheetCostBasis.PlateCost);
        if (nestDefault is { } nest && IsAmount(nest))
            return new SheetCost(nest, SheetCostBasis.NestDefault);
        if (sheetPounds is { } pounds && IsPositive(pounds) && pricePerPound is { } price && IsPositive(price)
            && pounds * price is var weight && double.IsFinite(weight))
            return new SheetCost(weight, SheetCostBasis.Weight);
        return None;
    }

    /// <summary>
    /// A sheet's weight in pounds: <paramref name="area"/> times <paramref name="thickness"/> (both in
    /// <paramref name="units"/>) times <paramref name="poundsPerCubicInch"/>, the density unit of the
    /// machine material catalog; a millimeter volume is converted to cubic inches first. Null when
    /// any input is not positive and finite.
    /// </summary>
    public static double? SheetPounds(double area, double thickness, Units units, double poundsPerCubicInch)
    {
        if (!IsPositive(area) || !IsPositive(thickness) || !IsPositive(poundsPerCubicInch))
            return null;
        var volume = area * thickness;
        if (units == Units.Millimeters)
            volume *= CubicInchesPerCubicMillimeter;
        var pounds = volume * poundsPerCubicInch;
        return double.IsFinite(pounds) ? pounds : null;
    }

    private static bool IsAmount(double value) => double.IsFinite(value) && value >= 0;

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;
}

/// <summary>
/// The plain rates a <see cref="PlateCostBreakdown"/> multiplies by. Money has no currency here:
/// the caller's rates decide it.
/// </summary>
public sealed record CostRates
{
    /// <summary>Money per machine hour, also charged for setup; null when there is none, so machine and setup money are unknown.</summary>
    public double? HourlyRate { get; init; }

    /// <summary>What material money is multiplied by, above zero.</summary>
    public double MaterialMarkup { get; init; } = 1;

    /// <summary>
    /// Setup minutes per nest. The machine is set up once however many sheets or programs follow, so
    /// the estimator charges it once per nest and spreads it over the plates by sheet area.
    /// </summary>
    public double SetupMinutes { get; init; }

    /// <summary>
    /// The fraction of a remnant's share of the sheet cost credited back, 0 to 1; 0 (the default)
    /// gives no remnant credit.
    /// </summary>
    public double SalvageRate { get; init; }

    /// <summary>
    /// Money per labor hour, charged for sheet loading and part unloading (the operator handles
    /// sheets while the other pallet cuts, so it is not machine time). Zero charges no separate
    /// labor (handling money is zero); null when there is none, so handling money is unknown
    /// whenever there are handling minutes to charge.
    /// </summary>
    public double? LaborRate { get; init; }

    /// <summary>Minutes to load one sheet, charged for every sheet cut (each copy of a plate).</summary>
    public double LoadMinutes { get; init; }

    /// <summary>Minutes to unload one part that one person lifts off.</summary>
    public double OnePersonUnloadMinutes { get; init; }

    /// <summary>Minutes to unload one part that takes two people.</summary>
    public double TwoPeopleUnloadMinutes { get; init; }

    /// <summary>Minutes to unload one part with a crane.</summary>
    public double CraneUnloadMinutes { get; init; }

    /// <summary>
    /// Money per pound of finished parts for packing them to ship (skidding and wrapping); 0 (the
    /// default) charges nothing.
    /// </summary>
    public double PackingPerPound { get; init; }

    /// <summary>The unit the shop reads weights in, for display only; every amount here is per pound.</summary>
    public WeightUnit WeightUnit { get; init; }

    /// <summary>
    /// Packing <paramref name="pieces"/> parts of <paramref name="pounds"/> each: zero without a
    /// packing rate, null when there is one and the weight is unknown.
    /// </summary>
    public double? PackingMoney(double? pounds, int pieces) =>
        PackingPerPound > 0
            ? pounds is { } weight && double.IsFinite(weight) && weight >= 0 ? PackingPerPound * weight * pieces : null
            : 0;

    /// <summary>The minutes to unload one part of class <paramref name="handling"/>.</summary>
    public double UnloadMinutesFor(UnloadHandling handling) => handling switch
    {
        UnloadHandling.TwoPeople => TwoPeopleUnloadMinutes,
        UnloadHandling.Crane => CraneUnloadMinutes,
        _ => OnePersonUnloadMinutes,
    };

    /// <summary>
    /// <paramref name="minutes"/> at the labor rate: zero for no minutes, null for minutes without
    /// a labor rate.
    /// </summary>
    public double? LaborMoney(double minutes) => minutes > 0 ? LaborRate * minutes / 60 : 0;
}

/// <summary>
/// One part's money on a plate, over every copy of the plate (<see cref="PlateCostBreakdown.Quantity"/>)
/// except <see cref="Setup"/>, which is paid once for the program. A value is null when its rate or input is
/// missing; <see cref="Total"/> is then null too.
/// </summary>
public sealed record PartCost(int PartIndex, Part Part, double Share, double? Material, double? Machine, double? Setup)
{
    /// <summary>The part's area share of loading the plate's sheets, at the labor rate.</summary>
    public double? Load { get; init; } = 0;

    /// <summary>Unloading this part from every copy, at the labor rate.</summary>
    public double? Unload { get; init; } = 0;

    /// <summary>How the part is unloaded.</summary>
    public UnloadHandling UnloadHandling { get; init; }

    /// <summary>Packing this part from every copy to ship, by its weight at <see cref="CostRates.PackingPerPound"/>.</summary>
    public double? Packing { get; init; } = 0;

    /// <summary>Sheet loading, part unloading and packing: <see cref="Load"/>, <see cref="Unload"/> and <see cref="Packing"/>.</summary>
    public double? Handling => Load + Unload + Packing;

    /// <summary>
    /// Its share of the machine's wait while its plate's sheets load (by area) and while it is
    /// unloaded (by its unload minutes), at the hourly rate. See <see cref="PalletIdle"/>.
    /// </summary>
    public double? Idle { get; init; } = 0;

    public double? Total => Material + Machine + Setup + Handling + Idle;
}

/// <summary>
/// A plate's money split over its non-cut-off parts: material is the part's
/// <see cref="PlateMaterialShare"/> of the net sheet cost (the sheet less any remnant credit) times
/// the markup; machine is the part's <see cref="PlateTimeBreakdown"/> time at the hourly
/// rate; setup is the plate's share of <see cref="CostRates.SetupMinutes"/> at the hourly rate
/// (the program is set up once, however many copies or plates it cuts), spread by the same area
/// shares; handling is loading every sheet (spread by the same shares) and unloading every part,
/// each at the labor rate, plus packing every part by its weight at the packing rate. Missing inputs give
/// null money, never zero. See docs/nest-estimates.md.
/// </summary>
public sealed class PlateCostBreakdown
{
    private PlateCostBreakdown() { }

    /// <summary>What one sheet costs before any credit, and where that came from.</summary>
    public SheetCost Sheet { get; private init; }

    /// <summary>Whether the sheet is charged in full, with no remnant credit.</summary>
    public bool ChargeFullSheet { get; private init; }

    /// <summary>The remnant area the credit was figured on (zero when no credit applies).</summary>
    public double RemnantArea { get; private init; }

    /// <summary>The credit per sheet: zero when none applies, null without a sheet cost.</summary>
    public double? RemnantCredit { get; private init; }

    /// <summary>One sheet's cost less <see cref="RemnantCredit"/>, before the markup; null without a sheet cost.</summary>
    public double? NetSheetCost { get; private init; }

    /// <summary>The plate's <see cref="Plate.Quantity"/>.</summary>
    public int Quantity { get; private init; }

    /// <summary>Material money over every copy: net sheet cost × markup × quantity.</summary>
    public double? MaterialCost { get; private init; }

    /// <summary>
    /// Machine money over every copy: the plate's whole time (cut-offs and clamps included) ×
    /// quantity at the hourly rate; null without a rate or a time.
    /// </summary>
    public double? MachineCost { get; private init; }

    /// <summary>The plate's share of the program's setup money (paid once); null without an hourly rate.</summary>
    public double? SetupCost { get; private init; }

    /// <summary>Minutes loading every copy's sheet: <see cref="CostRates.LoadMinutes"/> × quantity.</summary>
    public double LoadMinutes { get; private init; }

    /// <summary>Minutes unloading every part from every copy, by each part's class.</summary>
    public double UnloadMinutes { get; private init; }

    /// <summary>Loading every copy's sheet at the labor rate; null without a labor rate when there are load minutes.</summary>
    public double? LoadCost { get; private init; }

    /// <summary>Unloading every part at the labor rate; null without a labor rate when there are unload minutes.</summary>
    public double? UnloadCost { get; private init; }

    /// <summary>Packing every part from every copy at the packing rate; null with a rate and a part of unknown weight.</summary>
    public double? PackingCost { get; private init; } = 0;

    /// <summary>Sheet loading, part unloading and packing money.</summary>
    public double? HandlingCost => LoadCost + UnloadCost + PackingCost;

    /// <summary>
    /// Minutes over every copy the machine waits for this plate's sheets to be loaded and its parts
    /// unloaded (<see cref="PalletIdle"/>); zero until <see cref="WithIdle"/>, null when it was
    /// given as unknown.
    /// </summary>
    public double? IdleMinutes { get; private init; } = 0;

    /// <summary>
    /// <see cref="IdleMinutes"/> at the hourly rate: zero without idle, null when the idle is unknown
    /// or there is idle and no hourly rate.
    /// </summary>
    public double? IdleCost { get; private init; } = 0;

    public double? TotalCost => MaterialCost + MachineCost + SetupCost + HandlingCost + IdleCost;

    /// <summary>The plate's non-cut-off parts in plate order; their values sum to the plate's when it has any.</summary>
    public IReadOnlyList<PartCost> Parts { get; private init; }

    /// <param name="material">The plate's area shares.</param>
    /// <param name="time">The plate's time split, or null when it could not be timed.</param>
    /// <param name="sheet">What one sheet costs.</param>
    /// <param name="rates">The rates.</param>
    /// <param name="chargeFullSheet">True charges the whole sheet: no remnant credit.</param>
    /// <param name="remnantArea">
    /// The area of the drop the plate leaves (<see cref="PlateRemnant.Expected"/>), in the plate's
    /// units squared; it earns <see cref="CostRates.SalvageRate"/> of its share of the sheet cost.
    /// </param>
    /// <param name="setupShare">
    /// The fraction (0 to 1) of the program's setup this plate carries: 1 when the plate is the whole
    /// program.
    /// </param>
    /// <param name="unloadOf">How each part is unloaded; null unloads every part by one person.</param>
    /// <param name="poundsOf">Each part's weight in pounds, null when unknown; needed only with a packing rate.</param>
    /// <exception cref="ArgumentOutOfRangeException">A rate, the remnant area or the setup share is out of range.</exception>
    public static PlateCostBreakdown From(PlateMaterialShare material, PlateTimeBreakdown time, SheetCost sheet,
        CostRates rates, bool chargeFullSheet, double remnantArea, double setupShare = 1,
        Func<Part, UnloadHandling> unloadOf = null, Func<Part, double?> poundsOf = null)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(rates);
        Validate(rates);
        if (!double.IsFinite(remnantArea) || remnantArea < 0)
            throw new ArgumentOutOfRangeException(nameof(remnantArea), remnantArea, "The remnant area must be zero or more.");
        if (!(double.IsFinite(setupShare) && setupShare is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(setupShare), setupShare, "The setup share must be from 0 to 1.");

        var quantity = material.Quantity;
        var credits = !chargeFullSheet && rates.SalvageRate > 0 && material.PlateArea > 0 && remnantArea > 0;
        var creditedArea = credits ? System.Math.Min(remnantArea, material.PlateArea) : 0;
        double? credit = sheet.Amount is { } amount ? amount * rates.SalvageRate * creditedArea / material.PlateArea : null;
        if (!credits && sheet.Amount != null)
            credit = 0;
        var net = sheet.Amount - credit;
        var perHour = rates.HourlyRate;
        double? Machine(TimeSpan perCopy) => perHour * perCopy.TotalHours * quantity;
        var setup = perHour * rates.SetupMinutes / 60 * setupShare;

        var loadMinutes = rates.LoadMinutes * quantity;
        var load = rates.LaborMoney(loadMinutes);

        var times = time?.Parts.ToDictionary(part => part.PartIndex);
        var parts = material.Parts.Select(share =>
            {
                var handling = unloadOf?.Invoke(share.Part) ?? UnloadHandling.OnePerson;
                return new PartCost(share.PartIndex, share.Part, share.Share,
                    net * rates.MaterialMarkup * share.Share * quantity,
                    times != null && times.TryGetValue(share.PartIndex, out var partTime) ? Machine(partTime.Total) : null,
                    setup * share.Share)
                {
                    Load = load * share.Share,
                    Unload = rates.LaborMoney(rates.UnloadMinutesFor(handling) * quantity),
                    UnloadHandling = handling,
                    Packing = rates.PackingMoney(poundsOf?.Invoke(share.Part), quantity),
                };
            })
            .ToList();

        return new PlateCostBreakdown
        {
            Sheet = sheet,
            ChargeFullSheet = chargeFullSheet,
            RemnantArea = creditedArea,
            RemnantCredit = credit,
            NetSheetCost = net,
            Quantity = quantity,
            MaterialCost = net * rates.MaterialMarkup * quantity,
            MachineCost = time == null ? null : Machine(time.Total),
            SetupCost = setup,
            LoadMinutes = loadMinutes,
            UnloadMinutes = parts.Sum(part => rates.UnloadMinutesFor(part.UnloadHandling) * quantity),
            LoadCost = load,
            UnloadCost = parts.Aggregate((double?)0, (total, part) => total + part.Unload),
            PackingCost = parts.Aggregate((double?)0, (total, part) => total + part.Packing),
            Parts = parts,
        };
    }

    /// <summary>
    /// This breakdown with the machine idle its handling causes over every copy:
    /// <paramref name="loadIdleMinutes"/> waiting for its sheets to be loaded, spread over the parts
    /// by area as loading is, and <paramref name="unloadIdleMinutes"/> waiting for its parts to be
    /// unloaded, spread by each part's unload minutes; both at <paramref name="rates"/>' hourly rate.
    /// A null minute count is unknown idle, so the idle money and the totals are null.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A minute count is negative or not finite.</exception>
    public PlateCostBreakdown WithIdle(double? loadIdleMinutes, double? unloadIdleMinutes, CostRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        if (loadIdleMinutes is { } loadValue && !(double.IsFinite(loadValue) && loadValue >= 0))
            throw new ArgumentOutOfRangeException(nameof(loadIdleMinutes), loadValue, "Idle minutes must be zero or more.");
        if (unloadIdleMinutes is { } unloadValue && !(double.IsFinite(unloadValue) && unloadValue >= 0))
            throw new ArgumentOutOfRangeException(nameof(unloadIdleMinutes), unloadValue, "Idle minutes must be zero or more.");

        double? Money(double? minutes) => minutes is { } value
            ? value > 0 ? rates.HourlyRate * value / 60 : 0
            : null;
        var loadIdle = Money(loadIdleMinutes);
        var unloadIdle = Money(unloadIdleMinutes);
        var unloadPerCopy = Parts.Sum(part => rates.UnloadMinutesFor(part.UnloadHandling));
        var parts = Parts.Select(part => part with
        {
            Idle = loadIdle * part.Share
                    + (unloadPerCopy > 0
                        ? unloadIdle * rates.UnloadMinutesFor(part.UnloadHandling) / unloadPerCopy
                        : unloadIdle * part.Share),
        })
            .ToList();

        return new PlateCostBreakdown
        {
            Sheet = Sheet,
            ChargeFullSheet = ChargeFullSheet,
            RemnantArea = RemnantArea,
            RemnantCredit = RemnantCredit,
            NetSheetCost = NetSheetCost,
            Quantity = Quantity,
            MaterialCost = MaterialCost,
            MachineCost = MachineCost,
            SetupCost = SetupCost,
            LoadMinutes = LoadMinutes,
            UnloadMinutes = UnloadMinutes,
            LoadCost = LoadCost,
            UnloadCost = UnloadCost,
            PackingCost = PackingCost,
            IdleMinutes = loadIdleMinutes + unloadIdleMinutes,
            IdleCost = loadIdle + unloadIdle,
            Parts = parts,
        };
    }

    private static void Validate(CostRates rates)
    {
        if (rates.HourlyRate is { } rate && !(double.IsFinite(rate) && rate >= 0))
            throw new ArgumentOutOfRangeException(nameof(rates), rate, "The hourly rate must be zero or more.");
        if (!(double.IsFinite(rates.MaterialMarkup) && rates.MaterialMarkup > 0))
            throw new ArgumentOutOfRangeException(nameof(rates), rates.MaterialMarkup, "The material markup must be above zero.");
        if (!(double.IsFinite(rates.SetupMinutes) && rates.SetupMinutes >= 0))
            throw new ArgumentOutOfRangeException(nameof(rates), rates.SetupMinutes, "The setup minutes must be zero or more.");
        if (!(double.IsFinite(rates.SalvageRate) && rates.SalvageRate is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(rates), rates.SalvageRate, "The salvage rate must be from 0 to 1.");
        if (rates.LaborRate is { } labor && !(double.IsFinite(labor) && labor >= 0))
            throw new ArgumentOutOfRangeException(nameof(rates), labor, "The labor rate must be zero or more.");
        if (!(double.IsFinite(rates.PackingPerPound) && rates.PackingPerPound >= 0))
            throw new ArgumentOutOfRangeException(nameof(rates), rates.PackingPerPound, "The packing rate must be zero or more.");
        foreach (var minutes in new[] { rates.LoadMinutes, rates.OnePersonUnloadMinutes, rates.TwoPeopleUnloadMinutes, rates.CraneUnloadMinutes })
        {
            if (!(double.IsFinite(minutes) && minutes >= 0))
                throw new ArgumentOutOfRangeException(nameof(rates), minutes, "Handling minutes must be zero or more.");
        }
    }
}
