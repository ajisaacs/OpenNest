using OpenNest.Bending;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Reporting;

namespace OpenNest.Tests.IO;

/// <summary>That a part is cut bottom side up follows the drawing wherever it goes.</summary>
public class FlippedDrawingTests
{
    private static Drawing Built(bool flipped)
    {
        List<Entity> entities =
        [
            new Line(1, 2, 11, 2), new Line(11, 2, 11, 7), new Line(11, 7, 1, 7), new Line(1, 7, 1, 2),
        ];
        var result = new CadImportResult { Entities = entities, Name = "part" };
        var drawing = CadImporter.BuildDrawing(result, entities, new List<Bend>(), 1, null, null);
        drawing.IsFlipped = flipped;
        return drawing;
    }

    private static (Drawing Drawing, string Json) RoundTrip(Drawing drawing)
    {
        var nest = new Nest();
        nest.Drawings.Add(drawing);
        using var stream = new MemoryStream();
        new NestWriter(nest).Write(stream);
        stream.Position = 0;
        string json;
        using (var zip = new System.IO.Compression.ZipArchive(
            stream, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true))
        using (var reader = new StreamReader(zip.GetEntry("nest.json")!.Open()))
            json = reader.ReadToEnd();
        stream.Position = 0;
        return (new NestReader(stream).Read().Drawings.Single(), json);
    }

    [Fact]
    public void Flipped_SurvivesANestRoundTrip_AndIsOmittedOtherwise()
    {
        Assert.True(RoundTrip(Built(true)).Drawing.IsFlipped);

        var (plain, json) = RoundTrip(Built(false));
        Assert.False(plain.IsFlipped);
        Assert.DoesNotContain("flipped", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ApplyEdit_TakesTheEditedState(bool before, bool after)
    {
        var drawing = Built(before);
        CadImporter.ApplyEdit(drawing, Built(after));
        Assert.Equal(after, drawing.IsFlipped);
    }

    [Fact]
    public void ApplyEdit_TakesMovedCutPins_AndKeepsTheDrawingsOwnOtherwise()
    {
        static ContourCutPin Pin(double x) =>
            new(new Vector(x, 2), new LineLeadIn { Length = 0.25 }, new NoLeadOut());
        var drawing = Built(false);
        drawing.CutPins = [Pin(3)];

        CadImporter.ApplyEdit(drawing, Built(false));
        Assert.Equal(3, Assert.Single(drawing.CutPins).Point.X);

        CadImporter.ApplyEdit(drawing, Built(true), [Pin(9)]);
        Assert.Equal(9, Assert.Single(drawing.CutPins).Point.X);
        // Its pinned contour went to another drawing.
        CadImporter.ApplyEdit(drawing, Built(true), []);
        Assert.Empty(drawing.CutPins);
    }

    [Fact]
    public void SplitPieces_StayFlipped()
    {
        var pieces = DrawingSplitter.Split(
            Built(true), [new SplitLine(5, CutOffAxis.Vertical)], new SplitParameters());

        Assert.Equal(2, pieces.Count);
        Assert.All(pieces, piece => Assert.True(piece.IsFlipped));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PartPrintout_SaysWhichWayUpItIsCut(bool flipped)
    {
        var nest = new Nest();
        var drawing = Built(flipped);
        nest.Drawings.Add(drawing);

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [drawing], DateTimeOffset.UnixEpoch).Parts);
        Assert.Equal(flipped, part.Flipped);
    }
}
