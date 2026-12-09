using OpenNest.Estimating;

namespace OpenNest.Tests.Estimating;

/// <summary>Machine idle on a two-pallet table, from made-up sheet times.</summary>
public class PalletIdleTests
{
    private static PalletSheet Sheet(double cutMinutes, double load, double unload) =>
        new(TimeSpan.FromMinutes(cutMinutes), load, unload);

    [Fact]
    public void ACutLongerThanTheHandlingLeavesNoWait()
    {
        var idle = PalletIdle.For([Sheet(10, 2, 3), Sheet(10, 2, 3), Sheet(10, 2, 3)]);

        Assert.All(idle, sheet => Assert.Equal(new PalletSheetIdle(0, 0), sheet));
    }

    [Fact]
    public void TheWaitIsSplitOverTheUnloadAndTheLoadThatCausedIt()
    {
        // While sheet 1 cuts (2 min) sheet 0 unloads (6 min) and sheet 2 loads (2 min): 6 min wait.
        // While sheet 0 cuts (2 min) only sheet 1 loads (2 min): no wait.
        var idle = PalletIdle.For([Sheet(2, 2, 6), Sheet(2, 2, 6), Sheet(2, 2, 6)]);

        Assert.Equal(new PalletSheetIdle(0, 4.5), idle[0]);
        Assert.Equal(new PalletSheetIdle(0, 0), idle[1]);
        Assert.Equal(new PalletSheetIdle(1.5, 0), idle[2]);
    }

    [Fact]
    public void TheFirstLoadAndTheLastUnloadDoNotHoldUpTheMachine()
    {
        var idle = PalletIdle.For([Sheet(1, 30, 30)]);

        Assert.Equal(new PalletSheetIdle(0, 0), idle.Single());
    }

    [Fact]
    public void AnUnknownCutCountsAsZeroAndMarksItsNeighborsApproximate()
    {
        // While the untimed sheet 1 cuts, sheet 0 unloads (3 min) and sheet 2 loads (1 min): the
        // cut counts as zero, so the whole 4 min is wait, split 3 : 1. The pallet change after
        // sheet 0 (cut 10, load 2) is known and leaves no wait.
        var idle = PalletIdle.For([Sheet(10, 2, 3), new PalletSheet(null, 2, 3), Sheet(10, 1, 3)]);

        Assert.Equal(new PalletSheetIdle(0, 3, Approximate: true), idle[0]);
        Assert.Equal(new PalletSheetIdle(0, 0), idle[1]);
        Assert.Equal(new PalletSheetIdle(1, 0, Approximate: true), idle[2]);
    }

    [Fact]
    public void AnUnknownCutWithNoHandlingBesideItIsNotApproximate()
    {
        var idle = PalletIdle.For([Sheet(5, 0, 0), new PalletSheet(null, 0, 0), Sheet(5, 0, 0)]);

        Assert.All(idle, sheet => Assert.Equal(new PalletSheetIdle(0, 0), sheet));
    }

    [Fact]
    public void NegativeMinutesAreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PalletIdle.For([Sheet(1, -1, 0)]));
    }
}
