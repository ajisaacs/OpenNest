using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC.Thermal;
using OpenNest.Geometry;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// What a heat-aware part order needs: the start limit (the estimated temperature rise, in °C,
/// above which the next part or line is not started), the sheet's material and thickness, and the
/// feeds, pierce and head raise times the cut is timed with.
/// </summary>
internal sealed record CuttingHeat(double StartLimit, ThermalParameters Thermal, CutParameters Times)
{
    /// <summary>
    /// The length past which a rapid takes the safety raise
    /// (<see cref="CuttingParameters.LongRapidRaiseDistance"/>); zero for none.
    /// </summary>
    internal double LongRapidRaiseDistance { get; init; }

    /// <summary>Null unless a positive limit, a thickness and usable feeds make heat matter.</summary>
    internal static CuttingHeat For(double startLimit, ThermalParameters thermal, CutParameters times) =>
        double.IsFinite(startLimit) && startLimit > 0 && thermal is { Thickness: > 0 } && double.IsFinite(thermal.Thickness)
            && times is { Feedrate: > 0, RapidTravelRate: > 0 } && double.IsFinite(times.Feedrate)
            && double.IsFinite(times.RapidTravelRate)
            ? new(startLimit, thermal, times) : null;
}

/// <summary>
/// One part as the heat-aware order sees it: where the tool reaches and leaves it, its cut extent
/// (where its heat goes and what a rapid passes over once it is cut), its cut length and pierces,
/// whether it may be reached with the head raised: only a part whose program the planner
/// writes, since the rapid into a program kept as given cannot be marked; and whether a long rapid to
/// it takes the safety raise, as one to a cut-off does too.
/// </summary>
internal readonly record struct CuttingHeatItem(Vector Arrival, Vector Exit, Box Extent, double CutLength, int Pierces,
    bool CanRaise = true, bool TakesSafetyRaise = true);

/// <summary>
/// What a heat-aware order is planned from: where the tool starts, every part's data by ordinal,
/// each part's prerequisites by ordinal (null for none; those outside the order are ignored), the
/// heat and the cancellation.
/// </summary>
internal sealed record CuttingHeatJob(Vector Start, IReadOnlyList<CuttingHeatItem> Items,
    IReadOnlyList<IReadOnlyCollection<int>> Prerequisites, CuttingHeat Heat, CancellationToken Token);

/// <summary>
/// When the rest of a plate is planned again: the parts already cut, in order from
/// <paramref name="Origin"/> (their heat counts and a rapid over them is a jump), whether the
/// heat moved their order, and the parts among them reached by a heat jump (null for none).
/// </summary>
internal sealed record CuttingHeatReplan(IReadOnlyList<int> CutBefore, Vector Origin, bool MovedBefore,
    IReadOnlySet<int> Jumps = null);

/// <summary>
/// Keeps Plan Cutting from starting work where the cut so far left the sheet hot. The work comes
/// in pieces in a plain order: single parts along the plain tour, or the lines of a large grid's
/// serpentine (<see cref="CuttingGridOrder.Lines"/>), each cut in order from whichever end lies
/// nearer. Before each piece the rule estimates the temperature where it starts when the tool gets
/// there, a head raise of known time included (<see cref="HeatEstimate"/>): the plain order's next
/// piece is cut when it is at or under <see cref="CuttingHeat.StartLimit"/>; otherwise the nearest
/// piece under the limit, counting the head raise time for a move across cut parts; otherwise the
/// coolest. A move whose
/// straight rapid passes over a part already cut is a heat jump: the search reaches that piece's
/// first part with the head raised. A part that cannot take a raise is reached across cut parts
/// head-down only when no other piece is ready. A proposal like the plain order: the search still
/// checks every motion along it. See docs/plate-heat-map.md#sequencing.
/// </summary>
internal static class CuttingHeatOrder
{
    /// <summary>
    /// What a jump's head raise and lowering is taken to cost, in seconds, when the cut times set
    /// no <see cref="CutParameters.HeadRaiseTime"/>.
    /// </summary>
    internal const double DefaultRaiseSeconds = 2;

