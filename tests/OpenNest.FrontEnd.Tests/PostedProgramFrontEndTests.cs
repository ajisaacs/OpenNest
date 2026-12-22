using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;
using static OpenNest.FrontEnd.Tests.ConsoleHost;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// A program the CI Fiber post wrote, read back through the Console and MCP: rebuilt as a nest,
/// posted again unchanged and compared. See docs/posted-program-import.md.
/// </summary>
// Captures the process's console output, which any console run beside it would write into.
[Collection("FrontEndRegistry")]
public partial class PostedProgramFrontEndTests : IDisposable
{
    private const string PostName = "Cincinnati CI Fiber";

    // The Console loads posts with Assembly.LoadFrom, which takes one path per assembly name in a
    // process, so every test shares one copy of the post.
    private static readonly Lazy<string> SharedPostsDirectory = new(() =>
    {
        var posts = Path.Combine(Path.GetTempPath(), $"opennest-posted-program-posts-{Environment.ProcessId}");
        Directory.CreateDirectory(posts);
        const string dll = "OpenNest.Posts.CincinnatiCIFiber.dll";
        File.Copy(Path.Combine(AppContext.BaseDirectory, dll), Path.Combine(posts, dll), overwrite: true);
        // Never the settings saved on this PC: the post's defaults, with a head-raise code so a
        // nest whose sheet cuts are put back after planning (marked to raise) can post.
        var settings = Path.Combine(posts, "settings");
        Directory.CreateDirectory(settings);
        File.WriteAllText(Path.Combine(settings, "OpenNest.Posts.CincinnatiCIFiber.json"),
            "{ \"HeadRaiseCode\": \"M104 Z2.0\" }");
        PostSettingsFile.DirectoryOverride = settings;
        return posts;
    });

    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-posted-program-" + Guid.NewGuid());

    public PostedProgramFrontEndTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private static string PostsDirectory => SharedPostsDirectory.Value;

    [Fact]
    public void Console_ReadsItsProgramBack_PostsItUnchangedAndCompares()
    {
        var posted = PostFixture();
        var reposted = Path.Combine(directory, "reposted.cnc");
        var csv = Path.Combine(directory, "compare.csv");

        var (code, output) = Captured(() => RunConsole(posted, "--posts-dir", PostsDirectory, "--post", PostName,
            "--post-output", reposted, "--acknowledge-post-risks", "--compare-program", posted,
            "--compare-csv", csv, "--no-save"));

        Assert.True(code == 0, output);

        Assert.Equal(Body(posted), Body(reposted));
        var rows = File.ReadAllLines(csv);
        Assert.Equal(1 + 4, rows.Length); // header, then two parts' outside and hole
    }

    [Fact]
    public void Console_ProgramWithACutOff_KeepsItAsItsOwnCuts_PlannedOrNot()
    {
        var posted = PostFixture(cutOff: true);
        var original = Body(posted);
        Assert.Contains(original, line => line.Contains("CutOff-V-30.00"));

        var reposted = Path.Combine(directory, "reposted.cnc");
        var (code, output) = Captured(() => RunConsole(posted, "--posts-dir", PostsDirectory, "--post", PostName,
            "--post-output", reposted, "--acknowledge-post-risks", "--compare-program", posted, "--no-save"));
        Assert.True(code == 0, output);
        Assert.Equal(original, Body(reposted));
        Assert.DoesNotContain("left out", output);

        // Plan Cutting re-plans the parts and leaves the program's own cut-off where it was.
        var planned = Path.Combine(directory, "planned.cnc");
        (code, output) = Captured(() => RunConsole(posted, "--posts-dir", PostsDirectory, "--plan-cutting",
            "--cutting-params", Settings(), "--post", PostName, "--post-output", planned,
            "--acknowledge-post-risks", "--compare-program", posted, "--no-save"));
        Assert.True(code == 0, output);
        var cutOffLines = (List<string> body) => body.SkipWhile(line => !line.Contains("CutOff-V-30.00"))
            .TakeWhile(line => !line.Contains("PART END")).Where(line => line.StartsWith("G1")).ToList();
        Assert.NotEmpty(cutOffLines(original));
        Assert.Equal(cutOffLines(original), cutOffLines(Body(planned)));
        Assert.True(output.Contains("kept out of planning"), output);
        var cutOff = Body(planned).SkipWhile(line => !line.Contains("CutOff-V-30.00")).TakeWhile(line => !line.StartsWith("G1")).ToList();
        Assert.Contains("M104 Z2.0", cutOff);
        Assert.DoesNotContain("M104 Z2.0", Body(reposted));
    }

