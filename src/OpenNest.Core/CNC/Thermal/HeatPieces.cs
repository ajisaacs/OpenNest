using System;
using System.Collections.Generic;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// A finished contour's effect on the pieces: a cutout removes the skeleton cells inside it,
    /// a part's perimeter makes them a piece of their own.
    /// </summary>
    internal sealed record PieceEvent(double Time, int[] Cells, bool IsCutout);

    /// <summary>
    /// Which piece of the sheet each cell of a <see cref="PlateHeatSimulation"/> belongs to after
    /// some of its piece events, and the links heat conducts through: 1 between neighbors of one
    /// piece, else 0. The pieces depend only on how many events have run.
    /// </summary>
    internal sealed class HeatPieces
    {
        /// <summary>The piece of a cell with no metal.</summary>
        public const int Removed = -1;

        private const int Skeleton = 0;

        private readonly IReadOnlyList<PieceEvent> events;
        private readonly int columns;
        private readonly int[] cellsOffSheet;
        private readonly int[] region;
        private int lastPiece;

        /// <param name="cellsOffSheet">The cells the sheet never had metal in.</param>
        public HeatPieces(IReadOnlyList<PieceEvent> events, int columns, int rows, int[] cellsOffSheet)
        {
            this.events = events;
            this.columns = columns;
            this.cellsOffSheet = cellsOffSheet;
            var count = columns * rows;
            region = new int[count];
            LeftLink = new float[count];
            RightLink = new float[count];
            BelowLink = new float[count];
            AboveLink = new float[count];
            RestoreSheet();
            LinkAll();
        }

        public float[] LeftLink { get; }
        public float[] RightLink { get; }
        public float[] BelowLink { get; }
        public float[] AboveLink { get; }

        /// <summary>How many events have run.</summary>
        public int EventCount { get; private set; }

        /// <summary>The piece holding a cell, or <see cref="Removed"/>.</summary>
        public int this[int cell] => region[cell];

        /// <summary>True when an event is still to run by <paramref name="time"/>.</summary>
        public bool ChangesBy(double time) => EventCount < events.Count && events[EventCount].Time <= time;

        /// <summary>When the first event still to run after <paramref name="time"/> is, or never.</summary>
        public double NextChangeAfter(double time)
        {
            for (var i = EventCount; i < events.Count; i++)
            {
                if (events[i].Time > time)
                    return events[i].Time;
            }
            return double.PositiveInfinity;
        }

        /// <summary>
        /// Runs the events up to <paramref name="time"/>; a slug takes its heat out of
        /// <paramref name="temperature"/> with it.
        /// </summary>
        public void ApplyUntil(double time, float[] temperature)
        {
            while (ChangesBy(time))
            {
                var cells = events[EventCount].Cells;
                ApplyNext();
                foreach (var cell in cells)
                {
                    LinkAround(cell);
                    if (region[cell] == Removed)
                        temperature[cell] = 0;
                }
            }
        }

        /// <summary>Rebuilds the pieces as they are once <paramref name="eventCount"/> events have run.</summary>
        public void Rebuild(int eventCount)
        {
            if (eventCount == EventCount)
                return;
            if (eventCount < EventCount)
            {
                RestoreSheet();
            }
            while (EventCount < eventCount)
                ApplyNext();
            LinkAll();
        }

        public void CopyFrom(HeatPieces other)
        {
            other.region.CopyTo(region, 0);
            other.LeftLink.CopyTo(LeftLink, 0);
            other.RightLink.CopyTo(RightLink, 0);
            other.BelowLink.CopyTo(BelowLink, 0);
            other.AboveLink.CopyTo(AboveLink, 0);
            EventCount = other.EventCount;
            lastPiece = other.lastPiece;
        }

        // The sheet before any event: one piece wherever it has metal.
        private void RestoreSheet()
        {
            Array.Clear(region);
            foreach (var cell in cellsOffSheet)
                region[cell] = Removed;
            EventCount = 0;
            lastPiece = Skeleton;
        }

        // Only skeleton cells change: a part cut free earlier (one nested in this cutout) stays
        // its own piece.
        private void ApplyNext()
        {
            var change = events[EventCount++];
            var piece = change.IsCutout ? Removed : ++lastPiece;
            foreach (var cell in change.Cells)
            {
                if (region[cell] == Skeleton)
                    region[cell] = piece;
            }
        }

        private void LinkAll()
        {
            for (var i = 0; i < region.Length; i++)
                Link(i);
        }

        // A changed cell changes its own links and its neighbors' links to it.
        private void LinkAround(int cell)
        {
            Link(cell);
            var column = cell % columns;
            if (column > 0)
                Link(cell - 1);
            if (column < columns - 1)
                Link(cell + 1);
            if (cell >= columns)
                Link(cell - columns);
            if (cell + columns < region.Length)
                Link(cell + columns);
        }

        private void Link(int i)
        {
            var piece = region[i];
            var column = i % columns;
            var alive = piece != Removed;
            LeftLink[i] = alive && column > 0 && region[i - 1] == piece ? 1f : 0f;
            RightLink[i] = alive && column < columns - 1 && region[i + 1] == piece ? 1f : 0f;
            BelowLink[i] = alive && i >= columns && region[i - columns] == piece ? 1f : 0f;
            AboveLink[i] = alive && i + columns < region.Length && region[i + columns] == piece ? 1f : 0f;
        }
    }
}
