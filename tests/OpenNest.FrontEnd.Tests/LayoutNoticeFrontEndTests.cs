using OpenNest.IO.Tests;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;
using static OpenNest.FrontEnd.Tests.ConsoleHost;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// The console and the MCP session tools say when a drawing file was read from a paper-space
/// layout, and neither takes a sheet outline from one.
/// </summary>
[Collection("FrontEndRegistry")]
public sealed class LayoutNoticeFrontEndTests : IDisposable
{
    private readonly string directory =
        Path.Combine(Path.GetTempPath(), "opennest-layout-notice-" + Guid.NewGuid().ToString("N"));

    public LayoutNoticeFrontEndTests() => Directory.CreateDirectory(directory);

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private string File(string name) => Path.Combine(directory, name);

    [Fact]
    public void Mcp_ImportDrawing_SaysTheFileWasReadFromALayout()
    {
        var session = new NestSession();
        var path = LayoutOnlyDxf.Write(File("PT01.dxf"), 10, 4);

        var text = new InputTools(session).ImportDrawing(path);

        Assert.StartsWith("Imported drawing 'PT01': bbox=", text);
        Assert.EndsWith("  Warning: " + LayoutOnlyDxf.Note, text);
        Assert.Equal("PT01", Assert.Single(session.Nest.Drawings).Name);
    }

    [Fact]
    public void Mcp_ImportDrawing_OfAModelSpaceFile_AddsNoWarning()
    {
        var path = LayoutOnlyDxf.WriteInModelSpace(File("PT02.dxf"), 10, 4);

        var text = new InputTools(new NestSession()).ImportDrawing(path);

        Assert.StartsWith("Imported drawing 'PT02': bbox=", text);
        Assert.DoesNotContain("Warning", text);
        Assert.DoesNotContain("\n", text);
    }

    [Fact]
    public void Mcp_SetPlateOutline_RefusesAFileReadFromALayout()
    {
        var session = new NestSession();
        new SetupTools(session).CreatePlate(10, 10);
        var path = LayoutOnlyDxf.Write(File("sheet.dxf"), 96, 48);

        var text = new OutputTools(session).SetPlateOutline(0, path);

        Assert.StartsWith($"Error: no sheet outline from '{path}': model space is empty, and the "
            + "layout \"Sheet2\" is a whole drawing sheet", text);
        Assert.EndsWith("Nothing changed.", text);
        Assert.Null(session.GetPlate(0)!.Outline);
        Assert.Equal(10, session.GetPlate(0)!.Size.Width);
    }

    [Fact]
    public void Console_PrintsTheNoteWithTheFileName()
    {
        var input = LayoutOnlyDxf.Write(File("PT01.dxf"), 10, 4);

        var (code, output) = RunConsoleCaptured(
            input, "--size", "48x48", "--output", File("out.nest"));

        Assert.True(code == 0, output);
        Assert.Contains("Warning: PT01.dxf: " + LayoutOnlyDxf.Note, output);
        Assert.Contains("Imported: PT01", output);
    }

    [Fact]
    public void Console_PrintsNoWarningForAModelSpaceFile()
    {
        var input = LayoutOnlyDxf.WriteInModelSpace(File("PT02.dxf"), 10, 4);

        var (code, output) = RunConsoleCaptured(
            input, "--size", "48x48", "--output", File("out.nest"));

        Assert.True(code == 0, output);
        Assert.DoesNotContain("Warning", output);
    }

    [Fact]
    public void Console_RefusesAnOutlineReadFromALayout_NamingTheFileAndTheLayout()
    {
        var part = LayoutOnlyDxf.WriteInModelSpace(File("PT02.dxf"), 10, 4);
        var sheet = LayoutOnlyDxf.Write(File("sheet.dxf"), 96, 48);
        var nest = File("out.nest");

        var (code, output) = RunConsoleCaptured(
            part, "--size", "48x48", "--autonest", "--outline", sheet, "--output", nest);

        Assert.Equal(1, code);
        Assert.Contains($"Error: no sheet outline from '{sheet}': model space is empty, and the "
            + "layout \"Sheet2\" is a whole drawing sheet", output);
        Assert.False(System.IO.File.Exists(nest));
    }
}
