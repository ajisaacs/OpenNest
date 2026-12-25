using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.CNC.Posting;

/// <summary>A contour to post, the side to compensate it on and whether it cuts a hole.</summary>
public sealed record CompensatedContour(PostContour Contour, KerfType Kerf, bool IsHole);

/// <summary>
/// The contours a post writes for a part, each with a kerf side that holds for tabbed contours
/// too: a tab splits a closed contour into open pieces, whose own winding says nothing, so a
/// piece takes its side from the contour with the tab filled in.
/// </summary>
public static class CompensatedContours
{
    private const double SamePoint = 1e-6;
    private const double ClosedGap = 0.001;

    /// <summary>
    /// The part's contours in program order, sheet coordinates. Marks, cut-offs and open cuts
    /// have no side. A piece that is only a lead-out, after a tab on the closing edge, cuts
    /// nothing of the part and is left out.
    /// </summary>
    public static List<CompensatedContour> Extract(Part part)
    {
        var contours = PostContours.Extract(part);
        var whole = part.BaseDrawing?.IsCutOff == true ? new List<PostContour>() : WholeContours(part, contours);
        var result = new List<CompensatedContour>();
        foreach (var contour in contours)
        {
            var source = whole.FirstOrDefault(w => ReferenceEquals(w, contour) || SharesAMove(w, contour));
            var closed = source != null && IsClosed(source);
            var cutsMaterial = contour.Cuts.Any(m => !IsLeadOut(m));
            if (closed && !cutsMaterial && contour.LeadIn == null)
                continue;

            var kerf = closed && cutsMaterial ? source.Kerf : KerfType.None;
            result.Add(new CompensatedContour(contour, kerf, kerf != KerfType.None && !source.IsPerimeter));
        }
        return result;
    }

    /// <summary>
    /// The part's contours with their tabs filled in, so each has its real outline, winding and
    /// role. Contours with nothing left to cut are not among them.
    /// </summary>
    private static List<PostContour> WholeContours(Part part, List<PostContour> posted)
    {
        var program = DisplayPerimeterTail.ForPosting(part.Program, DisplayPerimeterTail.PartName(part));
        if (!HasSuppressedMoves(program))
            return posted;

        var filled = PostContours.Flatten(WithoutTabs(program), part.Location)
            .Where(contour => posted.Any(p => SharesAMove(contour, p)))
            .ToList();
        PostContours.Classify(filled, DisplayPerimeterTail.HasTail(part.Program));
        return filled;
    }

    private static bool HasSuppressedMoves(Program program) =>
        program.Codes.Any(code => code is Motion { Suppressed: true }
            || code is SubProgramCall { Program: { } sub } && HasSuppressedMoves(sub));

    private static Program WithoutTabs(Program program)
    {
        var copy = (Program)program.Clone();
        FillTabs(copy);
        return copy;
    }

    private static void FillTabs(Program program)
    {
        foreach (var code in program.Codes)
        {
            if (code is Motion motion)
                motion.Suppressed = false;
            else if (code is SubProgramCall { Program: { } sub })
                FillTabs(sub);
        }
    }

    /// <summary>Whether a tabbed piece came from this whole contour.</summary>
    private static bool SharesAMove(PostContour whole, PostContour piece)
    {
        var moves = Moves(whole).ToList();
        return Moves(piece).Any(p => moves.Any(w =>
            w.Motion.GetType() == p.Motion.GetType()
            && w.Start.DistanceTo(p.Start) <= SamePoint
            && w.Motion.EndPoint.DistanceTo(p.Motion.EndPoint) <= SamePoint));
    }

    private static IEnumerable<(Motion Motion, Vector Start)> Moves(PostContour contour)
    {
        var start = contour.Pierce;
        var leadIn = contour.LeadIn == null ? Enumerable.Empty<Motion>() : new[] { contour.LeadIn };
        foreach (var motion in leadIn.Concat(contour.LeadInExtra).Concat(contour.Cuts))
        {
            yield return (motion, start);
            start = motion.EndPoint;
        }
    }

    private static bool IsClosed(PostContour contour)
    {
        var start = contour.LeadInExtra.LastOrDefault()?.EndPoint ?? contour.LeadIn?.EndPoint ?? contour.Pierce;
        return contour.Cuts.Any(m => !IsLeadOut(m) && m.EndPoint.DistanceTo(start) <= ClosedGap);
    }

    private static bool IsLeadOut(Motion motion) => PostContours.LayerOf(motion) == LayerType.Leadout;
}
