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
}

/// <summary>
/// One drawing's share of an estimate, summed over every instance on the estimated plates and
/// every copy of each plate. Per-piece values divide by <see cref="NestedQuantity"/>.
/// </summary>
public sealed record DrawingEstimate(
    Drawing Drawing,
    int RequiredQuantity,
    int NestedQuantity,
    int UnplacedQuantity,
    TimeSpan Cut,
    TimeSpan Pierce,
    int PierceCount,
    TimeSpan Etch,
    TimeSpan Travel,
    TimeSpan CutOffShare,
    TimeSpan ClampShare,
    double SheetEquivalents)
{
    /// <summary>Every instance's time.</summary>
    public TimeSpan Total => Cut + Pierce + Etch + Travel + CutOffShare + ClampShare;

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
}

/// <summary>
/// A nest's machine time and sheet use per plate and per drawing, with no money. See
/// docs/nest-estimates.md.
/// </summary>
public sealed class NestEstimate
{
    internal NestEstimate(CutParameters cutParameters, CutTimeProcess process, IReadOnlyList<PlateEstimate> plates,
        IReadOnlyList<DrawingEstimate> drawings, IReadOnlyList<string> warnings)
    {
        CutParameters = cutParameters;
        Process = process;
        Plates = plates;
        Drawings = drawings;
        Warnings = warnings;
    }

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

    private TimeSpan Sum(Func<PlateEstimate, TimeSpan> time) =>
        Plates.Where(p => p.IsTimed).Aggregate(TimeSpan.Zero, (total, plate) => total + time(plate));

    private TimeSpan SumParts(Func<PartTime, TimeSpan> time) =>
        Sum(p => p.Time.Parts.Aggregate(TimeSpan.Zero, (total, part) => total + time(part)) * p.Quantity);
}
