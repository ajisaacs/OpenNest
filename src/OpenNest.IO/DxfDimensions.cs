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
        private const string ModelSpace = "*Model_Space";

        // Each dimension's own drawing (lines, arrows, text) is kept in an anonymous block.
        private const string DimensionBlockPrefix = "*D";

        public static List<SourceDimension> Read(CadDocument document)
        {
            var dimensions = new List<SourceDimension>();
            if (document == null)
                return dimensions;

            foreach (var block in document.BlockRecords)
            {
                var name = block.Name ?? string.Empty;
                if (name.StartsWith(DimensionBlockPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                var isModel = name.Equals(ModelSpace, StringComparison.OrdinalIgnoreCase);
                var space = isModel ? null : name;
                var drawn = block.Entities.OfType<Dimension>();
                dimensions.AddRange(drawn.Select(dimension => Convert(dimension, space)));
            }

            return dimensions;
        }

        private static SourceDimension Convert(Dimension dimension, string space)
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
                Scale = Scale(dimension, space),
                Space = space,
            };
        }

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
                _ => (SourceDimensionKind.Ordinate, Vector.Zero, Vector.Zero, 0),
            };

        // A negative factor applies in paper space only.
        private static double Scale(Dimension dimension, string space)
        {
            var factor = dimension.Style?.LinearScaleFactor ?? 1;
            return factor < 0 && space == null ? 1 : factor;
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
