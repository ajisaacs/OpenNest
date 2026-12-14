using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Diagnostics;

/// <summary>
/// One plate's motions as a post that leaves etch marks out makes them
/// (<see cref="IPostVerificationSupport.LeavesOutMarks"/>): each mark is dropped with the rapid to it,
/// and the rapid after it starts where the last written contour ended, in an earlier part if need be.
/// A mark is what <see cref="CNC.Posting.PostContour.IsMark"/> says it is. A head raise marked on a
/// dropped rapid raises the joined one, as such a post must write it.
/// </summary>
internal sealed class MarksLeftOutRoute
{
    private readonly double raiseDistance;
    private Vector? position;
    private bool joining;
    private bool raised;
    private bool anyLeftLong;

    /// <param name="raiseDistance">The length over which the plate's plan raises its rapids; zero when
    /// it raises none for their length.</param>
    internal MarksLeftOutRoute(Vector start, double raiseDistance)
    {
        position = start;
        this.raiseDistance = raiseDistance;
    }

    /// <summary>
    /// The written motions of the next part, whose <paramref name="placed"/> motions start where the
    /// placed program before it ended, and the rapids among them that replace skipped marks.
    /// </summary>
    internal (List<ExecutionMotion> Moves, List<JoinedRapid> Joined) Next(IReadOnlyList<ExecutionMotion> placed)
    {
        var moves = new List<ExecutionMotion>(placed.Count);
        var joined = new List<JoinedRapid>();
        for (var first = 0; first < placed.Count;)
        {
            var end = first + 1;
            while (end < placed.Count && !placed[end].Rapid)
                end++;
            var rapid = placed[first];
            if (IsMark(placed, first, end))
            {
                joining = true;
                raised |= rapid.HeadRaised;
                anyLeftLong |= IsLong(rapid);
            }
            else
            {
                if (joining && rapid.Rapid)
                {
                    anyLeftLong |= IsLong(rapid);
                    rapid = rapid.WithStart(position);
                    if (raised)
                        rapid = rapid.WithHeadRaised();
                    // Where the plan left one of the replaced rapids long and head down, as into a
                    // locked program, the joined one is no new hazard.
                    joined.Add(new(rapid, !rapid.HeadRaised && !anyLeftLong && IsLong(rapid)));
                }
                moves.Add(rapid);
                for (var i = first + 1; i < end; i++)
                    moves.Add(placed[i]);
                position = moves[^1].End;
                joining = raised = anyLeftLong = false;
            }
            first = end;
        }
        return (moves, joined);
    }

    /// <summary>Forgets where the head is, after a part whose program cannot be read.</summary>
    internal void Lose()
    {
        position = null;
        joining = raised = anyLeftLong = false;
    }

    // Lead-ins are no part of what a contour cuts; a path with any other cut is written.
    private static bool IsMark(IReadOnlyList<ExecutionMotion> moves, int first, int end)
    {
        var cuts = Enumerable.Range(first, end - first).Select(i => moves[i])
            .Where(move => !move.Rapid && move.Layer != LayerType.Leadin).ToList();
        return cuts.Count > 0 && cuts.TrueForAll(move => move.Layer == LayerType.Scribe);
    }

    private bool IsLong(ExecutionMotion rapid) => raiseDistance > 0 && rapid.Start is { } start
        && start.DistanceTo(rapid.End) > raiseDistance + Tolerance.Epsilon;
}

/// <summary>A rapid that replaces skipped marks, and whether it is newly over the raise distance, head down.</summary>
internal sealed record JoinedRapid(ExecutionMotion Rapid, bool TooLong);
