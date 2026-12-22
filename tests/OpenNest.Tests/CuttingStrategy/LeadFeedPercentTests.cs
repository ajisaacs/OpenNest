using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingStrategy;

public class LeadFeedPercentTests
{
    public static IEnumerable<object[]> LeadIns() => new[]
    {
        new object[] { new NoLeadIn() },
        new object[] { new LineLeadIn { Length = 0.5 } },
        new object[] { new ArcLeadIn { Radius = 0.25 } },
        new object[] { new LineArcLeadIn { LineLength = 0.5, ArcRadius = 0.25 } },
        new object[] { new CleanHoleLeadIn { LineLength = 0.5, ArcRadius = 0.25, Kerf = 0.05 } },
        new object[] { new LineLineLeadIn { Length1 = 0.5, Length2 = 0.25 } },
    };

    public static IEnumerable<object[]> LeadOuts() => new[]
    {
        new object[] { new NoLeadOut() },
        new object[] { new LineLeadOut { Length = 0.5 } },
        new object[] { new ArcLeadOut { Radius = 0.25 } },
    };

    [Theory]
    [MemberData(nameof(LeadIns))]
    public void LeadIn_DefaultsToFullFeed_AndScaleKeepsPercent(LeadIn leadIn)
    {
        Assert.Equal(100, leadIn.FeedPercent);
        leadIn.FeedPercent = 60;
        Assert.Equal(60, leadIn.Scale(2).FeedPercent);
        Assert.Equal(60, OwnedCuttingParameters.CopyLeadIn(leadIn).FeedPercent);
    }

    [Theory]
    [MemberData(nameof(LeadOuts))]
    public void LeadOut_DefaultsToFullFeed_AndCopyKeepsPercent(LeadOut leadOut)
    {
        Assert.Equal(100, leadOut.FeedPercent);
        leadOut.FeedPercent = 45;
        Assert.Equal(45, OwnedCuttingParameters.CopyLeadOut(leadOut).FeedPercent);
    }

    [Theory]
    [MemberData(nameof(LeadIns))]
    public void GeneratedLeadInMoves_CarryTheLeadsPercent(LeadIn leadIn)
    {
        leadIn.FeedPercent = 60;
        var moves = LeadMoves(leadIn.Generate(new Vector(5, 5), 0));
        Assert.All(moves, move => Assert.Equal(60, move.FeedPercent));
    }

    [Theory]
    [MemberData(nameof(LeadOuts))]
    public void GeneratedLeadOutMoves_CarryTheLeadsPercent(LeadOut leadOut)
    {
        leadOut.FeedPercent = 30;
        var moves = LeadMoves(leadOut.Generate(new Vector(5, 5), 0));
        Assert.All(moves, move => Assert.Equal(30, move.FeedPercent));
    }

    [Fact]
    public void Clone_KeepsFeedPercent()
    {
        var line = new LinearMove(1, 2) { Layer = LayerType.Leadin, FeedPercent = 60 };
        var arc = new ArcMove(new Vector(1, 0), Vector.Zero) { Layer = LayerType.Leadout, FeedPercent = 40 };
        Assert.Equal(60, ((Motion)line.Clone()).FeedPercent);
        Assert.Equal(40, ((Motion)arc.Clone()).FeedPercent);
        Assert.Equal(100, new RapidMove(1, 1).FeedPercent);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(55.5, true)]
    [InlineData(100, true)]
    [InlineData(5, false)]
    [InlineData(9.99, false)]
    [InlineData(150, false)]
    [InlineData(100.01, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void IsValid_AcceptsTenToHundredInclusive(double percent, bool valid)
    {
        Assert.Equal(valid, LeadFeed.IsValid(percent));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(150)]
    [InlineData(double.NaN)]
    public void OwnedCopy_RejectsInvalidPercent(double percent)
    {
        Assert.Throws<ArgumentException>(() =>
            OwnedCuttingParameters.CopyLeadIn(new LineLeadIn { Length = 1, FeedPercent = percent }));
        Assert.Throws<ArgumentException>(() =>
            OwnedCuttingParameters.CopyLeadOut(new LineLeadOut { Length = 1, FeedPercent = percent }));
    }

    [Fact]
    public void EmittedContours_CarryEachLeadTypesPercent()
    {
        var parameters = new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.5, FeedPercent = 80 },
            ExternalLeadOut = new LineLeadOut { Length = 0.25, FeedPercent = 70 },
            InternalLeadIn = new LineLeadIn { Length = 0.2, FeedPercent = 60 },
            InternalLeadOut = new LineLeadOut { Length = 0.1, FeedPercent = 50 },
        };
        var result = new ContourCuttingStrategy { Parameters = parameters }
            .Apply(PlateWithHoles(), new Vector(-1, -1));

        var moves = AllMoves(result.Program).ToList();
        var leadIns = moves.Where(m => Layer(m) == LayerType.Leadin).Select(m => m.FeedPercent).ToList();
        var leadOuts = moves.Where(m => Layer(m) == LayerType.Leadout).Select(m => m.FeedPercent).ToList();
        Assert.Equal(new double[] { 60, 60, 80 }, leadIns.OrderBy(p => p));
        Assert.Equal(new double[] { 50, 50, 70 }, leadOuts.OrderBy(p => p));
        Assert.All(moves.Where(m => Layer(m) is not (LayerType.Leadin or LayerType.Leadout)),
            move => Assert.Equal(100, move.FeedPercent));
    }

