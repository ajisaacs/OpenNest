using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using OpenNest.CNC.Reading;

namespace OpenNest.Tests.CNC.Reading;

/// <summary>
/// What a reader says when a pattern match runs out of time: enough to find the match without a
/// debugger.
/// </summary>
public class MatchTimeoutsTests
{
    private const string SlowPattern = "^(a+)+$";

    [Fact]
    public void Describe_NamesTheLimitTheTextThePatternAndTheMethodThatRanTheMatch()
    {
        var text = new string('a', 32) + "!";

        var timeout = Assert.Throws<RegexMatchTimeoutException>(() => MatchTooSlowly(text));

        Assert.Equal(
            $"it took longer than 0.05 s to match \"{text}\" against the pattern ^(a+)+$, "
                + "in OpenNest.Tests.CNC.Reading.MatchTimeoutsTests.MatchTooSlowly",
            MatchTimeouts.Describe(timeout));
    }

    [Fact]
    public void Describe_ShowsOnlyTheStartOfTheFirstLineOfALongText()
    {
        var text = new string('a', 60) + "!\nM30";

        var timeout = Assert.Throws<RegexMatchTimeoutException>(() => MatchTooSlowly(text));

        Assert.Contains(
            $"to match \"{new string('a', 40)}...\" against", MatchTimeouts.Describe(timeout));
    }

    [Fact]
    public void Describe_ShowsOnlyTheFirstLineOfATextOfSeveralLines()
    {
        var timeout = new RegexMatchTimeoutException(
            "G01X1.Y1.\r\nM30", "^G0", TimeSpan.FromSeconds(1));

        Assert.Contains("to match \"G01X1.Y1.\" against", MatchTimeouts.Describe(timeout));
    }

    [Fact]
    public void Describe_SaysSoWhenTheTimeoutWasNeverThrown()
    {
        var timeout = new RegexMatchTimeoutException("G01X1.Y1.", "^G0", TimeSpan.FromSeconds(1));

        Assert.Equal(
            "it took longer than 1 s to match \"G01X1.Y1.\" against the pattern ^G0, "
                + "in a method that left no trace",
            MatchTimeouts.Describe(timeout));
    }

    // Kept out of line so the timeout's stack names this method in a Release build too.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool MatchTooSlowly(string text) =>
        Regex.IsMatch(text, SlowPattern, RegexOptions.None, TimeSpan.FromMilliseconds(50));
}
