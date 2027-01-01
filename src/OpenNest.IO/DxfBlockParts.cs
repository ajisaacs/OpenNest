using System.Collections.Generic;
using System.Linq;
using ACadSharp.Entities;
using ACadSharp.Tables;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;
using Entity = OpenNest.Geometry.Entity;

namespace OpenNest.IO
{
    /// <summary>
    /// Finds the block inserts of a drawing that could be the part. Most inserts on a customer
    /// drawing are notes, symbols, tables and title blocks, so only a plain copy of a block
    /// that holds nothing but geometry with a closed outline is read; see docs/extract-part.md.
    /// </summary>
    internal static class DxfBlockParts
    {
        private const string LayerZero = "0";

        /// <summary>
        /// The part-like inserts placed directly in <paramref name="space"/>, in file order.
        /// Inserts inside blocks are not followed.
        /// </summary>
        public static List<BlockPart> Read(DxfDrawingSpace space) =>
            space.Entities
                .OfType<Insert>()
                .Where(insert =>
                    DxfDrawingSpace.IsShown(insert)
                    && IsPlainCopy(insert)
                    && IsGeometryOnly(insert.Block))
                .Select(Expand)
                .Where(HasClosedOutline)
                .ToList();

        /// <summary>
        /// Whether the part can only be in <paramref name="parts"/>: the drawing's own
        /// <paramref name="entities"/> close no outline. A drawing with an outline of its own
        /// usually keeps only a symbol or a border in such blocks.
        /// </summary>
        public static bool HoldTheDrawing(
            List<BlockPart> parts, List<Entity> entities, List<Entity> extensions) =>
            parts.Count > 0 && !ClosesAnOutline(entities, extensions);

        /// <summary>Tells the user what import left out and where to bring it in.</summary>
        public static string Note(int inserts) =>
            inserts == 1
                ? "The drawing has no closed outline of its own; one block that could be the "
                    + "part was left out. Pick it on the Drawing tab of the CAD Converter."
                : $"The drawing has no closed outline of its own; {inserts} blocks that could "
                    + "be the part were left out. Pick one on the Drawing tab of the CAD Converter.";

        // Placed flat, once, at one scale: a stretched, mirrored or tilted copy would need its
        // arcs redrawn as other curves.
        private static bool IsPlainCopy(Insert insert) =>
            insert.XScale > 0
            && insert.XScale.IsEqualTo(insert.YScale)
            && insert.Normal.Z.IsEqualTo(1)
            && !insert.IsMultiple
            && insert.Attributes.Count == 0;

        // Text, attributes, dimensions, hatches or inserts of its own make a block a note, a
        // table or a title block.
        private static bool IsGeometryOnly(BlockRecord block) =>
            block != null && block.Entities.All(DxfDrawingSpace.IsCutGeometry);

        private static BlockPart Expand(Insert insert)
        {
            var block = insert.Block;
            var extensions = new List<Entity>();
            var entities = Dxf.ConvertEntities(block.Entities, extensions: extensions);
            var basePoint = block.BlockEntity.BasePoint;
            foreach (var entity in entities)
            {
                // As in CAD, what a block draws on layer 0 is on its insert's layer.
                if (entity.Layer.Name == LayerZero && insert.Layer != null)
                    entity.Layer = insert.Layer.ToOpenNest();
                entity.Offset(-basePoint.X, -basePoint.Y);
                entity.Scale(insert.XScale);
                entity.Rotate(insert.Rotation);
                entity.Offset(insert.InsertPoint.X, insert.InsertPoint.Y);
            }

            return new BlockPart(block.Name, entities, extensions);
        }

        // An insert placed nowhere, or grown past what a number holds, closes none either.
        private static bool HasClosedOutline(BlockPart part) =>
            ClosesAnOutline(part.Entities, part.CornerExtensions);

        // Import has not cleaned these up yet, and an outline with an arc drawn twice in it can
        // fail to close.
        private static bool ClosesAnOutline(List<Entity> entities, List<Entity> extensions)
        {
            var cuts = entities.Where(EntityRoles.CanOutline).ToList();
            CadImporter.RemoveNeedlessCuts(cuts, extensions);
            return DrawingViews.ClosesAnOutline(cuts);
        }
    }
}