    [Fact]
    public void EmittedContours_KeepPercentWhenThePlannerResizesTheLead()
    {
        // A lead-in too long for the hole is clamped to a new lead; it keeps the configured %.
        var parameters = new CuttingParameters
        {
            InternalLeadIn = new ArcLeadIn { Radius = 3, FeedPercent = 25 },
            InternalLeadOut = new NoLeadOut(),
        };
        var result = new ContourCuttingStrategy { Parameters = parameters }
            .Apply(PlateWithHoles(), new Vector(-1, -1));

        var leadIns = AllMoves(result.Program).Where(m => Layer(m) == LayerType.Leadin).ToList();
        Assert.NotEmpty(leadIns);
        Assert.All(leadIns, move => Assert.Equal(25, move.FeedPercent));
    }

    [Fact]
    public void EmittedContours_KeepPercentWhenATabTurnsTheLead()
    {
        // An arc lead-in on a support-tabbed perimeter is mirrored or replaced by a straight one.
        var parameters = new CuttingParameters
        {
            ExternalLeadIn = new ArcLeadIn { Radius = 0.25, FeedPercent = 40 },
            ExternalLeadOut = new NoLeadOut(),
            InternalLeadIn = new LineLeadIn { Length = 0.125, FeedPercent = 40 },
            TabsEnabled = true,
            TabConfig = new NormalTab { Size = 0.25 },
        };
        var result = new ContourCuttingStrategy { Parameters = parameters }
            .Apply(PlateWithHoles(), new Vector(-1, -1));

        var leadIns = AllMoves(result.Program).Where(m => Layer(m) == LayerType.Leadin).ToList();
        Assert.NotEmpty(leadIns);
        Assert.All(leadIns, move => Assert.Equal(40, move.FeedPercent));
    }

    [Fact]
    public void ProgramEquality_SeesAChangedPercent()
    {
        var a = LeadProgram(100);
        Assert.True(ProgramContent.Equal(a, LeadProgram(100)));
        Assert.False(ProgramContent.Equal(a, LeadProgram(60)));
    }

    [Fact]
    public void Fingerprint_ChangesWithPercent_AndIgnoresTheDefault()
    {
        var plain = new CuttingParameters { ExternalLeadIn = new LineLeadIn { Length = 1 } };
        var full = new CuttingParameters { ExternalLeadIn = new LineLeadIn { Length = 1, FeedPercent = 100 } };
        var slow = new CuttingParameters { ExternalLeadIn = new LineLeadIn { Length = 1, FeedPercent = 60 } };
        var slowOut = new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 1 },
            InternalLeadOut = new LineLeadOut { Length = 1, FeedPercent = 60 },
        };
        var plainOut = new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 1 },
            InternalLeadOut = new LineLeadOut { Length = 1 },
        };

        Assert.Equal(StateFingerprint.Of(plain), StateFingerprint.Of(full));
        Assert.DoesNotContain("feed", StateFingerprint.Of(full));
        Assert.NotEqual(StateFingerprint.Of(plain), StateFingerprint.Of(slow));
        Assert.NotEqual(StateFingerprint.Of(plainOut), StateFingerprint.Of(slowOut));

        var pin = new[] { new ContourCutPin(new Vector(1, 1), new LineLeadIn { Length = 1 }, new NoLeadOut()) };
        var slowPin = new[]
        {
            new ContourCutPin(new Vector(1, 1), new LineLeadIn { Length = 1, FeedPercent = 60 }, new NoLeadOut()),
        };
        Assert.NotEqual(StateFingerprint.Of(pin), StateFingerprint.Of(slowPin));
    }

    private static Program LeadProgram(double percent)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(1, 0) { Layer = LayerType.Leadin, FeedPercent = percent });
        program.Codes.Add(new LinearMove(2, 0));
        return program;
    }

    // A 10 x 10 plate with a round hole and a square cutout.
    private static Program PlateWithHoles()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(10, 0));
        program.Codes.Add(new LinearMove(10, 10));
        program.Codes.Add(new LinearMove(0, 10));
        program.Codes.Add(new LinearMove(0, 0));
        program.Codes.Add(new RapidMove(2, 3));
        program.Codes.Add(new ArcMove(new Vector(2, 3), new Vector(3, 3), RotationType.CW));
        program.Codes.Add(new RapidMove(6, 6));
        program.Codes.Add(new LinearMove(8, 6));
        program.Codes.Add(new LinearMove(8, 8));
        program.Codes.Add(new LinearMove(6, 8));
        program.Codes.Add(new LinearMove(6, 6));
        return program;
    }

    private static IEnumerable<Motion> LeadMoves(IEnumerable<ICode> codes) =>
        codes.OfType<Motion>().Where(m => Layer(m) is LayerType.Leadin or LayerType.Leadout);

    private static IEnumerable<Motion> AllMoves(Program program)
    {
        foreach (var code in program.Codes)
        {
            if (code is SubProgramCall call)
                foreach (var move in AllMoves(call.Program))
                    yield return move;
            else if (code is LinearMove or ArcMove)
                yield return (Motion)code;
        }
    }

    private static LayerType Layer(Motion move) => move switch
    {
        LinearMove line => line.Layer,
        ArcMove arc => arc.Layer,
        _ => LayerType.Cut,
    };
}
