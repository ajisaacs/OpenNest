using System.Text.Json.Nodes;
using OpenNest.Data;

namespace OpenNest.Tests.Data;

/// <summary>The machine's post in machine files and the shared settings' JSON.</summary>
public class MachinePostProcessorTests : IDisposable
{
    private const string Post = "Acme.Posts.LaserPost";
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, true);
    }

    [Fact]
    public void ItRoundTrips_AndAMachineSavedBeforeItHasNone()
    {
        var provider = new LocalJsonProvider(_testDir);
        var machine = new MachineConfig { Name = "Laser", PostProcessor = Post };
        provider.SaveMachine(machine);
        Assert.Equal(Post, provider.GetMachine(machine.Id)!.PostProcessor);
        Assert.Equal(Post, machine.Copy("Laser (copy)").PostProcessor);

        var path = Path.Combine(_testDir, $"{machine.Id}.json");
        var file = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True(file.Remove("postProcessor"));
        File.WriteAllText(path, file.ToJsonString());
        Assert.Null(provider.GetMachine(machine.Id)!.PostProcessor);
    }

    [Fact]
    public void TheSharedSettingsTakeAClearedPost_ButNotADroppedOne()
    {
        var machine = new MachineConfig { Name = "Laser", PostProcessor = Post };
        var stored = SharedMachineProvider.Serialize(machine);
        machine.PostProcessor = null;
        var cleared = SharedMachineProvider.Serialize(machine);
        var dropped = JsonNode.Parse(stored)!.AsObject();
        dropped.Remove("postProcessor");

        Assert.Null(SharedSettingRules.GetReplaceError(SharedSettingKinds.Machine, stored, cleared));
        Assert.Contains("postProcessor",
            SharedSettingRules.GetReplaceError(SharedSettingKinds.Machine, stored, dropped.ToJsonString()));
    }
}
