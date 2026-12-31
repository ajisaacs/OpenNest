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
    public void OtherMaterial_SaysNothing()
    {
        var nest = NestOf("A36", Bent("PT01", TreadSide.Up), Bent("PT02", TreadSide.Down), Bent("PT03"));

        Assert.Empty(Warnings(nest, PostMachineValues.None));
        Assert.Null(PlateLabel(nest));
        Assert.All(PartPrintoutBuilder.Capture(nest, null, At).Parts, part => Assert.Null(part.Tread));
        Assert.All(PartLabelBuilder.Capture(nest, At).Labels, label => Assert.Empty(label.Tread));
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
