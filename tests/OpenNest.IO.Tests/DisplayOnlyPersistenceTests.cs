using System.Text.Json.Nodes;
using OpenNest.Geometry;
using static OpenNest.IO.Tests.NestArchiveJson;

namespace OpenNest.IO.Tests;

/// <summary>A part's display-only flag is saved per part, written only when set (docs/nest-file-format.md).</summary>
public class DisplayOnlyPersistenceTests
{
    [Fact]
    public void DisplayOnly_RoundTripsPerPart_IsOmittedWhenFalse_AndIsNotCounted()
    {
        var archive = WritePlate(new[] { true, false });

        var (restored, warnings) = RoundTrip(archive);

        Assert.Empty(warnings);
        var parts = Assert.Single(restored.Plates).Parts;
        Assert.Equal(new[] { true, false }, parts.Select(p => p.DisplayOnly));
        Assert.Equal(1, Assert.Single(restored.Drawings).Quantity.Nested);
        var partJson = NestJson(archive)["plates"]![0]!["parts"]!.AsArray();
        Assert.True(partJson[0]!["displayOnly"]!.GetValue<bool>());
        Assert.False(partJson[1]!.AsObject().ContainsKey("displayOnly"));
    }

    [Theory]
    [InlineData("\"yes\"")]
    [InlineData("1")]
    [InlineData("null")]
    public void MalformedDisplayOnly_ReadsAsCutWithAWarning(string value)
    {
        var archive = WritePlate(new[] { true });
        var json = NestJson(archive);
        json["plates"]![0]!["parts"]![0]!["displayOnly"] = JsonNode.Parse(value);

        var (restored, warnings) = RoundTrip(ReplaceNestJson(archive, json));

        Assert.False(Assert.Single(Assert.Single(restored.Plates).Parts).DisplayOnly);
        Assert.Contains("display only", Assert.Single(warnings));
    }

    private static byte[] WritePlate(bool[] displayOnly)
    {
        var drawing = new Drawing("SYN-01", Square());
        var nest = new Nest("N26-0001") { Units = Units.Inches };
        nest.Drawings.Add(drawing);
        var plate = new Plate(48, 96) { Quantity = 1 };
        nest.Plates.Add(plate);
        for (var i = 0; i < displayOnly.Length; i++)
            plate.Parts.Add(new Part(drawing, new Vector(1 + 15 * i, 1)) { DisplayOnly = displayOnly[i] });
        return ArchiveBytes(nest);
    }

    private static CNC.Program Square()
    {
        var program = new CNC.Program();
        program.MoveTo(0, 0);
        program.LineTo(0, 10);
        program.LineTo(10, 10);
        program.LineTo(10, 0);
        program.LineTo(0, 0);
        return program;
    }
}
