using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace OpenNest.IO
{
    /// <summary>
    /// Resolves an SVG element's stroke color, which many generators use to tell kinds of line
    /// apart (Boxes.py strokes inner cuts blue and etching green). Reads the inline style, then
    /// class rules from the file's style sheets, then the stroke attribute, as CSS ranks them.
    /// </summary>
    internal sealed class SvgStrokes
    {
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

        private static readonly Regex Comment = new Regex(
            @"/\*.*?\*/",
            RegexOptions.CultureInvariant | RegexOptions.Singleline,
            RegexTimeout
        );

        private static readonly Regex Rule = new Regex(
            @"([^{}]+)\{([^{}]*)\}",
            RegexOptions.CultureInvariant,
            RegexTimeout
        );

        private static readonly Regex ClassSelector = new Regex(
            @"^\.([A-Za-z_\-][\w\-]*)$",
            RegexOptions.CultureInvariant,
            RegexTimeout
        );

        // "stroke" alone, never "stroke-width" and the like.
        private static readonly Regex StrokeDeclaration = new Regex(
            @"(?:^|;)\s*stroke\s*:\s*([^;]*)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
            RegexTimeout
        );

        private static readonly Regex RgbFunction = new Regex(
            @"^rgba?\(\s*([^)]*)\)$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
            RegexTimeout
        );

        // Class name to the stroke its last rule in the file sets, with that rule's order.
        private readonly Dictionary<string, (int Order, string Value)> classStrokes =
            new Dictionary<string, (int, string)>(StringComparer.Ordinal);

        public SvgStrokes(XElement root)
        {
            var order = 0;
            var styles = root.Descendants().Where(e => e.Name.LocalName == "style");
            foreach (var style in styles)
            {
                var sheet = Comment.Replace(style.Value, string.Empty);
                foreach (Match rule in Rule.Matches(sheet))
                {
                    var value = StrokeValue(rule.Groups[2].Value);
                    if (value == null)
                        continue;

                    order++;
                    foreach (var selector in rule.Groups[1].Value.Split(','))
                    {
                        var match = ClassSelector.Match(selector.Trim());
                        if (match.Success)
                            classStrokes[match.Groups[1].Value] = (order, value);
                    }
                }
            }
        }

        /// <summary>
        /// The element's stroke color: <paramref name="inherited"/> when it sets none of its own
        /// or sets one OpenNest cannot read (a gradient), and null for "none".
        /// </summary>
        public Color? Resolve(XElement element, Color? inherited)
        {
            var value = StrokeValue(element.Attribute("style")?.Value)
                ?? ClassStroke(element.Attribute("class")?.Value)
                ?? element.Attribute("stroke")?.Value;
            if (value == null)
                return inherited;

            value = value.Trim();
            if (value.Equals("none", StringComparison.OrdinalIgnoreCase)
                || value.Equals("transparent", StringComparison.OrdinalIgnoreCase))
                return null;

            return ParseColor(value) ?? inherited;
        }

        private string ClassStroke(string classes)
        {
            if (string.IsNullOrWhiteSpace(classes))
                return null;

            // Of the element's classes, the rule written last wins.
            return classes
                .Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
                .Where(classStrokes.ContainsKey)
                .Select(c => classStrokes[c])
                .OrderByDescending(s => s.Order)
                .Select(s => s.Value)
                .FirstOrDefault();
        }

        private static string StrokeValue(string declarations)
        {
            if (string.IsNullOrWhiteSpace(declarations))
                return null;

            var matches = StrokeDeclaration.Matches(declarations);
            if (matches.Count == 0)
                return null;

            // The last declaration wins.
            var value = matches[matches.Count - 1].Groups[1].Value;
            var important = value.IndexOf("!important", StringComparison.OrdinalIgnoreCase);
            if (important >= 0)
                value = value.Substring(0, important);
            value = value.Trim();
            return value.Length == 0 ? null : value;
        }

        /// <summary>
        /// A CSS color as an opaque RGB color: hex, rgb()/rgba() or a CSS color name. Null for
        /// anything else, such as inherit, currentColor or a paint server.
        /// </summary>
        internal static Color? ParseColor(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            text = text.Trim();

            if (text.StartsWith('#'))
                return ParseHex(text.Substring(1));

            var rgb = RgbFunction.Match(text);
            if (rgb.Success)
                return ParseRgb(rgb.Groups[1].Value);

            if (!text.All(char.IsLetter))
                return null;
            // CSS spells every gray name either way; .NET knows only "gray".
            var named = Color.FromName(text.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
            return named.IsKnownColor && !named.IsSystemColor && named.A == 255
                ? Color.FromArgb(named.R, named.G, named.B)
                : null;
        }

        private static Color? ParseHex(string hex)
        {
            if (!hex.All(Uri.IsHexDigit))
                return null;

            // #rgb and #rgba double each digit; any alpha is ignored.
            if (hex.Length is 3 or 4)
                hex = string.Concat(hex.Take(3).Select(c => new string(c, 2)));
            else if (hex.Length is 6 or 8)
                hex = hex.Substring(0, 6);
            else
                return null;

            return Color.FromArgb(
                int.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            );
        }

        private static Color? ParseRgb(string arguments)
        {
            // "r, g, b[, a]" or "r g b[ / a]"; any alpha is ignored.
            var slash = arguments.IndexOf('/');
            if (slash >= 0)
                arguments = arguments.Substring(0, slash);
            var parts = arguments.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is not (3 or 4))
                return null;

            var channels = new int[3];
            for (var i = 0; i < 3; i++)
            {
                var channel = ParseChannel(parts[i]);
                if (channel == null)
                    return null;
                channels[i] = channel.Value;
            }

            return Color.FromArgb(channels[0], channels[1], channels[2]);
        }

        private static int? ParseChannel(string text)
        {
            var percent = text.EndsWith('%');
            if (percent)
                text = text.Substring(0, text.Length - 1);
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || double.IsNaN(value) || double.IsInfinity(value))
                return null;

            if (percent)
                value = value * 255 / 100;
            return (int)System.Math.Round(System.Math.Clamp(value, 0, 255), MidpointRounding.AwayFromZero);
        }
    }
}
