using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Converters;
using OpenNest.Geometry;

namespace OpenNest.Engine.Fill
{
    /// <summary>
    /// Pushes a group of selected parts apart until every constrained pair
    /// (selected↔selected and selected↔obstacle) reaches a target part-to-part
    /// spacing, with the plate work area and all non-selected parts as hard
    /// boundaries. The inverse of <see cref="Compactor"/>: it grows gaps instead
    /// of closing them.
    /// <para>
    /// Input with overlaps is accepted for safe direct separation; unresolved
    /// overlaps remain in the violation report. Moves are straight-line only —
    /// a pair that requires routing around a blocker remains unresolved.
    /// Each sheet-edge strip grows with the spacing: a part's box stays at least
    /// half the target spacing from the plate edge, and never inside the
    /// plate's EdgeSpacing, so the strip holds as much material per cut as a
    /// web between two parts.
    /// </para>
    /// <para>
    /// Mover policy: both parts of a violated selected pair move apart, sharing
    /// the push, and either takes the rest when the other is blocked, so no
    /// selected part is an anchor. Nonselected parts never move.
    /// </para>
    /// <para>
    /// A selection that repeats on a lattice skips the pair search: its lattice
    /// is stretched per axis instead, so the pattern is kept (ExpanderPattern.cs).
    /// </para>
    /// <para>
    /// When the pair search gains nothing, the selection is opened axis by axis
    /// where it has room (ExpanderSweep.cs).
    /// </para>
    /// </summary>
    public static partial class Expander
    {
        public sealed class Options
        {
            /// <summary>First spacing probed by the search; also the floor for the doubling step.</summary>
            public double InitialStep = 1.0;

            /// <summary>Bisection stops once the achievable spacing is known within this tolerance.</summary>
            public double Tolerance = 0.01;

            /// <summary>Relaxation iteration cap per separation run.</summary>
            public int MaxIterations = 100;

            /// <summary>Upper bound for the spacing search. 0 = auto (work-area diagonal).</summary>
            public double MaxSpacing = 0;
        }

        public sealed class Violation
        {
            public Part A;
            public Part B; // null for an invalid work-area pose

            /// <summary>Signed clearance for a pair, or negative overshoot
            /// for an invalid work-area pose. Sub-grid uncertain material uses a
            /// negative marker, not a measured penetration depth.</summary>
            public double Achieved;

            /// <summary>True when a work-area edge, not a part, blocked the last needed move.</summary>
            public bool BlockedByEdge;
        }

        public sealed class Result
        {
            /// <summary>
            /// Minimum part-to-part clearance the returned layout satisfies,
            /// never below zero. 0 with violations means the layout was only
            /// cleaned up as far as possible or still has invalid input (such as
            /// a selected part outside the work area), not opened up.
            /// </summary>
            public double AchievedSpacing;

            /// <summary>True when the run was canceled; no positions were changed.</summary>
            public bool Canceled;

            /// <summary>Pairs still below the attempted spacing and invalid
            /// work-area poses, including unresolved negative clearances when no
            /// positive target was feasible.</summary>
            public List<Violation> Violations = new();

            /// <summary>True when the selection repeated on a lattice and was
            /// stretched as one pattern rather than pushed apart pair by pair.</summary>
            public bool KeptPattern;

            /// <summary>True when a kept pattern had room to spread and moved.</summary>
            public bool PatternMoved;

            /// <summary>The gap opened along X when the selection was opened axis
            /// by axis; null when X did not open or another search ran.</summary>
            public double? SpacingX;

            /// <summary>As <see cref="SpacingX"/>, along Y.</summary>
            public double? SpacingY;
        }

        /// <summary>Per-call test checkpoints; no process-global mutable hook.</summary>
        internal enum Checkpoint
        {
            AfterScratchMove,
            AfterSuccessfulProbe,
            AfterPairPass,
            BeforeApply,
        }

        internal static Result ExpandObserved(
            List<Part> selected, Plate plate, Options options,
            Action<Checkpoint> observer, CancellationToken token = default
        ) => ExpandCore(selected, plate, options, token, observer);

        /// <summary>
        /// Raises the part-to-part spacing of the selection as far as the plate
        /// and its other parts allow, applying the best spacing found. Plate
        /// PartSpacing/EdgeSpacing are not modified; each edge strip keeps at least
        /// its EdgeSpacing and grows to half the target spacing beyond that.
        /// Mutates <paramref name="selected"/> locations only after the final
        /// proposal passes validation; failed individual probes and cancellation
        /// leave all live locations unchanged. A completed run can apply safe
        /// partial separation and report any remaining violations.
        /// </summary>
        public static Result Expand(
            List<Part> selected,
            Plate plate,
            Options options = null,
            CancellationToken token = default
        ) => ExpandCore(selected, plate, options, token, null);

