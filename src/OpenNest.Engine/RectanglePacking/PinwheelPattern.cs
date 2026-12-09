#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace OpenNest.Engine.RectanglePacking;

/// <summary>
/// First-order non-guillotine ("pinwheel") layouts of one box type in its two turns, a w-by-h
/// box and its h-by-w turn, sizes already grown by the part spacing.
///
/// Two cuts along each axis, xa &lt;= xb and ya &lt;= yb, split the bin into four blocks turning
/// around a center hole [xa, xb] x [ya, yb], which is filled as a fifth block. One chirality puts
/// a wide block bottom-left ([0, xb] x [0, ya]), a tall one bottom-right ([xb, W] x [0, yb]), a
/// wide one top-right ([xa, W] x [yb, H]) and a tall one top-left ([0, xa] x [ya, H]); the other is
/// its mirror (tall bottom-left [0, xa] x [0, yb] and so on). Each block holds the better of the
/// two single-turn grids, anchored at the block's lower-left corner, so every cut is the far edge
/// of a stack of box sides: the cuts are drawn from those stack lengths (nonnegative integer
/// combinations of w and h that fit). Cuts at 0 or equal cuts give plain grids and two-block
/// guillotine layouts, so the best pattern never holds fewer boxes than a plain grid.
///
/// Keep-outs touching a bin edge (machine clamps) shrink the region searched to the clear
/// rectangle inside them; the winning pattern's boxes are then placed onto the sheet, which drops
/// any box an interior keep-out still covers. Deterministic: the enumeration is bounded by a count
/// of pattern evaluations, not a clock, and ties keep the first pattern enumerated.
/// </summary>
internal static class PinwheelPattern
{
    /// <summary>Most pattern evaluations per search (both chiralities, counted twice for the
    /// envelope pass; each is a few table lookups), about 10 ms; past it the search is skipped.
    /// Parts that small next to the sheet already pack well greedily.</summary>
    internal const long EvaluationBudget = 1_000_000;

    /// <summary>Most stack lengths listed per axis before the search gives up.</summary>
    private const int MaxLengths = 4096;

    private const double Eps = MaxRectsSheet.Eps;

    /// <param name="Boxes">Boxes placed on the sheet, with 0 for the first size and 1 for its turn.</param>
    /// <param name="Guillotine">Most boxes (capped at demand) a plain grid or two-block guillotine
    /// layout holds in the same clear region.</param>
    internal sealed record Result(IReadOnlyList<(Rect Box, int Size)> Boxes, int Guillotine);

    /// <summary>
    /// What one bin and box pair allows whatever the demand: the clear region, the cut tables and
    /// the most boxes any pattern and any guillotine pattern hold, uncapped. A capped count is the
    /// uncapped one capped, so a pattern search for any demand starts from here.
    /// </summary>
    internal sealed class Survey
    {
        internal Survey(double x0, double y0, double width, double height, double[] xs, double[] ys,
            (double W, double H)[] sizes, Counts counts, int most, int guillotine)
        {
            (X0, Y0, Width, Height, Xs, Ys, Sizes, Table, Most, Guillotine) =
                (x0, y0, width, height, xs, ys, sizes, counts, most, guillotine);
        }

        public double X0 { get; }
        public double Y0 { get; }
        public double Width { get; }
        public double Height { get; }
        public double[] Xs { get; }
        public double[] Ys { get; }
        public (double W, double H)[] Sizes { get; }
        internal Counts Table { get; }
        public int Most { get; }
        public int Guillotine { get; }

        /// <summary>Pattern evaluations in one pass over every pattern.</summary>
        public long PassCost => Pairs(Xs.Length, Ys.Length);
    }

