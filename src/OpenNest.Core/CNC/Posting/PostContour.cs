using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.CNC.Posting;

/// <summary>
/// One contour of a posted part: pierce, lead-in and cut path in a single absolute frame
/// (sheet coordinates from <see cref="PostContours.Extract(Part)"/>). Arc moves keep their
/// absolute centres; each post formats I/J its own way.
/// </summary>
public sealed class PostContour
{
    /// <summary>Pierce point: the rapid target.</summary>
    public Vector Pierce { get; set; }

    /// <summary>
    /// First lead-in move, ending on the contour, or null when the contour starts cutting at
    /// the pierce.
    /// </summary>
    public Motion LeadIn { get; set; }

    /// <summary>Lead-in moves after the first (e.g. the arc after a clean-hole line).</summary>
    public List<Motion> LeadInExtra { get; } = new();

    /// <summary>Moves made with the cut layer on: cut, lead-out, display and scribe.</summary>
    public List<Motion> Cuts { get; } = new();

    /// <summary>
    /// Head-height lock changes in a cut-off's overcut: each comes before the cut at
    /// <c>Before</c> (<see cref="Cuts"/>.Count: after the last cut), locking when <c>Lock</c>.
    /// </summary>
    public List<(int Before, bool Lock)> HeadLocks { get; } = new();

    /// <summary>
    /// Whether the cut at <paramref name="cut"/> in <see cref="Cuts"/> is made with the head
    /// height locked: the last of the <see cref="HeadLocks"/> changes before it is a lock.
    /// </summary>
    public bool IsHeadLocked(int cut) =>
        HeadLocks.LastOrDefault(change => change.Before <= cut).Lock;

    /// <summary>
    /// The cuts made without the head height locked: a cut-off without its overcut past the far
    /// sheet edge, which is all of it that a post with no lock codes writes.
    /// </summary>
    public IEnumerable<Motion> UnlockedCuts() => Cuts.Where((_, cut) => !IsHeadLocked(cut));

    /// <summary>Whether the rapid to the pierce raises the head over parts already cut (<see cref="HeadRaise"/>).</summary>
    public bool Raised { get; set; }

    /// <summary>
    /// True for a common line's shared cut (<see cref="LayerType.CommonLine"/>): an open
    /// centerline cut made without kerf compensation.
    /// </summary>
    public bool IsCommonLine { get; set; }

    /// <summary>
    /// For a common-line remainder, the winding of the perimeter it belongs to
    /// (<see cref="CommonLineCuts"/>): it is cut as the perimeter, compensated on that side.
    /// Null for every other contour.
    /// </summary>
    public RotationType? RemainderWinding { get; set; }

    /// <summary>
    /// True for an outside edge of the part, or a common-line remainder of it; false for holes,
    /// marks, shared cuts and cut-offs.
    /// </summary>
    public bool IsPerimeter { get; set; }

    /// <summary>
    /// The compensation that keeps the kerf in the scrap: <see cref="KerfType.Left"/> (G41)
    /// leaves the part right of travel, <see cref="KerfType.Right"/> (G42) left of it.
    /// <see cref="KerfType.None"/> for marks, common-line shared cuts and cut-offs, which have
    /// no inside.
    /// </summary>
    public KerfType Kerf { get; set; }

    /// <summary>True when every cut is on the scribe layer: a mark, not material.</summary>
    public bool IsMark => Cuts.Count > 0 && Cuts.All(PostContours.IsScribe);
}
