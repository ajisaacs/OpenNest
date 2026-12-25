using System;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Rendering;

/// <summary>
/// How a linear dimension is drawn, in screen pixels: the dimension line with any run past its
/// ends, the value's center, and the unit direction from each arrow's tip toward its tail.
/// </summary>
public readonly record struct LinearDimensionDrawing(ScreenPoint LineFrom, ScreenPoint LineTo,
    ScreenPoint LabelCenter, ScreenPoint StartArrowTail, ScreenPoint EndArrowTail);

/// <summary>
/// The toolkit-neutral rules both desktops draw dimensions by, in screen pixels (y down):
/// which way a value turns, where extension lines start and end, and how far a radial label
/// sits past its leader.
/// </summary>
public static class DimensionGeometry
{
    /// <summary>The gap an extension line leaves short of the measured geometry.</summary>
    public const double GapPixels = 6;

    /// <summary>How far an extension line runs past the dimension line.</summary>
    public const double OvershootPixels = 5;

    /// <summary>
    /// How far the dimension line shows past an extension line when the value is outside: the
    /// arrow there and as much line again.
    /// </summary>
    public const double OutsideRunPixels = 18;

    // Shorter lines than this are not drawn.
    private const double MinimumPixels = 1;

    /// <summary>
    /// The clockwise turn of a linear dimension's value on screen, in degrees: a quarter back
    /// for a vertical overall dimension, the line's own angle for an aligned one, turned half a
    /// circle when needed so the text never reads upside down (a vertical line reads bottom to
    /// top, like a vertical overall dimension), and none for anything else.
    /// </summary>
    public static double LabelDegrees(DimensionKind kind, ScreenPoint lineStart,
        ScreenPoint lineEnd)
    {
        if (kind == DimensionKind.OverallVertical)
            return -90;
        if (kind != DimensionKind.Aligned)
            return 0;

        var radians = System.Math.Atan2(lineEnd.Y - lineStart.Y, lineEnd.X - lineStart.X);
        return UprightDegrees(radians * 180 / System.Math.PI);
    }

    /// <summary>
    /// <paramref name="degrees"/> turned by half a circle when needed to fall in [-90, 90), so
    /// text drawn at that angle is never upside down. A turn a hair under a quarter counts as a
    /// quarter, so a vertical line reads bottom to top whichever way rounding tips it.
    /// </summary>
    public static double UprightDegrees(double degrees)
    {
        const double nearlyQuarter = 90 - 1e-3;
        if (degrees >= nearlyQuarter)
            return degrees - 180;
        if (degrees < -90)
            return degrees + 180;
        return degrees;
    }

    /// <summary>
    /// The point <see cref="GapPixels"/> from <paramref name="witness"/> (a measured point)
    /// toward <paramref name="foot"/> (the dimension line's end), or the foot itself when it is
    /// nearer than that.
    /// </summary>
    public static ScreenPoint GapShort(ScreenPoint witness, ScreenPoint foot)
    {
        var dx = foot.X - witness.X;
        var dy = foot.Y - witness.Y;
        var length = System.Math.Sqrt(dx * dx + dy * dy);
        if (length <= GapPixels)
            return foot;
        return new ScreenPoint(
            witness.X + dx / length * GapPixels, witness.Y + dy / length * GapPixels);
    }

    /// <summary>
    /// The extension line from <paramref name="start"/> to <paramref name="foot"/>, run
    /// <see cref="OvershootPixels"/> past the foot the way drafted extension lines do; null
    /// when the two are under a pixel apart.
    /// </summary>
    public static (ScreenPoint From, ScreenPoint To)? ExtensionLine(ScreenPoint start,
        ScreenPoint foot)
    {
        var dx = foot.X - start.X;
        var dy = foot.Y - start.Y;
        var length = System.Math.Sqrt(dx * dx + dy * dy);
        if (length < MinimumPixels)
            return null;
        return (start, new ScreenPoint(
            foot.X + dx / length * OvershootPixels, foot.Y + dy / length * OvershootPixels));
    }