    /// <summary>
    /// Places the best pinwheel of at most <paramref name="demand"/> boxes onto
    /// <paramref name="sheet"/> (which should hold only keep-outs) and returns it, or returns null,
    /// leaving the sheet possibly part-filled, when it holds no more boxes than a guillotine layout
    /// or the search is over budget. Uncached; engines go through <see cref="PinwheelSearch"/>.
    /// </summary>
    public static Result? Find(
        MaxRectsSheet sheet, (double W, double H) first, (double W, double H) turn, int demand)
    {
        var budget = long.MaxValue;
        if (GridMeets(sheet, first, turn, demand))
            return null;
        return Measure(sheet, first, turn, ref budget) is { } survey ? Build(survey, sheet, demand, ref budget) : null;
    }

    /// <summary>Whether a plain grid of the whole region clear of edge keep-outs already holds the
    /// demand: then no pattern can gain anything (the common case for a type among many).</summary>
    public static bool GridMeets(MaxRectsSheet sheet, (double W, double H) first, (double W, double H) turn, int demand)
    {
        if (demand <= 0 || !Valid(first) || !Valid(turn))
            return true;
        if (ClearRegion(sheet, MinSide(first, turn)) is not { } clear)
            return true;
        var grid = System.Math.Max(Fit(clear.Width, first.W) * Fit(clear.Height, first.H),
            Fit(clear.Width, turn.W) * Fit(clear.Height, turn.H));
        return demand <= grid;
    }

    /// <summary>
    /// Counts every pattern uncapped, spending one pass of evaluations from
    /// <paramref name="budget"/>; null when the region is empty, the search is over the per-call
    /// limit or the budget left, or no pattern beats every guillotine one.
    /// </summary>
    public static Survey? Measure(
        MaxRectsSheet sheet, (double W, double H) first, (double W, double H) turn, ref long budget)
    {
        if (!Valid(first) || !Valid(turn) || ClearRegion(sheet, MinSide(first, turn)) is not { } clear)
            return null;
        var (x0, y0, width, height) = clear;
        var xs = Lengths(first.W, turn.W, width);
        var ys = Lengths(first.H, turn.H, height);
        if (xs == null || ys == null)
            return null;
        var pass = Pairs(xs.Length, ys.Length);
        if (pass * 2 > EvaluationBudget || pass > budget)
            return null;
        budget -= pass;

        var sizes = new[] { first, turn };
        var counts = new Counts(xs, ys, width, height, sizes);
        var counted = counts.Scan(int.MaxValue, -1);
        return counted.Most > counted.Guillotine
            ? new Survey(x0, y0, width, height, xs, ys, sizes, counts, counted.Most, counted.Guillotine)
            : null;
    }

    /// <summary>
    /// The best pattern for <paramref name="demand"/> boxes, placed onto <paramref name="sheet"/>:
    /// most boxes capped at the demand, then the smallest envelope, then the first enumerated.
    /// Spends one pass of evaluations; null when over the budget left or no better than guillotine.
    /// </summary>
    public static Result? Build(Survey survey, MaxRectsSheet sheet, int demand, ref long budget)
    {
        var most = System.Math.Min(survey.Most, demand);
        var guillotine = System.Math.Min(survey.Guillotine, demand);
        if (most <= guillotine || survey.PassCost > budget)
            return null;
        budget -= survey.PassCost;
        var best = survey.Table.Scan(demand, most);

        var (xs, ys, sizes) = (survey.Xs, survey.Ys, survey.Sizes);
        Span<Block> blocks = stackalloc Block[5];
        Regions(best.Mirror, xs[best.Xa], xs[best.Xb], ys[best.Ya], ys[best.Yb], survey.Width, survey.Height,
            sizes, blocks);
        var boxes = new List<(Rect Box, int Size)>();
        foreach (var b in blocks)
        {
            var (w, h) = sizes[b.Size];
            for (var row = 0; row < b.Rows && b.Count > 0; row++)
                for (var column = 0; column < b.Columns; column++)
                    boxes.Add((new Rect(survey.X0 + b.X + column * w, survey.Y0 + b.Y + row * h, w, h), b.Size));
        }

        // Past the demand, keep the lowest boxes (then the leftmost), as a strip from the bottom.
        var kept = new List<(Rect Box, int Size)>(System.Math.Min(boxes.Count, demand));
        foreach (var box in boxes.OrderBy(b => b.Box.Top).ThenBy(b => b.Box.Right))
        {
            if (kept.Count == demand)
                break;
            if (!sheet.IsFree(box.Box))
                continue;
            sheet.Place(box.Box);
            kept.Add(box);
        }
        return kept.Count > guillotine ? new Result(kept, guillotine) : null;
    }

