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
    /// (<see cref="PostedCut.RaisedBefore"/>) with a <see cref="HeadRaise"/> marker, so posting
    /// the nest raises there too. On by default: dropping a raise the program made would rapid
    /// with the head down. A post with no head-raise code refuses a nest with a marked rapid,
    /// which is the safe answer until the code is set.
    /// </summary>
    public bool MarkHeadRaises { get; set; } = true;

    internal double ToleranceFor(Units units) =>
        MatchTolerance is > 0 and var tolerance
            ? tolerance
            : units == Units.Millimeters ? DefaultMillimeterTolerance : DefaultInchTolerance;
}
