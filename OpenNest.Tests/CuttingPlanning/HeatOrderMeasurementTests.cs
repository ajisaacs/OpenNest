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
/// Measures how a heat start limit changes a plate's plan: the temperature where each part (or,
/// on a grid, each line) starts and the hottest-zone percentiles from <see cref="PlateHeatSimulation"/>,
/// travel, cut time and head raises. Opt-in: set OPENNEST_HEAT_PLATES to "path.nest:2;other.nest:1"
/// (1-based plate numbers) and optionally OPENNEST_HEAT_LIMITS to "0,15,30" (°C, 0 = off). On a grid,
/// OPENNEST_HEAT_STRIDES "1x1,3x1,3x2" compares strided orders (lines x parts, <see cref="GridStride"/>;
/// 1x1 is the serpentine; default <see cref="CuttingGridStride.Default"/>) and OPENNEST_HEAT_GRID_ONLY=1 keeps only the parts of the plate's most
/// common size. OPENNEST_HEAT_CLUSTERS "0,1" compares cutting the lattice apart from the other parts (default 1)
/// (<see cref="CuttingGridStride.Clusters"/>). See docs/plate-heat-map.md#sequencing.
/// </summary>
[Trait("Category", "HeatOrder")]
public class HeatOrderMeasurementTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void HeatOrder_Measure()
    {
        var plates = Environment.GetEnvironmentVariable("OPENNEST_HEAT_PLATES");
        Skip.If(string.IsNullOrWhiteSpace(plates), "Set OPENNEST_HEAT_PLATES to measure heat-aware plans.");
        var limits = Numbers("OPENNEST_HEAT_LIMITS", "0,15,20,30,45");
        var strides = (Environment.GetEnvironmentVariable("OPENNEST_HEAT_STRIDES") ?? CuttingGridStride.Default.ToString())
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Stride).ToArray();
        var gridOnly = Environment.GetEnvironmentVariable("OPENNEST_HEAT_GRID_ONLY") == "1";
        var clusterModes = (Environment.GetEnvironmentVariable("OPENNEST_HEAT_CLUSTERS") ?? "1")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Trim() == "1").ToArray();
        foreach (var item in plates!.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var split = item.LastIndexOf(':');
            var path = item[..split].Trim();
            var number = int.Parse(item[(split + 1)..], CultureInfo.InvariantCulture);
            foreach (var clusters in clusterModes)
                foreach (var stride in strides)
                    foreach (var limit in limits)
                    {
                        if (limit == 0 && (clusters != clusterModes[0] || stride != strides[0]))
                            continue; // With the limit off the serpentine stands: measure it once.
                        CuttingGridStride.Override = stride;
                        CuttingGridStride.ClustersOverride = clusters;
                        try
                        {
                            var line = $"[{(clusters ? "clusters " : "")}{stride}] " + Measure(path, number, limit, gridOnly);
                            output.WriteLine(line);
                            Console.WriteLine(line);
                        }
                        finally
                        {
                            CuttingGridStride.Override = null;
                            CuttingGridStride.ClustersOverride = null;
                        }
                    }
        }
    }

    private static GridStride Stride(string text)
    {
        var parts = text.Trim().Split('x');
        return new(int.Parse(parts[0], CultureInfo.InvariantCulture),
            parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
    }

    // The parts of the plate's most common size (to a hundredth), dropping the rest.
    private static void KeepMostCommonSize(Plate plate)
    {
        static (double, double) Size(Part part) =>
            (System.Math.Round(part.BoundingBox.Width, 2), System.Math.Round(part.BoundingBox.Length, 2));
        var common = plate.Parts.GroupBy(Size).OrderByDescending(group => group.Count()).First().Key;
        foreach (var part in plate.Parts.Where(part => Size(part) != common).ToList())
            plate.Parts.Remove(part);
    }

    private static double[] Numbers(string variable, string fallback) =>
        (Environment.GetEnvironmentVariable(variable) ?? fallback).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray();

    private static string Measure(string path, int number, double limit, bool gridOnly)
    {
        Nest nest;
        using (var stream = File.OpenRead(path))
            nest = new NestReader(stream).Read();
        var plate = nest.Plates[number - 1];
        if (gridOnly)
            KeepMostCommonSize(plate);
        var parameters = plate.CuttingParameters ?? ProblemNestRegressionTests.DefaultParameters();
        parameters.MaterialName = nest.Material?.Name;
        parameters.Grade = nest.Material?.Grade;
        parameters.Thickness = nest.Thickness;
        parameters.HeatStartLimit = limit;
        var label = FormattableString.Invariant(
            $"{Path.GetFileNameWithoutExtension(path)} plate {number} ({plate.Parts.Count} parts, {nest.Thickness} in) ")
            + (limit == 0 ? "off" : FormattableString.Invariant($"limit {limit:0} C"));
        var watch = Stopwatch.StartNew();
        var proposal = CuttingPlanBatch.Capture([plate], parameters, preservePartOrder: false, [number],
            units: nest.Units).Plan();
        var planSeconds = watch.Elapsed.TotalSeconds;
        var planned = proposal.Plates[0];
        var result = planned.Result;
        if (!proposal.CanApply && !proposal.CanApplyWithWarnings)
            return $"{label}: {result.Status}, not applied: " + string.Join(" | ", result.Findings.Take(4).Select(f => f.Message));
        var commit = proposal.Apply(acceptWarnings: true);
        if (commit.Status != CuttingCommitStatus.Applied)
            return $"{label}: {result.Status}, apply {commit.Status}";
        var cut = CutParameters.Default;
        cut.Units = nest.Units;
        var simulation = CutSimulation.Build(plate, cut);
        var (p95, p75, starts, every, grid, pierces) = Heat(plate, simulation, nest);
        var sorted = starts.Order().ToArray();
        double At(double q) => sorted.Length == 0 ? 0 : sorted[(int)(q * (sorted.Length - 1))];
        var all = every.Order().ToArray();
        double AllAt(double q) => all.Length == 0 ? 0 : all[(int)(q * (all.Length - 1))];
        var pierced = pierces.Order().ToArray();
        double PierceAt(double q) => pierced.Length == 0 ? 0 : pierced[(int)(q * (pierced.Length - 1))];
        return FormattableString.Invariant(
            $"{label}: {result.Status}{(result.IsSafestRouteFallback ? " (safest route)" : "")}")
            + FormattableString.Invariant(
                $"{(planned.KeptCurrentOrder ? " (kept order)" : "")}, travel {result.RapidDistance:0.0}, ")
            + FormattableString.Invariant(
                $"{(grid ? "grid" : "not a grid")}, cut {simulation.TotalTime.TotalSeconds:0.0} s, raises {result.HeadRaises}, heat raises {result.HeatRaises}, ")
            + FormattableString.Invariant($"zone P95 {p95:0.0} P75 {p75:0.0}, ")
            + FormattableString.Invariant(
                $"starts ({sorted.Length}) median {At(0.5):0.0} P90 {At(0.9):0.0} max {At(1):0.0}, ")
            + FormattableString.Invariant(
                $"every part median {AllAt(0.5):0.0} P90 {AllAt(0.9):0.0} max {AllAt(1):0.0}, ")
            + FormattableString.Invariant(
                $"pierces ({pierced.Length}) median {PierceAt(0.5):0.0} P90 {PierceAt(0.9):0.0} P99 {PierceAt(0.99):0.0} max {PierceAt(1):0.0}, plan {planSeconds:0.0} s");
    }

    // The hottest average over each 4 in square during the cut, as the 95th and 75th percentile
    // over squares (sampled every second, every 10 s past 1,000 parts), and the mean temperature
    // over each start's part when the cut reaches it. Cells whose slug fell away do not count. On
    // a grid (CuttingGridOrder.Bins along the axis consecutive parts mostly share) a start is a
    // line's first part; otherwise every part. Pierces: the mean temperature within 0.5 in of each
    // pierce when it starts, so a hole order inside a part is judged where it pierces.
    private static (double P95, double P75, List<double> Starts, List<double> Every, bool Grid, List<double> Pierces) Heat(Plate plate,
        CutSimulation simulation, Nest nest)
    {
        var boxes = plate.Parts.Select(p => p.BoundingBox).ToArray();
        var centers = boxes.Select(b => b.Center).ToArray();
        int[] lineStarts;
        var tolerance = 0.25 * boxes.Min(b => System.Math.Min(b.Length, b.Width));
        var grid = plate.Parts.Count >= CuttingGridOrder.MinimumParts
            && CuttingGridOrder.Lines(boxes, OpenNest.Geometry.Vector.Zero, CancellationToken.None) != null;
        if (grid)
        {
            var sameX = Enumerable.Range(1, centers.Length - 1).Count(i => System.Math.Abs(centers[i].X - centers[i - 1].X) < tolerance);
            var sameY = Enumerable.Range(1, centers.Length - 1).Count(i => System.Math.Abs(centers[i].Y - centers[i - 1].Y) < tolerance);
            var bins = CuttingGridOrder.Bins(centers.Select(c => sameX >= sameY ? c.X : c.Y).ToArray(), tolerance,
                CancellationToken.None) ?? new int[centers.Length];
            lineStarts = Enumerable.Range(0, centers.Length).Where(i => i == 0 || bins[i] != bins[i - 1]).ToArray();
        }
        else
            lineStarts = Enumerable.Range(0, centers.Length).ToArray();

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
        var interval = plate.Parts.Count > 1000 ? 10.0 : 1.0;
        var events = new SortedSet<(double Time, int Part)>();
        for (var t = interval; t <= end; t += interval)
            events.Add((t, -1));
        for (var part = 0; part < boxes.Length; part++)
            events.Add((simulation.PartStarts[part].TotalSeconds, part));
        var piercePoints = simulation.Steps.Where(step => step.Kind == CutSimulationStepKind.Pierce).ToArray();
        for (var pierce = 0; pierce < piercePoints.Length; pierce++)
            events.Add((piercePoints[pierce].StartTime.TotalSeconds, -2 - pierce));
        var pierces = new List<double>();
        var reach = nest.Units == Units.Millimeters ? 12.7 : 0.5;
        var isStart = lineStarts.ToHashSet();
        var starts = new List<double>();
        var every = new List<double>();
        foreach (var (time, part) in events)
        {
            heat.AdvanceTo(TimeSpan.FromSeconds(time));
            var temperatures = heat.Temperatures;
            if (part <= -2)
            {
                var at = piercePoints[-2 - part].Start;
                double sum = 0;
                var count = 0;
                var span = (int)System.Math.Ceiling(reach / heat.CellSize);
                var centerColumn = (int)((at.X - heat.OriginX) / heat.CellSize);
                var centerRow = (int)((at.Y - heat.OriginY) / heat.CellSize);
                for (var row = System.Math.Max(0, centerRow - span); row <= System.Math.Min(heat.Rows - 1, centerRow + span); row++)
                    for (var column = System.Math.Max(0, centerColumn - span); column <= System.Math.Min(heat.Columns - 1, centerColumn + span); column++)
                    {
                        var x = heat.OriginX + (column + 0.5) * heat.CellSize - at.X;
                        var y = heat.OriginY + (row + 0.5) * heat.CellSize - at.Y;
                        var index = row * heat.Columns + column;
                        if (x * x + y * y > reach * reach || heat.IsRemoved(index))
                            continue;
                        sum += temperatures[index];
                        count++;
                    }
                if (count > 0)
                    pierces.Add(sum / count);
                continue;
            }
            if (part >= 0)
            {
                var box = boxes[part];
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
                {
                    every.Add(sum / count);
                    if (isStart.Contains(part))
                        starts.Add(sum / count);
                }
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
        return values.Length == 0 ? (0, 0, starts, every, grid, pierces)
            : (values[(int)(0.95 * (values.Length - 1))], values[(int)(0.75 * (values.Length - 1))], starts, every, grid,
                pierces);
    }
}
