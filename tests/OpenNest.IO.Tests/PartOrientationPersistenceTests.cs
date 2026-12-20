using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenNest.IO.Tests;

public class PartOrientationPersistenceTests
{
    [Fact]
    public void OneWay_RoundTrips()
    {
        var bytes = Write(new Nest("one way") { PartOrientation = PartOrientation.OneWay });

        Assert.Equal("oneWay", NestJson(bytes)["partOrientation"]!.GetValue<string>());
        Assert.Equal(PartOrientation.OneWay, new NestReader(new MemoryStream(bytes)).Read().PartOrientation);
    }

    [Fact]
    public void Any_IsOmitted()
    {
        var bytes = Write(new Nest("any"));

        Assert.False(NestJson(bytes).ContainsKey("partOrientation"));
        Assert.Equal(PartOrientation.Any, new NestReader(new MemoryStream(bytes)).Read().PartOrientation);
    }

    [Theory]
    [InlineData("sideways")]
    [InlineData("")]
    public void Unknown_ReadsAny(string value)
    {
        Assert.Equal(PartOrientation.Any, PartOrientationNames.Parse(value));
        Assert.Equal(PartOrientation.Any, PartOrientationNames.Parse(null));
        Assert.Equal(PartOrientation.OneWay, PartOrientationNames.Parse("ONEWAY"));
    }

    private static byte[] Write(Nest nest)
    {
        using var stream = new MemoryStream();
        Assert.True(new NestWriter(nest).Write(stream));
        return stream.ToArray();
    }

    private static JsonObject NestJson(byte[] archive)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("nest.json")!.Open(), Encoding.UTF8);
        return JsonNode.Parse(reader.ReadToEnd())!.AsObject();
    }
}
