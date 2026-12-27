using PdfSharp.Drawing;

namespace OpenNest.Reporting;

// Moves saved dimensions' labels apart when they would overlap on the page.
internal static partial class PrintoutDimensions
{
    // Page points.
    private const double LabelSpacing = 2;
    private const double SlideStep = 3;
    private const int MaxSlideSteps = 80;
    // How far covering or crossing something counts against a spot, in points of extra travel.
    private const double HitCost = 60;
    private const double ArrowHitCost = 200;
    // A leader running into a value that is not its own looks like that value's leader.
    private const double LeaderHitCost = 120;
    // How far moving a label from between its arrows to past an end, or to the other end, counts.
    private const double SideCost = 20;
    // Extra margin tried around the part, and how small it may leave the part.
    private const double MarginStep = 12;
    private const int MaxMarginSteps = 8;
    private const double SmallestShrink = 0.6;

    // How near a line may come to another's label before it gets a row of its own, and how far
    // from that label its row then is.
    private const double RowTrigger = 3;
    private const double RowClearance = 8;

    /// <summary>
    /// How far each saved length's line moves out from where the CAD Converter put it, away from the
    /// points it measures. Side by side, two parallel lines so close that one runs under the other's
    /// label cannot be told apart, so the longer moves to a row of its own outside the shorter.
    /// </summary>
    private static XVector[] Rows(Fit fit, IReadOnlyList<LinearLabel> linears, IReadOnlyList<XSize> sizes,
        ReportPoint middle)
    {
        const double parallel = 1e-3;
        var rows = new XVector[linears.Count];
        var lines = linears.Select((linear, i) => PageLine.Of(fit, linear.Dimension, sizes[i])).ToList();
        var done = new List<int>();
        foreach (var i in Enumerable.Range(0, linears.Count).OrderBy(index => linears[index].Dimension.Value))
        {
            var line = lines[i];
            var outward = Outward(linears[i].Dimension, line.Along, middle);
            var across = System.Math.Abs(outward.X) * sizes[i].Width + System.Math.Abs(outward.Y) * sizes[i].Height;
            // Each step passes one line for good, so this ends.
            var beside = done
                .Where(other => System.Math.Abs(XVector.CrossProduct(line.Along, lines[other].Along)) < parallel
                    && SideBySide(line, lines[other]))
                .Select(other => Dot(lines[other].Start + rows[other], outward) - Dot(line.Start, outward))
                .Order();
            var moved = 0.0;
            foreach (var at in beside)
            {
                if (System.Math.Abs(at - moved) < across / 2 + RowTrigger)
                    moved = at + across / 2 + RowClearance;
            }
            rows[i] = outward * moved;
            done.Add(i);
        }
        return rows;
    }

    /// <summary>
    /// The page direction from what a length measures to its line; away from the part's middle when
    /// the line is on the measured points.
    /// </summary>
    private static XVector Outward(PrintoutLinearDimension dimension, XVector along, ReportPoint middle)
    {
        var across = new XVector(-along.Y, along.X);
        double Side(ReportPoint from) => (dimension.LineStart.X - from.X) * across.X
            - (dimension.LineStart.Y - from.Y) * across.Y; // Page Y runs down.
        var side = Side(dimension.MeasuredStart);
        if (System.Math.Abs(side) < 1e-6)
            side = Side(middle);
        return side < 0 ? across * -1 : across;
    }

    /// <summary>Whether parallel lines cover some of the same stretch, by more than a rounding error.</summary>
    private static bool SideBySide(PageLine line, PageLine other)
    {
        var from = (other.Start - line.Start) * line.Along;
        var to = from + other.Length * (other.Along * line.Along);
        var shared = System.Math.Min(line.Length, System.Math.Max(from, to)) - System.Math.Max(0, System.Math.Min(from, to));
        return shared > 0.01 * System.Math.Min(line.Length, other.Length);
    }

    /// <summary>A saved dimension placed on the page, with the other places its label may go.</summary>
    private interface ISavedDimension
    {
        /// <summary>As the CAD Converter placed it.</summary>
        DrawnDimension Drawn { get; }

