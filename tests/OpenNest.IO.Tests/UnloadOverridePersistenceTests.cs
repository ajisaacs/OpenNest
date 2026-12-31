using static OpenNest.IO.Tests.NestArchiveJson;

namespace OpenNest.IO.Tests;

public class UnloadOverridePersistenceTests
{
    [Theory]
    [InlineData(UnloadHandling.OnePerson, "onePerson")]
    [InlineData(UnloadHandling.TwoPeople, "twoPeople")]
    [InlineData(UnloadHandling.Crane, "crane")]
    public void UnloadOverride_RoundTrips(UnloadHandling handling, string name)
    {
        var drawing = DrawingPackageFixture.Build();
        drawing.UnloadOverride = handling;
        var bytes = ArchiveBytes(drawing);

        var (nest, warnings) = RoundTrip(bytes);

        Assert.Empty(warnings);
        Assert.Equal(handling, Assert.Single(nest.Drawings).UnloadOverride);
        Assert.Equal(name, (string?)DrawingJson(bytes)["unload"]);
    }

    [Fact]
    public void Automatic_IsOmitted()
    {
        var bytes = ArchiveBytes(DrawingPackageFixture.Build());

        var (nest, _) = RoundTrip(bytes);

        Assert.Null(Assert.Single(nest.Drawings).UnloadOverride);
        Assert.False(DrawingJson(bytes).ContainsKey("unload"));
    }

    [Fact]
    public void AnUnknownValue_ReadsAsAutomatic()
    {
        var drawing = DrawingPackageFixture.Build();
        drawing.UnloadOverride = UnloadHandling.Crane;
        var json = NestJson(ArchiveBytes(drawing));
        json["drawings"]![0]!["unload"] = "forklift";

        var (nest, _) = RoundTrip(ReplaceNestJson(ArchiveBytes(drawing), json));

        Assert.Null(Assert.Single(nest.Drawings).UnloadOverride);
    }

    [Fact]
    public void TheGeometryKey_IgnoresIt()
    {
        // Pasting parts of a drawing set to Crane into a nest whose same drawing is Automatic is the same drawing.
        var automatic = DrawingPackageFixture.Build();
        var crane = DrawingPackageFixture.Build();
        crane.UnloadOverride = UnloadHandling.Crane;

        Assert.Equal(DrawingPackage.GeometryKey(DrawingPackage.Write(automatic, Units.Inches)),
            DrawingPackage.GeometryKey(DrawingPackage.Write(crane, Units.Inches)));
    }

    [Fact]
    public void TheGeometryKey_IgnoresTheTreadSide()
    {
        // A library drawing saved before tread sides were read is still the file it came from.
        var before = DrawingPackageFixture.Build();
        var noted = DrawingPackageFixture.Build();
        noted.TreadSide = TreadSide.Up;

        Assert.Equal(DrawingPackage.GeometryKey(DrawingPackage.Write(before, Units.Inches)),
            DrawingPackage.GeometryKey(DrawingPackage.Write(noted, Units.Inches)));
    }

    [Fact]
    public void ASnapshot_KeepsIt()
    {
        var drawing = DrawingPackageFixture.Build();
        drawing.UnloadOverride = UnloadHandling.TwoPeople;
        var nest = new Nest(drawing.Name);
        nest.Drawings.Add(drawing);

        var copy = NestSnapshot.Capture(nest).Restore();

        Assert.Equal(UnloadHandling.TwoPeople, Assert.Single(copy.Drawings).UnloadOverride);
    }

    private static System.Text.Json.Nodes.JsonObject DrawingJson(byte[] archive) =>
        NestJson(archive)["drawings"]!.AsArray().Single()!.AsObject();
}
