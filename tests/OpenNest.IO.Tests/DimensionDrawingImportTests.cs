using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using CSMath;
using CadLine = ACadSharp.Entities.Line;
using Line = OpenNest.Geometry.Line;
using Vector = OpenNest.Geometry.Vector;

namespace OpenNest.IO.Tests;

/// <summary>
/// What a file draws for its dimensions is read as drawn: a width dimension over a 10 long
/// line, with its line, an arrowhead and its value.
/// </summary>
public class DimensionDrawingImportTests
{
    private static (CadDocument Document, DimensionLinear Width) Drawing(
        params Entity[] drawn)
    {
        var block = new BlockRecord("*D1");
        foreach (var entity in drawn)
            block.Entities.Add(entity);
        var width = new DimensionLinear
        {
            FirstPoint = new XYZ(0, 0, 0),
            SecondPoint = new XYZ(10, 0, 0),
            DefinitionPoint = new XYZ(10, -1, 0),
            Block = block,
        };
        var document = new CadDocument();
        document.Entities.Add(new CadLine(new XYZ(0, 0, 0), new XYZ(10, 0, 0)));
        document.Entities.Add(width);
        return (document, width);
    }

    private static CadLine DimensionLine() => new(new XYZ(0, -1, 0), new XYZ(10, -1, 0));

    private static MText Value() => new()
    {
        Value = "10.00",
        InsertPoint = new XYZ(5, -1, 0),
        Height = 0.125,
    };

    private static void AssertPoint(double x, double y, Vector actual) =>
        Assert.Equal(0, actual.DistanceTo(new Vector(x, y)), 9);

    [Fact]
    public void ADimensionIsReadAsTheFileDrawsIt()
    {
        var arrow = new Solid
        {
            FirstCorner = new XYZ(0, -1, 0),
            SecondCorner = new XYZ(1, -1.5, 0),
            ThirdCorner = new XYZ(0, -2, 0),
            FourthCorner = new XYZ(1, -2.5, 0),
        };
        var (document, _) = Drawing(DimensionLine(), arrow, Value());

        var drawing = Assert.Single(DxfDimensionDrawings.Read(document));

        AssertPoint(0, 0, drawing.MeasuredPoint);
        var line = Assert.IsType<Line>(Assert.Single(drawing.Lines));
        AssertPoint(0, -1, line.StartPoint);
        AssertPoint(10, -1, line.EndPoint);
        Assert.Equal("10.00", Assert.IsType<MText>(Assert.Single(drawing.Texts)).Value);

        // Around the shape, not in the file's crossed order.
        var corners = Assert.Single(drawing.Fills);
        AssertPoint(0, -1, corners[0]);
        AssertPoint(1, -1.5, corners[1]);
        AssertPoint(1, -2.5, corners[2]);
        AssertPoint(0, -2, corners[3]);
    }

    [Fact]
    public void AnArrowheadBlockIsPlacedWhereItIsInserted()
    {
        var head = new BlockRecord("_OPEN");
        head.Entities.Add(new CadLine(new XYZ(0, 0, 0), new XYZ(1, 0.25, 0)));
        var arrow = new Insert(head)
        {
            InsertPoint = new XYZ(10, -1, 0),
            XScale = 2,
            YScale = 2,
            Rotation = System.Math.PI / 2,
        };
        var (document, _) = Drawing(arrow);

        var line = Assert.IsType<Line>(
            Assert.Single(Assert.Single(DxfDimensionDrawings.Read(document)).Lines));

        AssertPoint(10, -1, line.StartPoint);
        AssertPoint(9.5, 1, line.EndPoint);
    }

    [Fact]
    public void ACopiedDimensionIsMovedByItsInsertionPoint_LeavingTheFileAsRead()
    {
        var (document, width) = Drawing(DimensionLine(), Value());
        width.InsertionPoint = new XYZ(3, 7, 0);

        for (var read = 0; read < 2; read++)
        {
            var drawing = Assert.Single(DxfDimensionDrawings.Read(document));
            AssertPoint(3, 6, Assert.IsType<Line>(Assert.Single(drawing.Lines)).StartPoint);
            var text = Assert.IsType<MText>(Assert.Single(drawing.Texts));
            AssertPoint(8, 6, new Vector(text.InsertPoint.X, text.InsertPoint.Y));
        }
    }

    [Fact]
    public void WhatCadHidesIsNotDrawn()
    {
        var suppressed = DimensionLine();
        suppressed.IsInvisible = true;
        var onHiddenLayer = DimensionLine();
        onHiddenLayer.Layer = new Layer("HIDDEN") { IsOn = false };
        var (document, _) = Drawing(suppressed, onHiddenLayer, Value());

        var drawing = Assert.Single(DxfDimensionDrawings.Read(document));

        Assert.Empty(drawing.Lines);
        Assert.Single(drawing.Texts);
    }

    [Fact]
    public void ADimensionOnAHiddenLayerIsLeftOut_ButLayerZeroInItsBlockFollowsTheDimension()
    {
        var (document, width) = Drawing(DimensionLine());
        width.Layer = new Layer("NOTES");
        document.Layers["0"].IsOn = false;
        Assert.Single(Assert.Single(DxfDimensionDrawings.Read(document)).Lines);

        width.Layer.IsOn = false;
        Assert.Empty(DxfDimensionDrawings.Read(document));
    }

    [Fact]
    public void ADimensionWithNothingDrawn_AndAMissingDocument_ReadAsNone()
    {
        var (document, width) = Drawing(DimensionLine());
        width.Block = null;

        Assert.Empty(DxfDimensionDrawings.Read(document));
        Assert.Empty(DxfDimensionDrawings.Read(null));
    }
}
