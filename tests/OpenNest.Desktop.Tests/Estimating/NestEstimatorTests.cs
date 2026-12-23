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
        Assert.True(applied.IsComplete);
    }

    // Plans and applies every plate, then drops the stamps: lead-ins with no plan, as an imported,
    // older or hand-sequenced nest has them.
    private static Nest Sequenced()
    {
        var nest = TwoPlates();
        foreach (var plate in nest.Plates)
        {
            var proposal = OpenNest.Engine.CuttingPlanning.CuttingPlanBatch
                .Capture([plate], Leads(), preservePartOrder: false).Plan();
            Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
            plate.CuttingPlan = null;
            Assert.Equal(PlatePlanState.NotPlanned, PlatePlanStatus.Of(plate).State);
        }
        return nest;
    }

    [Fact]
    public void TheEstimatesTime_MatchesCalculateCutTime_KindByKind()
    {
        var nest = Sequenced();
        var parameters = NestEstimator.CutParametersFor(nest, Feeds, null);

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads() });
        var timing = OpenNest.Forms.CutTimeReport.ForNest(nest, parameters);

        Assert.All(estimate.Plates, plate => Assert.Equal(PlateEstimatePlan.AsSequenced, plate.Plan));
        Assert.Equal(timing.CutTime, estimate.Total);
        Assert.Equal(Timing.CalculateTime(nest, parameters), estimate.Total);
        Assert.Equal(timing.Analysis.Total.Total, estimate.Breakdown.Total);
        Assert.True(estimate.Breakdown.Leads > TimeSpan.Zero);
        // The Cost Estimate's Time tab shows the same lines as Calculate Cut Time's Breakdown tab.
        var report = new CostEstimateReport(estimate);
        Assert.Equal(timing.BreakdownRows.Select(r => string.Join("|", r.Cells)),
            report.TimeRows.Select(r => string.Join("|", r.Cells)));
        // Costing spreads the same time over the drawings without losing or adding any.
        Assert.Equal(estimate.Total, estimate.Drawings.Aggregate(TimeSpan.Zero, (sum, d) => sum + d.Total));
        Assert.Equal(estimate.Breakdown.PierceCount, estimate.Drawings.Sum(d => d.PierceCount));
    }

    [Fact]
    public void LeadInsWithoutAPlan_AreTimedAsSequenced_NotReplanned()
    {
        var nest = Sequenced();
        var parameters = NestEstimator.CutParametersFor(nest, Feeds, null);
        var programs = nest.Plates.SelectMany(p => p.Parts).Select(p => NestWriter.GetProgramText(p.Program)).ToList();

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads() });

        Assert.All(estimate.Plates, plate =>
        {
            Assert.Equal(PlateEstimatePlan.AsSequenced, plate.Plan);
            Assert.False(plate.PlanVerified);
            Assert.Contains("as sequenced", plate.PlanNote);
            Assert.True(plate.IsPlanned);
        });
        // The plates' own order and leads were timed, and left as they were.
        Assert.Equal(Timing.CalculateTime(nest, parameters), estimate.Total);
        Assert.Equal(programs, nest.Plates.SelectMany(p => p.Parts).Select(p => NestWriter.GetProgramText(p.Program)));
        Assert.All(nest.Plates, plate => Assert.Null(plate.CuttingPlan));
        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("cutting plan"));
        Assert.True(estimate.IsPlanned);
        Assert.True(estimate.IsComplete);
    }

    [Fact]
    public void SomeLeadInsWithoutAPlan_AreTimedAsSequencedButUnplanned()
    {
        var nest = Sequenced();
        nest.Plates[0].Parts[0].RemoveLeadIns();
        var parameters = NestEstimator.CutParametersFor(nest, Feeds, null);

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads() });

        var first = estimate.Plates[0];
        Assert.Equal(PlateEstimatePlan.Unplanned, first.Plan);
        Assert.Contains("2 of 3 parts have lead-ins", first.PlanNote);
        Assert.Equal(Timing.CalculateTime(nest.Plates[0], parameters), first.Time!.TotalForQuantity);
        Assert.Null(nest.Plates[0].CuttingPlan);
        Assert.Equal(PlateEstimatePlan.AsSequenced, estimate.Plates[1].Plan);
        Assert.Contains(estimate.Warnings, w => w.StartsWith("Plate 1:") && w.Contains("without a cutting plan"));
        Assert.False(estimate.IsComplete);
    }

    [Fact]
    public void APlateWithACutOff_MapsTheCopysDrawingsByName()
    {
        var nest = TwoPlates();
        var bracket = nest.Drawings.Single(d => d.Name == "1001 A01 PT01");
        var gusset = nest.Drawings.Single(d => d.Name == "1001 A01 PT02");
        var first = nest.Plates[0];
        first.CutOffs.Add(new OpenNest.CutOffs.CutOff(new Vector(45, 0), OpenNest.CutOffs.CutOffAxis.Vertical));
        first.RegenerateCutOffs(new OpenNest.CutOffs.CutOffSettings());
        Assert.Contains(first.Parts, part => part.BaseDrawing.IsCutOff);
        // A part after the cut-off, so part positions differ from the drawing order.
        first.Parts.Add(new Part(bracket, new Vector(1, 35)));

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads() });

        Assert.All(estimate.Plates, plate => Assert.Equal(PlateEstimatePlan.PlannedForEstimate, plate.Plan));
        Assert.Equal(2, estimate.Drawings.Count);
        Assert.Equal(3 * 3 + 1, estimate.Drawings.Single(d => ReferenceEquals(d.Drawing, bracket)).NestedQuantity);
        Assert.Equal(3, estimate.Drawings.Single(d => ReferenceEquals(d.Drawing, gusset)).NestedQuantity);
        Assert.True(estimate.Plates[0].Time!.CutOffs > TimeSpan.Zero);
        var plates = estimate.Plates.Aggregate(TimeSpan.Zero, (sum, p) => sum + p.Time!.TotalForQuantity);
        Assert.Equal(plates, estimate.Drawings.Aggregate(TimeSpan.Zero, (sum, d) => sum + d.Total));
        Assert.Empty(first.Parts.Where(part => part.HasManualLeadIns));
    }

    [Fact]
    public void ACopiedDrawingWhoseNameDoesNotResolve_LeavesThePlateUnplanned()
    {
        // Two different drawings with one name: the copy's cannot be told apart, so the plate
        // holding one is not planned rather than credited to the wrong drawing.
        var nest = TwoPlates();
        nest.Drawings.Add(new Drawing("1001 A01 PT09", Rectangle(2, 2)));
        var twin = new Drawing("1001 A01 PT09", Rectangle(4, 4));
        nest.Drawings.Add(twin);
        nest.Plates[1].Parts.Add(new Part(twin, new Vector(30, 30)));

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads() });

        Assert.Equal(PlateEstimatePlan.PlannedForEstimate, estimate.Plates[0].Plan);
        var second = estimate.Plates[1];
        Assert.Equal(PlateEstimatePlan.Unplanned, second.Plan);
        Assert.Contains("matched by name", second.PlanNote);
        Assert.True(second.IsTimed);
        Assert.Contains(estimate.Warnings, w => w.StartsWith("Plate 2:") && w.Contains("matched by name"));
        Assert.False(estimate.IsComplete);
        Assert.All(estimate.Drawings, d => Assert.Contains(d.Drawing, nest.Drawings));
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
        // Timed without leads, so low: not a figure to quote from.
        Assert.False(estimate.IsPlanned);
        Assert.False(estimate.IsComplete);
        Assert.Equal(0, estimate.UnplacedQuantity);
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
            Assert.False(plate.IsPlanned);
        });
        Assert.False(estimate.IsPlanned);
        Assert.False(estimate.IsComplete);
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
        Assert.Equal(0, estimate.UnplacedQuantity);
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

        machine.RapidFeedrate = 2500;
        Assert.Equal(2500, NestEstimator.CutParametersFor(nest, Feeds, machine).RapidTravelRate);

        Assert.Null(resolved.HeadRaiseTime);
        machine.HeadRaiseSeconds = 1.5;
        Assert.Equal(TimeSpan.FromSeconds(1.5), NestEstimator.CutParametersFor(nest, Feeds, machine).HeadRaiseTime);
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

    // A 50 mm square with a 20 mm hole, sized by scale for the nest's units.
    private static Nest SquareWithAHole(Units units, double scale)
    {
        var program = Rectangle(50 * scale, 50 * scale);
        program.MoveTo(35 * scale, 25 * scale);
        program.ArcTo(35 * scale, 25 * scale, 25 * scale, 25 * scale, RotationType.CCW);
        var nest = new Nest("Metric estimate")
        {
            Units = units,
            Thickness = 6 * scale,
            Material = new Material("Mild Steel", "A36"),
        };
        var drawing = new Drawing("1001 A01 PT03", program);
        drawing.Quantity.Required = 1;
        nest.Drawings.Add(drawing);
        var plate = new Plate(200 * scale, 200 * scale) { Quantity = 1 };
        plate.Parts.Add(new Part(drawing, new Vector(20 * scale, 20 * scale)));
        nest.Plates.Add(plate);
        return nest;
    }

    [Theory]
    [InlineData(Units.Millimeters, 1.0)]
    [InlineData(Units.Inches, 1 / 25.4)]
    public void WhatTheMachineDoesNotSet_IsTheBuiltInDefaultInTheNestsUnits(Units units, double scale)
    {
        // A machine cannot hold a Line + Line lead-in, so the built-in ones stay.
        var thickness = new ThicknessConfig
        {
            Value = 6 * scale,
            LeadIn = new LeadConfig { Type = "Line + Line" },
            LeadOut = new LeadConfig { Type = "None" },
        };
        var machine = new MachineConfig
        {
            Name = "Laser 1",
            Units = units == Units.Millimeters ? UnitSystem.Millimeters : UnitSystem.Inches,
            Materials = [new MaterialConfig { Name = "Mild Steel", Grade = "A36", Thicknesses = [thickness] }],
        };
        var nest = SquareWithAHole(units, scale);
        nest.Machine = new NestMachine(machine.Id, machine.Name);
        var feeds = new CutParameters { Feedrate = 10 * scale, RapidTravelRate = 3000 * scale, Units = units };

        TimeSpan TimeWith(CuttingParameters? settings)
        {
            if (settings != null)
                Assert.True(MachineCuttingDefaults.ApplyTo(settings, machine, nest));
            var estimate = NestEstimator.Estimate(nest,
                new NestEstimateOptions { CutParameters = feeds, Machine = machine, CuttingParameters = settings });
            Assert.True(estimate.Plates.Single().IsPlanned, estimate.Plates.Single().PlanNote);
            return estimate.Total;
        }

        Assert.Equal(TimeWith(MachineCuttingDefaults.BuiltIn(units)), TimeWith(null));
        // Unscaled, the inch lengths are an inch nest's own and far too short for a metric one.
        Assert.Equal(units == Units.Inches, TimeWith(new CuttingParameters()) == TimeWith(null));
    }
}
