using OpenNest.Clamps;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>move_part, place_part and remove_parts: the rules a placement is held to and what an edit leaves behind.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpPartToolsTests
{
    private const string Name = "1001 A01 PT01";

    private readonly NestSession session = new();
    private readonly Plate plate;

    public McpPartToolsTests()
    {
        new InputTools(session).CreateDrawing(Name, "rectangle", 10, 20);
        new SetupTools(session).CreatePlate(48, 96, 0.25, 0.5, 1);
        plate = session.Nest.Plates[0];
    }

    private PartTools Parts => new(session);

    private Drawing Drawing => session.Nest.Drawings.Single();

    private static (double Left, double Bottom) Corner(Part part) =>
        (System.Math.Round(part.BoundingBox.Left, 6), System.Math.Round(part.BoundingBox.Bottom, 6));

    private void Refused(string answer, string because)
    {
        Assert.Contains(answer.Split('\n'), line => line.StartsWith("Error:"));
        Assert.Contains("Nothing changed.", answer);
        Assert.Contains(because, answer);
    }

    [Fact]
    public void APartIsPlacedMovedTurnedAndRemoved()
    {
        Assert.StartsWith($"Placed '{Name}' on plate 0: (1, 2) at 0 degrees", Parts.PlacePart(Name, 0, 1, 2));
        Assert.StartsWith("Placed", Parts.PlacePart(Name, 0, 40, 2, 90));
        Assert.Equal(2, Drawing.Quantity.Nested);
        Assert.Equal((40d, 2d), Corner(plate.Parts[1]));

        Assert.StartsWith("Moved part 0", Parts.MovePart(0, 0, dx: 1, y: 5));
        Assert.Equal((2d, 5d), Corner(plate.Parts[0]));
        Assert.Contains("-> (2, 5) at 90 degrees", Parts.MovePart(0, 0, rotate: 90));
        Assert.Equal((2d, 5d), Corner(plate.Parts[0]));
        Assert.Equal(Angle.HalfPI, plate.Parts[0].Rotation, 6);

        Assert.Contains($"{Name} x1; 1 left.", Parts.RemoveParts(0, [0]));
        Assert.StartsWith("Removed 1", Parts.RemoveParts(0, drawing: Name));
        Assert.Empty(plate.Parts);
        Assert.Equal(0, Drawing.Quantity.Nested);
    }

    [Fact]
    public void APlacementThatBreaksARuleIsRefusedUnlessAllowed()
    {
        Parts.PlacePart(Name, 0, 1, 2);

        Refused(Parts.PlacePart(Name, 0, 5, 5), "closer than the required spacing");
        Refused(Parts.PlacePart(Name, 0, 0.1, 30), "outside the work area");
        Refused(Parts.MovePart(0, 0, x: 90), "outside the work area");
        plate.ClampZones.Add(new ClampZone("clamp-1", new Box(50, 0, 6, 4)));
        Refused(Parts.PlacePart(Name, 0, 45, 1), "clamp zone 'clamp-1'");
        Drawing.Constraints = new NestConstraints { StepAngle = System.Math.PI, EndAngle = System.Math.PI };
        Refused(Parts.PlacePart(Name, 0, 40, 20, 90), "may not lie at 90 degrees; its rotation limits are 0 to 180 in steps of 180");
        Refused(Parts.MovePart(0, 0, rotate: 90), "may not lie at 90 degrees");
        Assert.Equal((1d, 2d), Corner(Assert.Single(plate.Parts)));
        Assert.Equal(1, Drawing.Quantity.Nested);

        var forced = Parts.PlacePart(Name, 0, 5, 5, allowInvalid: true);
        Assert.StartsWith("Placed", forced);
        Assert.Contains("Warning, breaks: ", forced);
        Assert.DoesNotContain("Error:", forced);
        Assert.Equal(2, plate.Parts.Count);
    }

    [Fact]
    public void OtherPartsProblemsDoNotBlockAnEdit()
    {
        Parts.PlacePart(Name, 0, 1, 2);
        Parts.PlacePart(Name, 0, 2, 3, allowInvalid: true);

        Assert.DoesNotContain("breaks", Parts.PlacePart(Name, 0, 60, 2));
        Assert.DoesNotContain("breaks", Parts.MovePart(0, 2, dx: 1));
        Assert.DoesNotContain("breaks", Parts.MovePart(0, 1, x: 30));
    }

    [Fact]
    public void ACommonLineGroupMovesAndGoesWhole()
    {
        const double kerf = 0.01;
        var first = Part.CreateAtOrigin(Drawing);
        first.Offset(1, 1);
        var second = Part.CreateAtOrigin(Drawing);
        second.Offset(1 + first.BoundingBox.Length + kerf, 1);
        plate.Parts.Add(first);
        plate.Parts.Add(second);
        plate.JoinCommonLine(new[] { first, second }, kerf);
        var gap = second.Location - first.Location;

        Assert.Contains("group moved with it: 2 parts", Parts.MovePart(0, 1, dy: 5));
        Assert.Equal(6, first.BoundingBox.Bottom, 6);
        Assert.Equal(gap.X, (second.Location - first.Location).X, 9);
        Assert.Contains("group moved with it", Parts.MovePart(0, 0, rotate: 90));
        Refused(Parts.RemoveParts(0, [0]), "also holds part(s) 1");
        Assert.StartsWith("Removed 2", Parts.RemoveParts(0, [0, 1]));
        Assert.Empty(plate.CommonLines);
    }

    [Fact]
    public void CutOffsAreTrimmedAgain_AndTheirPiecesAreNotParts()
    {
        Parts.PlacePart(Name, 0, 1, 2);
        new CutOffTools(session).AddCutOff(0, "vertical", 60);
        var uncut = new InspectionTools(session).InspectPlate(0);
        Assert.Contains("cut 0 to 48", uncut);

        Assert.StartsWith("Moved", Parts.MovePart(0, 0, x: 55, y: 10));
        Assert.DoesNotContain("cut 0 to 48", new InspectionTools(session).InspectPlate(0));
        var piece = plate.Parts.ToList().FindIndex(part => part.BaseDrawing.IsCutOff);
        Refused(Parts.MovePart(0, piece, dx: 1), "piece of a cut-off");
        Refused(Parts.RemoveParts(0, [piece]), "piece of a cut-off");
        Assert.StartsWith("Removed 1", Parts.RemoveParts(0, drawing: Name));
        Assert.Contains("cut 0 to 48", new InspectionTools(session).InspectPlate(0));
    }

    [Fact]
    public void DisplayOnlyPartsMissingPartsAndCutNestsAreRefused()
    {
        Parts.PlacePart(Name, 0, 1, 2);
        Parts.PlacePart(Name, 0, 40, 2);
        plate.SetDisplayOnly(plate.Parts[1], true);

        Refused(Parts.MovePart(0, 1, dx: 1), "display only");
        Refused(Parts.RemoveParts(0, [0, 1]), "display only");
        Refused(Parts.PlacePart(Name, 0, 41, 3), "closer than the required spacing");
        Refused(Parts.MovePart(0, 9, dx: 1), "has no part 9");
        Refused(Parts.MovePart(0, 0), "give a distance");
        Refused(Parts.MovePart(0, 0, dx: 1, x: 5), "not both");
        Refused(Parts.MovePart(0, 0, dx: double.NaN), "must be numbers");
        Refused(Parts.RemoveParts(0), "either partIndexes or drawing");
        Assert.StartsWith("Error: drawing 'missing' not found", Parts.PlacePart("missing", 0, 1, 1));

        session.Nest.Status = NestStatus.HasBeenCut;
        Refused(Parts.MovePart(0, 0, dx: 1), "Has Been Cut");
        Refused(Parts.PlacePart(Name, 0, 60, 30), "Has Been Cut");
        Refused(Parts.RemoveParts(0, [0]), "Has Been Cut");
        Assert.Equal(2, plate.Parts.Count);
    }

    [Fact]
    public void LockedLeadInsTurnWithTheirPart_AndThePlanGoesOutOfDate()
    {
        using var folder = new McpMachineFolder();
        folder.Save(McpMachineFolder.Fiber());
        new SessionNestTools(session, folder.Settings()).UpdateNest(material: "Mild Steel", grade: "A36", thickness: 0.25, machine: "Fiber 1");
        Parts.PlacePart(Name, 0, 10, 10);
        var cutting = new CuttingTools(session, folder.Settings());
        cutting.PlanCutting();
        Assert.StartsWith("Applied", cutting.ApplyCuttingPlan());
        var part = plate.Parts[0];
        part.LeadInsLocked = true;
        var codes = part.Program.Codes.Count;
        cutting.PlanCutting();

        Assert.Contains("Dropped the pending cutting plan", Parts.MovePart(0, 0, dx: 5, rotate: 90));

        Assert.True(part.LeadInsLocked && part.HasManualLeadIns);
        Assert.Equal(codes, part.Program.Codes.Count);
        Assert.Equal(PlatePlanState.OutOfDate, PlatePlanStatus.Of(plate).State);
        Assert.StartsWith("Error: no cutting plan", cutting.ApplyCuttingPlan());
    }
}