    [Fact]
    public void Console_PrintsEachProgramsHash_AndNoWarningWhenNothingChanged()
    {
        var posted = PostFixture();
        var reposted = Path.Combine(directory, "reposted.cnc");
        var hash = OpenNest.CNC.Reading.PostedProgramFiles.Hash(posted);

        var (code, output) = Captured(() => RunConsole(posted, "--posts-dir", PostsDirectory, "--post", PostName,
            "--post-output", reposted, "--acknowledge-post-risks", "--compare-program", posted, "--no-save"));

        Assert.True(code == 0, output);
        Assert.Contains("SHA-256 " + hash[..12], output);
        Assert.DoesNotContain("changed after it was read", output);
        Assert.DoesNotContain("changed while this run", output);
    }

    [Fact]
    public async Task Mcp_ComparePrograms_WarnsWhenTheLoadedProgramChanged()
    {
        var posted = PostFixture();
        var session = new NestSession();
        await new InputTools(session).LoadNest(posted, postsDir: PostsDirectory);
        var tools = new ProgramTools(session);

        Assert.DoesNotContain("WARNING", tools.ComparePrograms(posted, posted, postsDir: PostsDirectory));

        File.AppendAllText(posted, "( SYN EDIT )\n");
        var text = tools.ComparePrograms(posted, posted, postsDir: PostsDirectory);

        Assert.Contains("changed after load_nest rebuilt", text);
    }

    [Fact]
    public void Console_ProgramInput_PostsBesideItAndNeverOverwritesIt()
    {
        var posted = PostFixture();
        var original = File.ReadAllText(posted);

        var (code, output) = Captured(() => RunConsole(posted, "--posts-dir", PostsDirectory, "--post", PostName,
            "--acknowledge-post-risks", "--no-save"));

        Assert.True(code == 0, output);
        Assert.True(File.Exists(Path.Combine(directory, "posted-opennest.cnc")), output);
        Assert.Equal(original, File.ReadAllText(posted));

        // An explicit output over the program input, or over the program compared with, is refused.
        var other = Path.Combine(directory, "other.cnc");
        File.Copy(posted, other);
        Assert.Equal(1, RunConsole(posted, "--posts-dir", PostsDirectory, "--post", PostName,
            "--post-output", posted, "--acknowledge-post-risks", "--no-save"));
        Assert.Equal(1, RunConsole(posted, "--posts-dir", PostsDirectory, "--post", PostName,
            "--post-output", other, "--compare-program", other, "--acknowledge-post-risks", "--no-save"));
        Assert.Equal(original, File.ReadAllText(posted));
        Assert.Equal(original, File.ReadAllText(other));
    }

    [Fact]
    public void Console_ProgramInput_RefusesFillOptionsAndALoneCsv()
    {
        var posted = PostFixture();

        var (code, output) = Captured(() => RunConsole(posted, "--posts-dir", PostsDirectory, "--spacing", "0.5",
            "--no-save"));
        Assert.Equal(1, code);
        Assert.Contains("program input", output);

        Assert.Equal(1, RunConsole(posted, "--posts-dir", PostsDirectory, "--compare-csv",
            Path.Combine(directory, "lonely.csv"), "--no-save"));
    }

    [Fact]
    public void Console_CompareWithoutAPostOrProgram_IsRefused()
    {
        var posted = PostFixture();

        Assert.Equal(1, RunConsole(WriteNest(), "--no-fill", "--posts-dir", PostsDirectory,
            "--compare-program", posted, "--no-save"));
    }

    [Fact]
    public async Task Mcp_LoadNest_RebuildsTheProgramsNest()
    {
        var posted = PostFixture();
        var session = new NestSession();

        var text = await new InputTools(session).LoadNest(posted, postsDir: PostsDirectory);

        Assert.Contains("Loaded nest", text);
        var plate = Assert.Single(session.Nest.Plates);
        Assert.Equal(2, plate.Parts.Count);
        Assert.Single(session.Nest.Drawings, drawing => !drawing.IsCutOff);
        Assert.All(plate.Parts, part => Assert.True(part.HasManualLeadIns));
    }

    [Fact]
    public void Mcp_ComparePrograms_ComparesTwoFiles()
    {
        var posted = PostFixture();

        var text = new ProgramTools().ComparePrograms(posted, posted, postsDir: PostsDirectory);

        Assert.DoesNotContain("Error", text);
        Assert.Contains("read by " + PostName, text);
    }

    /// <summary>Plans and posts the fixture nest with the CI Fiber post; returns the program's path.</summary>
    private string PostFixture(bool cutOff = false)
    {
        var posted = Path.Combine(directory, "posted.cnc");
        var (code, output) = Captured(() => RunConsole(WriteNest(cutOff), "--no-fill", "--plan-cutting", "--cutting-params",
            Settings(), "--post", PostName, "--posts-dir", PostsDirectory, "--post-output", posted,
            "--acknowledge-post-risks", "--no-save"));
        Assert.True(code == 0, output);
        return posted;
    }

    /// <summary>Runs <paramref name="run"/> with the console's output captured, for failure messages.</summary>
    private static (int Code, string Output) Captured(Func<int> run)
    {
        var (output, error) = (Console.Out, Console.Error);
        var writer = new StringWriter();
        Console.SetOut(writer);
        Console.SetError(writer);
        try
        {
            return (run(), writer.ToString());
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(error);
        }
    }

