using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using OpenNest.Bending;
using OpenNest.Converters;
using OpenNest.Data;
using OpenNest.Desktop.Packaging;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.IO.Bom;
using OpenNest.Shapes;

namespace OpenNest.Desktop.Tests.Packaging;

public sealed class NestPackageTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);
    private static readonly MachineConfig[] NoMachines = [];
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"opennest-package-{Guid.NewGuid():N}");

    public NestPackageTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    private string Zip => Path.Combine(folder, "out.zip");

    private static Drawing Rectangle(string name, double length = 4, string customer = "Acme", int required = 1)
    {
        var drawing = new RectangleShape { Name = name, Length = length, Width = 2 }.GetDrawing();
        drawing.Customer = customer;
        drawing.Quantity.Required = required;
        return drawing;
    }

    private static Nest Job(string name, params Drawing[] drawings)
    {
        var nest = new Nest(name)
        {
            Units = Units.Inches,
            Thickness = 0.375,
            Material = new Material("Steel", "A36"),
            Customer = "Acme",
            JobNumber = "1001-88R",
            Notes = "Quoted low for Acme",
            MadeBy = "Somebody",
        };
        var plate = new Plate(48, 96) { Quantity = 1 };
        var x = 1.0;
        foreach (var drawing in drawings)
        {
            nest.Drawings.Add(drawing);
            plate.Parts.Add(new Part(drawing, new Vector(x, 1)));
            x += 12;
        }
        nest.Plates.Add(plate);
        nest.UpdateDrawingQuantities();
        return nest;
    }

    private static NestPackageOptions Anonymous(string name = "RFQ1211") =>
        new() { Name = name, GenericPartNames = true, ReplacementCustomer = "" };

    private static List<string> Entries(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToList();
    }

    private static byte[] Entry(string zip, string name)
    {
        using var archive = ZipFile.OpenRead(zip);
        using var stream = archive.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static List<string> Rows(byte[] workbook)
    {
        using var book = new XLWorkbook(new MemoryStream(workbook));
        return book.Worksheets.Single().RowsUsed().Select(r => string.Join("|", r.CellsUsed().Select(c => c.GetString()))).ToList();
    }

    [Theory]
    [InlineData("Floor Plate", new[] { TreadSide.NotSet, TreadSide.Up, TreadSide.Down }, new[] { 2, 1 })]
    [InlineData("Floor Plate", new[] { TreadSide.Up, TreadSide.NotSet, TreadSide.Down }, new[] { 2, 1 })]
    [InlineData("Floor Plate", new[] { TreadSide.Down, TreadSide.Down, TreadSide.NotSet }, new[] { 3 })]
    [InlineData("A36", new[] { TreadSide.NotSet, TreadSide.Up, TreadSide.Down }, new[] { 3 })]
    public void OnTreadPlate_AnOutlineCutBothWaysUp_IsTwoParts(string grade, TreadSide[] sides, int[] quantities)
    {
        var nests = sides.Select((side, i) =>
        {
            var drawing = Rectangle("1001 A01 PT01");
            drawing.TreadSide = side;
            var nest = Job($"N26-000{i + 1}", drawing);
            nest.Material = new Material("Steel", grade);
            return nest;
        }).ToList();

        var plan = NestPackagePlan.Build(nests, new NestPackageOptions { Name = "Job" }, NoMachines);

        Assert.Equal(quantities, plan.Parts.Select(part => (int)part.Quantity));
    }

    [Fact]
    public void Write_KeepsNames_WithAPartListPartsFolderAndReport()
    {
        var nest = Job("N26-0001", Rectangle("1001 A01 PT01"), Rectangle("1001/A01 PT02", 6));

        var result = NestPackage.Write([nest], new NestPackageOptions { Name = "N26-0001" }, NoMachines, At, Zip);

        Assert.Equal(
            [
                "N26-0001 Part List.xlsx",
                "Nest Reports/N26-0001.report.pdf",
                "Parts/Steel A36 - 3-8 in (0.375)/1001 A01 PT01.dxf",
                "Parts/Steel A36 - 3-8 in (0.375)/1001-A01 PT02.dxf",
            ], Entries(Zip));
        Assert.Equal(
            [
                "Part Name|Qty|Material|Thickness",
                "1001 A01 PT01|1|Steel A36|0.375\" (3/8)",
                "1001/A01 PT02|1|Steel A36|0.375\" (3/8)",
            ], Rows(Entry(Zip, "N26-0001 Part List.xlsx")));
        Assert.Equal([1L], result.Sheets);
        Assert.Null(result.NameListPath);
        Assert.Empty(result.Plan.Warnings);
        // Nothing but the zip is left beside it.
        Assert.Equal([Zip], Directory.GetFiles(folder));
    }

    [Fact]
    public void Write_LeavesTheNestAsItWas()
    {
        var nest = Job("N26-0001", Rectangle("1001 A01 PT01"), Rectangle("Test square"));
        var before = NestSnapshot.Capture(nest).Bytes.ToArray();

        NestPackage.Write([nest], Anonymous() with { Exclude = ["Test square"] }, NoMachines, At, Zip);

        Assert.Equal(["1001 A01 PT01", "Test square"], nest.Drawings.Select(d => d.Name));
        Assert.Equal(("N26-0001", "Acme", "1001-88R"), (nest.Name, nest.Customer, nest.JobNumber));
        Assert.Equal(2, nest.Plates[0].Parts.Count);
        Assert.Equal(before.Length, NestSnapshot.Capture(nest).Bytes.Length);
    }

    [Fact]
    public void Write_PartList_ReadsBackThroughBomImport()
    {
        var steel = Job("N26-0001", Rectangle("1001 A01 PT01", required: 3), Rectangle("1001/A01 PT02", 6));
        var aluminum = Job("N26-0002", Rectangle("1001 A01 PT03", 8, required: 2));
        aluminum.Thickness = 0.25;
        aluminum.Material = new Material("Aluminum", "5052");
        NestPackage.Write([steel, aluminum], new NestPackageOptions { Name = "Acme frame" }, NoMachines, At, Zip);
        var unzipped = Path.Combine(folder, "unzipped");
        ZipFile.ExtractToDirectory(Zip, unzipped);

        List<BomItem> items;
        using (var reader = new BomReader(Path.Combine(unzipped, "Acme frame Part List.xlsx")))
            items = reader.GetItems();
        // The part list's own folder is where the import dialog first looks for the drawings.
        var rows = BomImportRows.Build(items, unzipped);

        Assert.Equal(["1001 A01 PT01", "1001/A01 PT02", "1001 A01 PT03"], rows.Select(r => r.FileName));
        Assert.All(rows, r => Assert.Equal(BomRowStatus.Ready, r.Status));
        Assert.Equal([3, 1, 2], rows.Select(r => r.Qty ?? 0));
        Assert.Equal(
            [
                Path.Combine(unzipped, "Parts", "Steel A36 - 3-8 in (0.375)", "1001 A01 PT01.dxf"),
                Path.Combine(unzipped, "Parts", "Steel A36 - 3-8 in (0.375)", "1001-A01 PT02.dxf"),
                Path.Combine(unzipped, "Parts", "Aluminum 5052 - 1-4 in (0.250)", "1001 A01 PT03.dxf"),
            ], rows.Select(r => r.DxfPath));

        var groups = BomImportGroups.Build(rows);
        Assert.Equal([("Aluminum 5052", 0.25), ("Steel A36", 0.375)], groups.Select(g => (g.Material, g.Thickness)));
        var built = BomNestBuilder.Build(groups[1], new BomGroupPlateSettings { PlateWidth = 48, PlateLength = 96 },
            "Acme frame", null, new Material("Steel", "A36"));

        Assert.Empty(built.Errors);
        Assert.Equal("Acme frame - 0.375 Steel A36", built.Nest.Name);
        Assert.Equal(("Steel", "A36", 0.375), (built.Nest.Material.Name, built.Nest.Material.Grade, built.Nest.Thickness));
        var drawings = built.Nest.Drawings.OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
        Assert.Equal([("1001 A01 PT01", 3), ("1001-A01 PT02", 1)], drawings.Select(d => (d.Name, d.Quantity.Required)));
        Assert.Equal([8.0, 12.0], drawings.Select(d => System.Math.Round(d.Area, 6)));
    }

    /// <summary>
    /// The file's text without its compressed bytes, where any short name turns up by chance. For
    /// a PDF that leaves the metadata, not the text printed on its pages.
    /// </summary>
    private static List<string> ReadableTexts(string entry, byte[] bytes)
    {
        if (entry.EndsWith(".xlsx"))
        {
            using var book = new ZipArchive(new MemoryStream(bytes));
            return book.Entries.SelectMany(e => new[] { e.FullName, new StreamReader(e.Open()).ReadToEnd() }).ToList();
        }
        if (entry.EndsWith(".pdf"))
            return [Regex.Replace(Encoding.Latin1.GetString(bytes),
                @"(/FlateDecode(?:(?!endobj).)*?\bstream\r?\n).*?\bendstream", "$1endstream", RegexOptions.Singleline)];
        return [Encoding.UTF8.GetString(bytes)];
    }

    [Fact]
    public void Write_Anonymous_HidesEveryNameAndListsThemBesideThePackage()
    {
        var drawing = Rectangle("1001 A01 PT01", required: 3);
        drawing.Bends.Add(new Bend
        {
            StartPoint = new Vector(1, 0),
            EndPoint = new Vector(1, 2),
            Direction = BendDirection.Up,
            Angle = 90,
            NoteText = "UP 90 see 1001 A01 PT01",
        });
        var nest = Job("N26-0001", drawing, Rectangle("1001 A01 PT02", 6));

        var result = NestPackage.Write([nest], Anonymous(), NoMachines, At, Zip);

        var parts = "Parts/Steel A36 - 3-8 in (0.375)/";
        Assert.Equal(
            ["Nest Reports/RFQ1211.report.pdf", parts + "RFQ1211-01.dxf", parts + "RFQ1211-02.dxf", "RFQ1211 Part List.xlsx"],
            Entries(Zip));
        foreach (var entry in Entries(Zip))
        {
            var texts = ReadableTexts(entry, Entry(Zip, entry));
            foreach (var hidden in new[] { "1001 A01", "Acme", "N26-0001", "1001-88R", "Somebody" })
                Assert.All(texts, t => Assert.DoesNotContain(hidden, t, StringComparison.OrdinalIgnoreCase));
            // A user name can be as short as initials, so it only counts as a word of its own.
            var userName = $@"(?<!\w){Regex.Escape(Environment.UserName)}(?!\w)";
            Assert.All(texts, t => Assert.DoesNotMatch(new Regex(userName, RegexOptions.IgnoreCase), t));
        }
        // The bend keeps its note, built from the bend itself.
        Assert.Contains("UP 90", Encoding.UTF8.GetString(Entry(Zip, parts + "RFQ1211-01.dxf")));

        Assert.Equal(Path.Combine(folder, "out Original Names - INTERNAL.xlsx"), result.NameListPath);
        Assert.Equal("RFQ1211-01|1001 A01 PT01|Acme|N26-0001|Steel A36|0.375\" (3/8)|3",
            Rows(File.ReadAllBytes(result.NameListPath))[1]);
        Assert.Contains(result.Plan.Warnings, w => w.Contains("asks for 3") && w.Contains("hold 1"));
    }

    [Fact]
    public void Write_ReplacingOnlyTheCustomer_KeepsPartNames_AndRefusesOneNamingTheCustomer()
    {
        var options = new NestPackageOptions { Name = "RFQ1211", ReplacementCustomer = "Customer A" };
        NestPackage.Write([Job("N26-0001", Rectangle("1001-88R PT01"))], options, NoMachines, At, Zip);
        Assert.Contains("Parts/Steel A36 - 3-8 in (0.375)/1001-88R PT01.dxf", Entries(Zip));
        Assert.False(File.Exists(NestPackage.NameListPath(Zip)));

        var kept = File.ReadAllBytes(Zip);
        var leak = Assert.Throws<NestPackageLeakException>(() =>
            NestPackage.Write([Job("N26-0001", Rectangle("acme bracket"))], options, NoMachines, At, Zip));

        Assert.Contains(leak.Leaks, l => l.Contains("\"Acme\"") && l.Contains("acme bracket"));
        // The package already there is untouched.
        Assert.Equal(kept, File.ReadAllBytes(Zip));
    }

    [Fact]
    public void Write_AnonymousUnderTheNestsOwnName_IsRefused()
    {
        var nest = Job("N26-0001", Rectangle("1001 A01 PT01"));

        Assert.Throws<NestPackageLeakException>(() => NestPackage.Write([nest], Anonymous("N26-0001"), NoMachines, At, Zip));
        // Nor under a file name that gives it away.
        Assert.Throws<NestPackageLeakException>(() =>
            NestPackage.Write([nest], Anonymous(), NoMachines, At, Path.Combine(folder, "N26-0001.zip")));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void Write_TwoDrawingsOfOneName_IsRefused_EvenOnceTheNestIsReopened()
    {
        var nest = Job("N26-0001", Rectangle("1001 A01 PT01"), Rectangle("1001 A01 PT02", 6));
        nest.Drawings.Last().Name = "1001 A01 PT01";
        var options = new NestPackageOptions { Name = "Job" };

        foreach (var each in new[] { nest, NestSnapshot.Capture(nest).Restore() })
        {
            Assert.Contains("two drawings named '1001 A01 PT01'",
                NestPackage.Problem(options, NestPackagePlan.Build([each], options, NoMachines)));
            Assert.Throws<InvalidOperationException>(() => NestPackage.Write([each], options, NoMachines, At, Zip));
        }
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void Write_WhenTheZipCannotBeReplaced_KeepsTheOldNameListWithIt()
    {
        var nest = Job("N26-0001", Rectangle("1001 A01 PT01"), Rectangle("1001 A01 PT02", 6));
        var list = NestPackage.Write([nest], Anonymous(), NoMachines, At, Zip).NameListPath;
        var before = File.ReadAllBytes(list);

        // A folder in the zip's place fails the move on every system, as a locked zip does on Windows.
        File.Delete(Zip);
        Directory.CreateDirectory(Path.Combine(Zip, "x"));
        Assert.ThrowsAny<Exception>(() =>
            NestPackage.Write([nest], Anonymous() with { Exclude = ["1001 A01 PT01"] }, NoMachines, At, Zip));
        Assert.Equal(before, File.ReadAllBytes(list));

        File.Delete(list);
        Assert.ThrowsAny<Exception>(() => NestPackage.Write([nest], Anonymous(), NoMachines, At, Zip));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void Write_ReplacingOnlyTheCustomer_StillHidesTheNestNameAndJobNumber()
    {
        var nest = Job("N26-0001", Rectangle("1001-88R PT01"));
        foreach (var name in new[] { "N26-0001 quote", "1001-88R" })
            Assert.Throws<NestPackageLeakException>(() => NestPackage.Write([nest],
                new NestPackageOptions { Name = name, ReplacementCustomer = "" }, NoMachines, At, Zip));
    }

    [Fact]
    public void Write_GenericNames_WorkForDrawingsNamedLikeANumberOrTheMaterial()
    {
        NestPackage.Write([Job("N26-0001", Rectangle("01"), Rectangle("A36", 6))], Anonymous(), NoMachines, At, Zip);

        Assert.True(File.Exists(Zip));
    }

    [Fact]
    public void Write_NotesNamingALeftOutPart_AreRefused()
    {
        var nest = Job("N26-0001", Rectangle("1001 A01 PT01"), Rectangle("1001 A01 PT09", 6));
        nest.Notes = "Recut 1001 A01 PT09";

        Assert.Throws<NestPackageLeakException>(() => NestPackage.Write([nest],
            Anonymous() with { Exclude = ["1001 A01 PT09"], IncludeNotes = true }, NoMachines, At, Zip));
    }

    [Fact]
    public void Plan_WarnsOfACustomerRunIntoAPartName_AndListsTheNestsCustomer()
    {
        var plan = NestPackagePlan.Build([Job("N26-0001", Rectangle("ACME1001", customer: ""))],
            new NestPackageOptions { Name = "RFQ1211", ReplacementCustomer = "" }, NoMachines);

        Assert.Contains("may give away the customer (Acme)", Assert.Single(plan.Warnings));
        Assert.Equal("Acme", plan.Parts.Single().OriginalCustomer);
    }

    [Fact]
    public void Write_WholeWordsOnlyAreNames()
    {
        var drawing = Rectangle("SEGMENT 1", customer: "GM");
        var nest = Job("N26-0001", drawing);
        nest.Customer = "GM";

        NestPackage.Write([nest], new NestPackageOptions { Name = "RFQ1211", ReplacementCustomer = "" }, NoMachines, At, Zip);

        Assert.True(File.Exists(Zip));
    }

    [Fact]
    public void Write_WithoutReports_HasOnlyThePartsAndTheirList()
    {
        NestPackage.Write([Job("N26-0001", Rectangle("1001 A01 PT01"))],
            new NestPackageOptions { Name = "Job", IncludeReports = false }, NoMachines, At, Zip);

        Assert.Equal(["Job Part List.xlsx", "Parts/Steel A36 - 3-8 in (0.375)/1001 A01 PT01.dxf"], Entries(Zip));
    }

    [Fact]
    public void Plan_SeveralNests_AddsUpOneDrawing_AndTellsApartTwoOfOneName()
    {
        var first = Job("N26-0001", Rectangle("1001 A01 PT01", 4, required: 1));
        var second = Job("N26-0002", Rectangle("1001 A01 PT01", 4, required: 1), Rectangle("1001 A01 PT02", 5));
        var third = Job("N26-0003", Rectangle("1001 A01 PT01", 9));

        var plan = NestPackagePlan.Build([first, second, third], new NestPackageOptions { Name = "Job" }, NoMachines);

        // The list and reports show the name the file has.
        Assert.Equal(
            [("1001 A01 PT01", 2), ("1001 A01 PT02", 1), ("1001 A01 PT01 (2)", 1)],
            plan.Parts.Select(p => (p.Name, p.Quantity)));
        Assert.All(plan.Parts, p => Assert.Equal(p.Name, p.FileName));
        Assert.Contains("different parts of this name", Assert.Single(plan.Warnings));
        Assert.Equal(["N26-0001", "N26-0002"], plan.Parts[0].NestNames);
        Assert.Equal(["RFQ1211-A", "RFQ1211-B", "RFQ1211-C"],
            NestPackagePlan.Build([first, second, third], Anonymous(), NoMachines).NestNames);
    }

    [Fact]
    public void Plan_LeavesOutExcludedPartsAndPartsWithNoQuantity()
    {
        var nest = Job("N26-0001", Rectangle("1001 A01 PT01"), Rectangle("Test square"));
        nest.Drawings.Add(Rectangle("Spare", required: 0));

        var plan = NestPackagePlan.Build([nest], new NestPackageOptions { Name = "Job", Exclude = ["Test square"] }, NoMachines);

        Assert.Equal("1001 A01 PT01", Assert.Single(plan.Parts).OriginalName);
        Assert.Contains("Spare has no quantity", Assert.Single(plan.Warnings));
    }

    [Fact]
    public void Plan_WarnsOfHolesSmallerThanTheMaterialIsThick()
    {
        var drawing = new PipeFlangeShape
        {
            Name = "Flange",
            OD = 8,
            HolePatternDiameter = 6,
            HoleCount = 4,
            HoleDiameter = 0.2,
        }.GetDrawing();
        drawing.Quantity.Required = 1;

        var plan = NestPackagePlan.Build([Job("N26-0001", drawing)], new NestPackageOptions { Name = "Job" }, NoMachines);

        Assert.Equal("4 x 0.2", plan.Parts.Single().SmallHoles);
        Assert.Contains("4 x 0.2", Assert.Single(plan.Warnings));
    }

    [Fact]
    public void Write_LeavesEtchMarksOutOfGenericParts_AndSaysSoOfDrillCenters()
    {
        var drawing = Rectangle("1001 A01 PT01");
        var entities = ConvertProgram.ToGeometry(drawing.Program).Where(e => e.Layer != SpecialLayers.Rapid).ToList();
        entities.AddRange(DrillMarks.CenterMark(new Vector(2, 1), 0.2));
        drawing.Program = ConvertGeometry.ToProgram(entities);
        var nest = Job("N26-0001", drawing);
        string Dxf(string name) => Encoding.UTF8.GetString(Entry(Zip, Entries(Zip).Single(e => e.EndsWith(name + ".dxf"))));

        var kept = NestPackage.Write([nest], new NestPackageOptions { Name = "Job" }, NoMachines, At, Zip);
        Assert.Contains("SCRIBE", Dxf("1001 A01 PT01"), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(kept.Plan.Warnings);

        var generic = NestPackage.Write([nest], Anonymous(), NoMachines, At, Zip);
        Assert.DoesNotContain("SCRIBE", Dxf("RFQ1211-01"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("drill centers", Assert.Single(generic.Plan.Warnings));
    }

    /// <summary>
    /// Whether the package's nest report strokes anything in the etch green, on a plate diagram
    /// or a card thumbnail (font programs, which are not drawing, are skipped).
    /// </summary>
    private bool ReportDrawsEtch()
    {
        using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(
            new MemoryStream(Entry(Zip, Entries(Zip).Single(e => e.EndsWith(".report.pdf")))),
            PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        return pdf.Internals.GetAllObjects().OfType<PdfSharp.Pdf.PdfDictionary>()
            .Where(item => item.Stream != null && !item.Elements.ContainsKey("/Length1"))
            .Any(item => Encoding.Latin1.GetString(item.Stream.UnfilteredValue).Contains("0.082 0.502 0.239 RG"));
    }

    [Fact]
    public void Write_NestReportDrawsEtchMarksOnlyWhenThePartFilesCarryThem()
    {
        // An etched label is strokes no check can read, so a report hiding names must not draw it.
        var drawing = Rectangle("1001 A01 PT01");
        var entities = ConvertProgram.ToGeometry(drawing.Program).Where(e => e.Layer != SpecialLayers.Rapid).ToList();
        entities.AddRange(DrillMarks.CenterMark(new Vector(2, 1), 0.2));
        drawing.Program = ConvertGeometry.ToProgram(entities);
        var nest = Job("N26-0001", drawing);
        NestPackage.Write([nest], new NestPackageOptions { Name = "Job" }, NoMachines, At, Zip);
        Assert.True(ReportDrawsEtch());

        NestPackage.Write([nest], Anonymous(), NoMachines, At, Zip);
        Assert.False(ReportDrawsEtch());

        NestPackage.Write([nest], Anonymous() with { IncludeMarks = true }, NoMachines, At, Zip);
        Assert.True(ReportDrawsEtch());

        NestPackage.Write([nest], new NestPackageOptions { Name = "Job", IncludeMarks = false }, NoMachines, At, Zip);
        Assert.False(ReportDrawsEtch());
    }

    [Fact]
    public void Write_GenericNames_NeverDrawEtchOnlyThePlacedPartHolds_EvenWithEtchMarksAsked()
    {
        // Plan Cutting etches the real part number into the placed part's program, never the
        // drawing's, so the part files do not carry it and a report hiding names must not draw it.
        var drawing = Rectangle("1001 A01 PT01");
        drawing.LabelBox = new OpenNest.Labels.LabelBox(new Vector(2, 1), 3.5, 0.5, 0);
        var nest = Job("N26-0001", drawing);
        var part = nest.Plates[0].Parts[0];
        var program = (OpenNest.CNC.Program)part.Program.Clone();
        Assert.True(OpenNest.Labels.PartLabels.AddTo(program, drawing, part.Rotation,
            OpenNest.CNC.CuttingStrategy.PartLabelMode.PartNumber));
        // Installed as Plan Cutting's Apply leaves it, so the package's copy of the nest keeps it.
        Assert.True(part.RestoreLeadInProgram(program, locked: false));
        // Under its real name the report shows what is etched on the sheet.
        NestPackage.Write([nest], new NestPackageOptions { Name = "Job" }, NoMachines, At, Zip);
        Assert.True(ReportDrawsEtch());

        NestPackage.Write([nest], Anonymous() with { IncludeMarks = true }, NoMachines, At, Zip);
        Assert.False(ReportDrawsEtch());
        Assert.DoesNotContain("SCRIBE", Encoding.UTF8.GetString(Entry(Zip, Entries(Zip).Single(e => e.EndsWith(".dxf")))),
            StringComparison.OrdinalIgnoreCase);
    }
}
