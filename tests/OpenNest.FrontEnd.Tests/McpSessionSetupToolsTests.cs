using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>new_nest, update_nest, list_machines, create_plate and update_plate.</summary>
public sealed class McpSessionSetupToolsTests : IDisposable
{
    private readonly McpMachineFolder folder = new();
    private readonly NestSession session = new();

    public void Dispose() => folder.Dispose();

    private SessionNestTools Nests() => new(session, folder.Settings());

    private SetupTools Plates() => new(session);

    private Nest Nest => session.Nest;

    private static void AssertRefused(string answer, string because)
    {
        Assert.StartsWith("Error:", answer);
        Assert.Contains(because, answer);
    }

    [Fact]
    public void NewNest_TakesTheDefaultsTheirMachineAndItsSpacing_AndWritesNoSettings()
    {
        folder.Save(McpMachineFolder.Plasma());
        var fiber = folder.Save(McpMachineFolder.Fiber());
        folder.Save(new NestDefaults { Size = new Size(48, 96), PartSpacing = 1, MachineId = fiber.Id, PartOrientation = PartOrientation.OneWay });
        var files = folder.Files();
        session.Nest.Drawings.Add(new Drawing("old", new Program()));
        session.Nest.Plates.Add(new Plate(10, 10));

        var text = Nests().NewNest("Mild Steel", "A36", 0.25, customer: "Acme", jobNumber: "1001-88R", notes: "first\nError: not one");

        Assert.False(ToolErrorResults.IsErrorText(text));
        Assert.Contains("Replaced the session's previous nest: its 1 drawing(s) and 1 plate(s)", text);
        Assert.Contains("Machine cutting settings: Fiber 1 · Mild Steel A36 0.25 in; plate sizes 48x96, 60x120.", text);
        Assert.Equal("", Nest.Name);
        Assert.Equal(("Acme", "1001-88R"), (Nest.Customer, Nest.JobNumber));
        Assert.Equal(fiber.Id, Nest.Machine.Id);
        Assert.Equal(("Mild Steel", "A36", 0.25, "1/4 plate"), (Nest.Material.Name, Nest.Material.Grade, Nest.Thickness, Nest.ThicknessName));
        Assert.Equal(new Size(48, 96), Nest.PlateDefaults.Size);
        Assert.Equal(0.375, Nest.PlateDefaults.PartSpacing);
        Assert.Equal(new Spacing(0.5, 0.5, 0.5, 0.5), Nest.PlateDefaults.EdgeSpacing);
        Assert.Equal(3, Nest.PlateDefaults.ClampRail.Clamps.Count);
        Assert.NotNull(Nest.SupportBed);
        Assert.Equal(PartOrientation.OneWay, Nest.PartOrientation);
        Assert.Empty(Nest.Plates);
        Assert.Empty(Nest.Drawings);
        // No nest number, no built-in machine, no user setting.
        Assert.Equal(files, folder.Files());
    }

    [Fact]
    public void NewNest_WithoutMachinesOnFile_WritesNoneAndSaysSo()
    {
        var text = Nests().NewNest("Mild Steel", "A36", 0.25);

        Assert.Contains("No machine cutting settings: the nest has no machine.", text);
        Assert.Null(Nest.Machine);
        Assert.Empty(folder.Files());
    }

    [Fact]
    public void NewNest_ConvertsToTheUnitsAsked_AndSaysWhatTheMachineLacks()
    {
        folder.Save(McpMachineFolder.Fiber());
        folder.Save(new NestDefaults { Size = new Size(48, 96) });

        var text = Nests().NewNest("Mild Steel A36", thickness: 9, units: "millimeters");

        Assert.Contains("No machine cutting settings: Fiber 1 has no Mild Steel A36 9 mm.", text);
        Assert.Equal(Units.Millimeters, Nest.Units);
        Assert.Equal(new Size(1219.2, 2438.4), Nest.PlateDefaults.Size);
        Assert.Equal(6 * 25.4, Nest.PlateDefaults.ClampRail.Width, 6);
        Assert.Equal("A36", Nest.Material.Grade);
    }

    [Fact]
    public void NewNest_RefusalsKeepTheSession()
    {
        folder.Save(McpMachineFolder.Fiber("Twin"));
        folder.Save(McpMachineFolder.Fiber("Twin"));
        var nest = session.Nest;
        var tools = Nests();

        AssertRefused(tools.NewNest(machine: "Missing"), "no machine \"Missing\" is on file");
        AssertRefused(tools.NewNest(machine: "twin"), "several machines");
        AssertRefused(tools.NewNest(units: "feet"), "Use inches or millimeters");
        AssertRefused(tools.NewNest(thickness: 0), "thickness");
        AssertRefused(tools.NewNest(name: " "), "name");
        Assert.Same(nest, session.Nest);
    }

