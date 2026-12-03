using OpenNest.CNC;
using OpenNest.CNC.Thermal;
using OpenNest.Geometry;
using OpenNest.Gpu;
using OpenNest.Support;

namespace OpenNest.Tests.CNC;

public class GpuHeatAcceleratorTests
{
    // A framed part on slats: shared samples, a dropped slug, a part cut free and contact decay.
    // The kernels take every step over the whole plate, so that is what they are compared with.
    private static (Plate Plate, CutSimulation Simulation, Func<IHeatAccelerator?, ThermalParameters> Thermal) Job(
        SupportBed? bed, bool wholePlateSteps = false)
    {
        var program = new Program();
        foreach (var (x, y, size) in new[] { (3.0, 3.0, 4.0), (0.0, 0.0, 10.0) })
        {
            program.Codes.Add(new RapidMove(x, y));
            program.Codes.Add(new LinearMove(x + size, y));
            program.Codes.Add(new LinearMove(x + size, y + size));
            program.Codes.Add(new LinearMove(x, y + size));
            program.Codes.Add(new LinearMove(x, y));
        }
        var plate = new Plate(80, 80);
        plate.Parts.Add(new Part(new Drawing("part", program), new Vector(8, 8)));
        var simulation = CutSimulation.Build(plate, new CutParameters
        {
            Feedrate = 100,
            RapidTravelRate = 600,
            PierceTime = TimeSpan.FromSeconds(1),
            Units = Units.Inches,
        });
        // 0.25 in cells on 80 in square are 102,400 cells, just enough to be accelerated.
        return (plate, simulation, accelerator => new ThermalParameters
        {
            Material = ThermalMaterial.MildSteel,
            Thickness = 0.25,
            Units = Units.Inches,
            CellSize = 0.25,
            SupportBed = bed,
            Accelerator = accelerator,
            WholePlateSteps = wholePlateSteps,
        });
    }

    private static void AssertClose(ReadOnlySpan<float> expected, ReadOnlySpan<float> actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            // Devices may fuse a multiply and an add, which rounds once instead of twice.
            var allowed = 0.001f + 1e-5f * System.Math.Abs(expected[i]);
            if (System.Math.Abs(expected[i] - actual[i]) > allowed)
                Assert.Fail($"cell {i}: {actual[i]} instead of {expected[i]}");
        }
    }

    private static void AssertMatchesTheProcessor(IHeatAccelerator accelerator, SupportBed? bed)
    {
        var (plate, simulation, thermal) = Job(bed, wholePlateSteps: true);
        var processor = new PlateHeatSimulation(plate, simulation, thermal(null));
        using var heat = new PlateHeatSimulation(plate, simulation, thermal(accelerator));
        Assert.True(heat.IsAccelerated);

        // To the end, back past checkpoints, forward in frames that cut steps short, and cooling.
        TimeSpan At(double fraction) => TimeSpan.FromTicks((long)(simulation.TotalTime.Ticks * fraction));
        foreach (var target in new[] { At(1), At(0.4), At(0.4) + TimeSpan.FromSeconds(0.04), At(0.7), At(1.2) })
        {
            processor.AdvanceTo(target);
            heat.AdvanceTo(target);
            AssertClose(processor.Temperatures, heat.Temperatures);
            AssertClose(processor.Peaks, heat.Peaks);
        }
        Assert.True(heat.IsRemoved(heat.CellAt(new Vector(13, 13))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KernelsMatchTheProcessor(bool slats)
    {
        using var accelerator = GpuHeatAccelerator.Emulated();

        AssertMatchesTheProcessor(accelerator,
            slats ? new SupportSlats(SlatAxis.X, pitch: 4, thickness: 1, offset: 2) : null);
    }

    // Runs on a computer with a usable graphics card only; build agents have none.
    [SkippableFact]
    public void TheGraphicsCardMatchesTheProcessor()
    {
        var accelerator = GpuHeatAccelerator.Default;
        Skip.If(accelerator == null, "No graphics card ILGPU can use.");

        AssertMatchesTheProcessor(accelerator!, new SupportSlats(SlatAxis.X, pitch: 4, thickness: 1, offset: 2));
    }

    [Theory]
    [InlineData(3600, 0.25, 0.25)]
    [InlineData(40_000, 0.5, 0.25)]
    public void AcceleratorKeepsQuarterInchCellsForLongerCutsOnAFullSheet(
        double seconds, double processor, double accelerated)
    {
        using var accelerator = GpuHeatAccelerator.Emulated();
        ThermalParameters Parameters(IHeatAccelerator? hardware) => new()
        {
            Material = ThermalMaterial.MildSteel,
            Thickness = 0.25,
            Units = Units.Inches,
            Accelerator = hardware,
        };
        var sheet = new Box(0, 0, 120, 60);

        Assert.Equal(processor, PlateHeatSimulation.AutomaticCellSize(sheet, seconds, Parameters(null)));
        Assert.Equal(accelerated, PlateHeatSimulation.AutomaticCellSize(sheet, seconds, Parameters(accelerator)));
    }

    [Fact]
    public void SmallGridsStayOnTheProcessor()
    {
        using var accelerator = GpuHeatAccelerator.Emulated();
        var (plate, simulation, _) = Job(null);
        using var heat = new PlateHeatSimulation(plate, simulation, new ThermalParameters
        {
            Thickness = 0.25,
            Units = Units.Inches,
            CellSize = 0.5,
            Accelerator = accelerator,
        });

        Assert.False(heat.IsAccelerated);
    }

    [Fact]
    public void ACancelledRunStopsAndFinishesExactlyLater()
    {
        var (plate, simulation, thermal) = Job(null);
        var heat = new PlateHeatSimulation(plate, simulation, thermal(null));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => heat.RunToEnd(cancellationToken: cancel.Token));
        Assert.True(heat.Time < simulation.TotalTime);
        heat.RunToEnd();

        var straight = new PlateHeatSimulation(plate, simulation, thermal(null));
        straight.RunToEnd();
        Assert.Equal(straight.Temperatures.ToArray(), heat.Temperatures.ToArray());
    }
}
