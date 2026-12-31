using System.Collections.Generic;
using ACadSharp;
using OpenNest.Bending;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.IO
{
    /// <summary>
    /// Intermediate result of <see cref="CadImporter.Import"/>. Holds raw loaded
    /// geometry and detected bends. Callers may mutate <see cref="Entities"/> and
    /// <see cref="Bends"/> before passing to <see cref="CadImporter.BuildDrawing"/>.
    /// </summary>
    public class CadImportResult
    {
        /// <summary>
        /// All entities loaded from the source file, including promoted bend
        /// source entities. Mutable.
        /// </summary>
        public List<Entity> Entities { get; set; } = new List<Entity>();

        /// <summary>
        /// The source file's geometry on every layer, before any import cleanup, for
        /// comparing against <see cref="Entities"/>. Display only: these share no instances
        /// with <see cref="Entities"/> and their IDs key nothing.
        /// </summary>
        public List<Entity> RawEntities { get; set; } = new List<Entity>();

        /// <summary>
        /// The block inserts that could be the part, which import leaves out of
        /// <see cref="Entities"/>: the CAD Converter's Drawing tab offers them. Their ids
        /// follow the ids of <see cref="Entities"/>. Empty when the file has none.
        /// </summary>
        public List<BlockPart> BlockParts { get; set; } = new List<BlockPart>();

        /// <summary>
        /// Bends detected during import. Mutable — callers may add, remove,
        /// or replace entries before building the drawing.
        /// </summary>
        public List<Bend> Bends { get; set; } = new List<Bend>();

        /// <summary>
        /// Names the file gives to regions of its geometry, such as SVG element titles; used to
        /// name the parts when a file holding several is separated. Empty when the file has none.
        /// </summary>
        public List<LabeledRegion> Labels { get; set; } = new List<LabeledRegion>();

        public List<Bending.BendRepairReport> BendRepairReports { get; set; } =
            new List<Bending.BendRepairReport>();

        /// <summary>
        /// Bounding box of <see cref="Entities"/> at import time. May be stale
        /// if callers mutate <see cref="Entities"/>; recompute if needed.
        /// </summary>
        public Box Bounds { get; set; }

        /// <summary>
        /// Absolute path to the source file.
        /// </summary>
        public string SourcePath { get; set; }

        /// <summary>
        /// Default drawing name (filename without extension, unless overridden).
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// The raw CAD document from the source file. Available for callers
        /// that need access to non-geometry entities (e.g., text annotations).
        /// </summary>
        public CadDocument Document { get; set; }

        /// <summary>
        /// The paper-space layout the geometry was read from, when the file draws nothing in
        /// model space; null when it came from model space or the file is not a DXF or DWG.
        /// </summary>
        public string Layout { get; set; }

        /// <summary>
        /// Source content the import left out, worded for the user.
        /// </summary>
        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>
        /// The dimensions the source file draws, with the text typed over them; empty when it
        /// draws none.
        /// </summary>
        public List<SourceDimension> SourceDimensions { get; set; } = new List<SourceDimension>();

        /// <summary>The side the file's notes put the tread on (<see cref="Drawing.TreadSide"/>).</summary>
        public TreadSide TreadSide { get; set; }

        /// <summary>
        /// Compares <see cref="SourceDimensions"/> with the geometry the file draws them on:
        /// <see cref="RawEntities"/>, where import cleanup has joined and removed nothing.
        /// </summary>
        public DimensionCheckResult CheckDimensions() =>
            DimensionCheck.Run(SourceDimensions, RawEntities);
    }
}
