using System;
using System.Collections.Generic;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;

namespace OpenNest.IO
{
    /// <summary>
    /// The block of a DXF or DWG that holds the drawing: model space, or the paper-space layout
    /// a file with nothing in model space is drawn in. Every reader of the file's geometry,
    /// bends and dimensions asks here, so they all read the same block.
    /// </summary>
    internal sealed class DxfDrawingSpace
    {
        private const string PaperSpacePrefix = "*Paper_Space";

        private DxfDrawingSpace(BlockRecord block, string layout)
        {
            Block = block;
            Layout = layout;
        }

        public BlockRecord Block { get; }

        /// <summary>The name of the layout read; null when the drawing is in model space.</summary>
        public string Layout { get; }

        public bool IsLayout => Layout != null;

        public IEnumerable<Entity> Entities => Block.Entities;

        /// <summary>Tells the user where the geometry came from; null for model space.</summary>
        public string Note =>
            IsLayout ? $"Read from the layout \"{Layout}\": model space is empty." : null;

        public bool Holds(BlockRecord block) => ReferenceEquals(block, Block);

        /// <summary>
        /// Model space, unless it draws nothing and one layout plainly holds the drawing: the
        /// paper-space block with the most cut geometry, the first of those alike. A layout
        /// that looks onto model space through a viewport is never read, and neither is any
        /// layout while model space holds a block insert: the drawing may be there.
        /// </summary>
        public static DxfDrawingSpace Find(CadDocument document)
        {
            var model = document.ModelSpace;
            if (!IsEmpty(model))
                return new DxfDrawingSpace(model, null);

            var layout = LayoutHoldingTheDrawing(document);
            return layout == null || LooksOntoModelSpace(layout)
                ? new DxfDrawingSpace(model, null)
                : new DxfDrawingSpace(layout, layout.Layout?.Name ?? layout.Name);
        }

        private static bool IsEmpty(BlockRecord model) =>
            CutGeometryCount(model) == 0 && !model.Entities.OfType<Insert>().Any();

        // MaxBy keeps the first of the blocks that tie.
        private static BlockRecord LayoutHoldingTheDrawing(CadDocument document) =>
            document.BlockRecords
                .Where(IsPaperSpace)
                .Where(block => CutGeometryCount(block) > 0)
                .MaxBy(CutGeometryCount);

        private static bool IsPaperSpace(BlockRecord block) =>
            block.Name?.StartsWith(PaperSpacePrefix, StringComparison.OrdinalIgnoreCase) == true;

        // Every layout holds one viewport that is the sheet itself, not a view of model space.
        private static bool LooksOntoModelSpace(BlockRecord layout) =>
            layout.Entities.OfType<Viewport>().Any(viewport => !viewport.RepresentsPaper);

        private static int CutGeometryCount(BlockRecord block) =>
            block.Entities.Count(IsCutGeometry);

        /// <summary>Whether CAD shows the entity: visible, on a layer on and thawed.</summary>
        internal static bool IsShown(Entity entity) =>
            !entity.IsInvisible
            && entity.Layer is not { IsOn: false }
            && entity.Layer?.Flags.HasFlag(LayerFlags.Frozen) != true;

        internal static bool IsCutGeometry(Entity entity) =>
            entity
                is Line
                    or Arc
                    or Circle
                    or LwPolyline
                    or Polyline
                    or Ellipse
                    or Spline;
    }
}
