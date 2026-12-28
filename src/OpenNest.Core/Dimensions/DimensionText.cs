using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// The value a dimension's text states, read the way a person reads the drawing: decimals,
    /// fractions, feet and inches, with the usual marks around them. Text that is not plainly one
    /// value is not read at all, so a note can never be reported as a wrong dimension.
    /// </summary>
    public sealed class DimensionText
    {
        // The finest fraction a tape or scale reads; typed fractions are compared to this, or to
        // their own denominator when it is finer.
        private const int FinestFraction = 64;

        // CAD rounds the fractions it draws as coarsely as its style says, commonly to a
        // sixteenth.
        private const double CoarseFraction = 1.0 / 16;

        // Half of the last place, with room for a value CAD rounded from exactly half way.
        private const double DrawnRounding = 0.51;

        private const string LineBreak = @"\P";

        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

        private static readonly Regex StackedFraction =
            New(@"\\S\s*([0-9]+)\s*[/#]\s*([0-9]+)\s*;");
        private static readonly Regex StackedTolerance =
            New(@"\\S\s*([^;^]*?)\s*\^\s*([^;^]*?)\s*;");
        private static readonly Regex UnicodeCode = New(@"\\U\+([0-9A-Fa-f]{4})");
        private static readonly Regex FormatCode = New(@"\\[ACFHQTWfp][^;]*;");
        private static readonly Regex SwitchCode = New(@"\\[LlOoKk]");
        private static readonly Regex BreakCode = New(@"\\[PX~]");
        private static readonly Regex LineCode = New("%%[uUoO]");
        private static readonly Regex Quantity =
            New(@"^(?:\([0-9]+\)\s*|[0-9]+\s*X\s+|[0-9]+\s*X(?=[R\u00D8]))");
        private static readonly Regex Count = New(
            @"\([0-9]+\s*X?\)|(?<![0-9./])[0-9]+\s*(?:X\b|(?:EQ|PL|HOLE|SPACE|REQ)[A-Z]*\b)");
        private static readonly Regex NumberStart = New(@"[0-9]|\.[0-9]");
        private static readonly Regex DualValue = New(@"\[[^\]]*\]");
        private static readonly Regex Tolerance = New(@"(?:\u00B1|\+/-)\s*[0-9]*\.?[0-9]+");
        private static readonly Regex NotToScale = New(@"\bNOT\s+TO\s+SCALE\b|\bN\.?T\.?S\b\.?");
        private static readonly Regex Reference = New(@"\bREF\b\.?");
        private static readonly Regex Feet = New(@"^([0-9]+)'\s*-?\s*");
        private static readonly Regex Mixed = New(@"^([0-9]+)[\s-]+([0-9]+)/([0-9]+)");
        private static readonly Regex Fraction = New(@"^([0-9]+)/([0-9]+)");
        private static readonly Regex Decimal = New(@"^([0-9]*\.([0-9]+)|[0-9]+)");
        private static readonly Regex InchMark = New("^(?:\"|'')");
        private static readonly Regex Remark =
            New(@"\b(?:TYP|SQ|NOM|MM|IN|INCH|INCHES)\b\.?");

        private DimensionText() { }

        /// <summary>
        /// The value stated, in the drawing's units (feet are turned into inches).
        /// </summary>
        public double Value { get; private init; }

        /// <summary>
        /// The size of the last place stated: 0.01 for "2.50", 1 for "451". A measurement that
        /// rounds to <see cref="Value"/> at this step is what the text says.
        /// </summary>
        public double Step { get; private init; }

        /// <summary>The text marks the dimension as not to scale.</summary>
        public bool IsNotToScale { get; private init; }

        /// <summary>The text marks the dimension as a reference: REF, or in parentheses.</summary>
        public bool IsReference { get; private init; }

        /// <summary>True when <paramref name="measured"/> is what the text states.</summary>
        public bool Agrees(double measured) =>
            System.Math.Abs(Value - measured) <= Step / 2 + 1e-9;

        /// <summary>
        /// True when a number in <paramref name="raw"/>, the text CAD drew for a measurement of
        /// its own, is <paramref name="measured"/>. Any of them counts, since a second unit, a
        /// quantity or a note is often drawn beside the value.
        /// </summary>
        public static bool Draws(string raw, double measured)
        {
            try
            {
                var text = Count.Replace(Clean(raw).ToUpperInvariant(), " ");
                while (NumberStart.Match(text) is { Success: true } number)
                {
                    text = text[number.Index..];
                    var rest = text;
                    if (!TakeValue(ref rest, out var value, out var step))
                        return false;

                    var isFraction = text[..^rest.Length].Contains('/');
                    var rounding = isFraction ? System.Math.Max(step, CoarseFraction) : step;
                    if (System.Math.Abs(value - measured) <= rounding * DrawnRounding)
                        return true;
                    text = rest;
                }

                return false;
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }

        /// <summary>
        /// The text with the file's formatting codes taken out, as it reads on the drawing.
        /// </summary>
        public static string Clean(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            try
            {
                var text = StackedFraction.Replace(raw, " $1/$2");
                text = FormatCode.Replace(text, string.Empty);
                text = SwitchCode.Replace(text, string.Empty);
                text = BreakCode.Replace(text, " ");
                text = LineCode.Replace(text, string.Empty);
                return text
                    .Replace("{", string.Empty)
                    .Replace("}", string.Empty)
                    .Replace("%%c", "\u00D8", StringComparison.OrdinalIgnoreCase)
                    .Replace("\\U+2205", "\u00D8", StringComparison.OrdinalIgnoreCase)
                    .Replace("\u2300", "\u00D8")
                    .Replace("%%d", "\u00B0", StringComparison.OrdinalIgnoreCase)
                    .Replace("\\U+00B0", "\u00B0", StringComparison.OrdinalIgnoreCase)
                    .Replace("%%p", "\u00B1", StringComparison.OrdinalIgnoreCase)
                    .Replace("\\U+00B1", "\u00B1", StringComparison.OrdinalIgnoreCase)
                    .Trim();
            }
            catch (RegexMatchTimeoutException)
            {
                return raw.Trim();
            }
        }

        /// <summary>
        /// The text to show for the dimension: <see cref="Clean"/>, keeping the drawing's line
        /// breaks and writing a stacked tolerance out.
        /// </summary>
        public static string Shown(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return string.Empty;

            try
            {
                var text = StackedTolerance.Replace(raw, " $1 $2").Replace(@"\/", "/");
                text = string.Join('\n', text.Split(LineBreak).Select(Clean)).Trim();
                return UnicodeCode.Replace(text, UnicodeCharacter);
            }
            catch (RegexMatchTimeoutException)
            {
                return raw.Trim();
            }
        }

        private static string UnicodeCharacter(Match code) =>
            ((char)Convert.ToInt32(code.Groups[1].Value, 16)).ToString();

        /// <summary>
        /// Reads the value <paramref name="raw"/> states; null when the text is a note, an angle
        /// or anything else that is not plainly one value.
        /// </summary>
        public static DimensionText Parse(string raw)
        {
            try
            {
                return ParseClean(Clean(raw).ToUpperInvariant());
            }
            catch (RegexMatchTimeoutException)
            {
                return null;
            }
        }

        private static DimensionText ParseClean(string text)
        {
            // "6 SPACES @ 8.5 = 51.0" dimensions the total.
            var total = text.LastIndexOf('=');
            if (total >= 0)
                text = text[(total + 1)..];

            var isNotToScale = NotToScale.IsMatch(text);
            text = NotToScale.Replace(text, string.Empty);
            var isReference = Reference.IsMatch(text);
            text = Reference.Replace(text, string.Empty);
            text = DualValue.Replace(text, string.Empty);
            text = Tolerance.Replace(text, string.Empty).Trim();

            if (text.StartsWith('(') && text.EndsWith(')'))
            {
                isReference = true;
                text = text[1..^1].Trim();
            }

            text = Quantity.Replace(text, string.Empty).TrimStart();
            text = text.TrimStart('R', '\u00D8').TrimStart();

            if (!TakeValue(ref text, out var value, out var step))
                return null;

            text = InchMark.Replace(text, string.Empty);
            text = Remark.Replace(text, string.Empty);
            if (text.Trim(' ', '.', ',', '(', ')').Length > 0)
                return null;

            return new DimensionText
            {
                Value = value,
                Step = step,
                IsNotToScale = isNotToScale,
                IsReference = isReference,
            };
        }

        // Takes the value off the front of the text: feet, then inches as a mixed number, a
        // fraction or a decimal.
        private static bool TakeValue(ref string text, out double value, out double step)
        {
            value = 0;
            step = 1;

            var feet = Feet.Match(text);
            if (feet.Success)
            {
                value = 12 * Number(feet.Groups[1].Value);
                text = text[feet.Length..];
            }

            if (TakeInches(ref text, out var inches, out step))
                value += inches;
            else if (!feet.Success)
                return false;

            return true;
        }

        private static bool TakeInches(ref string text, out double value, out double step)
        {
            value = 0;
            step = 1;

            var mixed = Mixed.Match(text);
            if (mixed.Success && TryFraction(mixed.Groups[2], mixed.Groups[3], out value, out step))
            {
                value += Number(mixed.Groups[1].Value);
                text = text[mixed.Length..];
                return true;
            }

            var fraction = Fraction.Match(text);
            if (fraction.Success
                && TryFraction(fraction.Groups[1], fraction.Groups[2], out value, out step))
            {
                text = text[fraction.Length..];
                return true;
            }

            var number = Decimal.Match(text);
            if (!number.Success)
                return false;

            value = Number(number.Groups[1].Value);
            step = System.Math.Pow(10, -number.Groups[2].Length);
            text = text[number.Length..];
            return true;
        }

        private static bool TryFraction(Group over, Group under, out double value, out double step)
        {
            var denominator = Number(under.Value);
            value = 0;
            step = 1;
            if (denominator < 1)
                return false;

            value = Number(over.Value) / denominator;
            step = 1 / System.Math.Max(denominator, FinestFraction);
            return true;
        }

        // The patterns take ASCII digits only, so this never meets one it cannot read.
        private static double Number(string digits) =>
            double.Parse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

        private static Regex New(string pattern) =>
            new(pattern, RegexOptions.CultureInvariant, Timeout);
    }
}
