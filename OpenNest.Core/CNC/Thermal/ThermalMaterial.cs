using System;

namespace OpenNest.CNC.Thermal
{
    /// <summary>Bulk thermal properties in SI units (W/m·K, kg/m³, J/kg·K).</summary>
    public sealed record ThermalMaterial(string Name, double Conductivity, double Density, double SpecificHeat)
    {
        public static readonly ThermalMaterial MildSteel = new("Mild steel", 50, 7850, 490);
        public static readonly ThermalMaterial StainlessSteel = new("Stainless steel", 16, 8000, 500);
        public static readonly ThermalMaterial Aluminum = new("Aluminum", 167, 2700, 900);

        /// <summary>Thermal diffusivity in m²/s.</summary>
        public double Diffusivity => Conductivity / (Density * SpecificHeat);

        /// <summary>
        /// Picks a preset from a stock material name or grade; anything unrecognized is mild steel.
        /// </summary>
        public static ThermalMaterial ForName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return MildSteel;
            var text = name.Trim();
            if (Has(text, "stainless") || Has(text, "304") || Has(text, "316") || Has(text, "430")
                || text.StartsWith("SS", StringComparison.OrdinalIgnoreCase))
                return StainlessSteel;
            if (Has(text, "alum") || Has(text, "5052") || Has(text, "6061") || Has(text, "3003")
                || text.StartsWith("AL", StringComparison.OrdinalIgnoreCase))
                return Aluminum;
            return MildSteel;
        }

        private static bool Has(string text, string value) =>
            text.Contains(value, StringComparison.OrdinalIgnoreCase);
    }
}
