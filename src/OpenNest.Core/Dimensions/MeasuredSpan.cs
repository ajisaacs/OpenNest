using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// The line a dimension was measured along, as long as the size measured: from
    /// <paramref name="From"/> to <paramref name="To"/>. <paramref name="Feature"/> is the
    /// measured point <paramref name="To"/> is level with; it is off the line when the two
    /// points of a horizontal or vertical dimension are not in line with each other.
    /// </summary>
    public readonly record struct MeasuredSpan(Vector From, Vector To, Vector Feature)
    {
        /// <summary>
        /// The line for a dimension whose points are on the geometry;
        /// <paramref name="anchor"/> is where an ordinate's set measures from along its axis,
        /// null for the origin the file stores.
        /// </summary>
        internal static MeasuredSpan? Of(SourceDimension dimension, double? anchor)
        {
            var first = dimension.First;
            var second = dimension.Second;
            return dimension.Kind switch
            {
                SourceDimensionKind.Linear => Along(dimension.Direction, first, second),
                SourceDimensionKind.Aligned or SourceDimensionKind.Radius =>
                    Straight(first, second),
                SourceDimensionKind.Diameter => Straight(first + (first - second), second),
                SourceDimensionKind.Ordinate => ToDatum(dimension, anchor),
                _ => null,
            };
        }

        internal MeasuredSpan Moved(DrawingTransform transform) =>
            new(transform.Map(From), transform.Map(To), transform.Map(Feature));

        private static MeasuredSpan Straight(Vector from, Vector to) => new(from, to, to);

        private static MeasuredSpan Along(double direction, Vector from, Vector feature)
        {
            var axis = new Vector(PortableMath.Cos(direction), PortableMath.Sin(direction));
            return new(from, from + axis * (feature - from).DotProduct(axis), feature);
        }

        // The datum can lie far from the part across the axis, so the line stays level with
        // the feature and only its distance along the axis is shown.
        private static MeasuredSpan? ToDatum(SourceDimension dimension, double? anchor)
        {
            if (OrdinateMeasure.Stored(dimension) is not { } stored)
                return null;

            var feature = dimension.Second;
            var origin = anchor ?? stored.Origin;
            var datum = stored.AlongX
                ? new Vector(origin, feature.Y)
                : new Vector(feature.X, origin);
            return Straight(datum, feature);
        }
    }
}
