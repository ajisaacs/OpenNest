using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// Finds the views drawn to a scale their dimension style does not state: typed values that
    /// differ from the geometry, but all by one simple ratio.
    /// </summary>
    internal static class DimensionScales
    {
        /// <summary>
        /// How many values must pin a scale before it is taken as one.
        /// </summary>
        public const int MinimumAgreeing = 3;

        // Drawing scales are simple fractions: one to a whole number (1:2, 1:12, 20:1), or two
        // parts of at most this (3:4, 3:8). A ratio that is no such fraction is a wrong value,
        // not a scale.
        private const int LargestPart = 8;

        // Millimeters dimensioned on inch geometry and the reverse, which no simple fraction is.
        private static readonly double[] UnitScales = [25.4, 1 / 25.4];

        // A value pins a scale only when its last place is finer than this share of it. "5" over
        // 4.6, 4.7 or 4.8 agrees with any scale near 1.1, so coarse values that happen to share
        // one prove nothing; they may join a scale that three finer values pin.
        private const double CoarsestPinningStep = 0.02;

        /// <summary>
        /// Sets <see cref="DimensionReading.Scale"/> on the readings that agree on a scale, the
        /// scale the most values pin first.
        /// </summary>
        public static void Assign(IReadOnlyList<DimensionReading> readings)
        {
            var differing = readings.Where(IsCandidate).ToList();
            while (MostPinned(differing) is { } scale)
            {
                var drawnToIt = differing.Where(r => DimensionCheck.Agrees(r, scale)).ToList();
                foreach (var reading in drawnToIt)
                    reading.Scale = scale;
                differing = differing.Except(drawnToIt).ToList();
            }
        }

        // A typed value that differs from its geometry, is not marked not to scale and does not
        // run across a shortened view, which makes a ratio of its own.
        private static bool IsCandidate(DimensionReading reading) =>
            reading
                is
            {
                Drawn: > 0,
                IsShortened: false,
                Stated: { IsNotToScale: false, Value: > 0 },
            }
            && !DimensionCheck.Agrees(reading, reading.Scale);

        // The scale the most values pin, each value proposing the simplest scale it agrees at;
        // null when none is pinned by enough of them.
        private static double? MostPinned(List<DimensionReading> differing)
        {
            double? best = null;
            var most = MinimumAgreeing - 1;
            foreach (var scale in differing.Select(SimplestScale).OfType<double>().Distinct())
            {
                var pinning = differing.Count(r => Pins(r) && DimensionCheck.Agrees(r, scale));
                if (pinning > most || (pinning == most && IsNearerFullSize(scale, best)))
                    (best, most) = (scale, pinning);
            }
            return best;
        }

        // Breaks a tie between two scales the same way whatever order the dimensions come in.
        private static bool IsNearerFullSize(double scale, double? than) =>
            than is { } other
            && System.Math.Abs(System.Math.Log(scale)) < System.Math.Abs(System.Math.Log(other));

        private static bool Pins(DimensionReading reading) =>
            reading.Stated.Step <= CoarsestPinningStep * reading.Stated.Value;

        // The simplest scale the reading agrees at: 6.67 over 20 is 1 to 3, not the 0.3335 the
        // rounded value divides out to.
        private static double? SimplestScale(DimensionReading reading)
        {
            var ratio = reading.Stated.Value / reading.Drawn.Value;
            foreach (var scale in SimpleFractions(ratio).Concat(UnitScales))
            {
                if (IsScaleOf(reading, scale))
                    return scale;
            }
            return null;
        }

        // The simple fractions nearest the ratio, one part counted up from 1.
        private static IEnumerable<double> SimpleFractions(double ratio)
        {
            for (var part = 1; part <= LargestPart; part++)
            {
                var over = System.Math.Round(ratio * part);
                var under = System.Math.Round(part / ratio);
                if (IsSimple(part, over))
                    yield return over / part;
                if (IsSimple(part, under))
                    yield return part / under;
            }
        }

        private static bool IsSimple(int part, double other) => part == 1 || other <= LargestPart;

        private static bool IsScaleOf(DimensionReading reading, double scale) =>
            double.IsFinite(scale)
            && scale > 0
            && DimensionScale.IsScale(scale)
            && DimensionCheck.Agrees(reading, scale);
    }
}