    /// <summary>Both chiralities over every pair of X cuts and every pair of Y cuts.</summary>
    private static long Pairs(int nx, int ny) => (long)nx * (nx + 1) / 2 * ((long)ny * (ny + 1) / 2) * 2;

    private static bool Valid((double W, double H) size) => size.W > Eps && size.H > Eps;

    private static double MinSide((double W, double H) first, (double W, double H) turn) =>
        System.Math.Min(System.Math.Min(first.W, first.H), System.Math.Min(turn.W, turn.H));

    /// <summary>Pattern box counts from per-cut grid tables, so an evaluation is integer work.</summary>
    internal sealed class Counts
    {
        private readonly double[] xs;
        private readonly double[] ys;
        private readonly (double W, double H)[] sizes;
        // Columns (rows) of each size for a block reaching to (To), or starting at (From), each cut.
        private readonly int[] colsTo0, colsTo1, colsFrom0, colsFrom1, rowsTo0, rowsTo1, rowsFrom0, rowsFrom1;

        public Counts(double[] xs, double[] ys, double width, double height, (double W, double H)[] sizes)
        {
            this.xs = xs;
            this.ys = ys;
            this.sizes = sizes;
            colsTo0 = Table(xs, v => v, sizes[0].W);
            colsTo1 = Table(xs, v => v, sizes[1].W);
            colsFrom0 = Table(xs, v => width - v, sizes[0].W);
            colsFrom1 = Table(xs, v => width - v, sizes[1].W);
            rowsTo0 = Table(ys, v => v, sizes[0].H);
            rowsTo1 = Table(ys, v => v, sizes[1].H);
            rowsFrom0 = Table(ys, v => height - v, sizes[0].H);
            rowsFrom1 = Table(ys, v => height - v, sizes[1].H);
        }

