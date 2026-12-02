using System.Diagnostics;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.Thermal;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.IO;
using Xunit.Abstractions;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// Measures how a heat weight changes a plate's plan: the hottest-zone percentiles from
/// <see cref="PlateHeatSimulation"/>, travel, cut time and head raises. Opt-in: set
/// OPENNEST_HEAT_PLATES to "path.nest:2;other.nest:1" (1-based plate numbers) and optionally
/// OPENNEST_HEAT_WEIGHTS to "0,0.1,0.2". See docs/plate-heat-map.md#sequencing.
/// </summary>
[Trait("Category", "HeatOrder")]
public class HeatOrderMeasurementTests(ITestOutputHelper output)
{
    private const string PlatesVariable = "OPENNEST_HEAT_PLATES";
    private const string WeightsVariable = "OPENNEST_HEAT_WEIGHTS";

    [SkippableFact]
    public void HeatOrder_Measure()
    {
        var plates = Environment.GetEnvironmentVariable(PlatesVariable);
        Skip.If(string.IsNullOrWhiteSpace(plates), $"Set {PlatesVariable} to measure heat-aware plans.");
        var weights = (Environment.GetEnvironmentVariable(WeightsVariable) ?? "0,0.1,0.2")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(w => double.Parse(w.Trim(), System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        foreach (var item in plates!.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = item.LastIndexOf(':');
            var path = item[..split].Trim();
            var number = int.Parse(item[(split + 1)..]);
            foreach (var weight in weights)
                output.WriteLine(Measure(path, number, weight));
        }
    }

    internal static string Measure(string path, int number, double weight)
    {
        Nest nest;
        using (var stream = File.OpenRead(path))
            nest = new NestReader(stream).Read();
        var plate = nest.Plates[number - 1];
        var parameters = plate.CuttingParameters ?? ProblemNestRegressionTests.DefaultParameters();
        parameters.MaterialName = nest.Material?.Name;
        parameters.Grade = nest.Material?.Grade;
        parameters.Thickness = nest.Thickness;
        parameters.HeatWeight = weight;
        var watch = Stopwatch.StartNew();
        var proposal = CuttingPlanBatch.Capture([plate], parameters, preservePartOrder: false, [number],
            units: nest.Units).Plan();
        var planSeconds = watch.Elapsed.TotalSeconds;
        var planned = proposal.Plates[0];
        var result = planned.Result;
        var label = $"{Path.GetFileNameWithoutExtension(path)} plate {number} ({plate.Parts.Count} parts, {nest.Thickness} in) w={weight}";
        if (!proposal.CanApply && !proposal.CanApplyWithWarnings)
            return $"{label}: {result.Status}, not applied: " + string.Join(" | ", result.Findings.Take(4).Select(f => f.Message));
        var commit = proposal.Apply(acceptWarnings: true);
        if (commit.Status != CuttingCommitStatus.Applied)
            return $"{label}: {result.Status}, apply {commit.Status}";
        var cut = CutParameters.Default;
        cut.Units = nest.Units;
        var simulation = CutSimulation.Build(plate, cut);
        var zone = double.TryParse(Environment.GetEnvironmentVariable("OPENNEST_HEAT_ZONE"),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size) ? size : 4.0;
        var (p95, p75) = Zones(plate, simulation, nest, zone, Environment.GetEnvironmentVariable("OPENNEST_HEAT_DUMP") is { Length: > 0 } dump
            ? Path.Combine(dump, $"{Path.GetFileNameWithoutExtension(path)}-{number}-w{weight}") : null);
        return $"{label}: {result.Status}{(result.IsSafestRouteFallback ? " (safest route)" : "")}"
            + $"{(planned.KeptCurrentOrder ? " (kept order)" : "")}, travel {result.RapidDistance:0.0}, "
            + $"cut {simulation.TotalTime.TotalSeconds:0.0} s, raises {result.HeadRaises}, heat raises {result.HeatRaises}, "
            + $"zone P95 {p95:0.0}, P75 {p75:0.0}, expansions {result.Expansions}, plan {planSeconds:0.0} s";
    }

    // The hottest average over each 4 in square during the cut, as the 95th and 75th percentile
    // over squares. Cells whose slug fell away do not count.
    internal static (double P95, double P75) Zones(Plate plate, CutSimulation simulation, Nest nest, double zoneInches = 4,
        string? dump = null)
    {
        if (dump != null)
            File.WriteAllLines(dump + "-order.csv", plate.Parts.Select(p => FormattableString.Invariant(
                $"{p.BoundingBox.Center.X},{p.BoundingBox.Center.Y},{p.BoundingBox.Length},{p.BoundingBox.Width}")));
        var heat = new PlateHeatSimulation(plate, simulation, new ThermalParameters
        {
            Material = ThermalMaterial.ForName($"{nest.Material?.Name} {nest.Material?.Grade}"),
            Thickness = nest.Thickness,
            Units = nest.Units,
            SupportBed = plate.SupportBed,
        });
        var zone = nest.Units == Units.Millimeters ? zoneInches * 25.4 : zoneInches;
        var per = System.Math.Max(1, (int)System.Math.Round(zone / heat.CellSize));
        var zoneColumns = (heat.Columns + per - 1) / per;
        var zoneRows = (heat.Rows + per - 1) / per;
        var hottest = new double[zoneColumns * zoneRows];
        var seen = new bool[hottest.Length];
        var sums = new double[hottest.Length];
        var counts = new int[hottest.Length];
        var end = simulation.TotalTime.TotalSeconds + 30;
        for (var t = 1.0; t <= end; t += 1.0)
        {
            heat.AdvanceTo(TimeSpan.FromSeconds(t));
            Array.Clear(sums);
            Array.Clear(counts);
            var temperatures = heat.Temperatures;
            for (var row = 0; row < heat.Rows; row++)
                for (var column = 0; column < heat.Columns; column++)
                {
                    var index = row * heat.Columns + column;
                    if (heat.IsRemoved(index))
                        continue;
                    var z = row / per * zoneColumns + column / per;
                    sums[z] += temperatures[index];
                    counts[z]++;
                }
            for (var z = 0; z < hottest.Length; z++)
                if (counts[z] > 0)
                {
                    seen[z] = true;
                    hottest[z] = System.Math.Max(hottest[z], sums[z] / counts[z]);
                }
        }
        if (dump != null)
        {
            var peaks = heat.Peaks.ToArray();
            File.WriteAllLines(dump + "-peaks.csv", Enumerable.Range(0, heat.Rows).Select(row => string.Join(",",
                Enumerable.Range(0, heat.Columns).Select(column => heat.IsRemoved(row * heat.Columns + column) ? "nan"
                    : peaks[row * heat.Columns + column].ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        }
        var values = hottest.Where((_, z) => seen[z]).OrderBy(v => v).ToArray();
        return values.Length == 0 ? (0, 0)
            : (values[(int)(0.95 * (values.Length - 1))], values[(int)(0.75 * (values.Length - 1))]);
    }
}
