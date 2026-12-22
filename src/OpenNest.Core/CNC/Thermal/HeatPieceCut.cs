using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// The end of a cut that changes the pieces of the sheet: a cutout's slug falls out of
    /// <see cref="Outline"/>, or the part inside it comes free of the skeleton.
    /// </summary>
    internal sealed record HeatPieceCut(double Time, IReadOnlyList<Vector> Outline, bool IsCutout)
    {
        /// <summary>
        /// The cuts of a plate's timeline that change the pieces, in the order they end;
        /// <paramref name="members"/> are its common-line members' outsides, by part index.
        /// </summary>
        public static List<HeatPieceCut> Find(IReadOnlyDictionary<int, CommonLineOutside> members,
            CutSimulation simulation, Units units)
        {
            var cuts = new List<HeatPieceCut>();
            foreach (var part in Contours(simulation, units).GroupBy(contour => contour.PartIndex))
            {
                cuts.AddRange(members.TryGetValue(part.Key, out var member)
                    ? member.Cuts(part.ToList())
                    : ClosedCuts(part));
            }
            return cuts.OrderBy(cut => cut.Time).ToList();
        }

        private static IEnumerable<HeatPieceCut> ClosedCuts(IEnumerable<HeatContour> contours) =>
            contours.Where(contour => contour.Outline != null)
                .Select(contour => new HeatPieceCut(contour.End.TotalSeconds, contour.Outline, contour.IsHole));

        // The contours that cut, in cutting order; one that only marks changes nothing.
        private static IEnumerable<HeatContour> Contours(CutSimulation simulation, Units units) =>
            simulation.Steps.Where(step => step.ContourIndex >= 0)
                .GroupBy(step => step.ContourIndex)
                .Where(steps => steps.Any(step => step.Kind == CutSimulationStepKind.Cut))
                .Select(steps => new HeatContour(steps.ToList(), units));
    }
}