        /// <summary>
        /// Every pattern, both chiralities, counts capped at <paramref name="demand"/>. With a
        /// negative <paramref name="target"/>: the most boxes and the most in a guillotine pattern
        /// (cuts equal along an axis). Otherwise: the first pattern of the smallest envelope among
        /// those holding at least <paramref name="target"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public (int Most, int Guillotine, bool Mirror, int Xa, int Xb, int Ya, int Yb) Scan(int demand, int target)
        {
            int most = 0, guillotine = 0;
            var best = (Area: double.MaxValue, Mirror: false, Xa: 0, Xb: 0, Ya: 0, Yb: 0);
            var nx = xs.Length;
            var ny = ys.Length;
            for (var m = 0; m < 2; m++)
            {
                var mirror = m == 1;
                for (var xa = 0; xa < nx; xa++)
                    for (var xb = xa; xb < nx; xb++)
                    {
                        // Columns of the blocks fixed by this pair of X cuts: the two blocks whose
                        // rows hang on the lower Y cut (ya), the two on the upper (yb), and the hole.
                        int la0, la1, ra0, ra1, lb0, lb1, rb0, rb1;
                        if (!mirror)
                        {
                            // [0, xb] x [0, ya] and [0, xa] x [ya, H]; [xb, W] x [0, yb] and [xa, W] x [yb, H].
                            (la0, la1, ra0, ra1) = (colsTo0[xb], colsTo1[xb], colsTo0[xa], colsTo1[xa]);
                            (lb0, lb1, rb0, rb1) = (colsFrom0[xb], colsFrom1[xb], colsFrom0[xa], colsFrom1[xa]);
                        }
                        else
                        {
                            // [xa, W] x [0, ya] and [xb, W] x [ya, H]; [0, xa] x [0, yb] and [0, xb] x [yb, H].
                            (la0, la1, ra0, ra1) = (colsFrom0[xa], colsFrom1[xa], colsFrom0[xb], colsFrom1[xb]);
                            (lb0, lb1, rb0, rb1) = (colsTo0[xa], colsTo1[xa], colsTo0[xb], colsTo1[xb]);
                        }
                        var holeWidth = xs[xb] - xs[xa];
                        var hole0 = Fit(holeWidth, sizes[0].W);
                        var hole1 = Fit(holeWidth, sizes[1].W);
                        for (var ya = 0; ya < ny; ya++)
                        {
                            var lower = Grid(la0, la1, rowsTo0[ya], rowsTo1[ya])
                                + Grid(ra0, ra1, rowsFrom0[ya], rowsFrom1[ya]);
                            for (var yb = ya; yb < ny; yb++)
                            {
                                var count = lower + Grid(lb0, lb1, rowsTo0[yb], rowsTo1[yb])
                                    + Grid(rb0, rb1, rowsFrom0[yb], rowsFrom1[yb]);
                                if (hole0 + hole1 > 0 && yb > ya)
                                {
                                    var holeHeight = ys[yb] - ys[ya];
                                    count += System.Math.Max(hole0 * Fit(holeHeight, sizes[0].H),
                                        hole1 * Fit(holeHeight, sizes[1].H));
                                }
                                count = System.Math.Min(count, demand);
                                if (target < 0)
                                {
                                    most = System.Math.Max(most, count);
                                    if (xa == xb || ya == yb)
                                        guillotine = System.Math.Max(guillotine, count);
                                }
                                else if (count >= target)
                                {
                                    var area = EnvelopeArea(mirror, xa, xb, ya, yb);
                                    if (area < best.Area - Eps)
                                        best = (area, mirror, xa, xb, ya, yb);
                                }
                            }
                        }
                    }
            }
            return (most, guillotine, best.Mirror, best.Xa, best.Xb, best.Ya, best.Yb);
        }

        private static int Grid(int cols0, int cols1, int rows0, int rows1) =>
            System.Math.Max(cols0 * rows0, cols1 * rows1);

        /// <summary>Area of the box around the pattern's filled blocks, each anchored at its
        /// lower-left corner as <see cref="Regions"/> places it.</summary>
        private double EnvelopeArea(bool mirror, int xa, int xb, int ya, int yb)
        {
            double right = 0, top = 0;
            if (!mirror)
            {
                Extend(ref right, ref top, 0, 0, colsTo0[xb], colsTo1[xb], rowsTo0[ya], rowsTo1[ya]);
                Extend(ref right, ref top, xs[xb], 0, colsFrom0[xb], colsFrom1[xb], rowsTo0[yb], rowsTo1[yb]);
                Extend(ref right, ref top, xs[xa], ys[yb], colsFrom0[xa], colsFrom1[xa], rowsFrom0[yb], rowsFrom1[yb]);
                Extend(ref right, ref top, 0, ys[ya], colsTo0[xa], colsTo1[xa], rowsFrom0[ya], rowsFrom1[ya]);
            }
            else
            {
                Extend(ref right, ref top, 0, 0, colsTo0[xa], colsTo1[xa], rowsTo0[yb], rowsTo1[yb]);
                Extend(ref right, ref top, xs[xa], 0, colsFrom0[xa], colsFrom1[xa], rowsTo0[ya], rowsTo1[ya]);
                Extend(ref right, ref top, xs[xb], ys[ya], colsFrom0[xb], colsFrom1[xb], rowsFrom0[ya], rowsFrom1[ya]);
                Extend(ref right, ref top, 0, ys[yb], colsTo0[xb], colsTo1[xb], rowsFrom0[yb], rowsFrom1[yb]);
            }
            if (xb > xa && yb > ya)
            {
                var (w, h) = (xs[xb] - xs[xa], ys[yb] - ys[ya]);
                Extend(ref right, ref top, xs[xa], ys[ya], Fit(w, sizes[0].W), Fit(w, sizes[1].W),
                    Fit(h, sizes[0].H), Fit(h, sizes[1].H));
            }
            return right * top;
        }

