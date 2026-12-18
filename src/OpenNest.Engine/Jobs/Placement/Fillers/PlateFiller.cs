using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using OpenNest.Engine;
using OpenNest.Engine.BestFit;
using OpenNest.Engine.Fill;
using OpenNest.Engine.RectanglePacking;
using OpenNest.Engine.Strategies;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs.Placement.Fillers;

/// <summary>How <see cref="PlateFiller.Nest"/> lays out a whole plate.</summary>
internal enum PlateLayout
{
    /// <summary>Fill each multi-quantity item, pack the leftovers, then best-fit pairs.</summary>
    FillThenPack,

    /// <summary>
    /// Iterative shrink-fill strips (each strip ranked by a fresh remnant filler), then pack the
    /// leftovers into the remnants, first to last, until none takes a part.
    /// </summary>
    Strips,
}

/// <summary>
/// The interactive and whole-job filler behind Fill, Strip and both Remnants. A
/// <see cref="PlateLayout.FillThenPack"/> filler is reused for a whole <see cref="Nest"/> (and
/// across clamp refills), so its learned angles carry over between items. A
/// <see cref="PlateLayout.Strips"/> filler runs every single-area fill and pack on a fresh
/// <see cref="PlateLayout.FillThenPack"/> filler, so nothing it learns or its
/// <see cref="PlateNumber"/> reaches them.
/// </summary>
internal class PlateFiller
{
    private readonly AngleCandidateBuilder angleBuilder = new();
    private readonly PlateFillPolicy policy;
    private readonly PlateLayout layout;
    private IFillComparer comparer;

    internal PlateFiller(
        Plate plate,
        PlateFillPolicy policy = null,
        PlateLayout layout = PlateLayout.FillThenPack
    )
    {
        Plate = plate;
        this.policy = policy ?? PlateFillPolicy.Fill;
        this.layout = layout;
    }

    public Plate Plate { get; }

    public int PlateNumber { get; set; }

    public NestDirection NestDirection { get; set; }

    public NestPhase WinnerPhase { get; private set; }

    public List<PhaseResult> PhaseResults { get; } = new();

    public List<AngleResult> AngleResults { get; } = new();

    public NestDirection? PreferredDirection => policy.PreferredDirection;

    public ShrinkAxis TrimAxis => policy.TrimAxis;

    private IFillComparer Comparer => comparer ??= policy.CreateComparer();

    internal bool ForceFullAngleSweep
    {
        get => angleBuilder.ForceFullSweep;
        set => angleBuilder.ForceFullSweep = value;
    }

    /// <summary>
    /// When true, a positive item quantity lets supporting strategies stop adding rows once a
    /// candidate holds the quantity. Other strategies still fill the work area; the winner is
    /// trimmed to the quantity. Off by default, so ordinary fills are unchanged.
    /// </summary>
    internal bool StopAtQuantity { get; init; }

    /// <summary>
    /// When true (the default), the pairs phase also tiles each pair grid with whole pairs only
    /// and refills the strip it leaves (<see cref="PairFiller.WholePairGrids"/>). A caller that
    /// crops the fill to another shape turns it off: that layout fills the box but is less
    /// regular, so fewer of its parts survive the crop.
    /// </summary>
    internal bool WholePairGrids { get; init; } = true;

    /// <summary>
    /// Outline overlap verdicts this fill shares with the caller's other fills of the same part
    /// (<see cref="OutlineOverlapMemo"/>); null, the default, keeps the fill to itself.
    /// </summary>
    internal OutlineOverlapMemo OverlapMemo { get; init; }

    public virtual List<double> BuildAngles(
        NestItem item,
        ClassificationResult classification,
        Box workArea
    ) =>
        policy.UsesAngleBuilder
            ? angleBuilder.Build(item, classification, workArea)
            : policy.BuildFixedAngles(item, classification);

    internal bool IsBetterFill(List<Part> candidate, List<Part> current, Box workArea) =>
        Comparer.IsBetter(candidate, current, workArea);

    /// <summary>A strip layout's single-area work runs here, never on the strip filler itself.</summary>
    private PlateFiller CreateInnerFiller() => new(Plate, policy);