    /// <param name="plain">The plain tour of the parts.</param>
    /// <param name="job">The tour's start, parts, prerequisites and heat.</param>
    /// <param name="replan">When the rest of a plate is planned again, the parts already cut.</param>
    /// <returns>The order, the parts it jumps to across parts already cut, and whether the heat moved
    /// it. An order the heat never moved, here or before, is the plain one with no jumps.</returns>
    internal static (int[] Order, int[] Jumps, bool Moved) Plan(int[] plain, CuttingHeatJob job,
        CuttingHeatReplan replan = null)
    {
        if (job.Heat == null || plain.Length < 2)
            return (plain, [], false);
        var pieces = plain.Select(part => new[] { part }).ToArray();
        return new Walk(pieces, job, new(Reversible: false, HeatEstimate.MaxDeposits, Planned: false), replan).Run();
    }

    /// <summary>
    /// The start-limit rule over pieces: single parts and a grid's or lattice's serpentine lines,
    /// each line cut from its nearer end, with the job's prerequisites (null for a grid's lines).
    /// With <paramref name="planned"/> (a strided order, <see cref="CuttingGridStride"/>), the
    /// lines are a deliberate spread: the next one under the limit is taken even across parts
    /// already cut, with the head raised.
    /// </summary>
    internal static (int[] Order, int[] Jumps, bool Moved) PlanPieces(int[][] pieces, CuttingHeatJob job,
        bool planned = false) =>
        new Walk(pieces, job, new(Reversible: true, int.MaxValue, planned), null).Run();

    // How a walk treats its pieces: whether a line may be cut from either end, how many recent
    // parts' heat the estimate sums, and whether the pieces are a planned (strided) spread.
    private readonly record struct WalkOptions(bool Reversible, int MaxDeposits, bool Planned);

    private readonly record struct Choice(int Piece, bool Reversed, bool Jump);

    // One walk over the pieces: where the tool is, what is cut and the heat it left.
    private sealed class Walk
    {
        private readonly int[][] pieces;
        private readonly CuttingHeatJob job;
        private readonly WalkOptions options;
        private readonly bool movedBefore;
        private readonly WalkState state;
        private readonly HeatEstimate estimate;
        private Vector position;
        private int lastPiece = -1;
        private int lastPart;
        private bool moved;

        internal Walk(int[][] pieces, CuttingHeatJob job, WalkOptions options, CuttingHeatReplan replan)
        {
            this.pieces = pieces;
            this.job = job;
            this.options = options;
            var cutBefore = replan?.CutBefore ?? [];
            movedBefore = replan?.MovedBefore ?? false;
            state = new WalkState(pieces, job.Items, job.Prerequisites, cutBefore);
            estimate = new HeatEstimate(job.Heat, options.MaxDeposits);
            var replayed = replan?.Origin ?? default;
            foreach (var part in cutBefore)
            {
                var item = job.Items[part];
                var travel = estimate.TravelSeconds(replayed.DistanceTo(item.Arrival));
                // The jumps are the order's own, which stand for these parts.
                estimate.Cut(item, travel + estimate.RaiseTime(item, replan.Jumps?.Contains(part) == true, travel));
                replayed = item.Exit;
            }
            position = job.Start;
            lastPart = cutBefore.Count != 0 ? cutBefore[^1] : -1;
        }

        private double Limit => job.Heat.StartLimit;

        // Whether this walk's jumps are sure to be cut head up. Until the heat moves the order, Run may
        // still return the plain one with no jumps, so a raise must not pass for cooling time yet. A
        // jump made before then that stands after all is left out of the clock.
        private bool JumpsStand => moved || movedBefore || options.Planned;

        // The raise time the clock counts for a move to a part.
        private double RaiseTime(int part, bool jump, double travel) =>
            estimate.RaiseTime(state.Items[part], jump && JumpsStand, travel);

        // The temperature where the part is entered, when the tool gets there.
        private double TemperatureOnArrival(int part, double travel, bool jump) =>
            estimate.TemperatureAt(state.Items[part].Arrival, estimate.Time + travel + RaiseTime(part, jump, travel));

