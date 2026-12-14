using OpenNest;
using OpenNest.CommonLines;
using OpenNest.Diagnostics;

namespace OpenNest.Data;

/// <summary>
/// What the layout check found on one plate a <see cref="LibraryDrawingUpdate"/> changed. Parts the
/// check could not read count as a finding, never as clear.
/// </summary>
public sealed class LibraryUpdatePlateCheck
{
    private LibraryUpdatePlateCheck(int plateNumber, IReadOnlyList<string> findings, bool isComplete)
    {
        PlateNumber = plateNumber;
        Findings = findings;
        IsComplete = isComplete;
    }

    /// <summary>The plate's 1-based number in the nest.</summary>
    public int PlateNumber { get; }

    /// <summary>The problems, one phrase each; empty when there are none.</summary>
    public IReadOnlyList<string> Findings { get; }

    /// <summary>False when part of the plate could not be checked.</summary>
    public bool IsComplete { get; }

    public bool IsClear => IsComplete && Findings.Count == 0;

    /// <summary>Reads <paramref name="plate"/> now and returns the analysis, which no longer touches it.</summary>
    internal static Func<CancellationToken, LibraryUpdatePlateCheck> Capture(int number, Plate plate,
        CancellationToken cancellationToken)
    {
        var brokenLines = plate.CommonLines.Count(group => !CommonLineGeometry.Check(group).IsIntact);
        try
        {
            var snapshot = PlateOverlapAnalyzer.CapturePlate(plate, cancellationToken: cancellationToken);
            return token => From(number, PlateOverlapAnalyzer.Analyze(snapshot, token), brokenLines);
        }
        catch (ArgumentException ex)
        {
            return _ => new LibraryUpdatePlateCheck(number, new[] { $"the plate could not be checked ({ex.Message})" }, false);
        }
    }

    private static LibraryUpdatePlateCheck From(int number, PlateOverlapReport report, int brokenLines)
    {
        var findings = new List<string>();
        void Add(int count, string one, string many)
        {
            if (count > 0)
                findings.Add(count == 1 ? $"1 {one}" : $"{count:N0} {many}");
        }

        Add(report.Pairs.Count, "pair of parts overlaps", "pairs of parts overlap");
        Add(report.SpacingPairs.Count, "pair of parts is closer than the part spacing",
            "pairs of parts are closer than the part spacing");
        Add(report.EdgeFindings.Count(f => f.OffPlate), "part is off the plate", "parts are off the plate");
        Add(report.EdgeFindings.Count(f => !f.OffPlate), "part is outside the work area", "parts are outside the work area");
        Add(report.ClampFindings.Count, "part is under a clamp", "parts are under clamps");
        Add(report.CutOffClampFindings.Count, "cut-off crosses a clamp", "cut-offs cross clamps");
        Add(brokenLines, "common-line group no longer shares its cuts", "common-line groups no longer share their cuts");
        var uncheckedParts = report.Issues.Concat(report.SpacingIssues)
            .SelectMany(issue => issue.PartBId is { } other ? new[] { issue.PartAId, other } : new[] { issue.PartAId })
            .Distinct().Count();
        Add(uncheckedParts, "part could not be checked", "parts could not be checked");
        return new LibraryUpdatePlateCheck(number, findings, report.IsComplete);
    }
}
