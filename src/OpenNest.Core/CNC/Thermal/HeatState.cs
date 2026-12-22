using System;

namespace OpenNest.CNC.Thermal
{
    /// <summary>The state of a <see cref="PlateHeatSimulation"/> at one time.</summary>
    internal sealed class HeatState
    {
        public HeatState(int cells, HeatPieces pieces)
        {
            Temperature = new float[cells];
            Next = new float[cells];
            Peak = new float[cells];
            Pieces = pieces;
        }

        public float[] Temperature { get; private set; }

        /// <summary>Where a step writes; swapped with <see cref="Temperature"/> when it is done.</summary>
        public float[] Next { get; private set; }

        public float[] Peak { get; }
        public HeatPieces Pieces { get; set; }

        /// <summary>How many deposits have gone in.</summary>
        public int DepositCursor { get; set; }

        public double Time { get; set; }

        public void SwapBuffers() => (Temperature, Next) = (Next, Temperature);

        public void Clear()
        {
            Array.Clear(Temperature);
            Array.Clear(Peak);
            Pieces.Rebuild(0);
            DepositCursor = 0;
            Time = 0;
        }

        /// <summary>
        /// Takes on another state, sharing its <see cref="Pieces"/>, which must not change through
        /// this one.
        /// </summary>
        public void CopyFrom(HeatState other)
        {
            other.Temperature.CopyTo(Temperature, 0);
            other.Peak.CopyTo(Peak, 0);
            Pieces = other.Pieces;
            DepositCursor = other.DepositCursor;
            Time = other.Time;
        }
    }
}
