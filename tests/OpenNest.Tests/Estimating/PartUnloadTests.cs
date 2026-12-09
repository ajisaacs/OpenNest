using OpenNest.Estimating;

namespace OpenNest.Tests.Estimating;

/// <summary>Picking how a part is unloaded from made-up weight and length limits.</summary>
public class PartUnloadTests
{
    private static readonly UnloadLimits Limits = new() { TwoPeoplePounds = 50, CranePounds = 150, FlimsyRatio = 400 };

    [Theory]
    [InlineData(10, 20, UnloadHandling.OnePerson)]
    [InlineData(50, 20, UnloadHandling.OnePerson)] // at the limit is not above it
    [InlineData(60, 20, UnloadHandling.TwoPeople)]
    [InlineData(200, 20, UnloadHandling.Crane)]
    [InlineData(10, 120, UnloadHandling.TwoPeople)] // 120 / 0.25 = 480: long and flimsy, though light
    [InlineData(200, 120, UnloadHandling.Crane)] // heavy wins over flimsy
    public void WeightAndLengthPickTheClass(double pounds, double longSide, UnloadHandling expected)
    {
        var unload = PartUnload.Classify(pounds, longSide, thickness: 0.25, Limits);

        Assert.Equal(expected, unload.Handling);
        Assert.False(unload.Overridden);
        Assert.Equal(pounds, unload.Pounds);
        Assert.Equal(longSide / 0.25, unload.LengthRatio!.Value, 9);
    }

    [Fact]
    public void FlimsyIsJudgedAgainstTheThickness()
    {
        // 96 in is flimsy in 0.12 in sheet (800) but not in 0.5 in plate (192).
        Assert.Equal(UnloadHandling.TwoPeople, PartUnload.Classify(5, 96, 0.12, Limits).Handling);
        Assert.Equal(UnloadHandling.OnePerson, PartUnload.Classify(5, 96, 0.5, Limits).Handling);
    }

    [Fact]
    public void LimitsOfZeroAreOff()
    {
        var off = new UnloadLimits();

        Assert.Equal(UnloadHandling.OnePerson, PartUnload.Classify(5000, 500, 0.05, off).Handling);
    }

    [Fact]
    public void AnUnknownWeightMeetsNoWeightLimit()
    {
        var unload = PartUnload.Classify(null, 20, 0.25, Limits);

        Assert.Equal(UnloadHandling.OnePerson, unload.Handling);
        Assert.Null(unload.Pounds);
        Assert.Equal(UnloadHandling.TwoPeople, PartUnload.Classify(null, 120, 0.25, Limits).Handling);
    }

    [Fact]
    public void TheDrawingsOwnChoiceWins()
    {
        var light = PartUnload.Classify(1, 5, 0.25, Limits, UnloadHandling.Crane);
        var heavy = PartUnload.Classify(500, 5, 0.25, Limits, UnloadHandling.OnePerson);

        Assert.Equal(UnloadHandling.Crane, light.Handling);
        Assert.True(light.Overridden);
        Assert.Equal(UnloadHandling.OnePerson, heavy.Handling);
        Assert.Equal(500, heavy.Pounds);
    }

    [Fact]
    public void NoThicknessGivesNoRatio()
    {
        var unload = PartUnload.Classify(5, 120, 0, Limits);

        Assert.Null(unload.LengthRatio);
        Assert.Equal(UnloadHandling.OnePerson, unload.Handling);
    }

    [Theory]
    [InlineData(UnloadHandling.OnePerson, "onePerson")]
    [InlineData(UnloadHandling.TwoPeople, "twoPeople")]
    [InlineData(UnloadHandling.Crane, "crane")]
    public void NamesRoundTrip(UnloadHandling handling, string name)
    {
        Assert.Equal(name, UnloadHandlingNames.Format(handling));
        Assert.Equal(handling, UnloadHandlingNames.Parse(name));
        Assert.Equal(handling, UnloadHandlingNames.Parse(name.ToUpperInvariant()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("forklift")]
    public void UnknownNamesReadAsNone(string? name) => Assert.Null(UnloadHandlingNames.Parse(name!));
}
