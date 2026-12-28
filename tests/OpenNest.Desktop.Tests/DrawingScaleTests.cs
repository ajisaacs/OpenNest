using OpenNest.Desktop;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Desktop.Tests;

public class DrawingScaleTests
{
    // A 10 x 4 plate with its width dimensioned once at each ratio.
    private static DimensionCheckResult Drawn(params double[] ratios)
    {
        List<Entity> plate =
            [new Line(0, 0, 10, 0), new Line(10, 0, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0)];
        return DimensionCheck.Run(
            ratios.Select(ratio => new SourceDimension
            {
                Kind = SourceDimensionKind.Linear,
                Second = new Vector(10, 0),
                Scale = ratio,
            }),
            plate);
    }

    [Fact]
    public void TheScaleTheDimensionsShow_IsOfferedFirst()
    {
        var choices = DrawingScale.Choices(Drawn(2), Units.Inches);

        Assert.Equal(2, choices.Count);
        Assert.Equal((2.0, false), (choices[0].Factor, choices[0].IsUnits));
        Assert.Contains("1:2", choices[0].Text);
        Assert.Equal((1 / 25.4, true), (choices[1].Factor, choices[1].IsUnits));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(1 / 25.4, true)]
    // Inches on the drawing, millimeters in its dimensions: converting makes the two agree.
    [InlineData(25.4, false)]
    public void FullSizeAndOtherUnits_OfferOnlyTheUnits(double ratio, bool keepsDimensions)
    {
        var choice = Assert.Single(DrawingScale.Choices(Drawn(ratio), Units.Millimeters));
        Assert.Equal((25.4, keepsDimensions), (choice.Factor, choice.IsUnits));
    }

    // Millimeters on an inch drawing at half size: 50.8 times is no size anyone wants.
    [Theory]
    [InlineData(50.8)]
    [InlineData(12.7)]
    public void AScaleMixedWithOtherUnits_IsNotOfferedAsFullSize(double ratio) =>
        Assert.True(Assert.Single(DrawingScale.Choices(Drawn(ratio), Units.Inches)).IsUnits);

    [Fact]
    public void AScaledDrawing_CanGoBackToTheSizeItIsDrawn()
    {
        var undo = DrawingScale.Choices(Drawn(1), Units.Inches, applied: 4)[0];

        Assert.Equal((0.25, false, true), (undo.Factor, undo.IsUnits, undo.IsUndo));
        Assert.Equal("scaled 4x", DrawingScale.AppliedText(4));
        Assert.Equal("Scaled 4x: drawing is 1:4", DrawingScale.AppliedNote(4, "1:4"));
        Assert.Equal("Scaled 4x", DrawingScale.AppliedNote(4, null));
        Assert.Null(DrawingScale.AppliedText(1));
        Assert.Equal("", DrawingScale.AppliedNote(1, null));
    }

    [Fact]
    public void OneDetailInOtherUnits_DoesNotSpeakForTheDrawing()
    {
        var choices = DrawingScale.Choices(Drawn(1, 1, 25.4), Units.Millimeters);
        Assert.True(Assert.Single(choices).IsUnits);
    }

    [Theory]
    [InlineData("2", 2)]
    [InlineData(" 0.5 ", 0.5)]
    [InlineData(".25", 0.25)]
    [InlineData("1/25.4", 1 / 25.4)]
    [InlineData("3 / 8", 0.375)]
    public void TryParse_ReadsDecimalsAndFractions(string text, double expected)
    {
        Assert.True(DrawingScale.TryParse(text, out var factor));
        Assert.Equal(expected, factor, 12);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-2")]
    [InlineData("1/0")]
    [InlineData("1/2/3")]
    [InlineData("1:2")]
    [InlineData("two")]
    [InlineData("1,5")]
    [InlineData("20000")]
    [InlineData("0.00001")]
    public void TryParse_RefusesTheRest(string text) =>
        Assert.False(DrawingScale.TryParse(text, out _));

    [Fact]
    public void SizeText_GivesTheNewSize()
    {
        var part = new Box(1, 1, 10, 4);
        Assert.Equal("New size: 8.000 x 20.000 in", DrawingScale.SizeText("New size", part, 2, Units.Inches));
        Assert.Equal("Size now: 4.0 x 10.0 mm", DrawingScale.SizeText("Size now", part, 1, Units.Millimeters));
    }
}
