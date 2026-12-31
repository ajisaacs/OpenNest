using System;
using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Symmetry
{
    /// <summary>A point on a curve and the length of curve it stands for.</summary>
    /// <param name="Beside">A point a little farther along, to tell the way the curve runs.</param>
    internal readonly record struct CurveSample(
        Vector Point, Vector Beside, double Length, Entity Entity);

    /// <summary>
    /// Reads curves as points weighted by length, so sums over them do not depend on how an edge
    /// is split into entities.
    /// </summary>
    internal static class CurveSampler
    {
        private const double LargestSweep = System.Math.PI / 6;
        private const double BesideShare = 0.3;

        // Three-point Gauss-Legendre: places on a piece and their shares of its length.
        private static readonly (double At, double Share)[] Places =
        [
            (0.5 - 0.3872983346207417, 5.0 / 18),
            (0.5, 8.0 / 18),
            (0.5 + 0.3872983346207417, 5.0 / 18),
        ];

        public static List<CurveSample> Sample(IEnumerable<Entity> entities, double step)
        {
            var samples = new List<CurveSample>();
            foreach (var entity in entities)
            {
                var length = entity.Length;
                var pieces = PieceCount(entity, length, step);
                for (var piece = 0; piece < pieces; piece++)
                {
                    foreach (var (at, share) in Places)
                    {
                        var point = PointAt(entity, (piece + at) / pieces);
                        var besideAt = at > 0.5 ? at - BesideShare : at + BesideShare;
                        var beside = PointAt(entity, (piece + besideAt) / pieces);
                        samples.Add(new CurveSample(
                            point, beside, length / pieces * share, entity));
                    }
                }
            }
            return samples;
        }

        /// <summary>The point a share of the way along a line, arc or circle.</summary>
        public static Vector PointAt(Entity entity, double share) => entity switch
        {
            Line line => line.StartPoint + (line.EndPoint - line.StartPoint) * share,
            Arc arc => PointOnCircle(arc.Center, arc.Radius,
                arc.StartAngle + (arc.IsReversed ? -share : share) * arc.SweepAngle()),
            Circle circle => PointOnCircle(circle.Center, circle.Radius, share * Angle.TwoPI),
            _ => throw new ArgumentException("Not a line, arc or circle.", nameof(entity)),
        };

        private static int PieceCount(Entity entity, double length, double step)
        {
            var sweep = entity switch
            {
                Arc arc => arc.SweepAngle(),
                Circle => Angle.TwoPI,
                _ => 0,
            };
            var pieces = System.Math.Max(length / step, sweep / LargestSweep);
            return System.Math.Max(1, (int)System.Math.Ceiling(pieces));
        }

        private static Vector PointOnCircle(Vector center, double radius, double angle) =>
            center + new Vector(PortableMath.Cos(angle), PortableMath.Sin(angle)) * radius;
    }
}
