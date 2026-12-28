using System;
using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// Tells whether a dimension measures across a view shortened with break lines, finding the
    /// breaks of <paramref name="geometry"/> once for each direction asked about.
    /// </summary>
    internal sealed class ShortenedViews(IReadOnlyList<Entity> geometry)
    {
        private readonly Dictionary<double, ViewBreaks> breaksAlong = new();

        /// <param name="dimension">A linear, aligned or ordinate dimension.</param>
        /// <param name="anchor">
        /// Where an ordinate's set measures from; null for the origin it stores.
        /// </param>
        public bool IsAcrossABreak(SourceDimension dimension, double? anchor)
        {
            var (first, second) = (dimension.First, dimension.Second);
            return dimension.Kind switch
            {
                SourceDimensionKind.Linear =>
                    Along(dimension.Direction).IsBetween(first, second, first, second),
                SourceDimensionKind.Aligned =>
                    Along(Direction(first, second)).IsBetween(first, second, first, second),
                // The datum is often on another view, or on none.
                SourceDimensionKind.Ordinate =>
                    Along(dimension.Direction)
                        .IsBetween(Datum(dimension, anchor), second, second),
                _ => false,
            };
        }

        private ViewBreaks Along(double direction)
        {
            if (!breaksAlong.TryGetValue(direction, out var breaks))
                breaksAlong[direction] = breaks = ViewBreaks.Find(geometry, direction);
            return breaks;
        }

        private static double Direction(Vector from, Vector to) =>
            Math.PortableMath.Atan2(to.Y - from.Y, to.X - from.X);

        private static Vector Datum(SourceDimension ordinate, double? anchor)
        {
            if (anchor is not { } at || OrdinateMeasure.Stored(ordinate) is not { } stored)
                return ordinate.First;

            return stored.AlongX
                ? new Vector(at, ordinate.First.Y)
                : new Vector(ordinate.First.X, at);
        }
    }
}
