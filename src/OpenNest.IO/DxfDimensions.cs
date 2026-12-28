using System;
using System.Collections.Generic;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.IO
{
    /// <summary>
    /// Reads the dimensions a DXF or DWG draws, with the text typed over them, for
    /// <see cref="DimensionCheck"/>. Only what the file states is read: the value a dimension
    /// should show is measured from the geometry by the check, never taken from here.
    /// </summary>
    public static class DxfDimensions
    {
        // Each dimension's own drawing (lines, arrows, text) is kept in an anonymous block.
        private const string DimensionBlockPrefix = "*D";

        public static List<SourceDimension> Read(CadDocument document)
        {
            var dimensions = new List<SourceDimension>();
            if (document == null)
                return dimensions;

            // The dimensions of the block import reads are the drawing's own; the others are
            // in coordinates of their own and keep the name of where they sit.
            var drawing = DxfDrawingSpace.Find(document);
            foreach (var block in document.BlockRecords)
            {
                var name = block.Name ?? string.Empty;
                if (name.StartsWith(DimensionBlockPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                var space = drawing.Holds(block) ? null : name;
                var drawn = block.Entities.OfType<Dimension>();
                dimensions.AddRange(
                    drawn.Select(dimension => Convert(dimension, space, drawing.IsLayout))
                );
            }

            return dimensions;
        }

        private static SourceDimension Convert(Dimension dimension, string space, bool layoutRead)
        {
            var (kind, first, second, direction) = Measured(dimension);
            return new SourceDimension
            {
                Kind = kind,
                First = first,
                Second = second,
                Direction = direction,
                Text = dimension.Text,
                ShownText = ShownText(dimension),
                Scale = Scale(dimension, space, layoutRead),
                Space = space,
            };
        }

        internal static Vector MeasuredPoint(Dimension dimension) => Measured(dimension).Item2;

        // Linear derives from aligned, so it is matched first.
        private static (SourceDimensionKind, Vector, Vector, double) Measured(
            Dimension dimension
        ) =>
            dimension switch
            {
                DimensionLinear linear => (
                    SourceDimensionKind.Linear,
                    Point(linear.FirstPoint),
                    Point(linear.SecondPoint),
                    linear.Rotation
                ),
                DimensionAligned aligned => (
                    SourceDimensionKind.Aligned,
                    Point(aligned.FirstPoint),
                    Point(aligned.SecondPoint),
                    0
                ),
                DimensionRadius radius => (
                    SourceDimensionKind.Radius,
                    Point(radius.DefinitionPoint),
                    Point(radius.AngleVertex),
                    0
                ),
                // A diameter is stored as the two ends of the diameter line.
                DimensionDiameter diameter => (
                    SourceDimensionKind.Diameter,
                    (Point(diameter.DefinitionPoint) + Point(diameter.AngleVertex)) / 2,
                    Point(diameter.AngleVertex),
                    0
                ),
                DimensionAngular2Line or DimensionAngular3Pt => (
                    SourceDimensionKind.Angular,
                    Vector.Zero,
                    Vector.Zero,
                    0
                ),
                // An ordinate is read from its datum to the feature it locates.
                DimensionOrdinate ordinate => (
                    SourceDimensionKind.Ordinate,
                    Point(ordinate.DefinitionPoint),
                    Point(ordinate.FeatureLocation),
                    OrdinateDirection(ordinate)
                ),
                _ => (SourceDimensionKind.Ordinate, Vector.Zero, Vector.Zero, 0),
            };

        // The direction an ordinate measures along: X or Y of the axes it was drawn in, which
        // the file gives as the negative of their angle from the drawing's own.
        private static double OrdinateDirection(DimensionOrdinate ordinate)
        {
            var along = ordinate.IsOrdinateTypeX ? 0 : System.Math.PI / 2;
            return along - ordinate.HorizontalDirection;
        }

        // A negative factor applies in paper space only: at its size to the drawing's own
        // dimensions when a layout is read, and not at all to model space's.
        private static double Scale(Dimension dimension, string space, bool layoutRead)
        {
            var factor = dimension.Style?.LinearScaleFactor ?? 1;
            if (factor >= 0 || space != null)
                return factor;

            return layoutRead ? -factor : 1;
        }

        private static string ShownText(Dimension dimension) =>
            dimension.Block?.Entities
                .Select(TextOf)
                .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));

        private static string TextOf(ACadSharp.Entities.Entity entity) => entity switch
        {
            MText text => text.Value,
            TextEntity text => text.Value,
            _ => null,
        };

        private static Vector Point(XYZ point) => new(point.X, point.Y);
    }
}
