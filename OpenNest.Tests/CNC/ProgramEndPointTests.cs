using OpenNest.CNC;
using OpenNest.Geometry;

namespace OpenNest.Tests.CNC;

public class ProgramEndPointTests
{
    [Fact]
    public void Absolute_ReturnsTheLastMotionsEndPoint()
    {
        var program = new Program(Mode.Absolute);
        program.MoveTo(1, 1);
        program.LineTo(4, 5);
        program.LineTo(7, 2);

        Assert.Equal(new Vector(7, 2), program.EndPoint());
    }

    [Fact]
    public void Absolute_Empty_ReturnsTheOrigin()
    {
        var program = new Program(Mode.Absolute);

        Assert.Equal(new Vector(0, 0), program.EndPoint());
    }

    [Fact]
    public void Incremental_SumsTheMotions()
    {
        var program = new Program(Mode.Incremental);
        program.MoveTo(1, 1);
        program.LineTo(3, 4);

        Assert.Equal(new Vector(4, 5), program.EndPoint());
    }
}
