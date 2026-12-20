using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.Jobs;
using OpenNest.Math;

namespace OpenNest.Forms
{
    /// <summary>The sheet edge a layout leaves its free strip against.</summary>
    internal enum SheetEdge
    {
        Right,
        Left,
        Top,
        Bottom,
    }

    /// <summary>
    /// The free strip a sheet's parts leave: the distance from the parts to the sheet edge they
    /// were packed away from. Parts packed in vertical strips advance along the sheet's length
    /// and leave it against the right edge (left in quadrants 2 and 3); horizontal strips leave
    /// it against the top (bottom in quadrants 3 and 4). Of the two, the strip with more area is
    /// the one reported.
    /// </summary>
    internal readonly record struct SheetRemnant(SheetEdge Edge, double Distance, double Area)
    {
        /// <summary>True when the strip runs the sheet's full height (vertical strips).</summary>
        public bool AlongLength => Edge is SheetEdge.Right or SheetEdge.Left;

        /// <summary>Null for an empty sheet and for an outlined one, which has no such edge.</summary>
        public static SheetRemnant? Of(ProposedPlate plate)
        {
            var stock = plate?.Stock;
            if (stock == null || stock.Outline != null || plate.Parts.Count + plate.Occupants.Count == 0)
                return null;
            var parts = plate.Parts.Concat(plate.Occupants).ToList();
            var length = stock.Size.Length;
            var width = stock.Size.Width;
            // Sheet extents around the origin, as the plate view places them for this quadrant.
            var fromRight = stock.Quadrant is 2 or 3;
            var fromTop = stock.Quadrant is 3 or 4;
            var x = fromRight ? -length : 0;
            var y = fromTop ? -width : 0;
            var left = parts.Min(p => p.BoundingBox.Left);
            var right = parts.Max(p => p.BoundingBox.Right);
            var bottom = parts.Min(p => p.BoundingBox.Bottom);
            var top = parts.Max(p => p.BoundingBox.Top);
            var alongLength = System.Math.Max(0, fromRight ? left - x : x + length - right);
            var alongWidth = System.Math.Max(0, fromTop ? bottom - y : y + width - top);
            return alongLength * width >= alongWidth * length
                ? new SheetRemnant(fromRight ? SheetEdge.Left : SheetEdge.Right, alongLength, alongLength * width)
                : new SheetRemnant(fromTop ? SheetEdge.Bottom : SheetEdge.Top, alongWidth, alongWidth * length);
        }

        public override string ToString() => $"{Distance:0.##} to {EdgeName}";

        private string EdgeName => Edge switch
        {
            SheetEdge.Right => "right edge",
            SheetEdge.Left => "left edge",
            SheetEdge.Top => "top",
            _ => "bottom",
        };
    }

    /// <summary>
    /// One whole-job layout a user may choose: its sheets, what it places, the free strip its
    /// last sheet leaves, and how to turn it into a proposal.
    /// </summary>
    internal sealed class NestLayoutChoice
    {
        /// <param name="accept">Validates and binds the layout; null for a layout that can only be shown.</param>
        public NestLayoutChoice(IReadOnlyList<ProposedPlate> sheets,
            Func<CancellationToken, NestPipelineResult> accept = null)
        {
            Sheets = sheets ?? Array.Empty<ProposedPlate>();
            Accept = accept;
            SheetCount = Sheets.Sum(s => s.Quantity);
            PartCount = Sheets.Sum(s => s.Quantity * s.Parts.Count);
            SheetArea = Sheets.Sum(s => s.Quantity * s.Stock.Area);
            PartArea = Sheets.Sum(s => s.Quantity * s.Parts.Sum(p => p.BaseDrawing.Area));
            // The last sheet holds the leftovers, so its free strip is the usable drop.
            if (Sheets.Count > 0)
                Remnant = SheetRemnant.Of(Sheets[^1]);
        }

        public IReadOnlyList<ProposedPlate> Sheets { get; }
        public Func<CancellationToken, NestPipelineResult> Accept { get; }
        public int SheetCount { get; }
        public int PartCount { get; }
        public double SheetArea { get; }
        public double PartArea { get; }
        public double Utilization => SheetArea > 0 ? PartArea / SheetArea : 0;

        /// <summary>The free strip on the last sheet; null when it has none to measure.</summary>
        public SheetRemnant? Remnant { get; }

