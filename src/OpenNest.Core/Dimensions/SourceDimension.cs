using System.Collections.Generic;
using OpenNest.Converters;
using OpenNest.Geometry;

namespace OpenNest.Dimensions
{
    public enum SourceDimensionKind
    {
        /// <summary>
        /// A distance measured along a fixed direction (horizontal, vertical or rotated).
        /// </summary>
        Linear,

        /// <summary>The straight distance between two points.</summary>
        Aligned,
        Radius,
        Diameter,
        Angular,
        Ordinate,
    }

    /// <summary>
    /// A dimension the source file draws, as read from it: what it measures and what it says.
    /// Unlike <see cref="DrawingDimension"/>, which OpenNest places and always measures from the
    /// geometry, this one carries the drafter's own text, which <see cref="DimensionCheck"/>
    /// compares with the geometry.
    /// </summary>
    public sealed class SourceDimension
    {
        /// <summary>The file's own identifier for the dimension; 0 when it has none.</summary>
        public ulong Handle { get; init; }

        public SourceDimensionKind Kind { get; init; }

        /// <summary>
        /// The first measured point; for a radius or diameter, the center of the curve; for an
        /// ordinate, the datum it measures from.
        /// </summary>
        public Vector First { get; init; }

        /// <summary>
        /// The second measured point; for a radius or diameter, a point on the curve, or the
        /// center again for a radius whose file gives no such point; for an ordinate, the
        /// feature it measures to.
        /// </summary>
        public Vector Second { get; init; }

        /// <summary>
        /// Linear and ordinate only: the angle of the direction it measures along, in radians.
        /// An ordinate measures along X (0) or Y (a quarter turn) unless it was drawn with the
        /// axes turned.
        /// </summary>
        public double Direction { get; init; }

        /// <summary>
        /// The text typed over the measurement, as the file holds it; null or empty when the
        /// drawing shows the measurement itself.
        /// </summary>
        public string Text { get; init; }

        /// <summary>
        /// All the text the file draws for the dimension, a second unit or a note included.
        /// </summary>
        public string DrawnText { get; init; }

        /// <summary>
        /// The factor the dimension or its style multiplies measurements by: 2 on a view drawn at
        /// half size.
        /// </summary>
        public double Scale { get; init; } = 1;

        /// <summary>
        /// The block or layout holding the dimension; null in the block whose geometry is
        /// imported: model space, or the layout read when model space is empty.
        /// </summary>
        public string Space { get; init; }

        /// <summary>
        /// The points the dimension measures from, in the imported geometry's coordinates. None
        /// for a dimension in another block or layout, whose coordinates are its own, nor for an
        /// angle, whose points are not read, nor for an ordinate, whose datum can lie far from
        /// the part.
        /// </summary>
        public IEnumerable<Vector> ModelPoints => HasModelPoints ? [First, Second] : [];

        /// <summary>
        /// The points that say which view it measures: its <see cref="ModelPoints"/>, or an
        /// ordinate's feature without the datum. None when neither is known.
        /// </summary>
        internal IEnumerable<Vector> MeasuredPoints =>
            Space == null && Kind == SourceDimensionKind.Ordinate ? [Second] : ModelPoints;

        private bool HasModelPoints =>
            Space == null
            && Kind is not (SourceDimensionKind.Angular or SourceDimensionKind.Ordinate);

        /// <summary>
        /// The dimension measuring the same points once <paramref name="transform"/> has moved
        /// the drawing. One in another block or layout stays: its coordinates are its own.
        /// </summary>
        internal SourceDimension Moved(DrawingTransform transform) =>
            Space != null
                ? this
                : new SourceDimension
                {
                    Handle = Handle,
                    Kind = Kind,
                    First = transform.Map(First),
                    Second = transform.Map(Second),
                    Direction = transform.MapDirection(Direction),
                    Text = Text,
                    DrawnText = DrawnText,
                    Scale = Scale,
                };

        /// <summary>True when the drafter typed a value or note over the measurement.</summary>
        public bool IsTyped => !string.IsNullOrWhiteSpace(Text) && !Text.Contains("<>");
    }
}