    private string BuildProgressSummary()
    {
        if (PhaseResults.Count == 0)
            return null;

        var parts = new List<string>(PhaseResults.Count);
        foreach (var result in PhaseResults)
            parts.Add($"{result.Phase.ShortName()}: {result.PartCount}");

        return string.Join(" | ", parts);
    }

    public virtual List<Part> Fill(
        NestItem item,
        Box workArea,
        IProgress<NestProgress> progress,
        CancellationToken token
    )
    {
        if (layout == PlateLayout.Strips)
            return CreateInnerFiller().Fill(item, workArea, progress, token);

        PhaseResults.Clear();
        AngleResults.Clear();

        // Replace the item's Drawing with a canonical copy for the duration of this fill.
        // All internal methods see canonical geometry; this wrapper un-canonicalizes the final result.
        var originalDrawing = item.Drawing;
        var canonicalItem = new NestItem
        {
            Drawing = CanonicalFrame.AsCanonicalCopy(item.Drawing),
            Quantity = item.Quantity,
            Priority = item.Priority,
            RotationStart = item.RotationStart,
            RotationEnd = item.RotationEnd,
            StepAngle = item.StepAngle,
        };

        // Fast path for qty 1-2.
        if (canonicalItem.Quantity > 0 && canonicalItem.Quantity <= 2)
        {
            var fast = TryFillSmallQuantity(canonicalItem, workArea);
            if (fast != null && fast.Count >= canonicalItem.Quantity)
            {
                Debug.WriteLine(
                    $"[Fill] Fast path: placed {fast.Count} parts for qty={canonicalItem.Quantity}"
                );
                WinnerPhase = NestPhase.Pairs;
                fast = RebindAndUnCanonicalize(fast, originalDrawing);
                NestProgressReporter.Report(
                    progress,
                    new ProgressReport
                    {
                        Phase = WinnerPhase,
                        PlateNumber = PlateNumber,
                        Parts = fast,
                        WorkArea = workArea,
                        Description = $"Fast path: {fast.Count} parts",
                        IsOverallBest = true,
                    }
                );
                return fast;
            }
        }

        // A remnant fill of round parts lays a quantity across the whole side the remnant runs
        // along (a disc's stripes may run either way) and trims it disc by disc, since equal
        // discs never interlock. Every other fill keeps its proportional shrink and pair trim.
        var roundRemnant =
            policy.KeepsRemnant
            && PartClassifier.Classify(canonicalItem.Drawing).Type == PartType.Circle;
        var keepsPairs = !roundRemnant;

        var effectiveWorkArea = workArea;
        if (canonicalItem.Quantity > 0)
        {
            effectiveWorkArea = ShrinkWorkArea(
                canonicalItem,
                workArea,
                Plate.PartSpacing,
                roundRemnant ? TrimAxis : null
            );
            if (effectiveWorkArea != workArea)
                Debug.WriteLine(
                    $"[Fill] Low-qty shrink: {canonicalItem.Quantity} requested, "
                        + $"from {workArea.Width:F1}x{workArea.Length:F1} "
                        + $"to {effectiveWorkArea.Width:F1}x{effectiveWorkArea.Length:F1}"
                );
        }

        var best = RunFillPipeline(
            canonicalItem,
            originalDrawing,
            effectiveWorkArea,
            keepsPairs,
            progress,
            token
        );

        if (
            canonicalItem.Quantity > 0
            && best.Count < canonicalItem.Quantity
            && effectiveWorkArea != workArea
        )
        {
            Debug.WriteLine(
                $"[Fill] Low-qty fallback: got {best.Count}, need {canonicalItem.Quantity}, retrying full area"
            );
            PhaseResults.Clear();
            AngleResults.Clear();
            best = RunFillPipeline(
                canonicalItem,
                originalDrawing,
                workArea,
                keepsPairs,
                progress,
                token
            );
        }

        if (canonicalItem.Quantity > 0 && best.Count > canonicalItem.Quantity)
        {
            best = ShrinkFiller.TrimToCount(best, canonicalItem.Quantity, TrimAxis, keepsPairs);
            if (policy.KeepsRemnant && !roundRemnant)
                best = RepackRemnantEnd(best, canonicalItem, workArea, keepsPairs, token);
        }

        best = RebindAndUnCanonicalize(best, originalDrawing);

        NestProgressReporter.Report(
            progress,
            new ProgressReport
            {
                Phase = WinnerPhase,
                PlateNumber = PlateNumber,
                Parts = best,
                WorkArea = workArea,
                Description = BuildProgressSummary(),
                IsOverallBest = true,
            }
        );

        return best;
    }