        /// <summary>"2 sheets · 130 parts · 29.9% used · 112.4 to right edge on sheet 2".</summary>
        public string Summary => SummaryWith(null);

        /// <summary>
        /// <see cref="Summary"/> with the total sheet area after the utilization, in square feet
        /// for an inch nest and square meters for a metric one, and, given a
        /// <paramref name="baseline"/> other than this layout, how much more or less sheet this
        /// layout takes than it:
        /// "7 sheets · 292 parts · 83.6% used · 392 sq ft (+1.6% vs best) · 18.38 to top on sheet 7".
        /// Areas that print alike are "same as best". A layout placing a different number of
        /// parts says so, since its sheet area does not compare like for like:
        /// "(−20.0% vs best, 12 fewer parts)".
        /// </summary>
        public string SummaryAgainst(Units units, NestLayoutChoice baseline = null, string baselineName = "best")
        {
            var usage = SheetAreaText(units);
            if (baseline == null || ReferenceEquals(baseline, this) || baseline.SheetArea <= 0)
                return SummaryWith(usage);
            var versus = usage == baseline.SheetAreaText(units)
                ? $"same as {baselineName}"
                : $"{AreaVersus(baseline)} vs {baselineName}";
            var parts = PartCount - baseline.PartCount;
            if (parts != 0)
                versus = $"{versus}, {System.Math.Abs(parts)} {(parts > 0 ? "more" : "fewer")} {(System.Math.Abs(parts) == 1 ? "part" : "parts")}";
            return SummaryWith($"{usage} ({versus})");
        }

        private string SummaryWith(string usage)
        {
            var text = $"{SheetCount} {(SheetCount == 1 ? "sheet" : "sheets")} · {PartCount} parts · {Utilization:P1} used";
            if (usage != null)
                text = $"{text} · {usage}";
            if (Remnant is not { } remnant)
                return text;
            return SheetCount == 1 ? $"{text} · {remnant}" : $"{text} · {remnant} on sheet {SheetCount}";
        }

        /// <summary>The sheets' total area: "386 sq ft" for inches, "35.86 m²" for millimeters.</summary>
        public string SheetAreaText(Units units) => units == Units.Millimeters
            ? $"{SheetArea / 1e6:#,0.##} m²"
            : $"{SheetArea / 144:#,0.#} sq ft";

        /// <summary>
        /// This layout's sheet area against <paramref name="baseline"/>'s, to a tenth of a percent:
        /// "+1.6%" when it takes more sheet, "−2.0%" when less, "+&lt;0.1%" or "−&lt;0.1%" when
        /// the difference rounds away, "0.0%" when there is none. Null when the baseline has no
        /// sheet area to compare with.
        /// </summary>
        public string AreaVersus(NestLayoutChoice baseline)
        {
            ArgumentNullException.ThrowIfNull(baseline);
            if (baseline.SheetArea <= 0)
                return null;
            var difference = SheetArea - baseline.SheetArea;
            if (System.Math.Abs(difference) <= Tolerance.Epsilon)
                return "0.0%";
            var sign = difference > 0 ? "+" : "−";
            var change = System.Math.Round(System.Math.Abs(difference) / baseline.SheetArea * 100, 1, MidpointRounding.AwayFromZero);
            return change < 0.1 ? $"{sign}<0.1%" : $"{sign}{change:0.0}%";
        }

        /// <summary>
        /// Layouts alike enough that only the better one is offered: the same number of sheets
        /// of the same sizes, leaving the free strip the same way.
        /// </summary>
        internal (int Sheets, string Sizes, bool? AlongLength) Family => (SheetCount, sizes ??= SizeKey(), Remnant?.AlongLength);

        private string sizes;

        /// <summary>The sheet sizes with their counts, in a fixed order: "1x48x144" or "1x48x96|1x60x120".</summary>
        private string SizeKey() => string.Join("|", Sheets
            .GroupBy(s => FormattableString.Invariant($"{s.Stock.Size.Width:R}x{s.Stock.Size.Length:R}"), StringComparer.Ordinal)
            .Select(g => FormattableString.Invariant($"{g.Sum(s => s.Quantity)}x{g.Key}"))
            .OrderBy(k => k, StringComparer.Ordinal));

