using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// The end of a cut that changes the pieces of the sheet: a cutout's slug falls out of
    /// <see cref="Outline"/>, or the part inside it comes free of the skeleton.
    /// </summary>
    internal sealed record HeatPieceCut(double Time, IReadOnlyList<Vector> Outline, bool IsCutout)
    {
        /// <summary>The cuts of a timeline that change the pieces, in the order they end.</summary>
        public static List<HeatPieceCut> Find(CutSimulation simulation, Units units)
        {
            var cuts = new List<HeatPieceCut>();
            foreach (var contour in Contours(simulation, units))
            {
                if (contour.Outline != null)
                    cuts.Add(new HeatPieceCut(contour.End.TotalSeconds, contour.Outline, contour.IsHole));
            }
            cuts.Sort((a, b) => a.Time.CompareTo(b.Time));
            return cuts;
        }

        private static IEnumerable<HeatContour> Contours(CutSimulation simulation, Units units)
        {
            var steps = new List<CutSimulationStep>();
            foreach (var step in simulation.Steps)
            {
                if (steps.Count > 0 && step.ContourIndex != steps[0].ContourIndex)
                {
                    yield return new HeatContour(steps, units);
                    steps.Clear();
                }
                if (step.ContourIndex >= 0)
                    steps.Add(step);
            }
            if (steps.Count > 0)
                yield return new HeatContour(steps, units);
        }
    }
}