    /// <summary>How many column (or row) boundaries a remnant fill steps back past to repack its end.</summary>
    private const int MaxRemnantEndSteps = 8;

    /// <summary>The most parts one step of a remnant fill's end repack packs.</summary>
    private const int MaxRemnantEndStepParts = 200;

    /// <summary>The most parts a remnant fill's end repack packs over all its steps.</summary>
    private const int MaxRemnantEndParts = 500;

    /// <summary>
    /// A remnant fill's layout is ranked untrimmed and then trimmed to the quantity along
    /// <see cref="TrimAxis"/>, so its last column (or row) is often a partial one in the
    /// orientation that filled the whole area best. This steps back past the outermost column
    /// boundaries, keeping the columns below each (whole pairs, as the trim does) and packing the
    /// rest of the quantity around them as boxes at 0 or 90 degrees (<see cref="LeftoverPacker"/>,
    /// clamp keep-outs occupied, inside <paramref name="workArea"/>), down to packing the whole
    /// quantity. A repacked layout must place every part, span less along the axis and end sooner
    /// than <paramref name="trimmed"/>; the policy's ranking picks among them. Otherwise
    /// <paramref name="trimmed"/> is returned as is.
    /// </summary>
    private List<Part> RepackRemnantEnd(
        List<Part> trimmed,
        NestItem item,
        Box workArea,
        bool keepsPairs,
        CancellationToken token
    )
    {
        var quantity = item.Quantity;
        if (trimmed.Count != quantity)
            return trimmed;

        var columns = TrimAxis == ShrinkAxis.Width;
        double Low(Part part) => columns ? part.BoundingBox.Left : part.BoundingBox.Bottom;
        double High(Part part) => columns ? part.BoundingBox.Right : part.BoundingBox.Top;
        double Extent(List<Part> parts) =>
            parts.Count == 0 ? 0 : parts.Max(High) - parts.Min(Low);

        // The ends of the kept columns, outermost first; the outermost is the trimmed layout's own.
        var levels = new List<double>();
        foreach (var high in trimmed.Select(High).OrderByDescending(value => value))
        {
            if (levels.Count == 0 || high < levels[^1] - Tolerance.Epsilon)
                levels.Add(high);
        }

        var keepOuts = InteractiveClamps.ClearanceRectangles(Plate);
        var trimmedExtent = Extent(trimmed);
        var trimmedEnd = trimmed.Max(High);
        var best = trimmed;
        var bestExtent = trimmedExtent;
        var repacked = 0;
        for (var i = 1; i <= levels.Count && i <= MaxRemnantEndSteps; i++)
        {
            if (token.IsCancellationRequested)
                break;

            // Past the innermost level the whole quantity is packed.
            var keep = i < levels.Count
                ? trimmed.Count(part => High(part) <= levels[i] + Tolerance.Epsilon)
                : 0;
            var rest = quantity - keep;
            if (rest > MaxRemnantEndStepParts)
                break;

            var head = keep > 0
                ? ShrinkFiller.TrimToCount(trimmed, keep, TrimAxis, keepsPairs)
                : new List<Part>();
            // Packing only adds to the columns kept, so they bound the extent from below.
            if (Extent(head) >= bestExtent - Tolerance.Epsilon)
                continue;
            repacked += rest;
            if (repacked > MaxRemnantEndParts)
                break;

            var obstacles = MergedRuns(head, Plate.PartSpacing, TrimAxis);
            obstacles.AddRange(keepOuts);
            var packed = LeftoverPacker.Pack(
                workArea,
                Plate.PartSpacing,
                Array.Empty<Part>(),
                new[] { item.WithQuantity(quantity - head.Count) },
                obstacles,
                PackArea,
                null,
                token
            );
            if (head.Count + packed.Count != quantity)
                continue;

            var candidate = head.Concat(packed).ToList();
            var extent = Extent(candidate);
            if (
                extent < trimmedExtent - Tolerance.Epsilon
                // Past a clamp keep-out a pack can span less yet end farther out.
                && candidate.Max(High) < trimmedEnd - Tolerance.Epsilon
                && Comparer.IsBetter(candidate, best, workArea)
            )
            {
                best = candidate;
                bestExtent = extent;
            }
        }

        if (!ReferenceEquals(best, trimmed))
            Debug.WriteLine(
                $"[Fill] Remnant end repack: {TrimAxis} extent {trimmedExtent:F2} -> {bestExtent:F2}"
            );

        return best;
    }