        /// <summary>Where the parts sit, whatever the size of the sheets under them.</summary>
        internal LayoutArrangement Arrangement => arrangement ??= new LayoutArrangement(Sheets);

        private LayoutArrangement arrangement;

        /// <summary>More parts placed, then fewer sheets, less sheet area, the larger free strip.</summary>
        internal bool IsBetterThan(NestLayoutChoice other)
        {
            if (PartCount != other.PartCount)
                return PartCount > other.PartCount;
            if (SheetCount != other.SheetCount)
                return SheetCount < other.SheetCount;
            if (System.Math.Abs(SheetArea - other.SheetArea) > 1e-6)
                return SheetArea < other.SheetArea;
            return (Remnant?.Area ?? 0) > (other.Remnant?.Area ?? 0);
        }
    }

    /// <summary>
    /// The part poses of a layout, sheet by sheet and without the sheet sizes: engines try the
    /// same packing on every size it fits, and those copies are one arrangement. Poses are
    /// measured from the lower-left corner of the sheet's parts, because outside quadrant 1 the
    /// sheet's own corner moves with its size. The order of parts and sheets does not count.
    /// </summary>
    internal sealed class LayoutArrangement
    {
        private readonly record struct Pose(string Drawing, double X, double Y, double Rotation);

        /// <summary>One sheet's poses; the sums tell most different sheets apart at once.</summary>
        private sealed record Sheet(Pose[] Poses, double SumX, double SumY);

        /// <summary>One entry per physical sheet; copies of a sheet share theirs.</summary>
        private readonly List<Sheet> sheets = new();

        public LayoutArrangement(IReadOnlyList<ProposedPlate> plates)
        {
            foreach (var plate in plates)
            {
                var left = plate.Parts.Select(p => p.BoundingBox.Left).DefaultIfEmpty().Min();
                var bottom = plate.Parts.Select(p => p.BoundingBox.Bottom).DefaultIfEmpty().Min();
                var poses = plate.Parts
                    .Select(p => new Pose(p.BaseDrawing.Name, p.Location.X - left, p.Location.Y - bottom, p.Rotation))
                    .ToArray();
                var sheet = new Sheet(poses, poses.Sum(p => p.X), poses.Sum(p => p.Y));
                sheets.AddRange(Enumerable.Repeat(sheet, plate.Quantity));
            }
        }

        /// <summary>True when both place the same parts at the same poses.</summary>
        public bool Matches(LayoutArrangement other) => SameItems(sheets, other.sheets, Same, false);

        /// <summary>True when <paramref name="other"/> has every sheet of this one and more: this
        /// layout is <paramref name="other"/> cut short, such as the sheets an engine that commits
        /// one sheet at a time had committed when it reported them.</summary>
        public bool IsPartOf(LayoutArrangement other) =>
            sheets.Count < other.sheets.Count && SameItems(sheets, other.sheets, Same, true);

        private static bool Same(Sheet a, Sheet b)
        {
            if (ReferenceEquals(a, b))
                return true;
            var slack = Tolerance.Epsilon * a.Poses.Length;
            return a.Poses.Length == b.Poses.Length
                && System.Math.Abs(a.SumX - b.SumX) <= slack
                && System.Math.Abs(a.SumY - b.SumY) <= slack
                && SameItems(a.Poses, b.Poses, Same, false);
        }

        private static bool Same(Pose a, Pose b) =>
            string.Equals(a.Drawing, b.Drawing, StringComparison.Ordinal)
            && System.Math.Abs(a.X - b.X) <= Tolerance.Epsilon
            && System.Math.Abs(a.Y - b.Y) <= Tolerance.Epsilon
            && System.Math.Abs(a.Rotation - b.Rotation) <= Tolerance.Epsilon;

