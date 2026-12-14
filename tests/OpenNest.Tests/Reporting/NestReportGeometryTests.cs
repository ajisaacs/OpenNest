using System.Text.Json;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Reporting;

namespace OpenNest.Tests.Reporting;

public class NestReportGeometryTests
{
    [Fact]
    public void Capture_PreservesNativeCircleHoleAndAppliesBakedRotationAndLocationOnce()
    {
        var nest = NestReportTestData.CreateNest();
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        var holed = snapshot.Plates[0].Parts[0].Geometry;
        Assert.False(holed.StrokeOnly);
        Assert.Equal(2, holed.Contours.Length);
        Assert.All(holed.Contours, c => Assert.True(c.Closed));
        var circle = Assert.Single(holed.Contours.SelectMany(c => c.Segments).Where(s => s.Center != null));
        Assert.Equal(new ReportPoint(7, 7), circle.Center);
        Assert.Equal(1, circle.Radius);
        Assert.Equal(-2 * System.Math.PI, circle.SweepAngle);
        Assert.Equal(new ReportBounds(2, 2, 12, 12), holed.Bounds);
        var turned = snapshot.Plates[0].Parts[2].Geometry;
        AssertBounds(new ReportBounds(28, 2, 30, 6), turned.Bounds);
        AssertBounds(new ReportBounds(0, 0, 4, 2), snapshot.Drawings[1].Geometry.Bounds);
    }

    [Fact]
    public void Capture_RealTabbedLeadInHoleRemainsOpenAndNeverMutatesPrograms()
    {
        var nest = NestReportTestData.CreateTabbedNest();
        var part = nest.Plates[0].Parts[0];
        var converted = ConvertProgram.ToGeometry(part.Program);
        Assert.Contains(converted, e => e.Layer == SpecialLayers.Leadin);
        Assert.Contains(converted, e => e.Layer == SpecialLayers.Leadout);
        Assert.NotEmpty(part.Program.SubPrograms);
        // Deliberately stale settings must not control closure detection.
        part.CuttingParameters.TabsEnabled = false;
        var before = NestReportBuilderTests.Fingerprint(nest);

        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        var geometry = Assert.Single(snapshot.Plates[0].Parts).Geometry;

        Assert.True(geometry.StrokeOnly);
        var open = Assert.Single(geometry.Contours.Where(c => !c.Closed));
        Assert.NotEqual(open.Segments[0].Start, open.Segments[^1].End);
        var gapX = open.Segments[^1].End.X - open.Segments[0].Start.X;
        var gapY = open.Segments[^1].End.Y - open.Segments[0].Start.Y;
        Assert.Equal(0.15, System.Math.Sqrt(gapX * gapX + gapY * gapY), 6);
        Assert.Single(geometry.Contours.Where(c => c.Closed));
        AssertBounds(new ReportBounds(10, 5, 20, 15), geometry.Bounds);
        var hole = Assert.Single(geometry.Contours.SelectMany(c => c.Segments).Where(s => s.Center != null));
        Assert.Equal(15, hole.Center!.X, 6);
        Assert.Equal(10, hole.Center.Y, 6);
        var outlineCount = converted.Count(e => SpecialLayers.IsMaterial(e.Layer) && e.Layer != SpecialLayers.Leadin && e.Layer != SpecialLayers.Leadout);
        Assert.Equal(outlineCount, geometry.Contours.Sum(c => c.Segments.Length));
        Assert.False(snapshot.Drawings[0].Geometry.StrokeOnly);
        Assert.Equal(before, NestReportBuilderTests.Fingerprint(nest));
    }

