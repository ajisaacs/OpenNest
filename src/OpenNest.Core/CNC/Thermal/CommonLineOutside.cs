using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// The outside of a common-line member as placed. Its program may cut that outside in open
    /// pieces, sharing the rest with its partners (docs/common-line-cutting.md), so its contours
    /// are told apart by whether they run along the outside, not by which is the largest.
    /// </summary>
    internal sealed class CommonLineOutside
    {
        private readonly Shape perimeter;
        private readonly Vector location;
        private readonly Units units;

        private CommonLineOutside(Shape perimeter, Vector location, Units units)
        {
            this.perimeter = perimeter;
            this.location = location;
            this.units = units;
        }

        /// <summary>The outsides of a plate's common-line members, by part index; unreadable parts are left out.</summary>
        public static Dictionary<int, CommonLineOutside> Of(Plate plate, Units units)
        {
            var outsides = new Dictionary<int, CommonLineOutside>();
            var profiles = new Dictionary<(Program, long), ShapeProfile>();
            for (var i = 0; i < plate.Parts.Count && plate.CommonLines.Count > 0; i++)
            {
                var part = plate.Parts[i];
                if (plate.CommonLineGroupOf(part) != null && Perimeter(part, profiles) is { } perimeter)
                    outsides[i] = new CommonLineOutside(perimeter, part.Location, units);
            }
            return outsides;
        }

        /// <summary>
        /// The cuts of this member's contours that change the pieces: closed contours off its
        /// outside drop their slugs (holes and pockets), and the part comes free when its whole
        /// outside is cut, or, cut in pieces, when its last contour ends.
        /// </summary>
        public IEnumerable<HeatPieceCut> Cuts(IReadOnlyList<HeatContour> contours)
        {
            var cutInPieces = false;
            var wasFreed = false;
            foreach (var contour in contours)
            {
                if (!RunsAlong(contour))
                {
                    if (contour.Outline != null)
                        yield return new HeatPieceCut(contour.End.TotalSeconds, contour.Outline, IsCutout: true);
                }
                else if (IsWhole(contour))
                {
                    yield return new HeatPieceCut(contour.End.TotalSeconds, contour.Outline, IsCutout: false);
                    wasFreed = true;
                }
                else
                {
                    cutInPieces = true;
                }
            }

            if (cutInPieces && !wasFreed)
                yield return new HeatPieceCut(contours[^1].End.TotalSeconds, Outline(), IsCutout: false);
        }

        private bool RunsAlong(HeatContour contour)
        {
            var tolerance = units == Units.Millimeters ? 0.25 : 0.01;
            return contour.Moves.Count > 0 && contour.Moves.All(move =>
            {
                var middle = move.PointAt(0.5) - location;
                return perimeter.ClosestPointTo(middle).DistanceTo(middle) <= tolerance;
            });
        }

        // A piece round a narrow notch can end near its start too, so the length has to fit.
        private bool IsWhole(HeatContour contour) =>
            contour.Outline != null && contour.Length >= perimeter.Length - 2 * HeatContour.MaxGap(units);

        private Vector[] Outline() => perimeter.ToPolygon().Vertices.Select(point => point + location).ToArray();

        private static Shape Perimeter(Part part, Dictionary<(Program, long), ShapeProfile> profiles)
        {
            try
            {
                return PartSpacingReview.Profile(part, profiles, marksClaimRoom: false)?.Perimeter;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
                or NotSupportedException or ArithmeticException)
            {
                return null;
            }
        }
    }
}
