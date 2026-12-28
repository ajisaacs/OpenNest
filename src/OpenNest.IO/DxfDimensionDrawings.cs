using System.Collections.Generic;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using CSMath;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.Math;
using CadEntity = ACadSharp.Entities.Entity;
using CadLayer = ACadSharp.Tables.Layer;
using Entity = OpenNest.Geometry.Entity;

namespace OpenNest.IO
{
    /// <summary>
    /// What a DXF or DWG draws for one of its dimensions, in the imported geometry's coordinates.
    /// It is annotation: never part of the geometry that is cut.
    /// </summary>
    public sealed class DimensionDrawing
    {
        /// <summary>The dimension drawn: its <see cref="SourceDimension.Handle"/>.</summary>
        public ulong Handle { get; init; }

        /// <summary>The first point the dimension measures from, or its curve's center.</summary>
        public Vector MeasuredPoint { get; init; }

        /// <summary>Dimension, extension and leader lines, with any open arrowheads.</summary>
        public List<Entity> Lines { get; init; }

        /// <summary>The corners of each filled arrowhead, in order around it.</summary>
        public List<List<Vector>> Fills { get; init; }

        /// <summary>The <see cref="MText"/> and <see cref="TextEntity"/> of its value.</summary>
        public List<CadEntity> Texts { get; init; }
    }

    /// <summary>
    /// Reads the drawing a DXF or DWG keeps of each dimension it shows, so the dimension looks
    /// as it does in CAD. What a dimension measures is read by <see cref="DxfDimensions"/>.
    /// </summary>
    public static class DxfDimensionDrawings
    {
        /// <summary>The dimensions shown in the block import reads, in file order.</summary>
        public static List<DimensionDrawing> Read(CadDocument document) =>
            document == null
                ? new List<DimensionDrawing>()
                : DxfDrawingSpace.Find(document)
                    .Entities.OfType<Dimension>()
                    .Where(IsDrawn)
                    .Select(Convert)
                    .ToList();

        // A dimension seen from behind is drawn in mirrored coordinates of its own.
        private static bool IsDrawn(Dimension dimension) =>
            DxfDrawingSpace.IsShown(dimension)
            && dimension.Block != null
            && dimension.Normal.Z.IsEqualTo(1);

        private static DimensionDrawing Convert(Dimension dimension)
        {
            var drawn = Placed(dimension).ToList();
            return new DimensionDrawing
            {
                Handle = dimension.Handle,
                MeasuredPoint = DxfDimensions.MeasuredPoint(dimension),
                Lines = Dxf.ConvertEntities(drawn, _ => false, optimize: false),
                Fills = drawn.OfType<Solid>().Select(Corners).ToList(),
                Texts = drawn.Where(entity => entity is MText or TextEntity).ToList(),
            };
        }

        // The block is drawn where the dimension is, except in a copied dimension, which is
        // moved by its insertion point.
        private static IEnumerable<CadEntity> Placed(Dimension dimension)
        {
            var move = dimension.InsertionPoint;
            foreach (var entity in Drawn(dimension))
            {
                if (move.X.IsEqualTo(0) && move.Y.IsEqualTo(0))
                {
                    yield return entity;
                    continue;
                }

                var moved = (CadEntity)entity.Clone();
                moved.ApplyTranslation(new XYZ(move.X, move.Y, 0));
                yield return moved;
            }
        }

        /// <summary>What the dimension's block draws, where the block draws it.</summary>
        internal static IEnumerable<CadEntity> Drawn(Dimension dimension) =>
            dimension.Block == null ? [] : Shown(dimension.Block.Entities);

        // Arrowheads and symbols are often blocks of their own.
        private static IEnumerable<CadEntity> Shown(IEnumerable<CadEntity> entities) =>
            entities
                .Where(IsShownInBlock)
                .SelectMany(entity =>
                    entity is Insert { Block: not null } insert
                        ? Shown(insert.Explode())
                        : [entity]);

        // As in CAD, what a block draws on layer 0 is on the dimension's layer.
        private static bool IsShownInBlock(CadEntity entity) =>
            entity.Layer?.Name == CadLayer.DefaultName
                ? !entity.IsInvisible
                : DxfDrawingSpace.IsShown(entity);

        // A solid stores its last two corners crossed over.
        private static List<Vector> Corners(Solid solid) =>
            new List<Vector>
            {
                solid.FirstCorner.ToOpenNest(),
                solid.SecondCorner.ToOpenNest(),
                solid.FourthCorner.ToOpenNest(),
                solid.ThirdCorner.ToOpenNest(),
            };
    }
}
