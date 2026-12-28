using OpenNest.Dimensions;

namespace OpenNest.Tests.Dimensions;

public class DimensionTextTests
{
    [Theory]
    [InlineData("\\A1;1.38", "1.38")]
    [InlineData("\\A1;11{\\H1.000000x;\\S5/8;}", "11 5/8")]
    [InlineData("\\A1;.375\\S+.010^-.004;", ".375 +.010 -.004")]
    [InlineData("2{\\H0.75x;\\S5/8;}{\\H0.375;\\S+1\\/8^-0;}", "2 5/8 +1/8 -0")]
    [InlineData("\\U+22050.220", "\u00D80.220")]
    [InlineData("90\\U+00B0", "90\u00B0")]
    [InlineData("%%c.89", "\u00D8.89")]
    [InlineData("{\\Fromanj.shx;5.00\\P(TYP.)}", "5.00\n(TYP.)")]
    [InlineData("4.13 SQ", "4.13 SQ")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Shown_ReadsAsTheDrawingDoes(string raw, string expected) =>
        Assert.Equal(expected, DimensionText.Shown(raw));

    [Theory]
    [InlineData("\\A1;1.38", 1.3779, true)]
    [InlineData("\\A1;1.38", 1.3651, false)]
    [InlineData("25.08 0.987", 0.9874, true)]
    [InlineData("\\A1;80 [3 1/8\"]", 80, true)]
    [InlineData("1'-2 9/16\"", 14.5838, true)]
    [InlineData("1'-2 9/16\"", 14.65, false)]
    [InlineData("R.13", 0.125, true)]
    [InlineData("%%c5.00 (2X)", 2.2, false)]
    [InlineData("3 PLCS 5.00", 3, false)]
    [InlineData("19.99\\PBEND LINE", 19.99, true)]
    [InlineData("TYP", 1, false)]
    [InlineData("", 1, false)]
    public void Draws_FindsTheMeasurementAmongTheNumbersDrawn(
        string raw, double measured, bool expected) =>
        Assert.Equal(expected, DimensionText.Draws(raw, measured));

    [Theory]
    [InlineData("2.50", 2.5, 0.01)]
    [InlineData(".786\"", 0.786, 0.001)]
    [InlineData("451", 451, 1)]
    [InlineData("2 1/2", 2.5, 1.0 / 64)]
    [InlineData("2-1/2\"", 2.5, 1.0 / 64)]
    [InlineData("1/4", 0.25, 1.0 / 64)]
    [InlineData("3/128", 3.0 / 128, 1.0 / 128)]
    [InlineData("14\\S9/16;", 14.5625, 1.0 / 64)]
    [InlineData("22-\\S5#16;\"", 22.3125, 1.0 / 64)]
    [InlineData("12'-6 1/2\"", 150.5, 1.0 / 64)]
    [InlineData("12'", 144, 1)]
    [InlineData("R3.18", 3.18, 0.01)]
    [InlineData("%%c.500", 0.5, 0.001)]
    [InlineData("2X R.25", 0.25, 0.01)]
    [InlineData("(2) 2.481", 2.481, 0.001)]
    [InlineData("88.000 TYP", 88, 0.001)]
    [InlineData("4.13 SQ", 4.13, 0.01)]
    [InlineData("3567.85 [140 1/2]", 3567.85, 0.01)]
    [InlineData("1.250 \u00B1.005", 1.25, 0.001)]
    [InlineData("6 EQ SPACES @ 8.5\"= 51.0\"", 51, 0.1)]
    [InlineData("\\A1;{\\fArial|b0;27.88}", 27.88, 0.01)]
    [InlineData("%%u2.50", 2.5, 0.01)]
    public void Parse_ReadsTheStatedValueAndItsLastPlace(string text, double value, double step)
    {
        var stated = DimensionText.Parse(text);

        Assert.NotNull(stated);
        Assert.Equal(value, stated.Value, 9);
        Assert.Equal(step, stated.Step, 12);
    }

    [Theory]
    [InlineData("M8X1.25 TAP")]
    [InlineData("3/8-16 UNC - 2B")]
    [InlineData("11 GA.")]
    [InlineData("(8)H%%c")]
    [InlineData("27.8x2")]
    [InlineData("16.50 TO")]
    [InlineData("36%%d")]
    [InlineData("SEE NOTE 4")]
    [InlineData("2.5 MAX")]
    [InlineData("3 MIN")]
    [InlineData("\uFF11\uFF12")]
    [InlineData("\u0662.\u0665")]
    [InlineData("\uFF12.5")]
    [InlineData("1/0")]
    [InlineData("")]
    public void Parse_RefusesTextThatIsNotOneValue(string text)
    {
        Assert.Null(DimensionText.Parse(text));
    }

    [Theory]
    [InlineData("180.00 NTS", true, false)]
    [InlineData("(180.00 NTS)", true, true)]
    [InlineData("12.5 NOT TO SCALE", true, false)]
    [InlineData("(29.500)", false, true)]
    [InlineData("11.25 REF", false, true)]
    [InlineData("11.25", false, false)]
    public void Parse_ReadsNotToScaleAndReferenceMarks(string text, bool notToScale, bool reference)
    {
        var stated = DimensionText.Parse(text);

        Assert.NotNull(stated);
        Assert.Equal(notToScale, stated.IsNotToScale);
        Assert.Equal(reference, stated.IsReference);
    }

    [Theory]
    [InlineData("58.0", 57.8, false)]
    [InlineData("58.0", 57.96, true)]
    [InlineData("451", 450.8, true)]
    [InlineData("451", 450.4, false)]
    [InlineData("2 1/2", 2.4375, false)]
    [InlineData("2 1/2", 2.4999, true)]
    [InlineData("2.546", 2.5, false)]
    public void Agrees_ComparesAtThePrecisionTyped(string text, double measured, bool agrees)
    {
        Assert.Equal(agrees, DimensionText.Parse(text).Agrees(measured));
    }

    [Fact]
    public void Clean_ShowsTheTextAsTheDrawingDoes()
    {
        Assert.Equal("14 9/16", DimensionText.Clean("\\A1;14\\S9/16;"));
        Assert.Equal("\u00D8.500 TYP", DimensionText.Clean("{%%C.500 TYP}"));
    }
}
