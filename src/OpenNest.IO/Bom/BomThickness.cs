using System.Globalization;
using System.Text.RegularExpressions;

namespace OpenNest.IO.Bom;

/// <summary>
/// Reads a thickness written as text: a BOM cell, or what the operator types in the import
/// dialog. See docs/bom-import.md.
/// </summary>
public static class BomThickness
{
    // An inch mark or unit after the number and a name in brackets after that, as a nest
    // package's part list writes them: 0.375" (3/8), 0.06" (16GA), 6 mm.
    private const string Tail = @"\s*(?:""|in\.?|inch|inches|mm)?\s*(?:\(.*\))?$";

    private static readonly Regex Number = new(
        @"^(\d+(?:[.,]\d+)?|[.,]\d+)" + Tail,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    private static readonly Regex Fraction = new(
        @"^(?:(\d+)[\s-]+)?(\d+)\s*/\s*(\d+)" + Tail,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );

    /// <summary>
    /// Accepts a number greater than 0 as the current culture writes it, or a decimal
    /// (<c>0.375</c>, or with the culture's decimal comma), fraction (<c>3/8</c>) or mixed number
    /// (<c>1 1/2</c>) that may be followed by an inch mark or unit and a name in brackets. The unit is not converted: the number is
    /// the thickness. A gauge alone (<c>16GA</c>) is refused.
    /// </summary>
    public static bool TryParse(string text, out double thickness)
    {
        text = (text ?? "").Trim();
        if (
            !double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out thickness)
            && !TryParseLabeled(text, out thickness)
        )
            thickness = 0;

        if (double.IsFinite(thickness) && thickness > 0)
            return true;

        thickness = 0;
        return false;
    }

    private static bool TryParseLabeled(string text, out double thickness)
    {
        var number = Number.Match(text);
        if (number.Success)
        {
            // As the current culture writes decimals (1,5 mm where that is a comma), else with a point.
            var digits = number.Groups[1].Value;
            return double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out thickness)
                || double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out thickness);
        }

        thickness = 0;
        var fraction = Fraction.Match(text);
        if (
            !fraction.Success
            || !double.TryParse(fraction.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var over)
            || !double.TryParse(fraction.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var under)
            || under <= 0
        )
            return false;

        var whole = 0.0;
        if (
            fraction.Groups[1].Success
            && !double.TryParse(fraction.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out whole)
        )
            return false;

        thickness = whole + over / under;
        return true;
    }
}
