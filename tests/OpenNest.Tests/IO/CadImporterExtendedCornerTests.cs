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
using AcadEntity = ACadSharp.Entities.Entity;
using AcadLayer = ACadSharp.Tables.Layer;
using AcadLine = ACadSharp.Entities.Line;
using Arc = OpenNest.Geometry.Arc;
using Line = OpenNest.Geometry.Line;

namespace OpenNest.Tests.IO;

/// <summary>
/// A 10 x 6 plate with one corner rounded to a 1 radius, its edges carried on from the arc to the
/// sharp corner at (10, 6), as CAD does to have a point to dimension from.
/// </summary>
public sealed class CadImporterExtendedCornerTests : IDisposable
{
    private const double RoundedOff = 1 - System.Math.PI / 4;

    private readonly string path =
        Path.Combine(Path.GetTempPath(), $"opennest-extended-{Guid.NewGuid()}.dxf");

    public void Dispose() => File.Delete(path);

    [Theory]
    [InlineData(null)] // joined to the edges
    [InlineData("NOTES")] // on their own
    public void AnExtendedCorner_IsCutRounded(string? layer) =>
        AssertRounded(Import([.. Plate(), Up(layer), Across(layer)]));

    [Fact]
    public void ACornerWithOneExtensionOnAnotherLayer_IsCutRounded() =>
        AssertRounded(Import([.. Plate(), Up(null), Across("NOTES")]));

    // The dimension check measures to the sharp corner.
    [Fact]
    public void TheExtensions_StayInTheRawEntities() =>
        Assert.Equal(7, Import([.. Plate(), Up(null), Across(null)]).RawEntities.Count);

    // A notch is rounded on the outside of the sharp corner's outline.
    [Fact]
    public void AnExtendedCornerOfANotch_IsCutRounded()
    {
        var result = Import(
            Line(0, 0, 10, 0), Line(10, 0, 10, 3), Line(10, 3, 8, 3), Line(7, 4, 7, 6),
            Line(7, 6, 0, 6), Line(0, 6, 0, 0), ArcOf(8, 4, 1, 180, 270),
            Line(8, 3, 7, 3), Line(7, 4, 7, 3));

        var view = Assert.Single(Views(result));
        Assert.Single(view.Outline.Entities.OfType<Arc>());
        Assert.Equal(51 + RoundedOff, view.Area, 2);
    }

    [Fact]
    public void AnExtendedCornerInABlock_IsCutRounded()
    {
        var block = new BlockRecord("PLATE");
        foreach (var entity in Plate().Concat([Up(null), Across("NOTES")]))
            block.Entities.Add(entity);
        var document = new CadDocument();
        document.BlockRecords.Add(block);
        document.Entities.Add(new Insert(block)
        {
            InsertPoint = new XYZ(20, 5, 0),
            Rotation = 0.3,
            XScale = 2,
            YScale = 2,
            ZScale = 2,
        });

        var part = Assert.Single(Import(document).BlockParts);

        Assert.Equal(5, part.Entities.Count);
        var view = Assert.Single(DrawingViews.Find(part.Entities, []).Views);
        Assert.Equal(4 * (60 - RoundedOff), view.Area, 1);
    }

    // The edges themselves end in the corner: nothing says the arc is the part's.
    [Fact]
    public void EdgesDrawnWholeToTheCorner_AreKept()
    {
        var result = Import(
            Line(0, 0, 10, 0), Line(10, 0, 10, 6), Line(10, 6, 0, 6), Line(0, 6, 0, 0), Corner());

        Assert.Equal(60, Assert.Single(Views(result)).Area, 3);
    }

    // The plate is sharp, its edges drawn in pieces, and the arc only shows something.
    [Fact]
    public void AnArcOnAnotherLayerThanTheEdges_RoundsNothing()
    {
        var arc = Corner();
        arc.Layer = new AcadLayer("REF");

        var result = Import([.. Plate()[..4], arc, Up(null), Across(null)]);

        var cut = result.Entities.Where(entity => entity.Layer.Name != "REF");
        Assert.Equal(60, Assert.Single(DrawingViews.Find(cut, []).Views).Area, 3);
    }

    [Fact]
    public void ALineOfNoSizeInTheCorner_DoesNotKeepItSharp()
    {
        var result = Import([.. Plate(), Up(null), Across(null), Line(10, 6, 10, 6)]);

        Assert.Equal(60 - RoundedOff, Assert.Single(Views(result)).Area, 2);
    }