    [Fact]
    public void Capture_PreservesNativeArcSweepAndTrueBounds()
    {
        var nest = NestReportTestData.CreateNest();
        var program = nest.Plates[0].Parts[0].Program;
        program.Codes.Clear();
        program.Codes.Add(new RapidMove(2, 0));
        program.Codes.Add(new ArcMove(0, 2, 0, 0, RotationType.CCW));
        var geometry = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt).Plates[0].Parts[0].Geometry;
        var arc = Assert.Single(Assert.Single(geometry.Contours).Segments);
        Assert.Equal(new ReportPoint(2, 2), arc.Center);
        Assert.Equal(2, arc.Radius);
        Assert.Equal(0, arc.StartAngle);
        Assert.Equal(System.Math.PI / 2, arc.SweepAngle);
        AssertBounds(new ReportBounds(2, 2, 4, 4), geometry.Bounds);
        Assert.True(geometry.StrokeOnly);
    }

    [Fact]
    public void Capture_ClosesOutlineWhoseArcEndpointIsRebuiltWithRoundoff()
    {
        // Posted/rounded programs carry arcs whose end radius differs slightly from the start
        // radius; the converted arc's rebuilt end then misses the next move's start by that much.
        var nest = NestReportTestData.CreateNest();
        var codes = nest.Plates[0].Parts[0].Program.Codes;
        codes.Clear();
        codes.Add(new RapidMove(0, 0));
        codes.Add(new LinearMove(10, 0));
        codes.Add(new ArcMove(new Vector(12.000004, 2), new Vector(10, 2), RotationType.CCW));
        codes.Add(new LinearMove(12.000004, 10));
        codes.Add(new LinearMove(0, 10));
        codes.Add(new LinearMove(0, 0));
        var geometry = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt).Plates[0].Parts[0].Geometry;
        var contour = Assert.Single(geometry.Contours);
        Assert.True(contour.Closed);
        Assert.Equal(5, contour.Segments.Length);
        Assert.False(geometry.StrokeOnly);
    }

    [Fact]
    public void Capture_ExcludedLayersCannotConnectSeparateMaterialPaths()
    {
        var nest = NestReportTestData.CreateNest();
        var codes = nest.Plates[0].Parts[0].Program.Codes;
        codes.Clear();
        codes.Add(new RapidMove(0, 0));
        codes.Add(new LinearMove(1, 0) { Layer = LayerType.Display });
        codes.Add(new LinearMove(1, 1) { Layer = LayerType.Scribe });
        codes.Add(new LinearMove(2, 1));
        codes.Add(new LinearMove(100, 100) { Layer = LayerType.Leadout });
        var geometry = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt).Plates[0].Parts[0].Geometry;
        Assert.Equal(2, geometry.Contours.Length);
        Assert.All(geometry.Contours, c => { Assert.False(c.Closed); Assert.Single(c.Segments); });
        Assert.Equal(new ReportBounds(2, 2, 4, 3), geometry.Bounds);
    }

    [Fact]
    public void Capture_KeepsEtchMarksWithEachPartApartFromItsMaterial()
    {
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateEtchedNest(), NestReportTestData.GeneratedAt);

        var drawing = snapshot.Drawings.Single(drawing => drawing.Name == "Etched plate");
        var mark = Assert.Single(Assert.Single(drawing.Marks).Segments);
        Assert.Equal(new ReportPoint(0.75, 2), mark.Start);
        Assert.Equal(new ReportPoint(5.25, 2), mark.End);
        Assert.Null(mark.Center);
        // The outline and four holes; the mark is in none of them.
        Assert.Equal(5, drawing.Geometry.Contours.Length);
        Assert.All(drawing.Geometry.Contours, contour => Assert.True(contour.Closed));
        Assert.False(drawing.Geometry.StrokeOnly);

        var level = snapshot.Plates[0].Parts[0];
        mark = Assert.Single(Assert.Single(level.Marks).Segments);
        Assert.Equal(new ReportPoint(2.75, 4), mark.Start);
        Assert.Equal(new ReportPoint(7.25, 4), mark.End);
        Assert.Equal(5, level.Geometry.Contours.Length);
    }

    [Fact]
    public void Capture_TurnsAndMovesEtchMarksWithARotatedPlacement()
    {
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateEtchedNest(), NestReportTestData.GeneratedAt);

        // (0.75, 2)-(5.25, 2) turned a quarter about the origin, then moved to (20, 2).
        var turned = snapshot.Plates[0].Parts[1];
        var mark = Assert.Single(Assert.Single(turned.Marks).Segments);
        Assert.Equal(18, mark.Start.X, 6);
        Assert.Equal(2.75, mark.Start.Y, 6);
        Assert.Equal(18, mark.End.X, 6);
        Assert.Equal(7.25, mark.End.Y, 6);
        AssertBounds(new ReportBounds(16, 2, 20, 8), turned.Geometry.Bounds);
        Assert.InRange(mark.Start.X, turned.Geometry.Bounds.Left, turned.Geometry.Bounds.Right);
    }

    [Fact]
    public void Capture_PartWithoutEtchHasNoMarks()
    {
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateEtchedNest(), NestReportTestData.GeneratedAt);

        Assert.Empty(snapshot.Drawings.Single(drawing => drawing.Name == "Plain").Marks);
        Assert.Empty(snapshot.Plates[0].Parts[2].Marks);
        Assert.All(NestReportBuilder.Capture(NestReportTestData.CreateEtchedNest(etch: false), NestReportTestData.GeneratedAt)
            .Plates[0].Parts, part => Assert.Empty(part.Marks));
    }

    [Fact]
    public void Capture_EtchMarksChangeNoBoundsUtilizationOrWeight()
    {
        var etched = NestReportBuilder.Capture(NestReportTestData.CreateEtchedNest(), NestReportTestData.GeneratedAt);
        var bare = NestReportBuilder.Capture(NestReportTestData.CreateEtchedNest(etch: false), NestReportTestData.GeneratedAt);

        Assert.Equal(bare.Plates[0].Utilization, etched.Plates[0].Utilization);
        Assert.Equal(bare.Plates[0].Bounds, etched.Plates[0].Bounds);
        Assert.Equal(bare.Plates[0].Parts.Select(part => part.Geometry.Bounds),
            etched.Plates[0].Parts.Select(part => part.Geometry.Bounds));
        Assert.Equal(bare.Drawings.Select(drawing => (drawing.Geometry.Bounds, drawing.Weight, drawing.Nested, drawing.Required)),
            etched.Drawings.Select(drawing => (drawing.Geometry.Bounds, drawing.Weight, drawing.Nested, drawing.Required)));
    }

    [Fact]
    public void Capture_DrawingMarksOnly_LeavesOutMarksOnlyThePlacedProgramHolds()
    {
        // Plan Cutting etches the part number into the placed program, never the drawing's.
        var nest = NestReportTestData.CreateEtchedNest();
        foreach (var part in nest.Plates[0].Parts)
        {
            part.Program.Codes.Add(new RapidMove(1, 1));
            part.Program.Codes.Add(new LinearMove(1.5, 1) { Layer = LayerType.Scribe });
        }

        var placed = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt).Plates[0].Parts;
        var drawn = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt, drawingMarksOnly: true);

        Assert.Equal([2, 2, 1], placed.Select(part => part.Marks.Length));
        Assert.Equal([1, 1, 0], drawn.Plates[0].Parts.Select(part => part.Marks.Length));
        // The drawing's own mark, where the part puts it: level at (2, 2), a quarter turn at (20, 2).
        for (var index = 0; index < 2; index++)
        {
            var expected = placed[index].Marks[0].Segments[0];
            var actual = Assert.Single(drawn.Plates[0].Parts[index].Marks[0].Segments);
            Assert.Equal(expected.Start.X, actual.Start.X, 9);
            Assert.Equal(expected.Start.Y, actual.Start.Y, 9);
            Assert.Equal(expected.End.X, actual.End.X, 9);
            Assert.Equal(expected.End.Y, actual.End.Y, 9);
        }
        // Everything but the marks is as placed, and the drawings keep their own.
        Assert.Equal(placed.Select(part => (part.ReportId, part.Geometry.Bounds)),
            drawn.Plates[0].Parts.Select(part => (part.ReportId, part.Geometry.Bounds)));
        Assert.Single(drawn.Drawings.Single(drawing => drawing.Name == "Etched plate").Marks);
    }

    [Fact]
    public void PlaceMarks_TurnsAnArcAsTheProgramDoes()
    {
        // An etched quarter arc on a rectangle, placed turned 0.7 rad at (10, 5).
        var drawing = NestReportTestData.Rectangle("Arc etch", 6, 4);
        drawing.Program.Codes.Add(new RapidMove(4, 2));
        drawing.Program.Codes.Add(new ArcMove(new Vector(3, 3), new Vector(3, 2), RotationType.CCW) { Layer = LayerType.Scribe });
        var nest = new Nest("Arc etch test") { Units = Units.Inches };
        nest.Drawings.Add(drawing);
        var part = new Part(drawing);
        part.Rotate(0.7);
        part.Location = new Vector(10, 5);
        var plate = new Plate(24, 48) { Quantity = 1 };
        plate.Parts.Add(part);
        nest.Plates.Add(plate);

        var expected = Assert.Single(Assert.Single(
            NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt).Plates[0].Parts[0].Marks).Segments);
        var actual = Assert.Single(Assert.Single(
            NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt, drawingMarksOnly: true).Plates[0].Parts[0].Marks).Segments);

        Assert.NotNull(actual.Center);
        foreach (var (first, second) in new[] { (expected.Start, actual.Start), (expected.End, actual.End), (expected.Center!, actual.Center!) })
        {
            Assert.Equal(first.X, second.X, 9);
            Assert.Equal(first.Y, second.Y, 9);
        }
        Assert.Equal(expected.Radius, actual.Radius, 9);
        Assert.Equal(expected.SweepAngle, actual.SweepAngle, 9);
        Assert.Equal(System.Math.Cos(expected.StartAngle), System.Math.Cos(actual.StartAngle), 9);
        Assert.Equal(System.Math.Sin(expected.StartAngle), System.Math.Sin(actual.StartAngle), 9);
    }

    [Fact]
    public void WithoutMarks_DropsEveryMarkAndNothingElse()
    {
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateEtchedNest(), NestReportTestData.GeneratedAt);

        var stripped = snapshot.WithoutMarks();

        Assert.All(stripped.Drawings, drawing => Assert.Empty(drawing.Marks));
        Assert.All(stripped.Plates[0].Parts, part => Assert.Empty(part.Marks));
        Assert.Equal(snapshot.Drawings.Select(drawing => drawing with { Marks = [] }), stripped.Drawings);
        Assert.Equal(snapshot.Plates[0].Parts.Select(part => (part.ReportId, part.Geometry, part.Formed)),
            stripped.Plates[0].Parts.Select(part => (part.ReportId, part.Geometry, part.Formed)));
        Assert.Equal(snapshot.Plates[0].Utilization, stripped.Plates[0].Utilization);
        // The snapshot it came from keeps its marks.
        Assert.NotEmpty(snapshot.Plates[0].Parts[0].Marks);
    }

    [Fact]
    public void WithMarks_GrowsBoundsByAMarksTrueExtentsOnly()
    {
        var bounds = new ReportBounds(0, 0, 6, 4);
        var inside = new ReportContour([new ReportSegment(new ReportPoint(1, 2), new ReportPoint(5, 2), null, 0, 0, 0)], false);
        // A quarter arc about (6, 4) from (7, 4) up to (6, 5), and a half arc the other way
        // about (0, 0) from (1, 0) down and around to (-1, 0).
        var quarter = new ReportContour([new ReportSegment(new ReportPoint(7, 4), new ReportPoint(6, 5),
            new ReportPoint(6, 4), 1, 0, System.Math.PI / 2)], false);
        var half = new ReportContour([new ReportSegment(new ReportPoint(1, 0), new ReportPoint(-1, 0),
            new ReportPoint(0, 0), 1, 0, -System.Math.PI)], false);

        Assert.Equal(bounds, NestReportGeometry.WithMarks(bounds, []));
        Assert.Equal(bounds, NestReportGeometry.WithMarks(bounds, [inside]));
        AssertBounds(new ReportBounds(0, 0, 7, 5), NestReportGeometry.WithMarks(bounds, [quarter]));
        AssertBounds(new ReportBounds(-1, -1, 6, 4), NestReportGeometry.WithMarks(bounds, [half]));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("nonfinite")]
    [InlineData("arc-center")]
    [InlineData("zero-radius")]
    [InlineData("unequal-radii")]
    [InlineData("rotation")]
    [InlineData("unsupported")]
    [InlineData("null-code")]
    [InlineData("null-subprogram")]
    [InlineData("cyclic-subprogram")]
    [InlineData("nonfinite-offset")]
    public void Capture_RejectsMalformedPlacedGeometryWithIdentification(string damage)
    {
        var nest = NestReportTestData.CreateNest();
        var part = nest.Plates[0].Parts[0];
        var codes = part.Program.Codes;
        switch (damage)
        {
            case "missing": codes.Clear(); break;
            case "nonfinite": ((LinearMove)codes[1]).EndPoint = new Vector(double.NaN, 1); break;
            case "arc-center": codes.Add(new ArcMove(1, 0, double.PositiveInfinity, 0)); break;
            case "zero-radius": codes.Add(new ArcMove(6, 5, 6, 5)); break;
            case "unequal-radii": codes.Add(new ArcMove(10, 5, 5, 5)); break;
            case "rotation": codes.Add(new ArcMove(6, 5, 5, 5, (RotationType)42)); break;
            case "unsupported": codes.Add(new UnsupportedCode()); break;
            case "null-code": codes.Add(null!); break;
            case "null-subprogram": codes.Add(new SubProgramCall { Id = 42 }); break;
            case "cyclic-subprogram": codes.Add(new SubProgramCall { Id = 42, Program = part.Program }); break;
            case "nonfinite-offset": part.Location = new Vector(double.NaN, 0); break;
        }
        var count = codes.Count;
        var error = Assert.Throws<InvalidOperationException>(() => NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt));
        Assert.Contains("Plate 1", error.Message);
        Assert.Contains("part 1", error.Message);
        Assert.Contains("Bracket", error.Message);
        Assert.Equal(count, codes.Count);
    }

    [Fact]
    public void Capture_RejectsUnrenderableDemandOnlyDrawingByName()
    {
        var nest = new Nest();
        var drawing = new Drawing("Missing demand geometry");
        drawing.Quantity.Required = 3;
        nest.Drawings.Add(drawing);
        var error = Assert.Throws<InvalidOperationException>(() => NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt));
        Assert.Contains("Missing demand geometry", error.Message);
    }

    private static void AssertBounds(ReportBounds expected, ReportBounds actual)
    {
        Assert.Equal(expected.Left, actual.Left, 6);
        Assert.Equal(expected.Bottom, actual.Bottom, 6);
        Assert.Equal(expected.Right, actual.Right, 6);
        Assert.Equal(expected.Top, actual.Top, 6);
    }

    private sealed class UnsupportedCode : ICode
    {
        public CodeType Type => (CodeType)999;
        public ICode Clone() => new UnsupportedCode();
    }
}
