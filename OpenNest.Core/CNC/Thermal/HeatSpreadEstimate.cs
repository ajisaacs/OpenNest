using System;
using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// A cheap stand-in for <see cref="PlateHeatSimulation"/> for choosing a cut order: each finished
    /// part leaves a Gaussian blob of the heat its cut put in (absorbed power times its torch-on
    /// time), as wide as the part to begin with, widening as the heat conducts (4αΔt) and fading
    /// with the loss from both faces. It ignores kerfs and dropped slugs. Like the grid model, its
    /// temperatures are relative, for comparing orders. See docs/plate-heat-map.md.
    /// </summary>
    public sealed class HeatSpreadEstimate
    {
        /// <summary>
        /// The most recent parts whose heat is summed; older blobs have spread into a near-uniform
        /// background that hardly changes which part is next, and leaving them out keeps a large
        /// plate's order from growing with the cube of its part count.
        /// </summary>
        public const int MaxDeposits = 200;

        private readonly List<Deposit> deposits = new();
        private readonly double diffusivity;
        private readonly double heatCapacity;
        private readonly double loss;
        private readonly double squareMeters;

        public HeatSpreadEstimate(ThermalParameters thermal)
        {
            Thermal = thermal ?? throw new ArgumentNullException(nameof(thermal));
            var meters = thermal.MetersPerUnit;
            var material = thermal.Material;
            var thickness = thermal.Thickness * meters;
            HasThickness = double.IsFinite(thermal.Thickness) && thermal.Thickness > 0;
            diffusivity = material.Diffusivity / (meters * meters);
            heatCapacity = material.Density * material.SpecificHeat * thickness;
            loss = HasThickness ? 2 * thermal.SurfaceCoefficient / heatCapacity : 0;
            squareMeters = meters * meters;

            // Stand-in feeds until the controller's process tables are known; the same ones the
            // order comparisons in docs/plate-heat-map.md were made with.
            var inches = HasThickness ? thermal.Thickness * meters / 0.0254 : 0;
            var inchesPerMinute = inches <= 0.135 ? 400 : inches <= 0.26 ? 150 : 80;
            var unitsPerInch = 0.0254 / meters;
            FeedRate = inchesPerMinute * unitsPerInch / 60;
            RapidRate = 3000 * unitsPerInch / 60;
            PierceSeconds = inches <= 0.26 ? 0.5 : 1.5;
        }

        public ThermalParameters Thermal { get; }

        /// <summary>False when the thickness is missing: the estimate is then always zero.</summary>
        public bool HasThickness { get; }

        /// <summary>Stand-in cutting feed for the thickness, in units per second.</summary>
        public double FeedRate { get; }

        /// <summary>Stand-in head-up travel rate, in units per second.</summary>
        public double RapidRate { get; }

        /// <summary>Stand-in pierce dwell for the thickness, in seconds.</summary>
        public double PierceSeconds { get; }

        /// <summary>Torch-on seconds for a part with this much cut length and these pierces.</summary>
        public double TorchSeconds(double cutLength, int pierces) =>
            System.Math.Max(0, cutLength) / FeedRate + System.Math.Max(0, pierces) * PierceSeconds;

        /// <summary>Seconds to travel <paramref name="distance"/> head-up.</summary>
        public double TravelSeconds(double distance) => distance / RapidRate;

        /// <summary>
        /// Adds a finished part's heat: <paramref name="torchSeconds"/> of absorbed power centered
        /// at <paramref name="center"/>, spread to begin with over <paramref name="spread2"/>
        /// (square units; a quarter of the part's squared diagonal), as of <paramref name="time"/>
        /// seconds into the cut.
        /// </summary>
        public void Add(Vector center, double spread2, double torchSeconds, double time)
        {
            if (!HasThickness || torchSeconds <= 0)
                return;
            if (deposits.Count == MaxDeposits)
                deposits.RemoveAt(0);
            deposits.Add(new(center, Thermal.AbsorbedPower * torchSeconds, time, System.Math.Max(spread2, 0)));
        }

        /// <summary>The estimated temperature rise, in °C, at <paramref name="at"/> and <paramref name="time"/>.</summary>
        public double TemperatureAt(Vector at, double time)
        {
            var total = 0.0;
            foreach (var deposit in deposits)
            {
                var elapsed = System.Math.Max(0, time - deposit.Time);
                var spread2 = 4 * diffusivity * elapsed + deposit.Spread2;
                if (spread2 <= 0)
                    continue;
                var dx = at.X - deposit.Center.X;
                var dy = at.Y - deposit.Center.Y;
                total += deposit.Energy / (heatCapacity * System.Math.PI * spread2 * squareMeters)
                    * System.Math.Exp(-(dx * dx + dy * dy) / spread2 - loss * elapsed);
            }
            return total;
        }

        private readonly record struct Deposit(Vector Center, double Energy, double Time, double Spread2);
    }
}
