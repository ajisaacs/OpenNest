using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// The MCP session holds one nest: loading replaces it, created plates and drawings join it, and
/// saving writes that nest, header included.
/// </summary>
public sealed class McpSessionNestTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-mcp-session-" + Guid.NewGuid());

    public McpSessionNestTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static Program Square(double size)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(0, size);
        program.LineTo(size, size);
        program.LineTo(size, 0);
        program.LineTo(0, 0);
        return program;
    }

    // A made-up job: one drawing, one plate holding one part of it, and a full header.
    private static Nest Job()
    {
        var nest = new Nest("N26-0001")
        {
            Customer = "Acme",
            JobNumber = "1001-88R",
            Material = new Material("Mild Steel", "A36"),
            Thickness = 0.1345,
            ThicknessName = "10 ga",
        };
        var drawing = new Drawing("1001 A01 PT01", Square(10));
        drawing.Quantity.Required = 1;
        nest.Drawings.Add(drawing);
        var plate = new Plate(48, 96) { PartSpacing = 0.25 };
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        nest.Plates.Add(plate);
        return nest;
    }

    private string Write(Nest nest, string name = "job.nest")
    {
        var path = Path.Combine(directory, name);
        Assert.True(new NestWriter(nest).Write(path));
        return path;
    }

    [Fact]
    public void ANewSessionHoldsAnEmptyNestThatCannotBeNull()
    {
        var session = new NestSession();

        Assert.NotNull(session.Nest);
        Assert.Empty(session.Nest.Plates);
        Assert.Empty(session.Nest.Drawings);
        Assert.Empty(session.AllPlates());
        Assert.Empty(session.AllDrawings());
        Assert.Throws<ArgumentNullException>(() => session.Nest = null!);
        Assert.Equal("Error: no drawings in session to save",
            new InputTools(session).SaveNest(Path.Combine(directory, "empty.nest")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveNestKeepsALoadedNestsJobNumberAndThicknessName(bool throughLoadNest)
    {
        var session = new NestSession();
        if (throughLoadNest)
            Assert.StartsWith("Loaded nest: N26-0001", new InputTools(session).LoadNest(Write(Job())));
        else
            session.Nest = Job();
        var saved = Path.Combine(directory, "saved.nest");

        Assert.StartsWith("Saved nest", new InputTools(session).SaveNest(saved));

        var read = new NestReader(saved).Read();
        Assert.Equal("1001-88R", read.JobNumber);
        Assert.Equal(0.1345, read.Thickness);
        Assert.Equal("10 ga", read.ThicknessName);
        Assert.Equal("N26-0001", read.Name);
        Assert.Equal("Acme", read.Customer);
        Assert.Equal(("Mild Steel", "A36"), (read.Material.Name, read.Material.Grade));
    }

    [Fact]
    public void APlateCreatedAndADrawingAddedOnALoadedNestAreInTheSavedFile()
    {
        var session = new NestSession();
        var input = new InputTools(session);
        Assert.StartsWith("Loaded nest", input.LoadNest(Write(Job())));
        var loaded = session.Nest;

        Assert.StartsWith("Created drawing 'square'", input.CreateDrawing("square", "rectangle", 5, 5));
        Assert.Contains("Created plate 1", new SetupTools(session).CreatePlate(24, 24, partSpacing: 0.25));
        new NestingTools(session).FillPlate(1, "square", quantity: 3);

        // Both joined the loaded nest; no second list holds them.
        Assert.Same(loaded, session.Nest);
        Assert.Equal(2, loaded.Plates.Count);
        Assert.Equal(["1001 A01 PT01", "square"], loaded.Drawings.Select(d => d.Name).Order());
        Assert.Equal(3, loaded.Plates[1].Parts.Count);

        var saved = Path.Combine(directory, "grown.nest");
        var result = input.SaveNest(saved);
        Assert.Contains("Drawings: 2", result);
        Assert.Contains("Plates: 2", result);

        var read = new NestReader(saved).Read();
        Assert.Equal("1001-88R", read.JobNumber);
        Assert.Equal(["1001 A01 PT01", "square"], read.Drawings.Select(d => d.Name).Order());
        Assert.Equal(2, read.Plates.Count);
        Assert.Equal("1001 A01 PT01", Assert.Single(read.Plates[0].Parts).BaseDrawing.Name);
        Assert.Equal(24, read.Plates[1].Size.Width);
        Assert.Equal(3, read.Plates[1].Parts.Count);
        Assert.All(read.Plates[1].Parts, part => Assert.Equal("square", part.BaseDrawing.Name));
    }

    [Fact]
    public void LoadNestReplacesTheSessionAndSaysWhatItReplaced()
    {
        var session = new NestSession();
        var input = new InputTools(session);
        var file = Write(Job());

        // Nothing to replace: no notice.
        Assert.DoesNotContain("Replaced", input.LoadNest(file));

        input.CreateDrawing("square", "rectangle", 5, 5);
        new SetupTools(session).CreatePlate(24, 24);
        var result = input.LoadNest(file);

        Assert.Contains("Replaced the session's previous nest: its 2 drawing(s) and 2 plate(s)", result);
        Assert.Single(session.Nest.Plates);
        Assert.Null(session.GetDrawing("square"));
        Assert.Equal("1001 A01 PT01", Assert.Single(session.AllDrawings()).Name);
    }

    [Fact]
    public void LoadNestThatCannotBeReadKeepsTheSession()
    {
        var session = new NestSession { Nest = Job() };
        var kept = session.Nest;
        var bad = Path.Combine(directory, "bad.nest");
        File.WriteAllText(bad, "not a nest");

        // Whether a file that is not a nest throws or is reported, the session keeps its nest.
        Record.Exception(() => new InputTools(session).LoadNest(bad));
        Assert.Same(kept, session.Nest);
        Assert.StartsWith("Error: file not found", new InputTools(session).LoadNest(Path.Combine(directory, "none.nest")));
        Assert.Same(kept, session.Nest);
        Assert.Single(kept.Plates[0].Parts);
    }

    [Fact]
    public void SaveNestNameRenamesTheNestAndAFileNameIsUsedOnlyForThatFile()
    {
        var session = new NestSession { Nest = Job() };
        var input = new InputTools(session);

        // No name given: the nest's own.
        var own = Path.Combine(directory, "own.nest");
        input.SaveNest(own);
        Assert.Equal("N26-0001", new NestReader(own).Read().Name);

        // A name given: the file carries it, and so does the session's nest from then on.
        var named = Path.Combine(directory, "named.nest");
        input.SaveNest(named, "N26-0002");
        Assert.Equal("N26-0002", new NestReader(named).Read().Name);
        Assert.Equal("N26-0002", session.Nest.Name);
        Assert.Equal("1001-88R", new NestReader(named).Read().JobNumber);

        // An unnamed nest is saved under each file's name and stays unnamed.
        var unnamed = new NestSession();
        var unnamedInput = new InputTools(unnamed);
        unnamedInput.CreateDrawing("square", "rectangle", 5, 5);
        var first = Path.Combine(directory, "first.nest");
        var second = Path.Combine(directory, "second.nest");
        unnamedInput.SaveNest(first);
        unnamedInput.SaveNest(second);
        Assert.Equal("first", new NestReader(first).Read().Name);
        Assert.Equal("second", new NestReader(second).Read().Name);
        Assert.Equal("", unnamed.Nest.Name);
    }

    [Fact]
    public void ImportingADrawingWhoseNameIsInTheSessionIsRefusedUntilItIsGivenAnother()
    {
        var session = new NestSession();
        var input = new InputTools(session);
        input.CreateDrawing("square", "rectangle", 5, 5);
        var file = Path.Combine(directory, "square.dxf");
        Assert.StartsWith("Exported drawing", new OutputTools(session).ExportDrawing("square", file));
        var original = session.GetDrawing("square");

        var clash = input.ImportDxf(file);

        Assert.StartsWith("Error: a drawing named 'square' is already in the session", clash);
        Assert.Same(original, Assert.Single(session.Nest.Drawings));

        Assert.StartsWith("Imported drawing 'square 2'", input.ImportDxf(file, "square 2"));
        Assert.Equal(2, session.Nest.Drawings.Count);
        Assert.Same(original, session.GetDrawing("square"));
    }

    [Fact]
    public void CreatePlateMaterialSetsTheNestsMaterialWithOrWithoutALoadedNest()
    {
        var fresh = new NestSession();
        new SetupTools(fresh).CreatePlate(48, 96, material: "Aluminum");
        Assert.Equal("Aluminum", fresh.Nest.Material.Name);
        Assert.Contains("Material: Aluminum", new InspectionTools(fresh).InspectPlate(0));

        var loaded = new NestSession { Nest = Job() };
        new SetupTools(loaded).CreatePlate(48, 96);
        Assert.Equal("Mild Steel", loaded.Nest.Material.Name);
        new SetupTools(loaded).CreatePlate(48, 96, material: "Stainless");
        Assert.Equal("Stainless", loaded.Nest.Material.Name);
        Assert.Contains("Material: Stainless", new InspectionTools(loaded).InspectPlate(0));
    }
}
