using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC.Reading;

/// <summary>How <see cref="PostedProgramComparison.Compare"/> matches and labels two programs.</summary>
public sealed class PostedProgramComparisonOptions
{
    /// <summary>
    /// How far apart two points may be and still count as the same, in the first program's units.
    /// Null uses <see cref="DefaultTolerance"/>.
    /// </summary>
    public double? MatchTolerance { get; set; }

    /// <summary>The first program's name in reports; blank uses its <see cref="PostedProgram.SourceName"/>.</summary>
    public string LabelA { get; set; }

    /// <summary>The second program's name in reports; blank uses its <see cref="PostedProgram.SourceName"/>.</summary>
    public string LabelB { get; set; }

    /// <summary>0.002 in, or 0.05 mm.</summary>
    public static double DefaultTolerance(Units units) => units == Units.Millimeters ? 0.05 : 0.002;
}

/// <summary>
/// Counts and lengths for one sheet layout, or summed over several. Lengths are in the comparison's
/// units. Each cut is one pierce unless it is a <see cref="PostedCutKind.Mark"/>, counted as an etch
/// mark instead.
/// </summary>
public sealed class PostedProgramStats
{
    public int Sheets { get; internal set; }

    /// <summary>Placed parts, not counting the holders of sheet cuts.</summary>
    public int Parts { get; internal set; }

    public int Cuts { get; internal set; }

    public Dictionary<PostedCutKind, int> CutsByKind { get; } = new();

    /// <summary>Cuts per condition as written; "(none)" for cuts without one.</summary>
    public SortedDictionary<string, int> CutsByCondition { get; } = new(System.StringComparer.Ordinal);

    /// <summary>Cuts that are not marks.</summary>
    public int Pierces { get; internal set; }

    public int EtchMarks { get; internal set; }

    /// <summary>Length of the moves on <see cref="LayerType.Cut"/>.</summary>
    public double CutLength { get; internal set; }

    public double LeadinLength { get; internal set; }

    public double LeadoutLength { get; internal set; }

    /// <summary>Length of the moves on <see cref="LayerType.Scribe"/>.</summary>
    public double EtchLength { get; internal set; }

    /// <summary>
    /// Straight-line length of the rapids between cuts on a sheet: each cut's end to the next cut's
    /// pierce. The rapid from the sheet origin to the first pierce is left out (see
    /// <see cref="FirstRapidLength"/>).
    /// </summary>
    public double RapidLength { get; internal set; }

    /// <summary>The rapids counted in <see cref="RapidLength"/>.</summary>
    public int Rapids { get; internal set; }

    /// <summary>Straight-line length from the sheet origin (0,0) to each sheet's first pierce.</summary>
    public double FirstRapidLength { get; internal set; }

    /// <summary>Cuts the program raises the head before (<see cref="PostedCut.RaisedBefore"/>).</summary>
    public int HeadRaises { get; internal set; }

    /// <summary>
    /// The longest rapid between cuts made without a head raise; a maximum, never multiplied by
    /// sheet quantity.
    /// </summary>
    public double LongestUnraisedRapid { get; internal set; }

    internal void Add(PostedProgramStats other, int multiplier)
    {
        Sheets += other.Sheets * multiplier;
        Parts += other.Parts * multiplier;
        Cuts += other.Cuts * multiplier;
        foreach (var (kind, count) in other.CutsByKind)
            CutsByKind[kind] = CutsByKind.GetValueOrDefault(kind) + count * multiplier;
        foreach (var (condition, count) in other.CutsByCondition)
            CutsByCondition[condition] = CutsByCondition.GetValueOrDefault(condition) + count * multiplier;
        Pierces += other.Pierces * multiplier;
        EtchMarks += other.EtchMarks * multiplier;
        CutLength += other.CutLength * multiplier;
        LeadinLength += other.LeadinLength * multiplier;
        LeadoutLength += other.LeadoutLength * multiplier;
        EtchLength += other.EtchLength * multiplier;
        RapidLength += other.RapidLength * multiplier;
        Rapids += other.Rapids * multiplier;
        FirstRapidLength += other.FirstRapidLength * multiplier;
        HeadRaises += other.HeadRaises * multiplier;
        LongestUnraisedRapid = System.Math.Max(LongestUnraisedRapid, other.LongestUnraisedRapid);
    }
}

/// <summary>Which way a contour's cut geometry runs.</summary>
public enum PostedWinding
{
    /// <summary>The cut does not close on itself.</summary>
    Open,

    Clockwise,

    CounterClockwise,
}

/// <summary>How a pair of contours was matched.</summary>
public enum PostedContourMatch
{
    /// <summary>The same corners and arc centers within tolerance, wherever each starts.</summary>
    Exact,

    /// <summary>
    /// Corners differ, but the centroid, bounding box and length agree within twice the tolerance
    /// (length also within 0.2%).
    /// </summary>
    Near,
}

/// <summary>One cut of one program as the comparison sees it, in the comparison's units.</summary>
public sealed class PostedContour
{
    /// <summary>0-based sheet index.</summary>
    public int SheetIndex { get; internal set; }

    /// <summary>0-based position in the sheet's cut order.</summary>
    public int CutIndex { get; internal set; }

    public PostedPart Part { get; internal set; }

    public PostedCut Cut { get; internal set; }

    public bool IsClosed { get; internal set; }

    public PostedWinding Winding { get; internal set; }

    /// <summary>
    /// Length of the cut's geometry: its <see cref="LayerType.Cut"/> moves, or for a cut without
    /// any, its moves other than leads (a mark's scribe).
    /// </summary>
    public double Length { get; internal set; }

