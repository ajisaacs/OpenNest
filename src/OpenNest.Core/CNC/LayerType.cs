namespace OpenNest.CNC
{
    public enum LayerType
    {
        /// <summary>
        /// Not used in programs: every contour is <see cref="Cut"/>, and geometry that is only
        /// shown stays out of them. Files saved from March to December 2026 tag the contours of
        /// parts with lead-ins this way; they are read as cuts.
        /// </summary>
        Display,
        Scribe,
        Cut,
        Leadin,
        Leadout,

        /// <summary>
        /// An intentionally open cut through part material, left uncut at tabs (a breakoff's
        /// break line). It cuts like <see cref="Cut"/> but is not a material boundary; the scrap
        /// it may be pierced from lies to the left of travel.
        /// </summary>
        Break,

        /// <summary>
        /// An uncut span of a material boundary (a tabbed cutout's tab). It bounds material like
        /// <see cref="Cut"/> so the cutout stays a closed hole, but it is never cut: emission
        /// leaves it out, cutting the rest of the contour as open pieces.
        /// </summary>
        Tab,

        /// <summary>
        /// The outside edge of a supplied blank that is only shown, never cut (for example a
        /// purchased door whose instrument cutouts are the only cuts). It bounds material like
        /// <see cref="Cut"/>, so nesting, containment, lead clearance and cut-offs all see the
        /// blank, but it has no pierce, lead or motion in any emitted program. It must be one whole
        /// closed contour enclosing every other contour.
        /// </summary>
        DisplayPerimeter,

        /// <summary>
        /// A shared cut of a common-line group (see docs/common-line-cutting.md): an open cut on the
        /// centerline between two parts placed one kerf apart, which cuts both parts' facing edges
        /// at once. It is cut without kerf compensation, bounds no material and is never a rapid
        /// obstacle. Posts that cannot write it refuse the nest.
        /// </summary>
        CommonLine,
    }
}
