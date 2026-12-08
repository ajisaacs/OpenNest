using System.IO.Compression;
using System.Reflection;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Desktop.Tests.Estimating;

/// <summary>Nest estimates: per-plate and per-drawing time and sheet use, planned on a copy.</summary>
public class NestEstimatorTests
{
    private static readonly CutParameters Feeds = new()
    {
        Feedrate = 100,
        RapidTravelRate = 300,
        PierceTime = TimeSpan.FromSeconds(0.5),
        Units = Units.Inches,
    };

    private static Program Rectangle(double width, double height)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(0, height);
        program.LineTo(width, height);
        program.LineTo(width, 0);
        program.LineTo(0, 0);
        return program;
    }

    private static CuttingParameters Leads() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        ExternalLeadOut = new NoLeadOut(),
        InternalLeadOut = new NoLeadOut(),
        PierceClearance = 0.05,
    };

    // Bracket 10x10 and Gusset 20x10: plate 0 (three copies) holds two brackets and a gusset,
    // plate 1 one bracket.
    private static Nest TwoPlates(int bracketsRequired = 7, int gussetsRequired = 3)
    {
        var nest = new Nest("Acme estimate");
        var bracket = new Drawing("1001 A01 PT01", Rectangle(10, 10));
        var gusset = new Drawing("1001 A01 PT02", Rectangle(20, 10));
        bracket.Quantity.Required = bracketsRequired;
        gusset.Quantity.Required = gussetsRequired;
        nest.Drawings.Add(bracket);
        nest.Drawings.Add(gusset);

        var first = new Plate(60, 60) { Quantity = 3 };
        first.Parts.Add(new Part(bracket, new Vector(1, 1)));
        first.Parts.Add(new Part(bracket, new Vector(15, 1)));
        first.Parts.Add(new Part(gusset, new Vector(1, 20)));
        nest.Plates.Add(first);

        var second = new Plate(60, 60) { Quantity = 1 };
        second.Parts.Add(new Part(bracket, new Vector(1, 1)));
        nest.Plates.Add(second);
        return nest;
    }

    private static Dictionary<string, string> Archive(Nest nest)
    {
        using var zip = new ZipArchive(new MemoryStream(NestSnapshot.Capture(nest).Bytes.ToArray()), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
    }

    private static List<object?> References(Nest nest) =>
        nest.Plates.SelectMany(plate => new object?[] { plate, plate.CuttingPlan, plate.CuttingParameters }
            .Concat(plate.Parts.SelectMany(part => new object?[] { part, part.Program, part.BaseDrawing })))
            .ToList();

    [Fact]
    public void UnplannedPlates_ArePlannedOnACopy_AndTheNestIsUntouched()
    {
        var nest = TwoPlates();
        var archive = Archive(nest);
        var references = References(nest);
        var modified = nest.DateLastModified;
        var programs = nest.Plates.SelectMany(p => p.Parts).Select(p => NestWriter.GetProgramText(p.Program)).ToList();

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads() });

        Assert.All(estimate.Plates, plate =>
        {
            Assert.Equal(PlateEstimatePlan.PlannedForEstimate, plate.Plan);
            Assert.True(plate.PlanVerified, plate.PlanNote);
            Assert.True(plate.IsTimed);
        });
        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("cutting plan"));

        Assert.Equal(archive, Archive(nest));
        Assert.Equal(references, References(nest));
        Assert.Equal(modified, nest.DateLastModified);
        Assert.Equal(programs, nest.Plates.SelectMany(p => p.Parts).Select(p => NestWriter.GetProgramText(p.Program)));
        Assert.All(nest.Plates, plate =>
        {
            Assert.Null(plate.CuttingPlan);
            Assert.Null(plate.CuttingParameters);
            Assert.Equal(PlatePlanState.NotPlanned, PlatePlanStatus.Of(plate).State);
            Assert.All(plate.Parts, part => Assert.False(part.HasManualLeadIns));
        });

        // Lead-ins add cutting to the drawing programs' time.
        var asIs = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, PlanUnplanned = false });
        Assert.True(estimate.Cut > asIs.Cut, $"{estimate.Cut} <= {asIs.Cut}");
    }

    [Fact]
    public void AnAppliedPlan_IsTimedAsItIs_AndMatchesTheEstimatesOwnPlan()
    {
        var nest = TwoPlates();
        var options = new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads() };
        var forEstimate = NestEstimator.Estimate(nest, options);

        foreach (var plate in nest.Plates)
        {
            var proposal = OpenNest.Engine.CuttingPlanning.CuttingPlanBatch
                .Capture([plate], Leads(), preservePartOrder: false, cutTimes: NestEstimator.CutParametersFor(nest, Feeds, null))
                .Plan();
            Assert.True(proposal.CanApply);
            Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
        }
        var applied = NestEstimator.Estimate(nest, options);

        Assert.All(applied.Plates, plate =>
        {
            Assert.Equal(PlateEstimatePlan.Planned, plate.Plan);
            Assert.True(plate.PlanVerified);
        });
        Assert.Equal(forEstimate.Total, applied.Total);
    }

    [Fact]
    public void PlanUnplannedOff_TimesThePlateAsItIs_AndWarns()
    {
        var nest = TwoPlates();
        var parameters = NestEstimator.CutParametersFor(nest, Feeds, null);

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, PlanUnplanned = false });

        Assert.All(estimate.Plates, plate => Assert.Equal(PlateEstimatePlan.Unplanned, plate.Plan));
        Assert.Equal(2, estimate.Warnings.Count(w => w.Contains("without a cutting plan")));
        Assert.Equal(Timing.CalculateTime(nest, parameters), estimate.Total);
        Assert.True(estimate.IsComplete);
    }

    [Fact]
    public void NoCuttingSettings_LeavesThePlateUnplannedWithTheReason()
    {
        var estimate = NestEstimator.Estimate(TwoPlates(), new NestEstimateOptions { CutParameters = Feeds });

        Assert.All(estimate.Plates, plate =>
        {
            Assert.Equal(PlateEstimatePlan.Unplanned, plate.Plan);
            Assert.Contains("no cutting settings", plate.PlanNote);
            Assert.True(plate.IsTimed);
        });
        Assert.True(estimate.IsComplete);
    }

    [Fact]
    public void PlateQuantities_AggregatePerDrawing_AndDrawingTimesSumToThePlates()
    {
        var nest = TwoPlates();

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, PlanUnplanned = false });

        Assert.Equal(4, estimate.Sheets);
        var bracket = estimate.Drawings.Single(d => d.Drawing.Name == "1001 A01 PT01");
        var gusset = estimate.Drawings.Single(d => d.Drawing.Name == "1001 A01 PT02");
        Assert.Equal(7, bracket.NestedQuantity);
        Assert.Equal(3, gusset.NestedQuantity);
        Assert.Equal(0, bracket.UnplacedQuantity);
        Assert.Equal(7, bracket.PierceCount);
        Assert.Equal(1, bracket.PiercesPerPiece);

        var plates = estimate.Plates.Aggregate(TimeSpan.Zero, (sum, p) => sum + p.Time!.TotalForQuantity);
        Assert.Equal(plates, estimate.Total);
        Assert.Equal(plates, estimate.Drawings.Aggregate(TimeSpan.Zero, (sum, d) => sum + d.Total));

        // Each plate's shares sum to one copy: the sheets the drawings take add up to the sheets cut.
        Assert.Equal(4, bracket.SheetEquivalents + gusset.SheetEquivalents, 9);
        // Plate 1 is the bracket alone; plate 0 splits by area 100:100:200 over three copies.
        Assert.Equal(1 + 3 * 0.5, bracket.SheetEquivalents, 9);
        Assert.Equal(bracket.SheetEquivalents / 7, bracket.SheetEquivalentsPerPiece, 9);
        Assert.Equal(TimeSpan.FromTicks(bracket.Total.Ticks / 7), bracket.TotalPerPiece);
    }

    [Fact]
    public void UnplacedParts_MakeTheEstimateIncomplete()
    {
        var nest = TwoPlates(bracketsRequired: 10);
        var extra = new Drawing("1001 A01 PT03", Rectangle(5, 5));
        extra.Quantity.Required = 2;
        nest.Drawings.Add(extra);

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, PlanUnplanned = false });

        Assert.False(estimate.IsComplete);
        Assert.Equal(5, estimate.UnplacedQuantity);
        Assert.Equal(3, estimate.Drawings.Single(d => d.Drawing.Name == "1001 A01 PT01").UnplacedQuantity);
        var missing = estimate.Drawings.Single(d => d.Drawing == extra);
        Assert.Equal(0, missing.NestedQuantity);
        Assert.Equal(TimeSpan.Zero, missing.Total);
        Assert.Contains(estimate.Warnings, w => w.Contains("1001 A01 PT03") && w.Contains("not placed"));
    }

    [Fact]
    public void PlateIndices_LimitThePlatesButNotTheUnplacedCount()
    {
        var nest = TwoPlates();

        var estimate = NestEstimator.Estimate(nest,
            new NestEstimateOptions { CutParameters = Feeds, PlanUnplanned = false, PlateIndices = [1] });

        Assert.Equal(1, Assert.Single(estimate.Plates).PlateIndex);
        Assert.Equal(1, estimate.Drawings.Single(d => d.Drawing.Name == "1001 A01 PT01").NestedQuantity);
        Assert.True(estimate.IsComplete);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NestEstimator.Estimate(nest, new NestEstimateOptions { PlateIndices = [2] }));
    }

    [Fact]
    public void WithoutProcessRates_TheBaseParametersAreUsedAsGiven_WithEtchTimed()
    {
        var properties = typeof(CutParameters).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.SetMethod!.IsPublic)
            .ToList();
        var source = new CutParameters();
        var index = 0;
        foreach (var property in properties)
            property.SetValue(source, Sentinel(property, ++index));
        source.SkipScribe = true;
        var nest = new Nest { Units = source.Units };

        var resolved = NestEstimator.CutParametersFor(nest, source, null);

        foreach (var property in properties.Where(p => p.Name != nameof(CutParameters.SkipScribe)))
        {
            var expected = property.GetValue(source);
            var actual = property.GetValue(resolved);
            Assert.True(property.PropertyType.IsValueType || property.PropertyType == typeof(string)
                ? Equals(expected, actual)
                : ReferenceEquals(expected, actual), $"CutParametersFor changes CutParameters.{property.Name}.");
        }
        Assert.False(resolved.SkipScribe);
        Assert.Throws<ArgumentException>(() =>
            NestEstimator.CutParametersFor(new Nest { Units = Units.Inches }, new CutParameters { Units = Units.Millimeters }, null));
    }

    [Fact]
    public void TheMachinesProcessRatesAndMotion_ReplaceTheBase()
    {
        var machine = new MachineConfig
        {
            Name = "Laser 1",
            Units = UnitSystem.Inches,
            Materials =
            {
                new MaterialConfig
                {
                    Name = "Mild Steel",
                    Grade = "A36",
                    Thicknesses = { new ThicknessConfig { Value = 0.25, Process = new ProcessConfig { Feedrate = 80, PierceSeconds = 2 } } },
                },
            },
        };
        var nest = TwoPlates();
        nest.Thickness = 0.25;
        nest.Material = new Material("Mild Steel", "A36");
        nest.Machine = new NestMachine(machine.Id, machine.Name);

        var resolved = NestEstimator.CutParametersFor(nest, Feeds, machine);
        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, Machine = machine, PlanUnplanned = false });

        Assert.Equal(80, resolved.Feedrate);
        Assert.Equal(TimeSpan.FromSeconds(2), resolved.PierceTime);
        Assert.Equal(Feeds.RapidTravelRate, resolved.RapidTravelRate);
        Assert.NotNull(resolved.Motion);
        Assert.NotNull(estimate.Process);
        Assert.Equal(80, estimate.CutParameters.Feedrate);
        Assert.Equal(Timing.CalculateTime(nest, resolved), estimate.Total);
    }

    private static object Sentinel(PropertyInfo property, int index)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (type == typeof(double))
            return 1000.5 + index;
        if (type == typeof(TimeSpan))
            return TimeSpan.FromSeconds(10 + index);
        if (type == typeof(string))
            return $"value {index}";
        if (type == typeof(bool))
            return true;
        if (type.IsEnum)
            return Enum.GetValues(type).Cast<object>().Last();
        if (type == typeof(MotionProfile))
            return new MotionProfile { CutAcceleration = index, RapidAcceleration = index, CornerDeviation = index };
        throw new Xunit.Sdk.XunitException($"No sentinel for CutParameters.{property.Name} ({type.Name}).");
    }
}