    [Fact]
    public void UpdateNest_ListsChanges_KeepsOmittedFields_AndARepeatChangesNothing()
    {
        folder.Save(McpMachineFolder.Fiber());
        Nests().NewNest(customer: "Acme", notes: "keep");
        Nest.Plates.Add(new Plate(20, 20) { PartSpacing = 2 });
        string Update() => Nests().UpdateNest(name: "N26-0001", material: "Mild Steel A36", thickness: 0.25,
            partOrientation: "oneWay", plateSize: "60x120");

        var text = Update();

        Assert.Contains("Name: (none) -> N26-0001", text);
        Assert.Contains("Material: (none) -> Mild Steel A36", text);
        Assert.Contains("Thickness: (none) -> 0.25 in", text);
        Assert.Contains("Default part spacing: 1 -> 0.375", text);
        Assert.Contains("Default plate size: 100x100 -> 60x120", text);
        Assert.DoesNotContain("Customer:", text);
        Assert.Equal(("Acme", "keep", "1/4 plate"), (Nest.Customer, Nest.Notes, Nest.ThicknessName));
        Assert.Equal(PartOrientation.OneWay, Nest.PartOrientation);
        // A plate set up on its own keeps its settings.
        Assert.Equal((20.0, 2.0), (Nest.Plates[0].Size.Width, Nest.Plates[0].PartSpacing));
        Assert.StartsWith("Nothing changed", Update());
        Assert.StartsWith("Nothing changed", Nests().UpdateNest());

        Assert.Contains("Customer: Acme -> (none)", Nests().UpdateNest(customer: ""));
    }

    [Fact]
    public void UpdateNest_ASpacingGivenWinsOverTheMachines_EvenWhenItIsTheCurrentOne()
    {
        folder.Save(McpMachineFolder.Fiber());
        Nests().NewNest();

        Nests().UpdateNest(material: "Mild Steel", grade: "A36", thickness: 0.25, partSpacing: 1);

        Assert.Equal(1, Nest.PlateDefaults.PartSpacing);
        Assert.Equal(0.5, Nest.PlateDefaults.EdgeSpacing.Left);
    }

    [Fact]
    public void UpdateNest_AMachineBringsItsGridAndSpacing_AndKeepsTheClamps()
    {
        folder.Save(McpMachineFolder.Fiber());
        var plasma = folder.Save(McpMachineFolder.Plasma());
        Nests().NewNest("Stainless Steel", "304", 0.135);
        Plates().CreatePlate();
        Assert.NotNull(Nest.Plates[0].SupportBed);
        var files = folder.Files();

        var text = Nests().UpdateNest(machine: plasma.Id.ToString());

        Assert.Contains("Machine: Fiber 1 -> Plasma 2", text);
        Assert.Contains("Default part spacing: 1 -> 0.6", text);
        Assert.Contains("Machine cutting settings: Plasma 2 · Stainless Steel 304 0.135 in", text);
        Assert.Equal(plasma.Id, Nest.Machine.Id);
        Assert.Null(Nest.Plates[0].SupportBed);
        // The untouched last plate follows the defaults, clamps included, as in the desktop.
        Assert.Equal(0.6, Nest.Plates[0].PartSpacing);
        Assert.Equal(3, Nest.Plates[0].ClampZones.Count);
        Assert.Equal(files, folder.Files());
    }

    [Fact]
    public void UpdateNest_ConvertsUnitsOnlyWhileTheNestIsEmpty()
    {
        folder.Save(McpMachineFolder.Fiber());
        Nests().NewNest("Mild Steel", "A36", 0.25);

        Assert.Contains("Thickness: 0.25 in -> 6.35 mm", Nests().UpdateNest(units: "millimeters"));
        Assert.Equal(0.375 * 25.4, Nest.PlateDefaults.PartSpacing, 3);
        Assert.Equal(6 * 25.4, Nest.PlateDefaults.ClampRail.Width, 6);
        Assert.Contains("Fiber 1 · Mild Steel A36 6.35 mm", Nests().UpdateNest(name: "N26-0001"));

        Plates().CreatePlate();
        AssertRefused(Nests().UpdateNest(units: "inches", customer: "Acme"), "units can change only");
        Assert.Equal("", Nest.Customer);
        Assert.Equal(Units.Millimeters, Nest.Units);
    }

