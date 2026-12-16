using System.Globalization;
using OpenNest.IO.Bom;

namespace OpenNest.Tests.Bom;

public class BomThicknessTests
{
    [Theory]
    [InlineData("0.375", 0.375)]
    [InlineData(" .25 ", 0.25)]
    [InlineData("0.375\" (3/8)", 0.375)]
    [InlineData("0.06\" (16GA)", 0.06)]
    [InlineData("0.375\"", 0.375)]
    [InlineData("0.5 in", 0.5)]
    [InlineData("6 mm", 6)]
    [InlineData("6mm", 6)]
    [InlineData("3/8", 0.375)]
    [InlineData("3/8\"", 0.375)]
    [InlineData("1 1/2", 1.5)]
    [InlineData("1-1/2 in", 1.5)]
    public void Accepts(string text, double expected)
    {
        Assert.True(BomThickness.TryParse(text, out var thickness));
        Assert.Equal(expected, thickness, precision: 9);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not set")]
    [InlineData("16GA")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-0.25")]
    [InlineData("3/0")]
    [InlineData("0/8")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1,5 (x)")]
    [InlineData("0.25 0.5")]
    public void Refuses(string? text)
    {
        Assert.False(BomThickness.TryParse(text!, out var thickness));
        Assert.Equal(0, thickness);
    }

    [Fact]
    public void ReadsAPlainNumberAsTheCurrentCultureWritesIt()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.True(BomThickness.TryParse("0,25", out var thickness));
            Assert.Equal(0.25, thickness);
            // With a unit too, and a point is still a decimal point, never thousands.
            Assert.True(BomThickness.TryParse("1,5 mm", out thickness));
            Assert.Equal(1.5, thickness);
            Assert.True(BomThickness.TryParse("0.375\" (3/8)", out thickness));
            Assert.Equal(0.375, thickness);
            Assert.True(BomThickness.TryParse("0.375", out thickness));
            Assert.Equal(0.375, thickness);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
