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
    }
}
