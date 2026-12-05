using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenNest.Desktop;

/// <summary>The unit the desktop shows temperatures in.</summary>
public enum TemperatureUnit
{
    Celsius,
    Fahrenheit,
}

/// <summary>
/// Temperature rises as the user reads and enters them. The heat model, the cutting parameters
/// and files keep degrees Celsius; only what the user sees and types is converted. Every
/// temperature shown is a rise above ambient, a difference between two temperatures, so it
/// converts by the factor 1.8 alone, with no 32 degree offset.
/// </summary>
public static class TemperatureRise
{
    public const string SettingName = "TemperatureUnit";

    private const double FahrenheitPerCelsius = 1.8;

    /// <summary>The Options choices, in combo order.</summary>
    public static IReadOnlyList<(TemperatureUnit Unit, string Text)> Choices { get; } = new[]
    {
        (TemperatureUnit.Celsius, "Celsius (°C)"),
        (TemperatureUnit.Fahrenheit, "Fahrenheit (°F)"),
    };

    /// <summary>The stored enum name's unit; an unknown or missing name is Celsius.</summary>
    public static TemperatureUnit Parse(string stored) =>
        Enum.TryParse<TemperatureUnit>(stored, out var unit) && Enum.IsDefined(unit)
            ? unit
            : TemperatureUnit.Celsius;

    /// <summary>The combo index of <paramref name="unit"/>, the first for one not listed.</summary>
    public static int IndexOf(TemperatureUnit unit)
    {
        for (var i = 0; i < Choices.Count; i++)
        {
            if (Choices[i].Unit == unit)
                return i;
        }
        return 0;
    }

    /// <summary>The unit at a combo index; no selection is the first choice.</summary>
    public static TemperatureUnit At(int index) => Choices[System.Math.Clamp(index, 0, Choices.Count - 1)].Unit;

    /// <summary>"°C" or "°F".</summary>
    public static string Symbol(TemperatureUnit unit) => unit == TemperatureUnit.Fahrenheit ? "°F" : "°C";

    /// <summary>A rise in degrees Celsius, in <paramref name="unit"/>.</summary>
    public static double FromCelsius(double rise, TemperatureUnit unit) =>
        unit == TemperatureUnit.Fahrenheit ? rise * FahrenheitPerCelsius : rise;

    /// <summary>A rise entered in <paramref name="unit"/>, in degrees Celsius.</summary>
    public static double ToCelsius(double rise, TemperatureUnit unit) =>
        unit == TemperatureUnit.Fahrenheit ? rise / FahrenheitPerCelsius : rise;

    /// <summary>A rise in degrees Celsius as text in <paramref name="unit"/>, such as "90 °F".</summary>
    public static string Format(double rise, TemperatureUnit unit, string format = "0") =>
        FromCelsius(rise, unit).ToString(format, CultureInfo.CurrentCulture) + " " + Symbol(unit);
}
