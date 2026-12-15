using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Estimating;

namespace OpenNest.Desktop.Estimating;

/// <summary>How a plate's time was found.</summary>
public enum PlateEstimatePlan
{
    /// <summary>The plate's own current cutting plan (ready or unverified) was timed.</summary>
    Planned,

    /// <summary>The plate had no current plan, so a copy was planned for the estimate and timed.</summary>
    PlannedForEstimate,

    /// <summary>Timed as it is, without a current plan: leads and the real cut order are missing.</summary>
    Unplanned,

    /// <summary>
    /// The plate has no plan stamp, but every part already carries lead-ins (imported, older or
    /// hand-sequenced), so it was timed as sequenced, as it would be posted, and not re-planned.
    /// </summary>
    AsSequenced,
}

/// <summary>
/// One plate of an estimate. <see cref="Time"/> is null when the plate could not be timed;
/// <see cref="PlanNote"/> says why a plate is <see cref="PlateEstimatePlan.Unplanned"/>, that its
/// plan is unverified, or that it was timed as sequenced.
/// </summary>
public sealed record PlateEstimate(
    int PlateIndex,
    int Quantity,
    PlateEstimatePlan Plan,
    bool PlanVerified,
    string PlanNote,
    PlateTimeBreakdown Time,
    PlateMaterialShare Material)
{
    /// <summary>Whether the plate was timed.</summary>
    public bool IsTimed => Time != null;

    /// <summary>Whether the time includes leads: every plan but <see cref="PlateEstimatePlan.Unplanned"/>.</summary>
    public bool IsPlanned => Plan != PlateEstimatePlan.Unplanned;

    /// <summary>Part area over sheet area (<see cref="Plate.Utilization"/>).</summary>
    public double Utilization => Material.Utilization;

    /// <summary>
    /// The plate's money: sheet cost and its basis, remnant credit, and material, machine and setup
    /// money split over its parts. Values are null where a rate or cost is missing.
    /// </summary>
    public PlateCostBreakdown Cost { get; init; }
}

/// <summary>
/// One drawing's share of an estimate, summed over every instance on the estimated plates and
/// every copy of each plate. <see cref="Time"/> is its parts' own time by kind of motion (common
/// lines split with the partner); the cut-off and clamp shares come on top. Per-piece values
/// divide by <see cref="NestedQuantity"/>.
/// </summary>
public sealed record DrawingEstimate(
    Drawing Drawing,
    int RequiredQuantity,
    int NestedQuantity,
    int UnplacedQuantity,
    CutTimeTotals Time,
    TimeSpan CutOffShare,
    TimeSpan ClampShare,
    double SheetEquivalents)
{
    /// <summary>Cutting through material: outside, holes and leads.</summary>
    public TimeSpan Cut => Time.Cut;

    public TimeSpan Pierce => Time.Pierce;

    public int PierceCount => Time.PierceCount;

    public TimeSpan Etch => Time.Etch;

    /// <summary>All travel, head raised or not.</summary>
    public TimeSpan Travel => Time.AllTravel;

    /// <summary>Every instance's time.</summary>
    public TimeSpan Total => Time.Total + CutOffShare + ClampShare;

    public TimeSpan TotalPerPiece => PerPiece(Total);
    public TimeSpan CutPerPiece => PerPiece(Cut);
    public TimeSpan PiercePerPiece => PerPiece(Pierce);
    public TimeSpan EtchPerPiece => PerPiece(Etch);
    public TimeSpan TravelPerPiece => PerPiece(Travel);
    public TimeSpan CutOffSharePerPiece => PerPiece(CutOffShare);
    public TimeSpan ClampSharePerPiece => PerPiece(ClampShare);

    /// <summary>Pierces per piece.</summary>
    public double PiercesPerPiece => NestedQuantity > 0 ? (double)PierceCount / NestedQuantity : 0;

    /// <summary>The share of a sheet one piece takes.</summary>
    public double SheetEquivalentsPerPiece => NestedQuantity > 0 ? SheetEquivalents / NestedQuantity : 0;

    private TimeSpan PerPiece(TimeSpan time) =>
        NestedQuantity > 0 ? TimeSpan.FromTicks(time.Ticks / NestedQuantity) : TimeSpan.Zero;

    /// <summary>
    /// Every instance's share of its sheets' net cost times the markup; null when a plate holding it
    /// has no sheet cost, or when no plate holds it.
    /// </summary>
    public double? MaterialCost { get; init; }

    /// <summary>Every instance's machine time at the hourly rate; null without a rate or a time.</summary>
    public double? MachineCost { get; init; }

    /// <summary>Its share of each holding plate's setup (by area); null without an hourly rate.</summary>
    public double? SetupCost { get; init; }

    /// <summary>
    /// Its share of loading each holding plate's sheets (by area) at the labor rate; null without a
    /// labor rate when there are load minutes.
    /// </summary>
    public double? LoadCost { get; init; }

    /// <summary>
    /// Unloading every instance at the labor rate, by <see cref="Unload"/>'s class; null without a
    /// labor rate when there are unload minutes.
    /// </summary>
    public double? UnloadCost { get; init; }

    /// <summary>How its parts are unloaded and why; null only for an estimate built without one.</summary>
    public PartUnload Unload { get; init; }

    /// <summary>
    /// Packing every instance to ship by its weight at the packing rate; null with a packing rate
    /// when its weight is unknown.
    /// </summary>
    public double? PackingCost { get; init; } = 0;

    /// <summary>Sheet loading, part unloading and packing money.</summary>
    public double? HandlingCost => LoadCost + UnloadCost + PackingCost;

    /// <summary>
    /// Its share of the machine's wait for sheets to be loaded and parts unloaded (see
    /// <see cref="MachineIdle"/>) at the hourly rate; null when that wait or the rate is unknown.
    /// </summary>
    public double? IdleCost { get; init; }

    public double? TotalCost => MaterialCost + MachineCost + SetupCost + HandlingCost + IdleCost;

    public double? IdleCostPerPiece => PerPiece(IdleCost);
    public double? MaterialCostPerPiece => PerPiece(MaterialCost);
    public double? MachineCostPerPiece => PerPiece(MachineCost);
    public double? SetupCostPerPiece => PerPiece(SetupCost);
    public double? HandlingCostPerPiece => PerPiece(HandlingCost);
    public double? PackingCostPerPiece => PerPiece(PackingCost);
    public double? TotalCostPerPiece => PerPiece(TotalCost);

    private double? PerPiece(double? money) => NestedQuantity > 0 ? money / NestedQuantity : null;
}