    /// <summary>
    /// The parts' bounding boxes grown by <paramref name="spacing"/>, as the leftover packer reads
    /// them, with the boxes of each column (rows when <paramref name="axis"/> is
    /// <see cref="ShrinkAxis.Length"/>) that overlap or touch joined into one. The union covers the
    /// same room, while a remnant search over a big fill sees one box per column instead of one
    /// per part.
    /// </summary>
    private static List<Box> MergedRuns(List<Part> parts, double spacing, ShrinkAxis axis)
    {
        var columns = axis == ShrinkAxis.Width;
        double Low(Box box) => columns ? box.Left : box.Bottom;
        double High(Box box) => columns ? box.Right : box.Top;
        double RunLow(Box box) => columns ? box.Bottom : box.Left;
        double RunHigh(Box box) => columns ? box.Top : box.Right;

        var boxes = parts
            .Select(part => part.BoundingBox.Offset(spacing))
            .OrderBy(Low)
            .ThenBy(High)
            .ThenBy(RunLow)
            .ToList();
        var merged = new List<Box>();
        var i = 0;
        while (i < boxes.Count)
        {
            // One column: the same edges across it, within tolerance.
            var j = i + 1;
            while (
                j < boxes.Count
                && Low(boxes[j]).IsEqualTo(Low(boxes[i]))
                && High(boxes[j]).IsEqualTo(High(boxes[i]))
            )
                j++;

            var column = boxes.GetRange(i, j - i).OrderBy(RunLow).ToList();
            var low = column.Min(Low);
            var high = column.Max(High);
            var runLow = RunLow(column[0]);
            var runHigh = RunHigh(column[0]);
            foreach (var box in column.Skip(1))
            {
                if (RunLow(box) <= runHigh + Tolerance.Epsilon)
                {
                    runHigh = System.Math.Max(runHigh, RunHigh(box));
                    continue;
                }

                merged.Add(Span(low, high, runLow, runHigh));
                runLow = RunLow(box);
                runHigh = RunHigh(box);
            }

            merged.Add(Span(low, high, runLow, runHigh));
            i = j;
        }

        return merged;

        Box Span(double low, double high, double runLow, double runHigh) =>
            columns
                ? new Box(low, runLow, high - low, runHigh - runLow)
                : new Box(runLow, low, runHigh - runLow, high - low);
    }

    /// <summary>
    /// Single exit point for canonical -> source frame conversion. Rebinds every Part to the
    /// original Drawing (so consumers see the user's drawing identity, not the transient canonical copy)
    /// and composes the canonical angle onto each Part's rotation via CanonicalFrame.RebindToOriginal.
    /// </summary>
    private static List<Part> RebindAndUnCanonicalize(List<Part> parts, Drawing original) =>
        CanonicalFrame.RebindToOriginal(parts, original);

    /// <summary>
    /// Fast path for qty 1-2: place a single part or a best-fit pair
    /// without running the full strategy pipeline.
    /// </summary>
    private List<Part> TryFillSmallQuantity(NestItem item, Box workArea)
    {
        if (item.Quantity == 1)
            return TryPlaceSingle(item.Drawing, workArea);

        if (item.Quantity == 2)
            return TryPlaceBestFitPair(item.Drawing, workArea);

        return null;
    }

    private static List<Part> TryPlaceSingle(Drawing drawing, Box workArea)
    {
        var part = Part.CreateAtOrigin(drawing);
        if (
            part.BoundingBox.Width > workArea.Width + Tolerance.Epsilon
            || part.BoundingBox.Length > workArea.Length + Tolerance.Epsilon
        )
            return null;

        part.Offset(workArea.Location - part.BoundingBox.Location);
        return new List<Part> { part };
    }

