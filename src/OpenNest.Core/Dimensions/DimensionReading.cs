using System.Collections.Generic;
using System.Linq;
using OpenNest.Converters;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// One source dimension while it is being checked: what it measures as drawn, what its text
    /// states and the scale it is compared at.
    /// </summary>
    internal sealed class DimensionReading
    {
        public SourceDimension Dimension { get; init; }

        public string Says { get; init; }

        /// <summary>The value the typed text states; null when untyped or not a value.</summary>
        public DimensionText Stated { get; init; }

        /// <summary>
        /// What the geometry measures as drawn; null when it could not be measured.
        /// </summary>
        public double? Drawn { get; set; }

        /// <summary>The line it was measured along; null when it could not be measured.</summary>
        public MeasuredSpan? Span { get; set; }

        /// <summary>
        /// The horizontal and vertical distances an aligned dimension may stand for, as drawn;
        /// empty for any other.
        /// </summary>
        public IReadOnlyList<double> SpansAlongAxes { get; init; } = [];

        /// <summary>
        /// The factor the file states for the dimension: how many times what it measures its
        /// value is. Resizing the drawing takes it nearer 1 or further from it.
        /// </summary>
        public double Factor { get; init; } = 1;

        /// <summary>Whether the file states a scale for it, before any resizing.</summary>
        public bool StatesScale { get; init; }

        /// <summary>How many times larger the drawing was made since it was measured.</summary>
        public double Resize { get; init; } = 1;

        /// <summary>
        /// It states more than it measures, across a view shortened with break lines.
        /// </summary>
        public bool IsShortened { get; set; }

        /// <summary>Why nothing was measured; null when something was.</summary>
        public string Reason { get; set; }

        /// <summary>
        /// The scale the dimension is compared at: its style's factor, or the scale its view
        /// turns out to be drawn to.
        /// </summary>
        public double Scale { get; set; }

        /// <summary>What the geometry measures at <see cref="Scale"/>.</summary>
        public double? Measured => Drawn * Scale;

        /// <summary>
        /// The scale to compare at before views are looked for. A resized drawing is meant to be
        /// full size now, so a typed value is compared at full size first.
        /// </summary>
        public double StartingScale()
        {
            if (Resize.IsEqualTo(1) || !Dimension.IsTyped)
                return Factor;
            if (DimensionCheck.Agrees(this, 1))
                return 1;
            return StatesScale || DimensionCheck.Agrees(this, Factor) ? Factor : 1;
        }

        /// <summary>The reading once <paramref name="transform"/> has moved the drawing.</summary>
        public DimensionReading Moved(DrawingTransform transform)
        {
            var resize = transform.DimensionFactor;
            return new DimensionReading
            {
                Dimension = Dimension.Moved(transform),
                Says = Says,
                Stated = Stated,
                Drawn = Drawn * resize,
                Span = Span?.Moved(transform),
                SpansAlongAxes = SpansAlongAxes.Select(span => span * resize).ToList(),
                Factor = Factor / resize,
                StatesScale = StatesScale,
                Resize = Resize * resize,
                IsShortened = IsShortened,
                Reason = Reason,
            };
        }
    }
}
