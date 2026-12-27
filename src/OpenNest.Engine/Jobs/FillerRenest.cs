using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.Jobs.Placement;

namespace OpenNest.Engine.Jobs;

/// <summary>A new layout for a plate that already holds parts: those parts and the fillers,
/// nested together.</summary>
/// <param name="Plate">The nest's plate; not changed until the commit.</param>
/// <param name="Before">The plate's parts when the renest ran, which the layout replaces.</param>
/// <param name="Result">The layout of one copy of the plate, checked like any Auto Nest.</param>
public sealed record RenestedPlate(Plate Plate, IReadOnlyList<Part> Before,
    NestPipelineResult Result)
{
    public IReadOnlyList<Part> Parts => Result.Plates.Single(p => p.Parts.Count > 0).Parts;

    /// <summary>True when <see cref="Plate"/> is still as the renest found it.</summary>
    public bool IsCurrent() =>
        Plate.Parts.Count == Before.Count
        && !Plate.Parts.Where((part, i) => !ReferenceEquals(part, Before[i])).Any()
        && FillerRenest.WhyNot(Plate) == null
        && FillerRenest.IsSameSheet(Plate, Result.Job.Plates[0]);
}

/// <summary>The best <see cref="FillerRenest"/> found.</summary>
/// <param name="Plates">The plates with a new layout; empty when none fits another set.</param>
/// <param name="Fill">The quick fill of the other plates.</param>
/// <param name="Placed">Copies of each filler added over all plates, by drawing.</param>
/// <param name="Sets">Whole sets added.</param>
public sealed record FillerRenestResult(IReadOnlyList<RenestedPlate> Plates,
    LeftoverFillResult Fill, IReadOnlyDictionary<Drawing, int> Placed, int Sets)
{
    /// <summary>True when the search was stopped, so more might have fitted.</summary>
    public bool Stopped { get; init; }

    /// <summary>The plates the engine could not nest at all, and what it said.</summary>
    public IReadOnlyList<(Plate Plate, string Error)> Errors { get; init; } =
        Array.Empty<(Plate, string)>();
}

/// <summary>
/// Looks for more filler sets than <see cref="FillerSearch"/> found by nesting a plate's own parts
/// again together with the fillers. Each plate keeps its own parts and sheet, so nothing on the
/// order is dropped or moves to another plate. A solve takes minutes, so it asks for one set more
/// at a time and asks a plate for no more once a request failed there.
/// </summary>
public static class FillerRenest
{
    /// <summary>Nests the items on one sheet of the stock.</summary>
    public delegate NestPipelineResult Solver(IReadOnlyList<NestItem> items, NestPlateStock stock);

    /// <summary>Why <paramref name="plate"/> cannot be renested, to follow "it"; null when it
    /// can.</summary>
    public static string WhyNot(Plate plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        if (plate.CutOffs.Count > 0 || plate.Parts.Any(part => part.BaseDrawing.IsCutOff))
            return "has cut-offs";
        if (!PlateLeftoverFill.CanFill(plate))
            return plate.Outline != null ? "is an outlined sheet" : "holds no parts";
        if (plate.Parts.Any(part => part.DisplayOnly))
            return "holds display-only parts";
        if (plate.CommonLines.Count > 0)
            return "has common-line parts";
        // Plan Cutting's lead-ins count too: a new layout would drop its plan.
        if (plate.Parts.Any(part => part.HasManualLeadIns || part.LeadInsLocked))
            return "holds parts with lead-ins";
        return plate.Parts.Any(part => part.DrawingPinsOff)
            ? "holds parts that ignore their drawing's pinned contours"
            : null;
    }

    /// <summary>
    /// Adds whole sets to <paramref name="quick"/>, the fill of <paramref name="plates"/> with
    /// <paramref name="fillers"/>, for as long as a plate takes one more. A plate the engine
    /// cannot nest keeps its quick fill. Canceling <paramref name="stop"/> returns the best so
    /// far. The plates are not changed.
    /// </summary>
    public static FillerRenestResult Run(IReadOnlyList<Plate> plates,
        IReadOnlyList<FillerPart> fillers, FillerFillResult quick, Solver solve,
        CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(plates);
        ArgumentNullException.ThrowIfNull(fillers);
        ArgumentNullException.ThrowIfNull(quick);
        ArgumentNullException.ThrowIfNull(solve);
        if (fillers.Count == 0)
            throw new ArgumentException("Choose at least one filler part.", nameof(fillers));
        // As in FillerSearch, a single filler's ratio only says how to count it.
        if (fillers is [{ Ratio: > 1 } only])
        {
            var copies = Run(plates, new[] { only with { Ratio = 1 } }, quick, solve, stop);
            return copies with { Sets = copies.Sets / only.Ratio };
        }
        var search = new Search(plates, fillers, quick.Layout, solve);
        try
        {
            while (search.AddSet(stop))
            {
            }
            return search.Current();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return search.Current() with { Stopped = true };
        }
    }

