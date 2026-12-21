using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenNest.Math;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>
/// The record Plan Cutting's Apply leaves on a plate (<see cref="Plate.CuttingPlan"/>): a
/// fingerprint of the layout the plan was made for and whether the plan was verified. Comparing
/// the fingerprint with the live plate tells whether parts moved, rotated, were added, removed or
/// re-sequenced, lost their lead-ins, or the sheet (size, quadrant, outline), cut-offs or common
/// lines changed since. Drawings are not named: a rename changes no cut, and a drawing edit
/// replaces its parts' programs, which clears their lead-ins.
/// The fingerprint is built only from values a <c>.nest</c> file stores exactly (poses rounded to
/// nine places), so it survives a save and reload and an undo or redo. Program content is left
/// out: saved programs round their coordinates, so a lead-in edited by hand after the plan is
/// not detected.
/// </summary>
public sealed record CuttingPlanStamp(string Fingerprint, bool Verified)
{
    private const int Places = 9;
    private const string SupersededPrefix = "replaced:";
    private static readonly double FullTurn = System.Math.Round(Angle.TwoPI, Places);

    /// <summary>The stamp for <paramref name="plate"/> as it stands.</summary>
    public static CuttingPlanStamp Capture(Plate plate, bool verified) => new(FingerprintOf(plate), verified);

    /// <summary>True when <paramref name="plate"/> still has the layout this stamp was made for.</summary>
    public bool Matches(Plate plate) => string.Equals(Fingerprint, FingerprintOf(plate), StringComparison.Ordinal);

    /// <summary>
    /// <paramref name="layout"/> marked as made for outlines since replaced: no layout ever matches it,
    /// though the fingerprint, which names no drawing, may come out the same again.
    /// </summary>
    public static string Supersede(string layout) => SupersededPrefix + layout;

    public static bool IsSuperseded(string layout) =>
        layout?.StartsWith(SupersededPrefix, StringComparison.Ordinal) == true;

    /// <summary>The layout <see cref="Supersede"/> marked.</summary>
    public static string BeforeSuperseded(string layout) =>
        IsSuperseded(layout) ? layout[SupersededPrefix.Length..] : layout;

    /// <summary>Uppercase SHA-256 of the plate's planning-relevant layout.</summary>
    public static string FingerprintOf(Plate plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        var text = new StringBuilder("v1;");
        Values(text, plate.Size.Width, plate.Size.Length);
        text.Append(plate.Quadrant).Append(';');
        if (plate.Outline is { } outline)
        {
            foreach (var point in outline.Points)
                Values(text, point.X, point.Y);
            foreach (var obstacle in outline.Obstacles)
            {
                foreach (var point in obstacle)
                    Values(text, point.X, point.Y);
                text.Append('|');
            }
        }
        text.Append("outline;");

        var cutOffs = plate.CutOffs.ToList();
        // Common-line members count by their place among the parts a file writes (cut-offs excluded).
        var written = new Dictionary<Part, int>(ReferenceEqualityComparer.Instance);
        foreach (var part in plate.Parts.Where(p => p?.BaseDrawing != null && !p.BaseDrawing.IsCutOff))
            written.TryAdd(part, written.Count);
        foreach (var part in plate.Parts)
        {
            if (part?.BaseDrawing == null)
            {
                text.Append("null;");
                continue;
            }
            if (part.BaseDrawing.IsCutOff)
            {
                // A segment counts by its definition and place: segments are regenerated on load.
                text.Append('C').Append(cutOffs.FindIndex(c => ReferenceEquals(c?.Drawing, part.BaseDrawing))).Append(';');
                continue;
            }
            text.Append('P');
            Values(text, part.Location.X, part.Location.Y);
            text.Append(Rotation(part.Rotation)).Append(';');
            text.Append(part.HasManualLeadIns ? "L;" : "-;");
            // Only when set, so plates without display-only parts keep their stamps.
            if (part.DisplayOnly)
                text.Append("D;");
        }

        foreach (var cutOff in cutOffs)
        {
            if (cutOff == null)
            {
                text.Append("nullcut;");
                continue;
            }
            text.Append(cutOff.Axis).Append(';');
            Values(text, cutOff.Position.X, cutOff.Position.Y, cutOff.StartLimit ?? double.NaN,
                cutOff.EndLimit ?? double.NaN, cutOff.HeadLockOvercut);
            text.Append(cutOff.FarEdgeFirst ? "F;" : "-;");
            foreach (var gap in cutOff.Gaps ?? [])
                Values(text, gap.Start, gap.End);
            text.Append('|');
        }

        text.Append(plate.CutCommonLinesTwice ? "twice;" : "once;");
        // As NestWriter saves them: members off the plate dropped, groups left with fewer than two skipped.
        foreach (var group in plate.CommonLines)
        {
            var members = group.Members.Where(written.ContainsKey).Select(member => written[member]).ToList();
            if (members.Count < 2)
                continue;
            Values(text, group.Kerf);
            text.Append(string.Join(",", members)).Append('|');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>
    /// The fingerprint a post stamps on the plate (<see cref="Plate.PostedLayout"/>): the layout
    /// fingerprint, and the grain marks placed by hand when there are any. A plan never reads them,
    /// so they stay out of <see cref="FingerprintOf"/>, but the posted program etches them, so
    /// placing or removing one means posting again. A plate without placed marks gets exactly
    /// <see cref="FingerprintOf"/>, so stamps from before placed marks existed still match.
    /// </summary>
    public static string PostedFingerprintOf(Plate plate)
    {
        var layout = FingerprintOf(plate);
        if (plate.GrainMarkSpots.Count == 0)
            return layout;
        var text = new StringBuilder(layout).Append(";grainMarks;");
        foreach (var spot in plate.GrainMarkSpots)
            Values(text, spot.X, spot.Y);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static string Rotation(double radians)
    {
        if (!double.IsFinite(radians))
            return Number(radians);
        var rounded = System.Math.Round(Angle.NormalizeRad(radians), Places);
        return Number(rounded >= FullTurn ? 0 : rounded);
    }

    private static void Values(StringBuilder text, params double[] values)
    {
        foreach (var value in values)
            text.Append(Number(double.IsFinite(value) ? System.Math.Round(value, Places) : value)).Append(',');
        text.Append(';');
    }

    // Adding zero folds -0 into 0, which a reload may produce for the same pose.
    private static string Number(double value) => (value + 0.0).ToString("R", CultureInfo.InvariantCulture);
}
