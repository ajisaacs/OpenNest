using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CommonLines;
using OpenNest.Estimating;
using OpenNest.Geometry;

namespace OpenNest.Tests.Estimating;

public class PlateTimeBreakdownTests
{
    private static readonly CutParameters Parameters = new()
    {
        Feedrate = 100, // in/min
        HoleFeedrate = 50,
        EtchFeedrate = 200,
        RapidTravelRate = 600,
        PierceTime = TimeSpan.FromSeconds(1),
        Units = Units.Inches,
    };

    private static Program Rectangle(double width, double height)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(width, 0));
        program.Codes.Add(new LinearMove(width, height));
        program.Codes.Add(new LinearMove(0, height));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }

    // A 10 x 10 square with a 2 x 2 hole cut first and a scribed label.
    private static Program SquareWithHoleAndEtch()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(1, 7));
        program.Codes.Add(new LinearMove(5, 7) { Layer = LayerType.Scribe });
        program.Codes.Add(new RapidMove(4, 4));
        program.Codes.Add(new LinearMove(6, 4));
        program.Codes.Add(new LinearMove(6, 6));
        program.Codes.Add(new LinearMove(4, 6));
        program.Codes.Add(new LinearMove(4, 4));
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(10, 0));
        program.Codes.Add(new LinearMove(10, 10));
        program.Codes.Add(new LinearMove(0, 10));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }

    private static Program CutOffLine(double length)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(0, length));
        return program;
    }

    private static CutParameters WithScribes(bool skip) => new()
    {
        Feedrate = Parameters.Feedrate,
        HoleFeedrate = Parameters.HoleFeedrate,
        EtchFeedrate = Parameters.EtchFeedrate,
        RapidTravelRate = Parameters.RapidTravelRate,
        PierceTime = Parameters.PierceTime,
        Units = Parameters.Units,
        SkipScribe = skip,
    };

    private static void AssertSumsExactly(PlateTimeBreakdown breakdown, CutSimulation simulation, Plate plate,
        CutParameters parameters)
    {
        var sum = breakdown.Parts.Aggregate(TimeSpan.Zero, (total, part) => total + part.Total);
        Assert.Equal((simulation.TotalTime + TimeSpan.FromMinutes(plate.ClampRemovalMinutes)).Ticks, sum.Ticks);
        Assert.Equal(breakdown.Total.Ticks, sum.Ticks);
        Assert.Equal(Timing.CalculateTime(plate, parameters).Ticks, (sum * plate.Quantity).Ticks);
        Assert.Equal(Timing.CalculateTime(plate, parameters).Ticks, breakdown.TotalForQuantity.Ticks);
    }

    [Fact]
    public void PartLinesSplitTheirOwnStepsByKind()
    {
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("1001-88R", SquareWithHoleAndEtch()), new Vector(5, 5)));
        var parameters = WithScribes(skip: false);
        var simulation = CutSimulation.Build(plate, parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        var part = Assert.Single(breakdown.Parts);
        Assert.Equal(0, part.PartIndex);
        Assert.Same(plate.Parts[0], part.Part);
        Assert.Equal(2, part.PierceCount);
        Assert.Equal(TimeSpan.FromSeconds(2), part.Pierce);
        // Hole 8 in at 50 in/min, outside 40 in at 100 in/min.
        Assert.Equal(TimeSpan.FromSeconds(8 * 60.0 / 50 + 40 * 60.0 / 100), part.Cut);
        // A 4 in label at 200 in/min.
        Assert.Equal(TimeSpan.FromSeconds(4 * 60.0 / 200), part.Etch);
        Assert.True(part.Travel > TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, part.CutOffShare);
        Assert.Equal(TimeSpan.Zero, part.ClampShare);
        AssertSumsExactly(breakdown, simulation, plate, parameters);
    }

    [Fact]
    public void EtchIsCountedOnlyWhenScribesAreNotSkipped()
    {
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("1001-88R", SquareWithHoleAndEtch()), new Vector(5, 5)));
        var skipped = WithScribes(skip: true);
        var simulation = CutSimulation.Build(plate, skipped);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        Assert.Equal(TimeSpan.Zero, Assert.Single(breakdown.Parts).Etch);
        AssertSumsExactly(breakdown, simulation, plate, skipped);
    }

    [Fact]
    public void CutOffsAndClampsAreSpreadByAreaAndStillSumExactly()
    {
        var plate = new Plate(48, 96);
        plate.SetClampRail(new ClampRail(1.5, 0.625, new[] { 6.0, 21.0 }));
        Assert.True(plate.SetClampRemoved("clamp-1", true));
        Assert.Equal(ClampRail.DefaultRemovalMinutes, plate.ClampRemovalMinutes);
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT01", Rectangle(10, 10)), new Vector(2, 2)));
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT02", Rectangle(10, 20)), new Vector(14, 2)));
        plate.Parts.Add(new Part(new Drawing("cut-off", CutOffLine(30)) { IsCutOff = true }, new Vector(30, 0)));
        var simulation = CutSimulation.Build(plate, Parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        Assert.Equal(new[] { 0, 1 }, breakdown.Parts.Select(p => p.PartIndex));
        var cutOffSteps = simulation.Steps.Where(s => s.PartIndex == 2)
            .Aggregate(TimeSpan.Zero, (total, step) => total + step.Duration);
        Assert.True(cutOffSteps > TimeSpan.Zero);
        Assert.Equal(cutOffSteps, breakdown.CutOffs);
        Assert.Equal(TimeSpan.FromMinutes(5), breakdown.Clamps);
        Assert.Equal(breakdown.CutOffs.Ticks, breakdown.Parts.Sum(p => p.CutOffShare.Ticks));
        Assert.Equal(breakdown.Clamps.Ticks, breakdown.Parts.Sum(p => p.ClampShare.Ticks));
        // The 10 x 20 part has twice the 10 x 10 part's area, so twice its shares (to a tick).
        Assert.InRange(breakdown.Parts[1].ClampShare.Ticks - 2 * breakdown.Parts[0].ClampShare.Ticks, -2, 2);
        Assert.InRange(breakdown.Parts[1].CutOffShare.Ticks - 2 * breakdown.Parts[0].CutOffShare.Ticks, -2, 2);
        AssertSumsExactly(breakdown, simulation, plate, Parameters);
    }

    [Fact]
    public void QuantityMultipliesTheTotals()
    {
        var plate = new Plate(48, 96) { Quantity = 3 };
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT01", Rectangle(10, 10)), new Vector(2, 2)));
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT02", Rectangle(7, 3)), new Vector(14, 2)));
        plate.Parts.Add(new Part(new Drawing("cut-off", CutOffLine(30)) { IsCutOff = true }, new Vector(30, 0)));
        var simulation = CutSimulation.Build(plate, Parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        Assert.Equal(3, breakdown.Quantity);
        Assert.Equal(breakdown.Total * 3, breakdown.TotalForQuantity);
        Assert.Equal(breakdown.Parts[0].Total * 3, breakdown.PartTotalForQuantity(breakdown.Parts[0]));
        AssertSumsExactly(breakdown, simulation, plate, Parameters);
    }

    [Fact]
    public void SumsExactlyUnderAcceleration()
    {
        var parameters = new CutParameters
        {
            Feedrate = 100,
            RapidTravelRate = 600,
            PierceTime = TimeSpan.FromSeconds(0.7),
            Units = Units.Inches,
            Motion = new MotionProfile { CutAcceleration = 2, RapidAcceleration = 4, CornerDeviation = 0.001 },
        };
        var plate = new Plate(48, 96) { Quantity = 7 };
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT01", SquareWithHoleAndEtch()), new Vector(2, 2)));
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT02", Rectangle(3.3, 7.1)), new Vector(14, 2)));
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT03", Rectangle(5.9, 1.7)), new Vector(20, 2)));
        plate.Parts.Add(new Part(new Drawing("cut-off", CutOffLine(29.3)) { IsCutOff = true }, new Vector(30, 0)));
        var simulation = CutSimulation.Build(plate, parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        AssertSumsExactly(breakdown, simulation, plate, parameters);
    }

    [Fact]
    public void ASharedHoleCutMovesHoleTime()
    {
        // A common-line step the simulation counted as a hole cut moves as hole time, not outside time.
        var owner = new CutTimeTotals();
        owner.Add(new CutSimulationStep { Kind = CutSimulationStepKind.Cut, Layer = LayerType.Cut, Length = 4, IsHole = true, Duration = TimeSpan.FromSeconds(2) });
        var partner = new CutTimeTotals();

        owner.MoveCut(partner, hole: true, TimeSpan.FromSeconds(1), 2);

        Assert.Equal((TimeSpan.FromSeconds(1), 2.0), (owner.HoleCut, owner.HoleCutLength));
        Assert.Equal((TimeSpan.FromSeconds(1), 2.0), (partner.HoleCut, partner.HoleCutLength));
        Assert.Equal(TimeSpan.Zero, owner.OutsideCut);
        Assert.Equal(TimeSpan.Zero, partner.OutsideCut);
    }

    [Fact]
    public void CommonLineTimeIsSplitEvenlyBetweenPartners()
    {
        // Two copies of one drawing one kerf apart: the first cuts its whole perimeter, including the
        // shared edge, the second only the three edges left (its remainder).
        const double kerf = 0.1;
        var drawing = new Drawing("1001 A01 PT01", Rectangle(10, 5));
        var owner = new Part(drawing, new Vector(0, 0));
        var partner = new Part(drawing, new Vector(10 + kerf, 0));
        var remainder = new Program();
        remainder.Codes.Add(new RapidMove(0, 5));
        remainder.Codes.Add(new LinearMove(10, 5));
        remainder.Codes.Add(new LinearMove(10, 0));
        remainder.Codes.Add(new LinearMove(0, 0));
        Assert.True(partner.RestoreLeadInProgram(remainder, locked: false));
        var plate = new Plate(48, 96);
        plate.Parts.Add(owner);
        plate.Parts.Add(partner);
        plate.CommonLines.Add(new CommonLineGroup(new[] { owner, partner }, kerf));
        var simulation = CutSimulation.Build(plate, Parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        // The shared 5 in edge takes 3 s at 100 in/min; each part carries half of it.
        var ownEdges = TimeSpan.FromSeconds(25 * 60.0 / 100);
        var half = TimeSpan.FromSeconds(1.5);
        Assert.Equal(ownEdges + half, breakdown.Parts[0].Cut);
        Assert.Equal(ownEdges + half, breakdown.Parts[1].Cut);
        // The split moves outside-cut time and length, and leaves the analysis as Calculate Cut Time shows it.
        Assert.Equal(ownEdges + half, breakdown.Parts[0].Own.OutsideCut);
        Assert.Equal(25 + 2.5, breakdown.Parts[1].Own.OutsideCutLength, 6);
        Assert.Equal(ownEdges + 2 * half, breakdown.Analysis.Parts[0].Time.OutsideCut);
        Assert.Equal(ownEdges, breakdown.Analysis.Parts[1].Time.OutsideCut);
        AssertSumsExactly(breakdown, simulation, plate, Parameters);
    }

    [Fact]
    public void APartlySharedEdgeSplitsOnlyItsSharedLength()
    {
        // A 10 x 5 owner and a 10 x 3 partner one kerf to its right: only 3 in of the owner's 5 in
        // right edge is shared. The partner cuts its remainder (no left edge).
        const double kerf = 0.1;
        var owner = new Part(new Drawing("1001 A01 PT01", Rectangle(10, 5)), new Vector(0, 0));
        var partner = new Part(new Drawing("1001 A01 PT02", Rectangle(10, 3)), new Vector(10 + kerf, 0));
        var remainder = new Program();
        remainder.Codes.Add(new RapidMove(0, 0));
        remainder.Codes.Add(new LinearMove(10, 0));
        remainder.Codes.Add(new LinearMove(10, 3));
        remainder.Codes.Add(new LinearMove(0, 3));
        Assert.True(partner.RestoreLeadInProgram(remainder, locked: false));
        var plate = new Plate(48, 96);
        plate.Parts.Add(owner);
        plate.Parts.Add(partner);
        plate.CommonLines.Add(new CommonLineGroup(new[] { owner, partner }, kerf));
        var simulation = CutSimulation.Build(plate, Parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        // The shared 3 in take 1.8 s at 100 in/min; half (0.9 s) moves from the owner to the partner.
        var half = TimeSpan.FromSeconds(0.9);
        AssertNear(TimeSpan.FromSeconds(30 * 60.0 / 100) - half, breakdown.Parts[0].Cut);
        AssertNear(TimeSpan.FromSeconds(23 * 60.0 / 100) + half, breakdown.Parts[1].Cut);
        AssertSumsExactly(breakdown, simulation, plate, Parameters);
    }

    [Fact]
    public void CuttingCommonLinesTwiceSwapsHalvesThatCancel()
    {
        // Both members cut their whole perimeter, so each cuts its side of the shared edge: the
        // halves each gives its partner are equal, and each part keeps its own perimeter's time.
        const double kerf = 0.1;
        var drawing = new Drawing("1001 A01 PT01", Rectangle(10, 5));
        var owner = new Part(drawing, new Vector(0, 0));
        var partner = new Part(drawing, new Vector(10 + kerf, 0));
        var plate = new Plate(48, 96) { CutCommonLinesTwice = true };
        plate.Parts.Add(owner);
        plate.Parts.Add(partner);
        plate.CommonLines.Add(new CommonLineGroup(new[] { owner, partner }, kerf));
        var simulation = CutSimulation.Build(plate, Parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        var perimeter = TimeSpan.FromSeconds(30 * 60.0 / 100);
        AssertNear(perimeter, breakdown.Parts[0].Cut);
        AssertNear(perimeter, breakdown.Parts[1].Cut);
        AssertSumsExactly(breakdown, simulation, plate, Parameters);
    }

    // Within two ticks: a step's float duration and the half-tick split may each round.
    private static void AssertNear(TimeSpan expected, TimeSpan actual) =>
        Assert.InRange(actual.Ticks - expected.Ticks, -2, 2);

    [Fact]
    public void WithoutCommonLinesTheOwnerKeepsTheSharedEdge()
    {
        var drawing = new Drawing("1001 A01 PT01", Rectangle(10, 5));
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(drawing, new Vector(0, 0)));
        plate.Parts.Add(new Part(drawing, new Vector(10.1, 0)));
        var simulation = CutSimulation.Build(plate, Parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        Assert.Equal(TimeSpan.FromSeconds(30 * 60.0 / 100), breakdown.Parts[0].Cut);
        Assert.Equal(TimeSpan.FromSeconds(30 * 60.0 / 100), breakdown.Parts[1].Cut);
    }

    [Fact]
    public void APlateOfOnlyCutOffsHasNoPartLines()
    {
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("cut-off", CutOffLine(30)) { IsCutOff = true }, new Vector(30, 0)));
        var simulation = CutSimulation.Build(plate, Parameters);

        var breakdown = PlateTimeBreakdown.From(simulation, plate);

        Assert.Empty(breakdown.Parts);
        Assert.Equal(simulation.TotalTime, breakdown.CutOffs);
        Assert.Equal(simulation.TotalTime, breakdown.Total);
    }

    [Fact]
    public void ASimulationOfAnotherPlateIsRefused()
    {
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT01", Rectangle(10, 10)), new Vector(2, 2)));
        var simulation = CutSimulation.Build(new Plate(48, 96), Parameters);

        Assert.Throws<ArgumentException>(() => PlateTimeBreakdown.From(simulation, plate));
    }

    [Fact]
    public void SpreadGivesTheRemainderToTheHeaviestEntry()
    {
        var shares = PlateTimeBreakdown.Spread(10, new[] { 1.0, 1.0, 1.0 });

        Assert.Equal(new long[] { 4, 3, 3 }, shares);
    }

    [Fact]
    public void SpreadSplitsEquallyWhenTheWeightsSumToZero()
    {
        var shares = PlateTimeBreakdown.Spread(9, new[] { 0.0, 0.0, 0.0 });

        Assert.Equal(new long[] { 3, 3, 3 }, shares);
    }
}
