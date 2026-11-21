using ACadSharp;
using ACadSharp.IO;
using CSMath;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Geometry;
using CadLayer = ACadSharp.Tables.Layer;
using CadLine = ACadSharp.Entities.Line;

namespace OpenNest.IO.Tests;

/// <summary>
/// Labels etched beside a part (a part number pointing at it) import as etch and keep their room
/// on the sheet, so no other part is nested over them.
/// </summary>
public class EtchLabelImportTests
{
    private static CadDocument LabelledSquare(string layer)
    {
        var doc = new CadDocument();
        var points = new[] { new XYZ(0, 0, 0), new XYZ(10, 0, 0), new XYZ(10, 10, 0), new XYZ(0, 10, 0) };
        for (var i = 0; i < points.Length; i++)
            doc.Entities.Add(new CadLine(points[i], points[(i + 1) % points.Length]));
        // A "<" pointing at the part's right edge and a "1" beside it, never touching the part.
        doc.Entities.Add(new CadLine(new XYZ(12, 3, 0), new XYZ(11, 5, 0)) { Layer = new CadLayer(layer) });
        doc.Entities.Add(new CadLine(new XYZ(11, 5, 0), new XYZ(12, 7, 0)) { Layer = new CadLayer(layer) });
        doc.Entities.Add(new CadLine(new XYZ(14, 3, 0), new XYZ(14, 7, 0)) { Layer = new CadLayer(layer) });
        return doc;
    }

    private static T WithFile<T>(CadDocument doc, Func<string, T> use)
    {
        var path = Path.Combine(Path.GetTempPath(), $"opennest-etch-label-{Guid.NewGuid()}.dxf");
        try
        {
            DxfWriter.Write(path, doc, false);
            return use(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("ETCH")]
    [InlineData("Scribe")]
    public void ImportKeepsALabelAsEtch(string layer)
    {
        var drawing = WithFile(LabelledSquare(layer), path => CadImporter.ImportDrawing(path));

        Assert.Equal(100, drawing.Area, 6);
        Assert.Equal(3, drawing.Program.Codes.OfType<LinearMove>().Count(m => m.Layer == LayerType.Scribe));
        // The square's ids do not move: the marks come after it.
        Assert.All(drawing.SourceEntities.Take(4), e => Assert.False(ScribeLayerRepair.IsMarkLayer(e.Layer)));
        Assert.All(drawing.SourceEntities.Skip(4), e => Assert.True(ScribeLayerRepair.IsMarkLayer(e.Layer)));
    }

    [Fact]
    public void ImportDropsAFilesCopyOfABendsEtch()
    {
        var doc = LabelledSquare("ETCH");
        doc.Entities.Add(new CadLine(new XYZ(5, 0, 0), new XYZ(5, 10, 0))
        {
            Layer = new CadLayer("BEND"),
            LineType = new ACadSharp.Tables.LineType("CENTER"),
        });
        // OpenNest's split export writes a bend's etch dashes to ETCH.
        doc.Entities.Add(new CadLine(new XYZ(5, 0, 0), new XYZ(5, 1, 0)) { Layer = new CadLayer("ETCH") });
        doc.Entities.Add(new CadLine(new XYZ(5, 9, 0), new XYZ(5, 10, 0)) { Layer = new CadLayer("ETCH") });

        var result = WithFile(doc, path => CadImporter.Import(path));

        Assert.Single(result.Bends);
        var fileMarks = result.Entities.Where(e => ScribeLayerRepair.IsMarkLayer(e.Layer) && e.Tag == null).ToList();
        Assert.Equal(3, fileMarks.Count);
        Assert.DoesNotContain(fileMarks.OfType<Line>(), l => l.StartPoint.X == 5 && l.EndPoint.X == 5);
    }

    [Fact]
    public void NestingKeepsOtherPartsOffALabel()
    {
        var drawing = WithFile(LabelledSquare("ETCH"), path => CadImporter.ImportDrawing(
            path, new CadImportOptions { DetectBends = false, Quantity = 4 }));
        var job = new NestJob(
            new[] { DrawingJobMapper.FromDrawing("part", drawing, 4) },
            new[] { new NestPlateStock("sheet", new Size(30, 30), 1, 0.3) }
        );

        var result = new FixedStrategyNestingEngine("Strip").Solve(job);
        var nest = NestResultMaterializer.Materialize(job, result).Nest;

        Assert.Equal(4, Assert.Single(result.Fulfillment).Placed);
        var parts = nest.Plates.SelectMany(p => p.Parts).ToList();
        Assert.Equal(4, parts.Count);
        foreach (var labelled in parts)
        {
            var labelPoints = ConvertProgram.ToGeometry(labelled.Program)
                .Where(e => e.Layer == SpecialLayers.Scribe)
                .OfType<Line>()
                .SelectMany(l => new[] { l.StartPoint, l.EndPoint, l.MidPoint })
                .Select(p => p + labelled.Location)
                .ToList();
            Assert.Equal(9, labelPoints.Count);
            foreach (var other in parts.Where(p => !ReferenceEquals(p, labelled)))
            {
                var box = Material(other);
                Assert.DoesNotContain(labelPoints, p =>
                    p.X > box.Left && p.X < box.Right && p.Y > box.Bottom && p.Y < box.Top);
            }
        }
    }

    private static Box Material(Part part)
    {
        var box = ConvertProgram.ToGeometry(part.Program).ForNestingWithoutMarks().GetBoundingBox();
        return new Box(box.X + part.Location.X, box.Y + part.Location.Y, box.Length, box.Width);
    }
}
