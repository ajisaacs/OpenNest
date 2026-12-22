using System.Collections.Generic;

namespace OpenNest.Desktop.Rendering;

/// <summary>
/// The size of the plate Dimension tool's values (Tools &gt; Options &gt; General &gt; Dimension
/// text size), in points like a Windows font. Both desktops read <see cref="Points"/> as they
/// paint; <see cref="Apply"/> sets it at startup and when Options saves.
/// </summary>
public static class PlateDimensionText
{
    public const string SettingName = "DimensionTextSize";
    public const double DefaultPoints = 11;
    public const double MinimumPoints = 6;
    public const double MaximumPoints = 24;
    public const double IncrementPoints = 1;

    /// <summary>The text size in use, in points.</summary>
    public static double Points { get; private set; } = DefaultPoints;

    /// <summary>
    /// <paramref name="points"/> within the allowed range; an unreadable value is the default.
    /// </summary>
    public static double Clamp(double points) =>
        double.IsFinite(points)
            ? System.Math.Clamp(points, MinimumPoints, MaximumPoints)
            : DefaultPoints;

    /// <summary>Uses <paramref name="points"/> (clamped) from now on.</summary>
    public static void Apply(double points) => Points = Clamp(points);

    /// <summary>Uses the size saved in <paramref name="settings"/>, or the default.</summary>
    public static void ApplySaved(IReadOnlyDictionary<string, string> settings) =>
        Apply(UserSettingText.ReadDouble(settings, SettingName, DefaultPoints));

    /// <summary>A size in points as screen pixels at 96 dpi (Skia text sizes are pixels).</summary>
    public static float Pixels(double points) => (float)(points * 96 / 72);
}
