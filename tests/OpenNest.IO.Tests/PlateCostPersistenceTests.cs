using System.Text.Json.Nodes;
using OpenNest.Geometry;
using OpenNest.Shapes;
using static OpenNest.IO.Tests.NestArchiveJson;

namespace OpenNest.IO.Tests;

/// <summary>
/// A plate's sheet cost and charge-full-sheet choice, and the nest's default sheet cost, survive the
/// .nest round trip as optional keys; files without them load as not set and write none.
/// Costs are made up.
/// </summary>
public class PlateCostPersistenceTests
{
    private static Nest NestWithPlate(double? cost = null, bool? chargeFullSheet = null, double? defaultCost = null)
    {
        var nest = new Nest("priced") { Material = new Material("Mild Steel", "A36"), Thickness = 0.25 };
        nest.PlateDefaults.Cost = defaultCost;
        var drawing = new RectangleShape { Name = "SYN", Length = 4, Width = 2 }.GetDrawing();
        nest.Drawings.Add(drawing);
        var plate = new Plate(60, 120) { Quantity = 2, Cost = cost, ChargeFullSheet = chargeFullSheet };
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        nest.Plates.Add(plate);
        return nest;
    }

    [Theory]
    [InlineData(125.5, true)]
    [InlineData(0.0, false)]
    public void CostAndChargeFullSheetRoundTrip(double cost, bool chargeFullSheet)
    {
        var (reopened, warnings) = RoundTrip(ArchiveBytes(NestWithPlate(cost, chargeFullSheet, defaultCost: 99.25)));

        var plate = Assert.Single(reopened.Plates);
        Assert.Equal(cost, plate.Cost);
        Assert.Equal(chargeFullSheet, plate.ChargeFullSheet);
        Assert.Equal(99.25, reopened.PlateDefaults.Cost);
        Assert.Empty(warnings);
    }

    [Fact]
    public void UnsetValues_WriteNoKeys()
    {
        var json = NestJson(ArchiveBytes(NestWithPlate()));

        var plate = json["plates"]![0]!.AsObject();
        Assert.False(plate.ContainsKey("cost"));
        Assert.False(plate.ContainsKey("chargeFullSheet"));
        Assert.False(json["plateDefaults"]!.AsObject().ContainsKey("cost"));
    }

    [Fact]
    public void OldFileWithoutTheKeys_LoadsAsNotSetAndWritesTheSameJson()
    {
        var archive = ArchiveBytes(NestWithPlate(10, true, 20));
        var json = NestJson(archive);
        Assert.True(json["plates"]![0]!.AsObject().Remove("cost"));
        Assert.True(json["plates"]![0]!.AsObject().Remove("chargeFullSheet"));
        Assert.True(json["plateDefaults"]!.AsObject().Remove("cost"));
        var old = ReplaceNestJson(archive, json);

        var (reopened, _) = RoundTrip(old);

        var plate = Assert.Single(reopened.Plates);
        Assert.Null(plate.Cost);
        Assert.Null(plate.ChargeFullSheet);
        Assert.Null(reopened.PlateDefaults.Cost);
        var rewritten = NestJson(ArchiveBytes(reopened));
        Assert.Equal(json["plates"]!.ToJsonString(), rewritten["plates"]!.ToJsonString());
        Assert.Equal(json["plateDefaults"]!.ToJsonString(), rewritten["plateDefaults"]!.ToJsonString());
    }

    [Theory]
    [InlineData("\"12\"", "1")]
    [InlineData("-3", "true")]
    [InlineData("null", "null")]
    [InlineData("{}", "\"yes\"")]
    public void MalformedValues_ReadAsNotSet(string cost, string chargeFullSheet)
    {
        var archive = ArchiveBytes(NestWithPlate(10, true, 20));
        var json = NestJson(archive);
        json["plates"]![0]!["cost"] = JsonNode.Parse(cost);
        json["plates"]![0]!["chargeFullSheet"] = JsonNode.Parse(chargeFullSheet);
        json["plateDefaults"]!["cost"] = JsonNode.Parse(cost);

        var (reopened, _) = RoundTrip(ReplaceNestJson(archive, json));

        var plate = Assert.Single(reopened.Plates);
        Assert.Null(plate.Cost);
        Assert.Equal(chargeFullSheet == "true" ? true : null, plate.ChargeFullSheet);
        Assert.Null(reopened.PlateDefaults.Cost);
    }

    [Fact]
    public void Snapshot_CarriesTheCosts()
    {
        var restored = NestSnapshot.Capture(NestWithPlate(42, false, 7)).Restore();

        Assert.Equal((42.0, false, 7.0), (restored.Plates[0].Cost, restored.Plates[0].ChargeFullSheet, restored.PlateDefaults.Cost));
    }

    [Fact]
    public void CopyLayout_KeepsTheSheetsCost()
    {
        var copy = NestWithPlate(42, true).Plates[0].CopyLayout();

        Assert.Equal((42.0, true), (copy.Cost, copy.ChargeFullSheet));
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Cost_RefusesNegativeAndNonFiniteValues(double cost)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Plate { Cost = cost });
        Assert.Throws<ArgumentOutOfRangeException>(() => new Nest().PlateDefaults.Cost = cost);
    }
}
