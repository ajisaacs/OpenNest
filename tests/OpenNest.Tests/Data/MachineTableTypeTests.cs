using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OpenNest.Data;
using OpenNest.Estimating;

namespace OpenNest.Tests.Data;

/// <summary>The machine's table type in machine files and the shared settings' JSON.</summary>
public class MachineTableTypeTests : IDisposable
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, true);
    }

    // The nest server's wire shape (shared settings): camel case, enum names, names case ignored.
    private static readonly JsonSerializerOptions Wire = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private string PathOf(MachineConfig machine) => Path.Combine(_testDir, $"{machine.Id}.json");

    [Fact]
    public void ASingleTableRoundTrips_AndTwoPalletsIsNotWritten()
    {
        var provider = new LocalJsonProvider(_testDir);
        var single = new MachineConfig { Name = "Plasma", TableType = MachineTableType.SingleTable };
        var shuttle = new MachineConfig { Name = "Laser" };

        provider.SaveMachine(single);
        provider.SaveMachine(shuttle);

        Assert.Equal(MachineTableType.SingleTable, provider.GetMachine(single.Id)!.TableType);
        Assert.Contains("\"tableType\": \"singleTable\"", File.ReadAllText(PathOf(single)));
        Assert.Equal(MachineTableType.TwoPallet, provider.GetMachine(shuttle.Id)!.TableType);
        Assert.DoesNotContain("tableType", File.ReadAllText(PathOf(shuttle)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheSharedSettingsCarryIt()
    {
        var machine = new MachineConfig { Name = "Plasma", TableType = MachineTableType.SingleTable };

        var json = JsonSerializer.Serialize(machine, Wire);
        var read = JsonSerializer.Deserialize<MachineConfig>(json, Wire)!;

        Assert.Equal(MachineTableType.SingleTable, read.TableType);
        Assert.DoesNotContain("tableType", JsonSerializer.Serialize(new MachineConfig(), Wire));
    }

    [Theory]
    [InlineData("\"conveyor\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("{ \"kind\": \"single\" }")]
    public void AnUnknownValueReadsAsTwoPallets_AndIsKeptOnSave(string value)
    {
        var provider = new LocalJsonProvider(_testDir);
        var machine = new MachineConfig { Name = "Newer" };
        provider.SaveMachine(machine);
        var file = JsonNode.Parse(File.ReadAllText(PathOf(machine)))!.AsObject();
        file["tableType"] = JsonNode.Parse(value);
        File.WriteAllText(PathOf(machine), file.ToJsonString());

        var loaded = provider.GetMachine(machine.Id)!;
        Assert.Equal(MachineTableType.TwoPallet, loaded.TableType);

        provider.SaveMachine(loaded);
        var saved = JsonNode.Parse(File.ReadAllText(PathOf(machine)))!.AsObject();
        if (value == "null")
            Assert.False(saved.ContainsKey("tableType"));
        else
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(value), saved["tableType"]));
    }

    [Fact]
    public void AnyCaseOfAKnownNameReads()
    {
        var machine = JsonSerializer.Deserialize<MachineConfig>("{\"tableType\":\"SingleTable\"}", Wire)!;

        Assert.Equal(MachineTableType.SingleTable, machine.TableType);
    }

    [Fact]
    public void BackToTwoPallets_IsWrittenOut_SoTheSharedSettingsAcceptTheSave()
    {
        var machine = new MachineConfig { TableType = MachineTableType.SingleTable };
        var stored = JsonSerializer.Serialize(machine, Wire);
        machine.TableType = MachineTableType.TwoPallet;
        var json = JsonSerializer.Serialize(machine, Wire);

        Assert.Contains("\"tableType\":\"twoPallet\"", json);
        Assert.Equal(MachineTableType.TwoPallet, JsonSerializer.Deserialize<MachineConfig>(json, Wire)!.TableType);
        Assert.Null(SharedSettingRules.GetReplaceError(SharedSettingKinds.Machine, stored, json));
        Assert.DoesNotContain("tableType", JsonSerializer.Serialize(new MachineConfig { TableType = MachineTableType.TwoPallet }, Wire));
    }

    [Fact]
    public void AnOlderBuildThatDropsTheTableIsRefused()
    {
        var machine = new MachineConfig { TableType = MachineTableType.SingleTable };
        var stored = JsonSerializer.Serialize(machine, Wire);
        var older = JsonNode.Parse(stored)!.AsObject();
        older.Remove("tableType");

        Assert.Contains("tableType", SharedSettingRules.GetReplaceError(SharedSettingKinds.Machine, stored, older.ToJsonString()));
    }
}
