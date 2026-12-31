using OpenNest.Bending;
using OpenNest.CNC;
using OpenNest.Data;
using OpenNest.Diagnostics;
using OpenNest.Geometry;
using OpenNest.Reporting;
using OpenNest.Tests.Reporting;

namespace OpenNest.Tests.Diagnostics;

/// <summary>
/// What a nest of tread plate says about the side the tread is on: labels on its reports and
/// warnings before posting.
/// </summary>
public class TreadSideReviewTests
{
    private const string NotSetLabel = "TREAD SIDE NOT SET";

    private static readonly DateTimeOffset At = NestReportTestData.GeneratedAt;

    private static Drawing Flat(string name, TreadSide side = TreadSide.NotSet)
    {
        var drawing = NestReportTestData.Rectangle(name, 4, 2, 1);
        drawing.TreadSide = side;
        return drawing;
    }

    private static Drawing Bent(string name, TreadSide side = TreadSide.NotSet)
    {
        var drawing = Flat(name, side);
        drawing.Bends.Add(new Bend { StartPoint = new Vector(0, 1), EndPoint = new Vector(4, 1) });
        return drawing;
    }

    private static Drawing Etched(string name)
    {
        var drawing = Flat(name);
        drawing.Program.Codes.Add(new RapidMove(1, 1));
        drawing.Program.Codes.Add(new LinearMove(2, 1) { Layer = LayerType.Scribe });
        return drawing;
    }

