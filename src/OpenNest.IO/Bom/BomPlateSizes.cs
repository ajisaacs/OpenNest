using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace OpenNest.IO.Bom;

/// <summary>
/// A nest's plate sizes as one line of text, such as "48 x 96, 60 x 120", for the import
/// dialog to show and the operator to change. Numbers are the current culture's; where it
/// writes decimals with a comma, sizes are separated by semicolons instead.
/// </summary>
public static class BomPlateSizes
{
    private static bool CommaIsDecimal => CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == ",";

    public static string Format(IEnumerable<PlateOption> sizes)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        return string.Join(CommaIsDecimal ? "; " : ", ", sizes.Select(s => $"{s.Width:0.####} x {s.Length:0.####}"));
    }

    /// <summary>
    /// Reads one or more sizes written as width x length, each dimension greater than 0. A
    /// size written twice counts once. Anything else is refused.
    /// </summary>
    public static bool TryParse(string text, out List<PlateOption> sizes)
    {
        sizes = new List<PlateOption>();
        var separators = CommaIsDecimal ? new[] { ';' } : new[] { ',', ';' };
        foreach (var item in (text ?? "").Split(separators, StringSplitOptions.TrimEntries))
        {
            var parts = item.Split(new[] { 'x', 'X', '×' }, StringSplitOptions.TrimEntries);
            if (
                parts.Length != 2
                || !TryParseDimension(parts[0], out var width)
                || !TryParseDimension(parts[1], out var length)
            )
            {
                sizes = new List<PlateOption>();
                return false;
            }

            if (!sizes.Any(s => s.Width == width && s.Length == length))
                sizes.Add(new PlateOption { Width = width, Length = length });
        }

        return sizes.Count > 0;
    }

    private static bool TryParseDimension(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
        && double.IsFinite(value)
        && value > 0;
}
