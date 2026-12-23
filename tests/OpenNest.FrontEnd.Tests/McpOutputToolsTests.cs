using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Desktop.Tests;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// The MCP tools that take work out of the session (DXF/SVG export and posted CNC output) and
/// make a plate an irregular sheet from a file.
/// </summary>
public sealed class McpOutputToolsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-mcp-output-" + Guid.NewGuid());

    public McpOutputToolsTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static (NestSession Session, OutputTools Output) FilledSession()
    {
        var session = new NestSession();
        new InputTools(session).CreateDrawing("square", "rectangle", 10, 10);
        new SetupTools(session).CreatePlate(48, 48, partSpacing: 1);
        new NestingTools(session).FillPlate(0, "square", quantity: 4);
        Assert.Equal(4, session.GetPlate(0)!.Parts.Count);
        return (session, new OutputTools(session));
    }

    [Fact]
    public void ExportPlateWritesDxfAndSvgAndRefusesToOverwrite()
    {
        var (_, output) = FilledSession();
        var dxf = Path.Combine(directory, "plate.dxf");
        var svg = Path.Combine(directory, "out", "plate.svg");

        Assert.StartsWith("Exported plate 0 (4 parts)", output.ExportPlate(0, dxf));
        Assert.StartsWith("Exported plate 0", output.ExportPlate(0, svg));
        Assert.Contains("<svg", File.ReadAllText(svg));
        Assert.True(new FileInfo(dxf).Length > 0);

        var before = File.ReadAllBytes(dxf);
        Assert.Contains("already exists", output.ExportPlate(0, dxf));
        Assert.Equal(before, File.ReadAllBytes(dxf));
        Assert.StartsWith("Exported", output.ExportPlate(0, dxf, overwrite: true));

        Assert.StartsWith("Error", output.ExportPlate(0, Path.Combine(directory, "plate.png")));
        Assert.StartsWith("Error", output.ExportPlate(0, Path.Combine(directory, "plate.dxf2")));
        Assert.StartsWith("Error", output.ExportPlate(0, Path.Combine(directory, "laser.dxf"), forLaserSoftware: true));
        Assert.StartsWith("Error: plate 3 not found", output.ExportPlate(3, Path.Combine(directory, "none.dxf")));
        Assert.StartsWith("Error", output.ExportPlate(0, "relative.dxf"));
    }

    [Fact]
    public void OutlineFromExportedDrawingMakesAnIrregularSheetAndCanBeRemoved()
    {
        var session = new NestSession();
        var input = new InputTools(session);
        input.CreateDrawing("remnant", "l_shape", 60, 40);
        var output = new OutputTools(session);
        var file = Path.Combine(directory, "remnant.dxf");
        Assert.StartsWith("Exported drawing 'remnant'", output.ExportDrawing("remnant", file));
        new SetupTools(session).CreatePlate(10, 10);

        var result = output.SetPlateOutline(0, file);

        var plate = session.GetPlate(0)!;
        Assert.True(plate.Outline != null, result);
        Assert.Equal(60, System.Math.Max(plate.Size.Width, plate.Size.Length), 3);
        Assert.Equal(40, System.Math.Min(plate.Size.Width, plate.Size.Length), 3);
        Assert.True(plate.Outline!.Area < 60 * 40);
        Assert.Contains("engine Irregular", result);
        Assert.StartsWith("Error: Fill strategies need a rectangular sheet", new NestingTools(session).FillPlate(0, "remnant"));

        // The Irregular engine nests on the outline: only the L's material holds these squares.
        input.CreateDrawing("small", "rectangle", 5, 5);
        var nested = new NestingTools(session).AutoNestPlate(0, McpItems.Of(("small", 3)), "Irregular");
        Assert.True(plate.Parts.Count == 3, nested);
        plate.Parts.Clear();

        Assert.StartsWith("Removed the outline of plate 0", output.SetPlateOutline(0));
        Assert.Null(plate.Outline);
        Assert.Equal(60, System.Math.Max(plate.Size.Width, plate.Size.Length), 3);
    }

    [Fact]
    public void OutlineRefusesAnOccupiedPlateAndAFileWithoutAClosedContour()
    {
        var (session, output) = FilledSession();
        var file = Path.Combine(directory, "square.dxf");
        output.ExportDrawing("square", file);

        Assert.Contains("has parts", output.SetPlateOutline(0, file));
        Assert.Null(session.GetPlate(0)!.Outline);

        new SetupTools(session).CreatePlate(20, 20);
        var empty = Path.Combine(directory, "empty.dxf");
        File.WriteAllText(empty, "not a drawing");
        Assert.StartsWith("Error", output.SetPlateOutline(1, empty));
        Assert.Null(session.GetPlate(1)!.Outline);
        Assert.Equal(20, session.GetPlate(1)!.Size.Width);
    }

    [Fact]
    public void PostIsBlockedByVerificationWarningsUntilThisCallAcknowledgesThem()
    {
        var (_, output) = FilledSession();
        var posts = Path.Combine(directory, "Posts");
        Directory.CreateDirectory(posts);
        File.Copy(typeof(FakePost).Assembly.Location, Path.Combine(posts, "Fake.Posts.dll"));
        var cnc = Path.Combine(directory, "job.cnc");

        Assert.Contains(FakePost.PostName, output.ListPosts(posts));
        Assert.Contains("not found", output.PostNest(cnc, "No Such Post", postsDir: posts));
        Assert.StartsWith("Error: outputPath", output.PostNest("job.cnc", FakePost.PostName, postsDir: posts));

        // The fake post does not declare it keeps the placed order, so verification always warns.
        var blocked = output.PostNest(cnc, FakePost.PostName, postsDir: posts);
        Assert.Contains("Posting blocked", blocked);
        Assert.False(File.Exists(cnc));
        // Asking for consent is not a failed call: nothing in the report or the request reads as an error line.
        Assert.False(ToolErrorResults.IsErrorText(blocked));

        var posted = output.PostNest(cnc, FakePost.PostName, acknowledgeRisks: true, postsDir: posts);
        Assert.Contains($"Post: {FakePost.PostName} -> {cnc}", posted);
        Assert.Equal("plates=1 parts=4", File.ReadAllText(cnc));

        // Consent is per call: the next attempt is checked again, and the file is not replaced unasked.
        Assert.Contains("Posting blocked", output.PostNest(cnc, FakePost.PostName, postsDir: posts));
        var exists = output.PostNest(cnc, FakePost.PostName, acknowledgeRisks: true, postsDir: posts);
        Assert.Contains("already exists", exists);
        // A refusal after the verification report is a failed call: its error line starts a line.
        Assert.StartsWith("Pre-post verification", exists);
        Assert.True(ToolErrorResults.IsErrorText(exists));
    }

    [Fact]
    public void PostRefusesASessionWithNoParts()
    {
        var session = new NestSession();
        new SetupTools(session).CreatePlate(48, 48);
        var posts = Path.Combine(directory, "Posts");
        Directory.CreateDirectory(posts);
        File.Copy(typeof(FakePost).Assembly.Location, Path.Combine(posts, "Fake.Posts.dll"));

        var result = new OutputTools(session).PostNest(Path.Combine(directory, "x.cnc"), FakePost.PostName, true, postsDir: posts);

        Assert.Equal("Error: no plate has parts; nothing to post", result);
    }

    [Fact]
    public void ACreatedPlateRestsOnTheNestsBedAndEstimateAndPostLeaveEveryBedAsItWas()
    {
        // A plate created on top of a loaded nest joins it, so it rests on the nest's bed and is in
        // its units, as it would once saved and read back. A loaded plate on a bed other than the
        // nest's keeps it: estimating and posting read the session's nest and change no bed.
        var nestBed = new Support.SupportGrid(2, 2);
        var ownBed = new Support.SupportGrid(3, 3);
        var loaded = new Nest("job") { Units = Units.Millimeters };
        loaded.SetSupportBed(nestBed);
        var drawing = new Drawing("bracket", Square(10));
        drawing.Quantity.Required = 1;
        loaded.Drawings.Add(drawing);
        var loadedPlate = new Plate(48, 48);
        loadedPlate.Parts.Add(new Part(drawing, new Geometry.Vector(1, 1)));
        loaded.Plates.Add(loadedPlate);
        loadedPlate.SupportBed = ownBed;
        var session = new NestSession { Nest = loaded };

        new SetupTools(session).CreatePlate(48, 48, partSpacing: 1);
        var created = session.GetPlate(1)!;
        Assert.Same(created, loaded.Plates[1]);
        Assert.Same(nestBed, created.SupportBed);
        Assert.Equal(Units.Millimeters, created.Units);
        new NestingTools(session).FillPlate(1, "bracket", quantity: 4);
        Assert.Equal(4, created.Parts.Count);

        void AssertBedsUnchanged()
        {
            Assert.Same(ownBed, loadedPlate.SupportBed);
            Assert.Same(nestBed, created.SupportBed);
            Assert.Same(nestBed, loaded.SupportBed);
        }

        var estimate = new EstimateTools(session, new MachineLookup(_ => null)).EstimateNest(planUnplanned: false);
        Assert.Contains("\"plates\"", estimate);
        Assert.Same(loaded, session.Nest);
        AssertBedsUnchanged();

        var posts = Path.Combine(directory, "Posts");
        Directory.CreateDirectory(posts);
        File.Copy(typeof(FakePost).Assembly.Location, Path.Combine(posts, "Fake.Posts.dll"));
        var cnc = Path.Combine(directory, "beds.cnc");
        var posted = new OutputTools(session).PostNest(cnc, FakePost.PostName, acknowledgeRisks: true, postsDir: posts);
        Assert.True(File.Exists(cnc), posted);
        Assert.Equal("plates=2 parts=5", File.ReadAllText(cnc));
        Assert.Same(loaded, session.Nest);
        AssertBedsUnchanged();
    }

    [Fact]
    public void PostHandsAMachineAwarePostTheNestsGasAndDensity()
    {
        var machine = new MachineConfig
        {
            Name = "Laser",
            Materials =
            {
                new MaterialConfig
                {
                    Name = "Mild Steel",
                    Density = 0.2836,
                    Thicknesses = { new ThicknessConfig { Value = 0.25, AssistGas = "Air" } },
                },
            },
        };
        var settings = SettingsWith(machine);

        var (session, _) = FilledSession();
        session.Nest.Machine = new NestMachine(machine.Id, machine.Name);
        session.Nest.Material = new Material("Mild Steel");
        session.Nest.Thickness = 0.25;
        var posts = Path.Combine(directory, "Posts");
        Directory.CreateDirectory(posts);
        File.Copy(typeof(FakePost).Assembly.Location, Path.Combine(posts, "Fake.Posts.dll"));

        var cnc = Path.Combine(directory, "machine.cnc");
        var posted = new OutputTools(session, settings).PostNest(cnc, FakeMachinePost.PostName, acknowledgeRisks: true, postsDir: posts);
        Assert.True(File.Exists(cnc), posted);
        Assert.Equal("gas=Air density=0.2836", File.ReadAllText(cnc));

        // Without the saved machines, the post gets nothing and still posts.
        var bare = Path.Combine(directory, "bare.cnc");
        new OutputTools(session).PostNest(bare, FakeMachinePost.PostName, acknowledgeRisks: true, postsDir: posts);
        Assert.Equal("gas= density=0", File.ReadAllText(bare));
    }

    [Fact]
    public void PostedProgramSaysWhatPostedIt()
    {
        var (session, output) = FilledSession();
        var posts = PostsWithFakes();
        string Posted()
        {
            var cnc = Path.Combine(directory, "source.cnc");
            var answer = output.PostNest(cnc, FakeSourcePost.PostName, acknowledgeRisks: true, postsDir: posts, overwrite: true);
            Assert.True(File.Exists(cnc), answer);
            return File.ReadAllText(cnc);
        }

        var posted = Posted();
        Assert.StartsWith("OPENNEST ", posted);
        Assert.DoesNotContain(" REV ", posted);
        Assert.EndsWith(" BY " + System.Environment.UserName, posted);
    }

    [Fact]
    public void PostWithoutANameUsesTheMachinesPost_AndAnotherNeedsConsentOnEachCall()
    {
        var machine = new MachineConfig { Name = "Laser", PostProcessor = typeof(FakePost).FullName };
        var (session, _) = FilledSession();
        session.Nest.Machine = new NestMachine(machine.Id, machine.Name);
        var output = new OutputTools(session, SettingsWith(machine));
        var posts = PostsWithFakes();

        var cnc = Path.Combine(directory, "job.cnc");
        var posted = output.PostNest(cnc, acknowledgeRisks: true, postsDir: posts);
        Assert.Contains($"Post: {FakePost.PostName} -> {cnc}", posted);

        // Accepting the verification warnings does not accept another machine's post.
        var other = Path.Combine(directory, "other.cnc");
        var blocked = output.PostNest(other, FakeMachinePost.PostName, acknowledgeRisks: true, postsDir: posts);
        Assert.Contains($"This nest is for Laser, which posts with {FakePost.PostName}.", blocked);
        Assert.Contains("allowOtherPost=true", blocked);
        Assert.False(ToolErrorResults.IsErrorText(blocked));
        Assert.False(File.Exists(other));

        output.PostNest(other, FakeMachinePost.PostName, acknowledgeRisks: true, allowOtherPost: true, postsDir: posts);
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void PostWithoutANameNeverGuesses()
    {
        var machine = new MachineConfig { Name = "Laser" };
        var (session, bare) = FilledSession();
        var output = new OutputTools(session, SettingsWith(machine));
        var posts = PostsWithFakes();
        var cnc = Path.Combine(directory, "job.cnc");

        var noMachine = output.PostNest(cnc, acknowledgeRisks: true, postsDir: posts);
        session.Nest.Machine = new NestMachine(machine.Id, machine.Name);
        var noPost = output.PostNest(cnc, acknowledgeRisks: true, postsDir: posts);
        var noSettings = bare.PostNest(cnc, acknowledgeRisks: true, postsDir: posts);

        Assert.StartsWith("Error: This nest has no machine.", noMachine);
        Assert.StartsWith("Error: Laser has no post.", noPost);
        Assert.Contains(FakePost.PostName, noPost);
        Assert.StartsWith("Error: the saved machines are not available", noSettings);
        Assert.False(File.Exists(cnc));
    }

    private string PostsWithFakes()
    {
        var posts = Path.Combine(directory, "Posts");
        Directory.CreateDirectory(posts);
        File.Copy(typeof(FakePost).Assembly.Location, Path.Combine(posts, "Fake.Posts.dll"));
        return posts;
    }

    [Fact]
    public void PostUsesTheServersSettingsBeforeItPreparesForTheNest_AndSavesNone()
    {
        var server = new FakeSettingsServer();
        server.Hold(SharedSettingKinds.Post, FakeJsonPost.Key, "{\"feed\":7}");
        var (session, _) = FilledSession();
        var output = new OutputTools(session, SettingsFrom(server.Source(CachePath)));
        var cnc = Path.Combine(directory, "job.cnc");

        var posted = output.PostNest(cnc, FakeJsonPost.PostName, acknowledgeRisks: true, postsDir: PostsWithFakes());

        Assert.True(File.Exists(cnc), posted);
        Assert.Equal("prepared={\"feed\":7} posted={\"feed\":7}", File.ReadAllText(cnc));
        Assert.DoesNotContain("could not be reached", posted);
        var held = Assert.Single(server.Records);
        Assert.Equal("{\"feed\":7}", held.Json);
        Assert.Equal(1, held.Revision);

        // Re-read for each post, not only when the copy is stale.
        server.Records.Clear();
        server.Hold(SharedSettingKinds.Post, FakeJsonPost.Key, "{\"feed\":8}");
        output.PostNest(cnc, FakeJsonPost.PostName, acknowledgeRisks: true, overwrite: true, postsDir: PostsDirectory);
        Assert.Equal("prepared={\"feed\":8} posted={\"feed\":8}", File.ReadAllText(cnc));
    }

    [Fact]
    public void PostKeepsThisPcsSettingsInFileModeAndWhenTheServerHoldsNone()
    {
        var server = new FakeSettingsServer();
        var (session, _) = FilledSession();
        var posts = PostsWithFakes();

        foreach (var shared in new[] { FileMode(), server.Source(CachePath) })
        {
            var cnc = Path.Combine(directory, Guid.NewGuid() + ".cnc");
            var posted = new OutputTools(session, SettingsFrom(shared))
                .PostNest(cnc, FakeJsonPost.PostName, acknowledgeRisks: true, postsDir: posts);
            Assert.True(File.Exists(cnc), posted);
            Assert.Equal("prepared=this PC posted=this PC", File.ReadAllText(cnc));
            Assert.DoesNotContain("nest server", posted);
        }
        Assert.Empty(server.Records);
    }

    [Fact]
    public void PostWritesNothingWhenTheServersSettingsCannotBeRead()
    {
        var server = new FakeSettingsServer();
        server.Hold(SharedSettingKinds.Post, FakeJsonPost.Key, FakeJsonPost.Unreadable);
        var (session, _) = FilledSession();
        var cnc = Path.Combine(directory, "job.cnc");

        var refused = new OutputTools(session, SettingsFrom(server.Source(CachePath)))
            .PostNest(cnc, FakeJsonPost.PostName, acknowledgeRisks: true, postsDir: PostsWithFakes());

        Assert.Equal($"Error: The shared {FakeJsonPost.PostName} settings on the nest server could not be read, "
            + "so nothing was posted. Not this post's settings.", refused);
        Assert.True(ToolErrorResults.IsErrorText(refused));
        Assert.False(File.Exists(cnc));
    }

    [Fact]
    public void PostUsesTheLastCopyReadWhileTheServerIsOffline_AndEveryAnswerSaysSo()
    {
        var server = new FakeSettingsServer();
        server.Hold(SharedSettingKinds.Post, FakeJsonPost.Key, "{\"feed\":7}");
        // An earlier session read the server, leaving its copy on this PC.
        Assert.NotNull(server.Source(CachePath).Current(refresh: true));
        server.Online = false;
        var (session, _) = FilledSession();
        var output = new OutputTools(session, SettingsFrom(server.Source(CachePath)));
        var posts = PostsWithFakes();

        foreach (var name in new[] { "first.cnc", "second.cnc" })
        {
            var cnc = Path.Combine(directory, name);
            var posted = output.PostNest(cnc, FakeJsonPost.PostName, acknowledgeRisks: true, postsDir: posts);
            Assert.True(File.Exists(cnc), posted);
            Assert.Equal("prepared={\"feed\":7} posted={\"feed\":7}", File.ReadAllText(cnc));
            var warning = posted.Split('\n')[0];
            Assert.StartsWith("Warning: The nest server could not be reached", warning);
            Assert.Contains("come from the copy read", warning);
            Assert.EndsWith("No route to the nest server.", warning);
            Assert.False(ToolErrorResults.IsErrorText(posted));
        }
    }

    private string PostsDirectory => Path.Combine(directory, "Posts");

    private string CachePath => Path.Combine(directory, "shared.json");

    private static SharedSettingsSource FileMode() => new(() => new NestStorageSettings(),
        _ => throw new InvalidOperationException("File mode never reaches the server."));

    // The machine alone, in File mode, in this test's own folder.
    private MachineSettingsSource SettingsWith(MachineConfig machine)
    {
        new LocalJsonProvider(Path.Combine(directory, "Machines")).SaveMachine(machine);
        return SettingsFrom(FileMode());
    }

    private MachineSettingsSource SettingsFrom(SharedSettingsSource shared) =>
        new(shared, new MachineUserSettingsFile(Path.Combine(directory, "user-settings.json")),
            Path.Combine(directory, "Machines"), Path.Combine(directory, "defaults.json"),
            Path.Combine(directory, "clamps.json"), Path.Combine(directory, "grid.json"));

    /// <summary>Writes the settings it held when it prepared for the nest and when it posted.</summary>
    internal sealed class FakeJsonPost : IJsonConfigPostProcessor, IPostProcessorNestAware
    {
        public const string PostName = "MCP Json Test Post";
        public const string Unreadable = "{\"unreadable\":true}";

        private string settings = "this PC";
        private string prepared = "";

        /// <summary>The key of its shared settings.</summary>
        public static string Key => typeof(FakeJsonPost).FullName!;

        public string Name => PostName;
        public string Author => "Tests";
        public string Description => "Writes the settings it was given";
        public object Config => settings;

        public void SaveConfig() => throw new InvalidOperationException("Posting saves no settings.");

        public string SerializeConfig() => throw new InvalidOperationException("Posting uploads no settings.");

        public void LoadConfig(string json) => settings = json == Unreadable
            ? throw new System.Text.Json.JsonException("Not this post's settings.")
            : json;

        public void PrepareForNest(Nest nest) => prepared = settings;

        public void Post(Nest nest, Stream outputStream)
        {
            using var writer = new StreamWriter(outputStream);
            writer.Write($"prepared={prepared} posted={settings}");
        }

        public void Post(Nest nest, string outputFile)
        {
            using var stream = File.Create(outputFile);
            Post(nest, stream);
        }
    }

    private static CNC.Program Square(double size)
    {
        var program = new CNC.Program();
        program.MoveTo(0, 0);
        program.LineTo(0, size);
        program.LineTo(size, size);
        program.LineTo(size, 0);
        program.LineTo(0, 0);
        return program;
    }

    [Fact]
    public void SaveNestKeepsTheLoadedNestsMachineSettings()
    {
        var session = new NestSession
        {
            Nest = new Nest("job")
            {
                CommonLineUsage = CommonLines.CommonLineUsage.Whenever,
                MinimumRemnantDimension = 7,
            },
        };
        session.Nest.Drawings.Add(new Drawing("square", new CNC.Program()));
        var path = Path.Combine(directory, "settings.nest");

        Assert.StartsWith("Saved nest", new InputTools(session).SaveNest(path));

        var saved = new IO.NestReader(path).Read();
        Assert.Equal("job", saved.Name);
        Assert.Equal(CommonLines.CommonLineUsage.Whenever, saved.CommonLineUsage);
        Assert.Equal(7, saved.MinimumRemnantDimension);
    }

    internal sealed class FakeMachinePost : IPostProcessor, IPostProcessorMachineAware
    {
        public const string PostName = "MCP Machine Test Post";

        private PostMachineValues values = PostMachineValues.None;

        public string Name => PostName;
        public string Author => "Tests";
        public string Description => "Writes the machine values it was handed";

        public void UseMachineValues(Nest nest, PostMachineValues values) => this.values = values;

        public void Post(Nest nest, Stream outputStream)
        {
            using var writer = new StreamWriter(outputStream);
            writer.Write(FormattableString.Invariant($"gas={values.AssistGas} density={values.MaterialDensity}"));
        }

        public void Post(Nest nest, string outputFile)
        {
            using var stream = File.Create(outputFile);
            Post(nest, stream);
        }
    }

    internal sealed class FakeSourcePost : IPostProcessor, IPostProcessorSourceAware
    {
        public const string PostName = "MCP Source Test Post";

        private PostSource source;

        public string Name => PostName;
        public string Author => "Tests";
        public string Description => "Writes the source it was handed";

        public void UseSource(Nest nest, PostSource source) => this.source = source;

        public void Post(Nest nest, Stream outputStream)
        {
            using var writer = new StreamWriter(outputStream);
            writer.Write(source?.Comment);
        }

        public void Post(Nest nest, string outputFile)
        {
            using var stream = File.Create(outputFile);
            Post(nest, stream);
        }
    }

    internal sealed class FakePost : IPostProcessor
    {
        public const string PostName = "MCP Test Post";

        public string Name => PostName;
        public string Author => "Tests";
        public string Description => "Writes plate and part counts";

        public void Post(Nest nest, Stream outputStream)
        {
            using var writer = new StreamWriter(outputStream);
            writer.Write($"plates={nest.Plates.Count} parts={nest.Plates.Sum(p => p.Parts.Count)}");
        }

        public void Post(Nest nest, string outputFile)
        {
            using var stream = File.Create(outputFile);
            Post(nest, stream);
        }
    }
}