    private List<Part> TryPlaceBestFitPair(Drawing drawing, Box workArea)
    {
        var bestFits = BestFitCache.GetOrCompute(
            drawing,
            Plate.Size.Length,
            Plate.Size.Width,
            Plate.PartSpacing
        );

        // Build pair candidates with a canonical drawing so their geometry matches
        // the coordinate frame of the cached fit results.
        var canonicalDrawing = CanonicalFrame.AsCanonicalCopy(drawing);

        List<Part> bestPlacement = null;

        foreach (var fit in bestFits)
        {
            if (!fit.Keep)
                continue;

            // Skip pairs that can't possibly fit the work area in either orientation.
            if (
                fit.ShortestSide
                > System.Math.Min(workArea.Width, workArea.Length) + Tolerance.Epsilon
            )
                continue;
            if (
                fit.LongestSide
                > System.Math.Max(workArea.Width, workArea.Length) + Tolerance.Epsilon
            )
                continue;

            var landscape = fit.BuildParts(canonicalDrawing);
            var portrait = RotatePair90(landscape);

            var lFits = TryOffsetToWorkArea(landscape, workArea);
            var pFits = TryOffsetToWorkArea(portrait, workArea);

            // Pick the better orientation for this pair.
            List<Part> candidate = null;
            if (lFits && pFits)
                candidate = IsBetterFill(portrait, landscape, workArea) ? portrait : landscape;
            else if (lFits)
                candidate = landscape;
            else if (pFits)
                candidate = portrait;

            if (candidate == null)
                continue;

            if (bestPlacement == null || IsBetterFill(candidate, bestPlacement, workArea))
                bestPlacement = candidate;
        }

        // Parts are returned in canonical frame, bound to the canonical drawing.
        // The outer Fill wrapper rebinds to `drawing` and composes sourceAngle onto rotation.
        return bestPlacement;
    }

    private static List<Part> RotatePair90(List<Part> parts)
    {
        var rotated = new List<Part>(parts.Count);
        foreach (var part in parts)
            rotated.Add((Part)part.Clone());

        var bbox = ((IEnumerable<IBoundable>)rotated).GetBoundingBox();
        var center = bbox.Center;

        foreach (var part in rotated)
            part.Rotate(-Angle.HalfPI, center);

        var newBbox = ((IEnumerable<IBoundable>)rotated).GetBoundingBox();
        var offset = new Vector(-newBbox.Left, -newBbox.Bottom);
        foreach (var part in rotated)
        {
            part.Offset(offset);
            part.UpdateBounds();
        }

        return rotated;
    }

    private static bool TryOffsetToWorkArea(List<Part> parts, Box workArea)
    {
        var bbox = ((IEnumerable<IBoundable>)parts).GetBoundingBox();
        if (
            bbox.Width > workArea.Width + Tolerance.Epsilon
            || bbox.Length > workArea.Length + Tolerance.Epsilon
        )
            return false;

        var offset = workArea.Location - bbox.Location;
        foreach (var part in parts)
        {
            part.Offset(offset);
            part.UpdateBounds();
        }
        return true;
    }

    /// <summary>
    /// Shrinks the work area when the requested quantity is much less than the plate capacity:
    /// both dimensions proportionally, or only <paramref name="onlyAxis"/> when given, so the
    /// parts can still span the whole other side.
    /// </summary>
    private static Box ShrinkWorkArea(
        NestItem item,
        Box workArea,
        double spacing,
        ShrinkAxis? onlyAxis
    )
    {
        var bbox = item.Drawing.Program.BoundingBox();
        if (bbox.Width <= 0 || bbox.Length <= 0)
            return workArea;

        var bin = new Bin { Size = new Size(workArea.Width, workArea.Length) };
        var packItem = new Item
        {
            Size = new Size(bbox.Width + spacing, bbox.Length + spacing),
        };
        var packer = new FillBestFit(bin);
        packer.Fill(packItem);
        var fullCount = bin.Items.Count;

        if (fullCount <= 0 || fullCount <= item.Quantity)
            return workArea;

        // Scale both dimensions by sqrt(ratio) so the area shrinks proportionally, or only
        // onlyAxis by ratio. 2x margin gives strategies room to optimize.
        var ratio = (double)item.Quantity / fullCount;
        var newWidth = workArea.Width;
        var newLength = workArea.Length;
        if (onlyAxis == null)
        {
            var scale = System.Math.Sqrt(ratio) * 2.0;
            newWidth *= scale;
            newLength *= scale;
        }
        else if (onlyAxis == ShrinkAxis.Width)
            newLength *= ratio * 2.0; // Width trims X, a box's Length
        else
            newWidth *= ratio * 2.0;

        // Ensure at least one part fits.
        var minWidth = bbox.Width + spacing * 2;
        var minLength = bbox.Length + spacing * 2;
        newWidth = System.Math.Max(newWidth, minWidth);
        newLength = System.Math.Max(newLength, minLength);

        // Clamp to original dimensions.
        newWidth = System.Math.Min(newWidth, workArea.Width);
        newLength = System.Math.Min(newLength, workArea.Length);

        if (newWidth >= workArea.Width && newLength >= workArea.Length)
            return workArea;

        return new Box(workArea.X, workArea.Y, newLength, newWidth);
    }