/// <summary>
/// A nest's machine time, sheet use and money per plate and per drawing. See
/// docs/nest-estimates.md.
/// </summary>
public sealed class NestEstimate
{
    internal NestEstimate(CutParameters cutParameters, CutTimeProcess process, IReadOnlyList<PlateEstimate> plates,
        IReadOnlyList<DrawingEstimate> drawings, IReadOnlyList<string> warnings, CostRates rates,
        UnloadLimits unloadLimits = null, MachineTableType tableType = MachineTableType.TwoPallet)
    {
        CutParameters = cutParameters;
        Process = process;
        Plates = plates;
        Drawings = drawings;
        Warnings = warnings;
        Rates = rates;
        UnloadLimits = unloadLimits ?? new UnloadLimits();
        TableType = tableType;
    }

    /// <summary>
    /// The machine's table the idle was figured for (<see cref="MachineIdle"/>): the nest's machine's
    /// own, two-pallet when it has none or there is no machine.
    /// </summary>
    public MachineTableType TableType { get; }

    /// <summary>
    /// The rates the money was figured with, resolved from the shop rates for the nest's machine;
    /// <see cref="CostRates.HourlyRate"/> is null when the shop rates have none for it.
    /// </summary>
    public CostRates Rates { get; }

    /// <summary>The shop rates' limits that picked each drawing's unload class.</summary>
    public UnloadLimits UnloadLimits { get; }

    /// <summary>The parameters every plate was timed with.</summary>
    public CutParameters CutParameters { get; }

    /// <summary>The machine's process rates in those parameters, or null when it sets none.</summary>
    public CutTimeProcess Process { get; }

    public IReadOnlyList<PlateEstimate> Plates { get; }

    /// <summary>
    /// The drawings on the estimated plates and the nest's drawings with unplaced copies, in the
    /// nest's drawing order; cut-offs are left out.
    /// </summary>
    public IReadOnlyList<DrawingEstimate> Drawings { get; }

    /// <summary>Unplanned plates, unplaced parts, plates that could not be timed and drawings with no area.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>
    /// True when no plate was timed <see cref="PlateEstimatePlan.Unplanned"/> (without leads, so
    /// its time is low).
    /// </summary>
    public bool IsPlanned => Plates.All(p => p.IsPlanned);

    /// <summary>True when every part is placed and every plate was timed with a plan (<see cref="IsPlanned"/>).</summary>
    public bool IsComplete => UnplacedQuantity == 0 && IsPlanned && Plates.All(p => p.IsTimed);

    /// <summary>Every timed plate's time over its quantity.</summary>
    public TimeSpan Total => Sum(p => p.Time.TotalForQuantity);

    /// <summary>
    /// Every timed plate's time by kind of motion over its quantity, as Calculate Cut Time shows it
    /// (cut-offs in their own motions, clamp removal on its own line); its total is <see cref="Total"/>.
    /// </summary>
    public CutTimeTotals Breakdown => Plates.Where(p => p.IsTimed)
        .Aggregate(new CutTimeTotals(), (total, plate) => total.Plus(plate.Time.Analysis.Total));

    public TimeSpan Cut => SumParts(t => t.Cut);
    public TimeSpan Pierce => SumParts(t => t.Pierce);
    public TimeSpan Etch => SumParts(t => t.Etch);
    public TimeSpan Travel => SumParts(t => t.Travel);

    /// <summary>The cut-offs' time over every copy, before it is spread over the parts.</summary>
    public TimeSpan CutOffs => Sum(p => p.Time.CutOffs * p.Quantity);

