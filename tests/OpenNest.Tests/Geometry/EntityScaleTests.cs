using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

public class EntityScaleTests
{
    public static TheoryData<Entity> Entities => new()
    {
        new Line(3, 5, 1, 2),
        new Arc(3, 4, 2, 0, System.Math.PI),
        new Circle(3, 4, 2),
    };

    [Theory]
    [MemberData(nameof(Entities))]
    public void Scale_TakesTheBoundsWithIt(Entity entity)
    {
        var box = entity.BoundingBox;
        var (left, bottom, length, width) = (box.Left, box.Bottom, box.Length, box.Width);

        entity.Scale(2, new Vector(1, 1));
        AssertBounds(entity, 2 * left - 1, 2 * bottom - 1, 2 * length, 2 * width);
        entity.Scale(0.5);
        AssertBounds(entity, left - 0.5, bottom - 0.5, length, width);
    }

    private static void AssertBounds(Entity entity, double left, double bottom, double length, double width)
    {
        Assert.Equal(left, entity.BoundingBox.Left, 9);
        Assert.Equal(bottom, entity.BoundingBox.Bottom, 9);
        Assert.Equal(length, entity.BoundingBox.Length, 9);
        Assert.Equal(width, entity.BoundingBox.Width, 9);
    }
}
