using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Desktop.Tests;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;
using static OpenNest.FrontEnd.Tests.ConsoleHost;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// The CI Fiber post's settings in Database mode: the nest server's when it holds them, for posting
/// from the Console and for reading a program back in both front ends. The server is in memory.
/// See docs/shared-settings.md.
/// </summary>
public partial class PostedProgramFrontEndTests
{
    private const string PostKey = "OpenNest.Posts.CincinnatiCIFiber.CIFiberPostProcessor";

    // A start macro and a material code this PC's settings do not have.
    private const string ServerSettings =
        "{ \"ProgramStartMacro\": \"ACMESTART.NC\", \"MaterialCodes\": { \"Mild Steel\": \"ACME1\" } }";

    private readonly FakeSettingsServer server = new();

    private string CachePath => Path.Combine(directory, "shared.json");

    private void HoldPostSettings(string json)
    {
        server.Records.Clear();
        server.Hold(SharedSettingKinds.Post, PostKey, json);
    }

    private static SharedSettingsSource FileModeSource() =>
        new(() => new NestStorageSettings { Mode = NestStorageMode.File, ServerUrl = FakeSettingsServer.Url },
            _ => throw new InvalidOperationException("File mode never reaches the server."));

    private MachineSettingsSource ServerMachines() =>
        new(server.Source(CachePath), new MemoryUserSettings(), Path.Combine(directory, "Machines"));

    // Plans and posts the fixture nest, saving the nest as well.
    private (int Code, string Output, string Cnc, string Saved) PostWith(SharedSettingsSource shared, string name)
    {
        var cnc = Path.Combine(directory, name + ".cnc");
        var saved = Path.Combine(directory, name + "-saved.nest");
        var (code, output) = Captured(() => RunConsoleWith(shared, WriteNest(), "--no-fill", "--plan-cutting",
            "--cutting-params", Settings(), "--posts-dir", PostsDirectory, "--post", PostName, "--post-output", cnc,
            "--output", saved, "--acknowledge-post-risks"));
        return (code, output, cnc, saved);
    }

    private string PostWithServerSettings()
    {
        HoldPostSettings(ServerSettings);
        var posted = PostWith(server.Source(CachePath), "server");
        Assert.True(posted.Code == 0, posted.Output);
        return posted.Cnc;
    }

    private void AssertServerUntouched(string json)
    {
        var held = Assert.Single(server.Records);
        Assert.Equal(json, held.Json);
        Assert.Equal(1, held.Revision);
    }

    [Fact]
    public void Console_PostsWithTheServersSettings_AndNeverSavesAny()
    {
        var cnc = File.ReadAllText(PostWithServerSettings());

        Assert.Contains("L ACMESTART.NC", cnc);
        Assert.Contains("ACME1", cnc);
        AssertServerUntouched(ServerSettings);
        Assert.DoesNotContain("ACME", File.ReadAllText(Path.Combine(PostsDirectory, "settings", "OpenNest.Posts.CincinnatiCIFiber.json")));
    }

    [Fact]
    public void Console_FileModeAndAServerWithoutThePost_UseThisPcsSettings()
    {
        var file = PostWith(FileModeSource(), "file");
        var none = PostWith(server.Source(CachePath), "none");

        Assert.True(file.Code == 0, file.Output);
        Assert.True(none.Code == 0, none.Output);
        Assert.Contains("L PROGRAMSTART.NC", Body(file.Cnc));
        Assert.Equal(Body(file.Cnc), Body(none.Cnc));
        Assert.DoesNotContain("nest server", file.Output + none.Output);
        Assert.Empty(server.Records);
    }

    [Fact]
    public void Console_UnreadableServerSettings_SaveAndPostNothing()
    {
        HoldPostSettings("[]");

        var refused = PostWith(server.Source(CachePath), "refused");

        Assert.Equal(1, refused.Code);
        Assert.Contains($"Error: The shared {PostName} settings on the nest server could not be read, so nothing was posted.", refused.Output);
        Assert.False(File.Exists(refused.Cnc) || File.Exists(refused.Saved));
    }

