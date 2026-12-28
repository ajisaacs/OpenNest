using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop;

/// <summary>
/// One size to make a drawing: <paramref name="Factor"/> times as large. With
/// <paramref name="IsUnits"/> it is the same part in other units, and its dimensions go on being
/// read in the file's.
/// </summary>
public sealed record ScaleChoice(string Text, double Factor, bool IsUnits);

/// <summary>What the CAD Converter's Scale dialog offers, reads and says.</summary>
public static class DrawingScale
{
    private const double MillimetersPerInch = 25.4;

    // Beyond this a drawing has been given the wrong number, not a scale.
    private const double Largest = 10000;

    /// <summary>
    /// The scales <paramref name="check"/> found the drawing drawn to, most dimensions first,
    /// then the change of units into the nest's. When the dimensions are already in the nest's
    /// units and only the drawing is not, that change makes it the size they say.
    /// </summary>
    public static IReadOnlyList<ScaleChoice> Choices(DimensionCheckResult check, Units units)
    {
        var (text, factor) = units == Units.Millimeters
            ? ("Inches to millimeters (multiply by 25.4)", MillimetersPerInch)
            : ("Millimeters to inches (divide by 25.4)", 1 / MillimetersPerInch);
        var toUnits = new ScaleChoice(text, factor, !IsDimensionedIn(check, factor));
        return check.Scales
            .Where(scale => !IsNear(scale.Ratio, MillimetersPerInch)
                && !IsNear(scale.Ratio, 1 / MillimetersPerInch))
            .Select(scale => new ScaleChoice(
                $"Full size: the dimensions say it is drawn at {scale.Label} "
                    + $"(multiply by {Number(scale.Ratio)})",
                scale.Ratio,
                false))
            .Append(toUnits)
            .ToList();
    }

    /// <summary>
    /// Reads a typed factor: a decimal or a fraction such as <c>1/2</c>. False for anything
    /// else, zero, a negative number or a size no drawing is.
    /// </summary>
    public static bool TryParse(string text, out double factor)
    {
        factor = 0;
        var parts = (text ?? "").Split('/');
        if (parts.Length > 2 || !TryNumber(parts[0], out factor))
            return false;
        if (parts.Length == 2)
        {
            if (!TryNumber(parts[1], out var divisor))
                return false;
            factor /= divisor;
        }
        return double.IsFinite(factor) && factor >= 1 / Largest && factor <= Largest;
    }

    private static bool TryNumber(string text, out double number) =>
        double.TryParse(
            text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)
        && number > 0;

    /// <summary>
    /// "New size: 8.000 x 20.000 in", along Y then X as the converter gives a part's size.
    /// </summary>
    public static string SizeText(string label, Box part, double factor, Units units)
    {
        var format = units == Units.Millimeters ? "F1" : "F3";
        string Size(double value) =>
            (value * factor).ToString(format, CultureInfo.InvariantCulture);
        var unit = UnitsHelper.GetShortString(units);
        return $"{label}: {Size(part.Width)} x {Size(part.Length)} {unit}";
    }

    // Most of the dimensions state the size the drawing has once it is changed by the factor.
    private static bool IsDimensionedIn(DimensionCheckResult check, double factor) =>
        check.Scales.Any(scale => IsNear(scale.Ratio, factor) && 2 * scale.Count > check.Verified);

    private static bool IsNear(double ratio, double other) =>
        System.Math.Abs(ratio / other - 1) < 0.001;

    private static string Number(double value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);
}
