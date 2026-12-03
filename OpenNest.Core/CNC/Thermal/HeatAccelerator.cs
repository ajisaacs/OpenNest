using System;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// Runs the grid work of a <see cref="PlateHeatSimulation"/> on other hardware, such as a
    /// graphics card. The simulation keeps the pieces, the timeline and the checkpoints; the
    /// accelerator keeps the temperatures. Its results match the built-in CPU's closely but not
    /// bit for bit.
    /// </summary>
    public interface IHeatAccelerator
    {
        /// <summary>The hardware, as shown to the user.</summary>
        string Name { get; }

        /// <summary>
        /// A grid of <paramref name="columns"/> by <paramref name="rows"/> cells heated by
        /// <paramref name="samples"/>, which are given in time order. Null when there is no
        /// hardware, which leaves the grid on the processor; throws when the hardware cannot hold it.
        /// </summary>
        IHeatKernel Create(int columns, int rows, ReadOnlySpan<HeatSample> samples);
    }

    /// <summary>One grid on an <see cref="IHeatAccelerator"/>.</summary>
    public interface IHeatKernel : IDisposable
    {
        /// <summary>Sets every temperature and peak to zero.</summary>
        void Clear();

        /// <summary>
        /// Replaces every cell's piece and links. <paramref name="region"/> is -1 where material
        /// fell away; <paramref name="links"/> has bit 0 for a link left, 1 right, 2 below and
        /// 3 above.
        /// </summary>
        void SetCells(ReadOnlySpan<int> region, ReadOnlySpan<int> links);

        /// <summary>
        /// Changes the cells listed in <paramref name="cells"/> (each once), and drops the heat of
        /// those whose region is -1.
        /// </summary>
        void ChangeCells(ReadOnlySpan<int> cells, ReadOnlySpan<int> region, ReadOnlySpan<int> links);

        /// <summary>
        /// Adds samples <paramref name="from"/> up to <paramref name="to"/>, each shared between
        /// the cells around it that are in its cell's piece, as the CPU does.
        /// </summary>
        void AddSamples(int from, int to);

        /// <summary>
        /// One explicit step: each cell takes <paramref name="share"/> times its difference to
        /// every linked neighbor, then keeps the given fraction of its rise. Peaks follow.
        /// </summary>
        /// <param name="share">Diffusion number of the step.</param>
        /// <param name="keep">The fraction every cell keeps when <paramref name="cellKeep"/> is null.</param>
        /// <param name="cellKeep">The fraction each cell keeps.</param>
        /// <param name="keepKey">
        /// Names <paramref name="cellKeep"/> so it need be copied only once; negative for an array
        /// to copy every time.
        /// </param>
        void Step(float share, float keep, float[] cellKeep, int keepKey);

        /// <summary>Copies the temperatures and peaks out, after all steps so far.</summary>
        void Read(float[] temperature, float[] peak);

        /// <summary>Replaces the temperatures and peaks.</summary>
        void Write(float[] temperature, float[] peak);
    }

    /// <summary>
    /// Heat from a moment of cutting: the cell under the torch, and the torch's position between
    /// cell centers (<see cref="X"/> and <see cref="Y"/>, 0 to 1, from column
    /// <see cref="Left"/> and row <see cref="Lower"/>).
    /// </summary>
    public readonly record struct HeatSample(int Cell, int Left, int Lower, float X, float Y, float Rise);
}