    /// <summary>Puts a renested layout on its plate. The plate keeps its sheet, clamps, grain
    /// marks, quantity and stock codes.</summary>
    internal static void Apply(RenestedPlate renested)
    {
        renested.Plate.Parts.Clear();
        renested.Plate.Parts.AddRange(renested.Parts);
    }

    /// <summary>True when <paramref name="plate"/> would still be offered as
    /// <paramref name="stock"/>.</summary>
    internal static bool IsSameSheet(Plate plate, NestPlateStock stock)
    {
        var now = StockOf(plate);
        return now.Size.Width == stock.Size.Width && now.Size.Length == stock.Size.Length
            && now.PartSpacing == stock.PartSpacing && now.EdgeSpacing.Equals(stock.EdgeSpacing)
            && now.Quadrant == stock.Quadrant && now.ClampClearance == stock.ClampClearance
            && HasSameKeepOuts(now, stock);
    }

    private static bool HasSameKeepOuts(NestPlateStock a, NestPlateStock b) =>
        a.SheetClampZones.Count == b.SheetClampZones.Count
        && a.SheetClampZones.Zip(b.SheetClampZones).All(pair =>
            pair.First.Id == pair.Second.Id
            && pair.First.Bounds.X == pair.Second.Bounds.X
            && pair.First.Bounds.Y == pair.Second.Bounds.Y
            && pair.First.Bounds.Length == pair.Second.Bounds.Length
            && pair.First.Bounds.Width == pair.Second.Bounds.Width);

    private static NestPlateStock StockOf(Plate plate) =>
        DrawingJobMapper.FromPlate("renest", plate, 1, grainMarkKeepOuts: true);

    /// <summary>One plate's fillers per copy, and its new layout once it has one.</summary>
    private sealed class PlateState
    {
        public PlateState(Plate plate, LeftoverPlateFill fill)
        {
            Plate = plate;
            Fill = fill;
            Before = plate.Parts.ToList();
            Stock = StockOf(plate);
            Counts = Count(fill?.Parts ?? Array.Empty<Part>());
            Own = Count(Before);
        }

        public Plate Plate { get; }
        public LeftoverPlateFill Fill { get; }
        public IReadOnlyList<Part> Before { get; }
        public NestPlateStock Stock { get; }
        public Dictionary<Drawing, int> Counts { get; set; }
        public Dictionary<Drawing, int> Own { get; }
        public NestPipelineResult Result { get; set; }

        /// <summary>No larger request fits once one failed.</summary>
        public bool Failed { get; set; }

        /// <summary>What the engine threw; null when it ran.</summary>
        public string Error { get; set; }

        public int Copies => System.Math.Max(1, Plate.Quantity);

        private static Dictionary<Drawing, int> Count(IEnumerable<Part> parts)
        {
            var counts = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
            foreach (var part in parts)
                counts[part.BaseDrawing] = counts.GetValueOrDefault(part.BaseDrawing) + 1;
            return counts;
        }
    }

    private sealed class Search
    {
        private readonly IReadOnlyList<FillerPart> fillers;
        private readonly LeftoverFillResult quick;
        private readonly Solver solve;
        private readonly List<PlateState> states;

        public Search(IReadOnlyList<Plate> plates, IReadOnlyList<FillerPart> fillers,
            LeftoverFillResult quick, Solver solve)
        {
            this.fillers = fillers;
            this.quick = quick;
            this.solve = solve;
            states = plates.Where(plate => plate != null && WhyNot(plate) == null)
                .Select(plate => new PlateState(plate,
                    quick.Plates.FirstOrDefault(fill => ReferenceEquals(fill.Plate, plate))))
                .ToList();
        }

