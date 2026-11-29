using System.Collections.Generic;
using OpenNest.Diagnostics;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>
/// Where <see cref="ReleasedContourState"/> reports one program's findings: strict findings, and,
/// when given, those it returns apart. Each list is shared with the caller and filled in order.
/// </summary>
internal sealed class ContourFindings
{
    /// <param name="strict">Findings against the motions planning chose, or every finding when
    /// <paramref name="fixedFindings"/> is null.</param>
    /// <param name="fixedFindings">Findings whose offending motion a fixed emission owns; null
    /// reports them as strict.</param>
    /// <param name="raised">Crossings made by a rapid with the head raised; null drops them.</param>
    /// <param name="warnings">Where a configured lead-out that may cut its tabbed outside free is
    /// reported; null leaves it an incomplete check, as for programs judged as they are.</param>
    internal ContourFindings(List<PostVerificationFinding> strict, List<PostVerificationFinding> fixedFindings = null,
        List<PostVerificationFinding> raised = null, List<PostVerificationFinding> warnings = null)
    {
        Strict = strict;
        Fixed = fixedFindings;
        Raised = raised;
        Warnings = warnings;
    }

    internal List<PostVerificationFinding> Strict { get; }

    internal List<PostVerificationFinding> Fixed { get; }

    internal List<PostVerificationFinding> Raised { get; }

    internal List<PostVerificationFinding> Warnings { get; }

    /// <summary>The list a finding goes to, by whether a fixed emission owns its motion.</summary>
    internal List<PostVerificationFinding> TargetFor(bool fixedEmission) =>
        fixedEmission && Fixed != null ? Fixed : Strict;

    internal void Add(PostVerificationFinding finding, bool fixedEmission) => TargetFor(fixedEmission).Add(finding);
}
