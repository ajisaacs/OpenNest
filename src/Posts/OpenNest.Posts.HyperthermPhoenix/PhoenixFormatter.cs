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

        // The machine's programs round half away from zero (0.3125 is .313, 0.0625 is .063);
        // Math.Round's default, half to even, would write .312 and .062.
        private static double RoundAway(double value, int decimals) =>
            System.Math.Round(value, decimals, System.MidpointRounding.AwayFromZero);

        public static double Round(double value) => RoundAway(value, Decimals);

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
            RoundAway(value, 4).ToString("0.####", CultureInfo.InvariantCulture);

        /// <summary>A plate dimension: <c>120</c>, <c>120.5</c>.</summary>
        public static string Size(double value) =>
            RoundAway(value, 3).ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>A feed rate, at most one decimal: <c>150</c>, <c>52.8</c>.</summary>
        public static string Feed(double value) =>
            RoundAway(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

        /// <summary>
        /// Text safe inside a <c>( ... )</c> comment: <c>(</c> and <c>)</c> become <c>[</c> and
        /// <c>]</c> so the comment cannot end early, and any character that is not printable
        /// ASCII becomes <c>-</c>.
        /// </summary>
        public static string Comment(string text)
        {
            var chars = (text ?? "").ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = chars[i] switch
                {
                    '(' => '[',
                    ')' => ']',
                    < ' ' or > '~' => '-',
                    _ => chars[i],
                };
            }
            return new string(chars);
        }

        public static void Line(TextWriter writer, string text)
        {
            writer.Write(text);
            writer.Write("\r\n");
        }
    }
}
