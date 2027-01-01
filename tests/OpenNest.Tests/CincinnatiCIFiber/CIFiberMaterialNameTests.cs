using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// The CI Fiber post lists one name per material: "Mild Steel" and "Stainless Steel". Steel
/// under another name ("Carbon Steel", as the Cincinnati CL post's libraries call it) has no
/// row and is refused, so a second name cannot miss a gas row and quietly post the first
/// name's code.
/// </summary>
public class CIFiberMaterialNameTests
{
    private static CIFiberPostConfig LoadShipped()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "OpenNest.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var path = Path.Combine(
            dir!.FullName,
            "src", "Posts",
            "OpenNest.Posts.CincinnatiCIFiber",
            "OpenNest.Posts.CincinnatiCIFiber.json"
        );
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        return JsonSerializer.Deserialize<CIFiberPostConfig>(File.ReadAllText(path), options)!;
    }

    public static IEnumerable<object[]> Configs()
    {
        yield return new object[] { "shipped json" };
        yield return new object[] { "built-in default" };
    }

    private static CIFiberPostConfig For(string source) =>
        source == "shipped json" ? LoadShipped() : new CIFiberPostConfig();

    [Theory]
    [MemberData(nameof(Configs))]
    public void CarbonSteel_HasNoRowAndIsRefused(string source)
    {
        var config = For(source);

        Assert.False(config.MaterialCodes.ContainsKey("Carbon Steel"), $"{source}: Carbon Steel is listed");
        Assert.Null(config.ResolveMaterialCode("Carbon Steel"));
        Assert.Null(config.ResolveMaterialCode("Carbon Steel", "N2"));
    }

    [Theory]
    [MemberData(nameof(Configs))]
    public void MildSteel_MapsToMSN(string source)
    {
        var codes = For(source).MaterialCodes;

        Assert.True(codes.TryGetValue("Mild Steel", out var code), $"{source}: no Mild Steel entry");
        Assert.Equal("MSN", code);
    }

    [Theory]
    [MemberData(nameof(Configs))]
    public void StainlessSteel_MapsToSSN(string source)
    {
        Assert.Equal("SSN", For(source).ResolveMaterialCode("Stainless Steel"));
    }

    [Theory]
    [MemberData(nameof(Configs))]
    public void MildSteel_CutWithOxygen_MapsToMS(string source)
    {
        var config = For(source);

        Assert.Equal("MS", config.ResolveMaterialCode("Mild Steel", "O2"));
        Assert.Equal("MSN", config.ResolveMaterialCode("Mild Steel", "N2"));
        Assert.Equal("MSN", config.ResolveMaterialCode("Mild Steel"));
    }

    [Theory]
    [MemberData(nameof(Configs))]
    public void Aluminum_MapsToAL(string source)
    {
        Assert.Equal("AL", For(source).ResolveMaterialCode("Aluminum", "N2"));
    }

    [Fact]
    public void ShippedJson_MatchesTheBuiltInDefaults()
    {
        Assert.Equal(
            JsonSerializer.Serialize(new CIFiberPostConfig()),
            JsonSerializer.Serialize(LoadShipped()));
    }
}
