using OpenNest.Engine.RectanglePacking;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.RectanglePacking;

public class RectFillTests
{
    private const double Eps = 1e-9;

    // 11.8 x 3.8 rectangles at 0.25 spacing on a 60 x 120 sheet whose work area starts above
    // the clamp rails (0.25 edge + 0.625 rail). Packed tight to the origin, the spiral leaves a
    // 3.55 wide center gap a 4.05 part cannot use while 2.8 of slack sits at the far edge;
    // moving the far blocks out by 0.5 fits one more part in the center.
    [Fact]
    public void FillBest_SpreadsTheSpiralWhenSlackFitsAnotherPartInTheCenter()
    {
        const double spacing = 0.25;
        var bin = new Bin { Location = new Vector(0.25, 0.875), Size = new Size(58.875 + spacing, 119.5 + spacing) };
        var item = new Item { Size = new Size(3.8 + spacing, 11.8 + spacing) };

        RectFill.FillBest(bin, item);

        Assert.Equal(135, bin.Items.Count);
        AssertInsideAndApart(bin);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(60)]
    [InlineData(130)]
    public void FillBest_SpiralHonorsMaxCount(int maxCount)
    {
        const double spacing = 0.25;
        var bin = new Bin { Location = new Vector(0.25, 0.875), Size = new Size(58.875 + spacing, 119.5 + spacing) };
        var item = new Item { Size = new Size(3.8 + spacing, 11.8 + spacing) };

        RectFill.FillBest(bin, item, maxCount);

        Assert.Equal(maxCount, bin.Items.Count);
        AssertInsideAndApart(bin);
    }

    // A 30.40 x 21.65 rectangle at 0.25 spacing on a 60 x 120 sheet with 0.25 edge spacing: two
    // blocks or an equal-block spiral hold 8; a pinwheel with unequal blocks holds 9 (four turned
    // and one upright along the bottom, three upright and one turned above).
    private static Bin PinwheelBin() =>
        new() { Location = new Vector(0.25, 0.25), Size = new Size(59.5 + 0.25, 119.5 + 0.25) };

    private static Item PinwheelItem() => new() { Size = new Size(21.65 + 0.25, 30.40 + 0.25) };

    [Fact]
    public void FillBest_UsesAPinwheelWithUnequalBlocksWhenItAddsParts()
    {
        var bin = PinwheelBin();

        RectFill.FillBest(bin, PinwheelItem());

        Assert.Equal(9, bin.Items.Count);
        Assert.Equal([4, 5], bin.Items.GroupBy(i => i.IsRotated).Select(g => g.Count()).Order());
        AssertInsideAndApart(bin);
    }

    [Fact]
    public void FillBest_PinwheelHonorsMaxCount()
    {
        var bin = PinwheelBin();
        RectFill.FillBest(bin, PinwheelItem(), maxCount: 9);
        Assert.Equal(9, bin.Items.Count);

        // Eight fit a two-block layout, so no pinwheel is needed.
        var capped = PinwheelBin();
        RectFill.FillBest(capped, PinwheelItem(), maxCount: 8);
        Assert.Equal(8, capped.Items.Count);
        AssertInsideAndApart(capped);
    }

    [Fact]
    public void FillUnequal_MustBeatTheCountInHand()
    {
        Assert.NotNull(FillSpiral.FillUnequal(PinwheelBin(), PinwheelItem(), int.MaxValue, 8));
        Assert.Null(FillSpiral.FillUnequal(PinwheelBin(), PinwheelItem(), int.MaxValue, 9));
        Assert.Null(FillSpiral.FillUnequal(PinwheelBin(), PinwheelItem(), 8, 8));
    }

    private static void AssertInsideAndApart(Bin bin)
    {
        foreach (var it in bin.Items)
            Assert.True(
                it.Left >= bin.Left - Eps && it.Bottom >= bin.Bottom - Eps
                    && it.Right <= bin.Right + Eps && it.Top <= bin.Top + Eps,
                $"item at ({it.Left},{it.Bottom})-({it.Right},{it.Top}) is outside the bin"
            );

        for (var i = 0; i < bin.Items.Count; i++)
            for (var j = i + 1; j < bin.Items.Count; j++)
            {
                var a = bin.Items[i];
                var b = bin.Items[j];
                var gapX = System.Math.Max(b.Left - a.Right, a.Left - b.Right);
                var gapY = System.Math.Max(b.Bottom - a.Top, a.Bottom - b.Top);
                Assert.True(System.Math.Max(gapX, gapY) >= -Eps, $"items {i} and {j} overlap");
            }
    }
}