        /// <summary>Grows the envelope by a block at (x, y) holding the grid <see cref="Fill"/> picks:
        /// the first size unless the turn holds strictly more.</summary>
        private void Extend(
            ref double right, ref double top, double x, double y, int cols0, int cols1, int rows0, int rows1)
        {
            var k = cols1 * rows1 > cols0 * rows0 ? 1 : 0;
            var (cols, rows) = k == 0 ? (cols0, rows0) : (cols1, rows1);
            if (cols * rows == 0)
                return;
            right = System.Math.Max(right, x + cols * sizes[k].W);
            top = System.Math.Max(top, y + rows * sizes[k].H);
        }

        private static int[] Table(double[] cuts, Func<double, double> span, double size)
        {
            var table = new int[cuts.Length];
            for (var i = 0; i < cuts.Length; i++)
                table[i] = Fit(span(cuts[i]), size);
            return table;
        }
    }

    private readonly record struct Block(double X, double Y, int Size, int Columns, int Rows)
    {
        public int Count => Columns * Rows;
    }

    /// <summary>The five blocks of one pattern, in clear-region coordinates.</summary>
    private static void Regions(
        bool mirror, double xa, double xb, double ya, double yb, double width, double height,
        (double W, double H)[] sizes, Span<Block> blocks)
    {
        if (!mirror)
        {
            blocks[0] = Fill(0, 0, xb, ya, sizes);
            blocks[1] = Fill(xb, 0, width - xb, yb, sizes);
            blocks[2] = Fill(xa, yb, width - xa, height - yb, sizes);
            blocks[3] = Fill(0, ya, xa, height - ya, sizes);
        }
        else
        {
            blocks[0] = Fill(0, 0, xa, yb, sizes);
            blocks[1] = Fill(xa, 0, width - xa, ya, sizes);
            blocks[2] = Fill(xb, ya, width - xb, height - ya, sizes);
            blocks[3] = Fill(0, yb, xb, height - yb, sizes);
        }
        blocks[4] = Fill(xa, ya, xb - xa, yb - ya, sizes);
    }

    /// <summary>The better single-turn grid in a region; ties keep the first size.</summary>
    private static Block Fill(double x, double y, double w, double h, (double W, double H)[] sizes)
    {
        var best = new Block(x, y, 0, 0, 0);
        for (var i = 0; i < sizes.Length; i++)
        {
            var columns = Fit(w, sizes[i].W);
            var rows = Fit(h, sizes[i].H);
            if (columns * rows > best.Count)
                best = new Block(x, y, i, columns, rows);
        }
        return best;
    }

    private static int Fit(double span, double size) =>
        span < size - Eps ? 0 : (int)System.Math.Floor((span + Eps) / size);

    /// <summary>Sorted distinct stack lengths i * a + j * b up to <paramref name="limit"/>; null
    /// past <see cref="MaxLengths"/>. Near-equal sums keep the larger value.</summary>
    private static double[]? Lengths(double a, double b, double limit)
    {
        var all = new List<double>();
        for (var i = 0; i * a <= limit + Eps; i++)
            for (var j = 0; i * a + j * b <= limit + Eps; j++)
            {
                all.Add(System.Math.Min(i * a + j * b, limit));
                if (all.Count > MaxLengths * 4L)
                    return null;
            }
        all.Sort();
        var lengths = new List<double>(all.Count);
        foreach (var v in all)
        {
            if (lengths.Count > 0 && v - lengths[^1] <= Eps)
                lengths[^1] = v;
            else
                lengths.Add(v);
        }
        return lengths.Count > MaxLengths ? null : lengths.ToArray();
    }

