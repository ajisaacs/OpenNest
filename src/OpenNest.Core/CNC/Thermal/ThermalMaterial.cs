using System;
using System.Linq;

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

            var words = Words(name);
            if (IsStainless(name, words))
                return StainlessSteel;
            return IsAluminum(name, words) ? Aluminum : MildSteel;
        }

        // SS400 is a structural carbon steel, and 6XN (AL-6XN) a stainless alloy.
        private static bool IsStainless(string name, string[] words) =>
            Has(name, "stainless") || Has(name, "304") || Has(name, "316") || Has(name, "430") || Has(name, "6XN")
            || LeadsWith(words, "SS") && !LeadsWith(words, "SS400");

        // Alloy steel and aluminized steel are steels whose names only begin like aluminum.
        private static bool IsAluminum(string name, string[] words) =>
            Has(name, "5052") || Has(name, "6061") || Has(name, "3003")
            || words.Any(word => Starts(word, "alum") && !Starts(word, "aluminiz"))
            || LeadsWith(words, "AL") && !LeadsWith(words, "alloy") && !LeadsWith(words, "aluminiz");

        private static string[] Words(string name) =>
            name.Split([' ', '-', '/', ',', '.', '(', ')', '_'], StringSplitOptions.RemoveEmptyEntries);

        // Abbreviations count only at the front: "A1011 SS" is structural steel.
        private static bool LeadsWith(string[] words, string value) =>
            words.Length > 0 && Starts(words[0], value);

        private static bool Starts(string word, string value) =>
            word.StartsWith(value, StringComparison.OrdinalIgnoreCase);

        private static bool Has(string text, string value) =>
            text.Contains(value, StringComparison.OrdinalIgnoreCase);
    }
}
