using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// How large a contour is, for choosing its cutting condition: a circle's diameter, else the
    /// smaller side of the smallest rectangle, turned any way, that holds it. A long narrow slot
    /// counts as its width however its part is rotated. A path that never returns to its start (a
    /// break cut, a piece between tabs) uses the larger side, since a straight line has no width.
    /// Lead moves are left out.
    /// </summary>
    public static class CIFiberContourSize
    {
        private const double ClosedTolerance = 0.001;

        // Arcs are sampled this finely, which measures a round end within 0.02% of its size.
        private const double ArcStep = System.Math.PI / 90;

        public static double Of(PostContour contour)
        {
            var start = StartOf(contour);
            var cuts = contour.Cuts.Where(motion => !IsLeadOut(motion)).ToList();
            var points = new List<Vector> { start };
            var closed = false;
            var position = start;
            foreach (var motion in cuts)
            {
                if (motion is ArcMove arc)
                    AddArcPoints(points, position, arc);
                position = motion.EndPoint;
                points.Add(position);
                closed |= position.DistanceTo(start) <= ClosedTolerance;
            }

            if (closed && cuts[0] is ArcMove first
                && cuts.All(cut => cut is ArcMove arc && arc.CenterPoint.DistanceTo(first.CenterPoint) <= ClosedTolerance))
                return 2 * first.CenterPoint.DistanceTo(start);

            var box = RotatingCalipers.MinimumBoundingRectangle(points);
            return closed ? System.Math.Min(box.Width, box.Height) : System.Math.Max(box.Width, box.Height);
        }

        /// <summary>Where the contour itself starts: the end of its lead-in, else its pierce.</summary>
        public static Vector StartOf(PostContour contour) =>
            contour.LeadInExtra.Count > 0
                ? contour.LeadInExtra[^1].EndPoint
                : contour.LeadIn?.EndPoint ?? contour.Pierce;

        private static bool IsLeadOut(Motion motion) =>
            motion is LinearMove { Layer: LayerType.Leadout } or ArcMove { Layer: LayerType.Leadout };

        private static void AddArcPoints(List<Vector> points, Vector start, ArcMove arc)
        {
            var center = arc.CenterPoint;
            var radius = center.DistanceTo(start);
            var from = AngleOf(start - center);
            var to = AngleOf(arc.EndPoint - center);
            var clockwise = arc.Rotation == RotationType.CW;

            // Start on end is a full circle.
            var sweep = start.DistanceTo(arc.EndPoint) <= Tolerance.Epsilon
                ? Angle.TwoPI
                : Angle.NormalizeRad(clockwise ? from - to : to - from);
            var steps = (int)System.Math.Ceiling(sweep / ArcStep);
            for (var i = 1; i < steps; i++)
            {
                var angle = from + (clockwise ? -sweep : sweep) * i / steps;
                points.Add(new Vector(
                    center.X + radius * PortableMath.Cos(angle),
                    center.Y + radius * PortableMath.Sin(angle)));
            }
        }

        private static double AngleOf(Vector v) => PortableMath.Atan2(v.Y, v.X);
    }
}
