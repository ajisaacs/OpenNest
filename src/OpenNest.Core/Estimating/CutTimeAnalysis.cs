using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;

namespace OpenNest.Estimating;

/// <summary>
/// Where machine time goes, by kind of motion: the <see cref="CutSimulation"/> steps summed by
/// what they do, with their distances and counts. <see cref="Total"/> adds every kind but
/// <see cref="AccelerationLoss"/>, which is already inside the motion times. See
/// docs/cut-time-estimates.md#time-breakdown.
/// </summary>
public sealed class CutTimeTotals
{
    /// <summary>Cutting each part's perimeter and the cut-offs at the outside feed, leads excluded.</summary>
    public TimeSpan OutsideCut { get; private set; }

    public double OutsideCutLength { get; private set; }

    /// <summary>Cutting interior contours (holes, open pieces) at the hole feed, leads excluded.</summary>
    public TimeSpan HoleCut { get; private set; }

    public double HoleCutLength { get; private set; }

    /// <summary>Lead-in and lead-out moves, at their contour's feed.</summary>
    public TimeSpan Leads { get; private set; }

    public double LeadLength { get; private set; }

    /// <summary>Pierce dwells.</summary>
    public TimeSpan Pierce { get; private set; }

    public int PierceCount { get; private set; }

    /// <summary>Scribe and etch moves at the etch feed.</summary>
    public TimeSpan Etch { get; private set; }

    public double EtchLength { get; private set; }

    /// <summary>Head-up travel with the head at its usual height: rapids, gaps and uncut tab spans.</summary>
    public TimeSpan Travel { get; private set; }

    public double TravelLength { get; private set; }

    /// <summary>Travel with the head raised over parts already cut (<see cref="CutSimulationStep.HeadRaised"/>).</summary>
    public TimeSpan HeadRaisedTravel { get; private set; }

    public double HeadRaisedTravelLength { get; private set; }

    /// <summary>The head-raised rapids.</summary>
    public int HeadRaiseCount { get; private set; }

    /// <summary>Clamp removal (<see cref="Plate.ClampRemovalMinutes"/>); zero for a part.</summary>
    public TimeSpan Clamps { get; private set; }

    /// <summary>
    /// The time acceleration and corner slowdowns add over moving every distance at its feed. It is
    /// part of the cut, lead, etch and travel times above, so <see cref="Total"/> leaves it out.
    /// </summary>
    public TimeSpan AccelerationLoss { get; private set; }

    /// <summary>Cutting through material: outside, holes and leads.</summary>
    public TimeSpan Cut => OutsideCut + HoleCut + Leads;

    public double CutLength => OutsideCutLength + HoleCutLength + LeadLength;

    /// <summary>All travel, raised or not.</summary>
    public TimeSpan AllTravel => Travel + HeadRaisedTravel;

    public TimeSpan Total => Cut + Pierce + Etch + AllTravel + Clamps;

    internal void Add(CutSimulationStep step)
    {
        switch (step.Kind)
        {
            case CutSimulationStepKind.Pierce:
                Pierce += step.Duration;
                PierceCount++;
                return;
            case CutSimulationStepKind.Rapid when step.HeadRaised:
                HeadRaisedTravel += step.Duration;
                HeadRaisedTravelLength += step.Length;
                HeadRaiseCount++;
                break;
            case CutSimulationStepKind.Rapid:
                Travel += step.Duration;
                TravelLength += step.Length;
                break;
            case CutSimulationStepKind.Scribe:
                Etch += step.Duration;
                EtchLength += step.Length;
                break;
            case CutSimulationStepKind.Cut when step.Layer is LayerType.Leadin or LayerType.Leadout:
                Leads += step.Duration;
                LeadLength += step.Length;
                break;
            case CutSimulationStepKind.Cut when step.IsHole:
                HoleCut += step.Duration;
                HoleCutLength += step.Length;
                break;
            case CutSimulationStepKind.Cut:
                OutsideCut += step.Duration;
                OutsideCutLength += step.Length;
                break;
        }

        if (step.NominalSpeed > 0 && step.Length > 0)
        {
            var loss = step.Duration - step.RaiseTime - TimeSpan.FromSeconds(step.Length / step.NominalSpeed);
            if (loss > TimeSpan.Zero)
                AccelerationLoss += loss;
        }
    }

    internal void AddClamps(TimeSpan clamps) => Clamps += clamps;

    /// <summary>A new total: these times plus <paramref name="other"/> <paramref name="times"/> times over.</summary>
    public CutTimeTotals Plus(CutTimeTotals other, int times = 1)
    {
        ArgumentNullException.ThrowIfNull(other);
        var sum = new CutTimeTotals();
        sum.Add(this);
        sum.Add(other, times);
        return sum;
    }

    /// <summary>
    /// Moves cutting time and length, outside or <paramref name="hole"/>, to <paramref name="to"/>:
    /// the partner's half of a shared common-line span.
    /// </summary>
    internal void MoveCut(CutTimeTotals to, bool hole, TimeSpan time, double length)
    {
        if (hole)
        {
            HoleCut -= time;
            HoleCutLength -= length;
            to.HoleCut += time;
            to.HoleCutLength += length;
            return;
        }
        OutsideCut -= time;
        OutsideCutLength -= length;
        to.OutsideCut += time;
        to.OutsideCutLength += length;
    }