    [Fact]
    public void UpdateNest_ValidatesEverythingBeforeItChangesAnything()
    {
        folder.Save(McpMachineFolder.Fiber());
        Nests().NewNest(customer: "Acme");
        var before = NestInfoValues.FromNest(Nest);

        AssertRefused(Nests().UpdateNest(customer: "x", machine: "Missing"), "Machines: Fiber 1");
        AssertRefused(Nests().UpdateNest(customer: "x", edgeSpacing: 50), "leaves no room");
        AssertRefused(Nests().UpdateNest(customer: "x", partSpacing: -1), "partSpacing");
        AssertRefused(Nests().UpdateNest(customer: "x", plateSize: "big"), "WIDTHxLENGTH");
        AssertRefused(Nests().UpdateNest(customer: "x", partOrientation: "up"), "any or oneWay");
        AssertRefused(Nests().UpdateNest(customer: "x", cutProcess: "130"), "offers no amperages or cut profiles");
        AssertRefused(Nests().UpdateNest(customer: "x", material: ""), "material");

        Assert.Equal(before, NestInfoValues.FromNest(Nest));
    }

    [Fact]
    public void UpdateNest_TakesAProcessThePostOffers()
    {
        var machine = McpMachineFolder.Fiber();
        machine.PostProcessor = typeof(ProcessPost).FullName;
        folder.Save(machine);
        var settings = folder.Settings();
        settings.Posts = [new ProcessPost()];
        var tools = new SessionNestTools(session, settings);
        tools.NewNest("Mild Steel", "A36", 0.25);

        AssertRefused(tools.UpdateNest(cutProcess: "400"), "Offered: 80 (80 A), 130 (130 A)");
        Assert.Contains("Process: (the post's default) -> 130", tools.UpdateNest(cutProcess: "130 A"));
        Assert.Equal("130", Nest.CutProcess);
        // Kept with a new thickness, as the nest stores it, but said.
        Assert.Contains("has no process \"130\"", tools.UpdateNest(thickness: 0.5));
        Assert.Contains("Process: 130 -> (the post's default)", tools.UpdateNest(cutProcess: ""));
        Assert.Contains("post Process Test Post", tools.ListMachines());
    }

    [Fact]
    public void ListMachines_ListsThicknessesAndSizes_AndFilters()
    {
        Assert.StartsWith("No machines are on file", Nests().ListMachines());
        Assert.Empty(folder.Files());
        var fiber = folder.Save(McpMachineFolder.Fiber());
        folder.Save(McpMachineFolder.Plasma());

        var all = Nests().ListMachines();
        Assert.StartsWith("2 machine(s); new nests get Fiber 1.", all);
        Assert.Contains($"Fiber 1 | id {fiber.Id} | post (none) | units inches", all);
        Assert.Contains("0.25 in (1/4 plate): plate sizes 48x96, 60x120", all);
        Assert.Contains("0.135 in (10 ga): plate sizes none listed", all);

        var filtered = Nests().ListMachines("stainless");
        Assert.DoesNotContain("A36", filtered);
        Assert.Contains("no material matching \"stainless\"", filtered);
        Assert.Contains("Stainless Steel 304", filtered);
    }

    [Fact]
    public void CreatePlate_TakesOmittedSettingsAndClampsFromTheNest()
    {
        folder.Save(McpMachineFolder.Fiber());
        folder.Save(new NestDefaults { Size = new Size(48, 96), Quadrant = 2 });
        Nests().NewNest("Mild Steel", "A36", 0.25);

        var text = Plates().CreatePlate();

        Assert.Contains("Clamps: clamp-1 X 81 to 87 Y 0 to 4", text);
        var plate = Nest.Plates[0];
        Assert.Equal((new Size(48, 96), 2, 0.375, 0.5, 1),
            (plate.Size, plate.Quadrant, plate.PartSpacing, plate.EdgeSpacing.Left, plate.Quantity));

        // Given settings win, and the rail is resolved for the size and quadrant given.
        Plates().CreatePlate(48, 60, partSpacing: 0, edgeSpacing: 1, quadrant: 1);
        plate = Nest.Plates[1];
        Assert.Equal((new Size(48, 60), 1, 0.0, 1.0), (plate.Size, plate.Quadrant, plate.PartSpacing, plate.EdgeSpacing.Top));
        Assert.Equal(2, plate.ClampZones.Count);
        Assert.True(Nest.PlateDefaults.ClampRail.Matches(plate));
    }

    [Fact]
    public void CreatePlate_RefusesUnusableSettingsBeforeAnyChange()
    {
        AssertRefused(Plates().CreatePlate(0, 10, material: "Aluminum"), "greater than zero");
        AssertRefused(Plates().CreatePlate(10, 10, quadrant: 5, material: "Aluminum"), "quadrant");
        AssertRefused(Plates().CreatePlate(10, 10, edgeSpacing: 5, material: "Aluminum"), "leaves no room");
        AssertRefused(Plates().CreatePlate(10, 10, partSpacing: double.NaN, material: "Aluminum"), "partSpacing");

        Assert.Empty(Nest.Plates);
        Assert.NotEqual("Aluminum", Nest.Material.Name);
    }

