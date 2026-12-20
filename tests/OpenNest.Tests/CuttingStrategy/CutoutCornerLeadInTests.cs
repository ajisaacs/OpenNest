using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Geometry;
using static OpenNest.Tests.CuttingStrategy.LeadInTestHelpers;

namespace OpenNest.Tests.CuttingStrategy;

public class CutoutCornerLeadInTests
{
    private const double LeadLength = 0.125;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyLeadIns_SmallRectangularCutout_PiercesInsideOnBisector(bool reverse)
    {
        // Dimensions of the small slots in 1001 A01 PT07.dxf.
        var vertices = Rectangle();
        var part = MakePart(vertices, reverse);

        part.ApplyLeadIns(Parameters(), Vector.Zero);

        var lead = SingleLeadIn(part);
        var corner = new Vector(2.282, 2.532);
        AssertPoint(corner, lead.EndPoint);
        AssertBisector(lead, corner, new Vector(-1, -1));
        Assert.True(lead.StartPoint.X > 2 && lead.StartPoint.X < 2.282);
        Assert.True(lead.StartPoint.Y > 2 && lead.StartPoint.Y < 2.532);
    }

    public static IEnumerable<object[]> Corners()
    {
        foreach (var reverse in new[] { false, true })
            foreach (var rotation in new[] { 0.0, 0.63 })
                for (var corner = 0; corner < 4; corner++)
                    foreach (var incoming in new[] { false, true })
                        yield return new object[] { reverse, rotation, corner, incoming };
    }

    [Theory]
    [MemberData(nameof(Corners))]
    public void ApplySingleLeadIn_EitherCornerEdge_UsesSameInwardBisector(
        bool reverse, double rotation, int cornerIndex, bool incoming)
    {
        var part = MakePart(Rectangle(), reverse);
        part.Rotate(rotation);
        var cutout = Cutout(part);
        var outgoing = Assert.IsType<Line>(cutout.Entities[cornerIndex]);
        var point = outgoing.StartPoint;
        var entity = incoming
            ? cutout.Entities[(cornerIndex + cutout.Entities.Count - 1) % cutout.Entities.Count]
            : outgoing;
        // Normalize each rectangular axis, not the unequal diagonal lengths.
        var next = outgoing.EndPoint - point;
        var previous = Assert.IsType<Line>(cutout.Entities[(cornerIndex + 3) % 4]).StartPoint - point;
        var direction = next / next.DistanceTo(Vector.Zero) + previous / previous.DistanceTo(Vector.Zero);

        part.ApplySingleLeadIn(Parameters(), point, entity, ContourType.Internal);

        AssertBisector(SingleLeadIn(part), point, direction);
    }

