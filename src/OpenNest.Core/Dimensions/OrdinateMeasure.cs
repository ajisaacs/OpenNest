using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// Measures an ordinate dimension: how far its feature is from its datum along X or Y.
    /// </summary>
    internal static class OrdinateMeasure
    {
        private enum Axis
        {
            X,
            Y,
        }

        /// <summary>
        /// The distance from the origin the file stores (<see cref="SourceDimension.First"/>),
        /// or from <paramref name="anchor"/> when the dimension's set shows another, to the
        /// feature (<see cref="SourceDimension.Second"/>) as drawn; or why it was not measured.
        /// The feature must be on the geometry, or in line with the center of a hole.
        /// </summary>
        public static (double? Value, string Reason) Measure(
            SourceDimension dimension,
            IReadOnlyList<Entity> geometry,
            double? anchor
        )
        {
            if (Stored(dimension) is not { } stored)
                return (null, DimensionCheck.TurnedAxes);
            if (!DimensionCheck.IsAFeature(dimension.Second, dimension.Direction, geometry))
                return (null, DimensionCheck.OffGeometry);

            return (System.Math.Abs(stored.Feature - (anchor ?? stored.Origin)), null);
        }

        /// <summary>
        /// The axis the dimension measures along and where its stored origin and its feature
        /// are along it; null when its axes are turned from the drawing's X and Y.
        /// </summary>
        public static (bool AlongX, double Origin, double Feature)? Stored(
            SourceDimension dimension
        )
        {
            if (AxisAlong(dimension.Direction) is not { } axis)
                return null;

            return (axis == Axis.X, Along(axis, dimension.First), Along(axis, dimension.Second));
        }

        // The axis the direction runs along, either way; null when it is turned from both.
        private static Axis? AxisAlong(double direction)
        {
            if (System.Math.Abs(PortableMath.Sin(direction)) <= Tolerance.Epsilon)
                return Axis.X;
            if (System.Math.Abs(PortableMath.Cos(direction)) <= Tolerance.Epsilon)
                return Axis.Y;
            return null;
        }

        private static double Along(Axis axis, Vector point) =>
            axis == Axis.X ? point.X : point.Y;
    }
}
