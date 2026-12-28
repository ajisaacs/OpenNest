using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Clamps;
using OpenNest.CutOffs;
using OpenNest.Engine.Fill;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs.Placement;

/// <summary>New parts proposed for the leftover space of a plate that already holds parts.</summary>
/// <param name="Plate">The nest's plate; never changed by the fill.</param>
/// <param name="Occupants">The plate's parts when the fill ran, in order; the commit refuses a
/// plate whose parts changed since.</param>
/// <param name="Parts">The proposed parts, clear of <paramref name="Occupants"/>, the clamps and the
/// grain marks placed by hand.</param>
public sealed record LeftoverPlateFill(Plate Plate, IReadOnlyList<Part> Occupants, IReadOnlyList<Part> Parts)
{
    /// <summary>The keep-outs of the plate's grain marks placed by hand when the fill ran
    /// (<see cref="GrainMarks.KeepOuts"/>); the commit refuses a plate whose marks changed since,
    /// moved or turned with the grain, as the parts were placed around these.</summary>
    public IReadOnlyList<ClampZone> GrainMarkKeepOuts { get; init; } = Array.Empty<ClampZone>();

    /// <summary>True when <see cref="Plate"/> still holds exactly the parts and grain marks the
    /// fill ran on.</summary>
    public bool IsCurrent() =>
        Plate.Parts.Count == Occupants.Count
        && !Plate.Parts.Where((part, i) => !ReferenceEquals(part, Occupants[i])).Any()
        && GrainMarks.SameKeepOuts(GrainMarks.KeepOuts(Plate), GrainMarkKeepOuts);
}

/// <summary>What <see cref="PlateLeftoverFill.Run"/> proposed.</summary>
/// <param name="Plates">One entry per plate that received parts, in the order given.</param>
/// <param name="Violations">Layout problems the independent check found in the proposals.</param>
/// <param name="Skipped">Occupied plates the fill cannot use: outlined sheets, and plates
/// holding cut-off parts without a definition.</param>
public sealed record LeftoverFillResult(
    IReadOnlyList<LeftoverPlateFill> Plates,
    IReadOnlyList<string> Violations,
    IReadOnlyList<Plate> Skipped)
{
    public static LeftoverFillResult Empty { get; } =
        new(Array.Empty<LeftoverPlateFill>(), Array.Empty<string>(), Array.Empty<Plate>());

    /// <summary>Copies of each drawing the proposals use, counting every physical copy of a plate
    /// (<see cref="Plate.Quantity"/>), by drawing reference.</summary>
    public IReadOnlyDictionary<Drawing, int> Placed()
    {
        var placed = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
        foreach (var fill in Plates)
            foreach (var part in fill.Parts)
                placed[part.BaseDrawing] = placed.GetValueOrDefault(part.BaseDrawing)
                    + System.Math.Max(1, fill.Plate.Quantity);
        return placed;
    }

    /// <summary>The filled plates as proposed sheets, with the parts already there as occupants.
    /// <paramref name="plateNumber"/> gives each plate's number in the nest.</summary>
    public IReadOnlyList<ProposedPlate> Sheets(Func<Plate, int?> plateNumber) =>
        Plates.Select((fill, index) => new ProposedPlate(index,
            DrawingJobMapper.FromPlate("existing", fill.Plate, 1), fill.Parts)
        {
            Occupants = fill.Occupants,
            Quantity = System.Math.Max(1, fill.Plate.Quantity),
            ExistingPlateNumber = plateNumber(fill.Plate),
        }).ToList();
}

/// <summary>
/// Auto Nest's "current plates" leftover stage: fills the free space on plates that already hold
/// parts with the fill strategies, around the parts already there, and checks each proposal with
/// the same layout rules as a whole-job result, the existing parts held fixed. Whole-job engines
/// never place on an occupied plate; only these certified fill proposals do. Nothing is
/// committed: the plates and the caller's items are left unchanged.
/// </summary>
public static class PlateLeftoverFill
{
    /// <summary>Fill rounds per item on one plate; a round that adds nothing ends it.</summary>
    private const int MaxRounds = 8;