        // Whether a jump to the part would arrive later than a head-down move as long, so its
        // temperature depends on the crossing test. Never with no measured raise time, and not for a
        // move long enough to take the safety raise either way.
        private bool JumpArrivesLater(int part, double travel) =>
            state.Items[part].CanRaise && RaiseTime(part, true, travel) > RaiseTime(part, false, travel);

        internal (int[] Order, int[] Jumps, bool Moved) Run()
        {
            var plain = (pieces.SelectMany(piece => piece).ToArray(), Array.Empty<int>(), false);
            var order = new List<int>(pieces.Sum(piece => piece.Length));
            var jumps = new List<int>();
            for (var step = 0; step < pieces.Length; step++)
            {
                job.Token.ThrowIfCancellationRequested();
                if ((Successor() ?? Nearest()) is not { } next)
                    return plain; // A prerequisite outside any piece: keep the plain order.
                var parts = next.Reversed ? pieces[next.Piece].Reverse().ToArray() : pieces[next.Piece];
                if (next.Jump)
                    jumps.Add(parts[0]);
                // Only the move to the piece's first part can be a jump; one inside a line is head-down
                // unless it is long enough for the safety raise.
                var jump = next.Jump;
                foreach (var part in parts)
                {
                    var item = job.Items[part];
                    var travel = estimate.TravelSeconds(position.DistanceTo(item.Arrival));
                    estimate.Cut(item, travel + RaiseTime(part, jump, travel));
                    jump = false;
                    order.Add(part);
                    position = item.Exit;
                    lastPart = part;
                }
                state.Finish(next.Piece);
                lastPiece = next.Piece;
            }
            // The crossing test alone never moves the plain order: its legs are the search's to judge.
            // A planned order's jumps are its own, so they stand.
            return moved || movedBefore || options.Planned && jumps.Count != 0
                ? (order.ToArray(), jumps.ToArray(), moved) : plain;
        }

        // The plain order's next piece, when it is ready, under the limit and reached without crossing
        // a part already cut; moved is set when it is over the limit.
        private Choice? Successor()
        {
            var next = state.NextAfter(lastPiece);
            if (next < 0 || !state.Ready(next))
                return null;
            var reversed = options.Reversible && state.NearerEnd(next, position);
            var first = state.First(next, reversed);
            var item = state.Items[first];
            var travel = estimate.TravelSeconds(position.DistanceTo(item.Arrival));
            var plainLeg = next == lastPiece + 1 && !reversed;
            bool? crosses = null;
            bool Crosses() => crosses ??= state.Crosses(position, item.Arrival, lastPart, first,
                options.Planned ? -1 : plainLeg ? next : -1);
            // Only a planned order jumps from here, so only it is read as arriving after a raise.
            var jump = options.Planned && JumpArrivesLater(first, travel) && Crosses();
            if (TemperatureOnArrival(first, travel, jump) > Limit)
            {
                moved = true;
                return null;
            }
            // Taken here only head-down; a leg across cut parts is weighed against the others. The
            // plain order's own leg is as the plain order would cut it but for the parts this order
            // cut ahead of it, and those cut before a replan, which the plain order did not know.
            if (!Crosses())
                return new Choice(next, reversed, false);
            return options.Planned && item.CanRaise ? new Choice(next, reversed, true) : null;
        }

