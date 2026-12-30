using System.Buffers.Binary;
using System.Security.Cryptography;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Geometry;
using OpenNest.IO;
using AcadArc = ACadSharp.Entities.Arc;
using AcadColor = ACadSharp.Color;
using AcadEntity = ACadSharp.Entities.Entity;
using AcadLine = ACadSharp.Entities.Line;
using Arc = OpenNest.Geometry.Arc;

namespace OpenNest.Tests.IO;

/// <summary>
/// A 10 x 6 plate with one corner rounded to a 1 radius. CAD draws such a corner twice where a
/// chamfer runs around the edge: once for each face.
/// </summary>
public sealed class CadImporterRepeatedArcTests : IDisposable
{
    private static readonly double PlateArea = 60 - (1 - System.Math.PI / 4);

    private readonly string path =
        Path.Combine(Path.GetTempPath(), $"opennest-repeated-{Guid.NewGuid()}.dxf");

    public void Dispose() => File.Delete(path);

    [Fact]
    public void ACornerDrawnTwice_IsCutOnce_AndTheOutlineCloses()
    {
        var result = Import(Corner(), Corner());

        var view = Assert.Single(DrawingViews.Find(result.Entities, [new Vector(0, 0)]).Views);
        Assert.Equal(PlateArea, view.Area, 1);
        Assert.Equal(PlateArea, Build(result).Area, 3);
        Assert.Single(result.Entities.OfType<Arc>());
    }

    // The dimension check measures everything the file draws.
    [Fact]
    public void ACornerDrawnTwice_StaysInTheRawEntities() =>
        Assert.Equal(2, Import(Corner(), Corner()).RawEntities.OfType<Arc>().Count());

    [Theory]
    [InlineData(180, 270)] // across from it, as long
    [InlineData(0, 30)] // a piece at one end
    [InlineData(30, 60)] // a piece around the same middle
    public void ArcsThatOnlyShareTheirCircle_AreAllKept(double from, double to) =>
        Assert.Equal(3, Import(Corner(), ArcOf(4, 3, 1, 0, 90), ArcOf(4, 3, 1, from, to))
            .Entities.OfType<Arc>().Count());

    // It has the same middle and length.
    [Fact]
    public void AnArcOfAnotherCircle_IsKept() =>
        Assert.Equal(3, Import(Corner(), ArcOf(4, 3, 1, 0, 180), ArcOf(4, 2, 2, 45, 135))
            .Entities.OfType<Arc>().Count());

    [Fact]
    public void ACornerDrawnTwiceInABlock_IsCutOnce()
    {
        var block = new BlockRecord("PLATE");
        foreach (var entity in Plate(Corner(), Corner()))
            block.Entities.Add(entity);
        var document = new CadDocument();
        document.BlockRecords.Add(block);
        document.Entities.Add(new Insert(block));

        var part = Assert.Single(Import(document).BlockParts);

        Assert.Single(part.Entities.OfType<Arc>());
    }

    // The Colors filter can hide either.
    [Fact]
    public void ACornerDrawnInTwoColors_KeepsBoth()
    {
        var second = Corner();
        second.Color = new AcadColor(1);

        Assert.Equal(2, Import(Corner(), second).Entities.OfType<Arc>().Count());
    }

    // Ids key what a user hid or excluded, so none may move to another entity.
    [Fact]
    public void TheEntitiesKept_HaveTheIdsOfTheirPlacesInTheFile()
    {
        var result = Import(Corner(), Corner(), ArcOf(4, 3, 1, 0, 180));

        Assert.Equal(6, result.Entities.Count);
        Assert.Equal(IdAt(4), result.Entities[4].Id);
        Assert.Equal(IdAt(6), result.Entities[5].Id);
    }

    private Guid IdAt(int position)
    {
        var input = new byte[36];
        SHA256.HashData(File.ReadAllBytes(path)).CopyTo(input, 0);
        BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(32), position);
        var digest = SHA256.HashData(input);
        digest[7] = (byte)((digest[7] & 0x0F) | 0x80);
        digest[8] = (byte)((digest[8] & 0x3F) | 0x80);
        return new Guid(digest.AsSpan(0, 16));
    }

    private static Drawing Build(CadImportResult result) =>
        CadImporter.BuildDrawing(result, result.Entities, result.Bends, 1, "Acme", null);

    private static AcadArc Corner() => ArcOf(9, 5, 1, 0, 90);

    private static AcadArc ArcOf(double x, double y, double radius, double from, double to) => new()
    {
        Center = new XYZ(x, y, 0),
        Radius = radius,
        StartAngle = from * System.Math.PI / 180,
        EndAngle = to * System.Math.PI / 180,
    };

    private static IEnumerable<AcadEntity> Plate(params AcadArc[] arcs)
    {
        // Lines are joined from the first, so the outline gets back to its start by the corner.
        var sides = new[] { (9, 6, 0, 6), (0, 6, 0, 0), (0, 0, 10, 0), (10, 0, 10, 5) };
        return sides
            .Select(side => new AcadLine(
                new XYZ(side.Item1, side.Item2, 0), new XYZ(side.Item3, side.Item4, 0)))
            .Concat<AcadEntity>(arcs);
    }

    private CadImportResult Import(params AcadArc[] arcs)
    {
        var document = new CadDocument();
        foreach (var entity in Plate(arcs))
            document.Entities.Add(entity);
        return Import(document);
    }

    private CadImportResult Import(CadDocument document)
    {
        using (var stream = File.Create(path))
        using (var writer = new DxfWriter(stream, document, false))
            writer.Write();
        return CadImporter.Import(path);
    }
}
