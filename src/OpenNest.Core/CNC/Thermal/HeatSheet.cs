using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.CNC.Thermal
{
    /// <summary>
    /// What a <see cref="PlateHeatSimulation"/> reads from a plate apart from its cut timeline,
    /// taken when this is made: a model can then be built off the UI thread while the plate is
    /// edited.
    /// </summary>
    public sealed class HeatSheet
    {
        /// <param name="units">The units of the plate's geometry.</param>
        public HeatSheet(Plate plate, Units units)
        {
            ArgumentNullException.ThrowIfNull(plate);
            Bounds = plate.BoundingBox(includeParts: false);
            Quadrant = plate.Quadrant;
            Outline = plate.Outline;
            CommonLineOutsides = CommonLineOutside.Of(plate, units);
            CommonLineParts = string.Join(',', CommonLineOutsides.Keys.Order());
        }

        /// <summary>The sheet's bounding box in plate coordinates.</summary>
        public Box Bounds { get; }

        public int Quadrant { get; }

        /// <summary>The shape of an irregular sheet, or null.</summary>
        public SheetOutline Outline { get; }

        /// <summary>
        /// The indexes of the parts read as common-line members, as text to compare: the same
        /// timeline separates them differently once their group is gone.
        /// </summary>
        public string CommonLineParts { get; }

        internal IReadOnlyDictionary<int, CommonLineOutside> CommonLineOutsides { get; }
    }
}