        /// <summary>Pairs every item of one list with its own match in the other, in any order;
        /// with <paramref name="subset"/>, <paramref name="b"/> may hold more. Each search starts where
        /// the last match left off, so lists in the same order take one pass.</summary>
        private static bool SameItems<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, T, bool> same, bool subset)
        {
            if (subset ? a.Count > b.Count : a.Count != b.Count)
                return false;
            var used = new bool[b.Count];
            var next = 0;
            foreach (var item in a)
            {
                var tried = 0;
                while (tried < b.Count && (used[next] || !same(item, b[next])))
                {
                    next = (next + 1) % b.Count;
                    tried++;
                }
                if (tried == b.Count)
                    return false;
                used[next] = true;
                next = (next + 1) % b.Count;
            }
            return true;
        }
    }

    /// <summary>
    /// The layouts a run offers: the engine's best first, then the best layout of every other
    /// family (sheet count, sheet sizes and free-strip direction), so the list holds real alternatives rather
    /// than near copies of the best. An arrangement counts only on the least sheet area it was
    /// reported on, so the same parts in the same places on a larger sheet are never offered
    /// as another layout, and a layout that is a better one cut short (some of its sheets, as
    /// they stand) is never offered beside it. Not thread-safe: use it from one thread.
    /// </summary>
    internal sealed class NestLayoutChoices
    {
        /// <summary>Candidates to offer, at most <see cref="capacity"/> a family: one shown now may
        /// turn out to be a copy when the same arrangement is reported on a smaller sheet.</summary>
        private readonly List<NestLayoutChoice> kept = new();

        /// <summary>Every arrangement reported, offered or not, with the least sheet area it was on.
        /// Holds poses only, not the layouts' parts.</summary>
        private readonly List<(LayoutArrangement Arrangement, double SheetArea)> known = new();

        private readonly int capacity;

        public NestLayoutChoices(int capacity = 3)
        {
            this.capacity = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        /// <summary>The engine's best layout so far; null before the first.</summary>
        public NestLayoutChoice Best { get; private set; }

        /// <summary>The layouts offered, best first.</summary>
        public IReadOnlyList<NestLayoutChoice> Top { get; private set; } = Array.Empty<NestLayoutChoice>();

        /// <summary>
        /// Adds a layout. <paramref name="best"/> marks the engine's new best, which is always
        /// offered and stands for its whole family; any other layout is offered only as the best
        /// of its family. Returns whether <see cref="Top"/> changed.
        /// </summary>
        public bool Add(NestLayoutChoice choice, bool best)
        {
            ArgumentNullException.ThrowIfNull(choice);
            if (choice.Sheets.Count == 0)
                return false;
            if (best)
            {
                Best = choice;
                // Engines that commit a sheet at a time report each prefix of their job as their
                // best so far; the prefixes are the new best cut short, not alternatives to it.
                kept.RemoveAll(c => c.Arrangement.IsPartOf(choice.Arrangement));
            }
            if (Register(choice) && (best || Best == null || !choice.Arrangement.IsPartOf(Best.Arrangement)))
                Keep(choice);

            var top = new List<NestLayoutChoice>();
            if (Best != null)
                top.Add(Best);
            foreach (var candidate in kept)
            {
                if (top.Count >= capacity)
                    break;
                if (!top.Exists(t => t.Family == candidate.Family || t.Arrangement.Matches(candidate.Arrangement)))
                    top.Add(candidate);
            }
            var changed = !top.SequenceEqual(Top);
            Top = top;
            return changed;
        }

        /// <summary>
        /// Remembers the layout's arrangement. False when it is already known on as little sheet
        /// area; otherwise any copy kept on larger sheets is dropped.
        /// </summary>
        private bool Register(NestLayoutChoice choice)
        {
            var index = known.FindIndex(k => k.Arrangement.Matches(choice.Arrangement));
            if (index < 0)
            {
                known.Add((choice.Arrangement, choice.SheetArea));
                return true;
            }
            if (choice.SheetArea >= known[index].SheetArea - Tolerance.Epsilon)
                return false;
            known[index] = (known[index].Arrangement, choice.SheetArea);
            kept.RemoveAll(c => c.Arrangement.Matches(choice.Arrangement));
            return true;
        }

        /// <summary>Inserts the layout in rank order, after its equals, and trims its family.</summary>
        private void Keep(NestLayoutChoice choice)
        {
            var at = kept.FindIndex(choice.IsBetterThan);
            kept.Insert(at < 0 ? kept.Count : at, choice);
            var family = kept.Where(c => c.Family == choice.Family).ToList();
            if (family.Count > capacity)
                kept.Remove(family[^1]);
        }
    }

    /// <summary>A layout from a running solve; <see cref="Best"/> marks the engine's best so far.</summary>
    internal sealed record NestLayoutReport(NestLayoutChoice Layout, bool Best);
}
