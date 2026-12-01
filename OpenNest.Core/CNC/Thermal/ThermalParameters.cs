namespace OpenNest.CNC.Thermal
{
    /// <summary>Inputs to <see cref="PlateHeatSimulation"/>. Lengths are in the plate's units.</summary>
    public sealed class ThermalParameters
    {
        /// <summary>
        /// Parameters for a sheet of this stock material name and grade
        /// (<see cref="ThermalMaterial.ForName"/>) and thickness, with the default power and loss.
        /// </summary>
        public static ThermalParameters For(string materialName, string grade, double thickness, Units units) =>
            new()
            {
                Material = ThermalMaterial.ForName($"{materialName} {grade}"),
                Thickness = thickness,
                Units = units,
            };

        public ThermalMaterial Material { get; init; } = ThermalMaterial.MildSteel;

        /// <summary>Sheet thickness in <see cref="Units"/>.</summary>
        public double Thickness { get; init; }

        public Units Units { get; init; }

        /// <summary>
        /// Watts that stay in the sheet while the torch is on: the share of the beam's power not
        /// carried off in the melt, the gas or through the kerf. An estimate to calibrate.
        /// </summary>
        public double AbsorbedPower { get; init; } = 1000;

        /// <summary>Heat loss to the air from both faces, in W/m²·K (still air is about 10-25).</summary>
        public double SurfaceCoefficient { get; init; } = 20;

        /// <summary>Grid cell edge in <see cref="Units"/>; zero picks 0.5 in (12 mm).</summary>
        public double CellSize { get; init; }

        internal double MetersPerUnit => Units == Units.Millimeters ? 0.001 : 0.0254;

        internal double EffectiveCellSize =>
            CellSize > 0 ? CellSize : Units == Units.Millimeters ? 12 : 0.5;
    }
}
