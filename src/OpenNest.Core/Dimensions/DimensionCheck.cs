using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    public enum DimensionStatus
    {
        /// <summary>The geometry measures what the drawing says.</summary>
        Matches,

        /// <summary>The drawing says one value and the geometry measures another.</summary>
        Differs,

        /// <summary>
        /// As <see cref="Differs"/>, and the drawing itself marks the dimension not to scale.
        /// </summary>
        NotToScale,

        /// <summary>
        /// Nothing could be compared; <see cref="DimensionFinding.Reason"/> says why.
        /// </summary>
        NotVerified,
    }

    /// <summary>One source dimension compared with the geometry it measures.</summary>
    public sealed class DimensionFinding
    {
        internal DimensionFinding() { }

        public SourceDimension Dimension { get; internal init; }

        public DimensionStatus Status { get; internal init; }

        /// <summary>What the drawing shows for the dimension.</summary>
        public string Says { get; internal init; }

        /// <summary>
        /// What the geometry measures, with the dimension's own scale applied; null when its
        /// points are not on the geometry.
        /// </summary>
        public double? Measured { get; internal init; }

        /// <summary>Why the dimension was not verified; null when it was.</summary>
        public string Reason { get; internal init; }

        /// <summary>The drawing marks the dimension as a reference.</summary>
        public bool IsReference { get; internal init; }

        public bool IsDiscrepancy =>
            Status is DimensionStatus.Differs or DimensionStatus.NotToScale;

        /// <summary>The measurement to three places, as OpenNest's own dimensions show.</summary>
        public string MeasuredText =>
            Measured is { } measured ? DimensionCheck.Format(measured) : string.Empty;
    }

    /// <summary>
    /// Every dimension of a drawing compared with its geometry. A drawing is only clear when
    /// <see cref="Verified"/> is above zero and <see cref="Differing"/> is zero: no findings, or
    /// none verified, means nothing was checked.
    /// </summary>
    public sealed class DimensionCheckResult
    {
        public static readonly DimensionCheckResult None = new(new List<DimensionFinding>());

        internal DimensionCheckResult(IReadOnlyList<DimensionFinding> findings)
        {
            Findings = findings;
            Differing = findings.Count(f => f.IsDiscrepancy);
            NotVerified = findings.Count(f => f.Status == DimensionStatus.NotVerified);
        }

        public IReadOnlyList<DimensionFinding> Findings { get; }

        /// <summary>Dimensions whose value differs from the geometry.</summary>
        public int Differing { get; }

        /// <summary>Dimensions that could not be compared.</summary>
        public int NotVerified { get; }

        /// <summary>Dimensions that were compared, matching or not.</summary>
        public int Verified => Findings.Count - NotVerified;
    }

    /// <summary>
    /// Compares the dimensions a source file draws with the geometry they sit on. A dimension is
    /// compared only when its points lie on the geometry, and the value compared is measured
    /// here from those points, never taken from the file.
    /// </summary>
    public static class DimensionCheck
    {
        /// <summary>
        /// How far a dimension's point may sit from the geometry and still be on it.
        /// </summary>
        public const double SnapTolerance = 0.001;

        public const string OffGeometry = "its points are not on the geometry";
        public const string NoCurve = "no circle or arc of that size is at its center";
        public const string NotAValue = "its text is a note, not a value";
        public const string AngleNotChecked = "angles are not checked yet";
        public const string OrdinateNotChecked = "ordinate dimensions are not checked yet";

        public static string NotImported(string space) =>
            $"it is in \"{space}\", which was not imported";

        /// <summary>
        /// Compares <paramref name="dimensions"/> with <paramref name="geometry"/>, the entities
        /// of the space the dimensions were drawn in.
        /// </summary>
        public static DimensionCheckResult Run(
            IEnumerable<SourceDimension> dimensions,
            IReadOnlyList<Entity> geometry
        ) => new(dimensions.Select(dimension => Check(dimension, geometry)).ToList());

        private static DimensionFinding Check(
            SourceDimension dimension,
            IReadOnlyList<Entity> geometry
        )
        {
            var says = Says(dimension);
            if (dimension.Space != null)
                return Unverified(dimension, says, NotImported(dimension.Space));

            var (measured, reason) = Measure(dimension, geometry);
            if (measured is not { } value)
                return Unverified(dimension, says, reason);

            if (!dimension.IsTyped)
                return Compared(dimension, says ?? Format(value), value, DimensionStatus.Matches);

            var stated = DimensionText.Parse(dimension.Text);
            if (stated == null)
                return Unverified(dimension, says, NotAValue, value);

            var agrees = stated.Agrees(value) || AgreesAlongAxis(dimension, stated);
            var status = agrees
                ? DimensionStatus.Matches
                : stated.IsNotToScale ? DimensionStatus.NotToScale : DimensionStatus.Differs;
            return Compared(dimension, says, value, status, stated);
        }

        // What the geometry measures for the dimension, at the dimension's scale; or why not.
        private static (double? Value, string Reason) Measure(
            SourceDimension dimension,
            IReadOnlyList<Entity> geometry
        )
        {
            switch (dimension.Kind)
            {
                case SourceDimensionKind.Linear:
                case SourceDimensionKind.Aligned:
                    if (!IsOnGeometry(dimension.First, geometry))
                        return (null, OffGeometry);
                    if (!IsOnGeometry(dimension.Second, geometry))
                        return (null, OffGeometry);
                    return (Span(dimension) * Factor(dimension), null);

                case SourceDimensionKind.Radius:
                case SourceDimensionKind.Diameter:
                    if (CurveRadius(dimension, geometry) is not { } radius)
                        return (null, NoCurve);
                    var size = dimension.Kind == SourceDimensionKind.Diameter ? 2 * radius : radius;
                    return (size * Factor(dimension), null);

                case SourceDimensionKind.Angular:
                    return (null, AngleNotChecked);

                default:
                    return (null, OrdinateNotChecked);
            }
        }

        private static double Span(SourceDimension dimension)
        {
            if (dimension.Kind == SourceDimensionKind.Aligned)
                return dimension.First.DistanceTo(dimension.Second);

            var span = dimension.Second - dimension.First;
            var along = new Vector(
                PortableMath.Cos(dimension.Direction),
                PortableMath.Sin(dimension.Direction)
            );
            return System.Math.Abs(span.DotProduct(along));
        }

        // A drafter often puts an aligned dimension across a slope and types the horizontal or
        // vertical distance it stands for; the geometry is right, so that is a match.
        private static bool AgreesAlongAxis(SourceDimension dimension, DimensionText stated)
        {
            if (dimension.Kind != SourceDimensionKind.Aligned)
                return false;

            var span = dimension.Second - dimension.First;
            var factor = Factor(dimension);
            return stated.Agrees(System.Math.Abs(span.X) * factor)
                || stated.Agrees(System.Math.Abs(span.Y) * factor);
        }

        private static double Factor(SourceDimension dimension) =>
            double.IsFinite(dimension.Scale) && dimension.Scale != 0
                ? System.Math.Abs(dimension.Scale)
                : 1;

        private static bool IsOnGeometry(Vector point, IReadOnlyList<Entity> geometry) =>
            geometry.Any(entity =>
                entity.ClosestPointTo(point).DistanceTo(point) <= SnapTolerance
                || CenterOf(entity) is { } center && center.DistanceTo(point) <= SnapTolerance);

        // The radius of the circle or arc the dimension's center and curve point both lie on.
        private static double? CurveRadius(
            SourceDimension dimension,
            IReadOnlyList<Entity> geometry
        )
        {
            var pointed = dimension.First.DistanceTo(dimension.Second);
            foreach (var entity in geometry)
            {
                if (CenterOf(entity) is not { } center || RadiusOf(entity) is not { } radius)
                    continue;
                if (center.DistanceTo(dimension.First) <= SnapTolerance
                    && System.Math.Abs(radius - pointed) <= SnapTolerance)
                    return radius;
            }
            return null;
        }

        private static Vector? CenterOf(Entity entity) => entity switch
        {
            Circle circle => circle.Center,
            Arc arc => arc.Center,
            _ => null,
        };

        private static double? RadiusOf(Entity entity) => entity switch
        {
            Circle circle => circle.Radius,
            Arc arc => arc.Radius,
            _ => null,
        };

        private static string Says(SourceDimension dimension)
        {
            var text = dimension.IsTyped ? dimension.Text : dimension.ShownText;
            var clean = DimensionText.Clean(text);
            return clean.Length > 0 ? clean : null;
        }

        internal static string Format(double value) =>
            value.ToString("0.000#", CultureInfo.InvariantCulture);

        private static DimensionFinding Compared(
            SourceDimension dimension,
            string says,
            double measured,
            DimensionStatus status,
            DimensionText stated = null
        ) => new()
        {
            Dimension = dimension,
            Status = status,
            Says = says,
            Measured = measured,
            IsReference = stated?.IsReference ?? false,
        };

        private static DimensionFinding Unverified(
            SourceDimension dimension,
            string says,
            string reason,
            double? measured = null
        ) => new()
        {
            Dimension = dimension,
            Status = DimensionStatus.NotVerified,
            Says = says,
            Measured = measured,
            Reason = reason,
        };
    }
}