    private List<Part> RunFillPipeline(
        NestItem item,
        Drawing originalDrawing,
        Box workArea,
        bool keepsPairs,
        IProgress<NestProgress> progress,
        CancellationToken token
    )
    {
        var context = new FillContext
        {
            Item = item,
            OriginalDrawing = originalDrawing,
            WorkArea = workArea,
            Plate = Plate,
            PlateNumber = PlateNumber,
            Token = token,
            Progress = progress,
            // A remnant ranking judges round parts' layouts as they will be trimmed to the
            // quantity. Other shapes keep the untrimmed ranking, where a quantity would favor
            // sparse layouts (a tilted bar spans less but blocks the next item).
            Policy = new FillPolicy(
                policy.CreateComparer(keepsPairs ? 0 : item.Quantity, keepsPairs),
                PreferredDirection
            ),
            MaxQuantity = StopAtQuantity ? System.Math.Max(0, item.Quantity) : 0,
            WholePairGrids = WholePairGrids,
            OverlapMemo = OverlapMemo,
        };
        RunPipeline(context);

        AngleResults.AddRange(context.AngleResults);
        WinnerPhase = context.WinnerPhase;

        return context.CurrentBest ?? new List<Part>();
    }

    public virtual List<Part> Fill(
        List<Part> groupParts,
        Box workArea,
        IProgress<NestProgress> progress,
        CancellationToken token
    )
    {
        if (layout == PlateLayout.Strips)
            return CreateInnerFiller().Fill(groupParts, workArea, progress, token);

        if (groupParts == null || groupParts.Count == 0)
            return new List<Part>();

        // Single part: delegate to the strategy pipeline.
        if (groupParts.Count == 1)
        {
            var nestItem = new NestItem { Drawing = groupParts[0].BaseDrawing };
            return Fill(nestItem, workArea, progress, token);
        }

        // Multi-part group: linear pattern fill only.
        PhaseResults.Clear();
        var engine = new FillLinear(workArea, Plate.PartSpacing) { Label = "GroupPattern" };
        var angles = RotationAnalysis.FindHullEdgeAngles(groupParts);
        var best = FillHelpers.FillPattern(engine, groupParts, angles, workArea, Comparer);
        PhaseResults.Add(new PhaseResult(NestPhase.Linear, best?.Count ?? 0, 0));

        Debug.WriteLine(
            $"[Fill(groupParts,Box)] Linear pattern: {best?.Count ?? 0} parts | WorkArea: {workArea.Width:F1}x{workArea.Length:F1}"
        );

        NestProgressReporter.Report(
            progress,
            new ProgressReport
            {
                Phase = NestPhase.Linear,
                PlateNumber = PlateNumber,
                Parts = best,
                WorkArea = workArea,
                Description = BuildProgressSummary(),
                IsOverallBest = true,
            }
        );

        return best ?? new List<Part>();
    }

    public virtual List<Part> PackArea(
        Box box,
        List<NestItem> items,
        IProgress<NestProgress> progress,
        CancellationToken token
    )
    {
        if (layout == PlateLayout.Strips)
            return CreateInnerFiller().PackArea(box, items, progress, token);

        return AreaPacker.Pack(box, items, Plate.PartSpacing, Comparer, token, Plate.WorkArea());
    }

    public virtual List<Part> Nest(
        List<NestItem> items,
        IProgress<NestProgress> progress,
        CancellationToken token
    )
    {
        if (layout == PlateLayout.Strips)
            return NestStrips(items, progress, token);

        return PlateFillOrchestrator.Nest(
            Plate,
            items,
            Comparer,
            (item, workArea, sink, cancellation) => Fill(item, workArea, sink, cancellation),
            (workArea, packItems, sink, cancellation) =>
                PackArea(workArea, packItems, sink, cancellation),
            progress,
            token
        );
    }

