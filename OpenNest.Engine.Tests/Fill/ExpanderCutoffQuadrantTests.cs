using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Engine.Fill;
using OpenNest.Engine.Tests.Jobs;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Engine.Tests.Fill;

public class ExpanderCutoffQuadrantTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (var quadrant in new[] { 1, 2, 3, 4 })
            foreach (var verticalMotion in new[] { false, true })
                foreach (var cutoff in new[] { false, true })
                    foreach (var expand in new[] { false, true })
                        yield return new object[] { quadrant, verticalMotion, cutoff, expand };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void RemoteCutoffMustNotPinNegativeParallelMotion(
        int quadrant, bool verticalMotion, bool cutoff, bool expand)
    {
        var plate = new Plate(new Size(80, 80))
        {
            Quadrant = quadrant,
            EdgeSpacing = new Spacing(0, 0),
        };
        var origin = new Vector(
            quadrant == 2 || quadrant == 3 ? -80 : 0,
            quadrant == 3 || quadrant == 4 ? -80 : 0);
        var anchorPose = origin + new Vector(30, 30);
        var moverPose = anchorPose + (verticalMotion ? new Vector(0, -3) : new Vector(-3, 0));
        var anchor = new Part(
            new Drawing("anchor", TestDrawingFactory.Rectangle(2, 2)), anchorPose);
        var mover = new Part(new Drawing("mover", TestDrawingFactory.Rectangle(2, 2)), moverPose);
        plate.Parts.Add(anchor);
        plate.Parts.Add(mover);

        if (cutoff)
        {
            plate.CutOffs.Add(new CutOff(
                origin + (verticalMotion ? new Vector(40, 0) : new Vector(0, 40)),
                verticalMotion ? CutOffAxis.Vertical : CutOffAxis.Horizontal));
            plate.RegenerateCutOffs(new CutOffSettings());
            Assert.Single(plate.Parts.Where(p => p.BaseDrawing.IsCutOff));
        }

        Vector end;
        Vector anchorEnd;
        int violations;
        if (expand)
        {
            var result = Expander.Expand(new List<Part> { anchor, mover }, plate,
                new Expander.Options { MaxSpacing = 3 });
            end = mover.Location;
            anchorEnd = anchor.Location;
            violations = result.Violations.Count;
            Assert.True(result.AchievedSpacing >= 2.99,
                $"spacing={result.AchievedSpacing:R}; end=({end.X:R},{end.Y:R})");
        }
        else
        {
            var result = Expander.Separate(new List<Part> { anchor, mover }, plate, 3);
            end = result.Positions[1];
            anchorEnd = result.Positions[0];
            violations = result.Violations.Count;
            Assert.True(result.Converged,
                $"unchanged=({end.X:R},{end.Y:R}), violations={violations}");
            Assert.Equal(moverPose.X, mover.Location.X);
            Assert.Equal(moverPose.Y, mover.Location.Y);
        }

        // Two units of relative motion along the axis open the selected gap
        // 1 -> 3; both selected parts share it. The parallel open cutoff
        // remains several units away throughout.
        var opened = (end - anchorEnd) - (moverPose - anchorPose);
        Assert.True(verticalMotion ? opened.Y <= -1.999 : opened.X <= -1.999,
            $"opened=({opened.X:R},{opened.Y:R})");
        Assert.Equal(0, violations);
        Assert.Equal(0, verticalMotion ? end.X - moverPose.X : end.Y - moverPose.Y, 9);
        Assert.Equal(0, verticalMotion ? anchorEnd.X - anchorPose.X : anchorEnd.Y - anchorPose.Y, 9);
        if (cutoff)
        {
            plate.RegenerateCutOffs(new CutOffSettings());
            Assert.Single(plate.CutOffs);
            Assert.Single(plate.Parts.Where(p => p.BaseDrawing.IsCutOff));
        }
    }
}
