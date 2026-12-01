using System;
using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Support;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// Estimates how heat builds up and spreads in the sheet while a <see cref="CutSimulation"/>
    /// plays: a grid of cells over the plate, each holding its temperature rise above ambient in
    /// kelvin. Cutting and piercing add the absorbed power along the torch's path, heat conducts
    /// to neighboring cells of the same piece and is lost to the air from both faces and, given a
    /// <see cref="ThermalParameters.SupportBed"/>, into the slats or grid points under each cell.
    /// <para>
    /// The pieces change as contours close: a cutout's slug falls away with its heat, and a
    /// part's perimeter separates the part from the skeleton so no heat crosses the kerf. That is
    /// what traps heat in narrow skeleton webs. Edges are insulated. Values are relative
    /// estimates for comparing cut orders, not calibrated temperatures; see
    /// docs/plate-heat-map.md.
    /// </para>
    /// </summary>
    public sealed class PlateHeatSimulation
    {
        private const int Removed = -1;
        private const double ArcStepRadians = System.Math.PI / 18;
        private const int MaxCells = 400_000;
        private const int MaxSamplesPerStep = 10_000;

        // Cell updates for a whole run when the cell size is automatic: about a quarter second.
        private const double WorkBudget = 20_000_000;
        private const int MaxHalvings = 3;

        // Explicit diffusion is stable below a quarter on a square grid; the cap keeps timing
        // fine enough that playback shows heat arrive with the torch.
        private const double StabilityFactor = 0.2;
        private const double MaxStepSeconds = 1.0;

        private readonly List<Deposit> deposits = new();
        private readonly List<PieceEvent> events = new();
        private readonly int[] region;
        private float[] temperature;
        private float[] next;
        private readonly float[] peak;
        private readonly double diffusionRate;
        private readonly double lossRate;
        private readonly float[] contactFraction;
        private readonly double contactRate;
        private readonly float[] fullStepKeep;
        private readonly float[] partialStepKeep;
        private double partialStepSeconds = -1;
        private readonly double maxStep;
        private int depositCursor;
        private int eventCursor;
        private int nextRegion;
        private double time;

        public PlateHeatSimulation(Plate plate, CutSimulation simulation, ThermalParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(plate);
            ArgumentNullException.ThrowIfNull(simulation);
            ArgumentNullException.ThrowIfNull(parameters);
            if (!(parameters.Thickness > 0))
                throw new ArgumentOutOfRangeException(nameof(parameters), "The sheet thickness must be positive.");

            Simulation = simulation;
            Parameters = parameters;

            var bounds = plate.BoundingBox(includeParts: false);
            var cell = parameters.CellSize > 0
                ? parameters.CellSize
                : AutomaticCellSize(bounds, simulation.TotalTime.TotalSeconds, parameters);
            while (CellCount(bounds, cell) > MaxCells)
                cell *= 1.25;
            CellSize = cell;
            OriginX = bounds.X;
            OriginY = bounds.Y;
            Columns = System.Math.Max(1, (int)System.Math.Ceiling(bounds.Length / cell));
            Rows = System.Math.Max(1, (int)System.Math.Ceiling(bounds.Width / cell));

            var count = Columns * Rows;
            region = new int[count];
            temperature = new float[count];
            next = new float[count];
            peak = new float[count];

            var metersPerUnit = parameters.MetersPerUnit;
            var dx = cell * metersPerUnit;
            var thickness = parameters.Thickness * metersPerUnit;
            var material = parameters.Material;
            var volumetricHeat = material.Density * material.SpecificHeat;
            diffusionRate = material.Diffusivity / (dx * dx);
            lossRate = 2 * parameters.SurfaceCoefficient / (volumetricHeat * thickness);
            maxStep = System.Math.Min(MaxStepSeconds, StabilityFactor / diffusionRate);

            if (parameters.SupportBed != null && parameters.ContactCoefficient > 0)
            {
                contactFraction = ContactFractions(parameters.SupportBed, plate.Quadrant,
                    parameters.EffectiveGridContactSize);
                if (contactFraction != null)
                {
                    // Through the bottom face only.
                    contactRate = parameters.ContactCoefficient / (volumetricHeat * thickness);
                    fullStepKeep = ContactKeep(maxStep, new float[count]);
                    partialStepKeep = new float[count];
                }
            }

            BuildDeposits(parameters.AbsorbedPower / (volumetricHeat * thickness * dx * dx));
            BuildPieceEvents();
            Reset();
        }

        public CutSimulation Simulation { get; }
        public ThermalParameters Parameters { get; }

        public int Columns { get; }
        public int Rows { get; }

        /// <summary>Lower-left corner of cell (0, 0) in plate coordinates.</summary>
        public double OriginX { get; }
        public double OriginY { get; }

        /// <summary>
        /// Cell edge in the plate's units: the one asked for (larger on very large sheets), or one
        /// picked for the plate (<see cref="ThermalParameters.CellSize"/>).
        /// </summary>
        public double CellSize { get; }

        /// <summary>How far the model has run.</summary>
        public TimeSpan Time => TimeSpan.FromSeconds(time);

        /// <summary>Temperature rise of each cell now, row by row from the bottom; zero where material fell away.</summary>
        public ReadOnlySpan<float> Temperatures => temperature;

        /// <summary>The highest rise each cell has reached so far.</summary>
        public ReadOnlySpan<float> Peaks => peak;

        /// <summary>True when heat is also lost into the support bed (<see cref="ThermalParameters.SupportBed"/>).</summary>
        public bool UsesSupportBed => contactFraction != null;

        /// <summary>
        /// The share of each cell's area that rests on a slat or grid point, 0 to 1, row by row
        /// from the bottom; empty when <see cref="UsesSupportBed"/> is false.
        /// </summary>
        public ReadOnlySpan<float> SupportFractions => contactFraction;

        /// <summary>True for a cell whose material fell away as a slug.</summary>
        public bool IsRemoved(int index) => region[index] == Removed;

        /// <summary>The cell holding <paramref name="point"/>, or -1 off the grid.</summary>
        public int CellAt(Vector point)
        {
            var column = (int)System.Math.Floor((point.X - OriginX) / CellSize);
            var row = (int)System.Math.Floor((point.Y - OriginY) / CellSize);
            if (column < 0 || row < 0 || column >= Columns || row >= Rows)
                return -1;
            return row * Columns + column;
        }

        public Vector CellCenter(int index) =>
            new(OriginX + (index % Columns + 0.5) * CellSize, OriginY + (index / Columns + 0.5) * CellSize);

        /// <summary>Runs the model to <paramref name="target"/>, restarting first to go back in time.</summary>
        public void AdvanceTo(TimeSpan target)
        {
            var seconds = target.TotalSeconds;
            if (seconds < time)
                Reset();
            while (time < seconds)
                Step(System.Math.Min(maxStep, seconds - time));
        }

        /// <summary>Runs the whole cut, then <paramref name="cooling"/> more.</summary>
        public void RunToEnd(TimeSpan cooling = default) => AdvanceTo(Simulation.TotalTime + cooling);

        public void Reset()
        {
            Array.Clear(temperature);
            Array.Clear(peak);
            Array.Clear(region);
            depositCursor = 0;
            eventCursor = 0;
            nextRegion = 0;
            time = 0;
        }

        /// <summary>Index of the largest value, or -1 when every value is zero or less.</summary>
        public static int IndexOfMax(ReadOnlySpan<float> values)
        {
            var best = -1;
            var max = 0f;
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] > max)
                {
                    max = values[i];
                    best = i;
                }
            }
            return best;
        }

        // The finest cell, from the coarsest default halved down to the finest, whose whole run
        // (every cell, every time step) stays within the work budget. Halving the cell costs up
        // to sixteen times the work: four times the cells and, once diffusion limits the step,
        // four times the steps. Going back in time replays from the start, so the budget keeps a
        // replay to a fraction of a second; large sheets stay at the coarsest.
        internal static double AutomaticCellSize(Box bounds, double seconds, ThermalParameters parameters)
        {
            var coarsest = parameters.Units == Units.Millimeters ? 12 : 0.5;
            var cell = coarsest;
            for (var halvings = 0; halvings < MaxHalvings; halvings++)
            {
                var finer = cell / 2;
                if (RunWork(bounds, seconds, finer, parameters) > WorkBudget)
                    break;
                cell = finer;
            }
            return cell;
        }

        private static double RunWork(Box bounds, double seconds, double cell, ThermalParameters parameters)
        {
            var dx = cell * parameters.MetersPerUnit;
            var step = System.Math.Min(MaxStepSeconds, StabilityFactor * dx * dx / parameters.Material.Diffusivity);
            return CellCount(bounds, cell) * System.Math.Ceiling(System.Math.Max(seconds, step) / step);
        }

        private static long CellCount(Box bounds, double cell) =>
            (long)System.Math.Max(1, System.Math.Ceiling(bounds.Length / cell))
            * (long)System.Math.Max(1, System.Math.Ceiling(bounds.Width / cell));

        private void Step(double seconds)
        {
            var end = time + seconds;
            while (depositCursor < deposits.Count && deposits[depositCursor].Time <= end)
            {
                var deposit = deposits[depositCursor++];
                if (region[deposit.Cell] != Removed)
                    temperature[deposit.Cell] += deposit.Rise;
            }
            while (eventCursor < events.Count && events[eventCursor].Time <= end)
                Apply(events[eventCursor++]);

            Diffuse(seconds);
            time = end;
        }

        private void Diffuse(double seconds)
        {
            var share = (float)(diffusionRate * seconds);
            var keep = (float)System.Math.Exp(-lossRate * seconds);
            var cellKeep = contactFraction == null ? null
                : seconds == maxStep ? fullStepKeep
                : PartialStepKeep(seconds);
            var columns = Columns;
            var current = temperature;
            for (var row = 0; row < Rows; row++)
            {
                var rowStart = row * columns;
                for (var column = 0; column < columns; column++)
                {
                    var i = rowStart + column;
                    var piece = region[i];
                    if (piece == Removed)
                    {
                        next[i] = 0;
                        continue;
                    }

                    var t = current[i];
                    var flow = 0f;
                    if (column > 0 && region[i - 1] == piece)
                        flow += current[i - 1] - t;
                    if (column < columns - 1 && region[i + 1] == piece)
                        flow += current[i + 1] - t;
                    if (row > 0 && region[i - columns] == piece)
                        flow += current[i - columns] - t;
                    if (row < Rows - 1 && region[i + columns] == piece)
                        flow += current[i + columns] - t;

                    var value = (t + share * flow) * (cellKeep == null ? keep : cellKeep[i]);
                    next[i] = value;
                    if (value > peak[i])
                        peak[i] = value;
                }
            }
            (temperature, next) = (next, temperature);
        }

        // Each cell's decay over one step: the air from both faces plus the bed under it. An
        // exponential factor stays stable however strong the contact. Most steps are full
        // length; playback ends each frame on a shorter one, kept until its length changes.
        private float[] PartialStepKeep(double seconds)
        {
            if (seconds != partialStepSeconds)
            {
                ContactKeep(seconds, partialStepKeep);
                partialStepSeconds = seconds;
            }
            return partialStepKeep;
        }

        private float[] ContactKeep(double seconds, float[] keep)
        {
            for (var i = 0; i < keep.Length; i++)
                keep[i] = (float)System.Math.Exp(-(lossRate + contactRate * contactFraction[i]) * seconds);
            return keep;
        }

        // The share of every cell over the bed: the overlap of each slat's top, or each grid
        // point's square pad, with the cell, so slats narrower or wider than a cell both count.
        // Null for a bed this model does not know.
        private float[] ContactFractions(SupportBed bed, int quadrant, double padSize)
        {
            var area = new double[Columns * Rows];
            var extent = new Box(OriginX, OriginY, Columns * CellSize, Rows * CellSize);
            switch (bed)
            {
                case SupportSlats slats:
                    foreach (var slat in slats.SlatsIn(extent, quadrant, int.MaxValue))
                        AddOverlap(area, slat.Left, slat.Bottom, slat.Right, slat.Top, 0, Rows - 1);
                    break;
                case SupportGrid grid:
                    // One row of cells at a time, so a fine grid on a large sheet never lists
                    // every point at once.
                    var half = padSize / 2;
                    for (var row = 0; row < Rows; row++)
                    {
                        var strip = new Box(extent.Left - half, OriginY + row * CellSize - half,
                            extent.Length + padSize, CellSize + padSize);
                        foreach (var point in grid.PointsIn(strip, quadrant, int.MaxValue))
                            AddOverlap(area, point.X - half, point.Y - half, point.X + half, point.Y + half, row, row);
                    }
                    break;
                default:
                    return null;
            }

            var cellArea = CellSize * CellSize;
            var fractions = new float[area.Length];
            for (var i = 0; i < area.Length; i++)
                fractions[i] = (float)System.Math.Min(1, area[i] / cellArea);
            return fractions;
        }

        // Adds the area of the rectangle over each cell in rows firstRow to lastRow.
        private void AddOverlap(double[] area, double left, double bottom, double right, double top,
            int firstRow, int lastRow)
        {
            if (!(right > left) || !(top > bottom))
                return;
            var columnStart = System.Math.Max(0, (int)System.Math.Floor((left - OriginX) / CellSize));
            var columnEnd = System.Math.Min(Columns - 1, (int)System.Math.Floor((right - OriginX) / CellSize));
            var rowStart = System.Math.Max(firstRow, (int)System.Math.Floor((bottom - OriginY) / CellSize));
            var rowEnd = System.Math.Min(lastRow, (int)System.Math.Floor((top - OriginY) / CellSize));
            for (var row = rowStart; row <= rowEnd; row++)
            {
                var cellBottom = OriginY + row * CellSize;
                var height = System.Math.Min(top, cellBottom + CellSize) - System.Math.Max(bottom, cellBottom);
                if (height <= 0)
                    continue;
                for (var column = columnStart; column <= columnEnd; column++)
                {
                    var cellLeft = OriginX + column * CellSize;
                    var width = System.Math.Min(right, cellLeft + CellSize) - System.Math.Max(left, cellLeft);
                    if (width > 0)
                        area[row * Columns + column] += width * height;
                }
            }
        }

        private void Apply(PieceEvent piece)
        {
            // Only skeleton cells change: a part cut free earlier (one nested in this cutout)
            // stays its own piece.
            if (piece.IsCutout)
            {
                foreach (var cell in piece.Cells)
                {
                    if (region[cell] == 0)
                    {
                        region[cell] = Removed;
                        temperature[cell] = 0;
                    }
                }
                return;
            }

            var id = ++nextRegion;
            foreach (var cell in piece.Cells)
            {
                if (region[cell] == 0)
                    region[cell] = id;
            }
        }

        // Heat goes in where the torch is, in proportion to the time it spends there.
        private void BuildDeposits(double risePerSecond)
        {
            var spacing = CellSize / 2;
            foreach (var step in Simulation.Steps)
            {
                var seconds = step.Duration.TotalSeconds;
                if (seconds <= 0)
                    continue;
                var start = step.StartTime.TotalSeconds;

                if (step.Kind == CutSimulationStepKind.Pierce)
                {
                    AddDeposit(start + seconds / 2, step.Start, risePerSecond * seconds);
                    continue;
                }
                if (step.Kind != CutSimulationStepKind.Cut)
                    continue;

                var samples = (int)System.Math.Clamp(System.Math.Ceiling(step.Length / spacing), 1, MaxSamplesPerStep);
                var rise = risePerSecond * seconds / samples;
                for (var k = 0; k < samples; k++)
                {
                    var fraction = (k + 0.5) / samples;
                    var position = step.PointAt(step.ProgressAt(TimeSpan.FromSeconds(seconds * fraction)));
                    AddDeposit(start + seconds * fraction, position, rise);
                }
            }
            deposits.Sort((a, b) => a.Time.CompareTo(b.Time));
        }

        private void AddDeposit(double at, Vector point, double rise)
        {
            var cell = CellAt(point);
            if (cell >= 0)
                deposits.Add(new Deposit(at, cell, (float)rise));
        }

        // Each closed contour changes the pieces when it finishes: a cutout drops its slug, an
        // outside contour (a part's perimeter) cuts the part free of the skeleton.
        private void BuildPieceEvents()
        {
            var steps = Simulation.Steps;
            var i = 0;
            while (i < steps.Count)
            {
                var contour = steps[i].ContourIndex;
                if (contour < 0)
                {
                    i++;
                    continue;
                }

                var points = new List<Vector>();
                var isCutout = false;
                var end = TimeSpan.Zero;
                for (; i < steps.Count && steps[i].ContourIndex == contour; i++)
                {
                    var step = steps[i];
                    end = step.EndTime;
                    if (step.Kind != CutSimulationStepKind.Cut
                        || step.Layer is not (LayerType.Cut or LayerType.Display))
                        continue;
                    isCutout |= step.IsHole;
                    AddPoints(points, step);
                }

                if (points.Count < 3 || points[0].DistanceTo(points[^1]) > CellSize / 2)
                    continue;
                var cells = CellsInside(points);
                if (cells.Length > 0)
                    events.Add(new PieceEvent(end.TotalSeconds, cells, isCutout));
            }
            events.Sort((a, b) => a.Time.CompareTo(b.Time));
        }

        private static void AddPoints(List<Vector> points, CutSimulationStep step)
        {
            if (points.Count == 0)
                points.Add(step.Start);
            if (!step.IsArc)
            {
                points.Add(step.End);
                return;
            }
            var segments = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Abs(step.Sweep) / ArcStepRadians));
            for (var k = 1; k <= segments; k++)
                points.Add(step.PointAt((double)k / segments));
        }

        private int[] CellsInside(List<Vector> polygon)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var p in polygon)
            {
                minX = System.Math.Min(minX, p.X);
                minY = System.Math.Min(minY, p.Y);
                maxX = System.Math.Max(maxX, p.X);
                maxY = System.Math.Max(maxY, p.Y);
            }

            var firstColumn = System.Math.Max(0, (int)System.Math.Floor((minX - OriginX) / CellSize));
            var lastColumn = System.Math.Min(Columns - 1, (int)System.Math.Floor((maxX - OriginX) / CellSize));
            var firstRow = System.Math.Max(0, (int)System.Math.Floor((minY - OriginY) / CellSize));
            var lastRow = System.Math.Min(Rows - 1, (int)System.Math.Floor((maxY - OriginY) / CellSize));

            var cells = new List<int>();
            for (var row = firstRow; row <= lastRow; row++)
            {
                for (var column = firstColumn; column <= lastColumn; column++)
                {
                    var index = row * Columns + column;
                    if (Contains(polygon, CellCenter(index)))
                        cells.Add(index);
                }
            }
            return cells.ToArray();
        }

        // Even-odd ray test; the polygon need not repeat its first point.
        private static bool Contains(List<Vector> polygon, Vector point)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.Y > point.Y) != (b.Y > point.Y)
                    && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        private readonly record struct Deposit(double Time, int Cell, float Rise);

        private sealed record PieceEvent(double Time, int[] Cells, bool IsCutout);
    }
}
