using System.Collections.Generic;
using System.Linq;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest
{
    public static class PartGeometry
    {
        /// <summary>
        /// Nesting material of a program, without lead-ins and lead-outs: a lead is a cut
        /// into scrap, not part material, and chaining it into the perimeter leaves an open
        /// spur, so the offset contour no longer closes and every slide contact against it
        /// blocks. A perimeter tab leaves the same open chain, so the contour is closed
        /// across it (<see cref="NestingMaterial.ClosedAcrossTab"/>).
        /// </summary>
        internal static List<Entity> MaterialEntities(CNC.Program program) =>
            ClosedMaterial(program, material => material);

        // Overcuts go first: the tab closure would bridge one with a second cut over it.
        private static List<Entity> ClosedMaterial(
            CNC.Program program,
            System.Func<List<Entity>, List<Entity>> prepare
        ) =>
            prepare(ConvertProgram.ToGeometry(program)
                .Where(e => e.Layer != SpecialLayers.Leadin && e.Layer != SpecialLayers.Leadout)
                .ForNesting())
                .ClosedAcrossTab();

        public static List<Line> GetPartLines(Part part, double chordTolerance = 0.001)
        {
            var entities = MaterialEntities(part.Program);
            var shapes = ShapeBuilder.GetShapes(entities);
            var lines = new List<Line>();

            foreach (var shape in shapes)
            {
                var polygon = shape.ToPolygonWithTolerance(chordTolerance);
                polygon.Offset(part.Location);
                lines.AddRange(polygon.ToLines());
            }

            return lines;
        }

        public static List<Line> GetPartLines(
            Part part,
            PushDirection facingDirection,
            double chordTolerance = 0.001
        )
        {
            return GetDirectionalPartLines(
                part, chordTolerance, useVector: false, facingDirection, default
            );
        }

        /// <summary>
        /// Returns the perimeter entities (Line, Arc, Circle) with spacing offset applied,
        /// without tessellation, which keeps arc-heavy parts fast in directional-distance loops.
        /// </summary>
        public static List<Entity> GetOffsetPerimeterEntities(Part part, double spacing)
        {
            var entities = GetOffsetPerimeterEntities(part.Program, spacing);
            foreach (var entity in entities)
                entity.Offset(part.Location);

            return entities;
        }

        /// <summary>
        /// Prepares a fresh offset perimeter in the program's local frame, without translation.
        /// </summary>
        public static List<Entity> GetOffsetPerimeterEntities(CNC.Program program, double spacing)
        {
            PerfCounters.CountOffsetPerimeterEntities();
            var geoEntities = MaterialEntities(program);
            var profile = new ShapeProfile(geoEntities);

            // A dense run of tiny entities is thinned to a few chords on a slightly wider offset;
            // the chords stay outside the true one, so only clearance is added (DenseOutline).
            if (DenseOutline.HasDenseRun(profile.Perimeter.Entities))
            {
                var padded = profile.Perimeter.OffsetOutward(spacing + DenseOutline.Pad);
                if (padded != null)
                    return DenseOutline.Thin(padded.Entities);
            }

            var offsetShape = profile.Perimeter.OffsetOutward(spacing);
            if (offsetShape == null)
                return new List<Entity>();

            return offsetShape.Entities;
        }

        /// <summary>
        /// Returns all entities (perimeter + cutouts) with spacing offset applied,
        /// without tessellation. Perimeter is offset outward, cutouts inward.
        /// </summary>
        public static List<Entity> GetOffsetPartEntities(Part part, double spacing) =>
            OffsetEntities(part, new ShapeProfile(MaterialEntities(part.Program)), spacing, false);

        private static List<Entity> OffsetEntities(
            Part part,
            ShapeProfile profile,
            double spacing,
            bool forPush
        )
        {
            var entities = new List<Entity>();

            var perimeter = profile.Perimeter.OffsetOutward(spacing);
            if (perimeter != null)
            {
                if (forPush)
                    RemoveJointCircles(perimeter.Entities);
                foreach (var entity in perimeter.Entities)
                    entity.Offset(part.Location);
                entities.AddRange(perimeter.Entities);
            }

            foreach (var cutout in profile.Cutouts)
            {
                var inset = cutout.OffsetInward(spacing);
                if (inset == null)
                    continue;
                if (forPush)
                    RemoveJointCircles(inset.Entities);
                // Beside an open outside this may be the rest of it, with its material inward.
                if (forPush && !profile.Perimeter.IsClosed()
                    && cutout.OffsetOutward(spacing) is { } outset)
                    inset.Entities.AddRange(outset.Entities);
                foreach (var entity in inset.Entities)
                    entity.Offset(part.Location);
                entities.AddRange(inset.Entities);
            }

            return entities;
        }

        /// <summary>
        /// Returns perimeter entities at the part's world location, without tessellation
        /// or spacing offset.
        /// </summary>
        public static List<Entity> GetPerimeterEntities(Part part)
        {
            var geoEntities = MaterialEntities(part.Program);
            var profile = new ShapeProfile(geoEntities);

            return CopyEntitiesAtLocation(profile.Perimeter.Entities, part.Location);
        }

        /// <summary>
        /// Returns all entities (perimeter + cutouts) at the part's world location,
        /// without tessellation or spacing offset.
        /// </summary>
        public static List<Entity> GetPartEntities(Part part) =>
            EntitiesAtLocation(part, new ShapeProfile(MaterialEntities(part.Program)));

        private static List<Entity> EntitiesAtLocation(Part part, ShapeProfile profile)
        {
            var entities = CopyEntitiesAtLocation(profile.Perimeter.Entities, part.Location);

            foreach (var cutout in profile.Cutouts)
                entities.AddRange(CopyEntitiesAtLocation(cutout.Entities, part.Location));

            return entities;
        }

        /// <summary>
        /// The part's outlines at its world location as a push on the plate meets them, grown by
        /// <paramref name="spacing"/>: contours that run on past their start are cut back to it
        /// (<see cref="NestingMaterial.WithoutOvercuts"/>) and, with <paramref name="insert"/>,
        /// cutouts too small to hold it are left out, as solid.
        /// </summary>
        internal static List<Entity> GetPushEntities(Part part, double spacing, Part insert = null)
        {
            var profile = PushProfile(part);
            if (insert != null)
                profile.Cutouts.RemoveAll(cutout => !CouldHold(cutout, insert));
            return spacing > 0
                ? OffsetEntities(part, profile, spacing, true)
                : EntitiesAtLocation(part, profile);
        }

        /// <summary>The outside alone of <see cref="GetPushEntities"/>, or all of it when the
        /// outside is open: the drawing's other contours can then be the rest of it.</summary>
        internal static List<Entity> GetPushPerimeterEntities(Part part, double spacing)
        {
            var profile = PushProfile(part);
            if (profile.Perimeter.IsClosed())
                profile.Cutouts.Clear();
            return spacing > 0
                ? OffsetEntities(part, profile, spacing, true)
                : EntitiesAtLocation(part, profile);
        }

        /// <summary>
        /// Drops the full circles the offset leaves at a joint where one line runs straight on
        /// into the next, bent only by rounding: a side cut from its middle, or in pieces. The
        /// outline closes without one, and with it the slide kernel reads the whole part as
        /// open and blocks every contact.
        /// </summary>
        private static void RemoveJointCircles(List<Entity> outline)
        {
            for (var i = outline.Count - 1; i >= 0 && outline.Count > 2; i--)
            {
                if (outline[i] is Arc arc
                    && arc.StartPoint().DistanceTo(arc.EndPoint()) <= Tolerance.Epsilon
                    && outline[(i + outline.Count - 1) % outline.Count] is Line before
                    && outline[(i + 1) % outline.Count] is Line after
                    && before.EndPoint.DistanceTo(after.StartPoint) <= Tolerance.Epsilon)
                    outline.RemoveAt(i);
            }
        }

        private static ShapeProfile PushProfile(Part part) =>
            new(ClosedMaterial(part.Program, material => material.WithoutOvercuts()));

        /// <summary>
        /// True when the cutout's bounds are at least as large as the part's as it is turned
        /// now, so moving the part without turning it could put it inside.
        /// </summary>
        private static bool CouldHold(Shape cutout, Part insert)
        {
            var hole = cutout.BoundingBox;
            var part = insert.BoundingBox;
            return hole.Length >= part.Length - Tolerance.Epsilon
                && hole.Width >= part.Width - Tolerance.Epsilon;
        }

        /// <summary>Clones of <paramref name="source"/>, each offset by <paramref name="location"/>.</summary>
        internal static List<Entity> CopyEntitiesAtLocation(List<Entity> source, Vector location)
        {
            var result = new List<Entity>(source.Count);

            foreach (var entity in source)
            {
                var copy = entity.Clone();
                copy.Offset(location);
                result.Add(copy);
            }

            return result;
        }

        public static List<Line> GetPartLines(
            Part part,
            Vector facingDirection,
            double chordTolerance = 0.001
        )
        {
            return GetDirectionalPartLines(
                part, chordTolerance, useVector: true, default, facingDirection
            );
        }

        private static List<Line> GetDirectionalPartLines(
            Part part,
            double chordTolerance,
            bool useVector,
            PushDirection cardinalDirection,
            Vector vectorDirection
        )
        {
            var entities = MaterialEntities(part.Program);
            var shapes = ShapeBuilder.GetShapes(entities);
            var lines = new List<Line>();

            foreach (var shape in shapes)
            {
                var polygon = shape.ToPolygonWithTolerance(chordTolerance);
                polygon.Offset(part.Location);
                // Keep the overload-specific arithmetic and invalid-direction behavior.
                lines.AddRange(useVector
                    ? GetDirectionalLines(polygon, vectorDirection)
                    : GetDirectionalLines(polygon, cardinalDirection));
            }

            return lines;
        }

        /// <summary>
        /// Returns only polygon edges whose outward normal faces the specified direction vector.
        /// </summary>
        private static List<Line> GetDirectionalLines(Polygon polygon, Vector direction)
        {
            if (polygon.Vertices.Count < 3)
                return polygon.ToLines();

            var sign = polygon.RotationDirection() == RotationType.CCW ? 1.0 : -1.0;
            var lines = new List<Line>();
            var last = polygon.Vertices[0];

            for (var i = 1; i < polygon.Vertices.Count; i++)
            {
                var current = polygon.Vertices[i];
                var edx = current.X - last.X;
                var edy = current.Y - last.Y;

                var keep = sign * (edy * direction.X - edx * direction.Y) > 0;

                if (keep)
                    lines.Add(new Line(last, current));

                last = current;
            }

            return lines;
        }

        /// <summary>
        /// Returns only polygon edges whose outward normal faces the specified direction.
        /// </summary>
        private static List<Line> GetDirectionalLines(
            Polygon polygon,
            PushDirection facingDirection
        )
        {
            if (polygon.Vertices.Count < 3)
                return polygon.ToLines();

            var sign = polygon.RotationDirection() == RotationType.CCW ? 1.0 : -1.0;
            var lines = new List<Line>();
            var last = polygon.Vertices[0];

            for (int i = 1; i < polygon.Vertices.Count; i++)
            {
                var current = polygon.Vertices[i];
                var dx = current.X - last.X;
                var dy = current.Y - last.Y;

                bool keep;

                switch (facingDirection)
                {
                    case PushDirection.Left:
                        keep = -sign * dy > 0;
                        break;
                    case PushDirection.Right:
                        keep = sign * dy > 0;
                        break;
                    case PushDirection.Up:
                        keep = -sign * dx > 0;
                        break;
                    case PushDirection.Down:
                        keep = sign * dx > 0;
                        break;
                    default:
                        keep = true;
                        break;
                }

                if (keep)
                    lines.Add(new Line(last, current));

                last = current;
            }

            return lines;
        }
    }
}
