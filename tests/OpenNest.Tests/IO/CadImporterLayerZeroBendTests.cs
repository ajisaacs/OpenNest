using System;
using System.IO;
using System.Linq;
using ACadSharp;
using ACadSharp.IO;
using CSMath;
using OpenNest.Bending;
using OpenNest.IO;
using Xunit;
using AcadLayer = ACadSharp.Tables.Layer;
using AcadLine = ACadSharp.Entities.Line;
using AcadLineType = ACadSharp.Tables.LineType;
using MText = ACadSharp.Entities.MText;

namespace OpenNest.Tests.IO;

/// <summary>
/// Exporters that put a whole flat on layer 0 mark bends only by a center linetype. Those lines
/// must import as bends alone, exactly as they do from the BEND layer, and never also as cut
/// geometry that would cut the part apart at its bends.
/// </summary>
public sealed class CadImporterLayerZeroBendTests : System.IDisposable
{
    private const double BendY = 4.0;

    private readonly string directory = Path.Combine(
        Path.GetTempPath(),
        "opennest-layer0-bend-" + System.Guid.NewGuid()
    );

    public CadImporterLayerZeroBendTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void Import_CenterLineOnLayerZero_IsABendAndNotCutGeometry()
    {
        var result = CadImporter.Import(WriteFlat("SYN-LAYER0", bendLayer: "0"));

        var bend = Assert.Single(result.Bends);
        Assert.Equal(BendDirection.Up, bend.Direction);
        Assert.Equal(0.125, bend.Radius);
        Assert.DoesNotContain(CutLines(result), line => OnBendLine(line));
    }

    [Fact]
    public void Import_CenterLineOnLayerZero_MatchesTheBendLayerImport()
    {
        var layerZero = CadImporter.Import(WriteFlat("SYN-LAYER0", bendLayer: "0"));
        var bendLayer = CadImporter.Import(WriteFlat("SYN-BENDLAYER", bendLayer: "BEND"));

        Assert.Equal(Describe(bendLayer), Describe(layerZero));
        Assert.Equal(
            bendLayer.Bends.Select(b => (b.StartPoint, b.EndPoint, b.Direction, b.Radius)),
            layerZero.Bends.Select(b => (b.StartPoint, b.EndPoint, b.Direction, b.Radius))
        );

        var expected = Build(bendLayer);
        var actual = Build(layerZero);
        Assert.Equal(expected.Area, actual.Area, 6);
        Assert.Equal(expected.Program.Length, actual.Program.Length);
    }

    // SolidWorks drawings name the linetype this way, and give the angle without a radius.
    [Theory]
    [InlineData("UP 90%%d R 0.125")]
    [InlineData("BEND UP  90%%d ")]
    public void Import_SldCenterLineOnLayerZero_WithABendNote_IsABend(string note)
    {
        var result = CadImporter.Import(
            WriteFlat("SYN-SLD", bendLayer: "0", lineType: "SLD-Center", note: note));

        var bend = Assert.Single(result.Bends);
        Assert.Equal((BendDirection.Up, 90.0), (bend.Direction, bend.Angle));
        Assert.DoesNotContain(CutLines(result), OnBendLine);
    }

    // The same linetype draws the centerlines of holes and views.
    [Theory]
    [InlineData("4X HOLES")]
    [InlineData("SUPPORT SIDE")]
    public void Import_SldCenterLineOnLayerZero_WithoutABendNote_StaysAsItWas(string note)
    {
        var result = CadImporter.Import(
            WriteFlat("SYN-SLD-CL", bendLayer: "0", lineType: "SLD-Center", note: note));

        Assert.Empty(result.Bends);
        Assert.Contains(CutLines(result), OnBendLine);
    }

    [Theory]
    [InlineData("CENTERX2", false)]
    [InlineData("SLD-Center", false)]
    [InlineData("SLD-Center", true)]
    public void Import_BendLineDrawnTwice_IsOneBend(string lineType, bool reversed)
    {
        var result = CadImporter.Import(WriteFlat(
            "SYN-TWICE", bendLayer: "0", lineType: lineType,
            repeat: reversed ? (10, 0) : (0, 10)));

        Assert.Single(result.Bends);
        Assert.DoesNotContain(CutLines(result), OnBendLine);
    }

    [Fact]
    public void Import_SolidLineOnLayerZero_StaysCutGeometry()
    {
        var result = CadImporter.Import(WriteFlat("SYN-SOLID", bendLayer: "0", lineType: null));

        Assert.Empty(result.Bends);
        Assert.Contains(CutLines(result), line => OnBendLine(line));
    }

    private static Drawing Build(CadImportResult result) =>
        CadImporter.BuildDrawing(result, result.Entities, result.Bends, 1, "Acme", null);

    private static OpenNest.Geometry.Line[] CutLines(CadImportResult result) =>
        result
            .Entities.Where(e => !SpecialLayers.IsMark(e.Layer))
            .OfType<OpenNest.Geometry.Line>()
            .ToArray();

    private static bool OnBendLine(OpenNest.Geometry.Line line) =>
        System.Math.Abs(line.StartPoint.Y - BendY) < 1e-6
        && System.Math.Abs(line.EndPoint.Y - BendY) < 1e-6;

    // Cut and etch geometry by layer and coordinates, in a stable order.
    private static string[] Describe(CadImportResult result) =>
        result
            .Entities.Select(e =>
                e is OpenNest.Geometry.Line line
                    ? $"{e.Layer?.Name}:{Point(line.StartPoint)}-{Point(line.EndPoint)}"
                    : $"{e.Layer?.Name}:{e.GetType().Name}"
            )
            .OrderBy(s => s, System.StringComparer.Ordinal)
            .ToArray();

    private static string Point(OpenNest.Geometry.Vector v) =>
        FormattableString.Invariant($"({v.X:0.######},{v.Y:0.######})");

    // A made-up 10 x 20 flat with one bend across it, the outline on layer 0 as one-layer
    // exporters write it, and the bend line and its note on the given layer.
    private string WriteFlat(
        string name,
        string bendLayer,
        string lineType = "CENTERX2",
        string note = "UP 90%%d R 0.125",
        (double From, double To)? repeat = null)
    {
        var document = new CadDocument();
        var layer = bendLayer == "0" ? document.Layers["0"] : new AcadLayer(bendLayer);
        if (bendLayer != "0")
            document.Layers.Add(layer);

        foreach (var (x1, y1, x2, y2) in new[] { (0, 0, 10, 0), (10, 0, 10, 20), (10, 20, 0, 20), (0, 20, 0, 0) })
            document.Entities.Add(new AcadLine(new XYZ(x1, y1, 0), new XYZ(x2, y2, 0)));

        var bendLine = new AcadLine(new XYZ(0, BendY, 0), new XYZ(10, BendY, 0)) { Layer = layer };
        if (lineType != null)
        {
            var center = new AcadLineType(lineType);
            document.LineTypes.Add(center);
            bendLine.LineType = center;
        }
        document.Entities.Add(bendLine);
        if (repeat is { } again)
            document.Entities.Add(
                new AcadLine(new XYZ(again.From, BendY, 0), new XYZ(again.To, BendY, 0))
                {
                    Layer = layer,
                    LineType = bendLine.LineType,
                });
        document.Entities.Add(
            new MText
            {
                Value = note,
                InsertPoint = new XYZ(5, BendY + 0.1, 0),
                Height = 0.18,
                Layer = layer,
            }
        );

        var path = Path.Combine(directory, name + ".dxf");
        using (var stream = File.Create(path))
        using (var writer = new DxfWriter(stream, document, false))
            writer.Write();
        return path;
    }
}