    [Fact]
    public void UpdatePlate_ChangesWhatIsGiven_AndARepeatChangesNothing()
    {
        folder.Save(McpMachineFolder.Fiber());
        folder.Save(new NestDefaults { Size = new Size(48, 96) });
        Nests().NewNest("Mild Steel", "A36", 0.25);
        Plates().CreatePlate();
        string Update() => Plates().UpdatePlate(0, length: 60, edgeSpacing: 1, leftSpacing: 2, quantity: 3, grainAngle: 90);

        var text = Update();

        var plate = Nest.Plates[0];
        Assert.Contains("Size: 48x96 -> 48x60", text);
        Assert.Contains("Edge spacing: L=0.5 B=0.5 R=0.5 T=0.5 -> L=2 B=1 R=1 T=1", text);
        Assert.Contains("Quantity: 1 -> 3", text);
        Assert.Contains("Grain: 0 degrees -> 90 degrees", text);
        Assert.Equal((0.375, 3), (plate.PartSpacing, plate.Quantity));
        Assert.Equal(System.Math.PI / 2, plate.GrainAngle, 9);
        Assert.Equal(2, plate.ClampZones.Count);
        Assert.StartsWith("Nothing changed", Update());
        // The nest's defaults are update_nest's to change.
        Assert.Equal(new Size(48, 96), Nest.PlateDefaults.Size);
    }

    [Fact]
    public void UpdatePlate_KeepsTheFrameOfAPlateInUse_ButRecountsItsQuantity()
    {
        new InputTools(session).CreateDrawing("bar", "rectangle", 10, 20);
        var drawing = Nest.Drawings.Single();
        var used = new Plate(48, 96) { Quantity = 1 };
        Nest.Plates.Add(used);
        used.Parts.Add(new Part(drawing));
        var cut = new Plate(48, 96) { Quantity = 1 };
        cut.CutOffs.Add(new CutOff(new Vector(10, 10), CutOffAxis.Vertical));
        Nest.Plates.Add(cut);
        var marked = new Plate(48, 96) { Quantity = 1 };
        marked.GrainMarkSpots.Add(new Vector(5, 5));
        Nest.Plates.Add(marked);

        for (var i = 0; i < 3; i++)
        {
            AssertRefused(Plates().UpdatePlate(i, width: 60, quantity: 2), "keeps its size and quadrant");
            AssertRefused(Plates().UpdatePlate(i, quadrant: 3), "keeps its size and quadrant");
            Assert.Equal(1, Nest.Plates[i].Quantity);
        }
        AssertRefused(Plates().UpdatePlate(0, quantity: 0), "quantity");
        AssertRefused(Plates().UpdatePlate(9), "plate 9 not found");

        Assert.Contains("Quantity: 1 -> 4", Plates().UpdatePlate(0, width: 48, quantity: 4, partSpacing: 0.5));
        Assert.Equal(4, drawing.Quantity.Nested);
        Assert.Single(used.Parts);
    }

    [Fact]
    public void UpdatePlate_RefusesASheetARepeatedLayoutUsed()
    {
        new InputTools(session).CreateDrawing("bar", "rectangle", 10, 20);
        for (var i = 0; i < 2; i++)
            Plates().CreatePlate(11, 21);
        var job = new NestingTools(session).AutoNestJob(0, McpItems.Of(("bar", 2)), "Rectangles", noNewPlates: true);
        Assert.Contains("Whole job complete", job);
        Assert.Equal(2, Nest.Plates[0].Quantity);

        AssertRefused(Plates().UpdatePlate(1, width: 60), "consumed by a repeated layout");
        Assert.Equal(11, Nest.Plates[1].Size.Width);
    }

    /// <summary>A post with two amperages for quarter-inch material and none for anything else.</summary>
    internal sealed class ProcessPost : IPostProcessor, IPostProcessChoices
    {
        public string Name => "Process Test Post";
        public string Author => "Tests";
        public string Description => "Offers processes";

        public IReadOnlyList<PostProcessChoice> ProcessChoices(string material, double thickness, Units units) =>
            thickness == 0.25 ? [new("80", "80 A"), new("130", "130 A")] : [];

        public void Post(Nest nest, Stream outputStream) => throw new NotSupportedException();

        public void Post(Nest nest, string outputFile) => throw new NotSupportedException();
    }
}
