using OpenNest.Data;

namespace OpenNest.Tests.Data;

public class NestNamesTests
{
    [Theory]
    [InlineData(0, "N26-222")]
    [InlineData(1, "N26-223")]
    [InlineData(28, "N26-22Z")]
    [InlineData(29, "N26-232")]
    [InlineData(841, "N26-322")]
    [InlineData(24389, "N26-3222")]
    public void NamesUseTwoDigitYearAndPaddedBase29Sequence(int number, string expected)
    {
        Assert.Equal(expected, NestNames.Format(2026, number));
        Assert.True(NestNames.TryParse(expected, 2026, out var parsed));
        Assert.Equal(number, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("N25-223")]
    [InlineData("N26-23")]
    [InlineData("N26-2223")]
    [InlineData("N26-22B")]
    [InlineData("N26-22S")]
    [InlineData("n26-223")]
    [InlineData("N26-223 copy")]
    [InlineData("N26-ZZZZZZZZZ")]
    public void TryParse_RejectsOtherYearsAndNonCanonicalNames(string? name) =>
        Assert.False(NestNames.TryParse(name, 2026, out _));

    [Theory]
    [InlineData("N26-KKK", "N26-KKL")]
    [InlineData("N26-666", "N26-667")]
    [InlineData("N26-JEW", "N26-JEX")]
    [InlineData("N26-GAY", "N26-GAZ")]
    [InlineData("N26-3KKK", "N26-3KKL")]
    [InlineData("N26-KKK2", "N26-KKL2")]
    public void NextAllowed_StepsOverOffensiveCodes(string skipped, string expected)
    {
        // A nest that already has the name still parses, so the counters stay above it.
        Assert.True(NestNames.TryParse(skipped, 2026, out var number));

        Assert.Equal(expected, NestNames.Format(2026, NestNames.NextAllowed(number)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(122)]
    public void NextAllowed_KeepsOrdinaryNumbers(int number) =>
        Assert.Equal(number, NestNames.NextAllowed(number));
}
