using System.Globalization;

namespace OpenNest.Desktop.Tests;

public class TemperatureRiseTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 90)]
    [InlineData(100, 180)]
    public void FromCelsius_ARiseInFahrenheit_HasNoOffset(double celsius, double fahrenheit)
    {
        Assert.Equal(fahrenheit, TemperatureRise.FromCelsius(celsius, TemperatureUnit.Fahrenheit), 9);
        Assert.Equal(celsius, TemperatureRise.ToCelsius(fahrenheit, TemperatureUnit.Fahrenheit), 9);
    }

    [Fact]
    public void Celsius_IsUnchanged()
    {
        Assert.Equal(37.5, TemperatureRise.FromCelsius(37.5, TemperatureUnit.Celsius));
        Assert.Equal(37.5, TemperatureRise.ToCelsius(37.5, TemperatureUnit.Celsius));
    }

    [Fact]
    public void Format_ConvertsAndAddsTheSymbol()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal("90 °F", TemperatureRise.Format(50, TemperatureUnit.Fahrenheit));
            Assert.Equal("50 °C", TemperatureRise.Format(50, TemperatureUnit.Celsius));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("Fahrenheit", TemperatureUnit.Fahrenheit)]
    [InlineData("Celsius", TemperatureUnit.Celsius)]
    [InlineData("Kelvin", TemperatureUnit.Celsius)]
    [InlineData("7", TemperatureUnit.Celsius)]
    [InlineData(null, TemperatureUnit.Celsius)]
    public void Parse_AnUnknownName_IsCelsius(string? stored, TemperatureUnit unit)
    {
        Assert.Equal(unit, TemperatureRise.Parse(stored));
    }

    [Fact]
    public void Choices_RoundTripThroughTheComboIndex()
    {
        foreach (var (unit, _) in TemperatureRise.Choices)
            Assert.Equal(unit, TemperatureRise.At(TemperatureRise.IndexOf(unit)));
        Assert.Equal(TemperatureUnit.Celsius, TemperatureRise.At(-1));
    }
}