    [Fact]
    public void Console_Offline_PostsWithTheLastCopyReadAndSaysSoOnce()
    {
        var online = PostWithServerSettings();
        server.Online = false;

        var offline = PostWith(server.Source(CachePath), "offline");

        Assert.True(offline.Code == 0, offline.Output);
        Assert.Equal(Body(online), Body(offline.Cnc));
        var warning = Assert.Single(offline.Output.Split('\n'), line => line.Contains("could not be reached"));
        Assert.StartsWith("Warning: The nest server could not be reached", warning);
        Assert.Contains("come from the copy read", warning);
    }

    [Fact]
    public void Console_Offline_WithNoCopyRead_PostsWithThisPcsSettingsAndSaysSo()
    {
        server.Online = false;

        var posted = PostWith(server.Source(CachePath), "offline");

        Assert.True(posted.Code == 0, posted.Output);
        Assert.Contains("L PROGRAMSTART.NC", Body(posted.Cnc));
        Assert.Contains("come from this PC's own settings", posted.Output);
    }

    [Fact]
    public void Console_ReadsAProgramBackWithTheServersSettings()
    {
        var program = PostWithServerSettings();
        var saved = Path.Combine(directory, "rebuilt.nest");

        // Without --post: the program is only read, compared and saved.
        var (code, output) = Captured(() => RunConsoleWith(server.Source(CachePath), program, "--posts-dir", PostsDirectory,
            "--compare-program", program, "--output", saved));

        Assert.True(code == 0, output);
        Assert.DoesNotContain("has no row", output);
        Assert.Equal("Mild Steel", new NestReader(saved).Read().Material.Name);

        // This PC's settings do not know the code, which shows whose were used above.
        (code, output) = Captured(() => RunConsoleWith(FileModeSource(), program, "--posts-dir", PostsDirectory, "--no-save"));
        Assert.True(code == 0, output);
        Assert.Contains("has no row", output);
    }

    [Fact]
    public void Console_UnreadableServerSettings_ReadNoProgram()
    {
        var program = PostWithServerSettings();
        HoldPostSettings("[]");
        var saved = Path.Combine(directory, "rebuilt.nest");

        var (code, output) = Captured(() => RunConsoleWith(server.Source(CachePath), program, "--posts-dir", PostsDirectory,
            "--output", saved));

        Assert.Equal(1, code);
        Assert.Contains("could not be read, so the program was not read.", output);
        Assert.False(File.Exists(saved));
    }

    [Fact]
    public async Task Mcp_ReadsAProgramBackWithTheServersSettings()
    {
        var program = PostWithServerSettings();
        var machines = ServerMachines();
        var session = new NestSession();

        var loaded = await new InputTools(session, machines: machines).LoadNest(program, postsDir: PostsDirectory);
        var compared = new ProgramTools(session, machines).ComparePrograms(program, program, postsDir: PostsDirectory);

        Assert.Equal("Mild Steel", session.Nest.Material.Name);
        Assert.DoesNotContain("has no row", loaded + compared);
        Assert.DoesNotContain("could not be reached", loaded + compared);

        // Without the shared settings, this PC's are used, which do not know the code.
        Assert.Contains("has no row", new ProgramTools().ComparePrograms(program, program, postsDir: PostsDirectory));

        server.Online = false;
        loaded = await new InputTools(session, machines: machines).LoadNest(program, postsDir: PostsDirectory);
        compared = new ProgramTools(session, machines).ComparePrograms(program, program, postsDir: PostsDirectory);
        Assert.StartsWith("Warning: The nest server could not be reached", loaded);
        Assert.StartsWith("Warning: The nest server could not be reached", compared);
        Assert.DoesNotContain("has no row", loaded + compared);
    }

    [Fact]
    public async Task Mcp_UnreadableServerSettings_ReadNoProgramAndKeepTheSession()
    {
        var program = PostWithServerSettings();
        HoldPostSettings("[]");
        var machines = ServerMachines();
        var session = new NestSession();
        var nest = session.Nest;

        var loaded = await new InputTools(session, machines: machines).LoadNest(program, postsDir: PostsDirectory);
        var compared = new ProgramTools(session, machines).ComparePrograms(program, program, postsDir: PostsDirectory);

        Assert.StartsWith("Error: cannot read", loaded);
        Assert.Contains("so the program was not read.", loaded);
        Assert.Same(nest, session.Nest);
        Assert.StartsWith("Error: cannot read", compared);
    }
}
