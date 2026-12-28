using System.Buffers.Binary;
using System.Security.Cryptography;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Geometry;
using CadCircle = ACadSharp.Entities.Circle;
using CadLine = ACadSharp.Entities.Line;
using Entity = OpenNest.Geometry.Entity;
using Layer = ACadSharp.Tables.Layer;

namespace OpenNest.IO.Tests;

/// <summary>
/// A drawing whose part is a block insert: model space holds a center line, and the made-up
/// block <c>PLATE</c> holds a 10 x 4 plate with a hole. Import leaves the block out of the
/// drawing and hands it over as a <see cref="BlockPart"/> placed where the insert puts it.
/// </summary>
public class BlockPartImportTests
{
    private const string PlateName = "PLATE";

    private static void AddRectangle(BlockRecord block, double x, double y, double w, double h)
    {
        var points = new[]
        {
            new XYZ(x, y, 0),
            new XYZ(x + w, y, 0),
            new XYZ(x + w, y + h, 0),
            new XYZ(x, y + h, 0),
        };
        for (var i = 0; i < points.Length; i++)
            block.Entities.Add(new CadLine(points[i], points[(i + 1) % points.Length]));
    }

    // The plate is drawn from (1, 1), which is also the block's base point.
    private static BlockRecord Plate(CadDocument doc, string name = PlateName)
    {
        var block = new BlockRecord(name);
        block.BlockEntity.BasePoint = new XYZ(1, 1, 0);
        AddRectangle(block, 1, 1, 10, 4);
        block.Entities.Add(new CadCircle { Center = new XYZ(3, 3, 0), Radius = 0.5 });
        doc.BlockRecords.Add(block);
        return block;
    }

    private static CadDocument Drawing(Action<CadDocument, BlockRecord> place)
    {
        var doc = new CadDocument();
        doc.ModelSpace.Entities.Add(new CadLine(new XYZ(0, 0, 0), new XYZ(40, 0, 0)));
        place(doc, Plate(doc));
        return doc;
    }

    private static Insert At(BlockRecord block, double x, double y) =>
        new(block) { InsertPoint = new XYZ(x, y, 0) };

    private static CadDocument PlateAt(double x, double y, Action<Insert> change = null) =>
        Drawing((doc, plate) =>
        {
            var insert = At(plate, x, y);
            doc.ModelSpace.Entities.Add(insert);
            change?.Invoke(insert);
        });

    private static CadImportResult Import(CadDocument doc) => Import(doc, out _);

