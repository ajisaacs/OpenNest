using System.Globalization;
using System.Linq;

namespace OpenNest.IO.Bom;

/// <summary>Reads a part quantity from a BOM cell or as the operator typed it in the import dialog.</summary>
public static class BomQuantity
{
    /// <summary>
    /// Accepts a whole number of at least 1, with optional surrounding
    /// spaces. Rejects blanks, signs, decimals, exponents, group
    /// separators and values above <see cref="int.MaxValue"/>.
    /// </summary>
    public static bool TryParse(string text, out int quantity)
    {
        if (
            int.TryParse(
                text,
                NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.CurrentCulture,
                out quantity
            )
            && quantity >= 1
        )
            return true;

        quantity = 0;
        return false;
    }

    /// <summary>
    /// Reads a BOM cell's text as a whole number, zero and negatives included. A thousands
    /// separator is read only where it can be nothing else: the PC's own, which is not its
    /// decimal mark, before every group of exactly three digits ("1,200"). Units, decimals
    /// and anything else in the text refuse it.
    /// </summary>
    public static bool TryRead(string text, out int quantity)
    {
        text = text?.Trim() ?? "";
        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.CurrentCulture, out quantity)
            || (IsGrouped(text, CultureInfo.CurrentCulture.NumberFormat)
                && int.TryParse(text, NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out quantity));
    }

    /// <summary>
    /// <paramref name="value"/> as a whole number, past the rounding a workbook's formula leaves;
    /// null when it is not one an <see cref="int"/> holds.
    /// </summary>
    public static int? WholeNumber(double value)
    {
        var rounded = System.Math.Round(value);
        return System.Math.Abs(value - rounded) <= 1e-9 && System.Math.Abs(rounded) <= int.MaxValue ? (int)rounded : null;
    }

    private static bool IsGrouped(string text, NumberFormatInfo format)
    {
        var separator = format.NumberGroupSeparator;
        if (separator.Length == 0 || separator == format.NumberDecimalSeparator)
            return false;
        var groups = text.Split(separator);
        return groups.Length > 1
            && groups[0].Length is >= 1 and <= 3
            && groups.Skip(1).All(group => group.Length == 3)
            && groups.All(group => group.All(char.IsAsciiDigit));
    }
}