    public static TheoryData<string, AcadEntity[]> LookAlikes => new()
    {
        { "only one extension", [Up(null)] },
        { "another line meets in the corner", [Up(null), Across(null), Line(10, 6, 12, 8)] },
        { "they do not meet", [Up(null), Line(9, 6, 9.9, 6)] },
        { "they leave the arc at an angle", [Line(10, 5, 9.9, 6), Line(9, 6, 9.9, 6)] },
    };

    [Theory]
    [MemberData(nameof(LookAlikes))]
    public void WhatOnlyLooksLikeExtensions_IsKept(string what, AcadEntity[] added)
    {
        var lines = Import([.. Plate(), .. added]).Entities.OfType<Line>();

        // Joined or not, the lines still cover what the file draws.
        Assert.True(
            added.OfType<AcadLine>().All(line => lines.Any(kept =>
                IsOn(kept, line.StartPoint) && IsOn(kept, line.EndPoint))),
            what);
    }

    // With no edge to carry on, the lines and the arc are a shape of their own.
    [Fact]
    public void ACornerPieceBetweenAnArcAndItsTangents_IsKept()
    {
        var result = Import(Corner(), Up(null), Across(null));

        Assert.Equal(RoundedOff, Assert.Single(Views(result)).Area, 2);
    }

    // A scallop, which the sharp corner would be cut out of.
    [Fact]
    public void AnArcThatIsNotTangentToTheEdges_IsNotARoundedCorner()
    {
        var result = Import(
            Line(0, 0, 10, 0), Line(10, 0, 10, 5), Line(9, 6, 0, 6), Line(0, 6, 0, 0),
            ArcOf(10, 6, 1, 180, 270), Up(null), Across(null));

        Assert.Equal(60, Views(result).Max(view => view.Area), 3);
    }

    // Ids key what a user hid or excluded, so none may move to another entity.
    [Fact]
    public void TheEntitiesKept_HaveTheIdsOfTheirPlacesInTheFile()
    {
        var result = Import([Across("NOTES"), Up("NOTES"), .. Plate()]);

        Assert.Equal(5, result.Entities.Count);
        Assert.Equal(
            [IdAt(2), IdAt(3), IdAt(4), IdAt(5), IdAt(6)], result.Entities.Select(e => e.Id));
    }

    private static void AssertRounded(CadImportResult result)
    {
        Assert.Equal(5, result.Entities.Count);
        Assert.Equal(60 - RoundedOff, Assert.Single(Views(result)).Area, 2);
        var drawing = CadImporter.BuildDrawing(
            result, result.Entities, result.Bends, 1, "Acme", null);
        Assert.Equal(60 - RoundedOff, drawing.Area, 3);
    }

    private static IReadOnlyList<DrawingView> Views(CadImportResult result) =>
        DrawingViews.Find(result.Entities, []).Views;

    private static bool IsOn(Line line, XYZ point)
    {
        var at = new Vector(point.X, point.Y);
        return line.ClosestPointTo(at).DistanceTo(at) < 0.0001;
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

    private static AcadEntity[] Plate() =>
    [
        Line(0, 0, 10, 0), Line(10, 0, 10, 5), Line(9, 6, 0, 6), Line(0, 6, 0, 0), Corner(),
    ];

    private static AcadLine Up(string? layer) => Line(10, 5, 10, 6, layer);

    private static AcadLine Across(string? layer) => Line(10, 6, 9, 6, layer);

    private static AcadArc Corner() => ArcOf(9, 5, 1, 0, 90);

    private static AcadLine Line(
        double x1, double y1, double x2, double y2, string? layer = null)
    {
        var line = new AcadLine(new XYZ(x1, y1, 0), new XYZ(x2, y2, 0));
        if (layer != null)
            line.Layer = new AcadLayer(layer);
        return line;
    }

    private static AcadArc ArcOf(double x, double y, double radius, double from, double to) => new()
    {
        Center = new XYZ(x, y, 0),
        Radius = radius,
        StartAngle = from * System.Math.PI / 180,
        EndAngle = to * System.Math.PI / 180,
    };

    private CadImportResult Import(params AcadEntity[] entities)
    {
        var document = new CadDocument();
        foreach (var entity in entities)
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