        public FillerRenestResult Current()
        {
            var renested = states.Where(state => state.Result != null).ToList();
            var rest = quick.Plates
                .Where(fill => !renested.Any(state => ReferenceEquals(state.Fill, fill)))
                .ToList();
            var placed = new Dictionary<Drawing, int>(quick.Placed(),
                ReferenceEqualityComparer.Instance);
            foreach (var state in renested)
            {
                foreach (var part in state.Fill?.Parts ?? Array.Empty<Part>())
                    placed[part.BaseDrawing] -= state.Copies;
                foreach (var (drawing, count) in state.Counts)
                    placed[drawing] = placed.GetValueOrDefault(drawing) + count * state.Copies;
            }
            return new FillerRenestResult(
                renested.Select(s => new RenestedPlate(s.Plate, s.Before, s.Result)).ToList(),
                quick with { Plates = rest }, placed, SetsIn(placed))
            {
                Errors = states.Where(state => state.Error != null)
                    .Select(state => (state.Plate, state.Error))
                    .ToList(),
            };
        }

        private int SetsIn(IReadOnlyDictionary<Drawing, int> placed) =>
            fillers.Min(f => placed.GetValueOrDefault(f.Item.Drawing) / f.Ratio);

        /// <summary>Fits what is missing to one more whole set on some plate; false when none
        /// takes it.</summary>
        public bool AddSet(CancellationToken stop)
        {
            var current = Current();
            foreach (var state in states.Where(state => !state.Failed))
            {
                stop.ThrowIfCancellationRequested();
                var counts = WithOneMoreSet(state, current);
                var result = TrySolve(state, counts, stop);
                stop.ThrowIfCancellationRequested();
                if (result == null)
                {
                    state.Failed = true;
                    continue;
                }
                state.Counts = counts;
                state.Result = result;
                return true;
            }
            return false;
        }

        private Dictionary<Drawing, int> WithOneMoreSet(PlateState state,
            FillerRenestResult current)
        {
            var counts = new Dictionary<Drawing, int>(state.Counts,
                ReferenceEqualityComparer.Instance);
            foreach (var filler in fillers)
            {
                var drawing = filler.Item.Drawing;
                var missing = (current.Sets + 1) * filler.Ratio
                    - current.Placed.GetValueOrDefault(drawing);
                if (missing > 0)
                    counts[drawing] = counts.GetValueOrDefault(drawing)
                        + (missing + state.Copies - 1) / state.Copies;
            }
            return counts;
        }

        /// <summary><see cref="Solve"/>, with an engine's failure noted on the plate: a part it
        /// cannot nest, such as one with an open outline, must not cost the other plates' layouts
        /// or the quick fill.</summary>
        private NestPipelineResult TrySolve(PlateState state, Dictionary<Drawing, int> counts,
            CancellationToken stop)
        {
            try
            {
                return Solve(state, counts);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                state.Error = ex.Message;
                return null;
            }
        }

        /// <summary>The plate's own parts and <paramref name="counts"/> of the fillers on its one
        /// sheet; null unless every one is placed within the layout rules.</summary>
        private NestPipelineResult Solve(PlateState state, Dictionary<Drawing, int> counts)
        {
            var items = state.Own.Keys.Union(counts.Keys, ReferenceEqualityComparer.Instance)
                .Cast<Drawing>()
                .Select(drawing => ItemOf(drawing,
                    state.Own.GetValueOrDefault(drawing) + counts.GetValueOrDefault(drawing)))
                .ToList();
            if (items.Sum(item => item.Drawing.Area * item.Quantity)
                > state.Plate.WorkArea().Area())
                return null;
            var result = solve(items, state.Stock);
            var fits = result.CanKeep && result.IsValid && result.Unplaced.Count == 0
                && result.Plates.Count(p => p.Parts.Count > 0) == 1
                // Auto Nest may take clamps off as a last resort; the plate's stay on here.
                && HasSameKeepOuts(result.Plates.Single(p => p.Parts.Count > 0).Stock, state.Stock);
            return fits ? result : null;
        }

        /// <summary>Every part counts the same: a layout that leaves one out is not used.</summary>
        private static NestItem ItemOf(Drawing drawing, int quantity) => new()
        {
            Drawing = drawing,
            Quantity = quantity,
            RotationStart = drawing.Constraints.StartAngle,
            RotationEnd = drawing.Constraints.EndAngle,
            StepAngle = drawing.Constraints.StepAngle,
        };
    }
}