    [Theory]
    [InlineData(30, false)]
    [InlineData(30, true)]
    [InlineData(90, false)]
    [InlineData(90, true)]
    [InlineData(140, false)]
    [InlineData(140, true)]
    public void ApplySingleLeadIn_UnequalEdgeLengths_BisectsAngle(double degrees, bool reverse)
    {
        var angle = degrees * System.Math.PI / 180;
        var point = new Vector(3, 3);
        var vertices = new[]
        {
            point,
            point + new Vector(4, 0),
            point + new Vector(2 * System.Math.Cos(angle), 2 * System.Math.Sin(angle)),
        };
        var part = MakePart(vertices, reverse);
        var cutout = Cutout(part);
        var entity = cutout.Entities.OfType<Line>().First(e => e.StartPoint == point);

        part.ApplySingleLeadIn(Parameters(), point, entity, ContourType.Internal);

        AssertBisector(SingleLeadIn(part), point,
            new Vector(System.Math.Cos(angle / 2), System.Math.Sin(angle / 2)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplySingleLeadIn_ReflexCorner_BisectorPointsIntoScrap(bool reverse)
    {
        var vertices = new[]
        {
            new Vector(2, 2), new Vector(6, 2), new Vector(6, 4),
            new Vector(4, 4), new Vector(4, 6), new Vector(2, 6),
        };
        var part = MakePart(vertices, reverse);
        var point = new Vector(4, 4);
        var entity = Cutout(part).Entities.OfType<Line>().First(e => e.StartPoint == point);

        part.ApplySingleLeadIn(Parameters(), point, entity, ContourType.Internal);

        AssertBisector(SingleLeadIn(part), point, new Vector(-1, -1));
    }

    [Fact]
    public void ApplySingleLeadIn_MidEdge_KeepsPerpendicularApproach()
    {
        var part = MakePart(Rectangle());
        var entity = Assert.IsType<Line>(Cutout(part).Entities[0]);
        var point = entity.MidPoint;
        var normal = ContourCuttingStrategy.ComputeNormal(point, entity, ContourType.Internal, RotationType.CCW);
        var expected = Parameters().InternalLeadIn.GetPiercePoint(point, normal);

        part.ApplySingleLeadIn(Parameters(), point, entity, ContourType.Internal);

        AssertPoint(expected, SingleLeadIn(part).StartPoint);
    }

    [Fact]
    public void ApplySingleLeadIn_ExternalCorner_ExtendsFirstCutEdgeNotBisector()
    {
        // Outside perimeter corners have their own rule (PerimeterCornerLeadInTests).
        var part = MakePart(Rectangle());
        var profile = Profile(part);
        var entity = Assert.IsType<Line>(profile.Perimeter.Entities[0]);
        var point = entity.StartPoint;
        var parameters = Parameters();
        parameters.ExternalLeadIn = parameters.InternalLeadIn;
        var direction = (entity.EndPoint - entity.StartPoint).Normalize();

        part.ApplySingleLeadIn(parameters, point, entity, ContourType.External);

        AssertPoint(point - direction * LeadLength, SingleLeadIn(part).StartPoint);
    }

    [Fact]
    public void ApplySingleLeadIn_Corner_DoesNotChangeLeadOutDirection()
    {
        var part = MakePart(Rectangle());
        var cutout = Cutout(part);
        var entity = Assert.IsType<Line>(cutout.Entities[0]);
        var point = entity.StartPoint;
        var parameters = Parameters();
        parameters.InternalLeadOut = new LineLeadOut { Length = 0.05 };
        var normal = ContourCuttingStrategy.ComputeNormal(point, entity, ContourType.Internal,
            ContourCuttingStrategy.DetermineWinding(cutout));
        var expected = Assert.IsType<LinearMove>(Assert.Single(parameters.InternalLeadOut.Generate(point, normal)));

        part.ApplySingleLeadIn(parameters, point, entity, ContourType.Internal);

        var leadOut = Assert.IsType<Line>(Assert.Single(part.Program.ToGeometry().Where(e => e.Layer == SpecialLayers.Leadout)));
        AssertPoint(expected.EndPoint, leadOut.EndPoint);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ApplySingleLeadIn_LineArcCorner_UsesTangentBisector(bool reverse, bool selectArc)
    {
        var part = MakePart(Rectangle());
        var program = part.BaseDrawing.Program.Clone() as Program;
        // Replace the rectangular hole with a right half-circle, closed by a line.
        program!.Codes.RemoveRange(5, program.Codes.Count - 5);
        var point = new Vector(3, 3);
        var top = new Vector(3, 7);
        program.Codes.Add(new RapidMove(point));
        if (reverse)
        {
            program.Codes.Add(new LinearMove(top));
            program.Codes.Add(new ArcMove(point, new Vector(3, 5), RotationType.CW));
        }
        else
        {
            program.Codes.Add(new ArcMove(top, new Vector(3, 5), RotationType.CCW));
            program.Codes.Add(new LinearMove(point));
        }
        part = new Part(new Drawing("line-arc-corner", program));
        var shape = Cutout(part);
        Assert.True(shape.IsClosed());
        var entity = shape.Entities.Single(e => selectArc ? e is Arc : e is Line);
        var parameters = Parameters();
        var previewNormal = ContourCuttingStrategy.ComputeLeadInNormal(shape, point, entity,
            ContourType.Internal, parameters.InternalLeadIn, ContourCuttingStrategy.DetermineWinding(shape));

        part.ApplySingleLeadIn(parameters, point, entity, ContourType.Internal);

        var lead = SingleLeadIn(part);
        AssertBisector(lead, point, new Vector(1, 1));
        AssertPoint(parameters.InternalLeadIn.GetPiercePoint(point, previewNormal), lead.StartPoint);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ComputeLeadInNormal_NonStraightStyles_KeepEntityNormal(int style)
    {
        var shape = Cutout(MakePart(Rectangle()));
        var entity = Assert.IsType<Line>(shape.Entities[0]);
        var leadIn = style switch
        {
            0 => (LeadIn)new ArcLeadIn { Radius = 0.05 },
            1 => new LineArcLeadIn { ArcRadius = 0.05, LineLength = 0.1 },
            2 => new LineLineLeadIn { Length1 = 0.05, Length2 = 0.1 },
            _ => new NoLeadIn(),
        };
        var winding = ContourCuttingStrategy.DetermineWinding(shape);
        var expected = ContourCuttingStrategy.ComputeNormal(entity.StartPoint, entity, ContourType.Internal, winding);

        var actual = ContourCuttingStrategy.ComputeLeadInNormal(shape, entity.StartPoint, entity,
            ContourType.Internal, leadIn, winding);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("zero-length")]
    [InlineData("cusp")]
    [InlineData("endpoint-gap")]
    public void ComputeLeadInNormal_AmbiguousCorner_FallsBackToFiniteEntityNormal(string kind)
    {
        var shape = Cutout(MakePart(Rectangle()));
        var entity = Assert.IsType<Line>(shape.Entities[0]);
        var point = entity.StartPoint;
        switch (kind)
        {
            case "open":
                shape.Entities.RemoveAt(3);
                break;
            case "zero-length":
                shape.Entities.Insert(0, new Line(point, point));
                break;
            case "cusp":
                shape.Entities.Clear();
                shape.Entities.Add(entity);
                shape.Entities.Add(new Line(entity.EndPoint, entity.StartPoint));
                break;
            case "endpoint-gap":
                // A chained contour is not necessarily an exact shared vertex.
                var last = Assert.IsType<Line>(shape.Entities[3]);
                last.EndPoint = point + new Vector(0, OpenNest.Math.Tolerance.ChainTolerance / 2);
                break;
        }
        var expected = ContourCuttingStrategy.ComputeNormal(point, entity, ContourType.Internal, RotationType.CCW);

        var actual = ContourCuttingStrategy.ComputeLeadInNormal(shape, point, entity,
            ContourType.Internal, Parameters().InternalLeadIn, RotationType.CCW);

        Assert.True(double.IsFinite(actual));
        Assert.Equal(expected, actual);
    }

    public static IEnumerable<object[]> AcuteCorners()
    {
        foreach (var degrees in new[] { 30.0, 60.0, 89.0, 90.0 })
            foreach (var reverse in new[] { false, true })
                foreach (var approach in new[] { 90.0, 45.0 })
                    foreach (var incoming in new[] { false, true })
                        yield return new object[] { degrees, reverse, approach, incoming };
    }

    [Theory]
    [MemberData(nameof(AcuteCorners))]
    public void ApplySingleLeadIn_CutoutCornerUnder90_LeadInFollowsBisector(
        double degrees, bool reverse, double approach, bool incoming)
    {
        var (part, shape, point, entity, wall) = TriangleCorner(degrees, reverse, incoming);
        var parameters = new CuttingParameters
        {
            InternalLeadIn = new LineLeadIn { Length = LeadLength, ApproachAngle = approach },
        };
        var winding = ContourCuttingStrategy.DetermineWinding(shape);
        var preview = ContourCuttingStrategy.ResolveLeadIn(shape, point, entity, ContourType.Internal,
            parameters.InternalLeadIn, winding, parameters.GetEffectivePierceClearance(), out var previewNormal);

        part.ApplySingleLeadIn(parameters, point, entity, ContourType.Internal);

        var lead = SingleLeadIn(part);
        // Manual placement previews the lead program generation emits.
        AssertPoint(preview.GetPiercePoint(point, previewNormal), lead.StartPoint);
        var bisector = Bisector(degrees);
        if (degrees < 90)
        {
            AssertBisector(lead, point, bisector);
            AssertInsideWedge(lead.StartPoint, point, wall, degrees);
        }
        else
        {
            // 90 degrees keeps today's rule: the approach angle turns the lead off the bisector.
            var configured = parameters.InternalLeadIn.GetPiercePoint(point,
                OpenNest.Math.Angle.NormalizeRad(bisector.Angle()));
            AssertPoint(configured, lead.StartPoint);
        }
    }

    [Theory]
    [MemberData(nameof(AcuteCorners))]
    public void ApplySingleLeadIn_CutoutCornerUnder90_LeadOutFollowsBisector(
        double degrees, bool reverse, double approach, bool incoming)
    {
        const double leadOutLength = 0.05;
        var (part, shape, point, entity, wall) = TriangleCorner(degrees, reverse, incoming);
        var parameters = Parameters();
        parameters.InternalLeadOut = new LineLeadOut { Length = leadOutLength, ApproachAngle = approach };
        var winding = ContourCuttingStrategy.DetermineWinding(shape);

        part.ApplySingleLeadIn(parameters, point, entity, ContourType.Internal);

        var leadOut = Assert.IsType<Line>(Assert.Single(
            part.Program.ToGeometry().Where(e => e.Layer == SpecialLayers.Leadout)));
        AssertPoint(point, leadOut.StartPoint);
        if (degrees < 90)
        {
            AssertPoint(point + Bisector(degrees) * leadOutLength, leadOut.EndPoint);
            AssertInsideWedge(leadOut.EndPoint, point, wall, degrees);
        }
        else
        {
            // 90 degrees keeps today's rule: the picked edge's normal, turned by the approach angle.
            var normal = ContourCuttingStrategy.ComputeNormal(point, entity, ContourType.Internal, winding);
            var expected = Assert.IsType<LinearMove>(Assert.Single(parameters.InternalLeadOut.Generate(point, normal)));
            AssertPoint(expected.EndPoint, leadOut.EndPoint);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplySingleLeadIn_CutoutCornerUnder90_LineLineLegIntoCornerFollowsBisector(bool reverse)
    {
        var (part, _, point, entity, _) = TriangleCorner(60, reverse, incoming: false);
        var parameters = new CuttingParameters
        {
            InternalLeadIn = new LineLineLeadIn
            {
                Length1 = 0.03,
                ApproachAngle1 = 45,
                Length2 = LeadLength,
                ApproachAngle2 = 90,
            },
        };

        part.ApplySingleLeadIn(parameters, point, entity, ContourType.Internal);

        var legs = part.Program.ToGeometry().Where(e => e.Layer == SpecialLayers.Leadin).Cast<Line>().ToList();
        Assert.Equal(2, legs.Count);
        AssertBisector(legs[1], point, Bisector(60));
        // The leg from the pierce keeps its 90-degree turn off the leg into the corner.
        var bisector = Bisector(60);
        AssertPoint(legs[1].StartPoint + new Vector(-bisector.Y, bisector.X) * 0.03, legs[0].StartPoint);
    }

    [Fact]
    public void ApplySingleLeadIn_RightCutoutCorner_LineLineKeepsPickedEdgeNormal()
    {
        var (part, shape, point, entity, _) = TriangleCorner(90, reverse: false, incoming: false);
        var leadIn = new LineLineLeadIn { Length1 = 0.03, ApproachAngle1 = 45, Length2 = LeadLength, ApproachAngle2 = 90 };
        var normal = ContourCuttingStrategy.ComputeNormal(point, entity, ContourType.Internal,
            ContourCuttingStrategy.DetermineWinding(shape));

        part.ApplySingleLeadIn(new CuttingParameters { InternalLeadIn = leadIn }, point, entity, ContourType.Internal);

        var first = part.Program.ToGeometry().Where(e => e.Layer == SpecialLayers.Leadin).Cast<Line>().First();
        AssertPoint(leadIn.GetPiercePoint(point, normal), first.StartPoint);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolveLeadIn_CurvedStyleAtCutoutCornerUnder90_KeepsPickedEdgeNormal(bool reverse)
    {
        var (_, shape, point, entity, _) = TriangleCorner(30, reverse, incoming: false);
        var winding = ContourCuttingStrategy.DetermineWinding(shape);
        var arc = new ArcLeadIn { Radius = 0.05 };

        var resolved = ContourCuttingStrategy.ResolveLeadIn(shape, point, entity, ContourType.Internal,
            arc, winding, 0, out var normal);

        Assert.Same(arc, resolved);
        Assert.Equal(ContourCuttingStrategy.ComputeNormal(point, entity, ContourType.Internal, winding), normal);
    }

    // A triangular cutout whose corner at (3, 3) opens `degrees` from the +X edge; the other two
    // corners stay acute or right but are never picked. Returns the line along the other wall.
    private static (Part Part, Shape Shape, Vector Point, Entity Entity, Vector Wall) TriangleCorner(
        double degrees, bool reverse, bool incoming)
    {
        var angle = degrees * System.Math.PI / 180;
        var point = new Vector(3, 3);
        var wall = new Vector(System.Math.Cos(angle), System.Math.Sin(angle));
        var part = MakePart(new[] { point, point + new Vector(4, 0), point + wall * 2 }, reverse);
        var shape = Cutout(part);
        var entity = shape.Entities.OfType<Line>().First(e => (incoming ? e.EndPoint : e.StartPoint) == point);
        return (part, shape, point, entity, wall);
    }

    private static Vector Bisector(double degrees)
    {
        var half = degrees * System.Math.PI / 360;
        return new Vector(System.Math.Cos(half), System.Math.Sin(half));
    }

    // The lead's free end lies in the slug between the corner's walls (along +X and `wall`), as far
    // from each as the bisector puts it: its length times the sine of half the corner angle.
    private static void AssertInsideWedge(Vector end, Vector corner, Vector wall, double degrees)
    {
        var offset = end - corner;
        var fromBase = offset.Y;
        var fromWall = wall.X * offset.Y - wall.Y * offset.X;
        var clearance = offset.DistanceTo(Vector.Zero) * System.Math.Sin(degrees * System.Math.PI / 360);
        Assert.True(fromBase > 0 && -fromWall > 0, $"Lead end {end} leaves the slug.");
        Assert.Equal(clearance, fromBase, 8);
        Assert.Equal(clearance, -fromWall, 8);
    }

    private static Vector[] Rectangle() => new[]
    {
        new Vector(2, 2), new Vector(2.282, 2),
        new Vector(2.282, 2.532), new Vector(2, 2.532),
    };

    private static CuttingParameters Parameters() => new()
    {
        InternalLeadIn = new LineLeadIn { Length = LeadLength, ApproachAngle = 90 },
    };

    private static Part MakePart(Vector[] hole, bool reverse = false)
    {
        var program = new Program(Mode.Absolute);
        AddContour(program, new[] { new Vector(0, 0), new Vector(10, 0), new Vector(10, 10), new Vector(0, 10) });
        AddContour(program, reverse ? hole.Reverse().ToArray() : hole);
        return new Part(new Drawing("corner-test", program));
    }

    private static void AddContour(Program program, Vector[] vertices)
    {
        program.Codes.Add(new RapidMove(vertices[0]));
        foreach (var point in vertices.Skip(1).Append(vertices[0]))
            program.Codes.Add(new LinearMove(point));
    }

    private static Shape Cutout(Part part) => Assert.Single(Profile(part).Cutouts);

    private static Line SingleLeadIn(Part part) => Assert.IsType<Line>(Assert.Single(
        part.Program.ToGeometry().Where(e => e.Layer == SpecialLayers.Leadin)));

    private static void AssertBisector(Line lead, Vector corner, Vector direction)
    {
        AssertPoint(corner, lead.EndPoint);
        AssertPoint(corner + direction / direction.DistanceTo(Vector.Zero) * LeadLength, lead.StartPoint);
        Assert.Equal(LeadLength, lead.Length, 8);
    }
}
