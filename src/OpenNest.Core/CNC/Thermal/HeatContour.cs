using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// One contour of a cut timeline as <see cref="PlateHeatSimulation"/> reads it: its cutting
    /// moves without leads, and whether they go all the way round.
    /// </summary>
    internal sealed class HeatContour
    {
        private const double ArcStepRadians = System.Math.PI / 18;

        // A gap up to a fixed length closes, as a tab's does, but only up to this share of the
        // contour's cut length, so a tiny open contour is not taken for a closed one.
        private const double GapShare = 0.1;

        private readonly IReadOnlyList<CutSimulationStep> moves;
        private readonly double seamTolerance;

        /// <param name="steps">The contour's steps, leads, pierce and marks included.</param>
        /// <param name="units">The plate's units.</param>
        public HeatContour(IReadOnlyList<CutSimulationStep> steps, Units units)
        {
            moves = steps.Where(IsOutline).ToList();
            seamTolerance = units == Units.Millimeters ? 0.05 : 0.002;
            PartIndex = steps[0].PartIndex;
            End = steps[^1].EndTime;
            IsHole = moves.Any(move => move.IsHole);
            Length = moves.Sum(move => move.Length);
            Outline = ClosedOutline(MaxGap(units));
        }

        public int PartIndex { get; }

        /// <summary>Its cutting moves, without leads.</summary>
        public IReadOnlyList<CutSimulationStep> Moves => moves;

        public double Length { get; }

        /// <summary>When its last move ends.</summary>
        public TimeSpan End { get; }

        public bool IsHole { get; }

        /// <summary>
        /// The polygon it cuts out, or null for an open contour. A contour that runs on past its
        /// start is closed there, without the part cut again.
        /// </summary>
        public IReadOnlyList<Vector> Outline { get; }

        /// <summary>The longest gap between a contour's ends that still counts as closed.</summary>
        public static double MaxGap(Units units) => units == Units.Millimeters ? 6 : 0.25;

        private static bool IsOutline(CutSimulationStep step) =>
            step.Kind == CutSimulationStepKind.Cut && step.Layer is LayerType.Cut or LayerType.Display && step.Length > 0;

        private List<Vector> ClosedOutline(double maxGap)
        {
            if (moves.Count == 0)
                return null;
            var points = Seam() is var (index, fraction) ? PointsTo(index, fraction)
                : HasShortGap(maxGap) ? PointsTo(moves.Count - 1, 1)
                : null;
            return points?.Count >= 3 ? points : null;
        }

        private bool HasShortGap(double maxGap)
        {
            var gap = moves[0].Start.DistanceTo(moves[^1].End);
            return gap <= System.Math.Min(maxGap, GapShare * Length);
        }

        // Where the contour comes back to its start and then ends, or only cuts its own beginning
        // again (an overcut, however long); null when it never does.
        private (int Index, double Fraction)? Seam()
        {
            var start = moves[0].Start;
            var hasLeft = false;
            for (var i = 0; i < moves.Count; i++)
            {
                var move = moves[i];
                if (hasLeft && move.End.DistanceTo(start) > seamTolerance)
                {
                    var passing = move.FractionNearest(start);
                    if (move.PointAt(passing).DistanceTo(start) <= seamTolerance && RetracesFrom(i, passing))
                        return (i, passing);
                }

                hasLeft |= move.PointAt(0.5).DistanceTo(start) > seamTolerance;
                if (hasLeft && move.End.DistanceTo(start) <= seamTolerance && RetracesFrom(i, 1))
                    return (i, 1);
                hasLeft |= move.End.DistanceTo(start) > seamTolerance;
            }
            return null;
        }

        // True when what follows a place on the contour follows the contour's own beginning.
        private bool RetracesFrom(int index, double fraction)
        {
            var along = 0.0;
            for (var i = index; i < moves.Count; i++)
            {
                var from = i == index ? fraction : 0;
                var length = moves[i].Length * (1 - from);
                if (!Matches(i, from + (1 - from) / 2, along + length / 2) || !Matches(i, 1, along + length))
                    return false;
                along += length;
            }
            return true;
        }

        private bool Matches(int index, double fraction, double distance) =>
            moves[index].PointAt(fraction).DistanceTo(PointAlong(distance)) <= seamTolerance;

        private Vector PointAlong(double distance)
        {
            foreach (var move in moves)
            {
                if (distance <= move.Length)
                    return move.PointAt(distance / move.Length);
                distance -= move.Length;
            }
            return moves[^1].End;
        }

        private List<Vector> PointsTo(int index, double fraction)
        {
            var points = new List<Vector> { moves[0].Start };
            for (var i = 0; i < index; i++)
                AddPoints(points, moves[i], 1);
            AddPoints(points, moves[index], fraction);
            return points;
        }

        private static void AddPoints(List<Vector> points, CutSimulationStep move, double fraction)
        {
            var segments = move.IsArc
                ? System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Abs(move.Sweep) * fraction / ArcStepRadians))
                : 1;
            for (var k = 1; k <= segments; k++)
                points.Add(move.PointAt(fraction * k / segments));
        }
    }
}
