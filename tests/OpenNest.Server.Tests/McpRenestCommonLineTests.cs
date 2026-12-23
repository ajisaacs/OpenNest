extern alias mcp;

using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CommonLines;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Shapes;

namespace OpenNest.Server.Tests;

/// <summary>renest_server_nest puts drawings on common lines at the kerf the nest is cut with.</summary>
public sealed class McpRenestCommonLineTests : IDisposable
{
    private readonly ServerFactory factory = new();
    private readonly HttpClient client;
    private readonly RemoteDrawingLibrary library;
    private readonly RemoteDrawingSetStore sets;
    private readonly RemoteNestRepository nests;
    private readonly MachineSettingsSource machines;
    private readonly MachineConfig machine;
    private readonly ServerNestTools tools;

    public McpRenestCommonLineTests()
    {
        client = factory.CreateClient();
        var url = client.BaseAddress!.ToString();
        library = new RemoteDrawingLibrary(client, url);
        sets = new RemoteDrawingSetStore(client, url);
        nests = new RemoteNestRepository(client, url);
        var folder = Path.Combine(factory.DirectoryPath, "desktop");
        machine = new MachineConfig
        {
            Name = "Fiber 1",
            Materials =
            [
                new MaterialConfig
                {
                    Name = "Synthetic Steel",
                    Thicknesses = [new ThicknessConfig { Value = 0.25, Kerf = 0.012 }, new ThicknessConfig { Value = 0.5, Kerf = 0.02 }],
                },
            ],
        };
        new LocalJsonProvider(Path.Combine(folder, "Machines")).SaveMachine(machine);
        machines = new MachineSettingsSource(
            new SharedSettingsSource(() => new NestStorageSettings(), _ => throw new InvalidOperationException("File mode")),
            new MachineUserSettingsFile(Path.Combine(folder, "user-settings.json")), Path.Combine(folder, "Machines"),
            Path.Combine(folder, "defaults.json"), Path.Combine(folder, "clamps.json"), Path.Combine(folder, "grid.json"));
        tools = new ServerNestTools(new NestServerContext(url, library, sets, nests,
            _ => throw new InvalidOperationException("No new nests here."), () => "Rectangles", null, "Synthetic operator"), machines);
    }

    public void Dispose()
    {
        nests.Dispose();
        sets.Dispose();
        library.Dispose();
        client.Dispose();
        factory.Dispose();
    }

    private Nest EightSquares(CommonLineUsage usage)
    {
        var nest = new Nest("N26-0001")
        {
            Material = new Material("Synthetic Steel"),
            Thickness = 0.25,
            Machine = new NestMachine(machine.Id, machine.Name),
            CommonLineUsage = usage,
        };
        nest.PlateDefaults.Size = new Size(48, 96);
        nest.PlateDefaults.PartSpacing = 0.375;
        var square = new RectangleShape { Name = "SYN-A", Length = 10, Width = 10 }.GetDrawing();
        square.AllowCommonLine = true;
        square.Quantity.Required = 8;
        nest.Drawings.Add(square);
        // An empty last plate is not saved, so it holds one square.
        nest.CreatePlate().Parts.Add(new Part(square, new Vector(1, 1)));
        return nest;
    }

    private async Task<(string Answer, Nest Nest)> RenestAsync(Nest nest, params string[] sheetSizes)
    {
        var bytes = SheetSizeTrials.Write(nest);
        var record = await nests.UploadAsync(bytes, NestRecordFactory.FromNest(nest, Guid.NewGuid(), bytes.LongLength));
        var answer = await tools.RenestServerNest(record.Name, sheetSizes);
        Assert.Contains("Saved revision 2", answer);
        return (answer, SheetSizeTrials.Read((await nests.GetFileAsync(record.Id))!));
    }

    private static void AssertGroups((string Answer, Nest Nest) renested, double kerf)
    {
        var groups = renested.Nest.Plates.SelectMany(plate => plate.CommonLines).ToList();
        Assert.NotEmpty(groups);
        Assert.All(groups, group => Assert.Equal(kerf, group.Kerf));
        Assert.Contains($"Common lines: {groups.Count} group(s) at kerf {kerf}", renested.Answer);
    }

    [Fact]
    public async Task ThePlatesOwnKerfIsUsed()
    {
        var nest = EightSquares(CommonLineUsage.Whenever);
        nest.Plates[0].CuttingParameters = new CuttingParameters { Kerf = 0.03 };

        AssertGroups(await RenestAsync(nest), 0.03);
    }

    [Fact]
    public async Task TheMachinesKerfIsUsed_WhenThePlatesHaveNone()
    {
        AssertGroups(await RenestAsync(EightSquares(CommonLineUsage.Whenever), "48x96", "60x120"), 0.012);
    }

    [Fact]
    public async Task SettingsForAnotherJobGiveWayToTheMachines()
    {
        var nest = EightSquares(CommonLineUsage.Whenever);
        nest.Plates[0].CuttingParameters = new CuttingParameters
        {
            MachineName = machine.Name,
            MaterialName = "Synthetic Steel",
            Thickness = 0.5,
            Kerf = 0.02,
        };

        AssertGroups(await RenestAsync(nest), 0.012);
    }

    [Fact]
    public async Task OffMakesNone()
    {
        var nest = EightSquares(CommonLineUsage.Off);
        nest.Plates[0].CuttingParameters = new CuttingParameters { Kerf = 0.03 };

        var (answer, renested) = await RenestAsync(nest);

        Assert.All(renested.Plates, plate => Assert.Empty(plate.CommonLines));
        Assert.DoesNotContain("Common lines", answer);
    }

    [Fact]
    public async Task WithoutAKerfTheAnswerSaysNoneWereMade()
    {
        var nest = EightSquares(CommonLineUsage.Whenever);
        nest.Machine = null;

        var (answer, renested) = await RenestAsync(nest);

        Assert.All(renested.Plates, plate => Assert.Empty(plate.CommonLines));
        Assert.Contains("Common lines: none, because no kerf is known", answer);
    }
}
