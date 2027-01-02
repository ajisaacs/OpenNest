using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// Picks the cuts the head lifts less after, because the travel to the next one is short and
    /// passes over nothing already cut. The cut end macro lifts by V.P.Z_LIFT, which L0 sets to the
    /// material's lift for every cut; a value written after L0 therefore holds for that one lift.
    /// </summary>
    internal static class CIFiberShortTravels
    {
        internal const double MillimetersPerInch = 25.4;

        /// <summary>
        /// One cut of a sheet, in posting order. <paramref name="KeepsFullLift"/>: the head lifts
        /// fully before and after it, whatever the travel.
        /// </summary>
        internal sealed record Step(Part Part, Vector Pierce, IReadOnlyList<Motion> Moves, bool Raised, bool IsMark, bool KeepsFullLift)
        {
            internal Vector End => Moves.Count > 0 ? Moves[^1].EndPoint : Pierce;
        }

        /// <summary>
        /// Marks, cut-offs and common lines keep the full lift: a mark has its own setup macro, and
        /// the others leave loose pieces at the sheet's edge or beside the next cut.
        /// </summary>
        internal static bool KeepsFullLift(Part part, PostContour contour) =>
            contour.IsMark || contour.IsCommonLine || contour.RemainderWinding != null
                || part.BaseDrawing?.IsCutOff == true;

        /// <summary>
        /// For each of a sheet's <paramref name="cuts"/>, whether the head lifts less after it. The
        /// last one never does.
        /// </summary>
        internal static bool[] LowLifts(IReadOnlyList<Step> cuts, CIFiberPostConfig config, Units units)
        {
            var low = new bool[cuts.Count];
            if (!config.LowerLiftOnShortTravels)
                return low;

            var longest = config.ShortTravelUpTo * (units == Units.Millimeters ? MillimetersPerInch : 1.0);
            var cutSoFar = new CutsSoFar();
            for (var i = 0; i < cuts.Count - 1; i++)
            {
                var (cut, next) = (cuts[i], cuts[i + 1]);
                if (!cut.IsMark)
                    cutSoFar.Add(cut.Part, cut.Pierce, cut.Moves);
                low[i] = !cut.KeepsFullLift && !next.KeepsFullLift && !next.Raised
                    && cut.End.DistanceTo(next.Pierce) <= longest + Tolerance.Epsilon
                    && !cutSoFar.PassesOver(cut.End, next.Pierce);
            }
            return low;
        }

        /// <summary>The moves of a contour from its pierce, lead-in included.</summary>
        internal static IReadOnlyList<Motion> MovesOf(PostContour contour) =>
            (contour.LeadIn == null ? [] : new[] { contour.LeadIn })
                .Concat(contour.LeadInExtra).Concat(contour.Cuts).ToList();

        /// <summary>The lift in millimeters, the unit the cut end macro lifts in for every program.</summary>
        internal static double LiftMillimeters(CIFiberPostConfig config) =>
            System.Math.Round(config.ShortTravelLift * MillimetersPerInch, 3);

        /// <summary>
        /// The line that sets the lift. It is skippable, like the macro calls around it, so skipping
        /// them never leaves a low lift behind.
        /// </summary>
        internal static string LiftLine(CIFiberPostConfig config) =>
            "/V.P.Z_LIFT=" + LiftMillimeters(config).ToString("0.###", CultureInfo.InvariantCulture);
    }
}