    private static CadImportResult Import(CadDocument doc, out byte[] file)
    {
        var path = Path.Combine(Path.GetTempPath(), $"opennest-block-part-{Guid.NewGuid()}.dxf");
        try
        {
            DxfWriter.Write(path, doc, false);
            file = File.ReadAllBytes(path);
            return CadImporter.Import(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void AssertBounds(Box expected, IEnumerable<Entity> entities)
    {
        var bounds = entities.GetBoundingBox();
        Assert.Equal(expected.Left, bounds.Left, 9);
        Assert.Equal(expected.Bottom, bounds.Bottom, 9);
        Assert.Equal(expected.Width, bounds.Width, 9);
        Assert.Equal(expected.Length, bounds.Length, 9);
    }

    // The id import gives the entity at one position of a file, as CadImporter derives it.
    private static Guid IdAt(byte[] file, int position)
    {
        var input = new byte[36];
        SHA256.HashData(file).CopyTo(input, 0);
        BinaryPrimitives.WriteInt32LittleEndian(input.AsSpan(32), position);
        var digest = SHA256.HashData(input);
        digest[7] = (byte)((digest[7] & 0x0F) | 0x80);
        digest[8] = (byte)((digest[8] & 0x3F) | 0x80);
        return new Guid(digest.AsSpan(0, 16));
    }

    [Fact]
    public void Insert_IsLeftOutOfTheDrawing_AndHandedOverWhereItIsPlaced()
    {
        var result = Import(PlateAt(5, 3));

        Assert.IsType<OpenNest.Geometry.Line>(Assert.Single(result.Entities));
        var part = Assert.Single(result.BlockParts);
        Assert.Equal(PlateName, part.Name);
        Assert.Equal(5, part.Entities.Count);
        AssertBounds(new Box(5, 3, 10, 4), part.Entities);
        var hole = Assert.Single(part.Entities.OfType<OpenNest.Geometry.Circle>());
        Assert.Equal(0, hole.Center.DistanceTo(new Vector(7, 5)), 9);
    }

    [Fact]
    public void DrawingWithNoOutlineOfItsOwn_SaysTheBlockWasLeftOut()
    {
        var result = Import(PlateAt(5, 3));

        Assert.Equal(
            "The drawing has no closed outline of its own; one block that could be the part "
                + "was left out. Pick it on the Drawing tab of the CAD Converter.",
            Assert.Single(result.Warnings));
    }

    [Fact]
    public void DrawingWithNoOutlineOfItsOwn_CountsTheBlocksLeftOut()
    {
        var doc = Drawing((d, plate) =>
        {
            d.ModelSpace.Entities.Add(At(plate, 5, 3));
            d.ModelSpace.Entities.Add(At(plate, 5, 13));
        });

        Assert.Equal(
            "The drawing has no closed outline of its own; 2 blocks that could be the part "
                + "were left out. Pick one on the Drawing tab of the CAD Converter.",
            Assert.Single(Import(doc).Warnings));
    }

    [Fact]
    public void DrawingWithAnOutlineOfItsOwn_SaysNothingOfItsBlocks()
    {
        // A flat pattern with a symbol kept in a block.
        var doc = PlateAt(5, 3);
        AddRectangle(doc.ModelSpace, 20, 10, 6, 4);

        var result = Import(doc);

        Assert.Single(result.BlockParts);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void BlockIds_FollowTheDrawingsOwn()
    {
        var result = Import(PlateAt(5, 3), out var file);

        Assert.Equal(IdAt(file, 0), result.Entities[0].Id);
        var block = result.BlockParts[0].Entities;
        Assert.Equal(
            Enumerable.Range(1, block.Count).Select(position => IdAt(file, position)),
            block.Select(entity => entity.Id));
    }

    [Fact]
    public void SecondInsert_IsNumberedAfterTheFirst()
    {
        var doc = Drawing((d, plate) =>
        {
            d.ModelSpace.Entities.Add(At(plate, 5, 3));
            d.ModelSpace.Entities.Add(At(plate, 5, 13));
        });

        var result = Import(doc, out var file);

        Assert.Equal(2, result.BlockParts.Count);
        AssertBounds(new Box(5, 3, 10, 4), result.BlockParts[0].Entities);
        AssertBounds(new Box(5, 13, 10, 4), result.BlockParts[1].Entities);
        Assert.Equal(IdAt(file, 6), result.BlockParts[1].Entities[0].Id);
        Assert.Empty(result.BlockParts[0].Entities.Intersect(result.BlockParts[1].Entities));
    }

    [Fact]
    public void ScaledAndTurnedInsert_IsPlacedAsDrawn()
    {
        var result = Import(PlateAt(30, 10, insert =>
        {
            insert.XScale = 2;
            insert.YScale = 2;
            insert.Rotation = System.Math.PI / 2;
        }));

        var part = Assert.Single(result.BlockParts);
        AssertBounds(new Box(22, 10, 8, 20), part.Entities);
        var hole = Assert.Single(part.Entities.OfType<OpenNest.Geometry.Circle>());
        Assert.Equal(1, hole.Radius, 9);
        Assert.Equal(0, hole.Center.DistanceTo(new Vector(26, 14)), 9);
    }

    [Fact]
    public void TurnedInsert_IsPlacedFromItsBasePoint_ArcsIncluded()
    {
        // A half disc 4 wide, its base point off both axes by different amounts.
        var doc = new CadDocument();
        var tab = new BlockRecord("TAB");
        tab.BlockEntity.BasePoint = new XYZ(1, 3, 0);
        tab.Entities.Add(new CadLine(new XYZ(0, 0, 0), new XYZ(4, 0, 0)));
        tab.Entities.Add(new ACadSharp.Entities.Arc
        {
            Center = new XYZ(2, 0, 0),
            Radius = 2,
            StartAngle = 0,
            EndAngle = System.Math.PI,
        });
        doc.BlockRecords.Add(tab);
        doc.ModelSpace.Entities.Add(
            new Insert(tab) { InsertPoint = new XYZ(10, 20, 0), Rotation = System.Math.PI / 2 });

        var part = Assert.Single(Import(doc).BlockParts);

        AssertBounds(new Box(11, 19, 2, 4), part.Entities);
        var arc = Assert.Single(part.Entities.OfType<OpenNest.Geometry.Arc>());
        Assert.Equal(0, arc.MidPoint().DistanceTo(new Vector(11, 21)), 9);
    }

    [Fact]
    public void HoleDrawnAsTwoHalves_IsOneCircle_AsInTheDrawingItself()
    {
        var doc = Drawing((d, plate) =>
        {
            plate.Entities.Add(HalfCircle(0, System.Math.PI));
            plate.Entities.Add(HalfCircle(System.Math.PI, 2 * System.Math.PI));
            d.ModelSpace.Entities.Add(At(plate, 5, 3));
        });

        var part = Assert.Single(Import(doc).BlockParts);

        Assert.Empty(part.Entities.OfType<OpenNest.Geometry.Arc>());
        Assert.Equal(2, part.Entities.OfType<OpenNest.Geometry.Circle>().Count());
    }

    private static ACadSharp.Entities.Arc HalfCircle(double start, double end) =>
        new() { Center = new XYZ(8, 3, 0), Radius = 0.5, StartAngle = start, EndAngle = end };

    [Fact]
    public void ArcTracedOverAnEdgeOfABlock_IsLeftOutOfIt()
    {
        var result = Import(Drawing((doc, plate) =>
        {
            var center = new LineType("CENTERX2");
            doc.LineTypes.Add(center);
            var traced = HalfCircle(0, System.Math.PI);
            traced.LineType = center;
            plate.Entities.Add(HalfCircle(0, System.Math.PI));
            plate.Entities.Add(traced);
            doc.ModelSpace.Entities.Add(At(plate, 5, 3));
        }));

        var part = Assert.Single(result.BlockParts);
        Assert.Single(part.Entities.OfType<OpenNest.Geometry.Arc>());
    }

    [Fact]
    public void PlateOnLayerZero_InsertedOnAMarkLayer_IsAMark_NotAPart()
    {
        var result = Import(PlateAt(5, 3, insert => insert.Layer = new Layer("ETCH")));

        Assert.Empty(result.BlockParts);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void PlateOnLayerZero_TakesItsInsertsLayer()
    {
        var result = Import(PlateAt(5, 3, insert => insert.Layer = new Layer("PARTS")));

        var part = Assert.Single(result.BlockParts);
        Assert.All(part.Entities, entity => Assert.Equal("PARTS", entity.Layer.Name));
    }

    [Fact]
    public void BlockOutlinedOnAMarkLayer_IsNotAPart()
    {
        var doc = new CadDocument();
        doc.ModelSpace.Entities.Add(new CadLine(new XYZ(0, 0, 0), new XYZ(40, 0, 0)));
        var logo = new BlockRecord("LOGO");
        AddRectangle(logo, 0, 0, 10, 4);
        var engrave = new Layer("ENGRAVE");
        foreach (var entity in logo.Entities)
            entity.Layer = engrave;
        doc.BlockRecords.Add(logo);
        doc.ModelSpace.Entities.Add(At(logo, 5, 3));

        var result = Import(doc);

        Assert.Empty(result.BlockParts);
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData(double.NaN, 1)]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(5, 1e308)]
    public void InsertPlacedNowhere_IsNotAPart(double x, double scale)
    {
        var result = Import(PlateAt(x, 3, insert =>
        {
            insert.XScale = scale;
            insert.YScale = scale;
        }));

        Assert.Empty(result.BlockParts);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void InsertTurnedByNoNumber_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert => insert.Rotation = double.NaN)).BlockParts);

    [Fact]
    public void StretchedInsert_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert => insert.XScale = 2)).BlockParts);

    [Fact]
    public void MirroredInsert_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert => insert.XScale = -1)).BlockParts);

    [Fact]
    public void InsertTurnedOver_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert =>
        {
            insert.XScale = -1;
            insert.YScale = -1;
        })).BlockParts);

    [Fact]
    public void TiltedInsert_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert => insert.Normal = new XYZ(0, 0, -1))).BlockParts);

    [Fact]
    public void ArrayedInsert_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert =>
        {
            insert.ColumnCount = 3;
            insert.ColumnSpacing = 20;
        })).BlockParts);

    [Fact]
    public void InsertOnALayerTurnedOff_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert =>
            insert.Layer = new Layer("Hidden") { IsOn = false })).BlockParts);

    [Fact]
    public void InsertOnAFrozenLayer_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert =>
            insert.Layer = new Layer("Frozen") { Flags = LayerFlags.Frozen })).BlockParts);

    [Fact]
    public void InvisibleInsert_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert => insert.IsInvisible = true)).BlockParts);

    [Fact]
    public void InsertWithAnAttribute_IsNotAPart() =>
        Assert.Empty(Import(PlateAt(5, 3, insert =>
            insert.Attributes.Add(new AttributeEntity { Tag = "ITEM", Value = "7" }))).BlockParts);

    [Fact]
    public void BlockWithText_IsNotAPart()
    {
        var doc = Drawing((d, plate) =>
        {
            plate.Entities.Add(new TextEntity { Value = "DETAIL A", Height = 0.2 });
            d.ModelSpace.Entities.Add(At(plate, 5, 3));
        });

        Assert.Empty(Import(doc).BlockParts);
    }

    [Fact]
    public void BlockHoldingAnInsert_IsNotAPart_AndIsNotFollowed()
    {
        var doc = Drawing((d, plate) =>
        {
            var sheet = new BlockRecord("SHEET");
            AddRectangle(sheet, 0, 0, 34, 22);
            sheet.Entities.Add(At(plate, 5, 3));
            d.BlockRecords.Add(sheet);
            d.ModelSpace.Entities.Add(new Insert(sheet));
        });

        Assert.Empty(Import(doc).BlockParts);
    }

    [Fact]
    public void BlockWithNoClosedOutline_IsNotAPart()
    {
        var doc = new CadDocument();
        doc.ModelSpace.Entities.Add(new CadLine(new XYZ(0, 0, 0), new XYZ(40, 0, 0)));
        var mark = new BlockRecord("MARK");
        mark.Entities.Add(new CadLine(new XYZ(-1, 0, 0), new XYZ(1, 0, 0)));
        mark.Entities.Add(new CadLine(new XYZ(0, -1, 0), new XYZ(0, 1, 0)));
        doc.BlockRecords.Add(mark);
        doc.ModelSpace.Entities.Add(At(mark, 5, 3));

        Assert.Empty(Import(doc).BlockParts);
    }

    [Fact]
    public void DrawingWithoutInserts_HasNoBlockParts()
    {
        var doc = new CadDocument();
        Plate(doc);
        AddRectangle(doc.ModelSpace, 0, 0, 10, 4);

        var result = Import(doc);

        Assert.Empty(result.BlockParts);
        Assert.Equal(4, result.Entities.Count);
    }
}
