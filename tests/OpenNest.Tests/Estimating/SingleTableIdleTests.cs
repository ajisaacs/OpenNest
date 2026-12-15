using OpenNest.Estimating;

namespace OpenNest.Tests.Estimating;

/// <summary>Machine idle on a single table with no pallet changer, from made-up sheet times.</summary>
public class SingleTableIdleTests
{
    private static PalletSheet Sheet(double cutMinutes, double load, double unload) =>
        new(TimeSpan.FromMinutes(cutMinutes), load, unload);

    [Fact]
    public void EveryHandlingMinuteIsIdle_EvenBehindALongCut()
    {
        var idle = SingleTableIdle.For([Sheet(10, 2, 3), Sheet(10, 4, 1), Sheet(10, 2, 3)]);

        Assert.Equal([new(2, 3), new(4, 1), new(2, 3)], idle);
    }

    [Fact]
    public void AnUntimedSheetsIdleIsExact()
    {
        var idle = SingleTableIdle.For([Sheet(10, 2, 3), new PalletSheet(null, 2, 3)]);

        Assert.Equal(new PalletSheetIdle(2, 3), idle[1]);
        Assert.All(idle, sheet => Assert.False(sheet.Approximate));
    }

    [Fact]
    public void NegativeHandlingIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SingleTableIdle.For([Sheet(1, 0, -1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => SingleTableIdle.For([Sheet(1, double.NaN, 0)]));
    }

    [Fact]
    public void TheTableTypePicksTheModel()
    {
        PalletSheet[] sheets = [Sheet(2, 2, 6), Sheet(2, 2, 6), Sheet(2, 2, 6)];

        Assert.Equal(PalletIdle.For(sheets), MachineIdle.For(MachineTableType.TwoPallet, sheets));
        Assert.Equal(PalletIdle.For(sheets), MachineIdle.For((MachineTableType)99, sheets));
        Assert.Equal(SingleTableIdle.For(sheets), MachineIdle.For(MachineTableType.SingleTable, sheets));
    }
}
