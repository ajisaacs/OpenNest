using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.Estimating;
using OpenNest.Geometry;

namespace OpenNest.Tests.Estimating;

public class CutTimeAnalysisTests
{
    private static CutParameters Parameters(bool skipScribe = false, MotionProfile? motion = null) => new()
    {
        Feedrate = 100, // in/min
        HoleFeedrate = 50,
        EtchFeedrate = 200,
        RapidTravelRate = 600,
        PierceTime = TimeSpan.FromSeconds(1),
        Units = Units.Inches,
        SkipScribe = skipScribe,
        Motion = motion,
    };

    // A 10 x 10 square with a 2 x 2 hole cut first, a 1 in lead-in on the outside and a scribed
    // label; the rapid to the outside is made with the head raised.
    private static Program SquareWithHoleLeadAndEtch()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(1, 7));
        program.Codes.Add(new LinearMove(5, 7) { Layer = LayerType.Scribe });
        program.Codes.Add(new RapidMove(4, 4));
        program.Codes.Add(new LinearMove(6, 4));
        program.Codes.Add(new LinearMove(6, 6));
        program.Codes.Add(new LinearMove(4, 6));
        program.Codes.Add(new LinearMove(4, 4));
        program.Codes.Add(new Comment(HeadRaise.Marker));
        program.Codes.Add(new RapidMove(-1, 0));
        program.Codes.Add(new LinearMove(0, 0) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(10, 0));
        program.Codes.Add(new LinearMove(10, 10));
        program.Codes.Add(new LinearMove(0, 10));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }

    private static Plate PlateOf(int quantity, params Program[] programs)
    {
        var plate = new Plate(48, 96) { Quantity = quantity };
        for (var i = 0; i < programs.Length; i++)
            plate.Parts.Add(new Part(new Drawing($"1001-88R-{i}", programs[i]), new Vector(5 + 20 * i, 5)));
        return plate;
    }

    [Fact]
    public void SplitsAPartByKindOfMotion()
    {
        var plate = PlateOf(1, SquareWithHoleLeadAndEtch());

        var analysis = CutTimeAnalysis.ForPlate(plate, Parameters());

        var time = Assert.Single(Assert.Single(analysis.Plates).Parts).Time;
        Assert.Equal(TimeSpan.FromSeconds(40 * 60.0 / 100), time.OutsideCut);
        Assert.Equal(40, time.OutsideCutLength, 9);
        Assert.Equal(TimeSpan.FromSeconds(8 * 60.0 / 50), time.HoleCut);
        Assert.Equal(TimeSpan.FromSeconds(1 * 60.0 / 100), time.Leads);
        Assert.Equal(1, time.LeadLength, 9);
        Assert.Equal(2, time.PierceCount);
        Assert.Equal(TimeSpan.FromSeconds(2), time.Pierce);
        Assert.Equal(TimeSpan.FromSeconds(4 * 60.0 / 200), time.Etch);
        Assert.Equal(1, time.HeadRaiseCount);
        Assert.Equal(new Vector(4, 4).DistanceTo(new Vector(-1, 0)), time.HeadRaisedTravelLength, 9);
        Assert.True(time.Travel > TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, time.AccelerationLoss);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeadRaiseTime_IsAddedOncePerRaisedRapidAndIsNotAccelerationLoss(bool accelerated)
    {
        var plate = PlateOf(1, SquareWithHoleLeadAndEtch(), SquareWithHoleLeadAndEtch());
        var motion = accelerated
            ? new MotionProfile { CutAcceleration = 193, RapidAcceleration = 386, CornerDeviation = 0.001 } : null;
        var without = CutTimeAnalysis.ForPlate(plate, Parameters(motion: motion)).Total;
        var parameters = Parameters(motion: motion);
        parameters.HeadRaiseTime = TimeSpan.FromSeconds(1.5);

        var with = CutTimeAnalysis.ForPlate(plate, parameters).Total;

        Assert.Equal(2, with.HeadRaiseCount);
        Assert.Equal(without.HeadRaisedTravel + TimeSpan.FromSeconds(3), with.HeadRaisedTravel);
        Assert.Equal(without.Travel, with.Travel);
        Assert.Equal(without.AccelerationLoss, with.AccelerationLoss);
        Assert.Equal(without.Total + TimeSpan.FromSeconds(3), with.Total);
        Assert.Equal(Timing.CalculateTime(plate, parameters), with.Total);
    }

    [Fact]
    public void TotalIsCalculateTimeForPlateAndNest()
    {
        var nest = new Nest { Units = Units.Inches };
        nest.Plates.Add(PlateOf(3, SquareWithHoleLeadAndEtch(), SquareWithHoleLeadAndEtch()));
        nest.Plates.Add(PlateOf(1, SquareWithHoleLeadAndEtch()));
        var parameters = Parameters(motion: new MotionProfile
        {
            CutAcceleration = 190, // in/s², about 0.5 G
            RapidAcceleration = 386,
            CornerDeviation = 0.001,
        });

        var analysis = CutTimeAnalysis.ForNest(nest, parameters);

        Assert.Equal(Timing.CalculateTime(nest, parameters), analysis.Total.Total);
        Assert.Equal(new[] { 1, 2 }, analysis.Plates.Select(p => p.PlateNumber));
        var first = analysis.Plates[0];
        Assert.Equal(Timing.CalculateTime(nest.Plates[0], parameters), first.Total.Total);
        Assert.Equal(first.PerSheet.Total * 3, first.Total.Total);
        Assert.Equal(first.PerSheet.PierceCount * 3, first.Total.PierceCount);
        Assert.True(analysis.Total.AccelerationLoss > TimeSpan.Zero);
        // The parts make up the sheet exactly.
        Assert.Equal(first.PerSheet.Total, first.Parts.Aggregate(TimeSpan.Zero, (t, p) => t + p.Time.Total));
    }

    [Fact]
    public void ClampRemovalIsOncePerSheet()
    {
        var plate = PlateOf(2, SquareWithHoleLeadAndEtch());
        plate.SetClampRail(new ClampRail(1.5, 0.625, new[] { 6.0, 21.0 }));
        Assert.True(plate.SetClampRemoved("clamp-1", true));
        var minutes = plate.ClampRemovalMinutes;
        Assert.True(minutes > 0);

        var analysis = CutTimeAnalysis.ForPlate(plate, Parameters());

        var result = Assert.Single(analysis.Plates);
        Assert.Equal(TimeSpan.FromMinutes(minutes), result.PerSheet.Clamps);
        Assert.Equal(TimeSpan.FromMinutes(minutes) * 2, analysis.Total.Clamps);
        Assert.Equal(Timing.CalculateTime(plate, Parameters()), analysis.Total.Total);
    }

    [Fact]
    public void SkippedEtchTakesNoTime()
    {
        var plate = PlateOf(1, SquareWithHoleLeadAndEtch());

        var time = CutTimeAnalysis.ForPlate(plate, Parameters(skipScribe: true)).Total;

        Assert.Equal(TimeSpan.Zero, time.Etch);
        Assert.Equal(1, time.HeadRaiseCount);
    }

    [Fact]
    public void AMarkedSubProgramCallRaisesItsArrival()
    {
        var sub = new Program();
        sub.Codes.Add(new RapidMove(0, 0));
        sub.Codes.Add(new LinearMove(2, 0));
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(1, 0));
        program.Codes.Add(new Comment(HeadRaise.Marker));
        program.Codes.Add(new SubProgramCall { Program = sub, Offset = new Vector(5, 5) });
        var plate = PlateOf(1, program);

        var simulation = CutSimulation.Build(plate, Parameters());

        var raised = Assert.Single(simulation.Steps, s => s.HeadRaised);
        Assert.Equal(CutSimulationStepKind.Rapid, raised.Kind);
        Assert.Equal(new Vector(10, 10), raised.End);
    }
}