    // A 4 x 2 plate with one corner cut off: a mirrored copy fits it no way round.
    private static Drawing Chamfered(string name)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        foreach (var (x, y) in new[] { (4.0, 0.0), (4.0, 2.0), (1.0, 2.0), (0.0, 1.5), (0.0, 0.0) })
            program.Codes.Add(new LinearMove(x, y));
        return new Drawing(name, program);
    }

    // A 4 x 2 plate with a hole on its middle line, or off it by so much.
    private static Drawing Holed(string name, double off)
    {
        var drawing = Flat(name);
        drawing.Program.Codes.Add(new RapidMove(1.25, 1 + off));
        drawing.Program.Codes.Add(new ArcMove(1.25, 1 + off, 1, 1 + off, RotationType.CCW));
        return drawing;
    }

    private static Nest NestOf(string grade, params Drawing[] drawings)
    {
        var nest = new Nest("N26-0001") { Material = new Material("Mild Steel", grade), Thickness = 0.25 };
        var plate = new Plate(48, 96) { PartSpacing = 0.25, Quantity = 1 };
        for (var i = 0; i < drawings.Length; i++)
        {
            nest.Drawings.Add(drawings[i]);
            plate.Parts.Add(new Part(drawings[i], new Vector(2 + 6 * i, 2)));
        }
        nest.Plates.Add(plate);
        return nest;
    }

    private static List<PostVerificationFinding> Warnings(Nest nest, PostMachineValues? values = null) =>
        PostVerificationAnalyzer.AnalyzeForPost(nest, null!, machineValues: values).Findings
            .Where(finding => finding.Kind == PostVerificationKind.TreadSide)
            .ToList();

    private static string? PlateLabel(Nest nest) =>
        NestReportBuilder.Capture(nest, At).Plates[0].Tread;

    [Fact]
    public void OtherMaterial_WarnsOncePerPlateOfTheTreadSidesSet_AndLabelsNothing()
    {
        var nest = NestOf("A36", Bent("PT03"), Bent("PT01", TreadSide.Up), Flat("PT02", TreadSide.Down));

        var warning = Assert.Single(Warnings(nest, PostMachineValues.None));
        Assert.Contains("a tread side set: 'PT01', 'PT02'.", warning.Message);
        Assert.Equal(2, warning.PartNumber);
        Assert.Null(PlateLabel(nest));
        Assert.All(PartPrintoutBuilder.Capture(nest, null, At).Parts, part => Assert.Null(part.Tread));
        Assert.All(PartLabelBuilder.Capture(nest, At).Labels, label => Assert.Empty(label.Tread));
    }

    [Fact]
    public void OtherMaterial_SaysNothingOfPartsWithNoTreadSide_OrOnlyShown()
    {
        var nest = NestOf("A36", Bent("PT01"), Chamfered("PT02"), Bent("PT03", TreadSide.Up));
        nest.Plates[0].SetDisplayOnly(nest.Plates[0].Parts[2], true);

        Assert.Empty(Warnings(nest, PostMachineValues.None));
    }

    [Theory]
    [InlineData("A36", TreadSide.Up)]
    [InlineData("Floor Plate", TreadSide.Up)]
    [InlineData("Floor Plate", TreadSide.NotSet)]
    public void EveryTreadWarning_CanBeAcceptedAndPosted(string grade, TreadSide side)
    {
        // Counterweights cut from scrap tread plate: only their weight counts.
        var weight = Chamfered("WEIGHT");
        weight.TreadSide = side;

        var report = PostVerificationAnalyzer.AnalyzeForPost(
            NestOf(grade, weight), null!, machineValues: PostMachineValues.None);

        Assert.Contains(report.Findings, finding => finding.Kind == PostVerificationKind.TreadSide);
        Assert.False(report.CanPost(risksAcknowledged: false));
        Assert.True(report.CanPost(risksAcknowledged: true));
    }

    [Fact]
    public void ASideNotSet_WarnsOncePerDrawingItMattersFor()
    {
        var bent = Bent("PT02");
        var nest = NestOf("Floor Plate", Flat("PT01"), bent, Etched("PT03"));
        nest.Plates[0].Parts.Add(new Part(bent, new Vector(40, 2)));

        var warnings = Warnings(nest);

        Assert.Equal([2, 3], warnings.Select(warning => warning.PartNumber!.Value));
        Assert.Contains("'PT02'", warnings[0].Message);
        Assert.Equal(NotSetLabel, PlateLabel(nest));
        Assert.Equal([null, NotSetLabel, NotSetLabel],
            PartPrintoutBuilder.Capture(nest, nest.Drawings.OrderBy(d => d.Name), At).Parts.Select(part => part.Tread));
    }

    [Fact]
    public void AFlatPart_NeedsItsSideOnlyWithoutALineOfSymmetry()
    {
        var nest = NestOf("Floor Plate", Flat("PT01"), Holed("PT02", 0), Chamfered("PT03"), Holed("PT04", 0.25));

        Assert.Equal([3, 4], Warnings(nest).Select(warning => warning.PartNumber!.Value));
        Assert.Equal([null, null, NotSetLabel, NotSetLabel],
            PartPrintoutBuilder.Capture(nest, nest.Drawings.OrderBy(d => d.Name), At).Parts.Select(part => part.Tread));
    }

    [Theory]
    [InlineData(Units.Inches, 0)]
    [InlineData(Units.Millimeters, 0)]
    [InlineData(Units.Inches, 1)]
    public void ALineOfSymmetry_IsJudgedInTheNestsUnits(Units units, int warnings)
    {
        // 0.002 off is rounding in inches; 0.05 is only in millimeters.
        var off = warnings == 1 || units == Units.Millimeters ? 0.05 : 0.002;
        var nest = NestOf("Floor Plate", units == Units.Millimeters
            ? Scaled(Holed("PT01", off / 25.4))
            : Holed("PT01", off));
        nest.Units = units;

        Assert.Equal(warnings, Warnings(nest).Count);
    }

    private static Drawing Scaled(Drawing drawing)
    {
        var program = new Program();
        foreach (var code in drawing.Program.Codes)
            program.Codes.Add(code switch
            {
                ArcMove arc => new ArcMove(arc.EndPoint * 25.4, arc.CenterPoint * 25.4, arc.Rotation),
                RapidMove rapid => new RapidMove(rapid.EndPoint * 25.4),
                LinearMove line => new LinearMove(line.EndPoint * 25.4),
                _ => throw new InvalidOperationException(),
            });
        return new Drawing(drawing.Name, program);
    }

    [Fact]
    public void PartsThatNeedBothSides_WarnThatTheSheetLiesOneWay()
    {
        var nest = NestOf("Floor Plate", Bent("PT01", TreadSide.Up), Bent("PT02", TreadSide.Down));

        var warning = Assert.Single(Warnings(nest));

        Assert.Contains("Tread up: 'PT01'. Tread down: 'PT02'.", warning.Message);
        Assert.Null(warning.PartNumber);
        Assert.Equal("TREAD SIDES MIXED", PlateLabel(nest));
    }

    [Fact]
    public void APartTheSameEitherWayUp_FollowsTheOthers()
    {
        var nest = NestOf("Floor Plate", Flat("PT01", TreadSide.Up), Bent("PT02", TreadSide.Down));
        Assert.Empty(Warnings(nest));
        Assert.Equal("TREAD DOWN", PlateLabel(nest));

        Assert.Equal("TREAD UP", PlateLabel(NestOf("Floor Plate", Flat("PT01", TreadSide.Up), Flat("PT02"))));
        Assert.Null(PlateLabel(NestOf("Floor Plate", Flat("PT01", TreadSide.Up), Flat("PT02", TreadSide.Down))));
        Assert.Null(PlateLabel(NestOf("Floor Plate", Flat("PT01"))));
    }

    [Fact]
    public void ANestWithNoMaterial_GoesByItsDrawings()
    {
        var part = Bent("PT01", TreadSide.Up);
        part.Material = new Material("Mild Steel", "Floor Plate");
        var nest = NestOf("", part, Bent("PT02"));
        nest.Material = new Material("", "");

        Assert.Contains("can crash", Assert.Single(Warnings(nest, PostMachineValues.None)).Message);
        Assert.Equal("TREAD UP", PlateLabel(nest));
        Assert.Equal(["TREAD UP", ""], PartLabelBuilder.Capture(nest, At).Labels.Select(label => label.Tread));

        nest.Material = new Material("Mild Steel", "A36");
        Assert.Contains("is not tread plate", Assert.Single(Warnings(nest, PostMachineValues.None)).Message);
    }

    [Fact]
    public void LeadsAndAnEmptyProgram_AskForNoSide()
    {
        var led = Flat("PT01");
        led.Program.Codes.Insert(0, new LinearMove(0, 0) { Layer = LayerType.Leadin });
        led.Program.Codes.Insert(0, new RapidMove(-0.3, 0.2));

        Assert.False(TreadPlate.SideMatters(led, Units.Inches));
        Assert.False(TreadPlate.SideMatters(new Drawing("PT02", new Program()), Units.Inches));
        Assert.True(TreadPlate.SideMatters(Chamfered("PT03"), Units.Inches));
    }

    [Fact]
    public void ADisplayOnlyPart_IsNotCut_SoItSaysNothing()
    {
        var nest = NestOf("Floor Plate", Bent("PT01", TreadSide.Down), Bent("PT02", TreadSide.Up));
        nest.Plates[0].SetDisplayOnly(nest.Plates[0].Parts[1], true);

        Assert.Empty(Warnings(nest, PostMachineValues.None));
        Assert.Equal("TREAD DOWN", PlateLabel(nest));
    }

    [Fact]
    public void TreadUp_WarnsUnlessTheMachineIsMarkedForIt()
    {
        var nest = NestOf("Floor Plate", Bent("PT01", TreadSide.Up));
        var machine = new MachineConfig();

        var warning = Assert.Single(Warnings(nest, MachineCuttingDefaults.PostValuesFor(nest, machine, null)));
        Assert.Contains("can crash", warning.Message);
        Assert.Single(Warnings(nest, PostMachineValues.None));

        machine.CutsTreadUp = true;
        Assert.Empty(Warnings(nest, MachineCuttingDefaults.PostValuesFor(nest, machine, null)));
        nest.Drawings.Single().TreadSide = TreadSide.Down;
        Assert.Empty(Warnings(nest, PostMachineValues.None));
    }

    [Fact]
    public void TreadUp_WarnsForAPartTheSameEitherWayUp_AndNeverBlocks()
    {
        var nest = NestOf("Floor Plate", Flat("PT01", TreadSide.Up));

        var report = PostVerificationAnalyzer.AnalyzeForPost(nest, null!, machineValues: PostMachineValues.None);

        Assert.Contains("Tread side: 1 warning(s)", report.ToDisplayText());
        Assert.True(report.CanPost(risksAcknowledged: true));
    }

    [Fact]
    public void AStickOnLabel_NamesOnlyASideThatIsSet()
    {
        var nest = NestOf("Floor Plate", Bent("PT01", TreadSide.Up), Bent("PT02"));
        Assert.Equal(["TREAD UP", ""], PartLabelBuilder.Capture(nest, At).Labels.Select(label => label.Tread));

        var items = nest.Drawings.Select(drawing =>
            new LibraryLabelItem(drawing, 1) { Material = "0.25\" Mild Steel Floor Plate" });
        Assert.Equal(["TREAD UP", ""],
            LibraryLabelBuilder.Capture(items.ToList(), At, new PartLabelOptions()).Labels.Select(label => label.Tread));
    }

    [SkippableTheory]
    [InlineData(TreadSide.Up, false)]
    [InlineData(TreadSide.NotSet, true)]
    public void AFlippedPart_IsNotAlsoCalledBottomSideUp_OnceItsTreadSideIsKnown(TreadSide side, bool said)
    {
        var drawing = Bent("PT01", side);
        drawing.IsFlipped = true;
        var path = Path.Combine(Path.GetTempPath(), $"tread-{Guid.NewGuid():N}.pdf");
        try
        {
            PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(NestOf("Floor Plate", drawing), null, At), path);
            var text = ReportPdf.Text(path, 1);
            Assert.Equal(said, text.Contains(PartPrintoutWriter.FlippedLead));
            Assert.Equal(!said, text.Contains(PartPrintoutWriter.TreadFlippedDetail));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [SkippableFact]
    public void ThePdfs_PrintTheSide()
    {
        var nest = NestOf("Floor Plate", Bent("PT01", TreadSide.Down));
        var path = Path.Combine(Path.GetTempPath(), $"tread-{Guid.NewGuid():N}.pdf");
        try
        {
            NestPdfWriter.Write(NestReportBuilder.Capture(nest, At), path);
            Assert.DoesNotContain("TREAD DOWN", ReportPdf.Text(path, 1));
            Assert.Contains("TREAD DOWN", ReportPdf.Text(path, 2));

            PartPrintoutWriter.Write(PartPrintoutBuilder.Capture(nest, null, At), path);
            Assert.Contains("TREAD DOWN", ReportPdf.Text(path, 1));

            PartLabelWriter.Write(PartLabelBuilder.Capture(nest, At), path);
            Assert.Contains("TREAD DOWN", ReportPdf.Text(path, 1));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
