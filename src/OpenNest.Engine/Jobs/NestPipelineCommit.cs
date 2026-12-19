using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Clamps;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Labels;

namespace OpenNest.Engine.Jobs;

/// <summary>Applies accepted layouts and total copy quantities to empty/new plates only.
/// Caller must keep the nest and its drawings stable from request construction through commit.</summary>
public static class NestPipelineCommit
{
    public static IReadOnlyList<Plate> ApplyToEmptyPlates(
        NestPipelineResult result,
        PlateManager manager,
        bool allowInvalid = false,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(manager);
        EnsureCommittable(result, allowInvalid, token);
        // Commit is synchronous on the caller's owning thread. Cancellation is checked
        // before mutation, not partway through attachment (which would leave half a job).
        manager.BeginBatch();
        try
        {
            return Attach(result, _ => manager.GetOrCreateEmpty());
        }
        finally
        {
            manager.EndBatch();
        }
    }

    /// <summary>
    /// Same checks and commit as <see cref="ApplyToEmptyPlates"/> for callers without a
    /// <see cref="PlateManager"/> (no trailing empty sheet). <paramref name="nextPlate"/> is
    /// called once per non-empty proposed layout, after every check has passed, and must
    /// return a plate without parts that already belongs to the nest.
    /// </summary>
    public static IReadOnlyList<Plate> ApplyToPlates(
        NestPipelineResult result,
        Func<Plate> nextPlate,
        bool allowInvalid = false,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(nextPlate);
        EnsureCommittable(result, allowInvalid, token);
        return Attach(result, _ => nextPlate());
    }

    /// <summary>
    /// Commits a result solved on stock made from the nest's own empty plates: each proposed
    /// plate goes onto the plate <paramref name="plateByStockId"/> names for its stock id. Every
    /// check runs before anything changes; a stock id with no plate, a plate that has gained parts
    /// or cut-offs or whose grain marks placed by hand are not the ones the stock keeps out, or
    /// two layouts on one plate refuses the whole commit.
    /// </summary>
    public static IReadOnlyList<Plate> ApplyToStockPlates(
        NestPipelineResult result,
        IReadOnlyDictionary<string, Plate> plateByStockId,
        bool allowInvalid = false,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(plateByStockId);
        EnsureStockPlates(result, plateByStockId, allowInvalid, token);
        return Attach(result, proposed => plateByStockId[proposed.Stock.Id]);
    }

    /// <summary>The checks <see cref="ApplyToStockPlates"/> runs before it changes anything.</summary>
    public static void EnsureStockPlates(
        NestPipelineResult result,
        IReadOnlyDictionary<string, Plate> plateByStockId,
        bool allowInvalid = false,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(plateByStockId);
        EnsureCommittable(result, allowInvalid, token);
        var used = new HashSet<Plate>(ReferenceEqualityComparer.Instance);
        foreach (var proposed in result.Plates.Where(p => p.Parts.Count > 0))
        {
            if (!plateByStockId.TryGetValue(proposed.Stock.Id, out var plate)
                || plate.Parts.Count > 0 || plate.CutOffs.Count > 0 || proposed.Quantity != 1
                || !SameGrainMarks(plate, proposed.Stock)
                || !used.Add(plate))
                throw new InvalidOperationException("A plate changed after the nesting proposal was made; run Auto Nest again.");
        }
    }

    /// <summary>The checks every commit runs before it changes anything; public so a caller
    /// committing several results can check them all first.</summary>
    public static void EnsureCanApply(NestPipelineResult result, bool allowInvalid = false,
        CancellationToken token = default) => EnsureCommittable(result, allowInvalid, token);