    /// <summary>
    /// An aligned dimension's extension line from the measured point
    /// <paramref name="witness"/> to the dimension line's end <paramref name="foot"/>, starting
    /// the gap short of the witness; null when the foot is within the gap of it.
    /// </summary>
    public static (ScreenPoint From, ScreenPoint To)? AlignedExtensionLine(
        ScreenPoint witness, ScreenPoint foot) =>
        ExtensionLine(GapShort(witness, foot), foot);

    /// <summary>
    /// How a linear dimension with a value <paramref name="labelWidth"/> pixels long is drawn.
    /// A centered value has its arrows between the extension lines. A value outside them
    /// (<see cref="DimensionLayout.OutsideLabel"/>) has them outside, pointing in, with the line
    /// run out to the value, which stays clear of the arrow at any zoom.
    /// </summary>
    public static LinearDimensionDrawing Linear(DimensionLayout layout,
        Func<Vector, ScreenPoint> toScreen, double labelWidth)
    {
        var start = toScreen(layout.LineStart);
        var end = toScreen(layout.LineEnd);
        var length = Distance(start, end);
        var along = length > 0
            ? new ScreenPoint((end.X - start.X) / length, (end.Y - start.Y) / length)
            : default;
        var back = new ScreenPoint(-along.X, -along.Y);
        if (layout.OutsideLabel is not { } outside)
            return new LinearDimensionDrawing(start, end, toScreen(layout.MidPoint), along, back);

        var label = toScreen(outside);
        var pastEnd = Distance(end, label) < Distance(start, label);
        var reach = System.Math.Max(Distance(pastEnd ? end : start, label),
            OutsideRunPixels + labelWidth / 2);
        return pastEnd
            ? Outside(Along(start, back, OutsideRunPixels), Along(end, along, reach))
            : Outside(Along(start, back, reach), Along(end, along, OutsideRunPixels));

        LinearDimensionDrawing Outside(ScreenPoint from, ScreenPoint to) =>
            new(from, to, pastEnd ? to : from, back, along);
    }

    private static double Distance(ScreenPoint a, ScreenPoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return System.Math.Sqrt(dx * dx + dy * dy);
    }

    private static ScreenPoint Along(ScreenPoint from, ScreenPoint direction, double pixels) =>
        new(from.X + direction.X * pixels, from.Y + direction.Y * pixels);

    /// <summary>
    /// How far past the leader's end a radial label's center sits, in pixels, for a label
    /// <paramref name="width"/> by <paramref name="height"/> on a leader at
    /// <paramref name="angle"/> radians: far enough that the box clears the leader's end.
    /// </summary>
    public static double RadialLabelReach(double width, double height, double angle) =>
        System.Math.Abs(System.Math.Cos(angle)) * width / 2
            + System.Math.Abs(System.Math.Sin(angle)) * height / 2 + 2;

    /// <summary>
    /// Whether <paramref name="point"/> is on the value of <paramref name="layout"/>, drawn
    /// <paramref name="width"/> by <paramref name="height"/> pixels and turned as
    /// <see cref="LabelDegrees"/> says.
    /// </summary>
    public static bool LabelContains(DimensionLayout layout, Func<Vector, ScreenPoint> toScreen,
        double width, double height, ScreenPoint point)
    {
        var center = LabelCenter(layout, toScreen, width, height);
        var degrees = LabelDegrees(layout.Kind, toScreen(layout.LineStart),
            toScreen(layout.LineEnd));
        var radians = degrees * System.Math.PI / 180;
        var cos = System.Math.Cos(radians);
        var sin = System.Math.Sin(radians);
        var dx = point.X - center.X;
        var dy = point.Y - center.Y;
        return System.Math.Abs(dx * cos + dy * sin) <= width / 2
            && System.Math.Abs(dy * cos - dx * sin) <= height / 2;
    }

    private static ScreenPoint LabelCenter(DimensionLayout layout,
        Func<Vector, ScreenPoint> toScreen, double width, double height)
    {
        if (!layout.IsRadial)
            return Linear(layout, toScreen, width).LabelCenter;
        var end = toScreen(layout.LineEnd);
        var reach = RadialLabelReach(width, height, layout.Angle);
        return new ScreenPoint(end.X + System.Math.Cos(layout.Angle) * reach,
            end.Y - System.Math.Sin(layout.Angle) * reach);
    }
}
