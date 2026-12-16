using System.Globalization;
using OpenNest.IO.Bom;

namespace OpenNest.Tests.Bom;

public class BomPlateSizesTests
{
    [Theory]
    [InlineData("48 x 96", "48 x 96")]
    [InlineData("48x96, 60X120", "48 x 96, 60 x 120")]
    [InlineData(" 60.5 × 120 ; 48 x 96 ", "60.5 x 120, 48 x 96")]
    [InlineData("48x96, 48 x 96, 96x48", "48 x 96, 96 x 48")]
    public void TryParse_ReadsSizesInTheOrderWritten(string text, string expected)
    {
        Assert.True(BomPlateSizes.TryParse(text, out var sizes));
        Assert.Equal(expected, BomPlateSizes.Format(sizes));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("48")]
    [InlineData("48 by 96")]
    [InlineData("48 x 96 x 2")]
    [InlineData("0 x 96")]
    [InlineData("48 x -96")]
    [InlineData("48 x 96,")]
    [InlineData("48 x NaN")]
    public void TryParse_RefusesAnythingElse(string? text)
    {
        Assert.False(BomPlateSizes.TryParse(text!, out var sizes));
        Assert.Empty(sizes);
    }

    [Fact]
    public void WhereDecimalsTakeAComma_SizesAreSeparatedBySemicolons()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.True(BomPlateSizes.TryParse("1500 x 3000; 1250,5 x 2500", out var sizes));
            Assert.Equal(new[] { (1500.0, 3000.0), (1250.5, 2500.0) }, sizes.Select(s => (s.Width, s.Length)));
            Assert.Equal("1500 x 3000; 1250,5 x 2500", BomPlateSizes.Format(sizes));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
