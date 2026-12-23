using OpenNest.CNC.CuttingStrategy;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>No tool changes a session nest that Has Been Cut, except by replacing it.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpCutNestRefusalTests : IDisposable
{
    private readonly McpMachineFolder folder = new();
    private readonly NestSession session = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void EveryLayoutAndSetupToolRefusesACutNest()
    {
        folder.Save(McpMachineFolder.Fiber());
        var nests = new SessionNestTools(session, folder.Settings());
        var setup = new SetupTools(session);
        var nesting = new NestingTools(session);
        var cutting = new CuttingTools(session, folder.Settings());
        nests.NewNest("Mild Steel", "A36", 0.25);
        new InputTools(session).CreateDrawing("square", "rectangle", 10, 10);
        setup.CreatePlate(48, 96);
        setup.CreatePlate(48, 96);
        session.Nest.Plates[0].Parts.Add(new Part(session.Nest.Drawings.Single(), new Vector(10, 20)));
        Assert.Contains("Ready to apply", cutting.PlanCutting());
        session.Nest.Status = NestStatus.HasBeenCut;
        var items = McpItems.Of(("square", 3));

        Assert.All(new[]
        {
            cutting.ApplyCuttingPlan(),
            nests.UpdateNest(notes: "changed"),
            setup.CreatePlate(20, 20, material: "Aluminum"),
            setup.UpdatePlate(1, quantity: 2),
            setup.ClearPlate(0),
            setup.DeletePlate(1),
            nesting.FillPlate(0, "square"),
            nesting.FillPlate(0, "square", area: new FillAreaInput { Width = 20, Length = 20 }),
            nesting.FillPlate(0, "square", remnants: true),
            nesting.PackPlate(1, items),
            nesting.AutoNestPlate(1, items),
            nesting.AutoNestJob(1, items),
            new OutputTools(session).SetPlateOutline(1),
        }, answer =>
        {
            Assert.StartsWith("Error: this nest Has Been Cut", answer);
            Assert.Contains("update_server_nest", answer);
        });

        Assert.Equal(2, session.Nest.Plates.Count);
        Assert.Single(session.Nest.Plates[0].Parts);
        Assert.Equal((1, "Mild Steel"), (session.Nest.Plates[1].Quantity, session.Nest.Material.Name));
        Assert.Null(session.Nest.Plates[0].CuttingPlan);
        Assert.StartsWith("New nest", nests.NewNest("Mild Steel", "A36", 0.25));
        Assert.StartsWith("Created plate 0", setup.CreatePlate(20, 20));
    }
}