        // The nearest ready piece under the limit, a raise counted at its time; else the coolest.
        // Pieces whose first part cannot take a raise and is reached across cut parts come last.
        private Choice? Nearest()
        {
            var limit = Limit;
            var candidates = new List<(int Piece, bool Reversed, int First, double Travel)>();
            foreach (var piece in state.Remaining())
            {
                if (!state.Ready(piece))
                    continue;
                foreach (var reversed in options.Reversible && state.Pieces[piece].Length > 1 ? [false, true] : new[] { false })
                {
                    var first = state.First(piece, reversed);
                    candidates.Add((piece, reversed, first,
                        estimate.TravelSeconds(position.DistanceTo(state.Items[first].Arrival))));
                }
            }
            if (candidates.Count == 0)
                return null;
            candidates.Sort((a, b) => a.Travel != b.Travel ? a.Travel.CompareTo(b.Travel)
                : a.Piece != b.Piece ? a.Piece.CompareTo(b.Piece) : a.Reversed.CompareTo(b.Reversed));
            var temperatures = new double[candidates.Count];
            var known = new bool[candidates.Count];
            double Temperature(int index)
            {
                if (!known[index])
                {
                    var c = candidates[index];
                    // The crossing test runs here only where a raise would change the reading.
                    temperatures[index] = TemperatureOnArrival(c.First, c.Travel,
                        JumpArrivesLater(c.First, c.Travel) && Kind(index) == 1);
                    known[index] = true;
                }
                return temperatures[index];
            }
            // 0: reached head-down, 1: a jump, 2: blocked (crosses cut parts, cannot be raised).
            var kinds = new int[candidates.Count];
            int Kind(int index)
            {
                if (kinds[index] == 0)
                {
                    var c = candidates[index];
                    kinds[index] = !state.Crosses(position, state.Items[c.First].Arrival, lastPart, c.First) ? 1
                        : state.Items[c.First].CanRaise ? 2 : 3;
                }
                return kinds[index] - 1;
            }
            Choice Take(int index) => new(candidates[index].Piece, candidates[index].Reversed, Kind(index) == 1);

            var best = -1;
            var bestCost = double.PositiveInfinity;
            var blockedCool = -1;
            for (var i = 0; i < candidates.Count && candidates[i].Travel < bestCost; i++)
            {
                if (Temperature(i) > limit)
                    continue;
                var kind = Kind(i);
                if (kind == 2)
                {
                    if (blockedCool < 0)
                        blockedCool = i;
                    continue;
                }
                var cost = candidates[i].Travel + estimate.RaiseCost(
                    state.Items[candidates[i].First], kind == 1, candidates[i].Travel);
                if (cost < bestCost)
                    (best, bestCost) = (i, cost);
            }
            if (best >= 0)
                return Take(best);
            // None under the limit can be reached: the coolest that can, nearest first on ties.
            var byTemperature = Enumerable.Range(0, candidates.Count).OrderBy(Temperature).ThenBy(i => i).ToArray();
            foreach (var index in byTemperature)
                if (Kind(index) != 2)
                    return Take(index);
            return Take(blockedCool >= 0 ? blockedCool : byTemperature[0]);
        }
    }

    // The pieces cut so far and the parts in them, for readiness and the crossing test.
    private sealed class WalkState
    {
        private readonly bool[] done;
        private readonly bool[] cutParts;
        private readonly HashSet<int> inWalk;
        private readonly IReadOnlyList<IReadOnlyCollection<int>> prerequisites;
        private readonly Box[] boxes;
        private readonly List<int> finished = [];
        private readonly IReadOnlyList<int> cutBefore;
        private int firstRemaining;

        internal WalkState(int[][] pieces, IReadOnlyList<CuttingHeatItem> items,
            IReadOnlyList<IReadOnlyCollection<int>> prerequisites, IReadOnlyList<int> cutBefore)
        {
            this.cutBefore = cutBefore;
            Pieces = pieces;
            Items = items;
            this.prerequisites = prerequisites;
            done = new bool[pieces.Length];
            cutParts = new bool[items.Count];
            inWalk = pieces.SelectMany(piece => piece).ToHashSet();
            boxes = pieces.Select(piece => piece.Length == 1 ? items[piece[0]].Extent
                : piece.Select(part => items[part].Extent).ToList().GetBoundingBox()).ToArray();
        }

        internal int[][] Pieces { get; }

        internal IReadOnlyList<CuttingHeatItem> Items { get; }

        internal void Finish(int piece)
        {
            done[piece] = true;
            foreach (var part in Pieces[piece])
                cutParts[part] = true;
            finished.Add(piece);
            while (firstRemaining < done.Length && done[firstRemaining])
                firstRemaining++;
        }

        internal IEnumerable<int> Remaining()
        {
            for (var piece = firstRemaining; piece < done.Length; piece++)
                if (!done[piece])
                    yield return piece;
        }

        // The first piece not yet cut after the given one in the plain order, or -1.
        internal int NextAfter(int piece)
        {
            for (var next = System.Math.Max(piece + 1, firstRemaining); next < done.Length; next++)
                if (!done[next])
                    return next;
            return -1;
        }