    private List<Part> NestStrips(
        List<NestItem> items,
        IProgress<NestProgress> progress,
        CancellationToken token
    )
    {
        if (items == null || items.Count == 0)
            return new List<Part>();

        var workArea = Plate.WorkArea();
        // Clamp keep-outs (zones grown by the clamp clearance) are occupied space for the
        // strips, the settle and the pack remnant alike, as in the Lattice orchestration.
        var clampKeepOuts = InteractiveClamps.ClearanceRectangles(Plate);
        var fillItems = items
            .Where(item => item.Quantity != 1)
            .OrderByDescending(item => item.Priority)
            .ThenByDescending(item => item.Drawing.Area)
            .ToList();
        var packItems = items.Where(item => item.Quantity == 1).ToList();
        var allParts = new List<Part>();

        if (fillItems.Count > 0)
        {
            // Each strip gets fresh remnant fillers: they run in parallel and carry no
            // PlateNumber or learned angles.
            Func<NestItem, Box, List<Part>> heightFillFunc = (item, box) =>
            {
                var inner = new PlateFiller(Plate, PlateFillPolicy.HorizontalRemnant);
                return inner.Fill(item, box, progress, token);
            };
            Func<NestItem, Box, List<Part>> widthFillFunc = (item, box) =>
            {
                var inner = new PlateFiller(Plate, PlateFillPolicy.VerticalRemnant);
                return inner.Fill(item, box, progress, token);
            };

            var shrinkResult = IterativeShrinkFiller.Fill(
                fillItems,
                workArea,
                heightFillFunc,
                Plate.PartSpacing,
                token,
                progress,
                PlateNumber,
                widthFillFunc,
                clampKeepOuts
            );

            allParts.AddRange(shrinkResult.Parts);
            if (clampKeepOuts.Count > 0)
                Compactor.Settle(allParts, Plate, workArea);
            else
                Compactor.Settle(allParts, workArea, Plate.PartSpacing);
            packItems.AddRange(shrinkResult.Leftovers);
        }

        packItems = packItems.Where(item => item.Quantity > 0).ToList();
        if (packItems.Count > 0)
            allParts.AddRange(PackLeftovers(workArea, allParts, packItems, clampKeepOuts, progress, token));

        foreach (var item in items)
        {
            if (item.Quantity <= 0)
                continue;

            var placed = allParts.Count(part => ReferenceEquals(part.BaseDrawing, item.Drawing));
            item.Quantity = System.Math.Max(0, item.Quantity - placed);
        }

        return allParts;
    }

    /// <summary>
    /// The Strip layout's pack step: <paramref name="packItems"/> go to the remnants
    /// <paramref name="placed"/> and the clamp keep-outs leave, first to last, through
    /// <see cref="LeftoverPacker"/>. Returns the packed parts; quantities are the caller's to deduct.
    /// </summary>
    internal List<Part> PackLeftovers(
        Box workArea,
        List<Part> placed,
        List<NestItem> packItems,
        IReadOnlyList<Box> clampKeepOuts,
        IProgress<NestProgress> progress,
        CancellationToken token
    ) =>
        LeftoverPacker.Pack(
            workArea,
            Plate.PartSpacing,
            placed,
            packItems,
            clampKeepOuts,
            PackArea,
            progress,
            token
        );

