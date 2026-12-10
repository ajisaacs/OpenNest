namespace OpenNest.CommonLines
{
    /// <summary>
    /// How closely shared edges must fit, in a nest's units: <see cref="Gap"/> is how far a shared
    /// edge pair's gap may differ from the kerf, <see cref="MinSharedLength"/> the shortest overlap
    /// that counts as a shared span (and the furthest Join slides a part to line up its corners).
    /// Millimeter values are the inch values converted, so both hold parts to the same fit.
    /// </summary>
    public readonly record struct CommonLineTolerances(double Gap, double MinSharedLength)
    {
        /// <summary>0.0005 in and 0.25 in.</summary>
        public static CommonLineTolerances Inches { get; } = new(0.0005, 0.25);

        /// <summary>0.0127 mm and 6.35 mm: the inch tolerances converted.</summary>
        public static CommonLineTolerances Millimeters { get; } = new(0.0005 * 25.4, 0.25 * 25.4);

        /// <summary>The tolerances for geometry in <paramref name="units"/>.</summary>
        public static CommonLineTolerances For(Units units) =>
            units == Units.Millimeters ? Millimeters : Inches;
    }
}
