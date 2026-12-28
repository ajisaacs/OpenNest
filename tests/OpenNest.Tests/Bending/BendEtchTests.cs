using OpenNest.Bending;
using OpenNest.Geometry;

namespace OpenNest.Tests.Bending;

public class BendEtchTests
{
    private static readonly Layer Etch = new("ETCH");

    private static Bend Bend(BendDirection direction = BendDirection.Up) => new()
    {
        StartPoint = new Vector(2, 2),
        EndPoint = new Vector(2, 8),
        Direction = direction,
    };

    [Theory]
    [InlineData(BendDirection.Up, 4)]
    [InlineData(BendDirection.Down, 2)]
    public void EtchOfAReopenedDrawing_IsReplaced_NotDoubledOrLeft(BendDirection direction, int expected)
    {
        // As a nest stores it: on the etch layer, without the tag it was made with.
        var etch = new Line(2, 2, 2, 3) { Layer = Etch };
        var mark = new Line(7, 2.5, 8, 2.5) { Layer = Etch };
        var edge = new Line(2, 2, 2, 8);
        var entities = new List<Entity> { etch, mark, edge };

        OpenNest.Bending.Bend.UpdateEtchEntities(entities, [Bend(direction)]);

        Assert.DoesNotContain(etch, entities);
        Assert.Contains(mark, entities);
        Assert.Contains(edge, entities);
        Assert.Equal(expected, entities.Count);
    }

    // A bend added on a line drawn on the etch layer hides that line, and removing the bend
    // shows it again. The drawing's own ticks on it are not the bend's marks.
    [Fact]
    public void TheDrawingsOwnLinesOnABend_AreLeftAlone()
    {
        var source = new Line(2, 2, 2, 4) { Layer = Etch };
        var tick = new Line(2, 2, 2, 2.25) { Layer = Etch };
        var bend = new Bend
        {
            StartPoint = source.StartPoint,
            EndPoint = source.EndPoint,
            Direction = BendDirection.Up,
            SourceEntity = source,
        };
        var entities = new List<Entity> { source, tick };

        OpenNest.Bending.Bend.UpdateEtchEntities(entities, [bend]);

        Assert.Contains(source, entities);
        Assert.Contains(tick, entities);
        Assert.Equal(3, entities.Count);
    }

    [Fact]
    public void MarksMadeAgain_KeepTheirIds()
    {
        var bend = Bend();
        var entities = new List<Entity>();
        OpenNest.Bending.Bend.UpdateEtchEntities(entities, [bend]);
        // Import gives every entity an ID of the file's own.
        entities.ForEach(e => e.Id = Guid.NewGuid());
        var ids = entities.Select(e => e.Id).ToList();

        OpenNest.Bending.Bend.UpdateEtchEntities(entities, [bend]);
        Assert.Equal(ids, entities.Select(e => e.Id));

        bend.Direction = BendDirection.Down;
        OpenNest.Bending.Bend.UpdateEtchEntities(entities, [bend]);
        Assert.Empty(entities);
        bend.Direction = BendDirection.Up;
        OpenNest.Bending.Bend.UpdateEtchEntities(entities, [bend]);
        Assert.Equal(ids, entities.Select(e => e.Id));
    }

    // A drawing whose etch is hidden hides the marks made next, and no other drawing's.
    [Fact]
    public void Marks_TakeTheDrawingsOwnEtchLayer()
    {
        var first = new List<Entity>();
        var second = new List<Entity>();
        OpenNest.Bending.Bend.UpdateEtchEntities(first, [Bend()]);
        OpenNest.Bending.Bend.UpdateEtchEntities(second, [Bend()]);
        first.ForEach(e => e.Layer.IsVisible = false);

        OpenNest.Bending.Bend.UpdateEtchEntities(first, [Bend()]);

        Assert.All(first, e => Assert.False(e.Layer.IsVisible));
        Assert.All(second, e => Assert.True(e.Layer.IsVisible));
    }

    // Under 3 long a bend has one mark. The second takes its old ID back when there is room.
    [Fact]
    public void ABendMadeShorterAndLongerAgain_KeepsBothIds()
    {
        var bend = Bend();
        var entities = new List<Entity>();
        OpenNest.Bending.Bend.UpdateEtchEntities(entities, [bend]);
        var ids = entities.Select(e => e.Id).ToList();
        Assert.Equal(2, ids.Count);

        foreach (var (end, expected) in new[] { (4, 1), (8, 2) })
        {
            OpenNest.Bending.Bend.RememberEtch(entities, [bend]);
            bend.EndPoint = new Vector(2, end);
            entities = bend.GetEtchEntities().ToList<Entity>();
            Assert.Equal(ids.Take(expected), entities.Select(e => e.Id));
        }
    }

    [Theory]
    [InlineData("UP 90\u00B0 R.06", "DOWN 90\u00B0 R.06")]
    [InlineData("BEND DOWN 45", "BEND UP 45")]
    [InlineData("Dn 90", "Up 90")]
    [InlineData("2X UP 90\u00B0 R 0.06", "2X DOWN 90\u00B0 R 0.06")]
    [InlineData("(UP 90\u00B0 R 0.06)", "(DOWN 90\u00B0 R 0.06)")]
    [InlineData("UP 3 PLCS", "UP 3 PLCS")]
    [InlineData("SCALE UP 2:1", "SCALE UP 2:1")]
    [InlineData("UP TO REV 3", "UP TO REV 3")]
    [InlineData(null, null)]
    public void TurnNoteOver_ChangesOnlyBendNotes(string text, string expected) =>
        Assert.Equal(expected, OpenNest.Bending.Bend.TurnNoteOver(text));
}