        /// <summary>How much its label can move without lengthening its line; those with least go first.</summary>
        double Room { get; }

        /// <summary>Its label moved along its own line, with how far that counts against the spot.</summary>
        IEnumerable<(DrawnDimension Drawn, double Cost)> Moved();
    }

    /// <summary>A radius or diameter: its label moves out along its leader.</summary>
    private sealed class SavedRadial(Fit fit, RadialLabel radial, XSize size) : ISavedDimension
    {
        public DrawnDimension Drawn { get; } = DrawRadial(fit, radial, size, 0);

        public double Room => 0;

        public IEnumerable<(DrawnDimension Drawn, double Cost)> Moved()
        {
            for (var step = 1; step <= MaxSlideSteps; step++)
                yield return (DrawRadial(fit, radial, size, step * SlideStep), step * SlideStep);
        }
    }

    /// <summary>A length or distance: its label slides between its arrows or sits past either end.</summary>
    private sealed class SavedLinear : ISavedDimension
    {
        private readonly Fit fit;
        private readonly LinearLabel linear;
        private readonly XSize size;
        private readonly PageLine line;
        private readonly double spot;
        private readonly XVector row;

        public SavedLinear(Fit fit, LinearLabel linear, XSize size, ReportPoint middle, XVector row)
        {
            this.fit = fit;
            this.linear = linear;
            this.size = size;
            this.row = row;
            line = PageLine.Of(fit, linear.Dimension, size);
            spot = SavedSpot(fit, linear, size, middle);
            Drawn = DrawLinear(fit, linear, size, spot, row);
        }

        public DrawnDimension Drawn { get; }

        // One moved past an end by hand keeps its place first.
        public double Room => linear.Dimension.OutsideLabel != null ? 0 : line.Length;

        public IEnumerable<(DrawnDimension Drawn, double Cost)> Moved()
        {
            foreach (var to in Spots())
            {
                var cost = System.Math.Abs(to - spot) + (Side(to) == Side(spot) ? 0 : SideCost);
                yield return (DrawLinear(fit, linear, size, to, row), cost);
            }
        }

        private int Side(double at) => at < 0 ? -1 : at > line.Length ? 1 : 0;

        private IEnumerable<double> Spots()
        {
            if (line.FitsLabel)
            {
                var slack = line.Length / 2 - line.Inset;
                for (var step = 1; step * SlideStep < slack; step++)
                {
                    yield return line.Length / 2 - step * SlideStep;
                    yield return line.Length / 2 + step * SlideStep;
                }
                yield return line.Inset;
                yield return line.Length - line.Inset;
            }
            for (var step = 0; step <= MaxSlideSteps; step++)
            {
                yield return -line.Outset - step * SlideStep;
                yield return line.Length + line.Outset + step * SlideStep;
            }
        }
    }

    /// <summary>
    /// The saved dimensions with overlapping labels moved apart inside <paramref name="reserved"/>.
    /// Labels clear of every other label, arrowhead and leader stay put, and of those that do the ones with
    /// least room to slide are placed first. Each takes the spot, its own included, that is near,
    /// clear of the others, and hides or crosses the least of the part and the other dimensions; one
    /// with no clear spot stays put.
    /// </summary>
    /// <returns>The dimensions in the given order, and how many labels still overlap another.</returns>
    private static (IReadOnlyList<DrawnDimension> Drawn, int Overlaps) Separate(IReadOnlyList<ISavedDimension> saved,
        ReportGeometry geometry, Fit fit, XRect reserved)
    {
        var result = saved.Select(dimension => dimension.Drawn).ToArray();
        var overlapping = Enumerable.Range(0, result.Length)
            .Where(i => result.Where((_, other) => other != i)
                .Any(other => Overlap(result[i].Label.Box, other.Label.Box, 0) || HiddenArrows(result[i], other) > 0
                    || MeetsLeader(result[i], other)))
            .ToList();
        if (overlapping.Count == 0)
            return (result, 0);

        var outline = geometry.Contours.Select(contour => BendLabelPlacement.Polyline(contour, fit)).ToList();
        var placed = Enumerable.Range(0, result.Length).Except(overlapping).ToList();
        var stuck = 0;
        foreach (var i in overlapping.OrderBy(index => saved[index].Room))
        {
            bool IsClear(DrawnDimension drawn) =>
                placed.All(other => !Overlap(drawn.Label.Box, result[other].Label.Box, LabelSpacing));

            var others = result.Where((_, other) => other != i).ToList();
            var best = saved[i].Moved().Prepend((result[i], 0))
                .Where(spot => Holds(reserved, spot.Drawn.Bounds) && IsClear(spot.Drawn))
                .Select(spot => (spot.Drawn, Cost: spot.Cost + Hidden(spot.Drawn, others, outline)))
                .OrderBy(spot => spot.Cost)
                .FirstOrDefault();
            if (best.Drawn != null)
                result[i] = best.Drawn;
            else if (placed.Any(other => Overlap(result[i].Label.Box, result[other].Label.Box, 0)))
                stuck++;
            placed.Add(i);
        }
        return (result, stuck);
    }

