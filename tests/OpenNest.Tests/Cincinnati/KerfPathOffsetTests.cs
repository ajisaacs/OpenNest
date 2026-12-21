using System.Globalization;
using System.Linq;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;

namespace OpenNest.Tests.Cincinnati;

/// <summary>
/// <see cref="KerfPathOffset"/>: the exact offset path for outside and inside corners, arcs
/// and lead-ins, and the paths it refuses rather than post nominal.
/// </summary>
public class KerfPathOffsetTests
{
    private const string Part = "1001 A01 PT01";

    private static string Describe(ICode code) => code switch
    {
        RapidMove r => $"R {N(r.EndPoint.X)} {N(r.EndPoint.Y)}",
        Comment c => c.Value,
        LinearMove l => $"L {N(l.EndPoint.X)} {N(l.EndPoint.Y)} {l.Layer}",
        ArcMove a => $"A {N(a.EndPoint.X)} {N(a.EndPoint.Y)} C {N(a.CenterPoint.X)} "
            + $"{N(a.CenterPoint.Y)} {a.Rotation} {a.Layer}",
        _ => code.GetType().Name,
    };

    private static string N(double value) =>
        (System.Math.Round(value, 9) + 0.0).ToString("0.#########", CultureInfo.InvariantCulture);

    private static string[] Offset(List<ICode> codes, KerfType side, double distance) =>
        KerfPathOffset.Offset(codes, side, distance, Part).Select(Describe).ToArray();

    private static List<ICode> Path(Vector pierce, params Vector[] points)
    {
        var codes = new List<ICode> { new RapidMove(pierce) };
        codes.Add(new LinearMove(points[0]) { Layer = LayerType.Leadin });
        codes.AddRange(points.Skip(1).Select(p => new LinearMove(p) { Layer = LayerType.Cut }));
        return codes;
    }

