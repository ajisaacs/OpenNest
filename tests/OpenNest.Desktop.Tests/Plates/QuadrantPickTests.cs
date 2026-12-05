namespace OpenNest.Desktop.Tests.Plates;

public class QuadrantPickTests
{
    [Theory]
    [InlineData(150, 20, 1)]
    [InlineData(20, 20, 2)]
    [InlineData(20, 150, 3)]
    [InlineData(150, 150, 4)]
    public void At_NumbersTheQuadrantsAsOnAGraph(double x, double y, int expected) =>
        Assert.Equal(expected, QuadrantPick.At(x, y, 200, 200));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 1)]
    [InlineData(3, 3)]
    public void Normalize_KeepsOneToFour(int value, int expected) =>
        Assert.Equal(expected, QuadrantPick.Normalize(value));

    [Fact]
    public void Cell_IsTheQuadrantsQuarter()
    {
        Assert.Equal((100.0, 0.0, 100.0, 50.0), QuadrantPick.Cell(1, 200, 100));
        Assert.Equal((0.0, 0.0, 100.0, 50.0), QuadrantPick.Cell(2, 200, 100));
        Assert.Equal((0.0, 50.0, 100.0, 50.0), QuadrantPick.Cell(3, 200, 100));
        Assert.Equal((100.0, 50.0, 100.0, 50.0), QuadrantPick.Cell(4, 200, 100));
    }
}
