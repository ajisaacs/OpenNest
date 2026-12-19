namespace OpenNest.CNC.Reading;

/// <summary>How <see cref="PostedNestBuilder"/> rebuilds a nest from a posted program.</summary>
public sealed class PostedNestBuildOptions
{
    /// <summary>Default match tolerance for inch programs, which are posted at 3 or 4 decimals.</summary>
    public const double DefaultInchTolerance = 0.002;

    /// <summary>Default match tolerance for millimeter programs.</summary>
    public const double DefaultMillimeterTolerance = 0.05;

    /// <summary>
    /// How far, in the program's units, two parts' cut paths may lie apart and still be one
    /// drawing. Null (or not positive) uses <see cref="DefaultInchTolerance"/> or
    /// <see cref="DefaultMillimeterTolerance"/> by the program's units.
    /// </summary>
    public double? MatchTolerance { get; set; }

    /// <summary>
    /// Mark the rapid before every cut the program makes with the head raised
    /// (<see cref="PostedCut.RaisedBefore"/>) with a <see cref="HeadRaise"/> marker. Off by
    /// default: a post without a head-raise code refuses a marked nest, and the raise is not
    /// part of the cut path.
    /// </summary>
    public bool MarkHeadRaises { get; set; }

    internal double ToleranceFor(Units units) =>
        MatchTolerance is > 0 and var tolerance
            ? tolerance
            : units == Units.Millimeters ? DefaultMillimeterTolerance : DefaultInchTolerance;
}
