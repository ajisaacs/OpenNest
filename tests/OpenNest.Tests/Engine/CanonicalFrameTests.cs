using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Engine;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Tests.Engine;

public class CanonicalFrameTests
{
    private static Drawing MakeRect(double w, double h, double rotation)
    {
        var pgm = new OpenNest.CNC.Program();
        pgm.Codes.Add(new RapidMove(new Vector(0, 0)));
        pgm.Codes.Add(new LinearMove(new Vector(w, 0)));
        pgm.Codes.Add(new LinearMove(new Vector(w, h)));
        pgm.Codes.Add(new LinearMove(new Vector(0, h)));
        pgm.Codes.Add(new LinearMove(new Vector(0, 0)));
        if (!Tolerance.IsEqualTo(rotation, 0))
            pgm.Rotate(rotation, pgm.BoundingBox().Center);
        return new Drawing("rect", pgm) { Source = new SourceInfo { Angle = -rotation } };
    }

    [Fact]
    public void AsCanonicalCopy_AxisAlignsMbr()
    {
        var d = MakeRect(100, 50, 0.6);
        var canonical = CanonicalFrame.AsCanonicalCopy(d);

        var bb = canonical.Program.BoundingBox();
        var longer = System.Math.Max(bb.Length, bb.Width);
        var shorter = System.Math.Min(bb.Length, bb.Width);
        Assert.InRange(longer, 100 - 0.1, 100 + 0.1);
        Assert.InRange(shorter, 50 - 0.1, 50 + 0.1);
        Assert.Equal(0.0, canonical.Source.Angle, precision: 6);
    }

    [Fact]
    public void AsCanonicalCopy_DoesNotMutateSource()
    {
        var d = MakeRect(100, 50, 0.6);
        var originalBbox = d.Program.BoundingBox();
        var originalAngle = d.Source.Angle;

        CanonicalFrame.AsCanonicalCopy(d);

        var afterBbox = d.Program.BoundingBox();
        Assert.Equal(originalBbox.Width, afterBbox.Width, precision: 6);
        Assert.Equal(originalBbox.Length, afterBbox.Length, precision: 6);
        Assert.Equal(originalAngle, d.Source.Angle, precision: 6);
    }

    [Fact]
    public void FromCanonical_ComposesSourceAngleOntoRotation()
    {
        var d = MakeRect(100, 50, 0.0);
        var part = new Part(d);
        part.Rotate(0.2); // engine returned a canonical-frame part at R = 0.2

        var placed = CanonicalFrame.FromCanonical(new List<Part> { part }, sourceAngle: -0.5);

        // R' = R + sourceAngle = 0.2 + (-0.5) = -0.3
        // Part.Rotation comes from Program.Rotation which is normalized to [0, 2PI),
        // so compare after normalizing the expected value as well.
        Assert.Single(placed);
        Assert.Equal(Angle.NormalizeRad(-0.3), placed[0].Rotation, precision: 4);
    }

    [Fact]
    public void RoundTrip_RestoresGeometry()
    {
        var d = MakeRect(100, 50, 0.4);
        var canonical = CanonicalFrame.AsCanonicalCopy(d);

        // Place a part at origin in the canonical frame.
        var part = Part.CreateAtOrigin(canonical);
        var canonicalBbox = part.BoundingBox;

        var placed = CanonicalFrame.FromCanonical(new List<Part> { part }, d.Source.Angle);

        var originalBbox = d.Program.BoundingBox();
        Assert.Equal(originalBbox.Width, placed[0].BoundingBox.Width, precision: 2);
        Assert.Equal(originalBbox.Length, placed[0].BoundingBox.Length, precision: 2);
    }

    [Fact]
    public void RebindToOriginal_PreservesWorldFootprint_ForRotatedImport()
    {
        // An L-shape imported at an angle: the canonical copy is rotated, so a canonical part and
        // the rebound part must cover exactly the same footprint even though their programs differ.
        var pgm = new OpenNest.CNC.Program();
        pgm.Codes.Add(new RapidMove(new Vector(0, 0)));
        pgm.Codes.Add(new LinearMove(new Vector(100, 0)));
        pgm.Codes.Add(new LinearMove(new Vector(100, 20)));
        pgm.Codes.Add(new LinearMove(new Vector(50, 20)));
        pgm.Codes.Add(new LinearMove(new Vector(50, 50)));
        pgm.Codes.Add(new LinearMove(new Vector(0, 50)));
        pgm.Codes.Add(new LinearMove(new Vector(0, 0)));
        pgm.Rotate(0.8, pgm.BoundingBox().Center);
        var original = new Drawing("L", pgm);
        var canonical = CanonicalFrame.AsCanonicalCopy(original);

        var placed = Part.CreateAtOrigin(canonical, 0.35);
        placed.Offset(new Vector(40, 25));
        placed.UpdateBounds();
        var expected = placed.BoundingBox;

        var rebound = CanonicalFrame.RebindToOriginal(new List<Part> { placed }, original);

        Assert.Same(original, rebound[0].BaseDrawing);
        Assert.Equal(expected.Left, rebound[0].BoundingBox.Left, precision: 6);
        Assert.Equal(expected.Bottom, rebound[0].BoundingBox.Bottom, precision: 6);
        Assert.Equal(expected.Right, rebound[0].BoundingBox.Right, precision: 6);
        Assert.Equal(expected.Top, rebound[0].BoundingBox.Top, precision: 6);
    }

