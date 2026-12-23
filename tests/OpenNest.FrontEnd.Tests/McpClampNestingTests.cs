using OpenNest.Clamps;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// autonest_job and autonest_plate nest clear of the machine clamps on every sheet, and each plate
/// they commit holds the clamps its layout was solved with.
/// </summary>
[Collection("FrontEndRegistry")]
public class McpClampNestingTests
{
    private static ClampRail Rail() => new(6, 6, new[] { 12.0, 48, 84 });

    // A 48 x 96 plate and a 10 x 20 rectangle; 30 of them need two sheets.
    private static NestSession Session()
    {
        var session = new NestSession { Nest = new Nest("clamps") };
        new InputTools(session).CreateDrawing("bar", "rectangle", 10, 20);
        session.Nest.Plates.Add(new Plate(48, 96) { Quantity = 1 });
        return session;
    }

    private static string Nest(NestSession session, SheetStockInput[]? sheets = null, bool noNewPlates = false,
        int quantity = 30) =>
        new NestingTools(session).AutoNestJob(0, McpItems.Of(("bar", quantity)), "Rectangles", noNewPlates, sheets);

    private static SheetStockInput Sheet(double width, double length, int quantity) =>
        new() { Width = width, Length = length, Quantity = quantity };

    private static List<Plate> Nested(NestSession session) =>
        session.AllPlates().Where(plate => plate.Parts.Count > 0).ToList();

    private static void AssertClearOfClamps(Plate plate)
    {
        Assert.NotEmpty(plate.ClampZones);
        foreach (var zone in plate.ClampZones.Select(zone => zone.Bounds))
            Assert.DoesNotContain(plate.Parts, part =>
                part.BoundingBox.Left < zone.Right - 1e-6 && part.BoundingBox.Right > zone.Left + 1e-6
                && part.BoundingBox.Bottom < zone.Top - 1e-6 && part.BoundingBox.Top > zone.Bottom + 1e-6);
    }

    [Fact]
    public void OfferedSheetsKeepClearOfTheTemplatesRail_AddedSheetsIncluded()
    {
        var session = Session();
        session.GetPlate(0).SetClampRail(Rail());

        var text = Nest(session, [Sheet(48, 96, 5)]);

        Assert.Contains("Whole job complete", text);
        var nested = Nested(session);
        Assert.True(nested.Count > 1);
        Assert.Equal(30, nested.Sum(plate => plate.Parts.Count * plate.Quantity));
        Assert.All(nested, plate =>
        {
            Assert.Equal(Rail(), plate.ClampRail);
            Assert.True(Rail().Matches(plate));
            AssertClearOfClamps(plate);
        });
    }

    [Fact]
    public void AddedSheetsCarryTheRail_WithoutOfferedSheets()
    {
        var session = Session();
        session.GetPlate(0).SetClampRail(Rail());

        Assert.Contains("Whole job complete", Nest(session));

        var nested = Nested(session);
        Assert.True(nested.Count > 1);
        Assert.All(nested, plate =>
        {
            Assert.Equal(Rail(), plate.ClampRail);
            AssertClearOfClamps(plate);
        });
    }