        private static Result ExpandCore(
            List<Part> selected,
            Plate plate,
            Options options,
            CancellationToken token,
            Action<Checkpoint> observer
        )
        {
            if (plate == null)
                throw new ArgumentNullException(nameof(plate));
            if (selected == null || selected.Count < 2)
                throw new ArgumentException(
                    "Expand requires at least two selected parts.",
                    nameof(selected)
                );
            if (selected.Any(p => !plate.Parts.Contains(p)))
                throw new ArgumentException(
                    "All selected parts must belong to the plate.",
                    nameof(selected)
                );

            var opt = options ?? new Options();
            var result = new Result();
            SeparationContext context;
            try
            {
                context = SeparationContext.Prepare(selected, plate, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                result.Canceled = true;
                return result;
            }
            var entry = context.Positions(); // all parts; movers are [0, count)

            double sMin;
            try
            {
                sMin = MinimumPairClearance(context, entry, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                result.Canceled = true;
                return result;
            }
            result.AchievedSpacing = System.Math.Max(0, sMin);

            if (token.IsCancellationRequested)
            {
                result.Canceled = true;
                return result;
            }

            var stretched = StretchPattern(context, entry, selected, sMin, opt, token);
            if (stretched != null)
                return stretched;

            var sGood = sMin;
            var cap = opt.MaxSpacing > 0 ? opt.MaxSpacing : context.SpacingCap;
            double hi; // first spacing that failed; double.NaN = none yet

            (bool Converged, List<Vector> Positions) Probe(double spacing)
            {
                var attempt = Separate(context, entry, spacing, opt.MaxIterations, token, observer);
                if (attempt.Converged)
                    observer?.Invoke(Checkpoint.AfterSuccessfulProbe);
                return (attempt.Converged, attempt.Positions);
            }

            // Doubling phase: commit every spacing that converges. The cap gets
            // its own probe even when the step jumps past it, and no spacing is
            // probed twice.
            var s = System.Math.Max(opt.InitialStep, 2 * System.Math.Max(0, sGood));
            hi = double.NaN;

            while (true)
            {
                if (s > cap)
                {
                    if (cap > sGood + opt.Tolerance)
                        s = cap;
                    else
                        break;
                }

                if (s <= sGood + opt.Tolerance)
                    break;

                if (token.IsCancellationRequested)
                {
                    result.Canceled = true;
                    return result;
                }

                var probe = Probe(s);
                if (token.IsCancellationRequested)
                {
                    result.Canceled = true;
                    return result;
                }

                if (probe.Converged)
                {
                    sGood = s;
                    if (sGood >= cap)
                        break;
                    s = System.Math.Max(s * 2, sGood + opt.Tolerance);
                }
                else
                {
                    hi = s;
                    break;
                }
            }

            // Bisection between the last spacing that converged and the first that failed.
            if (!double.IsNaN(hi))
            {
                var lo = System.Math.Max(0, sGood);
                while (hi - lo > opt.Tolerance)
                {
                    if (token.IsCancellationRequested)
                    {
                        result.Canceled = true;
                        return result;
                    }

                    var mid = (lo + hi) / 2;
                    var midProbe = Probe(mid);
                    if (token.IsCancellationRequested)
                    {
                        result.Canceled = true;
                        return result;
                    }
                    if (midProbe.Converged)
                        lo = mid;
                    else
                        hi = mid;
                }
                sGood = lo;
            }

            // The pair search gained nothing on a packed selection: open whichever
            // axis still has room.
            if (sMin > 0 && sGood <= sMin + opt.Tolerance && IsPacked(plate, sMin)
                && context.WorkAreaViolations(entry).Count == 0)
            {
                var swept = SweepAxes(context, entry, selected, opt, token);
                if (swept != null)
                    return swept;
            }

            // Finalize: re-separate at the applied spacing from the entry state.
            // Deterministic, so this reproduces any committed probe exactly; when
            // sGood was never probed (overlapping entry) it still performs the
            // best-effort cleanup and yields the violation report.
            var final = Separate(context, entry, System.Math.Max(0, sGood), opt.MaxIterations, token, observer);

            observer?.Invoke(Checkpoint.BeforeApply);
            if (token.IsCancellationRequested)
            {
                result.Canceled = true;
                return result;
            }

            var positions = final.Positions;
            // Floors belong to this public operation, not to any individual probe.
            // A failed final check leaves every live part untouched.
            if (!context.MeetsEntryFloors(positions, entry, System.Math.Max(0, sGood)))
                throw new InvalidOperationException("Expand proposal violates an entry clearance floor.");

            double measured;
            try
            {
                measured = MinimumPairClearance(context, positions, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                result.Canceled = true;
                return result;
            }
            if (token.IsCancellationRequested)
            {
                result.Canceled = true;
                return result;
            }
            Apply(selected, entry, positions);

            result.AchievedSpacing = final.Violations.Any(v => v.B == null)
                ? 0
                : System.Math.Max(0, System.Math.Min(System.Math.Max(0, sGood), measured));
            result.Violations = final.Violations;
            return result;
        }

        /// <summary>
        /// Relaxes the given parts apart to a fixed target spacing against the
        /// plate. Works on scratch positions; the caller applies them. Exposed
        /// for testing and for callers that manage their own spacing search.
        /// </summary>
        public static (bool Converged, List<Vector> Positions, List<Violation> Violations) Separate(
            List<Part> selected,
            Plate plate,
            double spacing,
            int maxIterations = 100,
            CancellationToken token = default
        )
        {
            SeparationContext context;
            try
            {
                context = SeparationContext.Prepare(selected, plate, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return (false, selected.Select(p => p.Location).ToList(), new List<Violation>());
            }
            var positions = context.Positions();
            return Separate(context, positions, spacing, maxIterations, token, null);
        }

        internal static (bool Converged, List<Vector> Positions, List<Violation> Violations) SeparateObserved(
            List<Part> selected, Plate plate, double spacing,
            Action<Checkpoint> observer, int maxIterations = 100,
            CancellationToken token = default)
        {
            var context = SeparationContext.Prepare(selected, plate, token);
            return Separate(context, context.Positions(), spacing, maxIterations, token, observer);
        }

        private static void Apply(List<Part> selected, List<Vector> from, List<Vector> to)
        {
            // Only movers occupy [0, selected.Count); walls never move.
            for (var i = 0; i < selected.Count; i++)
            {
                var delta = to[i] - from[i];
                if (delta.X != 0 || delta.Y != 0)
                    selected[i].Offset(delta);
            }
        }

        /// <summary>How far past its trigger a push carries: absorbs the clearance
        /// kernel's tessellation error so the applied spacing holds against the
        /// production validators.</summary>
        private const double Margin = 0.002;

        private static double MinimumPairClearance(
            SeparationContext context, List<Vector> positions, CancellationToken token)
        {
            var min = double.MaxValue;

            foreach (var pair in context.Pairs)
            {
                token.ThrowIfCancellationRequested();
                // A clamp keep-out is a hard edge, not a part gap: only material
                // inside it lowers the spacing.
                if (context.ProvesClearance(pair, positions, pair.Clamp ? 0 : min))
                    continue;
                var (distance, _) = context.PairClearance(pair.IndexA, pair.IndexB, positions);
                if (pair.Clamp && distance >= 0)
                    continue;
                if (distance < min)
                    min = distance;
            }

            return min == double.MaxValue ? 0 : min;
        }

        private static (bool Converged, List<Vector> Positions, List<Violation> Violations) Separate(
            SeparationContext context,
            List<Vector> start,
            double spacing,
            int maxIterations,
            CancellationToken token,
            Action<Checkpoint> observer
        )
        {
            var positions = new List<Vector>(start);
            var violations = new List<Violation>();
            var epsMove = 1e-4;

            var iterationLimit = maxIterations < 1 ? 1 : maxIterations;

            for (var iteration = 0; iteration < iterationLimit; iteration++)
            {
                if (token.IsCancellationRequested)
                    return (false, start, violations);

                // Retry every pair on the next pass if another blocker moved;
                // a complete pass without progress stops genuinely pinned layouts.
                var moved = 0.0;

                // Edge strips first: a part closer to the sheet edge than half the
                // spacing moves inward, so pair pushes then open around it.
                for (var i = 0; i < context.MoverCount; i++)
                {
                    var applied = PushFromEdge(context, positions, i, spacing, epsMove);
                    if (applied > 0)
                    {
                        moved += applied;
                        observer?.Invoke(Checkpoint.AfterScratchMove);
                        if (token.IsCancellationRequested)
                            return (false, start, violations);
                    }
                }

                foreach (var pair in context.Pairs)
                {
                    if (token.IsCancellationRequested)
                        return (false, start, violations);
                    var pairSpacing = pair.SpacingAt(spacing);
                    if (context.ProvesClearance(pair, positions, pairSpacing))
                        continue;
                    var (distance, directionA) = context.PairClearance(
                        pair.IndexA,
                        pair.IndexB,
                        positions
                    );

                    // Trigger at the user spacing, not the internal margin: a
                    // pair already at the requested spacing must not be nudged,
                    // or feasible layouts at the ceiling (every pair exactly at
                    // spacing) would oscillate forever. The margin only sets how
                    // far past the trigger a push carries, absorbing tessellation
                    // error in the measurement.
                    if (distance >= pairSpacing)
                        continue;

                    // Mover policy: a selected/nonselected pair moves its selected
                    // part; nonselected parts are walls. A pair of selected parts
                    // shares the push: the later part takes half, the earlier part
                    // the rest, and the later part any rest its partner had no room
                    // for. So no selected part is an anchor, and the selection opens
                    // about its middle instead of away from its first part.
                    // Partial progress keeps the pair live: its blockers may move
                    // away in later iterations and unblock the rest. The final sweep
                    // remeasures all pairs. Every share runs until the pair reaches its
                    // full target, not just the trigger: a half push lands just past the
                    // trigger, and stopping there would leave a part squeezed between two
                    // short gaps to ping-pong while its partners never move.
                    foreach (var (moverIndex, share) in Shares(pair))
                    {
                        var applied = Push(context, positions, pair, moverIndex, distance, directionA,
                            (pairSpacing + Margin - distance) * share, spacing, epsMove);
                        if (applied > 0)
                        {
                            moved += applied;
                            observer?.Invoke(Checkpoint.AfterScratchMove);
                            if (token.IsCancellationRequested)
                                return (false, start, violations);
                            (distance, directionA) = context.PairClearance(pair.IndexA, pair.IndexB, positions);
                        }
                        if (distance >= pairSpacing + Margin - epsMove)
                            break;
                    }
                }

                observer?.Invoke(Checkpoint.AfterPairPass);
                if (token.IsCancellationRequested)
                    return (false, start, violations);
                if (moved < epsMove)
                    break;
            }

            // Honest verdict: stuck bookkeeping and the internal margin can both
            // let a pair read as satisfied mid-loop while a later pair move
            // un-does it (oscillation). Re-measure every constrained pair at the
            // final positions once; the violations this sweep finds are the
            // report, and any violation makes the run non-converged.
            violations.Clear();
            foreach (var pair in context.Pairs)
            {
                if (token.IsCancellationRequested)
                    return (false, start, violations);
                var pairSpacing = pair.SpacingAt(spacing);
                if (context.ProvesClearance(pair, positions, pairSpacing))
                    continue;
                var (distance, directionA) = context.PairClearance(
                    pair.IndexA,
                    pair.IndexB,
                    positions
                );

                if (distance >= pairSpacing)
                    continue;

                var need = pairSpacing + Margin - distance;
                // Only an actual first work-area limit is an edge blocker.
                // An available move at the iteration budget, or a part/floor
                // limiting first, is not evidence of an edge obstruction. A
                // shared pair is edge-blocked only when each of its movers is.
                var blockedByEdge = true;
                foreach (var moverIndex in pair.Shared ? new[] { pair.IndexB, pair.IndexA } : new[] { pair.Mover })
                {
                    var attempt = Attempt(context, positions, pair, moverIndex, distance, directionA, need,
                        spacing, epsMove);
                    blockedByEdge &= attempt.EdgeLimited && !attempt.PartLimited
                        && attempt.Applied < need - epsMove;
                }
                violations.Add(
                    new Violation
                    {
                        A = context.PartOf(pair.IndexA),
                        B = context.PartOf(pair.IndexB),
                        Achieved = distance,
                        BlockedByEdge = blockedByEdge,
                    }
                );
            }

            violations.AddRange(context.WorkAreaViolations(positions));
            // An edge strip short of half the spacing fails the probe but is not a
            // violation: the edge is no part, and the strip never counts toward the
            // reported spacing.
            var edgesHold = true;
            for (var i = 0; i < context.MoverCount && edgesHold; i++)
                edgesHold = context.EdgeShortfall(i, positions[i], spacing).DistanceTo(Vector.Zero) <= EdgeTolerance;
            return (violations.Count == 0 && edgesHold, positions, violations);
        }

        /// <summary>How far short of its edge limit a part may sit and still hold it.</summary>
        private const double EdgeTolerance = 1e-6;

        /// <summary>Moves a part that sits closer to the sheet edge than half the
        /// spacing straight inward on the scratch positions, as far as material and
        /// every pair floor allow; returns the distance moved.</summary>
        private static double PushFromEdge(
            SeparationContext context, List<Vector> positions, int mover, double spacing, double epsMove)
        {
            var shortfall = context.EdgeShortfall(mover, positions[mover], spacing);
            var length = shortfall.DistanceTo(Vector.Zero);
            if (length <= EdgeTolerance)
                return 0;

            var start = positions[mover];
            var direction = shortfall / length;
            var need = length + 2 * EdgeTolerance;
            var room = context.ClipToMaterial(mover, positions,
                direction, context.ClipToWorkArea(mover, start, direction, need, spacing));
            if (room <= epsMove)
                return 0;
            if (!context.MaintainsValidity(mover, start + direction * room, positions, null, 0, spacing))
            {
                var lo = 0.0;
                var hi = room;
                for (var bisect = 0; bisect < 24 && hi - lo > 1e-6; bisect++)
                {
                    var mid = (lo + hi) / 2;
                    if (context.MaintainsValidity(mover, start + direction * mid, positions, null, 0, spacing))
                        lo = mid;
                    else
                        hi = mid;
                }
                room = lo;
                if (room <= epsMove)
                    return 0;
            }
            positions[mover] = start + direction * room;
            return room;
        }

        // Shares of a pair's shortfall, in order: a lone mover takes it all; a pair of
        // selected parts splits it, then the later part retries what is left.
        private static readonly (bool Later, double Share)[] SharedShares =
            { (true, 0.5), (false, 1.0), (true, 1.0) };

        private static IEnumerable<(int Mover, double Share)> Shares(Pair pair)
        {
            if (!pair.Shared)
            {
                yield return (pair.Mover, 1.0);
                yield break;
            }
            foreach (var (later, share) in SharedShares)
                yield return (later ? pair.IndexB : pair.IndexA, share);
        }

        /// <summary>Moves <paramref name="mover"/> away from its partner by up to
        /// <paramref name="need"/> on the scratch positions; returns the distance moved.</summary>
        private static double Push(
            SeparationContext context, List<Vector> positions, Pair pair, int mover,
            double distance, Vector directionA, double need, double spacing, double epsMove)
        {
            if (need <= epsMove)
                return 0;
            var attempt = Attempt(context, positions, pair, mover, distance, directionA, need, spacing, epsMove);
            if (attempt.Applied > 0)
                positions[mover] = attempt.Proposal;
            return attempt.Applied;
        }

        private static (double Applied, Vector Proposal, bool EdgeLimited, bool PartLimited) Attempt(
            SeparationContext context, List<Vector> positions, Pair pair, int mover,
            double distance, Vector directionA, double need, double spacing, double epsMove)
        {
            // Clearance direction translates A away from B; a mover on the B side
            // travels the opposite way.
            var direction = mover == pair.IndexA ? directionA : -directionA;

            // A zero-distance hole contact can have an ambiguous nearest-boundary
            // fallback. Only if the normal candidate makes no safe progress, retry
            // its opposite through the same path, floor and active-improvement checks.
            var attempt = ProposeMove(context, positions, pair, mover, distance, direction, need, spacing, epsMove);
            if (attempt.Applied <= 0 && distance <= 1e-7)
            {
                var opposite = ProposeMove(context, positions, pair, mover, distance, -direction, need, spacing, epsMove);
                if (opposite.Applied > attempt.Applied)
                    attempt = opposite;
            }
            return attempt;
        }

        private static (double Applied, Vector Proposal, bool EdgeLimited, bool PartLimited) ProposeMove(
            SeparationContext context, List<Vector> positions, Pair pair, int mover,
            double distance, Vector direction, double need, double spacing, double epsMove)
        {
            var start = positions[mover];
            var edgeRoom = context.ClipToWorkArea(mover, start, direction, need, spacing);
            var room = context.ClipToMaterial(mover, positions, direction, edgeRoom);
            var edgeLimited = edgeRoom < need - epsMove;
            var partLimited = room < edgeRoom - epsMove;
            if (room <= epsMove)
                return (0, start, edgeLimited, partLimited);

            var trial = start + direction * room;
            if (context.MaintainsValidity(mover, trial, positions, pair, distance, spacing))
                return (room, trial, edgeLimited, partLimited);

            var lo = 0.0;
            var hi = room;
            for (var bisect = 0; bisect < 24 && hi - lo > 1e-6; bisect++)
            {
                var mid = (lo + hi) / 2;
                if (context.MaintainsValidity(mover, start + direction * mid, positions, pair, distance, spacing))
                    lo = mid;
                else
                    hi = mid;
            }
            return lo > epsMove
                ? (lo, start + direction * lo, edgeLimited, true)
                : (0, start, edgeLimited, true);
        }

        /// <summary>One constrained part↔part pair and the part that moves for it.</summary>
        private sealed class Pair
        {
            public int IndexA;
            public int IndexB;

            /// <summary>The selected part of a pair with a wall; the later part of a shared pair.</summary>
            public int Mover;

            /// <summary>True when both parts are selected, so both move apart.</summary>
            public bool Shared;
            public double EntryFloor;

            /// <summary>True for a pair of parts, whose wide entry gap may close
            /// to the target. Cut-offs always keep their entry gap.</summary>
            public bool Yields;

            /// <summary>True for a part and a clamp wall. The wall already holds the
            /// clamp clearance, so like the work-area edge it is a hard boundary:
            /// a part may close on it but never enter it, and its gap neither
            /// chases the target spacing nor counts as the achieved spacing.</summary>
            public bool Clamp;

            /// <summary>Lowest clearance this pair may reach at a target spacing.</summary>
            public double FloorAt(double spacing) => Clamp
                ? System.Math.Min(EntryFloor, 0)
                : Yields
                    ? System.Math.Min(EntryFloor, System.Math.Max(0, spacing))
                    : EntryFloor;

            /// <summary>The clearance this pair must reach at a target spacing.</summary>
            public double SpacingAt(double spacing) => Clamp ? 0 : spacing;
        }

        /// <summary>
        /// Per-run prepared geometry. Rings are local-frame polygons (world = local
        /// + scratch position), prepared once per distinct Program by reference,
        /// mirroring <see cref="PartOverlapChecker"/>'s caching but translatable.
        /// </summary>
        private sealed class SeparationContext
        {
            private readonly List<Part> parts; // movers [0, moverCount) then walls
            private readonly List<RingSet> shapes; // per part
            private readonly Box[] localBoxes; // per part, local frame
            private readonly int moverCount;
            private readonly int clampStart; // synthetic walls, after actual plate parts
            private readonly IReadOnlyList<Box> clampBoxes; // exact placement-frame keep-outs
            private readonly Box workArea;
            private readonly Spacing edgeSpacing;

            public readonly List<Pair> Pairs = new();
            public readonly double SpacingCap;

            /// <summary>Each part's pairs, in <see cref="Pairs"/> order, so a trial
            /// move rechecks only the pairs of the part it moves.</summary>
            private List<Pair>[] pairsOf;

            /// <summary>
            /// Measured clearances, keyed by the ordered index pair and remembered at
            /// the exact two positions they were measured at. A clearance depends only
            /// on those positions, so a hit is the same answer recomputed: pairs whose
            /// parts did not move since are never measured again, within a probe or
            /// across the probes that each restart from the entry layout. Two slots
            /// per pair keep the committed pose when a trial pose is measured.
            /// </summary>
            private readonly Dictionary<(int, int), ClearanceSlots> clearances = new();

            private sealed class ClearanceSlots
            {
                public Vector A0, B0, A1, B1;
                public (double Distance, Vector Direction) Value0, Value1;
                public int Filled; // 0, 1 or 2 slots in use
                public bool NewestIsOne;
            }

            private sealed class RingSet
            {
                public Polygon Outer;
                public List<Polygon> Rings = new(); // outer + cutout rings, local frame
                public List<Polygon> Holes = new();
                public Box Bounds; // union of Rings, local frame; null without a perimeter
                public List<Entity> Boundaries = new(); // native outer + hole loops, local frame
                public SlideContactGeometry Contact;
                public Box NativeBounds; // perimeter's native-entity envelope
                public ShapeProfile MaterialProfile; // immutable local native loops
                public bool HasCurves;
            }

            private SeparationContext(
                List<Part> parts,
                List<RingSet> shapes,
                Box[] localBoxes,
                int moverCount,
                int clampStart,
                IReadOnlyList<Box> clampBoxes,
                Box workArea,
                Spacing edgeSpacing,
                double spacingCap
            )
            {
                this.parts = parts;
                this.shapes = shapes;
                this.localBoxes = localBoxes;
                this.moverCount = moverCount;
                this.clampStart = clampStart;
                this.clampBoxes = clampBoxes;
                this.workArea = workArea;
                this.edgeSpacing = edgeSpacing;
                SpacingCap = spacingCap;
            }

            public static SeparationContext Prepare(List<Part> selected, Plate plate, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                var movers = new List<Part>(selected);
                var walls = plate.Parts.Where(p => !movers.Contains(p)).ToList();
                var clampStart = movers.Count + walls.Count;
                // Clamp walls include the clamp clearance envelope.
                var clampBoxes = Jobs.InteractiveClamps.WallRectangles(plate);
                walls.AddRange(Jobs.InteractiveClamps.WallParts(plate));
                if (clampBoxes.Count != walls.Count + movers.Count - clampStart)
                    throw new InvalidOperationException("Clamp wall preparation changed its ordering.");

                var parts = new List<Part>(movers.Count + walls.Count);
                parts.AddRange(movers);
                parts.AddRange(walls);

                var programs = new Dictionary<CNC.Program, RingSet>(
                    ReferenceEqualityComparer.Instance
                );
                var shapes = new List<RingSet>(parts.Count);
                var localBoxes = new Box[parts.Count];

                for (var i = 0; i < parts.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    shapes.Add(PrepareProgram(programs, parts[i].Program));
                    localBoxes[i] = LocalBox(parts[i]);
                }

                var workArea = plate.WorkArea();
                var spacingCap = System.Math.Sqrt(
                    workArea.Length * workArea.Length + workArea.Width * workArea.Width
                );

                var context = new SeparationContext(
                    parts,
                    shapes,
                    localBoxes,
                    movers.Count,
                    clampStart,
                    clampBoxes,
                    workArea,
                    plate.EdgeSpacing,
                    spacingCap
                );
                context.BuildPairs(token);
                var entry = context.Positions();
                foreach (var pair in context.Pairs)
                {
                    token.ThrowIfCancellationRequested();
                    pair.EntryFloor = context.PairClearance(pair.IndexA, pair.IndexB, entry).Distance;
                    pair.Clamp = pair.IndexB >= clampStart;
                    pair.Yields = pair.IndexB < clampStart
                        && !context.parts[pair.IndexA].BaseDrawing.IsCutOff
                        && !context.parts[pair.IndexB].BaseDrawing.IsCutOff;
                }
                return context;
            }

            private static RingSet PrepareProgram(
                Dictionary<CNC.Program, RingSet> programs,
                CNC.Program program
            )
            {
                if (programs.TryGetValue(program, out var existing))
                    return existing;

                var prepared = new RingSet();
                // Without leads: a planned program's lead-in spur leaves the contour open,
                // and the slide kernel then blocks every contact, freezing the part.
                var entities = PartGeometry.MaterialEntities(program);

                if (entities.Count > 0)
                {
                    var profile = new ShapeProfile(entities);
                    prepared.MaterialProfile = profile;

                    if (profile.Perimeter != null)
                    {
                        prepared.NativeBounds = profile.Perimeter.BoundingBox;
                        prepared.Outer = profile.Perimeter.ToPolygonWithTolerance(0.001);
                        // Polygon.Cleanup compares vertices at geometry epsilon and
                        // can erase an accepted sub-grid clamp. Preserve exact line
                        // endpoints instead of treating its material as empty.
                        if ((profile.Perimeter.BoundingBox.Length < KeepOutOverlap.ToleranceFreeBelow
                            || profile.Perimeter.BoundingBox.Width < KeepOutOverlap.ToleranceFreeBelow)
                            && profile.Perimeter.Entities.All(e => e is Line))
                            prepared.Outer = ExactLineRing(profile.Perimeter.Entities);
                        prepared.Rings.Add(prepared.Outer);
                        prepared.Boundaries.AddRange(profile.Perimeter.Entities);

                        foreach (var cutout in profile.Cutouts)
                        {
                            var hole = cutout.ToPolygonWithTolerance(0.001);
                            prepared.Rings.Add(hole);
                            prepared.Holes.Add(hole);
                            prepared.Boundaries.AddRange(cutout.Entities);
                        }
                        prepared.Bounds = PrepareBounds(prepared.Rings);
                        prepared.Contact = SlideContactGeometry.Prepare(prepared.Boundaries);
                        prepared.HasCurves = prepared.Boundaries.Any(e => e is Arc || e is Circle);
                    }
                }

                programs.Add(program, prepared);
                return prepared;
            }

            /// <summary>Gives each prepared ring local bounds, for pruning before
            /// it is cloned to a scratch pose, and returns their union.</summary>
            private static Box PrepareBounds(List<Polygon> rings)
            {
                var left = double.PositiveInfinity;
                var right = double.NegativeInfinity;
                var bottom = double.PositiveInfinity;
                var top = double.NegativeInfinity;
                foreach (var ring in rings)
                {
                    ring.UpdateBounds();
                    var box = ring.BoundingBox;
                    left = System.Math.Min(left, box.Left);
                    right = System.Math.Max(right, box.Right);
                    bottom = System.Math.Min(bottom, box.Bottom);
                    top = System.Math.Max(top, box.Top);
                }
                return new Box(left, bottom, right - left, top - bottom);
            }

            private static Polygon ExactLineRing(List<Entity> entities)
            {
                var polygon = new Polygon();
                foreach (var entity in entities)
                    polygon.Vertices.Add(((Line)entity).StartPoint);
                if (polygon.Vertices.Count > 0)
                    polygon.Vertices.Add(polygon.Vertices[0]);
                polygon.UpdateBounds();
                return polygon;
            }

            private static Box LocalBox(Part part)
            {
                var box = part.BoundingBox;
                return new Box(
                    box.Left - part.Location.X,
                    box.Bottom - part.Location.Y,
                    box.Length,
                    box.Width
                );
            }

            private void BuildPairs(CancellationToken token)
            {
                for (var a = 0; a < parts.Count; a++)
                {
                    token.ThrowIfCancellationRequested();
                    for (var b = a + 1; b < parts.Count; b++)
                    {
                        var aMover = a < moverCount;
                        var bMover = b < moverCount;

                        if (!aMover && !bMover)
                            continue;

                        Pairs.Add(
                            new Pair
                            {
                                IndexA = a,
                                IndexB = b,
                                Mover = bMover ? b : a,
                                Shared = aMover && bMover,
                            }
                        );
                    }
                }

                pairsOf = new List<Pair>[parts.Count];
                for (var i = 0; i < parts.Count; i++)
                    pairsOf[i] = new List<Pair>();
                foreach (var pair in Pairs)
                {
                    pairsOf[pair.IndexA].Add(pair);
                    pairsOf[pair.IndexB].Add(pair);
                }
            }

            public bool IsMover(int index) => index < moverCount;

            public int MoverCount => moverCount;

            /// <summary>
            /// The limits a part's box keeps at a target spacing: each sheet-edge
            /// strip is at least half the spacing wide, and never narrower than the
            /// plate's own edge spacing on that side (the work area).
            /// </summary>
            public (double Left, double Bottom, double Right, double Top) EdgeLimits(double spacing)
            {
                var half = System.Math.Max(0, spacing) / 2;
                return (
                    workArea.Left + System.Math.Max(0, half - edgeSpacing.Left),
                    workArea.Bottom + System.Math.Max(0, half - edgeSpacing.Bottom),
                    workArea.Right - System.Math.Max(0, half - edgeSpacing.Right),
                    workArea.Top - System.Math.Max(0, half - edgeSpacing.Top));
            }

            /// <summary>
            /// The inward move that would bring a mover's box to its edge limits at
            /// a target spacing; zero when it holds them. A cut-off runs to the edge
            /// by design, and a part outside the work area is reported as an edge
            /// violation instead, so neither has an edge target.
            /// </summary>
            public Vector EdgeShortfall(int index, Vector position, double spacing)
            {
                if (parts[index].BaseDrawing.IsCutOff || !InsideWorkArea(index, position))
                    return Vector.Zero;
                var limits = EdgeLimits(spacing);
                var box = localBoxes[index].Translate(position);
                return new Vector(
                    System.Math.Max(0, limits.Left - box.Left) - System.Math.Max(0, box.Right - limits.Right),
                    System.Math.Max(0, limits.Bottom - box.Bottom) - System.Math.Max(0, box.Top - limits.Top));
            }

            /// <summary>The smallest clearance between two movers that
            /// <paramref name="include"/> accepts, at the given positions; 0 when none.</summary>
            public double SelectedClearance(List<Vector> positions, Func<int, int, bool> include)
            {
                var min = double.MaxValue;
                foreach (var pair in Pairs)
                {
                    if (!IsMover(pair.IndexB) || !include(pair.IndexA, pair.IndexB)
                        || ProvesClearance(pair, positions, min))
                        continue;
                    min = System.Math.Min(min, PairClearance(pair.IndexA, pair.IndexB, positions).Distance);
                }
                return min == double.MaxValue ? 0 : min;
            }

            public Box WorkArea => workArea;

            /// <summary>True when anything besides the movers can block them.</summary>
            public bool HasWalls => parts.Count > moverCount;

            public Part PartOf(int index) => parts[index];

            /// <summary>Current world positions of every part in pair-index order.</summary>
            public List<Vector> Positions() => parts.Select(p => p.Location).ToList();

            // Native arcs can sit 0.001 outside each part's rings, and a measured
            // gap under 0.002 reads as uncertain; a wider box gap rules out both.
            private const double BoundsSlack = 0.003;

            /// <summary>
            /// True when the parts' bounds alone prove <see cref="PairClearance"/>
            /// is positive and at least <paramref name="floor"/>. A far pair can
            /// then skip the measurement; open cut-offs and clamp keep-outs have
            /// their own material tests and are always measured.
            /// </summary>
            public bool ProvesClearance(Pair pair, List<Vector> positions, double floor)
            {
                if (pair.Clamp)
                {
                    // A clamp pair's floor is at most zero, so a part whose bounds
                    // clear the exact keep-out rectangle cannot reach it. Only a
                    // part near a clamp needs its material tested.
                    var part = shapes[pair.IndexA].Bounds;
                    if (part == null || parts[pair.IndexA].BaseDrawing.IsCutOff)
                        return false;
                    var gap = BoxGap(part, positions[pair.IndexA], clampBoxes[pair.IndexB - clampStart], Vector.Zero)
                        - BoundsSlack;
                    return double.IsFinite(gap) && gap > 0 && gap >= floor;
                }
                if (pair.IndexB >= clampStart
                    || parts[pair.IndexA].BaseDrawing.IsCutOff
                    || parts[pair.IndexB].BaseDrawing.IsCutOff)
                    return false;
                var boundsA = shapes[pair.IndexA].Bounds;
                var boundsB = shapes[pair.IndexB].Bounds;
                if (boundsA == null || boundsB == null)
                    return false;
                var proven = BoxGap(boundsA, positions[pair.IndexA], boundsB, positions[pair.IndexB])
                    - BoundsSlack;
                return double.IsFinite(proven) && proven > 0 && proven >= floor;
            }

            private static double BoxGap(Box a, Vector offsetA, Box b, Vector offsetB)
            {
                var gapX = System.Math.Max(
                    b.Left + offsetB.X - (a.Right + offsetA.X),
                    a.Left + offsetA.X - (b.Right + offsetB.X));
                var gapY = System.Math.Max(
                    b.Bottom + offsetB.Y - (a.Top + offsetA.Y),
                    a.Bottom + offsetA.Y - (b.Top + offsetB.Y));
                if (gapX <= 0)
                    return System.Math.Max(gapY, 0);
                if (gapY <= 0)
                    return gapX;
                return System.Math.Sqrt(gapX * gapX + gapY * gapY);
            }

            /// <summary>Bounds the mover covers over a straight translation.</summary>
            private static Box SweptBounds(Box bounds, Vector start, Vector direction, double room)
            {
                var travelX = direction.X * room;
                var travelY = direction.Y * room;
                return new Box(
                    bounds.Left + start.X + System.Math.Min(travelX, 0),
                    bounds.Bottom + start.Y + System.Math.Min(travelY, 0),
                    bounds.Length + System.Math.Abs(travelX),
                    bounds.Width + System.Math.Abs(travelY));
            }

            /// <summary>
            /// Signed material clearance between two parts at the given scratch
            /// positions. Material overlap (Collision oracle with hole subtraction)
            /// reports negative penetration through the outer rings; otherwise the
            /// clearance is the minimum boundary distance over all ring pairs, so a
            /// part inside another's cutout measures its true gap to the hole ring
            /// instead of a bogus outer-ring penetration.
            /// </summary>
            public (double Distance, Vector Direction) PairClearance(
                int indexA,
                int indexB,
                List<Vector> positions
            )
            {
                var a = positions[indexA];
                var b = positions[indexB];
                if (!clearances.TryGetValue((indexA, indexB), out var slots))
                    clearances[(indexA, indexB)] = slots = new ClearanceSlots();
                if (slots.Filled > 0 && Same(slots.A0, a) && Same(slots.B0, b))
                    return slots.Value0;
                if (slots.Filled > 1 && Same(slots.A1, a) && Same(slots.B1, b))
                    return slots.Value1;

                var value = MeasurePairClearance(indexA, indexB, positions);
                // Replace the older slot, so the newest two poses stay remembered.
                if (slots.Filled == 0 || (slots.Filled == 2 && slots.NewestIsOne))
                {
                    (slots.A0, slots.B0, slots.Value0) = (a, b, value);
                    slots.NewestIsOne = false;
                }
                else
                {
                    (slots.A1, slots.B1, slots.Value1) = (a, b, value);
                    slots.NewestIsOne = true;
                }
                slots.Filled = System.Math.Min(2, slots.Filled + 1);
                return value;

                static bool Same(Vector slot, Vector position) => slot.X == position.X && slot.Y == position.Y;
            }

            /// <summary>
            /// <see cref="PairClearance"/> for a caller that compares the clearance only
            /// with thresholds under <paramref name="reach"/>: a clearance under it is
            /// exact, anything at or beyond it may read as <paramref name="reach"/>. A
            /// remembered clearance is used when the pose matches; a new pose is
            /// measured without remembering it, since trial poses rarely repeat.
            /// </summary>
            public double PairClearanceWithin(int indexA, int indexB, List<Vector> positions, double reach)
            {
                var a = positions[indexA];
                var b = positions[indexB];
                if (clearances.TryGetValue((indexA, indexB), out var slots))
                {
                    if (slots.Filled > 0 && slots.A0.X == a.X && slots.A0.Y == a.Y && slots.B0.X == b.X && slots.B0.Y == b.Y)
                        return slots.Value0.Distance;
                    if (slots.Filled > 1 && slots.A1.X == a.X && slots.A1.Y == a.Y && slots.B1.X == b.X && slots.B1.Y == b.Y)
                        return slots.Value1.Distance;
                }
                return MeasurePairClearance(indexA, indexB, positions, reach).Distance;
            }

            private (double Distance, Vector Direction) MeasurePairClearance(
                int indexA,
                int indexB,
                List<Vector> positions,
                double reach = double.MaxValue
            )
            {
                var setA = shapes[indexA];
                var setB = shapes[indexB];
                var offsetA = positions[indexA];
                var offsetB = positions[indexB];

                if (parts[indexB].BaseDrawing.IsCutOff)
                {
                    // A regenerated cutoff is a set of open native segments.
                    // Polygon.Close would invent an endpoint chord and miss the
                    // interior witness that sets the immutable entry floor.
                    if (setB.Boundaries.Count == 0)
                        return (double.MaxValue, new Vector(1, 0));
                    if (setA.Outer == null || setB.Boundaries.Any(e => e is not Line))
                        return (-1e-4, new Vector(1, 0));
                    var lines = CloneEntitiesAt(setB.Boundaries, offsetB).Cast<Line>().ToList();
                    var worldOuter = CloneAt(setA.Outer, offsetA);
                    var worldHoles = setA.Holes.Count == 0 ? null : CloneAll(setA.Holes, offsetA);
                    if (OpenPathMaterial.Enters(worldOuter, worldHoles, lines))
                        return (-1e-4, new Vector(1, 0));
                    var cutoffBest = double.MaxValue;
                    var cutoffDirection = new Vector(1, 0);
                    foreach (var ring in setA.Rings)
                    {
                        var clearance = Clearance.BoundaryDistance(CloneAt(ring, offsetA).ToLines(), lines);
                        if (clearance.Distance < cutoffBest)
                        {
                            cutoffBest = clearance.Distance;
                            cutoffDirection = clearance.Direction;
                        }
                    }
                    if (setA.HasCurves && cutoffBest >= 0 && cutoffBest < 0.002)
                        return (-1e-4, cutoffDirection);
                    return (cutoffBest, cutoffDirection);
                }

                if (indexB < clampStart && !parts[indexB].BaseDrawing.IsCutOff &&
                    (setA.Contact?.IsResolved != true || setB.Contact?.IsResolved != true))
                {
                    // Unresolved or sub-scale material cannot be pronounced
                    // clear by a tolerant overlap kernel. Native envelopes
                    // intersecting at positive area yield an honest unresolved
                    // violation; disjoint envelopes may still use the usual
                    // boundary distance. Never infer a penetration depth here.
                    var boxA = setA.NativeBounds?.Translate(offsetA);
                    var boxB = setB.NativeBounds?.Translate(offsetB);
                    if (boxA == null || boxB == null ||
                        !double.IsFinite(boxA.Left) || !double.IsFinite(boxB.Left) ||
                        boxA.Right > boxB.Left && boxB.Right > boxA.Left &&
                        boxA.Top > boxB.Bottom && boxB.Top > boxA.Bottom)
                        return (-1e-4, new Vector(1, 0));
                }

                if (setA.Holes.Count == 0 && setB.Holes.Count == 0 &&
                    TryNativeDisk(setA, out var centerA, out var radiusA) &&
                    TryNativeDisk(setB, out var centerB, out var radiusB))
                {
                    // Flattened polygons can miss a shallow arc overlap and
                    // report a positive boundary gap. Full disks admit an exact
                    // signed clearance and radial direction at every scratch pose.
                    var delta = centerA + offsetA - centerB - offsetB;
                    var length = System.Math.Sqrt(delta.DotProduct(delta));
                    if (!double.IsFinite(length))
                        return (0, new Vector(1, 0));
                    return (length - radiusA - radiusB,
                        length > 1e-12 ? delta / length : new Vector(1, 0));
                }

                if (indexB >= clampStart &&
                    KeepOutOverlap.NeedsToleranceFreeTest(clampBoxes[indexB - clampStart]))
                {
                    // Tolerant polygon collision can miss a sub-grid zone even
                    // when it is wholly contained in part material. The native
                    // profile test is hole-aware and fail-closed. Its negative
                    // marker means unresolved overlap, not a measured depth.
                    var zone = clampBoxes[indexB - clampStart];
                    if (setA.MaterialProfile?.Perimeter == null ||
                        KeepOutOverlap.ProfileEnters(setA.MaterialProfile, offsetA, zone))
                        return (-1e-4, new Vector(1, 0));
                }

                if (setA.Outer == null || setB.Outer == null)
                    return (0, new Vector(1, 0));

                if (OutersMayShareMaterial(setA.Outer, offsetA, setB.Outer, offsetB))
                {
                    // Moved copies only for the overlap kernel, which needs polygons.
                    var outerA = CloneAt(setA.Outer, offsetA);
                    var outerB = CloneAt(setB.Outer, offsetB);
                    if (Collision.HasOverlap(outerA, outerB,
                        setA.Holes.Count == 0 ? null : CloneAll(setA.Holes, offsetA),
                        setB.Holes.Count == 0 ? null : CloneAll(setB.Holes, offsetB)))
                    {
                        var penetration = Clearance.Between(outerA, outerB);
                        if (penetration.Distance < 0)
                            return (penetration.Distance, penetration.Direction);
                        // Hole subtraction resolved what the outers overlap: touching.
                        return (0, penetration.Direction);
                    }
                }

                // A ring pair can only matter when it beats the best so far, so the
                // best bounds each measurement; it starts at the caller's reach.
                var best = reach;
                var bestDir = new Vector(1, 0);

                foreach (var ringA in setA.Rings)
                {
                    foreach (var ringB in setB.Rings)
                    {
                        // Boundaries are never closer than their boxes, so a ring
                        // pair whose box gap reaches the best distance cannot win.
                        if (BoxGap(ringA.BoundingBox, offsetA, ringB.BoundingBox, offsetB) - 1e-9 >= best)
                            continue;

                        // Measured on the prepared rings at their offsets: the same
                        // result as on moved copies, without making them.
                        var clearance = Clearance.BoundaryDistance(
                            ringA.Vertices, offsetA, ringB.Vertices, offsetB, best);

                        if (clearance.Distance < best)
                        {
                            best = clearance.Distance;
                            bestDir = clearance.Direction;
                        }
                    }
                }

                // Each prepared arc can sit up to 0.001 outside its inscribed
                // chord. A positive polygon gap inside the combined chord band
                // is not proof of native clearance. Keep the input but report
                // uncertainty as a violation rather than a false clear. A clamp
                // keep-out needs no gap, only no shared material, and the clamp
                // check judges it on these same polygons: contact within the
                // band is clear there, so it is clear here too. Otherwise a part
                // resting on a clamp reads as overlapping it, which blocks the
                // pattern and axis searches and pushes the part off the clamp
                // into its neighbors.
                if (indexB < clampStart && (setA.HasCurves || setB.HasCurves) && best >= 0 && best < 0.002)
                    return (-1e-4, bestDir);
                return (best, bestDir);
            }

            /// <summary>
            /// False when two outer rings cannot share material: their boundaries stay
            /// apart and neither holds a vertex of the other. Material shared at
            /// positive area needs crossing boundaries or one ring inside the other, so
            /// the overlap kernel's clipping, the costly part of a measurement, runs only
            /// for rings that touch, cross or nest.
            /// </summary>
            private static bool OutersMayShareMaterial(Polygon a, Vector offsetA, Polygon b, Vector offsetB)
            {
                const double Apart = 1e-3;
                if (a.Vertices.Count == 0 || b.Vertices.Count == 0)
                    return true;
                if (Clearance.BoundaryDistance(a.Vertices, offsetA, b.Vertices, offsetB, Apart).Distance < Apart)
                    return true;
                // Containment in local frames: a vertex of one ring placed in the other's.
                return b.ContainsPoint(a.Vertices[0] + offsetA - offsetB)
                    || a.ContainsPoint(b.Vertices[0] + offsetB - offsetA);
            }

            /// <summary>
            /// Largest α ≤ need such that translating the part by direction·α keeps
            /// its AABB inside the work area and no closer to a sheet edge than its
            /// edge limit at <paramref name="spacing"/>, or than it already is when it
            /// sits outside that limit, so it may still slide along and away.
            /// </summary>
            public double ClipToWorkArea(int index, Vector position, Vector direction, double need, double spacing)
            {
                // Each side gets the same allowance InsideWorkArea accepts. A part
                // flush on an edge (no room at all) otherwise pins every move whose
                // direction leans into that edge by rounding, such as (1, -1e-17)
                // along the bottom edge: zero room over a tiny component is zero.
                const double Allowance = 1e-9;
                var box = localBoxes[index].Translate(position);
                var limits = parts[index].BaseDrawing.IsCutOff
                    ? (workArea.Left, workArea.Bottom, workArea.Right, workArea.Top)
                    : EdgeLimits(spacing);
                var left = box.Left - System.Math.Min(limits.Left, System.Math.Max(workArea.Left, box.Left)) + Allowance;
                var right = System.Math.Max(limits.Right, System.Math.Min(workArea.Right, box.Right)) - box.Right + Allowance;
                var bottom = box.Bottom - System.Math.Min(limits.Bottom, System.Math.Max(workArea.Bottom, box.Bottom)) + Allowance;
                var top = System.Math.Max(limits.Top, System.Math.Min(workArea.Top, box.Top)) - box.Top + Allowance;

                var max = need;
                if (direction.X > 0)
                    max = System.Math.Min(max, right / direction.X);
                else if (direction.X < 0)
                    max = System.Math.Min(max, left / -direction.X);

                if (direction.Y > 0)
                    max = System.Math.Min(max, top / direction.Y);
                else if (direction.Y < 0)
                    max = System.Math.Min(max, bottom / -direction.Y);

                return max < 0 ? 0 : max;
            }

            /// <summary>
            /// Stop at the first material-blocking contact along the whole straight
            /// translation, including hole walls. Destination clearance alone can
            /// accept a pose on the far side of a thin wall. With
            /// <paramref name="wallsOnly"/>, other movers are ignored because they
            /// move along with this one.
            /// </summary>
            public double ClipToMaterial(
                int index, List<Vector> positions, Vector direction, double room, bool wallsOnly = false)
            {
                if (room <= 0 || !double.IsFinite(room)
                    || !double.IsFinite(direction.X) || !double.IsFinite(direction.Y))
                    return 0;
                var moving = shapes[index];
                if (moving.Contact?.IsResolved != true || moving.Outer == null)
                    return 0;

                for (var i = 0; i < parts.Count; i++)
                {
                    if (i == index || wallsOnly && i < moverCount)
                        continue;
                    var stationary = shapes[i];
                    if (parts[i].BaseDrawing.IsCutOff)
                    {
                        // Regenerated cut-offs are intentional open cut paths,
                        // not malformed closed material. The unresolved contact
                        // classifier blocks their first native line contact;
                        // remote paths with no events do not pin every mover.
                        // Never treat an unknown/nonlinear cutoff as empty space.
                        if (stationary.Boundaries.Count == 0)
                            continue;
                        if (stationary.Boundaries.Any(e => e is not Line))
                            return 0;
                        foreach (var entity in stationary.Boundaries)
                        {
                            var line = (Line)entity;
                            if (!double.IsFinite(line.StartPoint.X) || !double.IsFinite(line.StartPoint.Y)
                                || !double.IsFinite(line.EndPoint.X) || !double.IsFinite(line.EndPoint.Y)
                                || line.StartPoint.X == line.EndPoint.X && line.StartPoint.Y == line.EndPoint.Y)
                                return 0;
                        }
                        // A segment box can overlap a concave/oblique part box
                        // while its actual open path remains far away. Use the
                        // same strict material-entry verdict as entry floors
                        // and final reporting, not the box as a blocker.
                        if (PairClearance(index, i, positions).Distance < 0)
                            return 0;
                        var hit = SpatialQuery.DirectionalDistance(
                            CloneEntitiesAt(moving.Boundaries, positions[index]),
                            CloneEntitiesAt(stationary.Boundaries, positions[i]), direction,
                            new SlideContactClassifier(moving.Contact, positions[index],
                                stationary.Contact, positions[i]));
                        if (double.IsNaN(hit) || hit < 0)
                            return 0;
                        if (hit < double.MaxValue)
                            room = System.Math.Min(room, hit);
                        continue;
                    }
                    if (i >= clampStart && KeepOutOverlap.NeedsToleranceFreeTest(clampBoxes[i - clampStart]))
                    {
                        // Slide contact and polygon overlap have tolerances larger
                        // than a tiny keep-out. Clip at the earliest possible
                        // native-bound contact; if bounds overlap already, refuse
                        // uncertain motion instead of crossing the physical zone.
                        room = System.Math.Min(room, ClipToNativeBox(
                            moving, positions[index], direction, room, clampBoxes[i - clampStart]));
                        if (room <= 0)
                            return 0;
                        continue;
                    }
                    if (stationary.Contact?.IsResolved != true || stationary.Outer == null)
                        return 0; // Unknown boundary is not empty space.

                    var origin = positions[index];
                    // Nothing outside the swept corridor can limit this move.
                    if (BoxGap(SweptBounds(moving.Bounds, origin, direction, room), Vector.Zero,
                            stationary.Bounds, positions[i]) > BoundsSlack)
                        continue;

                    var alreadyOverlapping = Collision.HasOverlap(
                        CloneAt(moving.Outer, origin), CloneAt(stationary.Outer, positions[i]),
                        moving.Holes.Count == 0 ? null : CloneAll(moving.Holes, origin),
                        stationary.Holes.Count == 0 ? null : CloneAll(stationary.Holes, positions[i]));
                    if (!alreadyOverlapping && moving.Holes.Count == 0 && stationary.Holes.Count == 0 &&
                        TryNativeDisk(moving, out var mc, out var mr) &&
                        TryNativeDisk(stationary, out var sc, out var sr))
                    {
                        var delta = mc + origin - sc - positions[i];
                        var distanceSquared = delta.DotProduct(delta);
                        var contactSquared = (mr + sr) * (mr + sr);
                        if (!double.IsFinite(distanceSquared) || !double.IsFinite(contactSquared))
                            return 0;
                        alreadyOverlapping = distanceSquared < contactSquared;
                    }
                    if (alreadyOverlapping)
                    {
                        // An initially overlapping convex pair needs a direct
                        // separating-path certificate; the normal slide query
                        // is only for initially clear geometry. A certified
                        // prefix may still overlap when the edge clips its exit.
                        // Convex material cannot re-enter along the certified
                        // separating ray after its single exit.
                        if (!TryConvexDirectExit(moving, stationary, origin, positions[i], direction, out _))
                            return 0;
                        continue;
                    }

                    var query = SpatialQuery.DirectionalDistance(
                        CloneEntitiesAt(moving.Boundaries, origin),
                        CloneEntitiesAt(stationary.Boundaries, positions[i]),
                        direction,
                        new SlideContactClassifier(moving.Contact, origin, stationary.Contact, positions[i]));
                    if (double.IsNaN(query) || query < 0)
                        return 0;
                    if (query < double.MaxValue)
                        room = System.Math.Min(room, query);
                }
                return room;
            }

            private static double ClipToNativeBox(
                RingSet mover, Vector start, Vector direction, double room, Box obstacle)
            {
                var bounds = mover.NativeBounds;
                if (bounds == null || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Right)
                    || !double.IsFinite(bounds.Bottom) || !double.IsFinite(bounds.Top)
                    || !double.IsFinite(obstacle.Left) || !double.IsFinite(obstacle.Right)
                    || !double.IsFinite(obstacle.Bottom) || !double.IsFinite(obstacle.Top))
                    return 0;
                var from = bounds.Translate(start);
                var enter = double.NegativeInfinity;
                var leave = double.PositiveInfinity;
                if (!Slab(from.Left, from.Right, obstacle.Left, obstacle.Right,
                    direction.X, ref enter, ref leave)
                    || !Slab(from.Bottom, from.Top, obstacle.Bottom, obstacle.Top,
                        direction.Y, ref enter, ref leave)
                    || leave <= 0 || enter >= room)
                    return room;
                return System.Math.Max(0, enter);
            }

            private static bool Slab(double low, double high, double wallLow, double wallHigh,
                double speed, ref double enter, ref double leave)
            {
                if (speed == 0)
                    return high > wallLow && low < wallHigh;
                var first = (wallLow - high) / speed;
                var last = (wallHigh - low) / speed;
                enter = System.Math.Max(enter, System.Math.Min(first, last));
                leave = System.Math.Min(leave, System.Math.Max(first, last));
                return enter < leave;
            }

            private static List<Entity> CloneEntitiesAt(List<Entity> entities, Vector position) =>
                PartGeometry.CopyEntitiesAtLocation(entities, position);

            private static bool TryConvexDirectExit(
                RingSet moving, RingSet stationary, Vector movePos, Vector fixedPos,
                Vector direction, out double exit)
            {
                exit = 0;
                if (moving.Holes.Count != 0 || stationary.Holes.Count != 0)
                    return false;

                if (TryNativeDisk(moving, out var movingCenter, out var movingRadius) &&
                    TryNativeDisk(stationary, out var fixedCenter, out var fixedRadius))
                {
                    // Full circles are convex. The relative center distance
                    // must increase from the start; its ray intersects the
                    // summed-radius disk at most once in forward travel.
                    var relative = movingCenter + movePos - fixedCenter - fixedPos;
                    var approach = relative.DotProduct(direction);
                    var radius = movingRadius + fixedRadius;
                    var discriminant = approach * approach + radius * radius
                        - relative.DotProduct(relative);
                    if (!double.IsFinite(approach) || approach < -1e-8
                        || !double.IsFinite(discriminant) || discriminant <= 0)
                        return false;
                    exit = -approach + System.Math.Sqrt(discriminant);
                    return double.IsFinite(exit) && exit > 0;
                }

                if (moving.Boundaries.Count == 0 || stationary.Boundaries.Count == 0
                    || moving.Boundaries.Any(e => e is not Line)
                    || stationary.Boundaries.Any(e => e is not Line)
                    || !IsConvex(moving.Outer) || !IsConvex(stationary.Outer))
                    return false;

                // The ray must point along an actual separating support normal.
                // It must be the nearer exit, not the direction that burrows
                // through the other convex part before reaching its far side.
                var normal = false;
                foreach (var ring in new[] { moving.Outer, stationary.Outer })
                    foreach (var line in ring.ToLines())
                    {
                        var edge = line.pt2 - line.pt1;
                        var length = System.Math.Sqrt(edge.DotProduct(edge));
                        if (length > 1e-8 &&
                            System.Math.Abs((edge.X * direction.X + edge.Y * direction.Y) / length) < 1e-7)
                            normal = true;
                    }
                if (!normal)
                    return false;

                var (minA, maxA) = Project(moving.Outer, movePos, direction);
                var (minB, maxB) = Project(stationary.Outer, fixedPos, direction);
                if (!double.IsFinite(minA) || !double.IsFinite(maxB)
                    || maxB - minA > maxA - minB + 1e-7)
                    return false;
                exit = System.Math.Max(0, maxB - minA);
                return double.IsFinite(exit);
            }

            private static bool TryNativeDisk(RingSet shape, out Vector center, out double radius)
            {
                center = Vector.Zero;
                radius = 0;
                var boundaries = shape.Boundaries;
                if (boundaries.Count == 1 && boundaries[0] is Circle circle)
                {
                    center = circle.Center;
                    radius = circle.Radius;
                }
                else if (boundaries.Count > 0 && boundaries[0] is Arc first)
                {
                    center = first.Center;
                    radius = first.Radius;
                    var reversed = first.IsReversed;
                    var sweep = 0.0;
                    foreach (var entity in boundaries)
                    {
                        if (entity is not Arc arc || arc.Center.X != center.X
                            || arc.Center.Y != center.Y || arc.Radius != radius
                            || arc.IsReversed != reversed)
                            return false;
                        sweep += arc.SweepAngle();
                    }
                    if (System.Math.Abs(sweep - 2 * System.Math.PI) > 1e-7)
                        return false;
                }
                else
                    return false;

                return double.IsFinite(center.X) && double.IsFinite(center.Y)
                    && double.IsFinite(radius) && radius > 0;
            }

            private static (double Min, double Max) Project(Polygon polygon, Vector origin, Vector axis)
            {
                var min = double.PositiveInfinity;
                var max = double.NegativeInfinity;
                foreach (var point in polygon.Vertices)
                {
                    var projection = (point + origin).DotProduct(axis);
                    min = System.Math.Min(min, projection);
                    max = System.Math.Max(max, projection);
                }
                return (min, max);
            }

            private static bool IsConvex(Polygon polygon)
            {
                var points = polygon.Vertices;
                if (points.Count < 4)
                    return false;
                var sign = 0;
                for (var i = 0; i < points.Count - 1; i++)
                {
                    var a = points[i];
                    var b = points[(i + 1) % (points.Count - 1)];
                    var c = points[(i + 2) % (points.Count - 1)];
                    var cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                    if (!double.IsFinite(cross))
                        return false;
                    if (System.Math.Abs(cross) < 1e-8)
                        continue;
                    var next = System.Math.Sign(cross);
                    if (sign != 0 && sign != next)
                        return false;
                    sign = next;
                }
                return sign != 0;
            }

            public List<Violation> WorkAreaViolations(List<Vector> positions)
            {
                var violations = new List<Violation>();
                for (var i = 0; i < moverCount; i++)
                {
                    if (InsideWorkArea(i, positions[i]))
                        continue;
                    var box = localBoxes[i].Translate(positions[i]);
                    var overshoot = System.Math.Max(
                        System.Math.Max(workArea.Left - box.Left, box.Right - workArea.Right),
                        System.Math.Max(workArea.Bottom - box.Bottom, box.Top - workArea.Top));
                    violations.Add(new Violation
                    {
                        A = parts[i],
                        B = null,
                        Achieved = double.IsFinite(overshoot) ? -System.Math.Max(0, overshoot) : -1e-4,
                        BlockedByEdge = true,
                    });
                }
                return violations;
            }

            // Smaller than the 0.002 tessellation margin; immutable entry floors
            // prevent this comparison tolerance accumulating over iterations.
            private const double FloorTolerance = 1e-6;

            public bool MeetsEntryFloors(List<Vector> positions, List<Vector> entry, double spacing)
            {
                for (var i = 0; i < moverCount; i++)
                    if (!InsideWorkArea(i, positions[i]) &&
                        (positions[i].X != entry[i].X || positions[i].Y != entry[i].Y))
                        return false;
                foreach (var pair in Pairs)
                {
                    var floor = pair.FloorAt(spacing) - FloorTolerance;
                    if (ProvesClearance(pair, positions, floor))
                        continue;
                    var clearance = PairClearance(pair.IndexA, pair.IndexB, positions).Distance;
                    if (!double.IsFinite(clearance) || clearance < floor)
                        return false;
                }
                return true;
            }

            private bool InsideWorkArea(int index, Vector position)
            {
                var box = localBoxes[index].Translate(position);
                return double.IsFinite(box.Left) && double.IsFinite(box.Right)
                    && double.IsFinite(box.Bottom) && double.IsFinite(box.Top)
                    && double.IsFinite(workArea.Left) && double.IsFinite(workArea.Right)
                    && double.IsFinite(workArea.Bottom) && double.IsFinite(workArea.Top)
                    && box.Left >= workArea.Left - 1e-9
                    && box.Right <= workArea.Right + 1e-9
                    && box.Bottom >= workArea.Bottom - 1e-9
                    && box.Top <= workArea.Top + 1e-9;
            }

            /// <summary>Check active improvement and every affected pair against
            /// its floor at the target spacing on scratch positions.</summary>
            /// <summary>A reach safely past <paramref name="threshold"/>, and past the
            /// 0.002 band in which a curved pair's gap reads as uncertain.</summary>
            private static double WithinReach(double threshold) => System.Math.Max(threshold, 0) + 0.01;

            public bool MaintainsValidity(
                int index, Vector trial, List<Vector> positions, Pair active, double activeDistance,
                double spacing)
            {
                if (!InsideWorkArea(index, trial))
                    return false;

                var current = positions[index];
                positions[index] = trial;
                try
                {
                    // Only comparisons with a threshold follow, so each clearance is
                    // measured just past it (WithinReach): far segments are skipped.
                    // An edge push has no active pair; it only has to keep the floors.
                    if (active != null)
                    {
                        var improved = PairClearanceWithin(active.IndexA, active.IndexB, positions,
                            WithinReach(activeDistance + 1e-7));
                        if (!double.IsFinite(improved) || improved <= activeDistance + 1e-7)
                            return false;
                    }
                    foreach (var pair in pairsOf[index])
                    {
                        var floor = pair.FloorAt(spacing) - FloorTolerance;
                        if (ProvesClearance(pair, positions, floor))
                            continue;
                        var clearance = PairClearanceWithin(pair.IndexA, pair.IndexB, positions, WithinReach(floor));
                        if (!double.IsFinite(clearance) || clearance < floor)
                            return false;
                        // Once an initial overlap is cleared, never reintroduce it.
                        if (clearance < 0)
                        {
                            positions[index] = current;
                            var before = PairClearance(pair.IndexA, pair.IndexB, positions).Distance;
                            positions[index] = trial;
                            if (before >= 0)
                                return false;
                        }
                    }
                    return true;
                }
                finally
                {
                    positions[index] = current;
                }
            }

            private static List<Polygon> CloneAll(List<Polygon> polygons, Vector offset)
            {
                var list = new List<Polygon>(polygons.Count);
                foreach (var polygon in polygons)
                    list.Add(CloneAt(polygon, offset));
                return list;
            }

            /// <summary>Clone with world bounds applied — prepared rings are never mutated.</summary>
            private static Polygon CloneAt(Polygon polygon, Vector offset)
            {
                var clone = (Polygon)polygon.Clone();
                clone.UpdateBounds();
                clone.Offset(offset);
                return clone;
            }
        }
    }
}
