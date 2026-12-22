using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using OpenNest.Geometry;
using OpenNest.Support;
using FloatVector = System.Numerics.Vector<float>;
using Simd = System.Numerics.Vector;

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
    /// <para>
    /// While the torch cuts, steps are short enough to follow it, but only the cells around the
    /// torch take them; the rest of the plate takes one step as long as diffusion allows.
    /// The state at a time depends on that time alone, whatever was played or sought before.
    /// Use one thread at a time.
    /// </para>
    /// </summary>
    public sealed class PlateHeatSimulation
    {
        private const int Removed = HeatPieces.Removed;
        private const int MaxCells = 700_000;
        private const int MaxSamplesPerStep = 10_000;

        // Cell updates for a whole run, counting diffusion-limited steps, when the cell size is
        // automatic. The first halving may take a few seconds for the longest cuts, so a full
        // sheet gets quarter-inch cells for cuts of several hours. Finer cells have to be quick:
        // on a full sheet their hot lines are too thin to see and stretch the color scale.
        private const double WorkBudget = 4_000_000_000;
        private const double FinerWorkBudget = 60_000_000;

        private const int MaxHalvings = 3;

        // Explicit diffusion is stable below a quarter on a square grid; the cap keeps timing
        // fine enough that playback shows heat arrive with the torch.
        private const double StabilityFactor = 0.2;
        private const double MaxStepSeconds = 1.0;

        // A step adds all its heat at once, so one in which the torch crosses several cells
        // lays it down in lumps that show as stripes along a straight cut. A step while cutting
        // is therefore no longer than the torch takes to cross this many cells, though never
        // shortened below the floor (a very high feed over fine cells). Cells this fine need half
        // that where the diffusion step alone would let a slow torch cross a whole cell.
        private const double MaxTravelCells = 1.0;
        private const double FineTravelCells = 0.5;
        private const double FineCellMeters = 0.004;
        private const double MinStepSeconds = 0.005;

        // Only the cells around the torch take those short steps: those within this many cells
        // of where it put heat during the steps and the slot before them. The slot before keeps
        // the cells beside a fresh cut on short steps until their own peak has passed. Heat
        // moves a cell in about a slot, so the cells past the margin change too slowly to need
        // more than the one long step the rest of the plate takes.
        private const int WindowMargin = 4;

        // Decay factors for long steps of odd lengths (a slot cut where a piece changes) are
        // kept up to this much memory.
        private const long IntervalKeepBytes = 32L << 20;

        // Samples of the torch's path per cell; fewer leave some cells with more than others.
        private const int SamplesPerCell = 4;

        // A pierce puts all its heat in one spot, so it goes in at least this many times a slot:
        // a step ending inside the pierce holds the heat of its own time and no large lump.
        private const int PierceSamplesPerSlot = 16;

        // Checkpoints come every this many cell updates of a run (about a millisecond), so going
        // back costs at most that much stepping, and share at most this much memory (temperature
        // and peak per cell); a long run on a large grid spaces them further apart.
        private const double CheckpointWork = 500_000;
        private const long CheckpointBytes = 128L << 20;

        // A cancellable run looks for a request before its first step and this often after.
        private const int CancelCheckSteps = 64;

        // Going forward, a checkpoint this many steps past the current time beats stepping there.
        private const int SkipAheadSteps = 8;

        // A rise below this is set to zero. The front of the spreading heat passes through
        // subnormal floats, which cost the processor about a hundred times a normal operation;
        // dropping them changes no cell above about 1e-18 K.
        internal const float Negligible = 1e-30f;

        // Grids this large split each step's cells across processors.
        private const int ParallelCells = 65_536;

        private readonly List<(double Time, HeatSample Sample)> deposits = new();
        private readonly List<PieceEvent> events = new();
        private readonly int[] cellsOffSheet;
        // The straight run from the start. It only moves by whole intervals, each the same for
        // every run, so it never depends on the times asked for.
        private readonly HeatState run;
        // The state at a time inside the run's next interval, worked out from the run.
        private HeatState partial;
        private HeatPieces partialPieces;
        // The one the properties read: run or partial.
        private HeatState shown;
        private readonly int cellCount;
        private readonly double diffusionRate;
        private readonly double lossRate;
        private readonly float[] contactFraction;
        // The distinct contact fractions (a bed repeats a few), and which one each cell has.
        private readonly float[] contactValues;
        private readonly int[] contactValueOf;
        private readonly double contactRate;
        // Each cell's decay for a scheduled step, by the count its slot is split into.
        private readonly Dictionary<int, float[]> splitKeeps = new();
        private readonly float[] partialStepKeep;
        private double partialStepSeconds = -1;
        // Each cell's decay for a long step over some of a slot's steps, by split and count.
        private readonly Dictionary<(int Split, int Count), float[]> intervalKeeps = new();
        private readonly bool windowed;
        // The window: the cells that take short steps, as runs along rows. Its cells and the
        // ones touching them are copied twice (a short step reads one copy and writes the
        // other), and its peaks kept from before the long step; all laid out as the grid is.
        private readonly List<(int Start, int Length)> windowRuns = new();
        private float[] windowCurrent;
        private float[] windowNext;
        private float[] windowPeak;
        private byte[] windowCells;
        private readonly double maxStep;
        private readonly HeatStepSchedule schedule;
        private readonly List<Checkpoint> checkpoints = new();
        private readonly int checkpointInterval;
        private readonly int maxCheckpoints;
        private int straightSteps;

        public PlateHeatSimulation(Plate plate, CutSimulation simulation, ThermalParameters parameters)
            : this(new HeatSheet(plate, (parameters ?? throw new ArgumentNullException(nameof(parameters))).Units),
                simulation, parameters)
        {
        }

        /// <param name="sheet">The plate the timeline was built from, read in the parameters' units.</param>
        public PlateHeatSimulation(HeatSheet sheet, CutSimulation simulation, ThermalParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(sheet);
            ArgumentNullException.ThrowIfNull(simulation);
            ArgumentNullException.ThrowIfNull(parameters);
            if (!(parameters.Thickness > 0))
                throw new ArgumentOutOfRangeException(nameof(parameters), "The sheet thickness must be positive.");

            Simulation = simulation;
            Parameters = parameters;

            var bounds = sheet.Bounds;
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
            cellCount = count;

            var metersPerUnit = parameters.MetersPerUnit;
            var dx = cell * metersPerUnit;
            var thickness = parameters.Thickness * metersPerUnit;
            var material = parameters.Material;
            var volumetricHeat = material.Density * material.SpecificHeat;
            diffusionRate = material.Diffusivity / (dx * dx);
            lossRate = 2 * parameters.SurfaceCoefficient / (volumetricHeat * thickness);
            maxStep = System.Math.Min(MaxStepSeconds, StabilityFactor / diffusionRate);
            schedule = new HeatStepSchedule(simulation, maxStep, cell,
                dx < FineCellMeters ? FineTravelCells : MaxTravelCells, MinStepSeconds);

            if (parameters.SupportBed != null && parameters.ContactCoefficient > 0)
            {
                contactFraction = ContactFractions(parameters.SupportBed, sheet.Quadrant,
                    parameters.EffectiveGridContactSize);
                if (contactFraction != null)
                {
                    // Through the bottom face only.
                    contactRate = parameters.ContactCoefficient / (volumetricHeat * thickness);
                    partialStepKeep = new float[count];
                    (contactValues, contactValueOf) = Distinct(contactFraction);
                }
            }

            maxCheckpoints = (int)System.Math.Max(1, CheckpointBytes / (8L * count));
            var runSteps = (double)schedule.StepCount;
            checkpointInterval = (int)System.Math.Clamp(System.Math.Max(
                System.Math.Ceiling(CheckpointWork / count), System.Math.Ceiling(runSteps / maxCheckpoints)),
                1, int.MaxValue);

            BuildDeposits(parameters.AbsorbedPower / (volumetricHeat * thickness * dx * dx));
            BuildPieceEvents(sheet);
            windowed = !parameters.WholePlateSteps;
            cellsOffSheet = CellsOffSheet(sheet);
            run = new HeatState(count, new HeatPieces(events, Columns, Rows, cellsOffSheet));
            shown = run;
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
        public TimeSpan Time => TimeSpan.FromSeconds(shown.Time);

        /// <summary>Temperature rise of each cell now, row by row from the bottom; zero where there is no metal.</summary>
        public ReadOnlySpan<float> Temperatures => shown.Temperature;

        /// <summary>The highest rise each cell has reached so far.</summary>
        public ReadOnlySpan<float> Peaks => shown.Peak;

        /// <summary>True when heat is also lost into the support bed (<see cref="ThermalParameters.SupportBed"/>).</summary>
        public bool UsesSupportBed => contactFraction != null;

        /// <summary>
        /// The share of each cell's area that rests on a slat or grid point, 0 to 1, row by row
        /// from the bottom; empty when <see cref="UsesSupportBed"/> is false.
        /// </summary>
        public ReadOnlySpan<float> SupportFractions => contactFraction;

        /// <summary>
        /// True for a cell with no metal: it fell away as a slug, or the sheet's
        /// <see cref="Plate.Outline"/> never had any there.
        /// </summary>
        public bool IsRemoved(int index) => shown.Pieces[index] == Removed;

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

        /// <summary>
        /// Runs the model to <paramref name="target"/>. The state is exactly that of a new model
        /// run straight there. Going back in time, or far ahead, resumes from the latest
        /// checkpoint the straight run passed. A cancelled run stops between two steps.
        /// </summary>
        public void AdvanceTo(TimeSpan target, CancellationToken cancellationToken = default)
        {
            var seconds = System.Math.Max(0, target.TotalSeconds);
            if (seconds == shown.Time)
                return;
            cancellationToken.ThrowIfCancellationRequested();

            Resume(seconds);
            shown = run;
            RunIntervals(seconds, cancellationToken);
            if (run.Time < seconds)
                ShowInsideInterval(seconds);
        }

        // Puts the straight run at or before a time, near it when a checkpoint allows.
        private void Resume(double seconds)
        {
            var checkpoint = CheckpointBefore(seconds);
            if (seconds < run.Time)
            {
                if (checkpoint == null)
                    Reset();
                else
                    Restore(checkpoint);
            }
            else if (checkpoint != null && checkpoint.Time - run.Time > SkipAheadSteps * maxStep)
            {
                Restore(checkpoint);
            }
        }

        // Takes the straight run through every interval that ends by a time.
        private void RunIntervals(double seconds, CancellationToken cancellationToken)
        {
            var interval = NextInterval();
            for (var taken = 1; interval.End <= seconds; taken++)
            {
                if (taken % CancelCheckSteps == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                Take(run, interval);
                straightSteps += interval.Count;
                Record();
                interval = NextInterval();
            }
        }

        // Works out the state at a time inside the run's next interval on a copy: the interval's
        // whole steps up to the time, then one step cut short. The pieces are copied only when
        // one changes on the way.
        private void ShowInsideInterval(double seconds)
        {
            partial ??= new HeatState(cellCount, run.Pieces);
            partial.CopyFrom(run);
            if (run.Pieces.ChangesBy(seconds))
            {
                partialPieces ??= new HeatPieces(events, Columns, Rows, cellsOffSheet);
                partialPieces.CopyFrom(run.Pieces);
                partial.Pieces = partialPieces;
            }

            var interval = NextInterval();
            var count = StepsBy(interval, seconds);
            if (count > 0)
                Take(partial, IntervalOf(interval.Slot, interval.Index, interval.Split, count));
            if (partial.Time < seconds)
                Step(partial, seconds - partial.Time, seconds, split: 0);
            shown = partial;
        }

        private int StepsBy(Interval interval, double seconds)
        {
            var count = 0;
            while (count < interval.Count && schedule.End(interval.Slot, interval.Index + count, interval.Split) <= seconds)
                count++;
            return count;
        }

        // A whole scheduled step has exactly the nominal length, whatever the rounding of its
        // ends, so every run through it computes the same.
        private void Take(HeatState state, Interval interval)
        {
            if (interval.Count > 1)
                StepInterval(state, interval);
            else
                Step(state, maxStep / interval.Split, interval.End, interval.Split);
        }

        /// <summary>Runs the whole cut, then <paramref name="cooling"/> more.</summary>
        public void RunToEnd(TimeSpan cooling = default, CancellationToken cancellationToken = default) =>
            AdvanceTo(Simulation.TotalTime + cooling, cancellationToken);

        public void Reset()
        {
            run.Clear();
            shown = run;
            straightSteps = 0;
        }

        /// <summary>
        /// The cell with the largest of <paramref name="values"/> (<see cref="Temperatures"/> or
        /// <see cref="Peaks"/>) whose material is still there, or -1 when none is above zero.
        /// </summary>
        public int HottestCell(ReadOnlySpan<float> values)
        {
            var hottest = -1;
            var max = 0f;
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] > max && !IsRemoved(i))
                {
                    max = values[i];
                    hottest = i;
                }
            }
            return hottest;
        }

        // The finest cell, from the coarsest default halved down to the finest, whose whole run
        // (every cell, every diffusion-limited step) stays within its work budget. Halving the cell
        // costs up to sixteen times the work: four times the cells and, once diffusion limits the
        // step, four times the steps. The budget keeps the first run, which also sets the color
        // scale, short (going back resumes from a checkpoint). The torch travel limit is left out
        // so that feed does not change the picture's resolution.
        internal static double AutomaticCellSize(Box bounds, double seconds, ThermalParameters parameters)
        {
            var coarsest = parameters.Units == Units.Millimeters ? 12 : 0.5;
            var cell = coarsest;
            for (var halvings = 0; halvings < MaxHalvings; halvings++)
            {
                var finer = cell / 2;
                var budget = halvings == 0 ? WorkBudget : FinerWorkBudget;
                // Twelve millimeter halves to 3 mm, a little under an eighth inch.
                if (CellCount(bounds, finer) > MaxCells || RunWork(bounds, seconds, finer, parameters) > budget)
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

        // The straight run's next interval: the whole steps up to the end of the slot or the step
        // before one in which a piece changes, or a single step without the window.
        private Interval NextInterval()
        {
            var (slot, index, split) = schedule.StepAfter(run.Time);
            var count = 1;
            if (windowed && split > 1)
            {
                var change = run.Pieces.NextChangeAfter(schedule.End(slot, index, split));
                while (index + count <= split && schedule.End(slot, index + count, split) < change)
                    count++;
            }
            return IntervalOf(slot, index, split, count);
        }

        private Interval IntervalOf(long slot, int index, int split, int count) =>
            new(slot, index, split, count, schedule.End(slot, index + count - 1, split));

        // Several whole steps of one slot at once. The window around the torch takes them one
        // by one, as Step would, with the cells next to it held where they started; every
        // other cell takes a single step of their combined length. Pieces change only in the
        // first step (NextInterval), so the links hold throughout.
        private void StepInterval(HeatState state, Interval interval)
        {
            var (slot, index, split, count, lastEnd) = interval;
            var start = state.Time;
            var firstEnd = schedule.End(slot, index, split);
            var from = state.DepositCursor;
            AddUntil(state, firstEnd, state.Temperature);
            state.Pieces.ApplyUntil(firstEnd, state.Temperature);

            var to = state.DepositCursor;
            while (to < deposits.Count && deposits[to].Time <= lastEnd)
                to++;

            var seconds = count == split ? maxStep : maxStep * count / split;
            var share = (float)(diffusionRate * seconds);
            var keep = (float)System.Math.Exp(-lossRate * seconds);
            // The run takes the same few lengths over and over; a playback frame, any.
            var cellKeep = contactFraction == null ? null
                : state == run ? IntervalKeep(split, count, seconds)
                : PartialStepKeep(seconds);
            if (to == from)
            {
                // No heat from the torch in these steps, so one long step everywhere, the cells
                // beside the last cut included.
                Diffuse(state, share, keep, cellKeep);
                state.Time = lastEnd;
                return;
            }

            FindWindow(start, from, to);
            CopyWindow(state);

            // The long step would also raise the window's peaks, from values the short steps
            // replace.
            Diffuse(state, share, keep, cellKeep);
            foreach (var (first, length) in windowRuns)
                Array.Copy(windowPeak, first, state.Peak, first, length);

            var stepSeconds = maxStep / split;
            var stepShare = (float)(diffusionRate * stepSeconds);
            var stepKeep = (float)System.Math.Exp(-lossRate * stepSeconds);
            var stepCellKeep = contactFraction == null ? null : SplitKeep(split);
            for (var k = 0; k < count; k++)
            {
                if (k > 0)
                    AddUntil(state, schedule.End(slot, index + k, split), windowCurrent);
                foreach (var (first, length) in windowRuns)
                    DiffuseCells(state, windowCurrent, windowNext, first, first + length, stepShare, stepKeep, stepCellKeep);
                (windowCurrent, windowNext) = (windowNext, windowCurrent);
            }
            foreach (var (first, length) in windowRuns)
                Array.Copy(windowCurrent, first, state.Temperature, first, length);
            state.Time = lastEnd;
        }

        // Lists the window's cells in windowRuns: every cell within the margin of a cell that
        // samples from to to, or those of the slot before the interval, put heat in.
        private void FindWindow(double start, int from, int to)
        {
            windowCells ??= new byte[cellCount];
            var first = from;
            while (first > 0 && deposits[first - 1].Time > start - maxStep)
                first--;

            int firstRow = int.MaxValue, lastRow = -1, firstColumn = int.MaxValue, lastColumn = -1;
            var previous = -1;
            for (var i = first; i < to; i++)
            {
                var sample = deposits[i].Sample;
                var corner = sample.Lower * Columns + sample.Left;
                if (corner == previous)
                    continue;
                previous = corner;

                var left = System.Math.Max(0, sample.Left - WindowMargin);
                var right = System.Math.Min(Columns - 1, sample.Left + 1 + WindowMargin);
                var lower = System.Math.Max(0, sample.Lower - WindowMargin);
                var upper = System.Math.Min(Rows - 1, sample.Lower + 1 + WindowMargin);
                for (var row = lower; row <= upper; row++)
                    windowCells.AsSpan(row * Columns + left, right - left + 1).Fill(1);
                firstRow = System.Math.Min(firstRow, lower);
                lastRow = System.Math.Max(lastRow, upper);
                firstColumn = System.Math.Min(firstColumn, left);
                lastColumn = System.Math.Max(lastColumn, right);
            }

            windowRuns.Clear();
            for (var row = firstRow; row <= lastRow; row++)
            {
                var cells = windowCells.AsSpan(row * Columns + firstColumn, lastColumn - firstColumn + 1);
                var at = 0;
                while (at < cells.Length)
                {
                    var skip = cells[at..].IndexOf((byte)1);
                    if (skip < 0)
                        break;
                    at += skip;
                    var length = cells[at..].IndexOf((byte)0);
                    if (length < 0)
                        length = cells.Length - at;
                    windowRuns.Add((row * Columns + firstColumn + at, length));
                    at += length;
                }
                cells.Clear();
            }
        }

        // Copies the window's cells, and the cells touching them, which keep these values while
        // it steps.
        private void CopyWindow(HeatState state)
        {
            windowCurrent ??= new float[cellCount];
            windowNext ??= new float[cellCount];
            windowPeak ??= new float[cellCount];
            var temperature = state.Temperature;
            foreach (var (first, length) in windowRuns)
            {
                Array.Copy(state.Peak, first, windowPeak, first, length);
                var column = first % Columns;
                var left = column > 0 ? first - 1 : first;
                var cells = length + (column > 0 ? 1 : 0) + (column + length < Columns ? 1 : 0);
                for (var at = left - Columns; at <= left + Columns; at += Columns)
                {
                    if (at < 0 || at >= cellCount)
                        continue;
                    Array.Copy(temperature, at, windowCurrent, at, cells);
                    Array.Copy(temperature, at, windowNext, at, cells);
                }
            }
        }

        // split names the scheduled step length, or is zero for a step cut short.
        private void Step(HeatState state, double seconds, double end, int split)
        {
            AddUntil(state, end, state.Temperature);
            state.Pieces.ApplyUntil(end, state.Temperature);

            var share = (float)(diffusionRate * seconds);
            var keep = (float)System.Math.Exp(-lossRate * seconds);
            var cellKeep = contactFraction == null ? null
                : split > 0 ? SplitKeep(split)
                : PartialStepKeep(seconds);
            Diffuse(state, share, keep, cellKeep);
            state.Time = end;
        }

        // Puts in the heat up to a time. It goes into target: the state's cells, or the window's
        // copy of them.
        private void AddUntil(HeatState state, double end, float[] target)
        {
            var cursor = state.DepositCursor;
            for (; cursor < deposits.Count && deposits[cursor].Time <= end; cursor++)
                Add(state.Pieces, deposits[cursor].Sample, target);
            state.DepositCursor = cursor;
        }

        // Shares a sample between the four cells whose centers surround the torch, by how close
        // it is to each, so heat moves smoothly across the grid with the torch. Only cells of
        // the piece under the torch take a share, which keeps heat from crossing a kerf.
        private void Add(HeatPieces pieces, HeatSample deposit, float[] target)
        {
            var piece = pieces[deposit.Cell];
            if (piece == Removed)
                return;

            var left = deposit.Left;
            var right = System.Math.Min(left + 1, Columns - 1);
            var lower = deposit.Lower * Columns;
            var upper = System.Math.Min(deposit.Lower + 1, Rows - 1) * Columns;
            var lowerLeft = Share(pieces, lower + left, piece, (1 - deposit.X) * (1 - deposit.Y));
            var lowerRight = Share(pieces, lower + right, piece, deposit.X * (1 - deposit.Y));
            var upperLeft = Share(pieces, upper + left, piece, (1 - deposit.X) * deposit.Y);
            var upperRight = Share(pieces, upper + right, piece, deposit.X * deposit.Y);

            // The cell under the torch always has a share, so the total is never zero.
            var rise = deposit.Rise / (lowerLeft + lowerRight + upperLeft + upperRight);
            target[lower + left] += rise * lowerLeft;
            target[lower + right] += rise * lowerRight;
            target[upper + left] += rise * upperLeft;
            target[upper + right] += rise * upperRight;
        }

        private static float Share(HeatPieces pieces, int cell, int piece, float weight) =>
            pieces[cell] == piece ? weight : 0f;

        // One explicit step: each cell takes share times the difference to each neighbor of its
        // own piece, then decays. A link weight is 1 between cells of one piece and 0 otherwise
        // (and for every link of a removed cell, which holds no heat), so the sum runs without
        // branches. A missing link adds a zero, leaving the sum exactly as if it were skipped,
        // which keeps the results bit for bit those of the cell-by-cell form.
        private void Diffuse(HeatState state, float share, float keep, float[] cellKeep)
        {
            // Vectors cover the rows with a neighbor above and below; the first and last rows,
            // and any remainder, go cell by cell.
            var count = cellCount;
            var width = FloatVector.Count;
            var first = Rows > 2 ? Columns : count;
            var vectors = Rows > 2 ? (count - 2 * Columns) / width : 0;
            var last = first + vectors * width;

            DiffuseCells(state, state.Temperature, state.Next, 0, System.Math.Min(first, count), share, keep, cellKeep);
            if (vectors > 0)
            {
                var chunks = count >= ParallelCells ? System.Math.Min(Environment.ProcessorCount, vectors) : 1;
                if (chunks <= 1)
                {
                    DiffuseVectors(state, first, last, share, keep, cellKeep);
                }
                else
                {
                    var perChunk = (vectors + chunks - 1) / chunks;
                    Parallel.For(0, chunks, chunk =>
                    {
                        var start = first + chunk * perChunk * width;
                        var end = System.Math.Min(last, start + perChunk * width);
                        if (start < end)
                            DiffuseVectors(state, start, end, share, keep, cellKeep);
                    });
                }
            }
            DiffuseCells(state, state.Temperature, state.Next, last, count, share, keep, cellKeep);
            state.SwapBuffers();
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void DiffuseCells(HeatState state, float[] current, float[] result, int start, int end,
            float share, float keep, float[] cellKeep)
        {
            var columns = Columns;
            var count = current.Length;
            var peak = state.Peak;
            var leftLink = state.Pieces.LeftLink;
            var rightLink = state.Pieces.RightLink;
            var belowLink = state.Pieces.BelowLink;
            var aboveLink = state.Pieces.AboveLink;
            for (var i = start; i < end; i++)
            {
                var t = current[i];
                var left = i > 0 ? current[i - 1] : 0f;
                var right = i + 1 < count ? current[i + 1] : 0f;
                var below = i >= columns ? current[i - columns] : 0f;
                var above = i + columns < count ? current[i + columns] : 0f;
                var flow = leftLink[i] * (left - t) + rightLink[i] * (right - t)
                    + belowLink[i] * (below - t) + aboveLink[i] * (above - t);
                var value = (t + share * flow) * (cellKeep == null ? keep : cellKeep[i]);
                if (value < Negligible)
                    value = 0;
                result[i] = value;
                if (value > peak[i])
                    peak[i] = value;
            }
        }

        // The same sum as DiffuseCells, a vector of cells at a time; every neighbor index is
        // inside the grid because the range skips the first and last rows.
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void DiffuseVectors(HeatState state, int start, int end, float share, float keep, float[] cellKeep)
        {
            var width = FloatVector.Count;
            var columns = (nuint)Columns;
            ref var current = ref MemoryMarshal.GetArrayDataReference(state.Temperature);
            ref var result = ref MemoryMarshal.GetArrayDataReference(state.Next);
            ref var high = ref MemoryMarshal.GetArrayDataReference(state.Peak);
            ref var leftWeight = ref MemoryMarshal.GetArrayDataReference(state.Pieces.LeftLink);
            ref var rightWeight = ref MemoryMarshal.GetArrayDataReference(state.Pieces.RightLink);
            ref var belowWeight = ref MemoryMarshal.GetArrayDataReference(state.Pieces.BelowLink);
            ref var aboveWeight = ref MemoryMarshal.GetArrayDataReference(state.Pieces.AboveLink);
            ref var decay = ref cellKeep == null ? ref Unsafe.NullRef<float>() : ref MemoryMarshal.GetArrayDataReference(cellKeep);
            var shares = new FloatVector(share);
            var keeps = new FloatVector(keep);
            var negligible = new FloatVector(Negligible);

            for (var index = start; index < end; index += width)
            {
                var i = (nuint)index;
                var t = Simd.LoadUnsafe(ref current, i);
                var flow = Simd.LoadUnsafe(ref leftWeight, i) * (Simd.LoadUnsafe(ref current, i - 1) - t)
                    + Simd.LoadUnsafe(ref rightWeight, i) * (Simd.LoadUnsafe(ref current, i + 1) - t)
                    + Simd.LoadUnsafe(ref belowWeight, i) * (Simd.LoadUnsafe(ref current, i - columns) - t)
                    + Simd.LoadUnsafe(ref aboveWeight, i) * (Simd.LoadUnsafe(ref current, i + columns) - t);
                var value = (t + shares * flow)
                    * (cellKeep == null ? keeps : Simd.LoadUnsafe(ref decay, i));
                value = Simd.ConditionalSelect(Simd.LessThan(value, negligible), default, value);
                Simd.StoreUnsafe(value, ref result, i);
                var old = Simd.LoadUnsafe(ref high, i);
                Simd.StoreUnsafe(Simd.ConditionalSelect(Simd.GreaterThan(value, old), value, old), ref high, i);
            }
        }

        // Each cell's decay over one step: the air from both faces plus the bed under it. An
        // exponential factor stays stable however strong the contact. Most steps are scheduled
        // ones; playback ends each frame on a shorter one, kept until its length changes.
        private float[] SplitKeep(int split)
        {
            if (!splitKeeps.TryGetValue(split, out var keep))
                splitKeeps[split] = keep = ContactKeep(maxStep / split, new float[cellCount]);
            return keep;
        }

        private float[] PartialStepKeep(double seconds)
        {
            if (seconds != partialStepSeconds)
            {
                ContactKeep(seconds, partialStepKeep);
                partialStepSeconds = seconds;
            }
            return partialStepKeep;
        }

        // The decay over a long step of count of a slot's split steps; a whole slot's is the one
        // an unsplit slot uses.
        private float[] IntervalKeep(int split, int count, double seconds)
        {
            if (count == split)
                return SplitKeep(1);
            if (!intervalKeeps.TryGetValue((split, count), out var keep))
            {
                if ((intervalKeeps.Count + 1) * 4L * cellCount > IntervalKeepBytes)
                    intervalKeeps.Clear();
                intervalKeeps[(split, count)] = keep = ContactKeep(seconds, new float[cellCount]);
            }
            return keep;
        }

        // The exponential is worked out once per distinct contact fraction, not per cell.
        private float[] ContactKeep(double seconds, float[] keep)
        {
            var values = new float[contactValues.Length];
            for (var i = 0; i < values.Length; i++)
                values[i] = (float)System.Math.Exp(-(lossRate + contactRate * contactValues[i]) * seconds);
            for (var i = 0; i < keep.Length; i++)
                keep[i] = values[contactValueOf[i]];
            return keep;
        }

        private static (float[] Values, int[] IndexOf) Distinct(float[] source)
        {
            var seen = new Dictionary<float, int>();
            var values = new List<float>();
            var indexOf = new int[source.Length];
            for (var i = 0; i < source.Length; i++)
            {
                if (!seen.TryGetValue(source[i], out var index))
                {
                    seen[source[i]] = index = values.Count;
                    values.Add(source[i]);
                }
                indexOf[i] = index;
            }
            return (values.ToArray(), indexOf);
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

        // Checkpoints: the straight run's state each time its step count passes another multiple
        // of checkpointInterval, kept as the run passes them.
        private void Record()
        {
            var number = straightSteps / checkpointInterval;
            var last = checkpoints.Count == 0 ? 0 : checkpoints[^1].Number;
            if (number <= last || checkpoints.Count >= maxCheckpoints)
                return;
            checkpoints.Add(new Checkpoint(run.Time, straightSteps, number, run.DepositCursor, run.Pieces.EventCount,
                (float[])run.Temperature.Clone(), (float[])run.Peak.Clone()));
        }

        // The latest checkpoint the straight run passed by a time.
        private Checkpoint CheckpointBefore(double seconds)
        {
            for (var i = checkpoints.Count - 1; i >= 0; i--)
            {
                if (checkpoints[i].Time <= seconds)
                    return checkpoints[i];
            }
            return null;
        }

        private void Restore(Checkpoint checkpoint)
        {
            run.Pieces.Rebuild(checkpoint.EventCount);
            checkpoint.Temperature.CopyTo(run.Temperature, 0);
            checkpoint.Peak.CopyTo(run.Peak, 0);
            run.DepositCursor = checkpoint.DepositCursor;
            run.Time = checkpoint.Time;
            straightSteps = checkpoint.StraightSteps;
        }

        // Heat goes in where the torch is, in proportion to the time it spends there.
        private void BuildDeposits(double risePerSecond)
        {
            var spacing = CellSize / SamplesPerCell;
            foreach (var step in Simulation.Steps)
            {
                var seconds = step.Duration.TotalSeconds;
                if (seconds <= 0)
                    continue;
                var start = step.StartTime.TotalSeconds;

                if (step.Kind == CutSimulationStepKind.Pierce)
                {
                    var times = (int)System.Math.Clamp(System.Math.Ceiling(seconds / maxStep * PierceSamplesPerSlot), 1, MaxSamplesPerStep);
                    for (var k = 0; k < times; k++)
                        AddDeposit(start + seconds * (k + 0.5) / times, step.Start, risePerSecond * seconds / times);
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
            if (cell < 0)
                return;

            // Beyond the outermost cell centers the edge cell takes both shares.
            var x = System.Math.Clamp((point.X - OriginX) / CellSize - 0.5, 0, Columns - 1);
            var y = System.Math.Clamp((point.Y - OriginY) / CellSize - 0.5, 0, Rows - 1);
            var left = (int)x;
            var lower = (int)y;
            deposits.Add((at, new HeatSample(cell, left, lower, (float)(x - left), (float)(y - lower), (float)rise)));
        }

        // Cut contours change the pieces when they finish (HeatPieceCut).
        private void BuildPieceEvents(HeatSheet sheet)
        {
            foreach (var cut in HeatPieceCut.Find(sheet.CommonLineOutsides, Simulation, Parameters.Units))
            {
                var cells = CellsInside(cut.Outline);
                if (cells.Length > 0)
                    events.Add(new PieceEvent(cut.Time, cells, cut.IsCutout));
            }
        }

        // The cells whose centers lie outside an irregular sheet's outline or in one of its
        // obstacles; none on a rectangular sheet.
        private int[] CellsOffSheet(HeatSheet sheet)
        {
            if (sheet.Outline is not { } outline)
                return [];

            var material = outline.Material(outline.PlacementOrigin(sheet.Quadrant));
            var cells = new List<int>();
            for (var row = 0; row < Rows; row++)
            {
                var crossings = Crossings(material, OriginY + (row + 0.5) * CellSize);
                var passed = 0;
                for (var column = 0; column < Columns; column++)
                {
                    var index = row * Columns + column;
                    var x = CellCenter(index).X;
                    while (passed < crossings.Count && crossings[passed] <= x)
                        passed++;
                    if (passed % 2 == 0)
                        cells.Add(index);
                }
            }
            return cells.ToArray();
        }

        // Where the paths' edges cross a height, left to right: metal lies between each odd
        // crossing and the next, holes being paths of their own.
        private static List<double> Crossings(PathsD paths, double y)
        {
            var crossings = new List<double>();
            foreach (var path in paths)
            {
                for (int i = 0, j = path.Count - 1; i < path.Count; j = i++)
                {
                    var a = path[i];
                    var b = path[j];
                    if ((a.y > y) != (b.y > y))
                        crossings.Add((b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x);
                }
            }
            crossings.Sort();
            return crossings;
        }

        private int[] CellsInside(IReadOnlyList<Vector> polygon)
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
                    if (RingContainment.Contains(polygon, CellCenter(index)))
                        cells.Add(index);
                }
            }
            return cells.ToArray();
        }

        private sealed record Checkpoint(double Time, int StraightSteps, int Number,
            int DepositCursor, int EventCount, float[] Temperature, float[] Peak);

        // Whole scheduled steps of one slot taken together, from step Index of Split on.
        private readonly record struct Interval(long Slot, int Index, int Split, int Count, double End);
    }
}
