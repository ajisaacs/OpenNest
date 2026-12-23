using OpenNest.CNC.CuttingStrategy;
using OpenNest.CommonLines;
using OpenNest.Data;
using OpenNest.Engine.Jobs;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>autonest_job and autonest_plate pair drawings on common lines as the nest's setting says.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpCommonLineNestingTests : IDisposable
{
    private readonly McpMachineFolder folder = new();
    private readonly NestSession session = new();

    public McpCommonLineNestingTests()
    {
        folder.Save(McpMachineFolder.Fiber());
        new SessionNestTools(session, folder.Settings()).NewNest("Mild Steel", "A36", 0.25);
        new InputTools(session).CreateDrawing("square", "rectangle", 10, 10);
        session.Nest.Drawings.Single().AllowCommonLine = true;
        session.Nest.Plates.Add(new Plate(48, 96) { PartSpacing = 0.375, Quantity = 1 });
    }

    public void Dispose() => folder.Dispose();

    private Plate Plate => session.Nest.Plates[0];

    private NestingTools Tools(bool machines = true) => new(session, machines ? folder.Settings() : null);

    private string Nest(bool wholeJob, bool machines = true, int quantity = 8) => wholeJob
        ? Tools(machines).AutoNestJob(0, McpItems.Of(("square", quantity)), "Rectangles")
        : Tools(machines).AutoNestPlate(0, McpItems.Of(("square", quantity)), "Rectangles");

    private void AssertGroups(string answer, double kerf)
    {
        Assert.NotEmpty(Plate.CommonLines);
        Assert.All(Plate.CommonLines, group => Assert.Equal(kerf, group.Kerf));
        Assert.Contains($"Common lines: {Plate.CommonLines.Count} group(s) at kerf {kerf}", answer);
        Assert.Empty(NestLayoutCheck.EditViolations(Plate, Plate.Parts.ToList()));
        Assert.Equal(8, Plate.Parts.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMachinesKerfIsUsed_ThenTheTemplatesOwn(bool wholeJob)
    {
        session.Nest.CommonLineUsage = CommonLineUsage.Whenever;
        AssertGroups(Nest(wholeJob), 0.012);

        new SetupTools(session).ClearPlate(0);
        Assert.Empty(Plate.CommonLines);
        Plate.CuttingParameters = new CuttingParameters { Kerf = 0.03 };
        AssertGroups(Nest(wholeJob), 0.03);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AProcessWithoutAKerf_PairsAtTheMachines_NotAtTheLastProcesses(bool wholeJob)
    {
        var machine = McpMachineFolder.Fiber();
        machine.Id = session.Nest.Machine.Id;
        machine.Materials[0].Thicknesses[0].Profiles =
        [
            new CutProfileConfig { AssistGas = "O2", Kerf = 0.03 }, new CutProfileConfig { AssistGas = "N2" },
        ];
        folder.Save(machine);
        session.Nest.CommonLineUsage = CommonLineUsage.Whenever;
        Plate.CuttingParameters = folder.Settings().SavedMachineCuttingSettings(session.Nest, out _).Parameters;
        Assert.Equal(0.03, Plate.CuttingParameters.Kerf);

        session.Nest.CutProcess = machine.Materials[0].Thicknesses[0].Profiles[1].Key;

        AssertGroups(Nest(wholeJob), 0.012);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutAKerfTheAnswerSaysNoCommonLinesWereMade(bool wholeJob)
    {
        session.Nest.CommonLineUsage = CommonLineUsage.Whenever;

        var answer = Nest(wholeJob, machines: false);

        Assert.Contains("Common lines: none, because no kerf is known", answer);
        Assert.Empty(Plate.CommonLines);
        Assert.Equal(8, Plate.Parts.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OffIsTheSameLayoutAsBefore(bool wholeJob)
    {
        session.Nest.CommonLineUsage = CommonLineUsage.Off;
        var answer = Nest(wholeJob);
        var poses = Plate.Parts.Select(part => (part.Location.X, part.Location.Y, part.Rotation)).ToList();
        Assert.DoesNotContain("Common lines", answer);
        Assert.Empty(Plate.CommonLines);

        new SetupTools(session).ClearPlate(0);
        session.Nest.Drawings.Single().AllowCommonLine = false;
        Nest(wholeJob);
        Assert.Equal(poses, Plate.Parts.Select(part => (part.Location.X, part.Location.Y, part.Rotation)));
    }
}
