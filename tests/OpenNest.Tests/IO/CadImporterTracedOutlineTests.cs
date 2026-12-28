using System;
using System.IO;
using System.Linq;
using ACadSharp;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Geometry;
using OpenNest.IO;
using Xunit;
using AcadArc = ACadSharp.Entities.Arc;
using AcadLine = ACadSharp.Entities.Line;

namespace OpenNest.Tests.IO;

/// <summary>
/// A 10 x 6 plate with one corner rounded to a 1 radius, drawn solid on layer 0 and traced again
/// there with a center linetype, as a sketch left over the outline is.
/// </summary>
public sealed class CadImporterTracedOutlineTests : IDisposable
{
    private static readonly double PlateArea = 60 - (1 - System.Math.PI / 4);

    private readonly string path =
        Path.Combine(Path.GetTempPath(), $"opennest-traced-{Guid.NewGuid()}.dxf");

    public void Dispose() => File.Delete(path);

    [Fact]
    public void TracedOutline_IsCutOnce_WithNoBends()
    {
        var result = Import(document => AddOutline(document, "CENTERX2"));

        Assert.Empty(result.Bends);
        Assert.Single(result.Entities.OfType<Arc>());
        Assert.Equal(PlateArea, Build(result).Area, 3);
    }

    // Import still hands back everything the file draws, for the dimension check.
    [Fact]
    public void TracedOutline_StaysInTheRawEntities()
    {
        var result = Import(document => AddOutline(document, "CENTERX2"));

        Assert.Equal(2, result.RawEntities.OfType<Arc>().Count());
    }

    [Theory]
    [InlineData(9, 5, 0.5, 0, 90)] // inside the corner
    [InlineData(9, 5, 1, 0, 120)] // runs on past the solid arc
    [InlineData(9, 5, 1, 100, 350)] // elsewhere on the corner's circle
    public void CenterArcOffTheOutline_StaysCutGeometry(
        double x, double y, double radius, double startDegrees, double endDegrees)
    {
        var result = Import(document =>
        {
            var center = LineTypeOf(document, "CENTERX2");
            AddArc(document, x, y, radius, startDegrees, endDegrees, center);
        });

        Assert.Equal(2, result.Entities.OfType<Arc>().Count());
    }

    private static Drawing Build(CadImportResult result) =>
        CadImporter.BuildDrawing(result, result.Entities, result.Bends, 1, "Acme", null);

    private CadImportResult Import(Action<CadDocument> addToPlate)
    {
        var document = new CadDocument();
        AddOutline(document, null);
        addToPlate(document);
        using (var stream = File.Create(path))
        using (var writer = new DxfWriter(stream, document, false))
            writer.Write();
        return CadImporter.Import(path);
    }

    private static void AddOutline(CadDocument document, string lineTypeName)
    {
        var lineType = LineTypeOf(document, lineTypeName);
        var sides = new[] { (0, 0, 10, 0), (10, 0, 10, 5), (9, 6, 0, 6), (0, 6, 0, 0) };
        foreach (var (x1, y1, x2, y2) in sides)
        {
            var line = new AcadLine(new XYZ(x1, y1, 0), new XYZ(x2, y2, 0));
            if (lineType != null)
                line.LineType = lineType;
            document.Entities.Add(line);
        }

        AddArc(document, 9, 5, 1, 0, 90, lineType);
    }

    private static void AddArc(
        CadDocument document,
        double x,
        double y,
        double radius,
        double startDegrees,
        double endDegrees,
        LineType lineType)
    {
        var arc = new AcadArc
        {
            Center = new XYZ(x, y, 0),
            Radius = radius,
            StartAngle = startDegrees * System.Math.PI / 180,
            EndAngle = endDegrees * System.Math.PI / 180,
        };
        if (lineType != null)
            arc.LineType = lineType;
        document.Entities.Add(arc);
    }

    private static LineType LineTypeOf(CadDocument document, string name)
    {
        if (name == null)
            return null;

        var lineType = new LineType(name);
        document.LineTypes.Add(lineType);
        return lineType;
    }
}
