using System.Globalization;

namespace OpenNest.Desktop;

/// <summary>A part's rotation limits in the few words a grid cell has room for.</summary>
public static class RotationText
{
    /// <summary>
    /// "Any" (a zero step, which never means locked), "45° only" or "0–90° by 90°", with
    /// "+180°" where half a turn from each angle is allowed too. Angles are in degrees.
    /// </summary>
    public static string Short(double start, double end, double step, bool allow180)
    {
        if (step <= 0)
            return "Any";
        if (end < start)
            return "Not valid";
        var isFixed = step > end - start;
        var range = isFixed ? $"{Number(start)}° only" : $"{Number(start)}–{Number(end)}° by {Number(step)}°";
        return allow180 ? range + ", +180°" : range;
    }

    private static string Number(double degrees) => degrees.ToString("0.##", CultureInfo.CurrentCulture);
}
