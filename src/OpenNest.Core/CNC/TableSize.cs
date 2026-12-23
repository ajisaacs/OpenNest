using System;
using System.Linq;

namespace OpenNest.CNC
{
    /// <summary>
    /// The largest plate a post's machine takes, as the post's settings hold it. X is the plate's
    /// length and Y its width, in the nest's units; a limit of 0 is not checked.
    /// </summary>
    public static class TableSize
    {
        private const double Tolerance = 1e-6;

        /// <summary>Refuses a nest with a plate to cut that is larger than the table.</summary>
        public static void EnsureFits(Nest nest, double maxX, double maxY)
        {
            ArgumentNullException.ThrowIfNull(nest);
            for (var i = 0; i < nest.Plates.Count; i++)
            {
                var plate = nest.Plates[i];
                if (plate.CutParts.Any())
                    EnsureFits(plate.Size.Length, plate.Size.Width, maxX, maxY, $"Plate {i + 1}");
            }
        }

        /// <summary>Refuses a plate larger than the table, saying so when turning it would fit.</summary>
        public static void EnsureFits(
            double lengthX, double widthY, double maxX, double maxY, string plateName = "Plate")
        {
            if (Fits(lengthX, maxX) && Fits(widthY, maxY))
                return;

            var excess = Fits(lengthX, maxX)
                ? $"width {widthY:0.###} exceeds maximum table Y {maxY:0.###}"
                : $"length {lengthX:0.###} exceeds maximum table X {maxX:0.###}";
            var remedy = Fits(widthY, maxX) && Fits(lengthX, maxY)
                ? " It fits turned 90°: use Plate > Rotate."
                : "";
            throw new InvalidOperationException($"{plateName} {excess}.{remedy}");
        }

        private static bool Fits(double size, double limit) => limit <= 0 || size <= limit + Tolerance;
    }
}
