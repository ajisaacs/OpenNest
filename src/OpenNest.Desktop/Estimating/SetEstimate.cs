using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Desktop.Estimating;

/// <summary>
/// One input line of a set estimate: what was asked for, what the group's nest placed, and its
/// time, money and sheet share per piece from the group's <see cref="NestEstimate"/>.
/// </summary>
public sealed class SetEstimateDrawing
{
    internal SetEstimateDrawing(SetEstimateItem item, string groupKey, DrawingEstimate estimate)
    {
        Item = item;
        GroupKey = groupKey;
        Estimate = estimate;
    }

    /// <summary>The line as given.</summary>
    public SetEstimateItem Item { get; }

    /// <summary>The input drawing (never changed; its copy is in the group's nest).</summary>
    public Drawing Drawing => Item.Drawing;

    /// <summary>The Make Nests group it nests in (<see cref="Data.SetReleasePlan.GroupKey"/>, or <see cref="Data.SetReleasePlan.UnassignedKey"/>).</summary>
    public string GroupKey { get; }

    /// <summary>
    /// The drawing's share of its group's estimate (its copy's <see cref="DrawingEstimate"/>);
    /// null when the group was refused, so nothing was nested.
    /// </summary>
    public DrawingEstimate Estimate { get; }

    public int RequestedQuantity => Item.Quantity;

    public int PlacedQuantity => Estimate?.NestedQuantity ?? 0;

    public int UnplacedQuantity => Estimate?.UnplacedQuantity ?? Item.Quantity;

    /// <summary>Machine time per placed piece, its share of cut-offs and clamps included.</summary>
    public TimeSpan TimePerPiece => Estimate?.TotalPerPiece ?? TimeSpan.Zero;

    /// <summary>Material, machine and setup money per placed piece; null where a rate or sheet cost is missing, or nothing was placed.</summary>
    public double? CostPerPiece => Estimate?.TotalCostPerPiece;

    /// <summary>The share of a sheet each placed piece takes.</summary>
    public double SheetEquivalentsPerPiece => Estimate?.SheetEquivalentsPerPiece ?? 0;

    /// <summary>Every placed piece's share of its sheets.</summary>
    public double SheetEquivalents => Estimate?.SheetEquivalents ?? 0;
}

/// <summary>
/// One Make Nests group of a set estimate: its key, the throwaway nest it was nested on (never
/// saved; a caller may save it), the nest's estimate and what it left unplaced.
/// </summary>
public sealed class SetEstimateGroup
{
    internal SetEstimateGroup(Data.SetReleaseGroup group, IReadOnlyList<SetEstimateDrawing> drawings, Nest nest,
        NestEstimate estimate, string engineName, string note, string error)
    {
        Key = group.Key;
        IsUnassigned = group.IsUnassigned;
        MaterialName = group.MaterialName;
        MaterialGrade = group.MaterialGrade;
        Thickness = group.Thickness;
        Units = group.Units;
        CutType = group.CutType;
        Refusal = group.Refusal;
        Drawings = drawings;
        Nest = nest;
        Estimate = estimate;
        EngineName = engineName;
        Note = note ?? "";
        Error = error ?? "";
    }

    /// <summary>The group's key, as <see cref="Data.SetReleasePlan.GroupKey"/> spells it.</summary>
    public string Key { get; }

    /// <summary>The lines with no material or thickness, which Make Nests refuses.</summary>
    public bool IsUnassigned { get; }

    public string MaterialName { get; }

    public string MaterialGrade { get; }

    /// <summary>Thickness in <see cref="Units"/>, rounded to four decimals.</summary>
    public double Thickness { get; }

    public Units Units { get; }

    public CutType CutType { get; }

    /// <summary>Why Make Nests would refuse the group (no material or thickness, two drawings with one name); empty when it was nested.</summary>
    public string Refusal { get; }

    /// <summary>Why Auto Nest failed on the group (its nest then has no plates); empty otherwise.</summary>
    public string Error { get; }

    /// <summary>Auto Nest's note: sheets and utilization, copies it could not place, or why no layout was kept.</summary>
    public string Note { get; }

    /// <summary>The engine the group was nested with; null when it was refused.</summary>
    public string EngineName { get; }

    /// <summary>The group's lines, in input order.</summary>
    public IReadOnlyList<SetEstimateDrawing> Drawings { get; }

    /// <summary>
    /// The throwaway nest Auto Nest filled (copies of the input drawings), not planned or saved:
    /// the estimate planned a copy of it. Null when the group was refused.
    /// </summary>
    public Nest Nest { get; }

    /// <summary>The nest's estimate (<see cref="NestEstimator.Estimate"/>); null when the group was refused.</summary>
    public NestEstimate Estimate { get; }

    /// <summary>Physical sheets.</summary>
    public int Sheets => Estimate?.Sheets ?? 0;

    /// <summary>Copies requested that no sheet holds.</summary>
    public int UnplacedQuantity => Drawings.Sum(d => d.UnplacedQuantity);

    /// <summary>Nested without error, every copy placed and every plate planned and timed.</summary>
    public bool IsComplete => Refusal.Length == 0 && Error.Length == 0 && Estimate is { IsComplete: true } && UnplacedQuantity == 0;
}

/// <summary>
/// A dry run of Make Nests over a set of drawings and quantities, timed and priced per group
/// and per line; nothing is saved. See docs/nest-estimates.md.
/// </summary>
public sealed class SetEstimate
{
    internal SetEstimate(IReadOnlyList<SetEstimateGroup> groups, IReadOnlyList<SetEstimateDrawing> drawings,
        IReadOnlyList<string> warnings)
    {
        Groups = groups;
        Drawings = drawings;
        Warnings = warnings;
    }

    /// <summary>The groups in Make Nests' order (material, grade, thickness, units, cut type; unassigned last).</summary>
    public IReadOnlyList<SetEstimateGroup> Groups { get; }

    /// <summary>Every input line, in input order.</summary>
    public IReadOnlyList<SetEstimateDrawing> Drawings { get; }

    /// <summary>Refused and failed groups, unread settings, and each group's estimate warnings, named by group.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>False when any copy is unplaced, any group was refused or failed, or any plate was not planned and timed.</summary>
    public bool IsComplete => Groups.All(g => g.IsComplete);

    public int Sheets => Groups.Sum(g => g.Sheets);

    public int UnplacedQuantity => Drawings.Sum(d => d.UnplacedQuantity);

    /// <summary>Every group's machine time over every sheet.</summary>
    public TimeSpan Total => Groups.Aggregate(TimeSpan.Zero, (total, g) => total + (g.Estimate?.Total ?? TimeSpan.Zero));

    public double? SheetsCost => SumMoney(e => e.SheetsCost);

    public double? RemnantCredit => SumMoney(e => e.RemnantCredit);

    public double? MaterialCost => SumMoney(e => e.MaterialCost);

    public double? MachineCost => SumMoney(e => e.MachineCost);

    public double? SetupCost => SumMoney(e => e.SetupCost);

    /// <summary>Material, machine and setup money; null when any group's is unknown or a group was refused.</summary>
    public double? TotalCost => SumMoney(e => e.TotalCost);

    // Null when any group's value is, or a group has no estimate: a partial sum would read as a complete price.
    private double? SumMoney(Func<NestEstimate, double?> money) =>
        Groups.Aggregate((double?)0, (total, group) => group.Estimate == null ? null : total + money(group.Estimate));
}