    /// <summary>A 10 x 6 L whose cut starts at the origin with no rapid, as converted nests
    /// have it, set upright so the canonical frame turns it a quarter.</summary>
    private static Drawing UprightLWithoutARapid(Mode mode)
    {
        var pgm = new OpenNest.CNC.Program();
        var corners = new Vector[]
        {
            new(0, 10), new(-2, 10), new(-2, 2), new(-6, 2), new(-6, 0), new(0, 0),
        };
        foreach (var corner in corners)
            pgm.LineTo(corner);
        pgm.Mode = mode;
        return new Drawing("L", pgm);
    }

    [Theory]
    [InlineData(Mode.Absolute)]
    [InlineData(Mode.Incremental)]
    public void AsCanonicalCopy_KeepsTheShapeOfAProgramWithoutALeadingRapid(Mode mode)
    {
        var original = UprightLWithoutARapid(mode);
        original.Source.Angle = Angle.HalfPI;

        var canonical = CanonicalFrame.AsCanonicalCopy(original);

        Assert.Equal(original.Area, canonical.Area, precision: 6);
        var box = canonical.Program.BoundingBox();
        Assert.Equal(10.0, box.Length, precision: 6);
        Assert.Equal(6.0, box.Width, precision: 6);
        Assert.Equal(6, original.Program.Codes.Count);
    }

    [Fact]
    public void AsCanonicalCopy_KeepsTheShapeOfAProgramThatStartsWithAnArc()
    {
        var pgm = new OpenNest.CNC.Program();
        pgm.ArcTo(new Vector(-2, 2), new Vector(-2, 0), RotationType.CCW);
        foreach (var corner in new Vector[] { new(-9, 2), new(-9, 0), new(0, 0) })
            pgm.LineTo(corner);
        var original = new Drawing("rounded", pgm);
        original.Source.Angle = Angle.HalfPI;

        Assert.Equal(original.Area, CanonicalFrame.AsCanonicalCopy(original).Area, precision: 6);
    }

    /// <summary>A mark from the origin, off the part, is not turned out of place: the part lands
    /// where its canonical copy was put.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1.5 * System.Math.PI)]
    [InlineData(5.0)]
    public void RebindToOriginal_KeepsThePlaceOfAPartWhoseMarkStartsAtTheOrigin(double turn)
    {
        var pgm = new OpenNest.CNC.Program();
        pgm.Codes.Add(new LinearMove(0, 1) { Layer = LayerType.Scribe });
        pgm.MoveTo(3, 3);
        var corners = new Vector[]
        {
            new(5, 3), new(5, 11), new(9, 11), new(9, 13), new(3, 13), new(3, 3),
        };
        foreach (var corner in corners)
            pgm.LineTo(corner);
        var original = new Drawing("marked", pgm);
        original.Source.Angle = Angle.HalfPI;
        var placed = Part.CreateAtOrigin(CanonicalFrame.AsCanonicalCopy(original), turn);
        placed.Offset(20, 30);
        var expected = CutBox(placed);

        var rebound = CanonicalFrame.RebindToOriginal(new List<Part> { placed }, original);

        var actual = CutBox(rebound[0]);
        Assert.Equal(expected.Left, actual.Left, precision: 6);
        Assert.Equal(expected.Bottom, actual.Bottom, precision: 6);
        Assert.Equal(expected.Right, actual.Right, precision: 6);
        Assert.Equal(expected.Top, actual.Top, precision: 6);
    }

    private static Box CutBox(Part part)
    {
        var box = ConvertProgram.ToGeometry(part.Program)
            .Where(entity => entity.Layer == SpecialLayers.Cut)
            .Select(entity => entity.BoundingBox).ToList().GetBoundingBox();
        box.Offset(part.Location);
        return box;
    }
}
