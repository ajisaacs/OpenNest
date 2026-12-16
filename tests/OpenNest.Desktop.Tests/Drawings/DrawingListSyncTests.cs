namespace OpenNest.Desktop.Tests.Drawings;

public class DrawingListSyncTests
{
    private static Drawing Square(string name) =>
        new(name, (CNC.Program)TestNests.OneSquare().Drawings.First().Program.Clone());

    [Fact]
    public void PartsOfOneDrawingShareIt()
    {
        var a = Square("a");

        Assert.Same(a, DrawingListSync.SharedDrawing(new[] { new Part(a), new Part(a) }));
    }

    [Fact]
    public void PartsOfTwoDrawingsShareNone()
    {
        var a = Square("a");
        var b = Square("b");

        Assert.Null(DrawingListSync.SharedDrawing(new[] { new Part(a), new Part(b), new Part(a) }));
    }

    [Fact]
    public void NoPartsShareNone()
    {
        Assert.Null(DrawingListSync.SharedDrawing(Array.Empty<Part>()));
    }

    [Fact]
    public void DrawingsWithTheSameNameAreStillTwoDrawings()
    {
        var first = Square("same");
        var second = Square("same");
        Assert.Equal(first, second);

        Assert.Null(DrawingListSync.SharedDrawing(new[] { new Part(first), new Part(second) }));
    }
}
