using System.Diagnostics;
using System.Globalization;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.Thermal;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.IO;
using Xunit.Abstractions;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// PROTOTYPE measurement of <see cref="CuttingGridHeatOrder"/> on a large grid plate: the
/// serpentine, every other line, and the start-limit rule at each limit. Opt-in: set
/// OPENNEST_GRID_HEAT_PLATE to "path.nest:1" and optionally OPENNEST_GRID_HEAT_LIMITS to "20,30,45".
/// </summary>
[Trait("Category", "HeatOrder")]
[Collection(nameof(CuttingGridHeatOrder))]
public class GridHeatOrderMeasurementTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void GridHeatOrder_Measure()
    {
        var item = Environment.GetEnvironmentVariable("OPENNEST_GRID_HEAT_PLATE");
        Skip.If(string.IsNullOrWhiteSpace(item), "Set OPENNEST_GRID_HEAT_PLATE to measure heat-aware grid orders.");
        var split = item!.LastIndexOf(':');
        var path = item[..split].Trim();
        var number = int.Parse(item[(split + 1)..], CultureInfo.InvariantCulture);
        var limits = (Environment.GetEnvironmentVariable("OPENNEST_GRID_HEAT_LIMITS") ?? "20,30,45")
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => double.Parse(l.Trim(), CultureInfo.InvariantCulture));
        var modes = (Environment.GetEnvironmentVariable("OPENNEST_GRID_HEAT_MODES") ?? "serpentine,alternate,limit")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(m => m.Trim()).ToHashSet();
        var settings = new List<GridHeatSetting?>();
        if (modes.Contains("serpentine"))
            settings.Add(null);
        if (modes.Contains("alternate"))
            settings.Add(new GridHeatSetting(GridHeatMode.Alternate));
        if (modes.Contains("limit"))
            settings.AddRange(limits.Select(l => new GridHeatSetting(GridHeatMode.Limit, l)));
        try
        {
            foreach (var setting in settings)
            {
                CuttingGridHeatOrder.Setting = setting;
                var line = Measure(path, number, setting);
                output.WriteLine(line);
                Console.WriteLine(line);
            }
        }
        finally
        {
            CuttingGridHeatOrder.Setting = null;
        }
    }

    private static string Measure(string path, int number, GridHeatSetting? setting)
    {
        Nest nest;
        using (var stream = File.OpenRead(path))
            nest = new NestReader(stream).Read();
        var plate = nest.Plates[number - 1];
        var parameters = plate.CuttingParameters ?? ProblemNestRegressionTests.DefaultParameters();
        parameters.MaterialName = nest.Material?.Name;
        parameters.Grade = nest.Material?.Grade;
        parameters.Thickness = nest.Thickness;
        // Any weight turns heat on; the grid order reads only the setting.
        parameters.HeatWeight = setting == null ? 0 : 0.03;
        var label = setting == null ? "serpentine" : setting.Mode == GridHeatMode.Alternate ? "alternate"
            : FormattableString.Invariant($"limit {setting.LimitCelsius:0} C");
        var watch = Stopwatch.StartNew();
        var proposal = CuttingPlanBatch.Capture([plate], parameters, preservePartOrder: false, [number],
            units: nest.Units).Plan();
        var planSeconds = watch.Elapsed.TotalSeconds;
        var result = proposal.Plates[0].Result;
        if (!proposal.CanApply && !proposal.CanApplyWithWarnings)
            return $"{label}: {result.Status}, not applied: " + string.Join(" | ", result.Findings.Take(4).Select(f => f.Message));
        var commit = proposal.Apply(acceptWarnings: true);
        if (commit.Status != CuttingCommitStatus.Applied)
            return $"{label}: {result.Status}, apply {commit.Status}";
        var cut = CutParameters.Default;
        cut.Units = nest.Units;
        var simulation = CutSimulation.Build(plate, cut);
        var (p95, p75, starts) = Heat(plate, simulation, nest);
        var sorted = starts.Order().ToArray();
        double At(double q) => sorted.Length == 0 ? 0 : sorted[(int)(q * (sorted.Length - 1))];
        return FormattableString.Invariant(
            $"{label}: {result.Status}{(result.IsSafestRouteFallback ? " (safest route)" : "")}, travel {result.RapidDistance:0}, ")
            + FormattableString.Invariant(
                $"cut {simulation.TotalTime.TotalMinutes:0.0} min, raises {result.HeadRaises}, heat raises {result.HeatRaises}, ")
            + FormattableString.Invariant($"zone P95 {p95:0.0} P75 {p75:0.0}, ")
            + FormattableString.Invariant(
                $"line starts ({sorted.Length}) median {At(0.5):0.0} P90 {At(0.9):0.0} max {At(1):0.0}, plan {planSeconds:0} s");
    }

    // The zone percentiles of HeatOrderMeasurementTests (4 in squares, sampled every 10 s), and the
    // mean temperature over each line's first part when the cut reaches it. A line starts where
    // the move from the part before is longer than 1.5 times the median move between parts.
    private static (double P95, double P75, List<double> Starts) Heat(Plate plate, CutSimulation simulation, Nest nest)
    {
        var boxes = plate.Parts.Select(p => p.BoundingBox).ToArray();
        var centers = boxes.Select(b => b.Center).ToArray();
        // Lines run along the axis consecutive parts mostly share; a line starts where its bin changes.
        var tolerance = 0.25 * boxes.Min(b => System.Math.Min(b.Length, b.Width));
        var sameX = Enumerable.Range(1, centers.Length - 1).Count(i => System.Math.Abs(centers[i].X - centers[i - 1].X) < tolerance);
        var sameY = Enumerable.Range(1, centers.Length - 1).Count(i => System.Math.Abs(centers[i].Y - centers[i - 1].Y) < tolerance);
        var bins = CuttingGridOrder.Bins(centers.Select(c => sameX >= sameY ? c.X : c.Y).ToArray(), tolerance,
            CancellationToken.None) ?? new int[centers.Length];
        var lineStarts = Enumerable.Range(0, centers.Length).Where(i => i == 0 || bins[i] != bins[i - 1]).ToArray();

        var heat = new PlateHeatSimulation(plate, simulation, new ThermalParameters
        {
            Material = ThermalMaterial.ForName($"{nest.Material?.Name} {nest.Material?.Grade}"),
            Thickness = nest.Thickness,
            Units = nest.Units,
            SupportBed = plate.SupportBed,
        });
        var zone = nest.Units == Units.Millimeters ? 4 * 25.4 : 4.0;
        var per = System.Math.Max(1, (int)System.Math.Round(zone / heat.CellSize));
        var zoneColumns = (heat.Columns + per - 1) / per;
        var zoneRows = (heat.Rows + per - 1) / per;
        var hottest = new double[zoneColumns * zoneRows];
        var seen = new bool[hottest.Length];
        var sums = new double[hottest.Length];
        var counts = new int[hottest.Length];
        var end = simulation.TotalTime.TotalSeconds + 30;
        var events = new SortedSet<(double Time, int Part)>();
        for (var t = 10.0; t <= end; t += 10)
            events.Add((t, -1));
        foreach (var part in lineStarts)
            events.Add((simulation.PartStarts[part].TotalSeconds, part));
        var starts = new List<double>();
        foreach (var (time, part) in events)
        {
            heat.AdvanceTo(TimeSpan.FromSeconds(time));
            var temperatures = heat.Temperatures;
            if (part >= 0)
            {
                var box = plate.Parts[part].BoundingBox;
                double sum = 0;
                var count = 0;
                for (var row = 0; row < heat.Rows; row++)
                {
                    var y = heat.OriginY + (row + 0.5) * heat.CellSize;
                    if (y < box.Bottom || y > box.Top)
                        continue;
                    for (var column = 0; column < heat.Columns; column++)
                    {
                        var x = heat.OriginX + (column + 0.5) * heat.CellSize;
                        var index = row * heat.Columns + column;
                        if (x < box.Left || x > box.Right || heat.IsRemoved(index))
                            continue;
                        sum += temperatures[index];
                        count++;
                    }
                }
                if (count > 0)
                    starts.Add(sum / count);
                continue;
            }
            Array.Clear(sums);
            Array.Clear(counts);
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
        var values = hottest.Where((_, z) => seen[z]).Order().ToArray();
        return values.Length == 0 ? (0, 0, starts)
            : (values[(int)(0.95 * (values.Length - 1))], values[(int)(0.75 * (values.Length - 1))], starts);
    }
}
