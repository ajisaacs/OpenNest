using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// How large a contour is, for choosing its cutting condition: the diameter of the circle with
    /// the same area, so a circle's own diameter. Cincinnati's calibration program goes by area: it
    /// cuts a 0.25 in square, a 0.25 x 1 in cutout and a 1 in circle with three different
    /// conditions, which neither the width nor the length explains. A path that stops short of its
    /// start by a tab counts as closed, so a tab does not change the condition. One that stays open
    /// (a break cut, a piece between two tabs, a U however narrow) uses its longer side, since it encloses nothing. Lead
    /// moves are left out.
    /// </summary>
    public static class CIFiberContourSize
    {
        private const double ClosedTolerance = 0.001;

        // A tab leaves a gap this small beside the cut around it; a cut that stays open leaves more.
        private const double LargestTabShare = 0.1;

        // The cosine of the most a path may turn between its two ends and still stop at a tab (just
        // over 120 degrees, so a 60 degree tip is not left to rounding): along a straight edge they
        // run the same way, around a square corner at right angles. In a U they run opposite ways,
        // and its narrow opening is no tab.
        private const double LeastHeadingMatchAtATab = -0.51;

        // Less than this is a path that has not yet left its start, not a closed contour.
        private const double LeastArea = ClosedTolerance * ClosedTolerance;

        // Arcs are sampled this finely, which measures a round end within 0.02% of its size.
        private const double ArcStep = System.Math.PI / 90;

        public static double Of(PostContour contour)
        {
            var area = EnclosedArea(contour);
            return area > LeastArea ? DiameterOfCircleWithArea(area) : LongerSide(contour);
        }

        /// <summary>Where the contour itself starts: the end of its lead-in, else its pierce.</summary>
        public static Vector StartOf(PostContour contour) =>
            contour.LeadInExtra.Count > 0
                ? contour.LeadInExtra[^1].EndPoint
                : contour.LeadIn?.EndPoint ?? contour.Pierce;

        private static double DiameterOfCircleWithArea(double area) => 2 * System.Math.Sqrt(area / System.Math.PI);

        /// <summary>
        /// The area inside the cut path, exact for arcs, or 0 when it stays open. It is read where the
        /// path returns to its start, so an overcut past the start adds nothing, or straight across
        /// the gap a tab leaves.
        /// </summary>
        private static double EnclosedArea(PostContour contour)
        {
            var start = StartOf(contour);
            var swept = 0.0;
            var enclosed = 0.0;
            foreach (var (from, motion) in MovesOf(contour))
            {
                swept += AreaSwept(start, from, motion);
                if (motion.EndPoint.DistanceTo(start) <= ClosedTolerance)
                    enclosed = System.Math.Max(enclosed, System.Math.Abs(swept));
            }

            if (enclosed > LeastArea)
                return enclosed;
            return StopsAtATab(contour) ? System.Math.Abs(swept) : 0;
        }

        /// <summary>
        /// Whether the path nearly closes and leaves a tab: a gap small beside the cut, with the path
        /// not running back the way it came.
        /// </summary>
        private static bool StopsAtATab(PostContour contour)
        {
            var moves = MovesOf(contour).Where(move => LengthOf(move.From, move.Motion) > ClosedTolerance).ToList();
            if (moves.Count == 0)
                return false;

            var (firstFrom, first) = moves[0];
            var (lastFrom, last) = moves[^1];
            var gap = last.EndPoint.DistanceTo(firstFrom);
            var headingOut = HeadingAt(firstFrom, firstFrom, first);
            var headingBack = HeadingAt(last.EndPoint, lastFrom, last);
            return gap <= LargestTabShare * moves.Sum(move => LengthOf(move.From, move.Motion))
                && headingOut.DotProduct(headingBack) >= LeastHeadingMatchAtATab;
        }

        /// <summary>The contour's moves after its lead-in and without its lead-out, each with where it starts.</summary>
        private static IEnumerable<(Vector From, Motion Motion)> MovesOf(PostContour contour)
        {
            var position = StartOf(contour);
            foreach (var motion in contour.Cuts.Where(motion => !IsLeadOut(motion)))
            {
                yield return (position, motion);
                position = motion.EndPoint;
            }
        }

        private static double LengthOf(Vector from, Motion motion) =>
            motion is ArcMove arc
                ? arc.CenterPoint.DistanceTo(from) * arc.SweepFrom(from)
                : motion.EndPoint.DistanceTo(from);

        /// <summary>The direction of travel at <paramref name="point"/>, one end of a move, as a unit vector.</summary>
        private static Vector HeadingAt(Vector point, Vector from, Motion motion)
        {
            if (motion is not ArcMove arc)
                return (motion.EndPoint - from).Normalize();

            var spoke = (point - arc.CenterPoint).Normalize();
            return arc.Rotation == RotationType.CW ? new Vector(spoke.Y, -spoke.X) : new Vector(-spoke.Y, spoke.X);
        }

        /// <summary>
        /// The signed area between a move and <paramref name="origin"/>: the triangle under its chord,
        /// plus the slice between an arc and its chord.
        /// </summary>
        private static double AreaSwept(Vector origin, Vector from, Motion motion)
        {
            var toStart = from - origin;
            var toEnd = motion.EndPoint - origin;
            var triangle = (toStart.X * toEnd.Y - toEnd.X * toStart.Y) / 2;
            if (motion is not ArcMove arc)
                return triangle;

            var radius = arc.CenterPoint.DistanceTo(from);
            var sweep = arc.SweepFrom(from);
            var slice = radius * radius * (sweep - PortableMath.Sin(sweep)) / 2;
            return arc.Rotation == RotationType.CW ? triangle - slice : triangle + slice;
        }

        private static double LongerSide(PostContour contour)
        {
            var points = new List<Vector> { StartOf(contour) };
            foreach (var (from, motion) in MovesOf(contour))
            {
                if (motion is ArcMove arc)
                    AddArcPoints(points, from, arc);
                points.Add(motion.EndPoint);
            }

            var box = RotatingCalipers.MinimumBoundingRectangle(points);
            return System.Math.Max(box.Width, box.Height);
        }

        private static void AddArcPoints(List<Vector> points, Vector start, ArcMove arc)
        {
            var center = arc.CenterPoint;
            var spoke = start - center;
            var sweep = arc.SweepFrom(start);
            var steps = (int)System.Math.Ceiling(sweep / ArcStep);
            var step = (arc.Rotation == RotationType.CW ? -sweep : sweep) / steps;
            for (var i = 1; i < steps; i++)
                points.Add(center + spoke.Rotate(step * i));
        }

        private static bool IsLeadOut(Motion motion) =>
            motion is LinearMove { Layer: LayerType.Leadout } or ArcMove { Layer: LayerType.Leadout };
    }
}
