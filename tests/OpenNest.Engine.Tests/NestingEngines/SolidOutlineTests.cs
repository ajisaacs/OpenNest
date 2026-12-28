using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Irregular;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;
using static OpenNest.Engine.Tests.NestingEngines.Shapes;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>Perforated parts, whose holes Irregular leaves out of its search.</summary>
public class SolidOutlineTests
{
    [Theory]
    [InlineData(Mode.Absolute)]
    [InlineData(Mode.Incremental)]
    public void AnOutlineLosesTheHolesAndNothingElse(Mode mode)
    {
        var program = CutDisc(3, 0.8, holes: 5);
        program.Mode = mode;
        var part = Part("disc", program, 4, RotationPolicy.Automatic, priority: 2);
        var whole = JobPartGeometry.Read(part.Geometry);
        Assert.Equal(5, whole.Cutouts.Count);

        var solid = SolidOutline.Of(part);
        var outline = JobPartGeometry.Read(solid.Geometry);
        Assert.Empty(outline.Cutouts);
        Assert.Equal(whole.Bounds.Left, outline.Bounds.Left, 9);
        Assert.Equal(whole.Bounds.Bottom, outline.Bounds.Bottom, 9);
        Assert.Equal(whole.Bounds.Right, outline.Bounds.Right, 9);
        Assert.Equal(whole.Bounds.Top, outline.Bounds.Top, 9);
        Assert.Equal(System.Math.Abs(whole.Perimeter.Area()), outline.MaterialArea, 9);
        Assert.Equal((part.Id, part.Quantity, part.Priority),
            (solid.Id, solid.Quantity, solid.Priority));
        Assert.Same(part.Rotation, solid.Rotation);
        // One outline per snapshot: the engine's drawings are cached by it.
        Assert.Same(solid.Geometry, SolidOutline.Of(part).Geometry);
    }

    [Fact]
    public void APartWithoutHolesIsItsOwnOutline()
    {
        var part = Part("disc", CutDisc(3, 0.8), 4);
        Assert.Same(part, SolidOutline.Of(part));
    }

    [Fact]
    public void AnEtchedLabelStaysWithTheOutline()
    {
        var program = CutDisc(3, 0.8, holes: 2);
        // A closed stroke beside the part: like a hole it closes away from the perimeter.
        program.MoveTo(4, 0);
        foreach (var (x, y) in new[] { (5, 0), (5, 1), (4, 0) })
            program.Codes.Add(new LinearMove(x, y) { Layer = LayerType.Scribe });
        var solid = SolidOutline.Of(Part("disc", program, 4));
        Assert.Equal(3, solid.Geometry.Motions.Count(m => m.Layer == LayerType.Scribe));
        Assert.Empty(JobPartGeometry.Read(solid.Geometry).Cutouts);
    }

    [Fact]
    public void PerforatedPartsNestAsTheirOutlinesDo()
    {
        (double, double, double)[] Solve(int holes)
        {
            var disc = Part("disc", CutDisc(3, 0.8, holes), 8, RotationPolicy.Automatic);
            var job = Job(new[] { disc }, new[] { Stock("sheet", 14, 30, spacing: 0.25) });
            var result = new IrregularNestingEngine().Solve(job);
            LayoutAssert.Valid(job, result);
            return result.Plates.SelectMany(p => p.Placements)
                .Select(p => (p.X, p.Y, p.Rotation)).ToArray();
        }

        Assert.Equal(Solve(0), Solve(6));
    }
}
