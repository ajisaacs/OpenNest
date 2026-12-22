using System.Globalization;
using System.IO;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Number styles of the Phoenix programs and their CRLF lines.
    /// </summary>
    internal static class PhoenixFormatter
    {
        public const int Decimals = 3;

        public static double Round(double value) => System.Math.Round(value, Decimals);

        /// <summary>
        /// A coordinate (X, Y, I, J): at most 3 decimals, a leading zero dropped and a whole
        /// number keeping its dot: <c>0.</c>, <c>59.</c>, <c>.125</c>, <c>-.25</c>.
        /// </summary>
        public static string Coordinate(double value)
        {
            var rounded = Round(value);
            if (rounded == 0)
                return "0.";

            var text = System.Math.Abs(rounded).ToString("0.###", CultureInfo.InvariantCulture);
            if (text.StartsWith("0."))
                text = text.Substring(1);
            else if (!text.Contains('.'))
                text += ".";
            return rounded < 0 ? "-" + text : text;
        }

        /// <summary>
        /// A process value (G59 F words, the G43 kerf): leading zero kept and no forced dot:
        /// <c>34</c>, <c>1.99</c>, <c>0.11</c>.
        /// </summary>
        public static string Value(double value) =>
            value.ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>A plate dimension: <c>120</c>, <c>120.5</c>.</summary>
        public static string Size(double value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>A feed rate, a whole number.</summary>
        public static string Feed(double value) =>
            System.Math.Round(value).ToString("0", CultureInfo.InvariantCulture);

        public static void Line(TextWriter writer, string text)
        {
            writer.Write(text);
            writer.Write("\r\n");
        }
    }
}