        // Whether every prerequisite of the piece's parts, other than its own, is cut.
        internal bool Ready(int piece)
        {
            if (prerequisites == null)
                return true;
            var parts = Pieces[piece];
            foreach (var part in parts)
                foreach (var prerequisite in prerequisites[part])
                    if (!cutParts[prerequisite] && inWalk.Contains(prerequisite) && Array.IndexOf(parts, prerequisite) < 0)
                        return false;
            return true;
        }

        internal bool NearerEnd(int piece, Vector position)
        {
            var parts = Pieces[piece];
            return parts.Length > 1
                && position.DistanceTo(Items[parts[^1]].Arrival) < position.DistanceTo(Items[parts[0]].Arrival);
        }

        internal int First(int piece, bool reversed) => reversed ? Pieces[piece][^1] : Pieces[piece][0];

        // Whether the straight move passes over the cut extent of a part already cut, other than
        // the part it leaves and the part it reaches; with an index of the plain order, only parts
        // cut after it in that order count, besides those cut before the walk.
        internal bool Crosses(Vector from, Vector to, int leaving, int reaching, int inOrderBefore = -1)
        {
            foreach (var part in cutBefore)
                if (part != leaving && part != reaching && SegmentHitsBox(from, to, Items[part].Extent))
                    return true;
            foreach (var piece in finished)
            {
                if (piece < inOrderBefore)
                    continue;
                if (!SegmentHitsBox(from, to, boxes[piece]))
                    continue;
                foreach (var part in Pieces[piece])
                    if (part != leaving && part != reaching && SegmentHitsBox(from, to, Items[part].Extent))
                        return true;
            }
            return false;
        }
    }

    // Liang-Barsky clipping of the segment against the box.
    internal static bool SegmentHitsBox(Vector from, Vector to, Box box)
    {
        var t0 = 0.0;
        var t1 = 1.0;
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        return Clip(-dx, from.X - box.Left) && Clip(dx, box.Right - from.X)
            && Clip(-dy, from.Y - box.Bottom) && Clip(dy, box.Top - from.Y);

        bool Clip(double p, double q)
        {
            if (System.Math.Abs(p) < 1e-12)
                return q >= 0;
            var r = q / p;
            if (p < 0)
            {
                if (r > t1)
                    return false;
                if (r > t0)
                    t0 = r;
            }
            else
            {
                if (r < t0)
                    return false;
                if (r < t1)
                    t1 = r;
            }
            return true;
        }
    }

    /// <summary>
    /// A cheap stand-in for <see cref="PlateHeatSimulation"/> for choosing an order: each cut part
    /// leaves a Gaussian blob of the heat its cut put in (absorbed power times its torch-on time),
    /// as wide as the part to begin with, widening as the heat conducts (4αΔt) and fading with the
    /// loss from both faces. Torch-on time is the part's cut length at the outside feed plus its
    /// pierces; travel runs at the rapid rate, plus the head raise when the cut times set its time
    /// (<see cref="RaiseTime"/>). It ignores kerfs, dropped slugs and the support bed.
    /// Like the grid model, its temperatures are relative, for comparing orders.
    /// </summary>
    internal sealed class HeatEstimate
    {
        /// <summary>
        /// The most recent parts whose heat is summed; older blobs have spread into a near-uniform
        /// background that hardly changes which part is next.
        /// </summary>
        internal const int MaxDeposits = 200;

        private readonly Queue<Deposit> deposits = new();
        private readonly double diffusivity;
        private readonly double heatCapacity;
        private readonly double loss;
        private readonly double squareMeters;
        private readonly double absorbedPower;
        private readonly double feedRate;
        private readonly double rapidRate;
        private readonly double pierceSeconds;
        private readonly double raiseSeconds;
        private readonly bool raiseMeasured;
        private readonly double longRaiseSeconds; // Travel past this takes the safety raise; 0 for never.
        private readonly int maxDeposits;

