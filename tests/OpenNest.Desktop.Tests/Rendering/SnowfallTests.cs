using System.Drawing;
using OpenNest.Desktop.Rendering;

namespace OpenNest.Desktop.Tests.Rendering;

public class SnowfallTests
{
    private static readonly System.Drawing.Size View = new(1000, 600);

    [Fact]
    public void FlakesDriftDownSlowly()
    {
        var before = Snowfall.At(10, View).ToList();
        var after = Snowfall.At(10.5, View).ToList();

        Assert.Equal(before.Count, after.Count);
        var falls = before.Zip(after, (a, b) => b.Y - a.Y).Where(fall => fall > 0).ToList();
        Assert.True(falls.Count > before.Count * 0.9, "only flakes wrapping to the top move up");
        Assert.All(falls, fall => Assert.InRange(fall, 5, 20));
    }

    [Fact]
    public void FlakesWrapOnlyOutOfView()
    {
        for (var seconds = 0.0; seconds < 60; seconds += 0.05)
        {
            var steps = Snowfall.At(seconds, View).Zip(Snowfall.At(seconds + 0.05, View));
            foreach (var (from, to) in steps.Where(step => step.Second.Y < step.First.Y))
            {
                Assert.True(from.Bounds.Top > View.Height - 5, "leaves at the bottom");
                Assert.True(to.Bounds.Bottom < 5, "returns at the top");
            }
        }
    }

    [Fact]
    public void AnEmptyViewHasNoSnow() =>
        Assert.Empty(Snowfall.At(1, System.Drawing.Size.Empty));
}
