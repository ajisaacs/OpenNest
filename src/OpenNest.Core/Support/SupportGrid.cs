using System;
using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.Support
{
    /// <summary>
    /// A laser bed whose parts rest on a regular grid of contact points: one point every
    /// <see cref="PitchX"/> along X and every <see cref="PitchY"/> along Y, the first at
    /// (<see cref="OffsetX"/>, <see cref="OffsetY"/>) measured from the plate origin into the
    /// sheet, with no points between the origin and the first. A sheet in another quadrant sees the same grid mirrored, since it lies on the
    /// other side of the origin. Lengths are in the nest's units.
    /// </summary>
    public sealed class SupportGrid : SupportBed
    {
        public SupportGrid(double pitchX, double pitchY, double offsetX = 0, double offsetY = 0,
            double registrationTolerance = 0, double stabilityMargin = 0)
            : base(registrationTolerance, stabilityMargin)
        {
            PitchX = Positive(pitchX, nameof(pitchX));
            PitchY = Positive(pitchY, nameof(pitchY));
            OffsetX = Finite(offsetX, nameof(offsetX));
            OffsetY = Finite(offsetY, nameof(offsetY));
        }

        public double PitchX { get; }
        public double PitchY { get; }
        public double OffsetX { get; }
        public double OffsetY { get; }

        public override IReadOnlyList<Vector> Contacts(SupportMaterial material, int quadrant, Vector shift,
            bool extremesOnly = false)
        {
            ArgumentNullException.ThrowIfNull(material);
            var contacts = new List<Vector>();
            if (!material.IsComplete)
                return contacts;

            // The grid's world lattice: OffsetX into the sheet from the origin, then every PitchX.
            var signX = SignX(quadrant);
            var baseX = signX * OffsetX + shift.X;
            var baseY = SignY(quadrant) * OffsetY + shift.Y;
            var (firstRow, lastRow) = Rows(material.Bounds, baseY, quadrant);
            for (var row = firstRow; row <= lastRow; row++)
            {
                var y = baseY + row * PitchY;
                foreach (var (start, end) in material.SpansAtY(y))
                {
                    var (firstColumn, lastColumn) = OnBed(System.Math.Ceiling((start - baseX) / PitchX),
                        System.Math.Floor((end - baseX) / PitchX), signX);
                    var first = (long)firstColumn;
                    var last = (long)lastColumn;
                    if (first > last)
                        continue;
                    // Within one span only its end points can be corners of the contacts' hull.
                    if (extremesOnly)
                    {
                        contacts.Add(new Vector(baseX + first * PitchX, y));
                        if (last != first)
                            contacts.Add(new Vector(baseX + last * PitchX, y));
                        continue;
                    }
                    for (var column = first; column <= last; column++)
                        contacts.Add(new Vector(baseX + column * PitchX, y));
                }
            }
            return contacts;
        }

        /// <summary>
        /// The grid points within <paramref name="region"/> (world coordinates) on a sheet in
        /// <paramref name="quadrant"/>, for display; empty when there would be more than
        /// <paramref name="limit"/>.
        /// </summary>
        public IReadOnlyList<Vector> PointsIn(Box region, int quadrant, int limit = 20000)
        {
            ArgumentNullException.ThrowIfNull(region);
            var baseX = SignX(quadrant) * OffsetX;
            var baseY = SignY(quadrant) * OffsetY;
            var (firstColumn, lastColumn) = OnBed(System.Math.Ceiling((region.Left - baseX) / PitchX),
                System.Math.Floor((region.Right - baseX) / PitchX), SignX(quadrant));
            var (firstRow, lastRow) = Rows(region, baseY, quadrant);
            var count = (lastColumn - firstColumn + 1) * (lastRow - firstRow + 1);
            if (!double.IsFinite(count) || count <= 0 || count > limit)
                return Array.Empty<Vector>();

            var points = new List<Vector>((int)count);
            for (var row = firstRow; row <= lastRow; row++)
                for (var column = firstColumn; column <= lastColumn; column++)
                    points.Add(new Vector(baseX + column * PitchX, baseY + row * PitchY));
            return points;
        }

        /// <summary>Half a pitch, less the registration tolerance the points may shift by.</summary>
        public override double SliceLineClearance(bool alongX) =>
            System.Math.Max(0, (alongX ? PitchY : PitchX) / 2 - RegistrationTolerance);

        /// <summary>
        /// Every line midway between two neighboring rows or columns of points that crosses
        /// <paramref name="region"/>: a cut along one stays half a pitch from every point, so it
        /// never cuts into the grid.
        /// </summary>
        public override IReadOnlyList<SliceLine> SliceLines(Box region, int quadrant)
        {
            ArgumentNullException.ThrowIfNull(region);
            var lines = new List<SliceLine>();
            var signX = SignX(quadrant);
            var signY = SignY(quadrant);
            // Line n lies half a pitch past point row n, into the sheet, so it has a row on each side.
            var baseX = signX * (OffsetX + PitchX / 2);
            var baseY = signY * (OffsetY + PitchY / 2);
            var (firstRow, lastRow) = OnBed(System.Math.Ceiling((region.Bottom - baseY) / PitchY),
                System.Math.Floor((region.Top - baseY) / PitchY), signY);
            for (var row = firstRow; row <= lastRow; row++)
                lines.Add(new SliceLine(true, baseY + row * PitchY));
            var (firstColumn, lastColumn) = OnBed(System.Math.Ceiling((region.Left - baseX) / PitchX),
                System.Math.Floor((region.Right - baseX) / PitchX), signX);
            for (var column = firstColumn; column <= lastColumn; column++)
                lines.Add(new SliceLine(false, baseX + column * PitchX));
            return lines;
        }

        /// <summary>The rows of points on the bed between <paramref name="region"/>'s bottom and top.</summary>
        private (double First, double Last) Rows(Box region, double baseY, int quadrant) =>
            OnBed(System.Math.Ceiling((region.Bottom - baseY) / PitchY),
                System.Math.Floor((region.Top - baseY) / PitchY), SignY(quadrant));

        public override SupportBed Scaled(double factor) =>
            new SupportGrid(PitchX * factor, PitchY * factor, OffsetX * factor, OffsetY * factor,
                RegistrationTolerance * factor, StabilityMargin * factor);

        public override bool Equals(SupportBed other) =>
            other is SupportGrid grid
            && grid.PitchX == PitchX && grid.PitchY == PitchY
            && grid.OffsetX == OffsetX && grid.OffsetY == OffsetY
            && grid.RegistrationTolerance == RegistrationTolerance
            && grid.StabilityMargin == StabilityMargin;

        public override int GetHashCode() =>
            HashCode.Combine(PitchX, PitchY, OffsetX, OffsetY, RegistrationTolerance, StabilityMargin);

        private static double Positive(double value, string name) =>
            double.IsFinite(value) && value > 0 ? value
                : throw new ArgumentOutOfRangeException(name, "Grid pitch must be finite and positive.");

        private static double Finite(double value, string name) =>
            double.IsFinite(value) ? value
                : throw new ArgumentOutOfRangeException(name, "Grid offset must be finite.");
    }
}
