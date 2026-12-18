using System.Text.Json.Nodes;
using OpenNest.Geometry;
using OpenNest.Shapes;
using static OpenNest.IO.Tests.NestArchiveJson;

namespace OpenNest.IO.Tests;

/// <summary>
/// Grain marks placed by hand (<see cref="Plate.GrainMarkSpots"/>) survive the .nest round trip as
/// an optional <c>grainMarks</c> key; files without it load with none and write none.
/// </summary>
public class GrainMarkPersistenceTests
{
    private static Nest NestWithPlate(params Vector[] spots)
    {
        var nest = new Nest("marked") { Material = new Material("Mild Steel", "A36"), Thickness = 0.25 };
        var drawing = new RectangleShape { Name = "SYN", Length = 4, Width = 2 }.GetDrawing();
        nest.Drawings.Add(drawing);
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        plate.GrainMarkSpots.AddRange(spots);
        nest.Plates.Add(plate);
        return nest;
    }

    [Fact]
    public void PlacedMarksRoundTripInOrder()
    {
        var spots = new[] { new Vector(80.125, 30.5), new Vector(12, 0.1 + 0.2) };

        var (reopened, warnings) = RoundTrip(ArchiveBytes(NestWithPlate(spots)));

        Assert.Equal(spots, Assert.Single(reopened.Plates).GrainMarkSpots);
        Assert.Empty(warnings);
    }

    [Fact]
    public void NoPlacedMarks_WritesNoKey()
    {
        var json = NestJson(ArchiveBytes(NestWithPlate()));

        Assert.False(json["plates"]![0]!.AsObject().ContainsKey("grainMarks"));
    }

    [Fact]
    public void PlacedMarks_AreWrittenAsPoints()
    {
        var json = NestJson(ArchiveBytes(NestWithPlate(new Vector(80, 30))));

        Assert.Equal("[{\"x\":80,\"y\":30}]", json["plates"]![0]!["grainMarks"]!.ToJsonString());
    }

    [Theory]
    [InlineData("\"80,30\"", 0)]
    [InlineData("{}", 0)]
    [InlineData("[{\"x\":80,\"y\":30},{\"x\":\"1\",\"y\":2},5,{\"x\":1}]", 1)]
    public void MalformedValues_SkipWhatCannotBeRead(string value, int kept)
    {
        var archive = ArchiveBytes(NestWithPlate(new Vector(1, 1)));
        var json = NestJson(archive);
        json["plates"]![0]!["grainMarks"] = JsonNode.Parse(value);

        var (reopened, _) = RoundTrip(ReplaceNestJson(archive, json));

        Assert.Equal(kept, Assert.Single(reopened.Plates).GrainMarkSpots.Count);
    }

    [Fact]
    public void EmptyPlateWithAPlacedMark_IsKept()
    {
        var nest = new Nest("marked");
        var plate = new Plate(60, 120);
        plate.GrainMarkSpots.Add(new Vector(10, 10));
        nest.Plates.Add(plate);

        var (reopened, _) = RoundTrip(ArchiveBytes(nest));

        Assert.Equal(new Vector(10, 10), Assert.Single(Assert.Single(reopened.Plates).GrainMarkSpots));
    }

    [Fact]
    public void Snapshot_CarriesThePlacedMarks()
    {
        var restored = NestSnapshot.Capture(NestWithPlate(new Vector(80, 30))).Restore();

        Assert.Equal(new Vector(80, 30), Assert.Single(restored.Plates[0].GrainMarkSpots));
    }
}