    [Fact]
    public void ClockwisePerimeter_OffsetsOutward_WithRoundedCornersAndUnchangedSides()
    {
        var codes = Path(new Vector(0, -0.5), Vector.Zero, new Vector(0, 10), new Vector(10, 10),
            new Vector(10, 0), Vector.Zero);

        Assert.Equal(new[]
        {
            "R 0 -0.5",
            "L -0.1 0 Leadin",
            "L -0.1 10 Cut",
            "A 0 10.1 C 0 10 CW Cut",
            "L 10 10.1 Cut",
            "A 10.1 10 C 10 10 CW Cut",
            "L 10.1 0 Cut",
            "A 10 -0.1 C 10 0 CW Cut",
            "L 0 -0.1 Cut",
            "A -0.1 0 C 0 0 CW Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void CounterClockwiseHole_OffsetsInward_AndPiercesWhereItWasPlanned()
    {
        var codes = new List<ICode>
        {
            new RapidMove(new Vector(-0.5, -0.5)),
            new ArcMove(new Vector(0, -1), new Vector(0, -0.5), RotationType.CCW)
            {
                Layer = LayerType.Leadin,
            },
            new ArcMove(new Vector(0, -1), Vector.Zero, RotationType.CCW) { Layer = LayerType.Cut },
        };

        Assert.Equal(new[]
        {
            "R -0.5 -0.5",
            "L -0.4 -0.5 Leadin",
            "A 0 -0.9 C 0 -0.5 CCW Leadin",
            "A 0 -0.9 C 0 0 CCW Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void InsideCorners_TrimBothNeighbors_AndTheLeadInEndsAtTheTrimmedClosure()
    {
        var codes = Path(new Vector(0.5, 0.5), Vector.Zero, new Vector(2, 0), new Vector(2, 2),
            new Vector(0, 2), Vector.Zero);

        Assert.Equal(new[]
        {
            "R 0.5 0.5",
            "L 0.1 0.1 Leadin",
            "L 1.9 0.1 Cut",
            "L 1.9 1.9 Cut",
            "L 0.1 1.9 Cut",
            "L 0.1 0.1 Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void RightSide_OffsetsToTheRightOfTravel()
    {
        var codes = Path(new Vector(0.5, 0.5), Vector.Zero, new Vector(0, 2), new Vector(2, 2),
            new Vector(2, 0), Vector.Zero);

        Assert.Equal(new[]
        {
            "R 0.5 0.5",
            "L 0.1 0.1 Leadin",
            "L 0.1 1.9 Cut",
            "L 1.9 1.9 Cut",
            "L 1.9 0.1 Cut",
            "L 0.1 0.1 Cut",
        }, Offset(codes, KerfType.Right, 0.1));
    }

    private static readonly string[] OffsetSquareFromItsLeftEdge =
    {
        "L -0.1 10 Cut",
        "A 0 10.1 C 0 10 CW Cut",
        "L 10 10.1 Cut",
        "A 10.1 10 C 10 10 CW Cut",
        "L 10.1 0 Cut",
        "A 10 -0.1 C 10 0 CW Cut",
        "L 0 -0.1 Cut",
        "A -0.1 0 C 0 0 CW Cut",
    };

    /// <summary>A CW 10x10 square entered and left at (0,5) by perpendicular line leads.</summary>
    private static List<ICode> MidEdgeSquare(double overcut)
    {
        var codes = new List<ICode>
        {
            new RapidMove(new Vector(-0.5, 5)),
            new LinearMove(new Vector(0, 5)) { Layer = LayerType.Leadin },
        };
        var points = new[]
        {
            new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero, new Vector(0, 5),
        };
        codes.AddRange(points.Select(p => new LinearMove(p) { Layer = LayerType.Cut }));
        if (overcut > 0)
            codes.Add(new LinearMove(new Vector(0, 5 + overcut)) { Layer = LayerType.Cut });
        codes.Add(new LinearMove(new Vector(-0.5, 5 + overcut)) { Layer = LayerType.Leadout });
        return codes;
    }

    [Fact]
    public void MidEdgeLeads_MeetTheOffsetEdge_SoTheClosureLeavesNoNib()
    {
        var expected = new[] { "R -0.5 5", "L -0.1 5 Leadin" }
            .Concat(OffsetSquareFromItsLeftEdge)
            .Concat(new[] { "L -0.1 5 Cut", "L -0.5 4.9 Leadout" });

        Assert.Equal(expected, Offset(MidEdgeSquare(0), KerfType.Left, 0.1));
    }

    [Fact]
    public void MidEdgeLeads_WithAnOvercut_LeaveFromTheOffsetOvercutEnd()
    {
        var expected = new[] { "R -0.5 5", "L -0.1 5 Leadin" }
            .Concat(OffsetSquareFromItsLeftEdge)
            .Concat(new[] { "L -0.1 5 Cut", "L -0.1 5.3 Cut", "L -0.5 5.2 Leadout" });

        Assert.Equal(expected, Offset(MidEdgeSquare(0.3), KerfType.Left, 0.1));
    }

    [Fact]
    public void LeadsAtAConvexCorner_EnterAndLeaveAtTheOffsetStart()
    {
        var codes = Path(new Vector(-0.5, -0.5), Vector.Zero, new Vector(0, 10),
            new Vector(10, 10), new Vector(10, 0), Vector.Zero);
        codes.Add(new LinearMove(new Vector(-0.5, -0.5)) { Layer = LayerType.Leadout });
        var shift = 0.1 / System.Math.Sqrt(2);

        var expected = new[] { "R -0.5 -0.5", "L -0.1 0 Leadin" }
            .Concat(OffsetSquareFromItsLeftEdge)
            .Concat(new[] { $"L {N(-0.5 + shift)} {N(-0.5 - shift)} Leadout" });

        Assert.Equal(expected, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void LeadsAtAConcaveCorner_EnterAndLeaveAtTheTrimmedClosure()
    {
        var codes = Path(new Vector(0.5, 0.5), Vector.Zero, new Vector(2, 0), new Vector(2, 2),
            new Vector(0, 2), Vector.Zero);
        codes.Add(new LinearMove(new Vector(0.5, 0.5)) { Layer = LayerType.Leadout });
        var shift = 0.1 / System.Math.Sqrt(2);

        Assert.Equal(new[]
        {
            "R 0.5 0.5",
            "L 0.1 0.1 Leadin",
            "L 1.9 0.1 Cut",
            "L 1.9 1.9 Cut",
            "L 0.1 1.9 Cut",
            "L 0.1 0.1 Cut",
            $"L {N(0.5 - shift)} {N(0.5 + shift)} Leadout",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void HoleWithARadialLineLeadIn_StaysAFullCircle()
    {
        var codes = new List<ICode>
        {
            new RapidMove(Vector.Zero),
            new LinearMove(new Vector(1, 0)) { Layer = LayerType.Leadin },
            new ArcMove(new Vector(1, 0), Vector.Zero, RotationType.CCW),
        };

        Assert.Equal(new[] { "R 0 0", "L 0.9 0 Leadin", "A 0.9 0 C 0 0 CCW Cut" },
            Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void NoLeadIn_KeepsTheFirstEdgeParallel_AndStepsOutFromThePierce()
    {
        var codes = new List<ICode> { new RapidMove(Vector.Zero) };
        codes.AddRange(new[] { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero }
            .Select(p => new LinearMove(p) { Layer = LayerType.Cut }));

        var expected = new[] { "R 0 0", "L -0.1 0 Leadin" }.Concat(OffsetSquareFromItsLeftEdge);

        Assert.Equal(expected, Offset(codes, KerfType.Left, 0.1));
    }

    private static List<ICode> ConcaveSquareWithOvercut(bool leads)
    {
        var codes = new List<ICode> { new RapidMove(leads ? new Vector(0.5, 0.5) : Vector.Zero) };
        if (leads)
            codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        codes.AddRange(new[]
            {
                new Vector(2, 0), new Vector(2, 2), new Vector(0, 2), Vector.Zero, new Vector(0.3, 0),
            }
            .Select(p => new LinearMove(p) { Layer = LayerType.Cut }));
        if (leads)
            codes.Add(new LinearMove(new Vector(0.5, 0.5)) { Layer = LayerType.Leadout });
        return codes;
    }

    private static readonly string[] OffsetConcaveSquareWithOvercut =
    {
        "L 0.1 0.1 Leadin",
        "L 1.9 0.1 Cut",
        "L 1.9 1.9 Cut",
        "L 0.1 1.9 Cut",
        "L 0.1 0.1 Cut",
        "L 0.3 0.1 Cut",
    };

    [Fact]
    public void OvercutAtAnInsideStartCorner_EntersAtTheTrimmedMeet_NotTheWall()
    {
        var expected = new[] { "R 0.5 0.5" }.Concat(OffsetConcaveSquareWithOvercut)
            .Append("L 0.4072 0.5371 Leadout");

        Assert.Equal(expected,
            Offset(ConcaveSquareWithOvercut(leads: true), KerfType.Left, 0.1)
                .Select(s => s.StartsWith("L 0.4") ? Round4(s) : s));
    }

    [Fact]
    public void OvercutAtAnInsideStartCorner_WithNoLeadIn_StepsOutToTheTrimmedMeet()
    {
        var expected = new[] { "R 0 0" }.Concat(OffsetConcaveSquareWithOvercut);

        Assert.Equal(expected, Offset(ConcaveSquareWithOvercut(leads: false), KerfType.Left, 0.1));
    }

    private static string Round4(string described)
    {
        var parts = described.Split(' ');
        string R(string v) => System.Math.Round(double.Parse(v, CultureInfo.InvariantCulture), 4)
            .ToString("0.####", CultureInfo.InvariantCulture);
        return $"{parts[0]} {R(parts[1])} {R(parts[2])} {parts[3]}";
    }

    [Fact]
    public void RoundedOvercutOnADiagonalFirstEdge_AtAnInsideStartCorner_StillPosts()
    {
        // An imported overcut whose end was rounded to four decimals is a few 1e-5 off the
        // first edge: it still retraces it and must post, entering at the trimmed meet.
        var codes = Path(new Vector(1, 3), Vector.Zero, new Vector(5, 2), new Vector(3, 7),
            new Vector(-2, 5), Vector.Zero, new Vector(0.2321, 0.0928));
        codes.Add(new LinearMove(new Vector(1, 3)) { Layer = LayerType.Leadout });

        var path = Offset(codes, KerfType.Left, 0.1).Select(Round4Any).ToArray();

        Assert.Equal("L 0.0557 0.13 Leadin", path[1]);
        Assert.Equal("L 0.0557 0.13 Cut", path[5]);
    }

    private static string Round4Any(string described) =>
        described.StartsWith("L ") ? Round4(described) : described;

    [Fact]
    public void RoundedArcOvercutOnAnArcFirstEdge_AtAnInsideStartCorner_StillPosts()
    {
        // Quarter-disc hole cut from the start of its arc: the corner with the closing edge is
        // inside, and an imported arc overcut ending on rounded coordinates retraces the arc.
        var center = Vector.Zero;
        var codes = new List<ICode>
        {
            new RapidMove(new Vector(2, 1)),
            new LinearMove(new Vector(5, 0)) { Layer = LayerType.Leadin },
            new ArcMove(new Vector(0, 5), center, RotationType.CCW) { Layer = LayerType.Cut },
            new LinearMove(Vector.Zero) { Layer = LayerType.Cut },
            new LinearMove(new Vector(5, 0)) { Layer = LayerType.Cut },
            new ArcMove(new Vector(4.975, 0.4992), center, RotationType.CCW)
            {
                Layer = LayerType.Cut,
            },
            new LinearMove(new Vector(2, 1)) { Layer = LayerType.Leadout },
        };

        var path = Offset(codes, KerfType.Left, 0.1).Select(Round4Any).ToArray();

        Assert.Equal("L 4.899 0.1 Leadin", path[1]);
        Assert.Contains("L 4.899 0.1 Cut", path);
    }

    [Fact]
    public void ExitThatDoesNotRetraceTheFirstEdge_AtAnInsideStartCorner_IsRefused()
    {
        // An untagged exit move reads as an overcut but leaves along a diagonal: neither the
        // wall nor the skewed meet with it is a safe start.
        var codes = Path(new Vector(0.5, 0.5), Vector.Zero, new Vector(2, 0), new Vector(2, 2),
            new Vector(0, 2), Vector.Zero, new Vector(0.5, 0.5));

        AssertRefused(codes, 0.1, "without retracing its first edge");
    }

    private static void AssertRefused(List<ICode> codes, double distance, string cause)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            KerfPathOffset.Offset(codes, KerfType.Left, distance, Part));
        Assert.Contains(Part, error.Message);
        Assert.Contains(cause, error.Message);
        Assert.Contains("Kerf compensation to ControllerSide", error.Message);
    }

    [Fact]
    public void HoleNoLargerThanHalfTheKerf_IsRefused()
    {
        var codes = new List<ICode>
        {
            new RapidMove(Vector.Zero),
            new LinearMove(new Vector(0, -0.1)) { Layer = LayerType.Leadin },
            new ArcMove(new Vector(0, -0.1), Vector.Zero, RotationType.CCW),
        };

        AssertRefused(codes, 0.1, "radius 0.1");
    }

    [Fact]
    public void SlotNarrowerThanTheKerf_IsRefused()
    {
        var codes = Path(new Vector(0.5, 0.07), Vector.Zero, new Vector(2, 0),
            new Vector(2, 0.15), new Vector(0, 0.15), Vector.Zero);

        AssertRefused(codes, 0.1, "narrower than the kerf");
    }

    [Fact]
    public void ProgramVariables_AreRefused()
    {
        var codes = Path(new Vector(0, -0.5), Vector.Zero, new Vector(0, 10), new Vector(10, 10));
        ((Motion)codes[3]).VariableRefs = new Dictionary<string, string> { ["X"] = "width" };

        AssertRefused(codes, 0.1, "program variables");
    }

    [Fact]
    public void RapidInsideTheCut_IsRefused()
    {
        var codes = Path(new Vector(0, -0.5), Vector.Zero, new Vector(0, 10));
        codes.Add(new RapidMove(new Vector(0, 11)));
        codes.Add(new LinearMove(new Vector(0, 12)));

        AssertRefused(codes, 0.1, "rapid inside its cut");
    }

    [Fact]
    public void CutOff_IsOffsetParallel_WithItsHeadLockMarkersInPlace()
    {
        var codes = new List<ICode>
        {
            new RapidMove(new Vector(40, 0)),
            new LinearMove(new Vector(40, 60)),
            new Comment(HeadHeightLock.Lock),
            new LinearMove(new Vector(40, 61.5)),
            new Comment(HeadHeightLock.Unlock),
        };

        Assert.Equal(new[]
        {
            "R 40 0",
            "L 39.9 0 Leadin",
            "L 39.9 60 Cut",
            HeadHeightLock.Lock,
            "L 39.9 61.5 Cut",
            HeadHeightLock.Unlock,
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void CutOffLegFromTheFarEdge_KeepsItsUnlockBeforeTheCut()
    {
        var codes = new List<ICode>
        {
            new RapidMove(new Vector(40, 60)),
            new Comment(HeadHeightLock.Unlock),
            new LinearMove(new Vector(40, 0)),
        };

        Assert.Equal(new[] { "R 40 60", HeadHeightLock.Unlock, "L 40.1 60 Leadin", "L 40.1 0 Cut" },
            Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void HeadLockMarkerAtARoundedCorner_IsRefused()
    {
        var codes = Path(new Vector(0, -0.5), Vector.Zero, new Vector(0, 10));
        codes.Add(new Comment(HeadHeightLock.Lock));
        codes.Add(new LinearMove(new Vector(10, 10)));
        codes.Add(new Comment(HeadHeightLock.Unlock));

        AssertRefused(codes, 0.1, "head-height lock sits at a corner");
    }

    [Fact]
    public void LineIntoArc_AtAnInsideCorner_TrimsBothToTheirMeet()
    {
        var codes = new List<ICode>
        {
            new RapidMove(Vector.Zero),
            new LinearMove(new Vector(2, 0)),
            new ArcMove(new Vector(4, 0), new Vector(3, 0), RotationType.CW),
        };

        Assert.Equal(new[]
        {
            "R 0 0",
            "L 0 0.1 Leadin",
            $"L {N(3 - System.Math.Sqrt(1.2))} 0.1 Cut",
            "A 4.1 0 C 3 0 CW Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void ArcIntoArc_AtAnInsideCorner_TrimsBothToTheirMeet()
    {
        var codes = new List<ICode>
        {
            new RapidMove(Vector.Zero),
            new ArcMove(new Vector(2, 0), new Vector(1, 0), RotationType.CW),
            new ArcMove(new Vector(3, 1), new Vector(2, 1), RotationType.CCW),
        };
        // Radius 1.1 around (1,0) meets radius 0.9 around (2,1) at (1.6,0.6) +/- 0.7 across.
        var across = 0.7 / System.Math.Sqrt(2);

        Assert.Equal(new[]
        {
            "R 0 0",
            "L -0.1 0 Leadin",
            $"A {N(1.6 + across)} {N(0.6 - across)} C 1 0 CW Cut",
            "A 2.9 1 C 2 1 CCW Cut",
        }, Offset(codes, KerfType.Left, 0.1));
    }

    [Fact]
    public void ArcLeadOutAtAnInsideCorner_IsRefused()
    {
        var codes = Path(new Vector(0.5, 0.5), Vector.Zero, new Vector(2, 0), new Vector(2, 2),
            new Vector(0, 2), Vector.Zero);
        codes.Add(new ArcMove(new Vector(0.5, 0.5), new Vector(0.5, 0), RotationType.CW)
        {
            Layer = LayerType.Leadout,
        });

        AssertRefused(codes, 0.1, "arc lead-in or lead-out meets the contour at an inside corner");
    }
}