    /// <summary>
    /// Pairs the plates <see cref="ApplyToEmptyPlates"/> or <see cref="ApplyToPlates"/> returned
    /// for <paramref name="result"/> with the stock each was solved on: one per proposed plate
    /// with parts, in proposal order.
    /// </summary>
    public static IReadOnlyList<(Plate Plate, NestPlateStock Stock)> PairWithStock(
        NestPipelineResult result,
        IReadOnlyList<Plate> applied
    )
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(applied);
        var solved = result.Plates.Where(p => p.Parts.Count > 0).ToList();
        if (solved.Count != applied.Count)
            throw new ArgumentException("The plates were not committed from this result.", nameof(applied));
        return applied.Zip(solved, (plate, proposed) => (plate, proposed.Stock)).ToList();
    }

    /// <summary>True when the grain-mark keep-outs <paramref name="stock"/> was solved with are
    /// exactly those <paramref name="plate"/>'s marks make now: a mark added, moved or removed
    /// since would leave the layout over it or around nothing.</summary>
    private static bool SameGrainMarks(Plate plate, NestPlateStock stock) =>
        GrainMarks.SameKeepOuts(stock.SheetClampZones.Where(GrainMarks.IsKeepOut).ToList(),
            GrainMarks.SheetKeepOuts(plate));

    private static void EnsureCommittable(NestPipelineResult result, bool allowInvalid, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(result);
        token.ThrowIfCancellationRequested();
        if (!result.CanKeep || (!result.IsValid && !allowInvalid))
            throw new InvalidOperationException("The nesting result cannot be committed without a keepable layout and explicit consent to its violations.");
        if (NestPipelineDrawingFreshness.Changes(result.Job, result.DrawingsByPartId).Count > 0
            || NestPipelineDrawingFreshness.BoundChanges(result.Job, result.Raw,
                result.Plates, result.DrawingsByPartId, result.IsValid, token).Count > 0)
            throw new InvalidOperationException("A drawing or proposed part changed after the nesting proposal was validated; run Auto Nest again.");
        token.ThrowIfCancellationRequested();
    }

    private static IReadOnlyList<Plate> Attach(NestPipelineResult result, Func<ProposedPlate, Plate> plateFor)
    {
        var applied = new List<Plate>();
        foreach (var proposed in result.Plates)
        {
            if (proposed.Parts.Count == 0)
                continue;
            var plate = plateFor(proposed);
            plate.Size = proposed.Stock.Size;
            plate.Outline = proposed.Stock.Outline;
            plate.PartSpacing = proposed.Stock.PartSpacing;
            plate.EdgeSpacing = proposed.Stock.EdgeSpacing;
            plate.Quadrant = proposed.Stock.Quadrant;
            plate.Quantity = proposed.Quantity;
            SyncClampZones(plate, proposed.Stock);
            plate.Parts.AddRange(proposed.Parts);
            foreach (var group in proposed.CommonLines)
                plate.CommonLines.Add(group);
            applied.Add(plate);
        }
        return applied.AsReadOnly();
    }

    /// <summary>
    /// The live plate keeps exactly the clamp keep-outs its layout was solved and validated
    /// against, including sheets created for this commit. Stock zones live in the placement
    /// frame; plate zones in plate coordinates, so the stock's translation is inverted. Zones
    /// already equal in the placement frame are left untouched (no change events). Replaced
    /// zones stay tied to the plate's clamp rail only when that rail recreates them (directly,
    /// or minus whichever clamps Auto Nest removed as a last resort, D8/C13); otherwise a
    /// later size or quadrant assignment would silently swap in other clamps.
    /// </summary>
    private static void SyncClampZones(Plate plate, NestPlateStock stock)
    {
        var left = stock.Quadrant is 1 or 4 ? 0 : -stock.Size.Length;
        var bottom = stock.Quadrant is 1 or 2 ? 0 : -stock.Size.Width;
        // The rail the solved zones were resolved from wins over whatever the target follows;
        // explicit stock keeps the target's own rail as before.
        var rail = stock.ClampRail ?? plate.ClampRail;
        // Grain-mark keep-outs stand for the plate's own marks, which stay where they are: only
        // clamps are written back.
        var clamps = stock.ClampZones.Where(zone => !GrainMarks.IsKeepOut(zone)).ToList();
        if (!SameInPlacementFrame(plate.ClampZones, clamps, left, bottom))
        {
            plate.SetClampRail(null); // explicit zones from here on
            foreach (var zone in clamps)
                plate.ClampZones.Add(new ClampZone(zone.Id, zone.Bounds.Translate(-left, -bottom)));
        }
        // This runs even when the target already held exactly these zones, so a removal is
        // never lost.
        if (rail != null)
            DrawingJobMapper.FollowClampRail(plate, rail);
    }

    private static bool SameInPlacementFrame(
        IList<ClampZone> plateZones,
        IReadOnlyList<ClampZone> stockZones,
        double left,
        double bottom)
    {
        if (plateZones.Count != stockZones.Count)
            return false;
        for (var i = 0; i < plateZones.Count; i++)
        {
            // Same arithmetic NestPlateStock uses to carry plate zones into the placement frame.
            var placed = plateZones[i].Bounds.Translate(left, bottom);
            var solved = stockZones[i].Bounds;
            if (!string.Equals(plateZones[i].Id, stockZones[i].Id, StringComparison.Ordinal)
                || placed.X != solved.X || placed.Y != solved.Y
                || placed.Length != solved.Length || placed.Width != solved.Width)
                return false;
        }
        return true;
    }
}
