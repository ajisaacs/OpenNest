using System;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Forms;

namespace OpenNest.Desktop.Tests.Forms;

public class CuttingPlanTextTests
{
    [Theory]
    [InlineData(0, "0s")]
    [InlineData(20, "20s")]
    [InlineData(65, "1m 05s")]
    [InlineData(3725, "62m 05s")]
    public void Elapsed_planning_time_is_shown_in_seconds_then_minutes(int seconds,
        string expected) =>
        Assert.Equal(expected, CuttingPlanText.FormatElapsed(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void The_running_headline_names_the_plate_only_when_several_are_planned()
    {
        var progress = new CuttingPlanProgress(0, 2, 7, CuttingPlanPhase.Reordering);

        Assert.Equal("Planning: finding a part order…", CuttingPlanText.Planning(progress, 1));
        Assert.Equal("Planning plate 7: finding a part order…",
            CuttingPlanText.Planning(progress, 2));
    }
}
