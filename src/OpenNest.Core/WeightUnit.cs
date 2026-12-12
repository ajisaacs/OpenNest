namespace OpenNest
{
    /// <summary>
    /// The unit weights are typed and shown in. Weights, rates per weight and densities are always
    /// stored and calculated in pounds (pounds per cubic inch for a density).
    /// </summary>
    public enum WeightUnit
    {
        Pounds,
        Kilograms,
    }

    public static class WeightUnitHelper
    {
        public const double KilogramsPerPound = 0.45359237;

        /// <summary>Kilograms per cubic meter in one pound per cubic inch.</summary>
        public const double KilogramsPerCubicMeterPerPoundPerCubicInch = 27679.904710191;

        public static string GetShortString(WeightUnit unit) => unit == WeightUnit.Kilograms ? "kg" : "lb";

        /// <summary>The unit's singular name, as in "price per kilogram".</summary>
        public static string GetLongString(WeightUnit unit) => unit == WeightUnit.Kilograms ? "kilogram" : "pound";

        public static double FromPounds(double pounds, WeightUnit unit) =>
            unit == WeightUnit.Kilograms ? pounds * KilogramsPerPound : pounds;

        public static double ToPounds(double weight, WeightUnit unit) =>
            unit == WeightUnit.Kilograms ? weight / KilogramsPerPound : weight;

        /// <summary>Money per <paramref name="unit"/> for a rate in money per pound.</summary>
        public static double FromPerPound(double perPound, WeightUnit unit) =>
            unit == WeightUnit.Kilograms ? perPound / KilogramsPerPound : perPound;

        /// <summary>Money per pound for a rate in money per <paramref name="unit"/>.</summary>
        public static double ToPerPound(double perUnit, WeightUnit unit) =>
            unit == WeightUnit.Kilograms ? perUnit * KilogramsPerPound : perUnit;
    }
}
