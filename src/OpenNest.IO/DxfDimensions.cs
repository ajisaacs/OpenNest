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

        private const string AutoCadData = "ACAD";
        private const string StyleSettings = "DSTYLE";
        private const short ScaleFactorCode = 144;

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
                Handle = dimension.Handle,
                Kind = kind,
                First = first,
                Second = second,
                Direction = direction,
                Text = dimension.Text,
                DrawnText = DrawnText(dimension),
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
                    Point(PointOnTheArc(radius)),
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

        // SolidWorks leaves the point on the arc at 0,0 when the leader was redrawn by hand, as to
        // point at two arcs. Read as a point, it would measure whatever is drawn at 0,0, often the
        // corner of the sheet's border. The center still tells which view the dimension is on.
        private static XYZ PointOnTheArc(DimensionRadius radius) =>
            radius.AngleVertex.Equals(XYZ.Zero) ? radius.DefinitionPoint : radius.AngleVertex;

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
            var factor = OwnScaleFactor(dimension) ?? dimension.Style?.LinearScaleFactor ?? 1;
            if (factor >= 0 || space != null)
                return factor;

            return layoutRead ? -factor : 1;
        }

        // The scale factor set on the dimension itself instead of its style. The file lists such
        // settings in the dimension's extended data, as pairs of a setting's code and its value.
        private static double? OwnScaleFactor(Dimension dimension)
        {
            if (!dimension.ExtendedData.TryGet(AutoCadData, out var data))
                return null;

            var values = data.Records.Select(record => record.RawValue).ToList();
            var start = values.FindIndex(value => value is StyleSettings);
            if (start < 0)
                return null;

            // The list opens with a brace, then its pairs follow.
            for (var i = start + 2; i + 1 < values.Count; i += 2)
            {
                if (values[i] is ScaleFactorCode)
                    return values[i + 1] as double?;
            }

            return null;
        }

        /// <summary>All the text drawn for the dimension, its pieces apart by a space.</summary>
        private static string DrawnText(Dimension dimension) =>
            string.Join(' ', DxfDimensionDrawings.Drawn(dimension).Select(TextOf).OfType<string>());

        private static string TextOf(ACadSharp.Entities.Entity entity) => entity switch
        {
            MText text => text.Value,
            TextEntity text => text.Value,
            _ => null,
        };

        private static Vector Point(XYZ point) => new(point.X, point.Y);
    }
}
