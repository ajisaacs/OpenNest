using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

public class DrillMarksTests
{
    private static readonly Layer Cut = new("0") { IsVisible = true };

    private static List<Entity> Plate()
    {
        var entities = new List<Entity>
        {
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0),
            new Circle(2, 2, 0.1), new Circle(4, 2, 0.1), new Circle(7, 2, 0.25),
        };
        entities.ForEach(e => e.Layer = Cut);
        return entities;
    }

    [Fact]
    public void TooSmall_ListsOnlyDiametersUnderTheThickness()
    {
        var sizes = HoleTable.Build(Plate());

        var small = Assert.Single(DrillMarks.TooSmall(sizes, 0.375));
        Assert.Equal(0.2, small.Diameter, 12);
        Assert.Equal(2, small.Quantity);

        // A hole as large as the thickness cuts; an unknown thickness flags nothing.
        Assert.Empty(DrillMarks.TooSmall(sizes, 0.2));
        Assert.Empty(DrillMarks.TooSmall(sizes, 0));
        Assert.Equal(2, DrillMarks.TooSmall(sizes, 0.75).Count);
    }

    [Fact]
    public void Apply_StopsCuttingTheHoles_AndEtchesACrossOnEachCenter()
    {
        var entities = Plate();
        var roles = new Dictionary<Guid, EntityRole>();
        var small = entities.OfType<Circle>().Where(c => c.Radius < 0.2).ToList();

        var marked = DrillMarks.Apply(entities, roles, DrillMarks.TooSmall(HoleTable.Build(entities), 0.375));

        Assert.Equal(2, marked);
        Assert.Equal(small.Select(c => c.Id).Order(), roles.Keys.Order());
        Assert.All(roles.Values, r => Assert.Equal(EntityRole.Display, r));

        var marks = entities.OfType<Line>().Where(l => l.Tag == DrillMarks.Tag).ToList();
        Assert.Equal(4, marks.Count);
        Assert.All(marks, l => Assert.True(ScribeLayerRepair.IsMarkLayer(l.Layer)));
        Assert.All(marks, l => Assert.Equal(0.2, l.Length, 9));
        foreach (var hole in small)
            Assert.Equal(2, marks.Count(l => l.MidPoint.DistanceTo(hole.Center) < 1e-9));

        // The program keeps the plate and the larger hole, drops the small ones and etches the crosses.
        var program = EntityRoles.ForProgram(entities, roles);
        Assert.DoesNotContain(program, e => small.Any(c => c.Id == e.Id));
        Assert.Single(HoleTable.Build(program));
    }

    [Fact]
    public void Apply_SkipsKeyedHoles_AndReusesTheDrawingsEtchLayer()
    {
        var etch = new Layer("Etch") { IsVisible = true };
        var entities = Plate();
        entities.Add(new Line(1, 3, 2, 3) { Layer = etch });
        var keyed = new HoleSize(0.2, true, [new Vector(5, 1)], [Guid.NewGuid()]);
        var round = new HoleSize(0.2, false, [new Vector(5, 3)], [Guid.NewGuid()]);
        var roles = new Dictionary<Guid, EntityRole>();

        Assert.Equal(1, DrillMarks.Apply(entities, roles, [keyed, round]));

        Assert.Equal(round.EntityIds, roles.Keys);
        Assert.All(entities.Where(e => e.Tag == DrillMarks.Tag), e => Assert.Same(etch, e.Layer));
    }
}
