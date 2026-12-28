using OpenNest.Bending;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.Reporting;
using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;

namespace OpenNest.Tests.Reporting;

public sealed class PartPrintoutTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-printout-" + Guid.NewGuid().ToString("N"));

    public PartPrintoutTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (IOException) { }
    }

    [Fact]
    public void Capture_DefaultsToEveryPartDrawingInNestOrder()
    {
        var snapshot = PartPrintoutBuilder.Capture(NestReportTestData.CreateNest(), null, NestReportTestData.GeneratedAt);

        // The cutoff drawing is never a part page.
        Assert.Equal(["Unplaced", "Rotated", "Bracket"], snapshot.Parts.Select(part => part.Name).ToArray());
        Assert.Equal("Steel A36", snapshot.Material);
        Assert.Equal(0.125, snapshot.Thickness);
        Assert.Equal("in", snapshot.Units);
    }

    [Fact]
    public void Capture_MeasuresTheDrawing()
    {
        var nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        Assert.Equal(10, part.Width, 6);
        Assert.Equal(10, part.Length, 6);
        Assert.Equal(100 - System.Math.PI, part.Area, 6);
        Assert.Equal(40 + 2 * System.Math.PI, part.CutLength, 6);
        Assert.Equal(2, part.PierceCount);
        Assert.Equal(5, part.Quantity);
        Assert.Equal((100 - System.Math.PI) * 0.125 * 0.2836, part.Weight!.Value, 6);
        Assert.Equal("Test customer", part.Customer);
    }

    [Fact]
    public void Capture_ReportsYExtentAsWidthAndXExtentAsLength()
    {
        var nest = NestReportTestData.CreateNest();
        var rotated = nest.Drawings.Single(drawing => drawing.Name == "Rotated"); // 4 along X, 2 along Y

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [rotated], NestReportTestData.GeneratedAt).Parts);

        Assert.Equal(2, part.Width, 6);
        Assert.Equal(4, part.Length, 6);
    }

    [Fact]
    public void CutMetrics_CountOnlyWhatTheHeadCuts()
    {
        var program = new Program();
        // 10 x 10 outside: one pierce, 40 cut.
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(0, 10));
        program.Codes.Add(new LinearMove(10, 10));
        program.Codes.Add(new LinearMove(10, 0));
        program.Codes.Add(new LinearMove(0, 0));
        // An etch mark is neither cut length nor a pierce.
        program.Codes.Add(new RapidMove(1, 1));
        program.Codes.Add(new LinearMove(3, 1) { Layer = LayerType.Scribe });
        // A tabbed 4 x 2 cutout: two cut pieces either side of 1-long tabs, so two pierces, 10 cut.
        program.Codes.Add(new RapidMove(3, 4));
        program.Codes.Add(new LinearMove(7, 4));
        program.Codes.Add(new LinearMove(7, 5));
        program.Codes.Add(new LinearMove(7, 6) { Layer = LayerType.Tab });
        program.Codes.Add(new LinearMove(3, 6));
        program.Codes.Add(new LinearMove(3, 5));
        program.Codes.Add(new LinearMove(3, 4) { Layer = LayerType.Tab });
        // A breakoff's break line is cut: one pierce, 2 cut.
        program.Codes.Add(new RapidMove(8, 2));
        program.Codes.Add(new LinearMove(8, 4) { Layer = LayerType.Break });

        var (length, pierces) = PartPrintoutBuilder.CutMetrics(program);

        Assert.Equal(40 + 10 + 2, length, 6);
        Assert.Equal(4, pierces);
    }

    [Fact]
    public void Write_MakesOneLetterPortraitPageAndBookmarkPerPart()
    {
        var nest = NestReportTestData.CreateNest();
        var path = Path.Combine(directory, "parts.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, null, NestReportTestData.GeneratedAt), path);

        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Modify);
        Assert.Equal(3, pdf.PageCount);
        foreach (var page in pdf.Pages)
            Assert.Equal((612, 792), ReportPdf.EffectiveSize(page));
        Assert.Equal(["Unplaced", "Rotated", "Bracket"], pdf.Outlines.Select(outline => outline.Title).ToArray());
    }

    [SkippableFact]
    public void Write_PageCarriesTheDetailsTable()
    {
        var nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");
        var path = Path.Combine(directory, "bracket.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt), path);

        var text = ReportPdf.Text(path, 1);
        Assert.Contains("Bracket", text);
        Assert.Contains("Test customer", text);
        // The shaded band above the table carries the material and thickness; the table does not repeat them.
        Assert.Matches(@"Material: Steel A36\s+Thickness: 0\.125""\s+DIMENSIONS", text);
        Assert.DoesNotContain("MATERIAL", text);
        Assert.DoesNotContain("THICKNESS", text);
        Assert.Matches(@"DIMENSIONS\s+10\.00"" x 10\.00""\s+CUT LENGTH\s+46\.28""", text);
        Assert.Matches(@"PIERCE COUNT\s+2\s+WEIGHT\s+3\.43 lb", text);
        Assert.Matches(@"AREA\s+96\.86 sq in\s+QUANTITY\s+5", text);
        Assert.Contains("Generated 9/29/2026 12:00 PM", text);
    }

    [SkippableFact]
    public void Write_NamedThicknessLeadsTheDecimal()
    {
        var nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");
        var path = Path.Combine(directory, "named.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt)
            with
        { ThicknessName = "11 ga" }, path);

        Assert.Matches(@"Thickness: 11 ga \(0\.125""\)", ReportPdf.Text(path, 1));
    }

    [SkippableFact]
    public void Write_SaysWhenMaterialAndThicknessAreNotSpecified()
    {
        var nest = NestReportTestData.CreateNest();
        var path = Path.Combine(directory, "unset.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, null, NestReportTestData.GeneratedAt)
            with
        { Material = "", Thickness = 0 }, path);

        Assert.Matches(@"Material: Not specified\s+Thickness: Not specified", ReportPdf.Text(path, 1));
    }

    [Fact]
    public void Write_RejectsAThicknessNameTheBundledFontCannotShow()
    {
        var nest = NestReportTestData.CreateNest();
        var printout = Path.Combine(directory, "bad-printout.pdf");
        var report = Path.Combine(directory, "bad-report.pdf");

        var printoutError = Assert.Throws<InvalidOperationException>(() => PartPrintoutWriter.Write(
            PartPrintoutBuilder.Capture(nest, null, NestReportTestData.GeneratedAt) with { ThicknessName = "1/4—plate" },
            printout));
        var reportError = Assert.Throws<InvalidOperationException>(() => NestPdfWriter.Write(
            NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt) with { ThicknessName = "1/4—plate" },
            report));

        Assert.Contains("Thickness name", printoutError.Message);
        Assert.Contains("Thickness name", reportError.Message);
        Assert.False(File.Exists(printout));
        Assert.False(File.Exists(report));
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(40, 0.75)]
    [InlineData(0.5, 30)]
    public void Dimensions_StayInsideTheAreaWithThePartBetweenThem(double length, double width)
    {
        var geometry = Capture(NestReportTestData.Rectangle("part", length, width).Program);
        var area = new XRect(100, 100, 400, 300);

        var layout = PrintoutDimensions.Layout(geometry, area, "L", "W", _ => new XSize(30, 9));

        var part = layout.Fit.Rect(geometry.Bounds);
        Assert.True(Contains(area, part));
        foreach (var (a, b) in layout.Lines)
            Assert.True(Contains(area, a) && Contains(area, b));
        foreach (var label in layout.Labels)
            Assert.True(Contains(area, label.Box), $"{label.Text} {label.Box}");
        // X extent below the part, Y extent to its right, each label box clear of the part.
        var (lengthLabel, widthLabel) = (layout.Labels[0], layout.Labels[1]);
        Assert.Equal(part.Bottom + PrintoutDimensions.LabelClearance, lengthLabel.Box.Top, 6);
        Assert.Equal(part.Right + PrintoutDimensions.LabelClearance, widthLabel.Box.Left, 6);
    }

    [Fact]
    public void Dimensions_ExtensionLinesStopShortOfTheOutlineNotTheBounds()
    {
        var disc = new Program();
        disc.Codes.Add(new RapidMove(10, 5));
        disc.Codes.Add(new ArcMove(new Vector(10, 5), new Vector(5, 5), RotationType.CW));
        var geometry = Capture(disc);

        var layout = PrintoutDimensions.Layout(geometry, new XRect(0, 0, 500, 500), "L", "W", _ => new XSize(30, 9));

        var fit = layout.Fit;
        var extensions = layout.Lines.Where((_, index) => index % 3 != 2).ToList(); // two per dimension, then its line
        Assert.Equal(4, extensions.Count);
        foreach (var (start, _) in extensions)
        {
            var model = fit.Model(start);
            var clearance = PrintoutDimensions.Distance(geometry, new ReportPoint(model.X, model.Y)) * fit.Scale;
            Assert.InRange(clearance, PrintoutDimensions.ExtensionClearance - 0.01, PrintoutDimensions.ExtensionClearance + 0.5);
        }
    }

    [Fact]
    public void Capture_ReadsSavedRadialDimensionsInTheProgramFrame()
    {
        var bracket = DimensionedBracket(out var nest);

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        // The overall dimension adds nothing (overall dimensions are always drawn); the missing
        // and display-only curves are not dimensioned.
        Assert.Equal(2, part.RadialDimensions.Length);
        var diameter = part.RadialDimensions[0];
        Assert.True(diameter.Diameter);
        Assert.Equal(new ReportPoint(5, 5), diameter.Center);
        Assert.Equal(2, diameter.Value, 6);
        Assert.Equal(System.Math.PI / 4, diameter.Angle, 6);
        Assert.Equal(1.5, diameter.Reach, 6);
        var radius = part.RadialDimensions[1];
        Assert.False(radius.Diameter);
        Assert.Equal(1, radius.Value, 6);
    }

    [Fact]
    public void Capture_TurnsRadialDimensionsWithARotatedProgram()
    {
        var bracket = DimensionedBracket(out var nest);
        bracket.Program.Rotate(System.Math.PI / 2);

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        // The hole at (5, 5) turned a quarter about the origin, its leader turned with it.
        var diameter = part.RadialDimensions[0];
        AssertNear(-5, 5, diameter.Center);
        Assert.Equal(2, diameter.Value, 6);
        Assert.Equal(System.Math.PI * 0.75, diameter.Angle, 6);
        Assert.Equal(1.5, diameter.Reach, 6);
    }

    [Fact]
    public void Dimensions_RadialDimensionsKeepTheirSavedPlacement()
    {
        var geometry = Capture(NestReportTestData.CreateHoledDrawing("part", 1).Program);
        var radials = new[]
        {
            // Saved past the part's bottom right corner.
            new RadialLabel(new PrintoutRadialDimension(true, new ReportPoint(5, 5), 1, -System.Math.PI / 4, 9), "D"),
            new RadialLabel(new PrintoutRadialDimension(false, new ReportPoint(5, 5), 1, System.Math.PI * 0.75, 2), "R"),
        };
        var area = new XRect(100, 100, 400, 300);

        var layout = PrintoutDimensions.Layout(geometry, area, "L", "W", _ => new XSize(30, 9), radials);

        var fit = layout.Fit;
        Assert.Equal(4, layout.Labels.Count);
        foreach (var (a, b) in layout.Lines)
            Assert.True(Contains(area, a) && Contains(area, b));
        foreach (var label in layout.Labels)
            Assert.True(Contains(area, label.Box), $"{label.Text} {label.Box}");
        // Each leader runs out along its saved angle, past its saved reach, to its label's edge.
        foreach (var (end, box, angle, reach) in new[]
        {
            (layout.Lines[0].B, layout.Labels[0].Box, -System.Math.PI / 4, 9.0),
            (layout.Lines[1].B, layout.Labels[1].Box, System.Math.PI * 0.75, 2.0),
        })
        {
            var leader = end - fit.Point(5, 5);
            Assert.Equal(-angle, System.Math.Atan2(leader.Y, leader.X), 6); // Page Y runs down.
            Assert.InRange(leader.Length, reach * fit.Scale, reach * fit.Scale + 20);
            Assert.Equal(0, System.Math.Min(System.Math.Min(System.Math.Abs(end.X - box.Left), System.Math.Abs(end.X - box.Right)),
                System.Math.Min(System.Math.Abs(end.Y - box.Top), System.Math.Abs(end.Y - box.Bottom))), 6);
        }
        Assert.Equal(fit.Point(5, 5), layout.Lines[1].A);
        // The overall dimensions sit outside the label hanging past the part.
        var diameterLabel = layout.Labels[0].Box;
        var (lengthLabel, widthLabel) = (layout.Labels[2].Box, layout.Labels[3].Box);
        Assert.True(lengthLabel.Top >= diameterLabel.Bottom + PrintoutDimensions.LabelClearance - 1e-6);
        Assert.True(widthLabel.Left >= diameterLabel.Right + PrintoutDimensions.LabelClearance - 1e-6);
        // The diameter's arrows sit on the circle, either side of its center.
        var (tip, from) = layout.Arrows[0];
        Assert.Equal(fit.Point(5, 5), from);
        var model = fit.Model(tip);
        Assert.Equal(1, new Vector(model.X, model.Y).DistanceTo(new Vector(5, 5)), 6);
    }

    [SkippableFact]
    public void Write_PageCarriesTheSavedRadialDimensions()
    {
        var bracket = DimensionedBracket(out var nest);
        var path = Path.Combine(directory, "dimensioned.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt), path);

        var text = ReportPdf.Text(path, 1);
        Assert.Contains("Ø2.000\"", text);
        Assert.Contains("R1.000\"", text);
    }

    // Bracket's left edge and its 1-radius hole at (5, 5), drawn 100 right and 200 up of the
    // program, with the edge to the hole's center dimensioned 2 above the center.
    private static Drawing LocatedBracket(out Nest nest)
    {
        var bracket = DimensionedBracket(out nest);
        var hole = bracket.SourceEntities[0];
        var edge = new Line(100, 200, 100, 210) { Id = Guid.NewGuid() };
        bracket.SourceEntities.Add(edge);
        bracket.Dimensions =
        [
            new DrawingDimension
            {
                Kind = DimensionKind.Aligned, EntityId = edge.Id, Anchor = DimensionAnchor.Center,
                ToEntityId = hole.Id, Offset = 2,
            },
            new DrawingDimension { Kind = DimensionKind.Aligned, EntityId = edge.Id, Offset = 1.5, Along = 12 },
            new DrawingDimension { Kind = DimensionKind.Aligned, EntityId = Guid.NewGuid(), Offset = 1 },
        ];
        return bracket;
    }

    [Fact]
    public void Capture_ReadsSavedLengthsAndDistancesInTheProgramFrame()
    {
        var bracket = LocatedBracket(out var nest);

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        // The one whose line is gone is left out.
        Assert.Equal(2, part.LinearDimensions.Length);
        var distance = part.LinearDimensions[0];
        Assert.Equal(5, distance.Value, 6);
        AssertNear(0, 7, distance.LineStart);
        AssertNear(5, 7, distance.LineEnd);
        AssertNear(5, 5, distance.MeasuredEnd);
        Assert.Null(distance.OutsideLabel);
        var length = part.LinearDimensions[1];
        Assert.Equal(10, length.Value, 6);
        AssertNear(-1.5, 12, length.OutsideLabel!);
        Assert.Empty(part.RadialDimensions);
    }

    [Fact]
    public void Capture_TurnsLengthsAndDistancesWithARotatedProgram()
    {
        var bracket = LocatedBracket(out var nest);
        bracket.Program.Rotate(System.Math.PI / 2);

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        // (0, 7)-(5, 7) turned a quarter about the origin; the value stays the measured one.
        var distance = part.LinearDimensions[0];
        Assert.Equal(5, distance.Value, 6);
        AssertNear(-7, 0, distance.LineStart);
        AssertNear(-7, 5, distance.LineEnd);
        AssertNear(-5, 5, distance.MeasuredEnd);
        AssertNear(-12, -1.5, part.LinearDimensions[1].OutsideLabel!);
    }

    [SkippableFact]
    public void Write_PageCarriesTheSavedLengthsAndDistances()
    {
        var bracket = LocatedBracket(out var nest);
        var path = Path.Combine(directory, "located.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt), path);

        var text = ReportPdf.Text(path, 1);
        Assert.Contains("5.000\"", text);
        Assert.Contains("10.000\"", text);
    }

    private static LinearLabel Linear(double x1, double y1, double x2, double y2, double? outsideX = null) =>
        new(new PrintoutLinearDimension(new ReportPoint(x1, 5), new ReportPoint(x2, 5), new ReportPoint(x1, y1),
            new ReportPoint(x2, y2), outsideX is { } x ? new ReportPoint(x, y1) : null, x2 - x1), "S");

    private static PrintoutDrawingLayout LayoutWith(XRect area, params LinearLabel[] linears) =>
        PrintoutDimensions.Layout(Capture(NestReportTestData.CreateHoledDrawing("part", 1).Program), area, "L", "W",
            _ => new XSize(30, 9), linears: linears);

    [Fact]
    public void Dimensions_ALengthKeepsItsSavedPlace_WithTheOverallOnesOutsideIt()
    {
        var layout = LayoutWith(new XRect(100, 100, 400, 300), Linear(0, -3, 5, -3));

        var fit = layout.Fit;
        // Two extension lines, then the dimension line where it was saved.
        Assert.Equal((fit.Point(0, -3), fit.Point(5, -3)), layout.Lines[2]);
        var box = layout.Labels[0].Box;
        Assert.Equal(fit.Point(2.5, -3).X, box.X + box.Width / 2, 6);
        Assert.Equal(fit.Point(2.5, -3).Y, box.Y + box.Height / 2, 6);
        // Arrows between the extension lines, tips on the ends.
        Assert.Equal((fit.Point(0, -3), fit.Point(5, -3)), layout.Arrows[0]);
        // The extension line starts short of the measured point and runs past the line.
        Assert.Equal(fit.Point(0, 5).Y + PrintoutDimensions.ExtensionClearance, layout.Lines[0].A.Y, 6);
        Assert.Equal(fit.Point(0, -3).Y + PrintoutDimensions.ExtensionOverrun, layout.Lines[0].B.Y, 6);
        Assert.True(layout.Labels[1].Box.Top >= box.Bottom + PrintoutDimensions.LabelClearance - 1e-6);
    }

    [Theory]
    [InlineData(1.0, 1.3, null, false)] // Too short for its label: past the end away from the middle.
    [InlineData(8.7, 9.0, null, true)]
    [InlineData(1.0, 1.3, 6.0, true)] // Moved past its end in the CAD Converter.
    public void Dimensions_AValueThatDoesNotFit_SitsPastAnEndWithTheArrowsOutside(
        double from, double to, double? outside, bool pastEnd)
    {
        var layout = LayoutWith(new XRect(100, 100, 400, 300), Linear(from, 7, to, 7, outside));

        var start = layout.Fit.Point(from, 7);
        var end = layout.Fit.Point(to, 7);
        var box = layout.Labels[0].Box;
        if (pastEnd)
            Assert.True(box.Left >= end.X + PrintoutDimensions.ArrowLength);
        else
            Assert.True(box.Right <= start.X - PrintoutDimensions.ArrowLength);
        if (outside is { } x)
            Assert.Equal(layout.Fit.Point(x, 7).X, box.X + box.Width / 2, 6);
        // Tips on the ends, tails outside them.
        Assert.Equal(start, layout.Arrows[0].Tip);
        Assert.True(layout.Arrows[0].From.X < start.X);
        Assert.Equal(end, layout.Arrows[1].Tip);
        Assert.True(layout.Arrows[1].From.X > end.X);
    }

    [Theory]
    [InlineData(484, 440)] // About what a page has.
    [InlineData(220, 500)]
    [InlineData(500, 160)]
    public void Dimensions_SavedLengthsStayInsideTheArea(double width, double height)
    {
        var area = new XRect(100, 100, width, height);
        for (var x = -40.0; x <= 45; x += 1.7)
        {
            for (var y = -60.0; y <= 70; y += 5.3)
            {
                foreach (var size in new[] { 0.05, 1, 4, 30 })
                {
                    var layout = LayoutWith(area, Linear(x, y, x + size, y), Linear(x, y, x + size, y + size),
                        Linear(x, y, x + size, y, x - 3));
                    foreach (var (a, b) in layout.Lines)
                        Assert.True(Contains(area, a) && Contains(area, b), $"{x} {y} {size}: {a} {b}");
                    foreach (var label in layout.Labels)
                        Assert.True(Contains(area, label.Box), $"{x} {y} {size}: {label.Text} {label.Box}");
                }
            }
        }
    }

    private static bool Overlaps(XRect a, XRect b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    // Each saved label's center is still on its own dimension line; returns their boxes.
    private static List<XRect> AssertApartOnTheirLines(PrintoutDrawingLayout layout, IReadOnlyList<LinearLabel> linears)
    {
        var boxes = layout.Labels.Select(label => label.Box).ToList();
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var k = i + 1; k < boxes.Count; k++)
                Assert.False(Overlaps(boxes[i], boxes[k]), $"{i} {boxes[i]} and {k} {boxes[k]}");
        }
        for (var i = 0; i < linears.Count; i++)
        {
            var from = layout.Arrows[2 * i].Tip;
            var along = layout.Arrows[2 * i + 1].Tip - from;
            Assert.Equal(linears[i].Dimension.LineEnd.X - linears[i].Dimension.LineStart.X, along.X / layout.Fit.Scale, 6);
            along.Normalize();
            var center = new XPoint(boxes[i].X + boxes[i].Width / 2, boxes[i].Y + boxes[i].Height / 2) - from;
            Assert.Equal(0, along.X * center.Y - along.Y * center.X, 6);
        }
        return boxes;
    }

    [Fact]
    public void Dimensions_LinesTooCloseToTellApart_GetRowsWithTheShorterNearerThePart()
    {
        // Lines 0.1 apart, far closer than a label is tall.
        LinearLabel[] linears = [Linear(0, -3, 5, -3), Linear(0, -3.1, 6, -3.1), Linear(0, 13, 5, 13)];

        var layout = LayoutWith(new XRect(100, 100, 484, 440), linears);

        var boxes = AssertApartOnTheirLines(layout, linears);
        // The shorter one and the one near no other keep their saved place; all stay centered.
        Assert.Equal(layout.Fit.Point(0, -3), layout.Arrows[0].Tip);
        Assert.Equal(layout.Fit.Point(0, 13), layout.Arrows[4].Tip);
        Assert.Equal(layout.Fit.Point(2.5, 0).X, boxes[0].X + boxes[0].Width / 2, 6);
        Assert.Equal(layout.Fit.Point(3, 0).X, boxes[1].X + boxes[1].Width / 2, 6);
        // The longer one's line runs clear below the shorter one's label.
        Assert.True(layout.Arrows[2].Tip.Y > boxes[0].Bottom);
    }

    [Fact]
    public void Dimensions_AChainKeepsOneLine_WithNoValueOverAnArrow()
    {
        LinearLabel[] linears = [Linear(0, -3, 4, -3), Linear(4, -3, 4.3, -3)];

        var layout = LayoutWith(new XRect(100, 100, 484, 440), linears);

        // End to end they keep one line; the short one's label is past an end, over neither arrow.
        var box = AssertApartOnTheirLines(layout, linears)[1];
        Assert.Equal(layout.Fit.Point(4, -3), layout.Arrows[2].Tip);
        Assert.True(box.Left > layout.Fit.Point(4.3, -3).X || box.Right < layout.Fit.Point(4, -3).X - PrintoutDimensions.ArrowLength);
    }

    [Fact]
    public void Dimensions_DiametersThatWouldOverlap_MoveOutAlongTheirLeaders()
    {
        var geometry = Capture(NestReportTestData.CreateHoledDrawing("part", 1).Program);
        // Concentric, dimensioned at the same place.
        var radials = new[] { 1.0, 0.8 }
            .Select(radius => new RadialLabel(
                new PrintoutRadialDimension(true, new ReportPoint(5, 5), radius, 0.5, 2), "D"))
            .ToList();

        var layout = PrintoutDimensions.Layout(geometry, new XRect(100, 100, 484, 440), "L", "W",
            _ => new XSize(30, 9), radials);

        Assert.False(Overlaps(layout.Labels[0].Box, layout.Labels[1].Box));
        var leader = layout.Lines[1].B - layout.Fit.Point(5, 5);
        Assert.True(leader.Length > 2 * layout.Fit.Scale);
        Assert.Equal(-0.5, System.Math.Atan2(leader.Y, leader.X), 6); // Page Y runs down.
    }

    // Whether a radial's leader or center mark, drawn as its three or one lines, meets a box.
    private static bool LeaderMeets(PrintoutDrawingLayout layout, int firstLine, bool diameter, XRect box) =>
        layout.Lines.Skip(firstLine).Take(diameter ? 1 : 3)
            .Any(line => BendLabelPlacement.SegmentTouches(box, line.A, line.B));

    [Fact]
    public void Dimensions_ADiameterOnARadiusLeadersEnd_MovesOutAlongItsOwnLeader()
    {
        var geometry = Capture(NestReportTestData.CreateHoledDrawing("part", 1).Program);
        PrintoutDrawingLayout Layout(params RadialLabel[] radials) => PrintoutDimensions.Layout(geometry,
            new XRect(100, 100, 484, 440), "L", "W", _ => new XSize(30, 9), radials);
        var diameter = new RadialLabel(new PrintoutRadialDimension(true, new ReportPoint(5, 5), 1, 0.6, 2), "D");
        var alone = Layout(diameter);
        var saved = alone.Labels[0].Box;
        // The arc's center, where its leader ends, is on the top edge of the diameter's label.
        var top = alone.Fit.Model(new XPoint(saved.X + saved.Width / 2, saved.Top));
        var center = new ReportPoint(top.X, top.Y);
        var radius = new RadialLabel(new PrintoutRadialDimension(false, center, 1, 1.2, 2), "R");

        var layout = Layout(diameter, radius);

        Assert.Equal(alone.Fit.Scale, layout.Fit.Scale, 9);
        Assert.False(LeaderMeets(layout, 1, false, layout.Labels[0].Box));
        Assert.False(LeaderMeets(layout, 0, true, layout.Labels[1].Box));
        var leader = layout.Lines[0].B - layout.Fit.Point(5, 5);
        Assert.Equal(-0.6, System.Math.Atan2(leader.Y, leader.X), 6); // Page Y runs down.
        // The radius, clear of the diameter, keeps its place.
        Assert.Equal(layout.Fit.Point(center), layout.Lines[1].A);
        Assert.Equal(Layout(radius).Labels[0].Box, layout.Labels[1].Box);
    }

    [Fact]
    public void Dimensions_ALengthsValueUnderALeader_SlidesAlongItsLine()
    {
        var geometry = Capture(NestReportTestData.CreateHoledDrawing("part", 1).Program);
        var linear = Linear(1, 8, 9, 8);
        // Straight up from the hole, through the middle of the length's line.
        var radial = new RadialLabel(
            new PrintoutRadialDimension(true, new ReportPoint(5, 5), 1, System.Math.PI / 2, 6), "D");

        var layout = PrintoutDimensions.Layout(geometry, new XRect(100, 100, 484, 440), "L", "W",
            _ => new XSize(30, 9), [radial], [linear]);

        var box = layout.Labels[1].Box;
        Assert.False(LeaderMeets(layout, 0, true, box));
        Assert.Equal(layout.Fit.Point(5, 8).Y, box.Y + box.Height / 2, 6);
        Assert.InRange(box.X + box.Width / 2, layout.Fit.Point(1, 8).X, layout.Fit.Point(9, 8).X);
    }

    [Fact]
    public void Dimensions_CrowdedLeadersRarelyTouchAnotherValue_AndNoValuesOverlap()
    {
        var geometry = Capture(NestReportTestData.CreateHoledDrawing("part", 1).Program);
        var area = new XRect(100, 100, 484, 440);
        var random = new Random(11);
        double Next(double from, double to) => from + random.NextDouble() * (to - from);
        var met = 0;
        for (var trial = 0; trial < 400; trial++)
        {
            var radials = Enumerable.Range(0, 3).Select(i => new RadialLabel(new PrintoutRadialDimension(i > 0,
                new ReportPoint(Next(3, 7), Next(3, 7)), Next(0.3, 1), Next(0, 2 * System.Math.PI), Next(0.5, 3)), "D"))
                .ToList();
            var linears = Enumerable.Range(0, 2).Select(_ =>
            {
                var (x, y) = (Next(1, 5), Next(2, 8));
                return Linear(x, y, x + Next(1, 4), y);
            }).ToArray();

            var layout = PrintoutDimensions.Layout(geometry, area, "L", "W", _ => new XSize(30, 9), radials, linears);

            var boxes = layout.Labels.Select(label => label.Box).ToList();
            Assert.All(boxes, box => Assert.True(Contains(area, box), $"{trial}: {box}"));
            for (var i = 0; i < boxes.Count; i++)
                Assert.DoesNotContain(boxes.Skip(i + 1), other => Overlaps(boxes[i], other));
            // The radius draws lines 0-2 and the diameters 3 and 4.
            (int Line, bool Diameter)[] leaders = [(0, false), (3, true), (4, true)];
            if (Enumerable.Range(0, 5).Any(box => leaders.Where((_, i) => i != box)
                .Any(leader => LeaderMeets(layout, leader.Line, leader.Diameter, boxes[box]))))
                met++;
        }
        // Leaders keep their angle, so a few have no way clear; left alone, 119 touch one.
        Assert.InRange(met, 0, 40);
    }

    [Fact]
    public void Dimensions_CrowdedValuesNeverOverlapOnAPage()
    {
        var area = new XRect(100, 100, 484, 440);
        var random = new Random(7);
        double Next(double from, double to) => from + random.NextDouble() * (to - from);
        for (var trial = 0; trial < 400; trial++)
        {
            // Five dimensions within a label's height or so of each other, some short, some slanted.
            var (x, y) = (Next(-2, 9), Next(-3, 12));
            var linears = Enumerable.Range(0, 5).Select(_ =>
            {
                var (x1, y1) = (x + Next(-0.3, 0.3), y + Next(-0.3, 0.3));
                return Linear(x1, y1, x1 + Next(0.1, 5), y1 + (random.Next(3) == 0 ? Next(-3, 3) : 0));
            }).ToArray();

            var layout = LayoutWith(area, linears);

            AssertApartOnTheirLines(layout, linears);
            Assert.All(layout.Labels, label => Assert.True(Contains(area, label.Box), $"{trial}: {label.Box}"));
            Assert.All(layout.Lines, line => Assert.True(Contains(area, line.A) && Contains(area, line.B), $"{trial}"));
        }
    }

    private static void AssertNear(double x, double y, ReportPoint point)
    {
        Assert.Equal(x, point.X, 6);
        Assert.Equal(y, point.Y, 6);
    }

    [Fact]
    public void Capture_ReadsBendsInTheProgramFrame()
    {
        var bracket = BentBracket(out var nest);

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        Assert.True(part.Formed);
        // The degenerate bend is left out; the others move by -Source.Offset onto the part.
        Assert.Equal(2, part.Bends.Length);
        var up = part.Bends[0];
        Assert.Equal(new ReportPoint(0, 3), up.Start);
        Assert.Equal(new ReportPoint(10, 3), up.End);
        Assert.Equal("UP", up.Direction);
        Assert.Equal(90, up.Angle);
        Assert.Equal(0.03, up.Radius);
        var unknown = part.Bends[1];
        Assert.Null(unknown.Direction);
        Assert.Null(unknown.Angle);
        Assert.Null(unknown.Radius);
    }

    [Fact]
    public void Capture_TurnsBendsWithARotatedProgram()
    {
        var bracket = BentBracket(out var nest);
        bracket.Program.Rotate(System.Math.PI / 2);

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        // (0, 3)-(10, 3) turned a quarter about the origin lands on the turned part.
        Assert.Equal(-3, part.Bends[0].Start.X, 6);
        Assert.Equal(0, part.Bends[0].Start.Y, 6);
        Assert.Equal(-3, part.Bends[0].End.X, 6);
        Assert.Equal(10, part.Bends[0].End.Y, 6);
        Assert.InRange(part.Bends[0].End.X, part.Geometry.Bounds.Left - 1e-6, part.Geometry.Bounds.Right + 1e-6);
    }

    [Fact]
    public void Capture_KeepsEtchMarksApartFromTheOutline()
    {
        var nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");
        bracket.Program.Codes.Add(new RapidMove(1, 1));
        bracket.Program.Codes.Add(new LinearMove(3, 1) { Layer = LayerType.Scribe });
        bracket.Program.Codes.Add(new LinearMove(3, 2) { Layer = LayerType.Scribe });

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        var mark = Assert.Single(part.Marks);
        Assert.Equal(2, mark.Segments.Length);
        Assert.Equal(new ReportPoint(1, 1), mark.Segments[0].Start);
        Assert.Equal(new ReportPoint(3, 2), mark.Segments[1].End);
        Assert.False(part.Formed);
        Assert.Empty(part.Bends);
        Assert.DoesNotContain(part.Geometry.Contours, contour => contour.Segments.Any(segment => segment.Start == new ReportPoint(1, 1)));
    }

    [Fact]
    public void FormingDetail_CountsBendsByDirection()
    {
        var bracket = BentBracket(out var nest);
        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        Assert.Equal("2 bends: 1 up; bend lengths 10.00\" each", PartPrintoutWriter.FormingDetail(part, "in"));
        Assert.Equal("", PartPrintoutWriter.BendText(part.Bends[1], "in", PrintoutBendAngle.Both));
        // A rolled part is formed without bend lines.
        Assert.Equal("", PartPrintoutWriter.FormingDetail(part with { Bends = [], BendGroups = [] }, "in"));
    }

    [Fact]
    public void FormingDetail_CountsCollinearLinesAsOneBend()
    {
        // The bend at Y = 5 is split by the 1-radius hole at (5, 5), its second line drawn backward:
        // one bend, 8 of its 10 on material. The bend at Y = 2 is whole.
        var nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");
        bracket.Bends =
        [
            new Bend { StartPoint = new Vector(0, 5), EndPoint = new Vector(4, 5), Direction = BendDirection.Up, Angle = 90, Radius = 0.03 },
            new Bend { StartPoint = new Vector(10, 5), EndPoint = new Vector(6, 5), Direction = BendDirection.Up, Angle = 90, Radius = 0.03 },
            new Bend { StartPoint = new Vector(0, 2), EndPoint = new Vector(10, 2), Direction = BendDirection.Down, Angle = 90, Radius = 0.03 },
        ];

        var part = Assert.Single(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt).Parts);

        Assert.Equal(3, part.Bends.Length);
        Assert.Equal("2 bends: 1 up, 1 down; bend lengths 8.00\" (10.00\" span), 10.00\"",
            PartPrintoutWriter.FormingDetail(part, "in"));
        Assert.Equal("1 bend: 1 up; bend length 254.00 mm",
            PartPrintoutWriter.FormingDetail(part with { BendGroups = [new PrintoutBendGroup("UP", 254, 254)] }, "mm"));
    }

    [SkippableFact]
    public void Write_PageCarriesTheFormingNoteAndBendLabels()
    {
        var bracket = BentBracket(out var nest);
        var path = Path.Combine(directory, "formed.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt), path);

        var text = ReportPdf.Text(path, 1);
        Assert.Contains("Goes to forming.", text);
        Assert.DoesNotContain("FORMED", text);
        Assert.Contains("2 bends: 1 up; bend lengths 10.00\" each", text);
        Assert.Matches(@"UP\s+90°\s+/\s+90°\s+incl\.", text);
        Assert.Contains("Bend line (bend angle / included angle)", text);
    }

    [Theory]
    [InlineData(PrintoutBendAngle.Bend, "UP 30° R0.03\"")]
    [InlineData(PrintoutBendAngle.Included, "UP 150° incl. R0.03\"")]
    [InlineData(PrintoutBendAngle.Both, "UP 30° / 150° incl. R0.03\"")]
    public void BendText_ShowsTheChosenAngle(PrintoutBendAngle style, string expected)
    {
        // SolidWorks gives the bend angle from flat; the press brake the included angle.
        var bend = new PrintoutBend(new ReportPoint(0, 0), new ReportPoint(1, 0), "UP", 30, 0.03);

        Assert.Equal(expected, PartPrintoutWriter.BendText(bend, "in", style));
    }

    [SkippableFact]
    public void Write_IncludedAngleStyleLabelsTheIncludedAngle()
    {
        var bracket = BentBracket(out var nest);
        bracket.Bends[0].Angle = 45;
        var path = Path.Combine(directory, "included.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt)
            with
        { BendAngle = PrintoutBendAngle.Included }, path);

        var text = ReportPdf.Text(path, 1);
        Assert.Matches(@"UP\s+135°\s+incl\.", text);
        Assert.DoesNotMatch(@"UP\s+45°", text);
        Assert.Contains("Bend line (included angle)", text);
    }

    [SkippableFact]
    public void Write_UnformedPageHasNoFormingNote()
    {
        var nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");
        var path = Path.Combine(directory, "flat.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt), path);

        var text = ReportPdf.Text(path, 1);
        Assert.DoesNotContain("Goes to forming", text);
        Assert.DoesNotContain("Bend line", text);
        Assert.DoesNotContain(PartPrintoutWriter.FlippedLead, text);
    }

    [SkippableFact]
    public void Write_FlippedPartSaysItIsCutBottomSideUp()
    {
        var bracket = BentBracket(out var nest);
        bracket.IsFlipped = true;
        var path = Path.Combine(directory, "flipped.pdf");

        PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [bracket], NestReportTestData.GeneratedAt), path);

        var text = ReportPdf.Text(path, 1);
        Assert.Contains("Goes to forming.", text);
        Assert.Contains(PartPrintoutWriter.FlippedLead, text);
        Assert.Contains(PartPrintoutWriter.FlippedDetail, text);
    }

    // Bracket with an up bend along Y = 3, a bend that says nothing and a degenerate one, stored in a
    // source frame 100 right and 200 up of the program.
    private static Drawing BentBracket(out Nest nest)
    {
        nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");
        bracket.Source.Offset = new Vector(100, 200);
        bracket.Bends =
        [
            new Bend
            {
                StartPoint = new Vector(100, 203), EndPoint = new Vector(110, 203),
                Direction = BendDirection.Up, Angle = 90, Radius = 0.03,
            },
            new Bend { StartPoint = new Vector(100, 207), EndPoint = new Vector(110, 207) },
            new Bend { StartPoint = new Vector(105, 205), EndPoint = new Vector(105, 205) },
        ];
        return bracket;
    }

    // Bracket's 1-radius hole at (5, 5), its source drawn 100 right and 200 up of the program.
    private static Drawing DimensionedBracket(out Nest nest)
    {
        nest = NestReportTestData.CreateNest();
        var bracket = nest.Drawings.Single(drawing => drawing.Name == "Bracket");
        var hole = new Circle(105, 205, 1);
        var shown = new Circle(102, 202, 0.5);
        bracket.Source.Offset = new Vector(100, 200);
        bracket.SourceEntities = [hole, shown];
        bracket.EntityRoles = new() { [shown.Id] = EntityRole.Display };
        bracket.Dimensions =
        [
            new DrawingDimension { Kind = DimensionKind.Diameter, EntityId = hole.Id, Angle = System.Math.PI / 4, Offset = 0.5 },
            new DrawingDimension { Kind = DimensionKind.OverallHorizontal, Offset = -1 },
            new DrawingDimension { Kind = DimensionKind.Radius, EntityId = Guid.NewGuid(), Angle = 0, Offset = 1 },
            new DrawingDimension { Kind = DimensionKind.Radius, EntityId = shown.Id, Angle = 0, Offset = 1 },
            new DrawingDimension { Kind = DimensionKind.Radius, EntityId = hole.Id, Angle = 0, Offset = 1 },
        ];
        return bracket;
    }

    private static ReportGeometry Capture(Program program) =>
        NestReportGeometry.Capture(program, new Vector(), "test");

    private static bool Contains(XRect area, XRect rect) =>
        rect.Left >= area.Left - 1e-6 && rect.Right <= area.Right + 1e-6
        && rect.Top >= area.Top - 1e-6 && rect.Bottom <= area.Bottom + 1e-6;

    private static bool Contains(XRect area, XPoint point) => Contains(area, new XRect(point, new XSize()));

    [Fact]
    public void Write_RejectsTextTheBundledFontCannotShow()
    {
        var nest = NestReportTestData.CreateNest();
        var drawing = nest.Drawings.Single(item => item.Name == "Rotated");
        drawing.Customer = "em—dash";
        var path = Path.Combine(directory, "bad.pdf");

        var error = Assert.Throws<InvalidOperationException>(() =>
            PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, [drawing], NestReportTestData.GeneratedAt), path));

        Assert.Contains("U+2014", error.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Capture_RejectsAnEmptySelection()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            PartPrintoutBuilder.Capture(new Nest("empty"), null, NestReportTestData.GeneratedAt));
        Assert.Contains("no drawings", error.Message);
    }
}
