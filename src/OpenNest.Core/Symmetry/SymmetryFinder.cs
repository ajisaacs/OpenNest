using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Bending;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Symmetry
{
    /// <summary>
    /// Finds the lines a part's cut geometry mirrors across. Every such line passes through the
    /// centroid of the geometry, and its angle shows in how the geometry is spread around that
    /// point, so a few angles are proposed and each is proved by mirroring the geometry onto
    /// itself.
    /// </summary>
    public static class SymmetryFinder
    {
        // The most lines of symmetry looked for: first the usual, then as on a fine-toothed gear.
        private static readonly int[] HarmonicLimits = [64, 360];

        // A harmonic weaker than this share of the whole is rounding, not shape.
        private const double WeakestHarmonic = 1e-4;
        private const int HarmonicsTried = 3;

        // Two proposals closer than this are one line; real ones are at least twice as far apart.
        private const double SameLineAngle = System.Math.PI / 720;

        // Lines at these angles all mirror only a round part.
        private static readonly double[] RoundProbeAngles = [0.1234, 0.7071, 1.9283];

        // A small part is held closer than the tolerance, or anything tiny would be symmetric.
        private const double SmallestToleranceShare = 1.0 / 500;
        private const double OverhangShare = 0.1;

        /// <summary>How far off a mirrored edge may be: less than the machine would show.</summary>
        public static double ToleranceFor(Units units) => units == Units.Inches ? 0.005 : 0.1;

        /// <summary>
        /// The lines of symmetry of what <paramref name="entities"/> cut. Etch marks do not count,
        /// and bends are only compared with the lines found.
        /// </summary>
        public static PartSymmetry Find(
            IEnumerable<Entity> entities, IReadOnlyCollection<Bend> bends, double tolerance)
        {
            var cut = entities
                .Where(entity => entity is Line or Arc or Circle && EntityRoles.CanOutline(entity))
                .Where(entity => entity.Length > Tolerance.Epsilon)
                .ToList();
            if (cut.Count == 0)
                return PartSymmetry.None;

            var outline = new MirrorOutline(cut, HarmonicLimits[0], tolerance / 2);
            if (outline.Radius <= Tolerance.Epsilon)
                return PartSymmetry.None;

            var allowed = System.Math.Min(tolerance, outline.Radius * SmallestToleranceShare);
            var isRound = RoundProbeAngles.All(angle => outline.MirrorsAcross(angle, allowed));
            bends ??= [];
            var angles = isRound ? RoundPartAngles(bends) : FindAngles(cut, outline, allowed);
            var lines = angles
                .Select(angle => ToSymmetryLine(outline, angle, bends, allowed))
                .ToList();
            return new PartSymmetry(lines, isRound);
        }

        // Any two lines would do, but only ones along and across a bend can match it.
        private static List<double> RoundPartAngles(IReadOnlyCollection<Bend> bends)
        {
            var angle = bends.FirstOrDefault()?.LineAngle ?? 0;
            return [angle, angle + Angle.HalfPI];
        }

        private static List<double> FindAngles(
            List<Entity> cut, MirrorOutline outline, double tolerance)
        {
            foreach (var limit in HarmonicLimits)
            {
                var samples = outline.CountOnce(CurveSampler.Sample(cut, outline.Radius / limit));
                var harmonics = AngularHarmonic.Strongest(samples, outline.Center, limit)
                    .Where(harmonic => harmonic.Strength > WeakestHarmonic)
                    .Take(HarmonicsTried)
                    .ToList();
                if (harmonics.Count > 0)
                    return ProvenAngles(harmonics, outline, tolerance);
            }
            return [];
        }

        private static List<double> ProvenAngles(
            List<AngularHarmonic> harmonics, MirrorOutline outline, double tolerance)
        {
            var proven = new List<double>();
            foreach (var angle in harmonics.SelectMany(harmonic => harmonic.MirrorAngles()))
            {
                if (!proven.Exists(known => IsSameLine(known, angle))
                    && outline.MirrorsAcross(angle, tolerance))
                    proven.Add(angle);
            }
            proven.Sort();
            return proven;
        }

        // A line at 179.9 degrees is next to one at 0.
        private static bool IsSameLine(double a, double b)
        {
            var apart = System.Math.Abs(a - b) % System.Math.PI;
            return System.Math.Min(apart, System.Math.PI - apart) < SameLineAngle;
        }

        private static SymmetryLine ToSymmetryLine(
            MirrorOutline outline, double angle, IReadOnlyCollection<Bend> bends, double tolerance)
        {
            var mirror = new Mirror(outline.Center, angle);
            var matchesBends = bends.All(bend =>
                bends.Any(other => IsMirrored(bend, other, mirror, tolerance)));
            return new SymmetryLine(
                outline.LineAcross(angle, outline.Radius * OverhangShare), matchesBends);
        }

        private static bool IsMirrored(Bend bend, Bend other, Mirror mirror, double tolerance)
        {
            if (bend.Direction != other.Direction || bend.Angle != other.Angle)
                return false;
            var start = mirror.Map(bend.StartPoint);
            var end = mirror.Map(bend.EndPoint);
            bool Joins(Vector a, Vector b) =>
                start.DistanceTo(a) <= tolerance && end.DistanceTo(b) <= tolerance;
            return Joins(other.StartPoint, other.EndPoint)
                || Joins(other.EndPoint, other.StartPoint);
        }
    }
}