        internal HeatEstimate(CuttingHeat heat, int maxDeposits = MaxDeposits)
        {
            this.maxDeposits = maxDeposits;
            var thermal = heat.Thermal;
            var meters = thermal.MetersPerUnit;
            var material = thermal.Material;
            diffusivity = material.Diffusivity / (meters * meters);
            heatCapacity = material.Density * material.SpecificHeat * thermal.Thickness * meters;
            loss = 2 * thermal.SurfaceCoefficient / heatCapacity;
            squareMeters = meters * meters;
            absorbedPower = thermal.AbsorbedPower;
            var perSecond = thermal.Units == Units.Millimeters ? 1.0 : 1.0 / 60;
            feedRate = heat.Times.Feedrate * perSecond;
            rapidRate = heat.Times.RapidTravelRate * perSecond;
            pierceSeconds = System.Math.Max(0, heat.Times.PierceTime.TotalSeconds);
            raiseSeconds = System.Math.Max(0, heat.Times.HeadRaiseTime?.TotalSeconds ?? DefaultRaiseSeconds);
            raiseMeasured = heat.Times.HeadRaiseTime != null;
            // The tolerance RaisedRapids.MarkLongRapids allows, so a move of just the distance takes none.
            longRaiseSeconds = raiseMeasured && heat.LongRapidRaiseDistance > 0
                ? (heat.LongRapidRaiseDistance + OpenNest.Math.Tolerance.Epsilon) / rapidRate : 0;
        }

        /// <summary>
        /// The seconds a move's head raise is taken to cost: for a jump, and, when the machine's own
        /// raise time is known, for any move long enough to take the safety raise too, unless the part
        /// cannot carry its mark.
        /// </summary>
        internal double RaiseCost(CuttingHeatItem item, bool jump, double travelSeconds) =>
            jump || item.TakesSafetyRaise && longRaiseSeconds > 0 && travelSeconds > longRaiseSeconds ? raiseSeconds : 0;

        /// <summary>
        /// The seconds a move's head raise adds to the clock, while the sheet cools:
        /// <see cref="RaiseCost"/> when the machine's own raise time is known, else zero, since the
        /// stand-in <see cref="DefaultRaiseSeconds"/> only ranks jumps.
        /// </summary>
        internal double RaiseTime(CuttingHeatItem item, bool jump, double travelSeconds) =>
            raiseMeasured ? RaiseCost(item, jump, travelSeconds) : 0;

        /// <summary>Seconds into the cut, after the parts cut so far.</summary>
        internal double Time { get; private set; }

        internal double TravelSeconds(double distance) => distance / rapidRate;

        internal double TorchSeconds(CuttingHeatItem item) =>
            System.Math.Max(0, item.CutLength) / feedRate + System.Math.Max(0, item.Pierces) * pierceSeconds;

        /// <summary>Takes <paramref name="travelSeconds"/> to reach the part, any raise included, then cuts it, laying down its heat.</summary>
        internal void Cut(CuttingHeatItem item, double travelSeconds)
        {
            var torch = TorchSeconds(item);
            Time += travelSeconds + torch;
            if (torch <= 0)
                return;
            if (deposits.Count == maxDeposits)
                deposits.Dequeue();
            var extent = item.Extent;
            deposits.Enqueue(new(extent.Center, absorbedPower * torch, Time,
                (extent.Width * extent.Width + extent.Length * extent.Length) / 4));
        }

        /// <summary>The estimated temperature rise, in °C, at <paramref name="at"/> and <paramref name="time"/>.</summary>
        internal double TemperatureAt(Vector at, double time)
        {
            var total = 0.0;
            foreach (var deposit in deposits)
            {
                var elapsed = System.Math.Max(0, time - deposit.Time);
                var spread2 = 4 * diffusivity * elapsed + deposit.Spread2;
                if (spread2 <= 0)
                    continue;
                var dx = at.X - deposit.Center.X;
                var dy = at.Y - deposit.Center.Y;
                total += deposit.Energy / (heatCapacity * System.Math.PI * spread2 * squareMeters)
                    * System.Math.Exp(-(dx * dx + dy * dy) / spread2 - loss * elapsed);
            }
            return total;
        }

        private readonly record struct Deposit(Vector Center, double Energy, double Time, double Spread2);
    }
}