    /// <summary>True when <paramref name="plate"/> holds parts and the fill can use its leftover
    /// space: a rectangular sheet. Grain marks placed by hand are kept out like the clamps, and
    /// cut-offs that split off a piece of it keep doing so (<see cref="SeparatorKeepOuts"/>).</summary>
    public static bool CanFill(Plate plate) =>
        plate != null && HasParts(plate) && PlateFillService.Refusal(plate) == null
        && !HasOrphanCutOffParts(plate);

    /// <summary>True when <paramref name="plate"/> holds cut-off parts no definition regenerates:
    /// the commit could not trim them around new parts.</summary>
    private static bool HasOrphanCutOffParts(Plate plate) =>
        plate.Parts.Any(part => part.BaseDrawing.IsCutOff
            && !plate.CutOffs.Any(cutOff => ReferenceEquals(cutOff.Drawing, part.BaseDrawing)));

    /// <summary>True when <paramref name="plate"/> holds at least one part that is not a cut-off.</summary>
    public static bool HasParts(Plate plate) => plate.Parts.Any(p => !p.BaseDrawing.IsCutOff);

    /// <summary>
    /// Fills each occupied plate of <paramref name="plates"/> (the nest's plates, in order: messages
    /// name a plate by its position here) in turn with what remains of
    /// <paramref name="items"/>: items by priority, then larger parts first, each into the largest
    /// free rectangles left beside the parts already there; then what is still unplaced into the
    /// true free space around their outlines (<see cref="LeftoverPolygonFill"/>). A plate repeated
    /// <see cref="Plate.Quantity"/> times uses that many copies of each part it receives.
    /// </summary>
    public static LeftoverFillResult Run(
        IReadOnlyList<Plate> plates,
        IReadOnlyList<NestItem> items,
        string strategy,
        IProgress<NestProgress> progress,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plates);
        ArgumentNullException.ThrowIfNull(items);
        return RunInOrder(plates, DefaultOrder(items), strategy, progress, token);
    }

    /// <summary>The items to place, by priority, then larger parts first.</summary>
    internal static List<NestItem> DefaultOrder(IEnumerable<NestItem> items) =>
        items.Where(i => i?.Drawing != null && i.Quantity > 0)
            .OrderByDescending(i => i.Priority)
            .ThenByDescending(i => i.Drawing.Area)
            .ToList();

    /// <summary><see cref="Run"/>, placing <paramref name="items"/> in the order given.</summary>
    internal static LeftoverFillResult RunInOrder(
        IReadOnlyList<Plate> plates,
        IReadOnlyList<NestItem> items,
        string strategy,
        IProgress<NestProgress> progress,
        CancellationToken token)
    {
        var remaining = items.Select(i => (Item: i, Left: i.Quantity)).ToList();
        var fills = new List<LeftoverPlateFill>();
        var violations = new List<string>();
        var skipped = new List<Plate>();

        for (var index = 0; index < plates.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var plate = plates[index];
            if (plate == null || !HasParts(plate))
                continue;
            if (!CanFill(plate))
            {
                skipped.Add(plate);
                continue;
            }
            if (remaining.All(r => r.Left <= 0))
                break;

            var copies = System.Math.Max(1, plate.Quantity);
            var occupants = plate.Parts.ToList();
            var accepted = new List<Part>();
            var caps = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
            var unplaced = new List<NestItem>();
            foreach (var (item, left) in remaining)
            {
                var cap = left / copies;
                if (cap <= 0)
                    continue;
                caps[item.Drawing] = caps.GetValueOrDefault(item.Drawing) + cap;
                var before = accepted.Count;
                FillItem(plate, item, cap, strategy, accepted, token);
                var shortfall = cap - (accepted.Count - before);
                if (shortfall > 0)
                    unplaced.Add(item.WithQuantity(shortfall));
            }
            var firstPacked = accepted.Count;
            accepted.AddRange(LeftoverPolygonFill.Fill(plate, unplaced, KeepOuts(plate), accepted, token));

            if (accepted.Count == 0)
                continue;
            accepted = SeamsClosed(plate, occupants, accepted, firstPacked, caps);
            var check = Check(plate, occupants, accepted, caps);
            violations.AddRange(check.Select(v => $"Plate {index + 1}: {v}"));
            fills.Add(new LeftoverPlateFill(plate, occupants.AsReadOnly(), accepted.AsReadOnly())
            {
                GrainMarkKeepOuts = GrainMarks.KeepOuts(plate),
            });
            // Two items of one drawing share its parts: each takes what it can, in order.
            var used = accepted
                .GroupBy(p => p.BaseDrawing, ReferenceEqualityComparer.Instance)
                .ToDictionary(g => g.Key, g => g.Count() * copies, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < remaining.Count; i++)
            {
                var drawing = remaining[i].Item.Drawing;
                var take = System.Math.Min(remaining[i].Left, used.GetValueOrDefault(drawing));
                used[drawing] = used.GetValueOrDefault(drawing) - take;
                remaining[i] = (remaining[i].Item, remaining[i].Left - take);
            }
            progress?.Report(new NestProgress
            {
                BestParts = occupants.Concat(accepted).ToList(),
                ActiveWorkArea = plate.WorkArea(),
                PlateNumber = index + 1,
                IsOverallBest = true,
                Description = $"Plate {index + 1}: {accepted.Count} parts added around existing parts",
            });
        }

        return new LeftoverFillResult(fills.AsReadOnly(), violations.AsReadOnly(), skipped.AsReadOnly());
    }

    /// <summary>
    /// Up to <paramref name="cap"/> copies of <paramref name="item"/> into the free rectangles of
    /// <paramref name="plate"/>, largest first, recomputing them after every accepted fill (free
    /// rectangles overlap). Every proposal is certified clear of the plate's parts, the parts
    /// already accepted and the clamps, and must keep the item's rotation limits.
    /// </summary>
    private static void FillItem(Plate plate, NestItem item, int cap, string strategy,
        List<Part> accepted, CancellationToken token)
    {
        var rotation = RotationPolicy.FromLegacy(item.StepAngle, item.RotationStart, item.RotationEnd,
            item.Drawing.Constraints?.Allow180Equivalent ?? false);
        var size = item.Drawing.Program.BoundingBox();
        var placed = 0;
        for (var round = 0; round < MaxRounds && placed < cap; round++)
        {
            var before = placed;
            foreach (var region in FreeRegions(plate, accepted))
            {
                token.ThrowIfCancellationRequested();
                if (placed >= cap)
                    break;
                if (!Fits(region, size))
                    continue;
                var demand = item.WithQuantity(cap - placed);
                var proposed = PlateFillService.FillItem(strategy, plate, demand, region, null, token)
                    ?.Where(p => rotation.Allows(p.Rotation))
                    .ToList();
                var clear = PlateFillService.CertifyClear(plate, region, proposed, accepted,
                    new List<NestItem> { demand });
                if (clear.Count == 0)
                    continue;
                accepted.AddRange(clear);
                placed += clear.Count;
                // The free rectangles changed; start again from the largest.
                break;
            }
            if (placed == before)
                return;
        }
    }

    /// <summary>The plate's free rectangles beside its parts, the accepted parts, the clamps, the
    /// grain marks placed by hand and the cut-offs that split off a piece of the sheet, largest
    /// first. Other cut-off lines are no obstacle: the commit trims them around the new parts.</summary>
    private static List<Box> FreeRegions(Plate plate, List<Part> accepted)
    {
        var obstacles = KeepOuts(plate).ToList();
        obstacles.AddRange(plate.Parts.Where(part => !part.BaseDrawing.IsCutOff)
            .Concat(accepted)
            .Select(part => part.BoundingBox.Offset(plate.PartSpacing)));
        return new RemnantFinder(plate.WorkArea(), obstacles).FindRemnants()
            .OrderByDescending(box => box.Length * box.Width)
            .ToList();
    }

    /// <summary>What every new part keeps off besides the parts: the clamps and grain marks placed
    /// by hand (with their clearance) and the cut-offs that split off a piece of the sheet
    /// (<see cref="SeparatorKeepOuts"/>). Shared by the rectangle and polygon passes.</summary>
    private static List<Box> KeepOuts(Plate plate)
    {
        var keepOuts = InteractiveClamps.ClearanceRectangles(plate).ToList();
        keepOuts.AddRange(SeparatorKeepOuts(plate));
        return keepOuts;
    }

    /// <summary>
    /// What a new part keeps off on <paramref name="plate"/> so that every cut-off that splits off
    /// a piece of it (<see cref="CutOff.Separators(Plate)"/>) still does after the commit trims
    /// the cut-offs around the new parts: a band along each such line, and each drop it frees
    /// with no part on it (the side holding no part along the line's span, a remnant to keep).
    /// Both reach the larger of the part spacing and the cut-off part clearance from the line.
    /// </summary>
    public static IReadOnlyList<Box> SeparatorKeepOuts(Plate plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        if (plate.CutOffs.Count == 0)
            return Array.Empty<Box>();
        var sheet = plate.BoundingBox(includeParts: false);
        var parts = plate.Parts.Where(part => !part.BaseDrawing.IsCutOff).Select(part => part.BoundingBox).ToList();
        var clearance = System.Math.Max(plate.PartSpacing, (plate.CutOffSettings ?? new CutOffSettings()).PartClearance)
            + Tolerance.Epsilon;
        var lines = SeparatorLines(plate);
        var drops = lines
            .Select(line => (Line: line, Drop: DropBeside(line, parts, sheet, clearance)))
            .Where(item => item.Drop != null)
            .ToList();
        // Of parallel lines over one span with nothing beyond them, the outermost frees the drop;
        // the strips between them are skeleton scrap.
        var outermost = drops.Where(item => !drops.Any(other => other.Line.Parallel(item.Line)
            && Encloses(item.Drop, other.Drop)));
        return lines.Select(line => line.Band(clearance))
            .Concat(outermost.Select(item => item.Drop))
            .ToList();
    }

    /// <summary>A cut-off line that splits off a piece of the sheet, over the span it cuts.</summary>
    private readonly record struct SeparatorLine(bool Vertical, double Position, double SpanLow, double SpanHigh)
    {
        public bool Parallel(SeparatorLine other) =>
            Vertical == other.Vertical
            && System.Math.Abs(SpanLow - other.SpanLow) <= Tolerance.Epsilon
            && System.Math.Abs(SpanHigh - other.SpanHigh) <= Tolerance.Epsilon;

        /// <summary>The box from <paramref name="low"/> to <paramref name="high"/> across the line,
        /// over its span.</summary>
        public Box Across(double low, double high) => Vertical
            ? new Box(low, SpanLow, high - low, SpanHigh - SpanLow)
            : new Box(SpanLow, low, SpanHigh - SpanLow, high - low);

        public Box Band(double clearance) => Across(Position - clearance, Position + clearance);
    }

    private static List<SeparatorLine> SeparatorLines(Plate plate)
    {
        var lines = new List<SeparatorLine>();
        foreach (var separator in CutOff.Separators(plate).Keys)
        {
            var definition = plate.CutOffs.First(cutOff => ReferenceEquals(cutOff.Drawing, separator.BaseDrawing));
            var cut = separator.BoundingBox;
            lines.Add(definition.Axis == CutOffAxis.Vertical
                ? new SeparatorLine(true, definition.Position.X, cut.Bottom, cut.Top)
                : new SeparatorLine(false, definition.Position.Y, cut.Left, cut.Right));
        }
        return lines;
    }

    /// <summary>The side of <paramref name="line"/> that holds no part along its span, from the
    /// line less <paramref name="clearance"/> to the sheet edge; null when parts lie on both
    /// sides, or on neither.</summary>
    private static Box DropBeside(SeparatorLine line, List<Box> parts, Box sheet, double clearance)
    {
        var across = parts
            .Where(part => line.Vertical
                ? part.Top > line.SpanLow && part.Bottom < line.SpanHigh
                : part.Right > line.SpanLow && part.Left < line.SpanHigh)
            .Select(part => line.Vertical ? part.Center.X : part.Center.Y)
            .ToList();
        var below = across.Any(center => center < line.Position);
        var above = across.Any(center => center > line.Position);
        if (below == above)
            return null;
        return below
            ? line.Across(line.Position - clearance, line.Vertical ? sheet.Right : sheet.Top)
            : line.Across(line.Vertical ? sheet.Left : sheet.Bottom, line.Position + clearance);
    }

    /// <summary>True when <paramref name="outer"/> holds <paramref name="inner"/> and is larger.</summary>
    private static bool Encloses(Box outer, Box inner) =>
        outer.Left <= inner.Left + Tolerance.Epsilon && outer.Right >= inner.Right - Tolerance.Epsilon
        && outer.Bottom <= inner.Bottom + Tolerance.Epsilon && outer.Top >= inner.Top - Tolerance.Epsilon
        && outer.Area() > inner.Area() + Tolerance.Epsilon;

    private static bool Fits(Box region, Box size)
    {
        const double slack = 1e-6;
        return (region.Length + slack >= size.Length && region.Width + slack >= size.Width)
            || (region.Length + slack >= size.Width && region.Width + slack >= size.Length);
    }

    /// <summary>
    /// <paramref name="accepted"/> with the gaps rounding left between neighbors closed
    /// (<see cref="SeamCloser"/>), so at part spacing 0 their edges coincide. The parts already on
    /// the plate stay. The polygon pass's parts, from <paramref name="firstPacked"/> on, are first
    /// moved on their own; when that would break a rule, they are held to the parts their boxes
    /// interlock with, as the others are. Both are tried in each of <see cref="SeamCloser.Ways"/>.
    /// The parts are returned as they are when the spacing is positive, or when every try would
    /// break a rule.
    /// </summary>
    internal static List<Part> SeamsClosed(Plate plate, List<Part> occupants, List<Part> accepted,
        int firstPacked, IReadOnlyDictionary<Drawing, int> caps)
    {
        if (plate.PartSpacing > 0)
            return accepted;
        var fixedBoxes = occupants.Where(part => !part.BaseDrawing.IsCutOff)
            .Select(part => part.BoundingBox).ToList();
        var boxes = accepted.Select(part => part.BoundingBox).ToList();
        var tries = SeamCloser.Ways.GroupBy(way => way.Careful)
            .SelectMany(ways => new[] { firstPacked, accepted.Count }.Distinct()
                .SelectMany(loose => ways.Select(way => (loose, way))));
        foreach (var (loose, (shiftFree, careful, joinRings)) in tries)
        {
            var held = careful ? fixedBoxes.Concat(KeepOuts(plate)).ToList() : fixedBoxes;
            var moves = SeamCloser.Moves(boxes, held, plate.WorkArea(), loose, shiftFree,
                careful, joinRings);
            var closed = accepted.Select((part, i) => part.CloneAtOffset(moves[i])).ToList();
            if (KeepsRules(plate, occupants, closed, caps))
                return closed;
        }
        return accepted;
    }

    /// <summary>Whether <paramref name="parts"/> are certified clear beside the plate's own parts
    /// and keep-outs and pass the layout check.</summary>
    private static bool KeepsRules(Plate plate, List<Part> occupants, List<Part> parts,
        IReadOnlyDictionary<Drawing, int> caps)
    {
        var clear = PlateFillService.CertifyClear(plate, plate.WorkArea(), parts, null, null,
            KeepOuts(plate));
        return clear.Count == parts.Count && Check(plate, occupants, parts, caps).Count == 0;
    }

    /// <summary>The whole-job layout rules on the plate's parts plus the proposal, the parts
    /// already there held fixed.</summary>
    private static List<string> Check(Plate plate, List<Part> occupants, List<Part> proposed,
        IReadOnlyDictionary<Drawing, int> caps)
    {
        var requirements = caps.ToDictionary(
            c => c.Key, c => (c.Key.Name, c.Value), (IEqualityComparer<Drawing>)ReferenceEqualityComparer.Instance);
        var fixedParts = new HashSet<Part>(occupants, ReferenceEqualityComparer.Instance);
        return NestLayoutCheck.Validate(
            new List<(Plate, List<Part>)> { (plate, occupants.Concat(proposed).ToList()) },
            requirements, fixedParts);
    }
}