    /// <summary>Clamp removal over every copy, before it is spread over the parts.</summary>
    public TimeSpan Clamps => Sum(p => p.Time.Clamps * p.Quantity);

    /// <summary>The parts' pierces on every copy; the cut-offs' are timed in <see cref="CutOffs"/>.</summary>
    public int PierceCount => Drawings.Sum(d => d.PierceCount);

    /// <summary>Physical sheets: the estimated plates' quantities.</summary>
    public int Sheets => Plates.Sum(p => p.Quantity);

    /// <summary>Copies the nest's drawings require that no plate holds.</summary>
    public int UnplacedQuantity => Drawings.Sum(d => d.UnplacedQuantity);

    /// <summary>Every sheet's cost before credit (per-sheet cost × quantity); null when a plate has none.</summary>
    public double? SheetsCost => SumMoney(p => p.Cost?.Sheet.Amount * p.Quantity);

    /// <summary>Every sheet's remnant credit; null when a plate has no sheet cost.</summary>
    public double? RemnantCredit => SumMoney(p => p.Cost?.RemnantCredit * p.Quantity);

    /// <summary>Material money over every sheet; null when a plate has no sheet cost.</summary>
    public double? MaterialCost => SumMoney(p => p.Cost?.MaterialCost);

    /// <summary>
    /// What the material markup adds to the net sheets cost (<see cref="SheetsCost"/> less
    /// <see cref="RemnantCredit"/>) to make <see cref="MaterialCost"/>; negative for a markup
    /// under 1, null when a plate has no sheet cost.
    /// </summary>
    public double? MaterialMarkupCost => SumMoney(p => p.Cost?.MaterialCost - p.Cost?.NetSheetCost * p.Cost?.Quantity);

    /// <summary>Machine money over every sheet; null without an hourly rate or when a plate was not timed.</summary>
    public double? MachineCost => SumMoney(p => p.Cost?.MachineCost);

    /// <summary>Setup money, once for the nest's program; null without an hourly rate.</summary>
    public double? SetupCost => SumMoney(p => p.Cost?.SetupCost);

    /// <summary>Minutes loading every sheet.</summary>
    public double LoadMinutes => Plates.Sum(p => p.Cost?.LoadMinutes ?? 0);

    /// <summary>Minutes unloading every part from every sheet.</summary>
    public double UnloadMinutes => Plates.Sum(p => p.Cost?.UnloadMinutes ?? 0);

    /// <summary>Operator handling time: loading every sheet and unloading every part.</summary>
    public TimeSpan HandlingTime => TimeSpan.FromMinutes(LoadMinutes + UnloadMinutes);

    /// <summary>Loading every sheet at the labor rate; null without a labor rate when there are load minutes.</summary>
    public double? LoadCost => SumMoney(p => p.Cost?.LoadCost);

    /// <summary>Unloading every part at the labor rate; null without a labor rate when there are unload minutes.</summary>
    public double? UnloadCost => SumMoney(p => p.Cost?.UnloadCost);

    /// <summary>Packing every part to ship at the packing rate; null with a rate when a part's weight is unknown.</summary>
    public double? PackingCost => SumMoney(p => p.Cost?.PackingCost);

    /// <summary>Sheet loading, part unloading and packing money.</summary>
    public double? HandlingCost => LoadCost + UnloadCost + PackingCost;

    /// <summary>
    /// Minutes the machine waits for sheets to be loaded and parts unloaded on its table
    /// (<see cref="MachineIdle"/>, <see cref="TableType"/>). On two pallets, beside a plate that
    /// could not be timed the wait is an upper bound, and <see cref="Warnings"/> names the plates
    /// whose idle is approximate; on a single table it is every handling minute.
    /// </summary>
    public double? IdleMinutes => Plates.Aggregate((double?)0, (total, plate) => total + (plate.Cost?.IdleMinutes ?? 0));

    /// <summary><see cref="IdleMinutes"/> as a time.</summary>
    public TimeSpan? IdleTime => IdleMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null;

    /// <summary>The machine's wait at the hourly rate; null when the wait is unknown or there is a wait and no rate.</summary>
    public double? IdleCost => SumMoney(p => p.Cost?.IdleCost);

    /// <summary>Material, machine, setup, handling and idle money; null when any of them is.</summary>
    public double? TotalCost => MaterialCost + MachineCost + SetupCost + HandlingCost + IdleCost;

    // Null when any plate's value is: a partial sum would read as a complete price.
    private double? SumMoney(Func<PlateEstimate, double?> money) =>
        Plates.Aggregate((double?)0, (total, plate) => total + money(plate));

    private TimeSpan Sum(Func<PlateEstimate, TimeSpan> time) =>
        Plates.Where(p => p.IsTimed).Aggregate(TimeSpan.Zero, (total, plate) => total + time(plate));

    private TimeSpan SumParts(Func<PartTime, TimeSpan> time) =>
        Sum(p => p.Time.Parts.Aggregate(TimeSpan.Zero, (total, part) => total + time(part)) * p.Quantity);
}
