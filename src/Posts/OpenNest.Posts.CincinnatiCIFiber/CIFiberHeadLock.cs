using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// Fits a cut-off's head-height lock to this control. A nest marks the lock at the nominal far
    /// sheet edge and the unlock wherever the overcut ends. Here the head is locked a little inside
    /// that edge, where a short sheet is still under the nozzle, and a cut that ends past the edge
    /// ends locked: following turned on there would drop the head, looking for a sheet. The control's
    /// own skeleton programs cut the same way.
    /// </summary>
    internal static class CIFiberHeadLock
    {
        /// <summary>
        /// The contours of one cut-off segment, with any lock moved <paramref name="distance"/>
        /// (nest units) inside the far edge. A segment cut toward that edge is one contour; one started
        /// there is two, the overcut and then the cut back. A segment no longer than the distance is
        /// one locked cut from its near end.
        /// </summary>
        public static IReadOnlyList<PostContour> LockedInsideEdge(IReadOnlyList<PostContour> segment, double distance)
        {
            if (segment.All(contour => contour.HeadLocks.Count == 0))
                return segment;

            if (segment is [{ Cuts: [var toEdge, var overcut] } toward])
            {
                var near = toward.Pierce;
                return [PointInside(toEdge.EndPoint, near, distance) is { } lockPoint
                    ? LockedPartway(near, lockPoint, overcut.EndPoint, toward.Raised)
                    : Locked(near, overcut.EndPoint, toward.Raised)];
            }

            if (segment is [{ Cuts: [var outward] } first, { Cuts: [var back] } second])
            {
                var near = back.EndPoint;
                // Turned round, so the rapid to it is not the planned one and is made head up.
                if (PointInside(first.Pierce, near, distance) is not { } lockPoint)
                    return [Locked(near, outward.EndPoint, raised: true)];
                second.Pierce = lockPoint;
                return [Locked(lockPoint, outward.EndPoint, first.Raised), second];
            }

            throw new InvalidOperationException(
                "A cut-off's head-height lock is not around one overcut past the far sheet edge. Regenerate the cut-offs.");
        }

        private static PostContour Locked(Vector pierce, Vector beyond, bool raised)
        {
            var contour = new PostContour { Pierce = pierce, Raised = raised };
            contour.HeadLocks.Add((0, true));
            contour.Cuts.Add(new LinearMove(beyond));
            return contour;
        }

        private static PostContour LockedPartway(Vector near, Vector lockPoint, Vector beyond, bool raised)
        {
            var contour = new PostContour { Pierce = near, Raised = raised };
            contour.Cuts.Add(new LinearMove(lockPoint));
            contour.HeadLocks.Add((1, true));
            contour.Cuts.Add(new LinearMove(beyond));
            return contour;
        }

        /// <summary>
        /// The point <paramref name="distance"/> from the edge toward the near end, or null when the
        /// segment is no longer than that.
        /// </summary>
        private static Vector? PointInside(Vector edge, Vector near, double distance)
        {
            var length = edge.DistanceTo(near);
            return length - distance <= Tolerance.Epsilon ? null : edge + (near - edge) * (distance / length);
        }
    }
}
