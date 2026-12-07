using OpenNest.Geometry;
using static OpenNest.IO.Tests.NestArchiveJson;

namespace OpenNest.IO.Tests;

public class PostedLayoutPersistenceTests
{
    [Fact]
    public void PostedLayout_SurvivesASaveAndReload()
    {
        var nest = new Nest("posted");
        var drawing = TestDrawings.Square();
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        plate.PostedLayout = CNC.CuttingPlanning.CuttingPlanStamp.FingerprintOf(plate);

        var read = Assert.Single(new NestReader(new MemoryStream(ArchiveBytes(nest))).Read().Plates);

        Assert.Equal(plate.PostedLayout, read.PostedLayout);
        Assert.True(read.IsPosted);
    }

    [Fact]
    public void NeverPosted_WritesNoField()
    {
        var nest = new Nest("not posted");
        var drawing = TestDrawings.Square();
        nest.Drawings.Add(drawing);
        nest.CreatePlate().Parts.Add(new Part(drawing, new Vector(1, 1)));

        using var zip = Write(nest);
        var json = NestJson(zip).ToJsonString();

        Assert.DoesNotContain("postedLayout", json, StringComparison.OrdinalIgnoreCase);
        Assert.Null(Assert.Single(new NestReader(zip).Read().Plates).PostedLayout);
    }
}