    /// <summary>
    /// The bin shrunk past every keep-out at one of its edges, each counted against the edge it
    /// reaches least deep from (a clamp on the front edge shortens the bin by its depth, not by its
    /// width); null when nothing is left. A keep-out counts as at an edge when the gap between them
    /// is narrower than <paramref name="minSide"/>, the smallest box side, since nothing fits there:
    /// clamps start a little off the bin edge when the edge spacing is under half the part
    /// spacing. Zero-extent keep-outs (lines a box may not cross) count the same way.
    /// </summary>
    private static (double X, double Y, double Width, double Height)? ClearRegion(MaxRectsSheet sheet, double minSide)
    {
        double left = 0, bottom = 0, right = sheet.Width, top = sheet.Height;
        var reach = minSide - Eps;
        foreach (var k in sheet.Blocked)
        {
            var kl = System.Math.Max(k.X, 0);
            var kb = System.Math.Max(k.Y, 0);
            var kr = System.Math.Min(k.Right, sheet.Width);
            var kt = System.Math.Min(k.Top, sheet.Height);
            if (kr < kl || kt < kb)
                continue; // wholly outside the bin
            var depth = double.MaxValue;
            var side = -1;
            void Consider(bool near, double d, int s)
            {
                if (near && d < depth)
                    (depth, side) = (d, s);
            }
            Consider(kb < reach, kt, 0);
            Consider(kl < reach, kr, 1);
            Consider(sheet.Height - kt < reach, sheet.Height - kb, 2);
            Consider(sheet.Width - kr < reach, sheet.Width - kl, 3);
            switch (side)
            {
                case 0: bottom = System.Math.Max(bottom, kt); break;
                case 1: left = System.Math.Max(left, kr); break;
                case 2: top = System.Math.Min(top, kb); break;
                case 3: right = System.Math.Min(right, kl); break;
            }
        }
        return right - left > Eps && top - bottom > Eps ? (left, bottom, right - left, top - bottom) : null;
    }
}

/// <summary>
/// Pinwheel searches for one engine solve: surveys and results are memoized by stock, type and
/// squeeze limits (and, for results, the demand capped at the most boxes any pattern holds), and
/// all searches share one counted evaluation budget; once it is spent, nothing more is searched.
/// Owned by a single solve call: never shared across calls or threads.
/// </summary>
internal sealed class PinwheelSearch
{
    /// <summary>Pattern evaluations one solve may spend on pinwheels, about 0.2 s.</summary>
    internal const long SolveBudget = 20_000_000;

    private readonly Dictionary<(string Stock, int Type, double? Width, double? Height), PinwheelPattern.Survey?> surveys = new();
    private readonly Dictionary<(string Stock, int Type, double? Width, double? Height, int Demand), PinwheelPattern.Result?> results = new();
    private long budget;

    public PinwheelSearch(long budget = SolveBudget) => this.budget = budget;

    /// <summary>Evaluations left to spend.</summary>
    public long Budget => budget;

    /// <param name="sheet">Factory for an empty sheet of this stock and limits, keep-outs blocked.</param>
    public PinwheelPattern.Result? Find(
        string stock, int type, double? width, double? height, Func<MaxRectsSheet> sheet,
        (double W, double H) first, (double W, double H) turn, int demand)
    {
        var probe = sheet();
        if (PinwheelPattern.GridMeets(probe, first, turn, demand))
            return null;
        var at = (stock, type, width, height);
        if (!surveys.TryGetValue(at, out var survey))
        {
            survey = PinwheelPattern.Measure(probe, first, turn, ref budget);
            surveys.Add(at, survey);
        }
        if (survey == null)
            return null;
        var key = (stock, type, width, height, System.Math.Min(demand, survey.Most));
        if (!results.TryGetValue(key, out var result))
        {
            result = PinwheelPattern.Build(survey, probe, key.Item5, ref budget);
            results.Add(key, result);
        }
        return result;
    }
}
