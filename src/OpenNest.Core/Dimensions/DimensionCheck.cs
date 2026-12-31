using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    public enum DimensionStatus
    {
        /// <summary>
        /// The geometry measures what the drawing says, at the scale the dimension is drawn to
        /// (<see cref="DimensionFinding.Scale"/>).
        /// </summary>
        Matches,

        /// <summary>The drawing says one value and the geometry measures another.</summary>
        Differs,

        /// <summary>
        /// As <see cref="Differs"/>, and the drawing itself marks the dimension not to scale.
        /// </summary>
        NotToScale,

        /// <summary>
        /// The drawing says more than the geometry measures, across a view shortened with break
        /// lines: the value may be right, and the part drawn is shorter than it.
        /// </summary>
        Shortened,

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
        /// What the geometry measures at the dimension's scale: its style's factor, or the scale
        /// its view turned out to be drawn to (<see cref="Scale"/>). Null when its points are
        /// not on the geometry.
        /// </summary>
        public double? Measured { get; internal init; }

        /// <summary>
        /// What the geometry measures as it is, before any scale: the size it would be cut. Null
        /// when its points are not on the geometry.
        /// </summary>
        public double? Drawn { get; internal init; }

        /// <summary>
        /// The line <see cref="Drawn"/> was measured along, to mark on the drawing. Null when
        /// its points are not on the geometry.
        /// </summary>
        public MeasuredSpan? Span { get; internal init; }

        /// <summary>Why the dimension was not verified; null when it was.</summary>
        public string Reason { get; internal init; }

        /// <summary>The drawing marks the dimension as a reference.</summary>
        public bool IsReference { get; internal init; }

        /// <summary>
        /// The scale the dimension matches at, dimensioned size over drawn size, when that is
        /// not 1: its view is drawn to that scale. Null for a dimension drawn full size.
        /// </summary>
        public double? Scale { get; internal init; }

        public bool IsDiscrepancy =>
            Status is DimensionStatus.Differs or DimensionStatus.NotToScale;

        /// <summary>The measurement to three places, as OpenNest's own dimensions show.</summary>
        public string MeasuredText =>
            Measured is { } measured ? DimensionCheck.Format(measured) : string.Empty;

        /// <summary><see cref="Drawn"/>, written as <see cref="MeasuredText"/> is.</summary>
        public string DrawnText => Drawn is { } drawn ? DimensionCheck.Format(drawn) : string.Empty;
    }

    /// <summary>
    /// Every dimension of a drawing compared with its geometry. A drawing is only clear when
    /// <see cref="Verified"/> is above zero and <see cref="Issues"/> is zero: no findings, or
    /// none verified, means nothing was checked.
    /// </summary>
    public sealed class DimensionCheckResult
    {
        public static readonly DimensionCheckResult None = new([], []);

        // What was measured in the file, kept so a resized drawing is judged without measuring
        // it again: its gaps and tolerances are the file's.
        private readonly IReadOnlyList<DimensionReading> readings;

        // Dimensions that can be another view's as well as this one's.
        private readonly IReadOnlySet<SourceDimension> shared;

        internal DimensionCheckResult(
            IReadOnlyList<DimensionFinding> findings,
            IReadOnlyList<DimensionReading> readings,
            IReadOnlySet<SourceDimension> shared = null
        )
        {
            this.readings = readings;
            this.shared = shared ?? new HashSet<SourceDimension>();
            Findings = findings;
            Differing = findings.Count(f => f.IsDiscrepancy);
            Shortened = findings.Count(f => f.Status == DimensionStatus.Shortened);
            NotVerified = findings.Count(f => f.Status == DimensionStatus.NotVerified);
            Scales = DimensionScale.Group(findings);
        }

        /// <summary>One for each of the file's dimensions, in its order.</summary>
        public IReadOnlyList<DimensionFinding> Findings { get; }

        /// <summary>
        /// The result for the drawing once <paramref name="transform"/> has moved it: the same
        /// dimensions, in the same order, compared with its new size. A flip and a change of
        /// units leave every status as it was.
        /// </summary>
        public DimensionCheckResult Moved(DrawingTransform transform) =>
            DimensionCheck.Conclude(readings.Select(r => r.Moved(transform)).ToList());

        /// <summary>
        /// The result for only the dimensions that measure <paramref name="view"/>, which holds
        /// <paramref name="geometry"/>; <paramref name="others"/> is the rest of the drawing. A
        /// detail at another scale, or an edge view's dimensions, say nothing about the part's
        /// own size, even drawn in a notch of the part. One that may measure the part is kept, so
        /// that a wrong value stays flagged, but only one that measures nothing else can tell
        /// the part's scale (<see cref="FullSizeFactor"/>).
        /// </summary>
        public DimensionCheckResult On(
            DrawingView view,
            IReadOnlyList<Entity> geometry,
            IReadOnlyList<Entity> others)
        {
            // Searched for without the part, which hides a detail drawn in its notch.
            var views = DrawingViews.Find(others, []).Views;
            var otherViews = others
                .Where(e => views.Any(v => DrawingViews.Holds(v, e)))
                .ToList();
            var on = readings.Where(r => IsOn(view, geometry, otherViews, r)).ToList();
            var shared = on
                .Where(r => r.Drawn != null
                    && (!DimensionCheck.Measures(r.Dimension, geometry)
                        || DimensionCheck.Measures(r.Dimension, others)))
                .Select(r => r.Dimension)
                .ToHashSet();
            return DimensionCheck.Conclude(on, shared);
        }

        /// <summary>
        /// How many times larger to make the drawing so that every dimension compared states its
        /// size; null when they do not all agree on one scale. A change of units, alone or with
        /// a scale, is never offered: whether a file is in inches or millimeters is for the user
        /// to say.
        /// </summary>
        public double? FullSizeFactor =>
            Scales is [{ MixesUnits: false } scale]
            && scale.Count == Verified
            && Shortened == 0
            && Findings.Any(f => f.Scale != null && !shared.Contains(f.Dimension))
            && !Findings.Any(finding => StatesAnother(finding, scale))
                ? scale.Ratio
                : null;

        // One that was measured belongs to the geometry it was measured on. A length can also
        // run to a point within the part's bounds that nothing of it is at, such as the sharp
        // corner of a fillet, or between two of them; it is the part's unless another view has
        // both ends. Where one that was not measured belongs can only be told by where it is.
        private static bool IsOn(
            DrawingView view,
            IReadOnlyList<Entity> geometry,
            IReadOnlyList<Entity> otherViews,
            DimensionReading reading)
        {
            var dimension = reading.Dimension;
            if (reading.Drawn != null && DimensionCheck.Measures(dimension, geometry))
                return true;
            var points = dimension.MeasuredPoints.ToList();
            if (points.Count == 0 || !points.TrueForAll(p => DrawingViews.Measures(view, p)))
                return false;
            return reading.Drawn == null
                || !DimensionCheck.Measures(dimension, otherViews)
                || (dimension.Kind is SourceDimensionKind.Linear or SourceDimensionKind.Aligned
                    && points.Exists(p =>
                        DimensionCheck.IsAFeature(p, dimension.Direction, geometry)));
        }

        // An untyped dimension that was not verified still tells the scale CAD drew it at, or
        // shows the geometry's own size, scale or no scale.
        private static bool StatesAnother(DimensionFinding finding, DimensionScale scale)
        {
            var dimension = finding.Dimension;
            if (finding.Status != DimensionStatus.NotVerified
                || dimension.IsTyped
                || dimension.Kind == SourceDimensionKind.Angular)
                return false;
            return DimensionScale.LabelOf(DimensionCheck.Factor(dimension)) != scale.Label
                || (finding.Drawn is { } drawn
                    && !string.IsNullOrWhiteSpace(dimension.DrawnText)
                    && DimensionText.Draws(dimension.DrawnText, drawn));
        }

        /// <summary>Dimensions whose value differs from the geometry.</summary>
        public int Differing { get; }

        /// <summary>Dimensions across a view shortened with break lines.</summary>
        public int Shortened { get; }

        /// <summary>Dimensions that could not be compared.</summary>
        public int NotVerified { get; }

        /// <summary>
        /// Dimensions that were compared, matching or not; one across a shortened view was not.
        /// </summary>
        public int Verified => Findings.Count - NotVerified - Shortened;

        /// <summary>
        /// The scales the drawing's views are drawn to, other than full size, largest group
        /// first. Geometry drawn to a scale is not the size its dimensions state.
        /// </summary>
        public IReadOnlyList<DimensionScale> Scales { get; }

        /// <summary>
        /// What the drawing is flagged for: each differing dimension, each scale and, once,
        /// shortened views.
        /// </summary>
        public int Issues => Differing + Scales.Count + (Shortened > 0 ? 1 : 0);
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

        // How far past a hole's edge, in radii, a line locating it may start. On customer drawings
        // nearly all start within one; the smallest holes need a little more.
        private const double PastEdgeInRadii = 1.5;

        public const string OffGeometry = "its points are not on the geometry";
        public const string NoCurve = "no circle or arc of that size is at its center";
        public const string NotAValue = "its text is a note, not a value";
        public const string NotAsDrawn = "the number drawn is not what the geometry measures";
        public const string AngleNotChecked = "angles are not checked yet";
        public const string NoDatum = "no 0 dimension shows where it is measured from";
        public const string TurnedAxes = "its axes are turned from the drawing's X and Y";

        public static string NotImported(string space) =>
            $"it is in \"{space}\", which was not imported";

        /// <summary>
        /// Compares <paramref name="dimensions"/> with <paramref name="geometry"/>, the entities
        /// of the space the dimensions were drawn in.
        /// </summary>
        public static DimensionCheckResult Run(
            IEnumerable<SourceDimension> dimensions,
            IReadOnlyList<Entity> geometry
        )
        {
            var drawn = dimensions.ToList();
            var datums = OrdinateDatums.Find(drawn);
            var readings = drawn.Select(dimension => Read(dimension, geometry, datums)).ToList();
            MarkShortened(readings, geometry, datums);
            return Conclude(readings);
        }

        /// <summary>Settles the scale each reading is compared at, then what it shows.</summary>
        internal static DimensionCheckResult Conclude(
            IReadOnlyList<DimensionReading> readings,
            IReadOnlySet<SourceDimension> shared = null
        )
        {
            foreach (var reading in readings)
                reading.Scale = reading.StartingScale();
            DimensionScales.Assign(readings);
            return new(readings.Select(Finding).ToList(), readings, shared);
        }

        private static DimensionReading Read(
            SourceDimension dimension,
            IReadOnlyList<Entity> geometry,
            OrdinateDatums datums
        )
        {
            var factor = Factor(dimension);
            var reading = new DimensionReading
            {
                Dimension = dimension,
                Says = Says(dimension),
                Stated = dimension.IsTyped ? DimensionText.Parse(dimension.Text) : null,
                Factor = factor,
                StatesScale = DimensionScale.IsScale(factor),
                Scale = factor,
                SpansAlongAxes = SpansAlongAxes(dimension),
            };
            if (dimension.Space != null)
                reading.Reason = NotImported(dimension.Space);
            else
                (reading.Drawn, reading.Reason) = Measure(dimension, geometry, datums);
            if (MeasuresFromNowhere(reading, datums))
                (reading.Drawn, reading.Reason) = (null, NoDatum);
            if (reading.Drawn != null)
                reading.Span = MeasuredSpan.Of(dimension, datums.AnchorOf(dimension));
            return reading;
        }

        // Only a value larger than its geometry can be a view shortened, so most drawings are
        // never searched for breaks.
        private static void MarkShortened(
            List<DimensionReading> readings,
            IReadOnlyList<Entity> geometry,
            OrdinateDatums datums
        )
        {
            var views = new ShortenedViews(geometry);
            foreach (var reading in readings)
            {
                reading.IsShortened =
                    reading is { Measured: { } measured, Stated: { IsNotToScale: false } stated }
                    && stated.Value > measured
                    && !Agrees(reading, reading.Scale)
                    && views.IsAcrossABreak(
                        reading.Dimension, datums.AnchorOf(reading.Dimension));
            }
        }

        // A typed ordinate that disagrees with the origin the file stores, in a set that does
        // not show its origin: the value may be right and the stored origin stale.
        private static bool MeasuresFromNowhere(DimensionReading reading, OrdinateDatums datums) =>
            reading.Dimension.Kind == SourceDimensionKind.Ordinate
            && reading is { Drawn: not null, Stated: not null }
            && datums.AnchorOf(reading.Dimension) == null
            && !Agrees(reading, reading.Scale);

        private static DimensionFinding Finding(DimensionReading reading)
        {
            var dimension = reading.Dimension;
            if (reading.Drawn is not { } drawn)
                return Unverified(reading, reading.Says, reading.Reason);

            var measured = drawn * reading.Scale;
            if (!dimension.IsTyped)
                return AsDrawn(reading, measured);
            if (reading.Stated == null)
                return Unverified(reading, reading.Says, NotAValue, measured);

            // Resizing can bring the value to what is drawn, but a piece of the view is missing
            // still; or leave the value the smaller one, which no missing piece explains.
            var agrees = Agrees(reading, reading.Scale);
            if (reading.IsShortened && (agrees || reading.Stated.Value > measured))
                return Compared(reading, reading.Says, DimensionStatus.Shortened);

            if (agrees)
                return Compared(reading, reading.Says, DimensionStatus.Matches);

            var differs = reading.Stated.IsNotToScale
                ? DimensionStatus.NotToScale
                : DimensionStatus.Differs;
            return Compared(reading, reading.Says, differs);
        }

        // CAD wrote this value itself, so it matches unless what it drew is no longer, or never
        // was, what the geometry measures. Why cannot be told from the file, so it never differs.
        private static DimensionFinding AsDrawn(DimensionReading reading, double measured)
        {
            var says = reading.Says ?? Format(measured);
            return DrawsWhatIsMeasured(reading, measured)
                ? Compared(reading, says, DimensionStatus.Matches)
                : Unverified(reading, says, NotAsDrawn, measured);
        }

        private static bool DrawsWhatIsMeasured(DimensionReading reading, double measured)
        {
            var drawnText = reading.Dimension.DrawnText;
            return string.IsNullOrWhiteSpace(drawnText)
                || DimensionText.Draws(drawnText, measured)
                || reading.SpansAlongAxes
                    .Any(span => DimensionText.Draws(drawnText, span * reading.Scale));
        }

        /// <summary>
        /// True when the reading's text states what its geometry measures at
        /// <paramref name="scale"/>.
        /// </summary>
        internal static bool Agrees(DimensionReading reading, double scale) =>
            reading is { Drawn: { } drawn, Stated: { } stated }
            && (stated.Agrees(drawn * scale) || AgreesAlongAxis(reading, stated, scale));

        // What the geometry measures for the dimension as drawn, before any scale; or why not.
        private static (double? Value, string Reason) Measure(
            SourceDimension dimension,
            IReadOnlyList<Entity> geometry,
            OrdinateDatums datums
        )
        {
            switch (dimension.Kind)
            {
                case SourceDimensionKind.Linear:
                    if (!IsAFeature(dimension.First, dimension.Direction, geometry))
                        return (null, OffGeometry);
                    if (!IsAFeature(dimension.Second, dimension.Direction, geometry))
                        return (null, OffGeometry);
                    return (Span(dimension), null);

                case SourceDimensionKind.Aligned:
                    if (!IsOnGeometry(dimension.First, geometry))
                        return (null, OffGeometry);
                    if (!IsOnGeometry(dimension.Second, geometry))
                        return (null, OffGeometry);
                    return (Span(dimension), null);

                case SourceDimensionKind.Radius:
                case SourceDimensionKind.Diameter:
                    if (CurveRadius(dimension, geometry) is not { } radius)
                        return (null, NoCurve);
                    var size = dimension.Kind == SourceDimensionKind.Diameter ? 2 * radius : radius;
                    return (size, null);

                case SourceDimensionKind.Angular:
                    return (null, AngleNotChecked);

                default:
                    return OrdinateMeasure.Measure(dimension, geometry, datums.AnchorOf(dimension));
            }
        }

        /// <summary>
        /// Whether what the dimension measures is all on <paramref name="geometry"/>, by the
        /// rules it was measured with.
        /// </summary>
        internal static bool Measures(
            SourceDimension dimension, IReadOnlyList<Entity> geometry) =>
            dimension.Kind switch
            {
                SourceDimensionKind.Linear =>
                    IsAFeature(dimension.First, dimension.Direction, geometry)
                    && IsAFeature(dimension.Second, dimension.Direction, geometry),
                SourceDimensionKind.Aligned =>
                    IsOnGeometry(dimension.First, geometry)
                    && IsOnGeometry(dimension.Second, geometry),
                SourceDimensionKind.Radius or SourceDimensionKind.Diameter =>
                    CurveRadius(dimension, geometry) != null,
                SourceDimensionKind.Ordinate =>
                    IsAFeature(dimension.Second, dimension.Direction, geometry),
                _ => false,
            };

        private static double Span(SourceDimension dimension)
        {
            if (dimension.Kind == SourceDimensionKind.Aligned)
                return dimension.First.DistanceTo(dimension.Second);

            var span = dimension.Second - dimension.First;
            return System.Math.Abs(span.DotProduct(Along(dimension.Direction)));
        }

        private static Vector Along(double direction) =>
            new(PortableMath.Cos(direction), PortableMath.Sin(direction));

        // A drafter often puts an aligned dimension across a slope to state the horizontal or
        // vertical distance it stands for; the geometry is right, so that is a match.
        private static bool AgreesAlongAxis(
            DimensionReading reading,
            DimensionText stated,
            double scale
        ) => reading.SpansAlongAxes.Any(span => stated.Agrees(span * scale));

        // The horizontal and vertical distances an aligned dimension may stand for.
        private static double[] SpansAlongAxes(SourceDimension dimension)
        {
            if (dimension.Kind != SourceDimensionKind.Aligned)
                return [];

            var span = dimension.Second - dimension.First;
            return [System.Math.Abs(span.X), System.Math.Abs(span.Y)];
        }

        internal static double Factor(SourceDimension dimension) =>
            double.IsFinite(dimension.Scale) && dimension.Scale != 0
                ? System.Math.Abs(dimension.Scale)
                : 1;

        private static bool IsOnGeometry(Vector point, IReadOnlyList<Entity> geometry) =>
            geometry.Any(entity =>
                entity.ClosestPointTo(point).DistanceTo(point) <= SnapTolerance
                || CenterOf(entity) is { } center && center.DistanceTo(point) <= SnapTolerance);

        /// <summary>
        /// True when a dimension measuring along <paramref name="direction"/> from
        /// <paramref name="point"/> measures from the geometry: the point is on it, or in line
        /// with the center of a hole or arc close by. CAD starts the line locating a hole short
        /// of its center mark or past its edge, which leaves what is measured the same.
        /// </summary>
        internal static bool IsAFeature(
            Vector point, double direction, IReadOnlyList<Entity> geometry) =>
            IsOnGeometry(point, geometry)
            || geometry.Any(entity => IsInLineWithCenter(point, direction, entity));

        private static bool IsInLineWithCenter(Vector point, double direction, Entity entity)
        {
            if (CenterOf(entity) is not { } center || RadiusOf(entity) is not { } radius)
                return false;

            var offCenter = System.Math.Abs((center - point).DotProduct(Along(direction)));
            var pastEdge = center.DistanceTo(point) - radius;
            return offCenter <= SnapTolerance && pastEdge <= PastEdgeInRadii * radius;
        }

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

        internal static Vector? CenterOf(Entity entity) => entity switch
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
            var text = dimension.IsTyped ? dimension.Text : dimension.DrawnText;
            var clean = DimensionText.Clean(text);
            return clean.Length > 0 ? clean : null;
        }

        internal static string Format(double value) =>
            value.ToString("0.000#", CultureInfo.InvariantCulture);

        // A dimension that matches at a scale other than 1 is drawn to that scale.
        private static DimensionFinding Compared(
            DimensionReading reading,
            string says,
            DimensionStatus status
        ) => new()
        {
            Dimension = reading.Dimension,
            Status = status,
            Says = says,
            Measured = reading.Measured,
            Drawn = reading.Drawn,
            Span = reading.Span,
            IsReference = reading.Stated?.IsReference ?? false,
            Scale = status == DimensionStatus.Matches && DimensionScale.IsScale(reading.Scale)
                ? reading.Scale
                : null,
        };

        private static DimensionFinding Unverified(
            DimensionReading reading,
            string says,
            string reason,
            double? measured = null
        ) => new()
        {
            Dimension = reading.Dimension,
            Status = DimensionStatus.NotVerified,
            Says = says,
            Measured = measured,
            Drawn = reading.Drawn,
            Span = reading.Span,
            Reason = reason,
        };
    }
}