    private void RunPipeline(FillContext context)
    {
        var classification = PartClassifier.Classify(context.Item.Drawing);
        context.PartType = classification.Type;
        context.SharedState["BestRotation"] = classification.PrimaryAngle;
        context.SharedState["Classification"] = classification;

        var angles = BuildAngles(context.Item, classification, context.WorkArea);
        context.SharedState["AngleCandidates"] = angles;

        ReportProvisional(context);

        try
        {
            foreach (var strategy in FillStrategyRegistry.Strategies)
            {
                context.Token.ThrowIfCancellationRequested();
                context.ActivePhase = strategy.Phase;

                var stopwatch = Stopwatch.StartNew();
                var result = strategy.Fill(context);
                stopwatch.Stop();

                var phaseResult = new PhaseResult(
                    strategy.Phase,
                    result?.Count ?? 0,
                    stopwatch.ElapsedMilliseconds
                );
                context.PhaseResults.Add(phaseResult);

                // Keep filler PhaseResults in sync so BuildProgressSummary() works
                // during progress reporting.
                PhaseResults.Add(phaseResult);

                // FillContext.ReportProgress updates CurrentBest during the
                // strategy's angle sweep. This catches strategies that return a
                // result without reporting it (e.g. RectBestFit).
                var improved = context.Policy.Comparer.IsBetter(
                    result,
                    context.CurrentBest,
                    context.WorkArea
                );
                if (improved)
                {
                    context.CurrentBest = result;
                    context.CurrentBestScore = FillScore.Compute(result, context.WorkArea);
                    context.WinnerPhase = strategy.Phase;
                }

                if (
                    improved
                    && context.CurrentBest != null
                    && context.CurrentBest.Count > 0
                    && !context.ProvisionalLeads(context.CurrentBest)
                )
                {
                    NestProgressReporter.Report(
                        context.Progress,
                        new ProgressReport
                        {
                            Phase = context.WinnerPhase,
                            PlateNumber = PlateNumber,
                            Parts = context.ToOriginalFrame(context.CurrentBest),
                            WorkArea = context.WorkArea,
                            Description = BuildProgressSummary(),
                            IsOverallBest = true,
                        }
                    );
                }
            }

            RefineEndRow(context);
        }
        catch (OperationCanceledException)
        {
            Debug.WriteLine("[RunPipeline] Canceled, returning current best");
            if (context.ProvisionalLeads(context.CurrentBest))
            {
                context.CurrentBest = context.Provisional;
                context.CurrentBestScore = FillScore.Compute(context.Provisional, context.WorkArea);
                context.WinnerPhase = NestPhase.RectBestFit;
            }
        }

        angleBuilder.RecordProductive(context.AngleResults);
    }

    /// <summary>
    /// Gives the winning layout's outermost row a chance to make room for more parts at its end
    /// (<see cref="EndRowRefiller"/>); the policy's comparer must prefer the result.
    /// </summary>
    private void RefineEndRow(FillContext context)
    {
        var current = context.CurrentBest;
        if (current == null || current.Count < 2)
            return;

        var stopwatch = Stopwatch.StartNew();
        var refined = EndRowRefiller.Improve(
            current,
            context.WorkArea,
            Plate.PartSpacing,
            context.Policy.Comparer,
            context.MaxQuantity,
            context.Token
        );
        stopwatch.Stop();
        Debug.WriteLine(
            $"[RunPipeline] End-row refill: {current.Count} -> {refined.Count} in {stopwatch.ElapsedMilliseconds}ms"
        );

        if (ReferenceEquals(refined, current))
            return;

        context.CurrentBest = refined;
        context.CurrentBestScore = FillScore.Compute(refined, context.WorkArea);
        NestProgressReporter.Report(
            context.Progress,
            new ProgressReport
            {
                Phase = context.WinnerPhase,
                PlateNumber = PlateNumber,
                Parts = context.ToOriginalFrame(refined),
                WorkArea = context.WorkArea,
                Description = BuildProgressSummary(),
                IsOverallBest = true,
            }
        );
    }

    /// <summary>
    /// Shows the box-packing layout before best-fit pairs, whose first computation for a drawing
    /// can take a long time, so the user can accept a usable layout at once. Only offered when the
    /// RectBestFit strategy is active, so the pipeline still computes it and a completed fill
    /// returns exactly what it would without the preview.
    /// </summary>
    private void ReportProvisional(FillContext context)
    {
        if (context.Token.IsCancellationRequested)
            return;
        if (!FillStrategyRegistry.Strategies.Any(s => s is RectBestFitStrategy))
            return;

        var parts = RectBestFitStrategy.GetOrCompute(context);
        if (parts == null || parts.Count == 0)
            return;

        context.Provisional = parts;
        NestProgressReporter.Report(
            context.Progress,
            new ProgressReport
            {
                Phase = NestPhase.RectBestFit,
                PlateNumber = PlateNumber,
                Parts = context.ToOriginalFrame(parts),
                WorkArea = context.WorkArea,
                Description = $"Quick box layout: {parts.Count} parts",
                IsOverallBest = true,
            }
        );
    }
}
