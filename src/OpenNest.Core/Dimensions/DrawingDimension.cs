using System;

namespace OpenNest.Dimensions
{
    public enum DimensionKind
    {
        /// <summary>The part's overall size along X, drawn above or below it.</summary>
        OverallHorizontal,

        /// <summary>The part's overall size along Y, drawn right or left of it.</summary>
        OverallVertical,

        /// <summary>A circle's or arc's radius, on a leader from its center.</summary>
        Radius,

        /// <summary>A circle's or arc's diameter, on a leader across it.</summary>
        Diameter,

        /// <summary>
        /// A line's length, or its distance to a second line or a point
        /// (<see cref="DimensionBuilder.Aligned"/>), drawn along what it measures. The plate
        /// view's Dimension tool draws the same kind without storing it.
        /// </summary>
        Aligned,
    }

    /// <summary>
    /// What an <see cref="DimensionKind.Aligned"/> dimension measures from its line to. Every
    /// value but <see cref="Length"/> is on the entity <see cref="DrawingDimension.ToEntityId"/>
    /// names. Written to files by name.
    /// </summary>
    public enum DimensionAnchor
    {
        /// <summary>Nothing else: the line's own length.</summary>
        Length,

        /// <summary>A second line.</summary>
        Line,

        /// <summary>The start of a line or arc.</summary>
        Start,

        /// <summary>The end of a line or arc.</summary>
        End,

        /// <summary>The middle of a line.</summary>
        Middle,

        /// <summary>The center of a circle or arc.</summary>
        Center,

        /// <summary>
        /// Where a circle or arc runs parallel to the measured line, on the left of its center
        /// looking from the line's start to its end.
        /// </summary>
        TangentLeft,

        /// <summary>As <see cref="TangentLeft"/>, on the right.</summary>
        TangentRight,
    }

    /// <summary>
    /// An annotation on a drawing. Only its placement is stored: the value is measured from the
    /// geometry each time it is resolved, so it cannot go stale. It never affects the program.
    /// </summary>
    public sealed class DrawingDimension
    {
        public DimensionKind Kind { get; set; }

        /// <summary>
        /// Never zero, except on an aligned dimension.
        /// Overall dimensions: distance from the part's extents to the dimension line,
        /// positive above a horizontal dimension's part or right of a vertical one's. Radius and
        /// diameter: distance from the curve to the label along the leader, positive outside.
        /// Aligned: how far the dimension line sits to the left of the measured points, looking
        /// along the measured direction.
        /// </summary>
        public double Offset { get; set; }

        /// <summary>
        /// The circle or arc a radius or diameter measures, or the line an aligned dimension
        /// measures from; empty for overall dimensions.
        /// </summary>
        public Guid EntityId { get; set; }

        /// <summary>Radius and diameter: the leader's direction from the center, in radians.</summary>
        public double Angle { get; set; }

        /// <summary>Aligned: what the line is measured to.</summary>
        public DimensionAnchor Anchor { get; set; }

        /// <summary>Aligned: the entity <see cref="Anchor"/> is on; empty for a length.</summary>
        public Guid ToEntityId { get; set; }

        /// <summary>
        /// Aligned: where the value sits along the dimension line, measured from its start, when
        /// it was moved past either end; null when it is centered.
        /// </summary>
        public double? Along { get; set; }

        public bool IsRadial => IsRadialKind(Kind);

        /// <summary>Whether it finds what it measures by entity ID, not from the part's extents.</summary>
        public bool MeasuresEntities => IsRadial || Kind == DimensionKind.Aligned;

        /// <summary>Whether <paramref name="other"/> measures the same thing, wherever it is placed.</summary>
        public bool MeasuresSameAs(DrawingDimension other) =>
            Kind == other.Kind && EntityId == other.EntityId && Anchor == other.Anchor
            && ToEntityId == other.ToEntityId;

        public static bool IsRadialKind(DimensionKind kind) =>
            kind is DimensionKind.Radius or DimensionKind.Diameter;

        public DrawingDimension Clone() => (DrawingDimension)MemberwiseClone();
    }
}
