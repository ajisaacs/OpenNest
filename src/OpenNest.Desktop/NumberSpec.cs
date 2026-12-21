namespace OpenNest.Desktop;

/// <summary>A number box's range, arrow step and decimal places, shared by both desktops.</summary>
public sealed record NumberSpec(decimal Minimum, decimal Maximum, decimal Increment, int Decimals)
{
    /// <summary>
    /// <paramref name="value"/> as the box can show it: within the range, or the minimum when
    /// it is not a finite number.
    /// </summary>
    public decimal Clamp(double value) =>
        double.IsFinite(value) ? System.Math.Clamp((decimal)value, Minimum, Maximum) : Minimum;
}
