using System;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.Posts.AmadaAmncF
{
    /// <summary>Number and comment styles of the AMNC-F programs.</summary>
    internal static class AmadaFormatter
    {
        // The control takes four decimals in both units (manual, I-7).
        private const int Decimals = 4;

        public static double Round(double value) =>
            System.Math.Round(value, Decimals, MidpointRounding.AwayFromZero);

        public static Vector Round(Vector point) => new(Round(point.X), Round(point.Y));

        /// <summary>
        /// A coordinate that always holds a decimal point, since the control may count a whole
        /// number without one in its smallest step: <c>0.</c>, <c>5.</c>, <c>-0.375</c>.
        /// </summary>
        public static string Coordinate(double value)
        {
            var rounded = Round(value);
            if (rounded == 0)
                return "0.";
            var text = rounded.ToString("0.####", CultureInfo.InvariantCulture);
            return text.Contains('.') ? text : text + ".";
        }

        public static string Point(Vector point) => $"X{Coordinate(point.X)}Y{Coordinate(point.Y)}";

        /// <summary>
        /// Text safe in a comment: capitals, as the manual asks of programs written off the
        /// machine, brackets for parentheses and <c>-</c> for anything not printable ASCII.
        /// </summary>
        public static string CommentText(string text) =>
            new((text ?? "").ToUpperInvariant().Select(c => c switch
            {
                '(' => '[',
                ')' => ']',
                < ' ' or > '~' => '-',
                _ => c,
            }).ToArray());

        public static void Line(TextWriter writer, string text)
        {
            writer.Write(text);
            writer.Write("\r\n");
        }
    }
}