    public double LeadinLength { get; internal set; }

    /// <summary>The center of the geometry's bounding box.</summary>
    public Vector Center { get; internal set; }

    public Vector Pierce { get; internal set; }

    /// <summary>The part's name, or "(sheet cuts)" for cuts no part owns.</summary>
    public string PartName =>
        Part == null ? "" : Part.IsSheetCuts ? "(sheet cuts)" : Part.Name;
}

/// <summary>The same contour in both programs, and how the two cut it.</summary>
public sealed class PostedContourPair
{
    public PostedContour A { get; internal set; }

    public PostedContour B { get; internal set; }

    public PostedContourMatch Match { get; internal set; }

    public double PierceDistance { get; internal set; }

    /// <summary>True when the pierce points are farther apart than the match tolerance.</summary>
    public bool PierceMoved { get; internal set; }

    public bool SameDirection { get; internal set; }

    public bool SameCompensation { get; internal set; }

    /// <summary>Conditions compared ignoring case.</summary>
    public bool SameCondition { get; internal set; }

    /// <summary>
    /// 1-based position among the sheet's matched contours in the first program's cut order.
    /// </summary>
    public int RankA { get; internal set; }

    /// <summary>1-based position among the sheet's matched contours in the second program's order.</summary>
    public int RankB { get; internal set; }

    public int RankDifference => RankB - RankA;
}

/// <summary>How closely two programs agree on the order they cut their matched contours.</summary>
public sealed class PostedOrderAgreement
{
    public int Pairs { get; internal set; }

    /// <summary>Pairs cut at the same rank among the matched contours.</summary>
    public int SameRank { get; internal set; }

    public double SameRankFraction => Pairs == 0 ? 0 : (double)SameRank / Pairs;

    public double MeanAbsRankDifference { get; internal set; }

    public int MaxAbsRankDifference { get; internal set; }

    /// <summary>
    /// Spearman's rank correlation, 1 for the same order and -1 for the reverse; for several
    /// sheets the pair-weighted mean of each sheet's. Null with fewer than two pairs on every sheet.
    /// </summary>
    public double? Spearman { get; internal set; }
}

/// <summary>One sheet index of both programs. A program with fewer sheets has none there.</summary>
public sealed class PostedSheetComparison
{
    /// <summary>0-based sheet index.</summary>
    public int Index { get; internal set; }

    public PostedSheet SheetA { get; internal set; }

    public PostedSheet SheetB { get; internal set; }

    /// <summary>The layout's figures, once (not multiplied by quantity); zero when there is no sheet.</summary>
    public PostedProgramStats StatsA { get; internal set; }

    public PostedProgramStats StatsB { get; internal set; }

    public int Matched { get; internal set; }

    public int NearMatched { get; internal set; }

    public int OnlyA { get; internal set; }

    public int OnlyB { get; internal set; }

    public PostedOrderAgreement Order { get; internal set; }
}

/// <summary>What <see cref="PostedProgramComparison.Compare"/> found.</summary>
public sealed class PostedProgramComparisonResult
{
    public PostedProgram A { get; internal set; }

    public PostedProgram B { get; internal set; }

    public string LabelA { get; internal set; }

    public string LabelB { get; internal set; }

    /// <summary>
    /// The units every figure is in: the first program's. The second program's figures are
    /// converted when its units differ.
    /// </summary>
    public Units Units { get; internal set; }

    public double Tolerance { get; internal set; }

    /// <summary>What the second program's lengths are multiplied by to put them in <see cref="Units"/>.</summary>
    public double ScaleB { get; internal set; } = 1;

    /// <summary>Differences between the programs as a whole: sheet counts, sizes, quantities, units, material.</summary>
    public IReadOnlyList<string> Notes { get; internal set; }

    /// <summary>Every layout of the first program counted once.</summary>
    public PostedProgramStats TotalsA { get; internal set; }

    /// <summary>Every layout of the second program counted once.</summary>
    public PostedProgramStats TotalsB { get; internal set; }

    /// <summary>
    /// The first program run through: each layout's figures times its sheet quantity (the longest
    /// rapid stays a maximum).
    /// </summary>
    public PostedProgramStats RunTotalsA { get; internal set; }

    public PostedProgramStats RunTotalsB { get; internal set; }

    public IReadOnlyList<PostedSheetComparison> Sheets { get; internal set; }

    /// <summary>Matched contours, by sheet and then the first program's cut order.</summary>
    public IReadOnlyList<PostedContourPair> Pairs { get; internal set; }

    /// <summary>Contours of the first program with no match, by sheet and cut order.</summary>
    public IReadOnlyList<PostedContour> UnmatchedA { get; internal set; }

    public IReadOnlyList<PostedContour> UnmatchedB { get; internal set; }

    /// <summary>Contours in the first program (every sheet once).</summary>
    public int ContoursA { get; internal set; }

    public int ContoursB { get; internal set; }

    public int NearMatched { get; internal set; }

    public int ConditionDifferences { get; internal set; }

    public int CompensationDifferences { get; internal set; }

    public int DirectionDifferences { get; internal set; }

    /// <summary>Pairs whose pierce points are farther apart than the tolerance.</summary>
    public int PiercesMoved { get; internal set; }

    public double MaxPierceDistance { get; internal set; }

    /// <summary>Pairs whose lead-in lengths differ by more than the tolerance.</summary>
    public int LeadinDifferences { get; internal set; }

    public PostedOrderAgreement Order { get; internal set; }
}
