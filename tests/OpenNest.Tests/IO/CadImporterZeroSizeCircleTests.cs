using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Geometry;
using OpenNest.IO;
using AcadCircle = ACadSharp.Entities.Circle;
using Circle = OpenNest.Geometry.Circle;

namespace OpenNest.Tests.IO;

/// <summary>
/// Some CAD exports leave a circle of no size where a sketch had a point. Nobody can see it on the
/// drawing, and it would pierce the part.
/// </summary>
public sealed class CadImporterZeroSizeCircleTests : IDisposable
{
    private readonly string path =
        Path.Combine(Path.GetTempPath(), $"opennest-zero-{Guid.NewGuid()}.dxf");

    public void Dispose() => File.Delete(path);

    [Fact]
    public void ACircleOfNoSize_IsNotImported_AndTheSmallestHolesAre()
    {
        var document = new CadDocument();
        foreach (var radius in new[] { 1e-12, 0.001, 0.5 })
            document.Entities.Add(new AcadCircle { Center = new XYZ(radius, 2, 0), Radius = radius });
        var result = Import(document);

        Assert.Equal([0.001, 0.5], result.Entities.OfType<Circle>().Select(c => c.Radius).Order());
    }

    [Fact]
    public void ABlockHoldingOnlyOne_IsNotAPart()
    {
        var block = new BlockRecord("POINT");
        block.Entities.Add(new AcadCircle { Radius = 9e-6 });
        var document = new CadDocument();
        document.BlockRecords.Add(block);
        document.Entities.Add(new Insert(block));

        var result = Import(document);

        Assert.Empty(result.BlockParts);
        Assert.Empty(result.Warnings);
    }

    private CadImportResult Import(CadDocument document)
    {
        using (var stream = File.Create(path))
        using (var writer = new DxfWriter(stream, document, false))
            writer.Write();
        return CadImporter.Import(path);
    }
}