    // The program without its date line, which differs between runs.
    private static List<string> Body(string path) => File.ReadAllLines(path)
        .Where(line => !Regex.IsMatch(line, @"^\( \w+ \d{1,2}, \d{4} "))
        .ToList();

    [Fact]
    public void Console_PostWithoutAName_UsesTheMachinesPostAndItsValues()
    {
        var machine = SaveMachine("OpenNest.Posts.CincinnatiCIFiber.CIFiberPostProcessor");

        var bare = PostFor(machine, "bare.cnc");
        Assert.Contains($"Post: {PostName} (set on SYN-LASER)", bare.Output);
        var named = PostFor(machine, "named.cnc", PostName);
        Assert.DoesNotContain("Warning: This nest is for", named.Output);
        Assert.Equal(Body(named.Path), Body(bare.Path));

        // The sheet weight comes from the machine's density, which the nest does not hold.
        Assert.Contains(Body(bare.Path), line => line.StartsWith("V.E.SHEET_WEIGHT"));
    }

    [Fact]
    public void Console_PostWithoutAName_StopsBeforeSavingWhenTheMachineHasNone()
    {
        var saved = Path.Combine(directory, "saved.nest");
        var posted = Path.Combine(directory, "posted.cnc");

        var (code, text) = Captured(() => RunConsole(WriteNest(machine: SaveMachine(null)), "--no-fill", "--posts-dir",
            PostsDirectory, "--output", saved, "--post-output", posted, "--acknowledge-post-risks", "--post"));

        Assert.Equal(1, code);
        Assert.Contains("SYN-LASER has no post", text);
        Assert.Contains("Available: " + PostName, text);
        Assert.False(File.Exists(saved) || File.Exists(posted));
    }

    [Fact]
    public void Console_ANamedPostThatIsNotTheMachines_WarnsAndPosts()
    {
        var posted = PostFor(SaveMachine("Acme.Posts.RouterPost"), "posted.cnc", PostName);

        Assert.Contains("Warning: This nest is for SYN-LASER, which posts with RouterPost.", posted.Output);
    }

    // Plans and posts the fixture nest on the machine; no post name leaves --post bare.
    private (string Path, string Output) PostFor(MachineConfig machine, string file, params string[] post)
    {
        var path = Path.Combine(directory, file);
        var (code, output) = Captured(() => RunConsole([WriteNest(machine: machine), "--no-fill", "--no-save",
            "--plan-cutting", "--cutting-params", Settings(), "--posts-dir", PostsDirectory, "--post-output", path,
            "--acknowledge-post-risks", "--post", .. post]));
        Assert.True(code == 0, output);
        return (path, output);
    }

    // Saved where the console reads this PC's machines: the test process's own settings folder.
    private static MachineConfig SaveMachine(string? post)
    {
        var machine = new MachineConfig
        {
            Name = "SYN-LASER",
            PostProcessor = post,
            Materials =
            {
                new MaterialConfig { Name = "Mild Steel", Density = 0.2836, Thicknesses = { new ThicknessConfig { Value = 0.06 } } },
            },
        };
        new LocalJsonProvider(AppDataDirectory.Combine("Machines")).SaveMachine(machine);
        return machine;
    }

    private string WriteNest(bool cutOff = false, MachineConfig? machine = null)
    {
        var program = new Program();
        program.MoveTo(4, 4);
        program.LineTo(6, 4);
        program.LineTo(6, 6);
        program.LineTo(4, 6);
        program.LineTo(4, 4);
        program.MoveTo(0, 0);
        program.LineTo(0, 10);
        program.LineTo(10, 10);
        program.LineTo(10, 0);
        program.LineTo(0, 0);

        var nest = new Nest("SYN-FRONTEND") { Thickness = 0.06, Material = new Material("Mild Steel") };
        if (machine != null)
            nest.Machine = new NestMachine(machine.Id, machine.Name);
        var drawing = new Drawing("SYN-PLATE", program);
        nest.Drawings.Add(drawing);
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        plate.Parts.Add(new Part(drawing, new Vector(12, 1)));
        if (cutOff)
        {
            plate.CutOffs.Add(new CutOff(new Vector(30, 0), CutOffAxis.Vertical));
            plate.RegenerateCutOffs(new CutOffSettings());
        }
        nest.Plates.Add(plate);

        var path = Path.Combine(directory, "input.nest");
        Assert.True(new NestWriter(nest).Write(path));
        return path;
    }

    private string Settings()
    {
        var path = Path.Combine(directory, "settings.json");
        File.WriteAllText(path, CuttingParametersSerializer.Serialize(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
            InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
            ExternalLeadOut = new NoLeadOut(),
            InternalLeadOut = new NoLeadOut(),
            PierceClearance = 0.05,
        }));
        return path;
    }
}
