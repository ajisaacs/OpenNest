using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using OpenNest.Engine.BestFit;
using OpenNest.Engine.Strategies;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.Fill
{
    /// <summary>
    /// Fills the leftover L-shaped area (top strip + right strip) around a pair grid
    /// with the same drawing. Each strip is tried with single parts at 0 and 90 degrees and,
    /// when a plate and best-fit pairs are given, with rows of pairs as the Row and Column
    /// strategies lay them: a narrow strip can hold twice as many parts as pairs.
    /// </summary>
    public class PairRemnantFiller
    {
        private readonly double partSpacing;
        private readonly IFillComparer comparer;
        private readonly Plate plate;

        /// <summary>
        /// Pair fills of a strip by strip size, normalized to the origin. Per filler, because
        /// they depend on the best-fit list it fills from.
        /// </summary>
        private readonly ConcurrentDictionary<(double Width, double Length, bool Complete), List<Part>> pairStrips =
            new();

        /// <summary>Pairs tried when tiling a strip with one pair as a grid.</summary>
        private const int MaxGridCandidates = 50;

        /// <summary>Grid candidates tried in a row without improvement before giving up.</summary>
        private const int GridStaleLimit = 10;

        /// <summary>
        /// How many of a strip's densest grids <see cref="GridEndInserter"/> completes. Each
        /// completion slides copies against every part of the grid, so more grids cost much more:
        /// on a 60 x 120 sheet of small parts, three took the fill 23% longer.
        /// </summary>
        private const int MaxCompletedGrids = 1;

        private readonly ConcurrentDictionary<Drawing, double> minimumWidths =
            new(ReferenceEqualityComparer.Instance);

        public PairRemnantFiller(double partSpacing, IFillComparer comparer)
        {
            this.partSpacing = partSpacing;
            this.comparer = comparer;
        }

        public PairRemnantFiller(Plate plate, IFillComparer comparer)
            : this(plate.PartSpacing, comparer)
        {
            this.plate = plate;
        }

        /// <summary>
        /// The fill pipeline's stripe convergences, shared with the strips' stripe fills: a strip
        /// along a full side of the work area converges the same spans as the Row strategy and
        /// as every other such strip. Null converges each strip on its own.
        /// </summary>
        internal StripeConvergenceCache StripeConvergence { get; set; }

        public int EstimateUpperBound(
            List<Part> gridParts,
            Box workArea,
            double maxUtilization,
            double partArea
        )
        {
            var gridBox = ((IEnumerable<IBoundable>)gridParts).GetBoundingBox();

            // L-shaped remnant: top strip (full width) + right strip (grid height only)
            var topHeight = System.Math.Max(0, workArea.Top - gridBox.Top);
            var rightWidth = System.Math.Max(0, workArea.Right - gridBox.Right);

            var topArea = workArea.Length * topHeight;
            var rightArea = rightWidth * System.Math.Min(gridBox.Top - workArea.Y, workArea.Width);
            var remnantArea = topArea + rightArea;

            return (int)(remnantArea * maxUtilization / partArea) + 1;
        }

        public List<Part> Fill(
            List<Part> gridParts,
            Drawing drawing,
            Box workArea,
            CancellationToken token,
            List<BestFitResult> bestFits = null,
            int combinedToBeat = 0
        )
        {
            var gridBox = ((IEnumerable<IBoundable>)gridParts).GetBoundingBox();
            var partBox = drawing.Program.BoundingBox();
            var minDim = System.Math.Min(partBox.Width, partBox.Length) + 2 * partSpacing;

            // With pairs to tile, a strip narrower than the part's bounding box can still hold
            // it turned, as a gusset turned 45 degrees fits beside a column of gusset pairs.
            if (bestFits != null && plate != null)
                minDim = System.Math.Min(minDim, MinimumWidth(drawing));

            List<Part> bestRemnant = null;

            void Consider(List<Part> parts)
            {
                if (parts != null && parts.Count > (bestRemnant?.Count ?? 0))
                    bestRemnant = parts;
            }

            // Try top remnant (full width, above grid)
            var topY = gridBox.Top + partSpacing;
            var topLength = workArea.Top - topY;
            var hasTop = topLength >= minDim;
            List<Part> top = null;
            if (hasTop)
            {
                top = FillRemnantBox(drawing, new Box(workArea.X, topY, workArea.Length, topLength), bestFits, token);
                Consider(top);
            }

            // Try right remnant (full height, right of grid)
            var rightX = gridBox.Right + partSpacing;
            var rightWidth = workArea.Right - rightX;
            var hasRight = rightWidth >= minDim;
            List<Part> right = null;
            if (hasRight)
            {
                right = FillRemnantBox(drawing, new Box(rightX, workArea.Y, rightWidth, workArea.Width), bestFits, token);
                Consider(right);
            }

            // With both strips open, the L can hold both: one strip at full span and the other
            // cut short at the grid's edge. A grid of whole pairs that leaves a strip above it and
            // a column beside it holds parts in each, which neither strip alone places (N26-2H6).
            // Each combination replaces the best only by placing more, and is filled only when it
            // could also place more than combinedToBeat: the short strip holds no more than the
            // full one it is cut from, nor more than its area allows.
            if (hasTop && hasRight)
            {
                var gridHeight = gridBox.Top - workArea.Y;
                if (top != null && gridHeight >= minDim)
                {
                    Consider(Combine(top, () => FillRemnantBox(drawing,
                        new Box(rightX, workArea.Y, rightWidth, gridHeight), bestFits, token, complete: false),
                        ShortBound(right, rightWidth * gridHeight, drawing.Area),
                        System.Math.Max(bestRemnant?.Count ?? 0, combinedToBeat)));
                }

                var gridWidth = gridBox.Right - workArea.X;
                if (right != null && gridWidth >= minDim)
                {
                    Consider(Combine(right, () => FillRemnantBox(drawing,
                        new Box(workArea.X, topY, gridWidth, topLength), bestFits, token, complete: false),
                        ShortBound(top, gridWidth * topLength, drawing.Area),
                        System.Math.Max(bestRemnant?.Count ?? 0, combinedToBeat)));
                }
            }

            return bestRemnant;
        }

        /// <summary>
        /// The most parts a strip cut short can be expected to hold: no more than the full strip
        /// held, and no more than its area allows.
        /// </summary>
        private static int ShortBound(List<Part> full, double shortArea, double partArea)
        {
            var bound = full?.Count ?? 0;
            return partArea > 0 ? System.Math.Min(bound, (int)(shortArea / partArea)) : bound;
        }

        /// <summary>
        /// <paramref name="full"/> with the short strip's parts added, or null when the short
        /// strip's <paramref name="shortBound"/> cannot lift the total above
        /// <paramref name="toBeat"/>, or it holds none.
        /// </summary>
        private static List<Part> Combine(
            List<Part> full,
            System.Func<List<Part>> fillShort,
            int shortBound,
            int toBeat)
        {
            if (full.Count + shortBound <= toBeat)
                return null;

            var shortParts = fillShort();
            if (shortParts == null || shortParts.Count == 0)
                return null;

            var total = new List<Part>(full.Count + shortParts.Count);
            total.AddRange(full);
            total.AddRange(shortParts);
            return total;
        }

        private List<Part> FillRemnantBox(
            Drawing drawing,
            Box remnantBox,
            List<BestFitResult> bestFits,
            CancellationToken token,
            bool complete = true
        )
        {
            var singles = FillSingles(drawing, remnantBox, token);
            if (bestFits == null || plate == null)
                return singles;

            // No layout holds more parts than the strip has room for by area.
            var singleCount = singles?.Count ?? 0;
            if (drawing.Area > 0 && singleCount + 1 > remnantBox.Area() / drawing.Area)
                return singles;

            // Pairs replace the singles only when they place more; a tie keeps the singles.
            var pairs = FillPairs(drawing, remnantBox, bestFits, token, complete);
            return pairs != null && pairs.Count > (singles?.Count ?? 0) ? pairs : singles;
        }

        private List<Part> FillSingles(Drawing drawing, Box remnantBox, CancellationToken token)
        {
            var cachedResult = FillResultCache.Get(drawing, remnantBox, partSpacing);
            if (cachedResult != null)
            {
                Debug.WriteLine($"[PairFiller] Remnant CACHE HIT: {cachedResult.Count} parts");
                return cachedResult;
            }

            var filler = new FillLinear(remnantBox, partSpacing) { Label = "Pairs-Remnant" };
            List<Part> parts = null;

            foreach (var angle in new[] { 0.0, Angle.HalfPI })
            {
                token.ThrowIfCancellationRequested();
                var result = FillHelpers.FillWithDirectionPreference(
                    dir => filler.Fill(drawing, angle, dir),
                    null,
                    comparer,
                    remnantBox
                );

                if (result != null && result.Count > (parts?.Count ?? 0))
                    parts = result;
            }

            Debug.WriteLine(
                $"[PairFiller] Remnant: {parts?.Count ?? 0} parts in "
                    + $"{remnantBox.Width:F2}x{remnantBox.Length:F2}"
            );

            if (parts != null && parts.Count > 0)
            {
                FillResultCache.Store(drawing, remnantBox, partSpacing, parts);
                return parts;
            }

            return null;
        }

        /// <summary>
        /// The strip filled with rows of pairs, or null when none fit. Computed once per strip
        /// size: the layout depends only on the size, so it is laid out at the origin and moved.
        /// With <paramref name="complete"/>, the densest pair grid is also completed with
        /// <see cref="GridEndInserter"/>, whose own strips are filled without it.
        /// </summary>
        private List<Part> FillPairs(
            Drawing drawing,
            Box remnantBox,
            List<BestFitResult> bestFits,
            CancellationToken token,
            bool complete
        )
        {
            var key = (
                System.Math.Round(remnantBox.Width, 6),
                System.Math.Round(remnantBox.Length, 6),
                complete
            );
            if (!pairStrips.TryGetValue(key, out var normalized))
            {
                var origin = new Box(0, 0, remnantBox.Length, remnantBox.Width);
                normalized = ComputePairs(drawing, origin, bestFits, token, complete) ?? new List<Part>();
                pairStrips.TryAdd(key, normalized);
            }

            if (normalized.Count == 0)
                return null;

            var offset = remnantBox.Location;
            return normalized.Select(p => p.CloneAtOffset(offset)).ToList();
        }

        /// <summary>
        /// Fills the strip as the Row and Column strategies do: rows of pairs turned so a whole
        /// number of them spans the strip, then singles beyond them.
        /// </summary>
        private List<Part> ComputePairs(
            Drawing drawing,
            Box area,
            List<BestFitResult> bestFits,
            CancellationToken token,
            bool complete
        )
        {
            var context = new FillContext
            {
                Item = new NestItem { Drawing = drawing },
                WorkArea = area,
                Plate = plate,
                Token = token,
                Policy = new FillPolicy(comparer),
            };
            context.SharedState["BestFits"] = bestFits;
            if (StripeConvergence != null)
                context.SharedState[StripeConvergenceCache.SharedStateKey] = StripeConvergence;

            // The stripe filler lays rows along both axes itself; its axis only names it.
            var best = new StripeFiller(context, NestDirection.Horizontal).Fill();

            // A grid replaces the stripes only when it places more; a tie keeps the stripes.
            var grid = TilePairs(drawing, area, bestFits, token, out var denseGrids);
            if (grid != null && grid.Count > (best?.Count ?? 0))
                best = grid;

            // The densest grid may leave slack where a lone part tucks in beside the last pair and
            // a strip beyond that holds more; a completion replaces the best only when it places
            // more. A strip already holding as many parts as its area allows has nothing to gain.
            if (complete && drawing.Area > 0 && (best?.Count ?? 0) + 1 <= area.Area() / drawing.Area)
            {
                foreach (var dense in denseGrids)
                {
                    var completed = GridEndInserter.Complete(dense, area, partSpacing, drawing.Area,
                        best?.Count ?? 0,
                        strip => FillRemnantBox(drawing, strip, bestFits, token, complete: false), token);
                    if (completed != null && completed.Count > (best?.Count ?? 0))
                        best = completed;
                }
            }

            Debug.WriteLine(
                $"[PairFiller] Remnant pairs: {best?.Count ?? 0} parts in "
                    + $"{area.Width:F2}x{area.Length:F2}"
            );
            return best;
        }

        /// <summary>
        /// The strip tiled with one pair as a grid, as <see cref="PairFiller"/> tiles a work area,
        /// trying the pairs whose short side fits the strip. Finds layouts the stripe filler's
        /// turned rows miss, such as gusset pairs at 45 degrees zigzagging up a narrow strip.
        /// </summary>
        private List<Part> TilePairs(
            Drawing drawing,
            Box area,
            List<BestFitResult> bestFits,
            CancellationToken token,
            out List<List<Part>> denseGrids
        )
        {
            var shortSide = System.Math.Min(area.Width, area.Length);
            var candidates = bestFits
                .Where(fit => fit.Keep && fit.ShortestSide <= shortSide + Tolerance.Epsilon)
                .OrderByDescending(fit => EstimateTileCount(fit, area))
                .ThenByDescending(fit => fit.Utilization)
                .Take(MaxGridCandidates);

            var engine = new FillLinear(area, partSpacing) { Label = "Pairs-Remnant" };
            List<Part> best = null;
            var sinceImproved = 0;
            var tiled = new List<(List<Part> Parts, double Density)>();
            foreach (var fit in candidates)
            {
                token.ThrowIfCancellationRequested();
                if (sinceImproved >= GridStaleLimit)
                    break;

                var improved = false;
                var pairParts = fit.BuildParts(drawing);
                foreach (var angle in PairFiller.BuildTilingAngles(fit))
                {
                    var pattern = FillHelpers.BuildRotatedPattern(pairParts, angle);
                    if (pattern.Parts.Count == 0)
                        continue;

                    foreach (var dir in new[] { NestDirection.Horizontal, NestDirection.Vertical })
                    {
                        var parts = engine.Fill(pattern, dir);
                        if (parts == null || parts.Count == 0)
                            continue;

                        if (parts.Count > 1 && drawing.Area > 0)
                            tiled.Add((parts, parts.Count * drawing.Area / parts.GetBoundingBox().Area()));

                        if (!comparer.IsBetter(parts, best, area))
                            continue;

                        best = parts;
                        improved = true;
                    }
                }

                sinceImproved = improved ? 0 : sinceImproved + 1;
            }

            // Stable, so equally dense grids keep the order they were tiled in.
            denseGrids = tiled
                .OrderByDescending(t => t.Density)
                .Select(t => t.Parts)
                .Take(MaxCompletedGrids)
                .ToList();
            return best;
        }

        private int EstimateTileCount(BestFitResult fit, Box area)
        {
            int Count(double pairW, double pairH) =>
                pairW <= 0 || pairH <= 0
                    ? 0
                    : (int)((area.Width + partSpacing) / (pairW + partSpacing))
                        * (int)((area.Length + partSpacing) / (pairH + partSpacing))
                        * 2;

            return System.Math.Max(
                Count(fit.BoundingWidth, fit.BoundingHeight),
                Count(fit.BoundingHeight, fit.BoundingWidth)
            );
        }

        private double MinimumWidth(Drawing drawing) =>
            minimumWidths.GetOrAdd(drawing, RotationAnalysis.MinimumWidth);
    }
}
