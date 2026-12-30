using System.Text.RegularExpressions;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Reporting;
using PdfSharp.Pdf.IO;

namespace OpenNest.Tests.Reporting;

/// <summary>Slice 2: pagination, overflow, dense labels and late failures on real PDFs.</summary>
public sealed class NestPdfLayoutTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-pdf-layout-" + Guid.NewGuid().ToString("N"));

    public NestPdfLayoutTests() => Directory.CreateDirectory(directory);

    public void Dispose() => Directory.Delete(directory, true);

    [SkippableFact]
    public void Write_MultiPlateJobHasOnePagePerPlateWithTotalsAcrossPlatesAndSameNamedReferences()
    {
        var path = Write(NestReportTestData.CreateMultiPlateNest());
        var pages = ReportPdf.Pages(path);

        Assert.Equal(5, pages.Length);
        using (var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import))
        {
            Assert.Equal((612, 792), ReportPdf.EffectiveSize(pdf.Pages[0]));
            for (var page = 1; page < 5; page++)
                Assert.Equal((792, 612), ReportPdf.EffectiveSize(pdf.Pages[page]));
        }
        var summary = pages[0];
        Assert.Matches(@"Distinct layouts:\s+4", summary);
        Assert.Matches(@"Total physical sheets:\s+7", summary);
        // Bracket 1: 2/sheet x 2 + 1 x 3 + 1 x 1 = 8. Same-named 3: 1 x 2 + 1 x 1 = 3.
        // Weights: net area x 0.125 in x 0.2836 lb/in^3; the 10 x 10 bracket has a 1 in radius hole.
        Assert.Equal(new[]
        {
            "1 Bracket\nNested 8 / 5\nEXTRA 3\nSize 10 x 10 in\nWeight (each) 3.43 lb\nWeight (total) 27.5 lb\nPlates 1-2, 4",
            "2 Rotated\nNested 3 / 1\nEXTRA 2\nSize 2 x 4 in\nWeight (each) 0.28 lb\nWeight (total) 0.85 lb\nPlates 1, 3",
            "3 Bracket\nNested 3 / 7\nSHORT 4\nSize 2 x 3 in\nWeight (each) 0.21 lb\nWeight (total) 0.64 lb\nPlates 1, 3",
            "4 Unplaced\nNested 0 / 3\nSHORT 3\nSize 1 x 2 in\nWeight (each) 0.07 lb\nPlates -",
        }, ReportPdf.PartCards(path, 2));
        Assert.DoesNotContain("Weights need", summary);
        Assert.Matches(@"3\s+30 x 60 in\s+1\s+2", summary);
        for (var plate = 1; plate <= 4; plate++)
        {
            var page = pages[plate];
            Assert.Contains($"Plate {plate} of 4", page);
            Assert.Contains($"Page {plate + 1} of 5", page);
            Assert.Contains("Nest report: Report test job", page);
        }
        Assert.Matches(@"1\s+Bracket\s+1\s+3", pages[2]);
        Assert.Matches(@"2\s+Rotated\s+1\s+1", pages[3]);
        Assert.Matches(@"3\s+Bracket\s+1\s+1", pages[3]);
        Assert.DoesNotMatch(@"(?m)^1\s+Bracket", pages[3]);
    }

    [SkippableFact]
    public void Write_ManyDrawingsAndPartsContinueTablesWithRepeatedHeadersAndNoLostRows()
    {
        var nest = NestReportTestData.CreateMultiPlateNest();
        var plate = nest.Plates[0];
        for (var i = 0; i < 70; i++)
        {
            var drawing = NestReportTestData.Rectangle($"Demand {i:D2}", 1, 1, i + 1);
            nest.Drawings.Add(drawing);
            if (i < 40)
                plate.Parts.Add(new Part(drawing, new Vector(1 + i % 20 * 2.2, 14 + i / 20 * 2.2)));
        }
        var path = Write(nest);
        var pages = ReportPdf.Pages(path);
        var total = pages.Length;

        var summaryPages = pages.TakeWhile(page => !page.Contains("Plate 1 of 4")).ToList();
        Assert.True(summaryPages.Count >= 2, $"summary pages: {summaryPages.Count}");
        // Every card exactly once, in ID order, and no card is split across pages.
        var cards = ReportPdf.PartCards(path);
        Assert.Equal(Enumerable.Range(1, 74).Select(id => id.ToString()),
            cards.Select(card => card.Split(' ', '\n')[0]));
        // Placements first (4-43 on plate 1), then unplaced demand by ordinal name.
        Assert.Matches(@"^43 Demand 39\nNested 2 / 40\nSHORT 38\nSize 1 x 1 in\n(?:.*\n)+Plates 1$", cards[42]);
        Assert.Matches(@"^73 Demand 69\nNested 0 / 70\nSHORT 70\n(?:.*\n)+Plates -$", cards[72]);
        Assert.Matches(@"^74 Unplaced\nNested 0 / 3\nSHORT 3\n(?:.*\n)+Plates -$", cards[73]);

        var platePages = pages.Where(page => page.Contains("Plate 1 of 4")).ToList();
        Assert.True(platePages.Count >= 2, $"plate 1 pages: {platePages.Count}");
        Assert.All(platePages, page => Assert.Contains("Nest report: Report test job", page));
        // Every page carrying plate-table rows repeats the table heading.
        var tablePages = platePages.Where(page => Regex.IsMatch(page, @"(?m)^\d+\s+Demand \d{2}\s+1\s+2\b")).ToList();
        Assert.True(tablePages.Count >= 2, $"plate table pages: {tablePages.Count}");
        Assert.All(tablePages, page => Assert.Matches(@"ID\s+Drawing\s+Parts per plate\s+Total \(2 plates\)", page));
        var plateText = string.Join("\n", platePages);
        for (var i = 0; i < 40; i++)
            Assert.Matches($@"{i + 4}\s+Demand {i:D2}\s+1\s+2", plateText);
        Assert.DoesNotContain("Demand 40", plateText);
        for (var page = 1; page <= total; page++)
            Assert.Contains($"Page {page} of {total}", pages[page - 1]);
    }

    [SkippableFact]
    public void Write_TenDrawingsFitOnePlatePageEvenWithCutTimeAndARemovedClamp()
    {
        var nest = new Nest("Ten drawings")
        {
            Material = new Material("Stainless Steel", "304", 0.289),
            Thickness = 0.135,
            Units = Units.Inches,
        };
        // A 48 x 96 sheet fills the diagram's full height, the worst case for the parts table.
        var plate = new Plate(48, 96) { Quantity = 1, PartSpacing = 0.25 };
        for (var i = 0; i < 10; i++)
        {
            var drawing = NestReportTestData.Rectangle($"Part {i + 1:D2}", 4, 4);
            nest.Drawings.Add(drawing);
            plate.Parts.Add(new Part(drawing, new Vector(2 + i * 6, 10)));
        }
        plate.SetClampRail(new ClampRail(3, 1.5, [6, 24, 44]));
        Assert.True(plate.SetClampRemoved("clamp-2", true));
        nest.Plates.Add(plate);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        snapshot = snapshot with { Plates = [snapshot.Plates[0] with { CutTime = TimeSpan.FromMinutes(12) }] };
        var path = Path.Combine(directory, "ten.report.pdf");
        NestPdfWriter.Write(snapshot, path);

        var pages = ReportPdf.Pages(path);
        Assert.Equal(2, pages.Length);
        var platePage = pages[1];
        Assert.Contains("Est. cut time:", platePage);
        Assert.Contains("A dashed rectangle crossed out is a clamp to remove before cutting.", platePage);
        for (var i = 1; i <= 10; i++)
            Assert.Matches($@"(?m)(?:^|\s){i}\s+Part {i:D2}\s+1\s+1(?:\s|$)", platePage);
    }

    [Fact]
    public void DiagramHeights_GrowIntoTheRoomAShortPartsTableLeaves()
    {
        double Height(int drawings)
        {
            var nest = new Nest("Heights") { Units = Units.Inches };
            var plate = new Plate(60, 96) { Quantity = 1 };
            for (var i = 0; i < drawings; i++)
            {
                var drawing = NestReportTestData.Rectangle($"Part {i:D2}", 1, 1);
                nest.Drawings.Add(drawing);
                plate.Parts.Add(new Part(drawing, new Vector(1 + i % 40 * 2, 1 + i / 40 * 2)));
            }
            nest.Plates.Add(plate);
            var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
            // Rendering also proves the grown diagram still shares its page with the whole table.
            Write(nest);
            return Assert.Single(NestPdfWriter.DiagramHeights(snapshot));
        }

        ReportFonts.Initialize();
        var two = Height(2);
        var ten = Height(10);

        Assert.True(two > ten, $"2 drawings: {two}, 10 drawings: {ten}");
        Assert.True(ten > 265, $"10 drawings: {ten}");
        // Too many rows for one page: the diagram keeps its least height and the table continues.
        Assert.Equal(265, Height(80));
    }

    [SkippableTheory]
    [InlineData(0, 2)]
    [InlineData(3, 4)] // Seven drawings have the standard, narrower cards.
    public void Write_LongNamesAndNotesWrapWithoutLosingTextOrOverflowingColumns(int moreDrawings,
        int cardsPerRow)
    {
        var nest = NestReportTestData.CreateMultiPlateNest();
        var longName = "PN-" + string.Concat(Enumerable.Repeat("ABCDEFGHIJ", 7)) + " revision C with long description";
        nest.Plates[0].Parts[2].BaseDrawing.Name = longName;
        nest.Notes = string.Join(" ", Enumerable.Range(0, 900).Select(i => $"note{i}"));
        nest.Customer = "Customer " + string.Concat(Enumerable.Repeat("X", 120));
        for (var i = 0; i < moreDrawings; i++)
            nest.Drawings.Add(NestReportTestData.Rectangle($"More{i}", 2, 2));
        var path = Write(nest);
        var pages = ReportPdf.Pages(path);

        var all = string.Join("\n", pages);
        var notes = Regex.Matches(all, @"note(\d+)").Select(match => int.Parse(match.Groups[1].Value)).ToList();
        Assert.Equal(Enumerable.Range(0, 900), notes);
        Assert.Contains(string.Concat(Enumerable.Repeat("X", 120)), Regex.Replace(all, @"\s+", ""));
        // The long drawing name wraps inside its card (words past the card edge are not
        // collected) and inside its plate-table column.
        var card = ReportPdf.PartCards(path, cardsPerRow)[1].Split('\n');
        var nested = Array.IndexOf(card, "Nested 3 / 1");
        Assert.True(nested > 1, "the long name should need several card lines");
        Assert.Equal("2" + longName.Replace(" ", ""), string.Concat(card[..nested]).Replace(" ", ""));
        // The other cards in the row leave the same room, so their details stay level.
        var labels = ReportPdf.Words(path, Array.FindIndex(pages, page => page.Contains("EXTRA 2")) + 1)
            .Where(word => word.Text == "Nested")
            .OrderBy(word => word.Top).Take(cardsPerRow).ToList();
        Assert.Equal(cardsPerRow, labels.Count);
        Assert.All(labels, label => Assert.Equal(labels[0].Top, label.Top, 1));
        var platePage = Array.FindIndex(pages, page => page.Contains("Plate 1 of 4"));
        Assert.Equal(longName.Replace(" ", ""), ColumnText(path, platePage + 1, "Drawing", "Parts", "2"));
    }

    [SkippableFact]
    public void Write_PartCardsShowACompletePartWithoutStatusAndAlignValuesRight()
    {
        var nest = new Nest("Card facts") { Units = Units.Inches };
        var complete = NestReportTestData.Rectangle("Complete", 2, 3, 1);
        var large = NestReportTestData.Rectangle("Large order", 1, 1, 123456);
        nest.Drawings.Add(complete);
        nest.Drawings.Add(large);
        var plate = new Plate(24, 48) { Quantity = 1 };
        plate.Parts.Add(new Part(complete, new Vector(1, 1)));
        nest.Plates.Add(plate);
        var path = Write(nest);

        Assert.Equal(new[]
        {
            "1 Complete\nNested 1 / 1\nSize 3 x 2 in\nWeight (each) -",
            "2 Large order\nNested 0 / 123456\nSHORT 123456\nSize 1 x 1 in\nWeight (each) -",
        }, ReportPdf.PartCards(path, 2));
        // Each line's last word ends at its card's right edge: the text starts at CardLeft and
        // the card's width includes 3 pt of padding on both sides.
        var cardWidth = ReportPdf.CardWidth(2);
        var right = ReportPdf.CardLeft + cardWidth - 6;
        var words = ReportPdf.Words(path, 1).Where(word => word.Right <= right + 1).ToList();
        foreach (var label in new[] { "Nested", "Size", "Weight" })
        {
            var top = words.Last(word => word.Text == label && word.Left < ReportPdf.CardLeft + 5).Top;
            Assert.InRange(words.Where(word => System.Math.Abs(word.Top - top) < 1).Max(word => word.Right), right - 2, right);
        }
        // A value's second line keeps to the right edge too.
        var counts = ReportPdf.Words(path, 1).Where(word => word.Text.EndsWith("123456", StringComparison.Ordinal))
            .MaxBy(word => word.Top);
        var secondRight = right + cardWidth + ReportPdf.CardGap;
        Assert.InRange(counts.Right, secondRight - 2, secondRight);
    }

    [SkippableTheory]
    [InlineData(1, 2, 200)]
    [InlineData(2, 2, 200)]
    [InlineData(3, 2, 120)]
    [InlineData(4, 2, 120)]
    [InlineData(6, 2, 120)]
    [InlineData(7, 4, 50)]
    public void Write_FewDrawingsGetLargerCardsOnTheFirstPage(int drawings, int cardsPerRow,
        double pictureHeight)
    {
        var path = Write(CardNest(drawings, 10, 10));

        Assert.Equal(2, ReportPdf.Pages(path).Length);
        Assert.Equal(drawings, ReportPdf.PartCards(path, cardsPerRow).Count);
        AssertCards(path, System.Math.Min(drawings, cardsPerRow), cardsPerRow, pictureHeight);
    }

    [SkippableFact]
    public void Write_LargerCardsShrinkTheirPicturesToStayOnTheFirstPage()
    {
        // Three rows of cards, each three lines taller: SHORT, the total weight and the plates.
        var nest = CardNest(6, 10, 10);
        nest.Thickness = 0.125;
        nest.Material = new Material("Steel", "A36", 0.2836);
        nest.Plates.Add(CopyOf(nest.Plates[0]));
        foreach (var drawing in nest.Drawings)
            drawing.Quantity.Required = 5;
        var path = Write(nest);

        Assert.Equal(3, ReportPdf.Pages(path).Length);
        Assert.All(ReportPdf.PartCards(path, 2), card => Assert.Contains("Weight (total)", card));
        AssertCards(path, 2, 2, 90);
    }

    [SkippableTheory]
    [InlineData(2, 20, 1, 200)] // Room for the tallest pictures below the plates table.
    [InlineData(2, 28, 1, 80)] // Less room: shorter pictures, still on the first page.
    [InlineData(2, 50, 2, 200)] // No room: the cards move to the next page and fill it.
    [InlineData(6, 40, 2, 120)]
    public void Write_CardsUseTheRoomALongPlatesTableLeaves(int drawings, int plates, int page,
        double pictureHeight)
    {
        var nest = CardNest(drawings, 10, 10);
        while (nest.Plates.Count < plates)
            nest.Plates.Add(CopyOf(nest.Plates[0]));
        var path = Write(nest);

        Assert.Equal(page + plates, ReportPdf.Pages(path).Length);
        Assert.Equal(drawings, ReportPdf.PartCards(path, 2).Count);
        AssertCards(path, 2, 2, pictureHeight, page);
    }

    private static Plate CopyOf(Plate source)
    {
        var plate = new Plate(source.Size) { Quantity = 1 };
        foreach (var part in source.Parts)
            plate.Parts.Add(new Part(part.BaseDrawing, part.Location));
        return plate;
    }

    [SkippableFact]
    public void Write_LargerCardsThatWouldNeedAnotherPageKeepTheStandardSize()
    {
        var nest = CardNest(6, 10, 10);
        nest.Notes = string.Join("\n", Enumerable.Range(1, 24).Select(line => $"note{line}"));
        var path = Write(nest);

        Assert.Equal(2, ReportPdf.Pages(path).Length);
        AssertCards(path, 4, 4, 50);
    }

    [SkippableFact]
    public void Write_LargerCardsOfLongLowPartsLeaveNoBlankAroundThePicture()
    {
        // 256 pt across a 60 x 20 part needs 85.3 pt of height, plus the 2 pt margins.
        AssertCards(Write(CardNest(2, 60, 20)), 2, 2, 89.3);
        AssertCards(Write(CardNest(2, 60, 1)), 2, 2, 50);
    }

    private static Nest CardNest(int drawings, double length, double width)
    {
        var nest = new Nest("Card sizes") { Units = Units.Inches };
        var plate = new Plate(60, 400) { Quantity = 1 };
        for (var i = 0; i < drawings; i++)
        {
            var drawing = NestReportTestData.Rectangle($"Part{i + 1}", length, width);
            nest.Drawings.Add(drawing);
            plate.Parts.Add(new Part(drawing, new Vector(1 + i * (length + 1), 1)));
        }
        nest.Plates.Add(plate);
        return nest;
    }

    /// <summary>The first row's cards sit on their grid, picture between name and counts.</summary>
    private static void AssertCards(string path, int inFirstRow, int cardsPerRow,
        double pictureHeight, int page = 1)
    {
        var words = ReportPdf.Words(path, page);
        for (var column = 0; column < inFirstRow; column++)
        {
            var pitch = ReportPdf.CardWidth(cardsPerRow) + ReportPdf.CardGap;
            var left = ReportPdf.CardLeft + column * pitch;
            var name = words.Single(word => word.Text == $"Part{column + 1}");
            var nested = words
                .Where(word => word.Text == "Nested" && System.Math.Abs(word.Left - left) < 5)
                .MinBy(word => word.Top);
            Assert.Equal("Nested", nested.Text);
            // The picture has 2 pt of space on both sides; the rest is the text's own line spacing.
            Assert.InRange(nested.Top - name.Bottom, pictureHeight + 2, pictureHeight + 8);
        }
    }

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Write_MillimeterJobInEveryQuadrantDrawsInsideTheSheetOutline(int quadrant)
    {
        var nest = NestReportTestData.CreateMultiPlateNest();
        nest.Units = Units.Millimeters;
        nest.Thickness = 3;
        foreach (var plate in nest.Plates)
        {
            plate.Quadrant = quadrant;
            // Move every placement (and cutoff) into the sheet's own quadrant.
            var bounds = plate.BoundingBox(false);
            foreach (var part in plate.Parts)
                part.Offset(bounds.Left, bounds.Bottom);
        }
        var path = Write(nest);
        var pages = ReportPdf.Pages(path);

        Assert.Equal(5, pages.Length);
        // Values carry their own units; the plate page's rulers show theirs in the corner.
        Assert.DoesNotContain("Units:", pages[0]);
        Assert.Contains("3 mm", pages[0]);
        Assert.Matches(@"(?m)^mm -?\d", pages[1]);
        Assert.Matches(@"24 x 48 mm", pages[2]);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var stream = ReportPdf.ContentStreams(pdf.Pages[1]).Last();
        stream = stream[(stream.IndexOf("W* n", StringComparison.Ordinal) + 4)..];
        var sheet = Regex.Match(stream, @"([-\d.]+) ([-\d.]+) ([-\d.]+) ([-\d.]+) re\s+S");
        Assert.True(sheet.Success);
        double Value(int group) => double.Parse(sheet.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
        var (left, top, width, height) = (Value(1), Value(2), Value(3), Value(4));
        var points = Regex.Matches(stream, @"(?m)^([-\d.]+) ([-\d.]+) [ml]$")
            .Select(match => (X: double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                Y: double.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)))
            .ToList();
        Assert.NotEmpty(points);
        Assert.All(points, point =>
        {
            Assert.InRange(point.X, left - 1e-3, left + width + 1e-3);
            Assert.InRange(point.Y, top - 1e-3, top + height + 1e-3);
        });
    }

    [SkippableFact]
    public void Write_TinyRepeatedPartsShareOneDottedGroupOnThePlatePage()
    {
        var nest = NestReportTestData.CreateDenseNest();
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);
        var group = Assert.Single(plan.Groups);
        Assert.Equal("2", group.Label.Id);
        Assert.Equal(Enumerable.Range(2, 24), group.Parts.Order());
        Assert.Equal(2, plan.Labels.Count);
        Assert.DoesNotContain(plan.Labels, label => label.Id == "2");
        Assert.All(group.Parts, index => Assert.True(group.Boundary.Contains(plan.Fit.Rect(snapshot.Plates[0].Parts[index].Geometry.Bounds))));
        Assert.False(group.Boundary.IntersectsWith(group.Label.Box));
        var labels = plan.Labels.Append(group.Label).ToList();
        var font = NestReportDiagram.LabelFont();
        foreach (var label in labels)
        {
            Assert.True(label.Box.Width >= ReportText.Size(label.Id, font).Width);
            Assert.True(new PdfSharp.Drawing.XRect(0, 0, 720, 265).Contains(label.Box));
            Assert.DoesNotContain(labels, other => other != label && other.Box.IntersectsWith(label.Box));
        }
        var path = Write(nest);
        var pages = ReportPdf.Pages(path);
        Assert.Equal(2, pages.Length);
        Assert.DoesNotContain("detail", pages[1]);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var diagram = ReportPdf.ContentStreams(pdf.Pages[1]).Last();
        Assert.Matches(@"\[0\.6 1\.8\]\s*0\s+d", diagram);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_GroupDoesNotEncloseUnrelatedPartsOrCutoffs(bool cutoff)
    {
        var nest = NestReportTestData.CreateDenseNest();
        var drawing = NestReportTestData.Rectangle("Obstacle", 0.1, 0.1);
        drawing.IsCutOff = cutoff;
        nest.Plates[0].Parts.Add(new Part(drawing, new Vector(63.2, 31.2)));
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);
        Assert.Empty(plan.Groups);
        // The washers stay unlabeled; a lone obstacle part gets its ID on a leader.
        Assert.DoesNotContain(plan.Labels, label => label.Id == "2");
        Assert.Equal(cutoff ? 2 : 3, plan.Labels.Count);
    }

    [Fact]
    public void Plan_GroupNestedInsideALargerPartsCutoutIsStillLabeled()
    {
        // A frame whose cutout holds the washer cluster: its bounding box covers the group, but
        // its material does not, so the group outline and ID are still clear.
        var nest = NestReportTestData.CreateDenseNest();
        var frame = new Program();
        frame.Codes.Add(new RapidMove(0, 0));
        frame.Codes.Add(new LinearMove(0, 30));
        frame.Codes.Add(new LinearMove(40, 30));
        frame.Codes.Add(new LinearMove(40, 0));
        frame.Codes.Add(new LinearMove(0, 0));
        frame.Codes.Add(new RapidMove(5, 5));
        frame.Codes.Add(new LinearMove(35, 5));
        frame.Codes.Add(new LinearMove(35, 25));
        frame.Codes.Add(new LinearMove(5, 25));
        frame.Codes.Add(new LinearMove(5, 5));
        nest.Plates[0].Parts.Add(new Part(new Drawing("Frame", frame), new Vector(50, 20)));
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);
        var group = Assert.Single(plan.Groups);
        Assert.Equal("2", group.Label.Id);
        Assert.Equal(24, group.Parts.Count);
        var frameBox = plan.Fit.Rect(snapshot.Plates[0].Parts[^1].Geometry.Bounds);
        Assert.True(frameBox.Contains(group.Boundary));
        Assert.True(frameBox.Contains(group.Label.Box));
    }

    [Fact]
    public void Plan_SeparatedClustersOfTheSamePartGetSeparateGroups()
    {
        var nest = NestReportTestData.CreateDenseNest();
        var plate = nest.Plates[0];
        for (var i = 14; i < 26; i++)
            plate.Parts[i].Offset(25, 0);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);
        Assert.Equal(2, plan.Groups.Count);
        Assert.All(plan.Groups, group => Assert.Equal(12, group.Parts.Count));
        Assert.False(plan.Groups[0].Boundary.IntersectsWith(plan.Groups[1].Boundary));
    }

    [Fact]
    public void Plan_NeighboringClustersOfDifferentPartsOneSpacingApartAreBothGrouped()
    {
        // A second washer drawing (another ID) packed one part spacing to the right of the first
        // cluster: their outlines must not meet, or the second group and its ID were dropped.
        var nest = NestReportTestData.CreateDenseNest();
        var plate = nest.Plates[0];
        var other = new Drawing("Other washer", NestReportTestData.HoledSquare(1, 0.25));
        nest.Drawings.Add(other);
        var right = plate.Parts.Max(part => part.BoundingBox.Right);
        for (var row = 0; row < 4; row++)
            plate.Parts.Add(new Part(other, new Vector(right + plate.PartSpacing, 30 + row * 1.5)));
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);

        Assert.Equal(2, plan.Groups.Count);
        Assert.Equal(["2", "3"], plan.Groups.Select(group => group.Label.Id).Order());
        Assert.False(plan.Groups[0].Boundary.IntersectsWith(plan.Groups[1].Boundary));
        foreach (var group in plan.Groups)
            Assert.All(group.Parts, index => Assert.True(group.Boundary.Contains(
                plan.Fit.Rect(snapshot.Plates[0].Parts[index].Geometry.Bounds))));
    }

    [Fact]
    public void Plan_RingTooNarrowForItsIdIsLabeledInItsHole()
    {
        // A 6.5 in plate with a 4.56 in hole on a 60 x 96 sheet: the ring of material is ~5 pt wide
        // at overview scale, too narrow for the ID, but the empty hole has plenty of room.
        var nest = new Nest("Ring test") { Units = Units.Inches };
        var ring = new Drawing("Ring", NestReportTestData.HoledSquare(6.5, 2.28));
        nest.Drawings.Add(ring);
        var plate = new Plate(60, 96) { Quantity = 1, PartSpacing = 0.25 };
        plate.Parts.Add(new Part(ring, new Vector(80, 50)));
        nest.Plates.Add(plate);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);

        var label = Assert.Single(plan.Labels);
        Assert.Empty(plan.Groups);
        Assert.Null(label.Anchor);
        var center = plan.Fit.Model(new PdfSharp.Drawing.XPoint(label.Box.X + label.Box.Width / 2, label.Box.Y + label.Box.Height / 2));
        var bounds = snapshot.Plates[0].Parts[0].Geometry.Bounds;
        Assert.InRange(center.X - (bounds.Left + bounds.Right) / 2, -0.5, 0.5);
        Assert.InRange(center.Y - (bounds.Bottom + bounds.Top) / 2, -0.5, 0.5);
    }

    [Fact]
    public void Plan_PackedStripsAHairThinnerThanTheirIdsAreEachLabeled()
    {
        // 13 x 1 in bars packed 0.25 in apart on a 24 x 72 sheet are 9.6 pt tall,
        // just under the 10 pt ID, and two drawings share rows, so neither a same-ID group nor a
        // leader could reach most of them and the middle of the sheet went unlabeled.
        var nest = new Nest("Packed strips") { Units = Units.Inches };
        var a = NestReportTestData.Rectangle("Strip A", 13, 1);
        var b = NestReportTestData.Rectangle("Strip B", 13, 1);
        nest.Drawings.Add(a);
        nest.Drawings.Add(b);
        var plate = new Plate(24, 72) { Quantity = 1, PartSpacing = 0.25 };
        for (var row = 0; row < 6; row++)
            for (var column = 0; column < 5; column++)
                plate.Parts.Add(new Part((row + (column == 4 ? 1 : 0)) % 2 == 0 ? a : b,
                    new Vector(1 + column * 13.25, 1 + row * 1.25)));
        nest.Plates.Add(plate);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);

        var parts = snapshot.Plates[0].Parts;
        Assert.Equal(Enumerable.Range(0, parts.Length), plan.Labels.Select(label => label.Part).Order());
        Assert.All(plan.Labels, label =>
        {
            Assert.Null(label.Anchor);
            // The ID sits on its own bar, overhanging it by at most the clearance, and touches no other.
            var own = plan.Fit.Rect(parts[label.Part].Geometry.Bounds);
            own.Inflate(1.5, 1.5);
            Assert.True(own.Contains(label.Box));
            for (var other = 0; other < parts.Length; other++)
                if (other != label.Part)
                    Assert.False(label.Box.IntersectsWith(plan.Fit.Rect(parts[other].Geometry.Bounds)));
        });
    }

    [Fact]
    public void DrawingColors_AreDistinctUntilThePaletteRepeatsAndFollowIdOrder()
    {
        var nest = new Nest("Colors") { Units = Units.Inches };
        var plate = new Plate(48, 96) { Quantity = 1 };
        for (var i = 0; i < 14; i++)
        {
            var drawing = NestReportTestData.Rectangle($"Part {i:D2}", 2, 2);
            nest.Drawings.Add(drawing);
            plate.Parts.Add(new Part(drawing, new Vector(1 + i * 3, 1)));
        }
        nest.Plates.Add(plate);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var colors = NestPdfWriter.DrawingColors(snapshot);
        var ordered = snapshot.Drawings.Select(drawing => colors[drawing.Id]).ToList();

        Assert.Equal(12, ordered.Take(12).Distinct().Count());
        Assert.Equal(ordered[0], ordered[12]);
        Assert.Equal(ordered[1], ordered[13]);
    }

    [Fact]
    public void Plan_PartsTooThinForTheirIdsGetLeaderLabelsBesideThem()
    {
        // A 0.5 x 20 in strip and a 1 in wide half ring on a 48 x 96 sheet are a
        // few points wide at overview scale. The strip was left unlabeled; the ring's ID went in
        // its open side, off the part, with nothing tying it to the ring.
        var nest = new Nest("Thin parts") { Units = Units.Inches };
        var strip = NestReportTestData.Rectangle("Strip", 0.5, 20);
        var ring = new Drawing("Half ring", HalfRing(outer: 10, inner: 9));
        var block = NestReportTestData.Rectangle("Block", 30, 20);
        nest.Drawings.Add(strip);
        nest.Drawings.Add(ring);
        nest.Drawings.Add(block);
        var plate = new Plate(48, 96) { Quantity = 1, PartSpacing = 0.25 };
        plate.Parts.Add(new Part(block, new Vector(1, 1)));
        plate.Parts.Add(new Part(strip, new Vector(40, 1)));
        plate.Parts.Add(new Part(ring, new Vector(30, 24)));
        nest.Plates.Add(plate);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);

        Assert.Equal(3, plan.Labels.Count);
        Assert.Empty(plan.Groups);
        Assert.Null(plan.Labels.Single(label => label.Part == 0).Anchor);
        var parts = snapshot.Plates[0].Parts;
        foreach (var index in new[] { 1, 2 })
        {
            var label = plan.Labels.Single(label => label.Part == index);
            var anchor = plan.Fit.Model(Assert.NotNull(label.Anchor));
            var bounds = parts[index].Geometry.Bounds;
            Assert.InRange(anchor.X, bounds.Left, bounds.Right);
            Assert.InRange(anchor.Y, bounds.Bottom, bounds.Top);
            // The ID sits off the material, clear of the other parts, a short leader away.
            foreach (var other in new[] { 0, 1 })
                Assert.False(label.Box.IntersectsWith(plan.Fit.Rect(parts[other].Geometry.Bounds)));
            var center = plan.Fit.Model(new PdfSharp.Drawing.XPoint(label.Box.X + label.Box.Width / 2, label.Box.Y + label.Box.Height / 2));
            var radius = System.Math.Sqrt(System.Math.Pow(center.X - 40, 2) + System.Math.Pow(center.Y - 34, 2));
            Assert.False(radius is >= 9 and <= 10, "The ID covers the ring's band.");
            var nearX = System.Math.Clamp(label.Anchor!.Value.X, label.Box.Left, label.Box.Right);
            var nearY = System.Math.Clamp(label.Anchor.Value.Y, label.Box.Top, label.Box.Bottom);
            Assert.InRange(System.Math.Sqrt(System.Math.Pow(nearX - label.Anchor.Value.X, 2)
                + System.Math.Pow(nearY - label.Anchor.Value.Y, 2)), 0, 4 * label.Box.Height);
        }
        // Every anchor lies in its own part's band: the ring's is between its two radii.
        var ringAnchor = plan.Fit.Model(plan.Labels.Single(label => label.Part == 2).Anchor!.Value);
        Assert.InRange(System.Math.Sqrt(System.Math.Pow(ringAnchor.X - 40, 2) + System.Math.Pow(ringAnchor.Y - 34, 2)), 9, 10);
        Assert.True(ringAnchor.X >= 40);
    }

    [SkippableTheory]
    [InlineData(0.5, true)]
    [InlineData(3, false)]
    public void Write_LeaderLabelDrawsADotOnThePart(double width, bool leader)
    {
        var nest = new Nest("Strip") { Units = Units.Inches };
        var strip = NestReportTestData.Rectangle("Strip", width, 20);
        nest.Drawings.Add(strip);
        var plate = new Plate(48, 96) { Quantity = 1 };
        plate.Parts.Add(new Part(strip, new Vector(40, 1)));
        nest.Plates.Add(plate);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        Assert.Equal(leader, Assert.Single(NestReportDiagram.Plan(snapshot.Plates[0], 720, 265).Labels).Anchor != null);

        var path = Write(nest);

        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var diagram = ReportPdf.ContentStreams(pdf.Pages[1]).Last();
        // Nothing else on this all-straight plate draws a curve: only the leader's anchor dot.
        Assert.Equal(leader, Regex.IsMatch(diagram, @"(?m)\sc\s*$"));
    }

    [Fact]
    public void Plan_LoneTinyPartGetsALeaderButAnUngroupableClusterDoesNot()
    {
        // The dense nest's washer cluster cannot be grouped around the obstacle: its washers stay
        // unlabeled rather than each sprouting a leader. A lone washer elsewhere gets one.
        var nest = NestReportTestData.CreateDenseNest();
        nest.Plates[0].Parts.Add(new Part(NestReportTestData.Rectangle("Obstacle", 0.1, 0.1), new Vector(63.2, 31.2)));
        var lone = new Drawing("Lone washer", NestReportTestData.HoledSquare(1, 0.25));
        nest.Drawings.Add(lone);
        nest.Plates[0].Parts.Add(new Part(lone, new Vector(80, 80)));
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);

        Assert.Empty(plan.Groups);
        Assert.DoesNotContain(plan.Labels, label => label.Id == "2");
        var leader = Assert.Single(plan.Labels, label => label.Part == snapshot.Plates[0].Parts.Length - 1);
        Assert.NotNull(leader.Anchor);
    }

    /// <summary>The right half of a ring centered at (<paramref name="outer"/>, <paramref name="outer"/>).</summary>
    private static Program HalfRing(double outer, double inner)
    {
        var center = new Vector(outer, outer);
        var program = new Program();
        program.Codes.Add(new RapidMove(outer, 2 * outer));
        program.Codes.Add(new ArcMove(new Vector(outer, 0), center, RotationType.CW));
        program.Codes.Add(new LinearMove(outer, outer - inner));
        program.Codes.Add(new ArcMove(new Vector(outer, outer + inner), center, RotationType.CCW));
        program.Codes.Add(new LinearMove(outer, 2 * outer));
        return program;
    }

    [SkippableFact]
    public void Write_LabelOnHoledPartAvoidsTheHole()
    {
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateNest(), NestReportTestData.GeneratedAt);
        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);
        var label = plan.Labels.First(label => label.Part == 0);
        var hole = snapshot.Plates[0].Parts[0].Geometry.Contours.SelectMany(c => c.Segments).Single(s => s.Center != null);
        var holeBox = plan.Fit.Rect(new ReportBounds(hole.Center!.X - hole.Radius, hole.Center.Y - hole.Radius,
            hole.Center.X + hole.Radius, hole.Center.Y + hole.Radius));
        Assert.False(label.Box.IntersectsWith(holeBox));
    }

    [Fact]
    public void Plan_LabelsSitAtThePolyLabelPoleLikePlateView()
    {
        // L-shape: the bounding-box center lies in the notch, outside the material.
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        foreach (var (x, y) in new[] { (10.0, 0.0), (10, 2), (2, 2), (2, 10), (0, 10), (0, 0) })
            program.Codes.Add(new LinearMove(x, y));
        var nest = new Nest("L test") { Units = Units.Inches };
        var drawing = new Drawing("L bracket", program);
        nest.Drawings.Add(drawing);
        var plate = new Plate(24, 48) { Quantity = 1 };
        plate.Parts.Add(new Part(drawing, new Vector(4, 4)));
        plate.Parts.Add(new Part(NestReportTestData.CreateHoledDrawing("Holed", 1), new Vector(20, 4)));
        nest.Plates.Add(plate);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);

        foreach (var label in plan.Labels)
        {
            var geometry = snapshot.Plates[0].Parts[label.Part].Geometry;
            var origin = new Vector(geometry.Bounds.Left, geometry.Bounds.Bottom);
            var rings = geometry.Contours.Select(contour => ClipperBridge.Flatten(ToShape(contour),
                NestReportDiagram.ChordTolerance(geometry.Bounds), circumscribe: false))
                .OrderByDescending(ring => ring.Area()).ToList();
            foreach (var ring in rings)
                ring.Offset(-origin.X, -origin.Y);
            var pole = PolyLabel.Find(rings[0], rings.Skip(1).ToList(), NestReportDiagram.PolePrecision(geometry.Bounds));
            var expected = plan.Fit.Point(pole.X + origin.X, pole.Y + origin.Y);
            // Pole of the placement-independent copy, to within the search precision.
            var tolerance = NestReportDiagram.PolePrecision(geometry.Bounds) * plan.Fit.Scale;
            Assert.InRange(label.Box.X + label.Box.Width / 2 - expected.X, -tolerance, tolerance);
            Assert.InRange(label.Box.Y + label.Box.Height / 2 - expected.Y, -tolerance, tolerance);
        }
        var l = plan.Labels.Single(label => label.Part == 0);
        var center = plan.Fit.Model(new PdfSharp.Drawing.XPoint(l.Box.X + l.Box.Width / 2, l.Box.Y + l.Box.Height / 2));
        // The pole of this L is in its corner square, about 1.17 in from both outer edges.
        Assert.InRange(center.X - 4, 0.9, 1.4);
        Assert.InRange(center.Y - 4, 0.9, 1.4);
    }

    [Fact]
    public void Plan_EtchMarkUnderALabelGivesItAWhiteBoxWithoutMovingAnyLabel()
    {
        DiagramView Plan(bool etch) => NestReportDiagram.Plan(NestReportBuilder.Capture(
            NestReportTestData.CreateEtchedNest(etch), NestReportTestData.GeneratedAt).Plates[0], 720, 265);
        var etched = Plan(etch: true);
        var bare = Plan(etch: false);

        // Marks are not obstacles: the view, every label's place and the groups stay as they were.
        Assert.Equal(bare.Fit, etched.Fit);
        Assert.Equal(bare.Labels.Select(label => (label.Part, label.Id, label.Box, label.Anchor)),
            etched.Labels.Select(label => (label.Part, label.Id, label.Box, label.Anchor)));
        Assert.Empty(etched.Groups);
        Assert.Equal(3, etched.Labels.Count);
        Assert.All(bare.Labels, label => Assert.False(label.Backed));
        // The etch line runs through the middle of both etched plates, under their IDs.
        Assert.True(etched.Labels.Single(label => label.Part == 0).Backed);
        Assert.True(etched.Labels.Single(label => label.Part == 1).Backed);
        Assert.False(etched.Labels.Single(label => label.Part == 2).Backed);
    }

    [Fact]
    public void Chords_FollowAnArcWithinItsSweep()
    {
        // A half turn about the origin from (2, 0) over the top to (-2, 0).
        var arc = new ReportContour([new ReportSegment(new ReportPoint(2, 0), new ReportPoint(-2, 0),
            new ReportPoint(0, 0), 2, 0, System.Math.PI)], false);

        var chords = NestReportDiagram.Chords(arc).ToList();

        Assert.Equal(16, chords.Count);
        Assert.Equal(new ReportPoint(2, 0), chords[0].From);
        Assert.Equal(-2, chords[^1].To.X, 9);
        Assert.Equal(0, chords[^1].To.Y, 9);
        Assert.All(chords, chord =>
        {
            Assert.Equal(2, System.Math.Sqrt(chord.To.X * chord.To.X + chord.To.Y * chord.To.Y), 9);
            Assert.True(chord.To.Y > -1e-9);
        });
        Assert.All(chords.Zip(chords.Skip(1)), pair => Assert.Equal(pair.First.To, pair.Second.From));
    }

    [Fact]
    public void Plan_IdenticalRepeatedPartsGetTheSameLabelPositionOnEveryCopy()
    {
        // A square with a central hole has four equally deep poles; every copy must pick the same one.
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateDenseNest(), NestReportTestData.GeneratedAt);
        var plan = NestReportDiagram.Plan(snapshot.Plates[0], 720, 265);
        var offsets = plan.Labels.GroupBy(label => label.Id).SelectMany(group =>
        {
            var relative = group.Select(label =>
            {
                var bounds = plan.Fit.Rect(snapshot.Plates[0].Parts[label.Part].Geometry.Bounds);
                return (X: label.Box.X - bounds.X, Y: label.Box.Y - bounds.Y);
            }).ToList();
            return relative.Select(offset => (offset.X - relative[0].X, offset.Y - relative[0].Y));
        });
        Assert.All(offsets, delta =>
        {
            Assert.InRange(delta.Item1, -0.01, 0.01);
            Assert.InRange(delta.Item2, -0.01, 0.01);
        });
        Assert.Equal(2, plan.Labels.Count(label => label.Id == "1"));
    }

    private static OpenNest.Geometry.Shape ToShape(ReportContour contour)
    {
        var shape = new OpenNest.Geometry.Shape();
        foreach (var segment in contour.Segments)
        {
            var start = new Vector(segment.Start.X, segment.Start.Y);
            if (segment.Center == null)
                shape.Entities.Add(new Line(start, new Vector(segment.End.X, segment.End.Y)));
            else
                shape.Entities.Add(new Circle(new Vector(segment.Center.X, segment.Center.Y), segment.Radius));
        }
        return shape;
    }

    [Fact]
    public void Write_TabbedLeadInFixtureSurvivesSaveReloadWithStaleTabFlags()
    {
        var nest = NestReportTestData.CreateTabbedNest();
        var original = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);
        using var stream = new MemoryStream();
        Assert.True(new NestWriter(nest).Write(stream));
        var loaded = new NestReader(new MemoryStream(stream.ToArray())).Read();
        foreach (var part in loaded.Plates[0].Parts)
        {
            if (part.CuttingParameters != null)
                part.CuttingParameters.TabsEnabled = false;
        }
        if (loaded.Plates[0].CuttingParameters != null)
            loaded.Plates[0].CuttingParameters.TabsEnabled = false;

        var reloaded = NestReportBuilder.Capture(loaded, NestReportTestData.GeneratedAt);

        var before = Assert.Single(original.Plates[0].Parts).Geometry;
        var after = Assert.Single(reloaded.Plates[0].Parts).Geometry;
        Assert.True(after.StrokeOnly);
        Assert.Equal(before.Contours.Select(c => c.Closed), after.Contours.Select(c => c.Closed));
        Assert.Equal(before.Contours.Select(c => c.Segments.Length), after.Contours.Select(c => c.Segments.Length));
        Assert.Equal(before.Bounds.Left, after.Bounds.Left, 6);
        Assert.Equal(before.Bounds.Bottom, after.Bounds.Bottom, 6);
        Assert.Equal(before.Bounds.Right, after.Bounds.Right, 6);
        Assert.Equal(before.Bounds.Top, after.Bounds.Top, 6);
        Write(loaded, "reloaded.pdf");
    }

    [Fact]
    public void Capture_InvalidLaterPlateFailsWithItsNumberAndNoOutput()
    {
        var nest = NestReportTestData.CreateMultiPlateNest();
        ((LinearMove)nest.Plates[3].Parts[0].Program.Codes[1]).EndPoint = new Vector(double.NaN, 0);
        var path = Path.Combine(directory, "keep.report.pdf");
        File.WriteAllText(path, "keep");
        var before = NestReportBuilderTests.Fingerprint(nest);

        var error = Assert.Throws<InvalidOperationException>(() =>
            NestPdfWriter.Write(NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt), path));

        Assert.Contains("Plate 4, part 1", error.Message);
        Assert.Equal("keep", File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory));
        Assert.Equal(before, NestReportBuilderTests.Fingerprint(nest));
    }

    [Theory]
    [InlineData(512)]
    [InlineData(40_000)]
    public void Write_LateMultiPageWriteFailureLeavesExistingReportAndSourceUnchanged(long failAfter)
    {
        var nest = NestReportTestData.CreateDenseNest();
        var path = Path.Combine(directory, "existing.report.pdf");
        var original = "%PDF previous report"u8.ToArray();
        File.WriteAllBytes(path, original);
        var before = NestReportBuilderTests.Fingerprint(nest);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        Assert.Throws<IOException>(() => NestPdfWriter.Write(snapshot, path,
            stream => new NestPdfWriterTests.FailingStream(stream, failAfter)));

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory));
        Assert.Equal(before, NestReportBuilderTests.Fingerprint(nest));
    }

    [Fact]
    public void Write_SuccessLeavesSourceQuantitiesProgramsAndTimestampsUnchanged()
    {
        var nest = NestReportTestData.CreateDenseNest();
        var before = NestReportBuilderTests.Fingerprint(nest);
        Write(nest);
        Assert.Equal(before, NestReportBuilderTests.Fingerprint(nest));
    }

    [Fact]
    public void Ranges_CompressesConsecutivePlateNumbersLosslessly()
    {
        Assert.Equal("-", ReportText.Ranges([]));
        Assert.Equal("1", ReportText.Ranges([1]));
        Assert.Equal("1-3, 5, 7-8", ReportText.Ranges([1, 2, 3, 5, 7, 8]));
        Assert.Equal("A", ReportText.RowName(0));
        Assert.Equal("Z", ReportText.RowName(25));
        Assert.Equal("AA", ReportText.RowName(26));
    }

    [Fact]
    public void Wrap_BreaksUnbrokenTokensWithoutDroppingCharacters()
    {
        ReportFonts.Initialize();
        var font = new PdfSharp.Drawing.XFont(ReportFonts.Family, 9);
        var text = "short " + string.Concat(Enumerable.Repeat("0123456789", 8)) + "\nsecond  line";
        var lines = ReportText.Wrap(text, font, 60);
        Assert.All(lines, line => Assert.True(ReportText.Size(line, font).Width <= 59));
        Assert.Equal(text.Replace("\n", "").Replace(" ", ""), string.Concat(lines).Replace(" ", ""));
        Assert.Contains("second  line", lines);
    }

    /// <summary>Text of the 2 row inside one table column, read from word boxes in reading order.</summary>
    /// <summary>
    /// The text of drawing <paramref name="id"/>'s cell under <paramref name="column"/> in the
    /// plate parts table, whichever of its two halves holds the drawing.
    /// </summary>
    private static string ColumnText(string path, int page, string column, string next, string id)
    {
        const double idColumn = 60;
        var words = ReportPdf.Words(path, page);
        var heading = words.Where(word => word.Text == column)
            .Single(candidate => words.Any(word => word.Text == id && word.Top > candidate.Bottom
                && word.Left < candidate.Left && word.Left > candidate.Left - idColumn));
        var limit = words.Where(word => word.Text == next && System.Math.Abs(word.Top - heading.Top) < 1
            && word.Left > heading.Left).MinBy(word => word.Left)!;
        bool InIdColumn((double Left, double Top, double Right, double Bottom, string Text) word) => word.Left < heading.Left && word.Left > heading.Left - idColumn;
        var row = words.First(word => word.Text == id && InIdColumn(word) && word.Top > heading.Bottom);
        // Cells are vertically centered, so a wrapped cell rises above its ID: the row runs
        // between the IDs (or heading) above and below it.
        var start = words.Where(word => InIdColumn(word) && word.Bottom < row.Top)
            .Select(word => word.Bottom).DefaultIfEmpty(heading.Bottom).Max();
        var end = words.Where(word => InIdColumn(word) && word.Top > row.Bottom)
            .Select(word => word.Top).DefaultIfEmpty(double.MaxValue).Min();
        bool InRow((double Left, double Top, double Right, double Bottom, string Text) word) => word.Top > start && word.Bottom < end;
        var cell = words.Where(word => word.Left >= heading.Left - 1 && word.Right <= limit.Left && InRow(word))
            .OrderBy(word => word.Top).ThenBy(word => word.Left);
        // Nothing from this cell may extend into the next column.
        Assert.DoesNotContain(words, word => word.Left < limit.Left && word.Right > limit.Left && InRow(word));
        return string.Concat(cell.Select(word => word.Text));
    }

    private string Write(Nest nest, string name = "layout.report.pdf")
    {
        var path = Path.Combine(directory, name);
        NestPdfWriter.Write(NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt), path);
        return path;
    }
}
