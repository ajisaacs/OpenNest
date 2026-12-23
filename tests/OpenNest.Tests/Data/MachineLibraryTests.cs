using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.Data;
using OpenNest.Posts.Cincinnati;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Posts.GravographIS;
using OpenNest.Posts.HyperthermPhoenix;

namespace OpenNest.Tests.Data;

/// <summary>Checks every machine in the repository's <c>machines/</c> folder, which users import.</summary>
public class MachineLibraryTests
{
    private static readonly string[] LeadTypes = { "None", "Line", "Arc", "Line + Arc", "Clean Hole" };

    private static readonly string[] PostKeys =
    {
        typeof(CincinnatiPostProcessor).FullName!,
        typeof(CIFiberPostProcessor).FullName!,
        typeof(GravographISPostProcessor).FullName!,
        typeof(PhoenixPostProcessor).FullName!,
    };

    // As Machine Configuration's Import reads a file, but a misspelled or unknown field fails.
    private static readonly JsonSerializerOptions ImportOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static IEnumerable<object[]> Files() =>
        Directory.GetFiles(LibraryDirectory(), "*.json").Select(path => new object[] { Path.GetFileName(path) });

    [Theory]
    [MemberData(nameof(Files))]
    public void Machine_IsNamedAndStatesItsTypeAndUnits(string file)
    {
        using var document = JsonDocument.Parse(ReadText(file));
        var machine = Read(file);

        Assert.False(string.IsNullOrWhiteSpace(machine.Name));
        Assert.True(document.RootElement.TryGetProperty("type", out _), "type is missing");
        Assert.True(document.RootElement.TryGetProperty("units", out _), "units is missing");
        Assert.Equal(1, machine.SchemaVersion);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Machine_HasNoUnknownFields(string file)
    {
        var machine = Read(file);

        Assert.Null(machine.Unknown);
        foreach (var material in machine.Materials)
        {
            Assert.Null(material.Unknown);
            foreach (var thickness in material.Thicknesses)
            {
                Assert.Null(thickness.Unknown);
                Assert.All(Leads(thickness), lead => Assert.Null(lead.Unknown));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Machine_NamesAPostOpenNestShips(string file)
    {
        var machine = Read(file);

        if (machine.PostProcessor is not null)
            Assert.Contains(machine.PostProcessor, PostKeys);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Machine_HasUsableThicknesses(string file)
    {
        var machine = Read(file);

        Assert.NotEmpty(machine.Materials);
        foreach (var material in machine.Materials)
        {
            Assert.False(string.IsNullOrWhiteSpace(material.Name));
            Assert.True(material.Density > 0, material.Name);
            Assert.NotEmpty(material.Thicknesses);
            Assert.Equal(
                material.Thicknesses.Select(t => t.Value).Distinct().Order(),
                material.Thicknesses.Select(t => t.Value));

            foreach (var thickness in material.Thicknesses)
            {
                var label = $"{material.Name} {material.Grade} {thickness.Value}";
                Assert.True(thickness.Value > 0, label);
                Assert.True(thickness.Kerf > 0, label);
                Assert.All(Leads(thickness), lead => Assert.Contains(lead.Type, LeadTypes));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Machine_IsListedInTheReadme(string file) =>
        Assert.Contains($"({file})", ReadText("README.md"));

    private static IEnumerable<LeadConfig> Leads(ThicknessConfig thickness) =>
        new[] { thickness.LeadIn, thickness.LeadOut, thickness.InsideLeadIn, thickness.InsideLeadOut }
            .OfType<LeadConfig>();

    private static MachineConfig Read(string file) =>
        JsonSerializer.Deserialize<MachineConfig>(ReadText(file), ImportOptions)!;

    private static string ReadText(string file) => File.ReadAllText(Path.Combine(LibraryDirectory(), file));

    private static string LibraryDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "OpenNest.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "machines");
    }
}