    [Fact]
    public void EachOfferedSizeGetsTheRailResolvedForIt()
    {
        var session = Session();
        session.GetPlate(0).SetClampRail(Rail());

        // One sheet of each: both are needed, and the third clamp is beyond the short one.
        var text = Nest(session, [Sheet(48, 96, 1), Sheet(48, 72, 1)], quantity: 24);

        Assert.Contains("Whole job complete", text);
        Assert.Contains("stock-0 (48x96): used=1", text);
        Assert.Contains("stock-1 (48x72): used=1", text);
        var lengths = Nested(session).ToDictionary(plate => plate.Size.Length);
        Assert.Equal(3, lengths[96].ClampZones.Count);
        Assert.Equal(2, lengths[72].ClampZones.Count);
        Assert.All(lengths.Values, plate =>
        {
            Assert.Equal(Rail(), plate.ClampRail);
            AssertClearOfClamps(plate);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExplicitZonesAreOfferedAndCarriedUnchanged(bool offerSheets)
    {
        var session = Session();
        session.GetPlate(0).ClampZones.Add(new ClampZone("left", new Box(9, 0, 6, 6)));

        var text = Nest(session, offerSheets ? [Sheet(48, 96, 5)] : null);

        Assert.Contains("Whole job complete", text);
        var nested = Nested(session);
        Assert.True(nested.Count > 1);
        Assert.All(nested, plate =>
        {
            var zone = Assert.Single(plate.ClampZones);
            Assert.Equal(("left", 9.0, 0.0, 6.0, 6.0),
                (zone.Id, zone.Bounds.X, zone.Bounds.Y, zone.Bounds.Length, zone.Bounds.Width));
            Assert.Null(plate.ClampRail);
            AssertClearOfClamps(plate);
        });
    }

    [Fact]
    public void AnEmptyPlateWithOtherClampsIsNotTakenAsStock()
    {
        var session = Session();
        session.GetPlate(0).SetClampRail(Rail());
        var other = new Plate(48, 96) { Quantity = 1 };
        other.ClampZones.Add(new ClampZone("other", new Box(30, 0, 6, 6)));
        session.Nest.Plates.Add(other);

        Assert.Contains("Nothing committed", Nest(session, noNewPlates: true));
        Assert.Empty(Nested(session));

        Assert.Contains("Whole job complete", Nest(session));
        Assert.Empty(other.Parts);
        Assert.Equal("other", Assert.Single(other.ClampZones).Id);
        Assert.Equal(1, other.Quantity);
    }

    [Fact]
    public void NoNewPlatesUsesTheEmptyPlatesWithTheSameRail()
    {
        var session = Session();
        session.GetPlate(0).SetClampRail(Rail());
        for (var i = 0; i < 2; i++)
        {
            var plate = new Plate(48, 96) { Quantity = 1 };
            plate.SetClampRail(Rail());
            session.Nest.Plates.Add(plate);
        }

        Assert.Contains("Whole job complete", Nest(session, noNewPlates: true));

        Assert.Equal(3, session.AllPlates().Count);
        Assert.All(Nested(session), AssertClearOfClamps);
    }

    [Fact]
    public void ClampsTakenOffAsALastResortAreRecordedAndReported()
    {
        // Only fits with every clamp off, on the plate itself and on an offered sheet alike.
        foreach (var useJob in new[] { false, true })
        {
            var session = Session();
            new InputTools(session).CreateDrawing("sheet", "rectangle", 47, 95);
            var plate = session.GetPlate(0);
            plate.SetClampRail(Rail());
            var tools = new NestingTools(session);
            var items = McpItems.Of(("sheet", 1));

            var text = useJob
                ? tools.AutoNestJob(0, items, "Rectangles", sheets: [Sheet(48, 96, 1)])
                : tools.AutoNestPlate(0, items, "Rectangles");

            Assert.Single(plate.Parts);
            Assert.Equal(Rail(), plate.ClampRail);
            Assert.Equal(3, plate.RemovedClamps.Count);
            Assert.Empty(plate.ClampZones);
            Assert.Contains("Clamps taken off plate 0", text);
            if (useJob)
                Assert.Contains("stock-0 (48x96): used=1", text);
        }
    }

    [Fact]
    public void AnOutlinedTemplateKeepsItsOutline_WhenRectangularSheetsAreOffered()
    {
        var session = Session();
        var outline = new SheetOutline(new[]
        {
            new Vector(0, 0), new Vector(96, 0), new Vector(96, 24),
            new Vector(48, 24), new Vector(48, 48), new Vector(0, 48),
        });
        var template = session.GetPlate(0);
        template.Outline = outline;

        Assert.Contains("Whole job complete", Nest(session, [Sheet(48, 96, 5)]));

        Assert.Empty(template.Parts);
        Assert.Equal(outline, template.Outline);
    }
}
