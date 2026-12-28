using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using CSMath;
using OpenNest.IO.Bending;

namespace OpenNest.Tests.Bending;

/// <summary>
/// Center lines on layer 0 of a 10 x 6 plate drawn solid on layer 0. One drawn over a cut edge
/// is a sketch line left on the outline, not a bend.
/// </summary>
public class SolidWorksBendDetectorTracedEdgeTests
{
    private readonly CadDocument document = new();
    private readonly LineType center = new("CENTERX2");

    public SolidWorksBendDetectorTracedEdgeTests()
    {
        AddLine(0, 0, 10, 0);
        AddLine(10, 0, 10, 6);
        AddLine(10, 6, 0, 6);
        AddLine(0, 6, 0, 0);
    }

    [Fact]
    public void CenterLinesOverTheOutline_AreNotBends()
    {
        AddLine(0, 0, 10, 0, center);
        AddLine(10, 6, 10, 0, center);

        Assert.Empty(Detect());
    }

    [Fact]
    public void CenterLineAcrossThePart_IsStillABend()
    {
        AddLine(0, 0, 10, 0, center);
        AddLine(0, 2, 10, 2, center);

        var bend = Assert.Single(Detect());
        Assert.Equal(2, bend.StartPoint.Y);
    }

    [Fact]
    public void EdgeDrawnInPieces_IsStillAnEdge()
    {
        AddLine(0, 8, 4, 8);
        AddLine(4, 8, 9.996, 8);
        AddLine(0, 8, 10, 8, center);

        Assert.Empty(Detect());
    }

    // Slits cut in from both sides leave the bend between them uncut.
    [Fact]
    public void BendBetweenSlitsOnItsLine_IsStillABend()
    {
        AddLine(0, 3, 1, 3);
        AddLine(9, 3, 10, 3);
        AddLine(0, 3, 10, 3, center);

        Assert.Single(Detect());
    }

    // The ends of a rolled cone are noted this way, and a note is what makes a bend sure.
    [Fact]
    public void NotedCenterLineOverAnEdge_IsStillABend()
    {
        AddLine(0, 0, 10, 0, center);
        document.Entities.Add(new MText
        {
            Value = "UP 90%%d R 0.125",
            InsertPoint = new XYZ(5, 0.1, 0),
            Height = 0.18,
        });

        Assert.Equal(90, Assert.Single(Detect()).Angle);
    }

    [Fact]
    public void LineOnAnotherLayerUnderABend_DoesNotHideIt()
    {
        AddLine(0, 2, 10, 2, layer: new Layer("MARKS"));
        AddLine(0, 2, 10, 2, center);

        Assert.Single(Detect());
    }

    [Fact]
    public void LineOnTheBendLayer_IsAlwaysABend()
    {
        AddLine(0, 0, 10, 0, center, new Layer("BEND"));

        Assert.Single(Detect());
    }

    private List<OpenNest.Bending.Bend> Detect() =>
        new SolidWorksBendDetector().DetectBends(document);

    private void AddLine(
        double x1, double y1, double x2, double y2, LineType? lineType = null, Layer? layer = null)
    {
        var line = new Line(new XYZ(x1, y1, 0), new XYZ(x2, y2, 0));
        if (lineType != null)
            line.LineType = lineType;
        if (layer != null)
            line.Layer = layer;
        document.Entities.Add(line);
    }
}