    /// <summary>Adds <paramref name="other"/> <paramref name="times"/> times over.</summary>
    internal void Add(CutTimeTotals other, int times = 1)
    {
        OutsideCut += other.OutsideCut * times;
        OutsideCutLength += other.OutsideCutLength * times;
        HoleCut += other.HoleCut * times;
        HoleCutLength += other.HoleCutLength * times;
        Leads += other.Leads * times;
        LeadLength += other.LeadLength * times;
        Pierce += other.Pierce * times;
        PierceCount += other.PierceCount * times;
        Etch += other.Etch * times;
        EtchLength += other.EtchLength * times;
        Travel += other.Travel * times;
        TravelLength += other.TravelLength * times;
        HeadRaisedTravel += other.HeadRaisedTravel * times;
        HeadRaisedTravelLength += other.HeadRaisedTravelLength * times;
        HeadRaiseCount += other.HeadRaiseCount * times;
        Clamps += other.Clamps * times;
        AccelerationLoss += other.AccelerationLoss * times;
    }
}

/// <summary>
/// One part's time on one sheet: the steps of its own program, travel into it included. Common-line
/// spans stay with the part whose program cuts them, and cut-offs are listed as they are, not
/// spread over the parts (as <see cref="PlateTimeBreakdown"/> does for costing).
/// </summary>
public sealed record PartCutTime(int PartIndex, Part Part, CutTimeTotals Time)
{
    public bool IsCutOff => Part.BaseDrawing?.IsCutOff == true;

    public string Name => Part.BaseDrawing?.Name ?? string.Empty;
}

/// <summary>
/// One plate's time: its parts on one sheet, <see cref="PerSheet"/> with clamp removal, and
/// <see cref="Total"/> over its <see cref="Quantity"/>.
/// </summary>
public sealed class PlateCutTime
{
    internal PlateCutTime(int plateNumber, Plate plate, IReadOnlyList<PartCutTime> parts, CutTimeTotals perSheet)
    {
        PlateNumber = plateNumber;
        Plate = plate;
        Parts = parts;
        PerSheet = perSheet;
        Total = new CutTimeTotals();
        Total.Add(perSheet, plate.Quantity);
    }

    /// <summary>The plate's number in its nest, from 1.</summary>
    public int PlateNumber { get; }

    public Plate Plate { get; }

    public int Quantity => Plate.Quantity;

    /// <summary>Every part with a program, in plate order, cut-offs included.</summary>
    public IReadOnlyList<PartCutTime> Parts { get; }

    /// <summary>One sheet: the parts' times plus clamp removal.</summary>
    public CutTimeTotals PerSheet { get; }

    /// <summary>Every sheet: <see cref="PerSheet"/> times <see cref="Quantity"/>.</summary>
    public CutTimeTotals Total { get; }
}

/// <summary>
/// Calculate Cut Time's breakdown of a plate or a nest by kind of motion, per plate and per part.
/// <see cref="Total"/>.<see cref="CutTimeTotals.Total"/> equals
/// <see cref="Timing.CalculateTime(Plate, CutParameters)"/> (or the nest overload) for the same
/// parameters. See docs/cut-time-estimates.md#time-breakdown.
/// </summary>
public sealed class CutTimeAnalysis
{
    private CutTimeAnalysis(IReadOnlyList<PlateCutTime> plates)
    {
        Plates = plates;
        Total = new CutTimeTotals();
        foreach (var plate in plates)
            Total.Add(plate.Total);
    }

    public IReadOnlyList<PlateCutTime> Plates { get; }

    /// <summary>Every plate over its quantity.</summary>
    public CutTimeTotals Total { get; }

    /// <summary><paramref name="plate"/> alone, numbered <paramref name="plateNumber"/>.</summary>
    public static CutTimeAnalysis ForPlate(Plate plate, CutParameters parameters, int plateNumber = 1)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(parameters);
        return new CutTimeAnalysis(new[] { Analyze(plate, parameters, plateNumber) });
    }

    /// <summary>Every plate of <paramref name="nest"/>, numbered in nest order.</summary>
    public static CutTimeAnalysis ForNest(Nest nest, CutParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(parameters);
        return new CutTimeAnalysis(nest.Plates.Select((plate, i) => Analyze(plate, parameters, i + 1)).ToList());
    }

    private static PlateCutTime Analyze(Plate plate, CutParameters parameters, int plateNumber) =>
        Analyze(plate, CutSimulation.Build(plate, parameters), plateNumber);

    /// <summary>Sums <paramref name="simulation"/>, built from <paramref name="plate"/>, by part and kind.</summary>
    internal static PlateCutTime Analyze(Plate plate, CutSimulation simulation, int plateNumber)
    {
        var byPart = new CutTimeTotals[plate.Parts.Count];
        foreach (var step in simulation.Steps)
            (byPart[step.PartIndex] ??= new CutTimeTotals()).Add(step);

        var parts = new List<PartCutTime>();
        var sheet = new CutTimeTotals();
        for (var i = 0; i < byPart.Length; i++)
        {
            if (plate.Parts[i].Program == null || plate.Parts[i].DisplayOnly)
                continue;
            var time = byPart[i] ?? new CutTimeTotals();
            parts.Add(new PartCutTime(i, plate.Parts[i], time));
            sheet.Add(time);
        }
        sheet.AddClamps(TimeSpan.FromMinutes(plate.ClampRemovalMinutes));
        return new PlateCutTime(plateNumber, plate, parts, sheet);
    }
}
