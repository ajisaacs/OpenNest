using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// A scale some of a drawing's dimensions agree on: their geometry is drawn at one size and
    /// dimensioned at another, so it would not be cut at the size the drawing states.
    /// </summary>
    public sealed class DimensionScale
    {
        // A ratio nearer 1 than this prints as 1:1 and is full size.
        private const double FullSize = 0.0005;

        private DimensionScale(double ratio, int count)
        {
            Ratio = ratio;
            Count = count;
        }

        /// <summary>
        /// The dimensioned size over the drawn size: 2 for a view drawn at half size.
        /// </summary>
        public double Ratio { get; }

        /// <summary>How many dimensions match at this scale.</summary>
        public int Count { get; }

        /// <summary>
        /// The scale as a drafter writes it: <c>1:2</c> at half size, <c>2:1</c> at double.
        /// </summary>
        public string Label => LabelOf(Ratio);

        /// <summary>
        /// How many times its dimensioned size the geometry is drawn, and would be cut.
        /// </summary>
        public string DrawnSize => DrawnSizeOf(Ratio);

        /// <summary>
        /// Whether it is millimeters dimensioned on inch geometry, or the reverse: the same size
        /// in other units, not a view drawn to a scale.
        /// </summary>
        public bool IsChangeOfUnits =>
            IsNear(Ratio, MillimetersPerInch) || IsNear(Ratio, 1 / MillimetersPerInch);

        /// <summary>
        /// Whether a change of units is part of it: alone, or together with a drawing scale, as
        /// millimeters on an inch drawing at half size are 50.8 times off.
        /// </summary>
        public bool MixesUnits =>
            IsDrawingScale(System.Math.Max(Ratio, 1 / Ratio) / MillimetersPerInch);

        private const double MillimetersPerInch = 25.4;

        // 1:1 to 1:100, 2:1 to 24:1, and two small parts such as 3:4. Not further: 127 to 1 with
        // units is 5 to 1 without.
        private static bool IsDrawingScale(double ratio) =>
            Enumerable.Range(1, 100).Any(n => IsNear(ratio, n))
            || Enumerable.Range(2, 23).Any(n => IsNear(ratio, 1.0 / n))
            || Enumerable.Range(2, 7).Any(part =>
                Enumerable.Range(2, 7).Any(other => IsNear(ratio, (double)part / other)));

        private static bool IsNear(double ratio, double other) =>
            System.Math.Abs(ratio / other - 1) < 0.001;

        internal static bool IsScale(double ratio) => System.Math.Abs(ratio - 1) >= FullSize;

        // Dimensions are one scale when they print as one: 2 and 2.0004 are both 1:2.
        internal static IReadOnlyList<DimensionScale> Group(
            IEnumerable<DimensionFinding> findings
        ) =>
            findings
                .Where(finding => finding.Scale != null)
                .GroupBy(finding => LabelOf(finding.Scale.Value))
                .Select(group => new DimensionScale(group.First().Scale.Value, group.Count()))
                .OrderByDescending(scale => scale.Count)
                .ThenBy(scale => scale.Ratio)
                .ToList();

        internal static string DrawnSizeOf(double ratio) => Format(1 / ratio);

        internal static string LabelOf(double ratio) =>
            ratio > 1 ? $"1:{Format(ratio)}" : $"{Format(1 / ratio)}:1";

        // Four figures (0.5, 2.667, 25.4), never an exponent: 25400, and 0.0002 for a part
        // drawn at 1:5000.
        private static string Format(double value)
        {
            var fourFigures = value.ToString("G4", CultureInfo.InvariantCulture);
            return decimal
                .Parse(fourFigures, NumberStyles.Float, CultureInfo.InvariantCulture)
                .ToString(CultureInfo.InvariantCulture);
        }
    }
}
