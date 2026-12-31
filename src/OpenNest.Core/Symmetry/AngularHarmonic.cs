using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenNest.Math;
using Vector = OpenNest.Geometry.Vector;

namespace OpenNest.Symmetry
{
    /// <summary>
    /// How strongly geometry repeats <paramref name="Order"/> times around a point, and at what
    /// angle. Mirroring turns the phase around, so a line of symmetry can only lie where the phase
    /// of every harmonic stays the same.
    /// </summary>
    /// <param name="Strength">From 0, no such repeat, to 1.</param>
    internal readonly record struct AngularHarmonic(int Order, double Strength, double Phase)
    {
        /// <summary>The angles, from 0 up to 180 degrees, a line of symmetry could have.</summary>
        public IEnumerable<double> MirrorAngles()
        {
            for (var i = 0; i < Order; i++)
            {
                var angle = (Phase + i * System.Math.PI) / Order;
                yield return angle < 0 ? angle + System.Math.PI : angle;
            }
        }

        /// <summary>
        /// The harmonics up to <paramref name="limit"/>, best at fixing an angle first.
        /// </summary>
        public static IEnumerable<AngularHarmonic> Strongest(
            List<CurveSample> samples, Vector center, int limit)
        {
            var sums = new Complex[limit + 1];
            foreach (var sample in samples)
                AddTo(sums, sample.Point - center, sample.Length);

            var whole = sums[0].Real;
            return Enumerable.Range(1, limit)
                .Select(order => new AngularHarmonic(
                    order,
                    sums[order].Magnitude / whole,
                    PortableMath.Atan2(sums[order].Imaginary, sums[order].Real)))
                .OrderByDescending(harmonic => harmonic.Strength * harmonic.Order);
        }

        // Weighted by distance squared, so geometry at the center, where angles mean nothing,
        // does not count.
        private static void AddTo(Complex[] sums, Vector fromCenter, double length)
        {
            var distance = fromCenter.DistanceTo(Vector.Zero);
            if (distance <= Tolerance.Epsilon)
                return;
            var turn = new Complex(fromCenter.X / distance, fromCenter.Y / distance);
            var term = new Complex(length * distance * distance, 0);
            for (var order = 0; order < sums.Length; order++)
            {
                sums[order] += term;
                term *= turn;
            }
        }
    }
}