    /// <summary>
    /// How much a label hides (other dimensions' arrowheads and lines, and the part's outline) and
    /// how many other labels its own lines run behind, as a cost.
    /// </summary>
    private static double Hidden(DrawnDimension drawn, IReadOnlyList<DrawnDimension> others,
        IReadOnlyList<IReadOnlyList<XPoint>> outline)
    {
        var box = drawn.Label.Box;
        var hits = others.Where(other => !other.IsLeader)
                .Sum(other => other.Lines.Count(line => BendLabelPlacement.SegmentTouches(box, line.A, line.B)))
            + (drawn.IsLeader ? 0 : others.Count(other => drawn.Lines.Any(line =>
                BendLabelPlacement.SegmentTouches(other.Label.Box, line.A, line.B))))
            + outline.Count(path => path.Zip(path.Skip(1))
                .Any(pair => BendLabelPlacement.SegmentTouches(box, pair.First, pair.Second)));
        var arrows = others.Sum(other => HiddenArrows(drawn, other) + HiddenArrows(other, drawn));
        var leaders = others.Sum(other => (MeetsLeader(drawn, other) ? 1 : 0) + (MeetsLeader(other, drawn) ? 1 : 0));
        return HitCost * hits + ArrowHitCost * arrows + LeaderHitCost * leaders;
    }

    /// <summary>
    /// Whether <paramref name="other"/> is a radius or diameter whose leader or center mark comes
    /// within <see cref="LabelSpacing"/> of the label of <paramref name="drawn"/>.
    /// </summary>
    private static bool MeetsLeader(DrawnDimension drawn, DrawnDimension other)
    {
        if (!other.IsLeader)
            return false;
        var box = drawn.Label.Box;
        box.Inflate(LabelSpacing, LabelSpacing);
        return other.Lines.Any(line => BendLabelPlacement.SegmentTouches(box, line.A, line.B));
    }

    /// <summary>How many of <paramref name="other"/>'s arrowheads the label of <paramref name="drawn"/> covers.</summary>
    private static int HiddenArrows(DrawnDimension drawn, DrawnDimension other) =>
        other.Arrows.Count(arrow =>
        {
            var back = arrow.From - arrow.Tip;
            if (back.Length > 0)
                back *= ArrowLength / back.Length;
            return BendLabelPlacement.SegmentTouches(drawn.Label.Box, arrow.Tip, arrow.Tip + back);
        });

    private static bool Overlap(XRect a, XRect b, double spacing) =>
        a.Left < b.Right + spacing && b.Left < a.Right + spacing
        && a.Top < b.Bottom + spacing && b.Top < a.Bottom + spacing;

    private static bool Holds(XRect outer, XRect inner)
    {
        const double rounding = 1e-6;
        return inner.Left >= outer.Left - rounding && inner.Right <= outer.Right + rounding
            && inner.Top >= outer.Top - rounding && inner.Bottom <= outer.Bottom + rounding;
    }
}
