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
    public void Machine_ProfilesCanAllBePicked_AndStartWithTheThicknesssOwnGas(string file)
    {
        foreach (var material in Read(file).Materials)
        {
            foreach (var thickness in material.Thicknesses.Where(t => t.Profiles != null))
            {
                var label = $"{material.Name} {material.Grade} {thickness.Value}";
                Assert.True(thickness.Profiles!.Count > 1, label);
                Assert.Equal(thickness.Profiles, MachineCutProfiles.Profiles(thickness));
                Assert.Equal(thickness.AssistGas, thickness.Profiles[0].AssistGas);
                Assert.All(thickness.Profiles, profile => Assert.Null(profile.Unknown));
                // The first uses the thickness's own values; the others must give theirs.
                Assert.All(thickness.Profiles.Skip(1), profile => Assert.True(
                    profile is { Kerf: > 0, Feedrate: > 0, PierceSeconds: >= 0 }, label));
            }
        }
    }

    // OpenNest cuts the spacing less the part clearance on both sides between two parts. The
    // plasma's clearance is its whole spacing, so only wider gaps are cut there.
    [Theory]
    [MemberData(nameof(Files))]
    public void Machine_CutOffsReachBetweenParts(string file)
    {
        const double usualSpacing = 0.25;
        var machine = Read(file);
        foreach (var thickness in machine.Materials.SelectMany(m => m.Thicknesses))
        {
            var spacing = thickness.PartSpacing ?? usualSpacing;
            var clearance = machine.Type == MachineType.Plasma ? 0 : thickness.CutOff.PartClearance;
            Assert.True(thickness.CutOff.MinSegmentLength < spacing - 2 * clearance, $"{thickness.Value}");
        }
    }

    // The CI Fiber post refuses a contour whose lead-in is missing or starts with an arc.
    [Fact]
    public void CIFiberMachine_HasOnlyLeadInsItsPostAccepts()
    {
        var machine = Read("cincinnati-ci-fiber-8kw.json");

        Assert.Equal(typeof(CIFiberPostProcessor).FullName, machine.PostProcessor);
        Assert.All(machine.Materials.SelectMany(m => m.Thicknesses), thickness =>
        {
            Assert.Equal("Line", thickness.LeadIn.Type);
            Assert.True(thickness.InsideLeadIn is null or { Type: "Line" });
        });
    }

    // The Phoenix post refuses a thickness its table lacks, and cuts with the table's own kerf.
    [Fact]
    public void PhoenixMachine_MatchesThePostsFirstProcessForEachThickness()
    {
        var processes = new PhoenixPostProcessor(new PhoenixPostConfig()).Config.Processes;

        foreach (var material in Read("hypertherm-hpr260xd-edge-pro.json").Materials)
        {
            foreach (var thickness in material.Thicknesses)
            {
                var process = processes.FirstOrDefault(p =>
                    p.MaterialName == material.Name && System.Math.Abs(p.Thickness - thickness.Value) < 0.001);
                Assert.True(process is not null, $"{material.Name} {thickness.Value}");
                Assert.Equal(process.Kerf, thickness.Kerf);
                Assert.Equal(process.PierceTime, thickness.Process?.PierceSeconds);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Machine_IsListedInTheReadme(string file) =>
        Assert.Contains($"({file})", ReadText("README.md"));

    private static IEnumerable<LeadConfig> Leads(ThicknessConfig thickness) =>
        (thickness.Profiles ?? [])
            .Select(profile => profile.Leads)
            .OfType<LeadSetConfig>()
            .Prepend(LeadSetConfig.Of(thickness))
            .SelectMany(leads => new[] { leads.LeadIn, leads.LeadOut, leads.InsideLeadIn, leads.InsideLeadOut })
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
