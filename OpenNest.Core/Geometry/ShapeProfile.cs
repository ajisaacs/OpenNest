using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Geometry
{
    public class ShapeProfile
    {
        public ShapeProfile(Shape shape)
        {
            Update(shape.Entities);
        }

        public ShapeProfile(List<Entity> entities)
        {
            Update(entities);
        }

        private ShapeProfile()
        {
        }

        /// <summary>A profile of shapes already built, for callers that need them too; at least one.</summary>
        public static ShapeProfile FromShapes(List<Shape> shapes)
        {
            var profile = new ShapeProfile();
            profile.Update(shapes);
            return profile;
        }

        private void Update(List<Entity> entities) => Update(ShapeBuilder.GetShapes(entities));

        private void Update(List<Shape> shapes)
        {
            Perimeter = shapes[0];
            Cutouts = new List<Shape>();

            for (var i = 1; i < shapes.Count; i++)
            {
                var bb = shapes[i].BoundingBox;
                var perimBB = Perimeter.BoundingBox;
                // An etch mark is never the perimeter while a cut contour is there, however large
                // (a frame or boxed label drawn round the part).
                var mark = IsMark(shapes[i]);
                var perimeterIsMark = IsMark(Perimeter);

                if (mark != perimeterIsMark ? perimeterIsMark : bb.Width * bb.Length > perimBB.Width * perimBB.Length)
                {
                    Cutouts.Add(Perimeter);
                    Perimeter = shapes[i];
                }
                else
                {
                    Cutouts.Add(shapes[i]);
                }
            }
        }

        public Shape Perimeter { get; set; }

        public List<Shape> Cutouts { get; set; }

        /// <summary>
        /// Ensures CNC-standard winding: perimeter CW (kerf left = outward),
        /// cutouts CCW (kerf left = inward). Reverses contours in-place as needed.
        /// </summary>
        public void NormalizeWinding()
        {
            EnsureWinding(Perimeter, RotationType.CW);

            foreach (var cutout in Cutouts)
                EnsureWinding(cutout, RotationType.CCW);
        }

        /// <summary>
        /// Returns the entities in normalized winding order (perimeter first, then cutouts).
        /// </summary>
        public List<Entity> ToNormalizedEntities()
        {
            NormalizeWinding();
            var result = new List<Entity>(Perimeter.Entities);

            foreach (var cutout in Cutouts)
                result.AddRange(cutout.Entities);

            return result;
        }

        /// <summary>
        /// Convenience method: builds a ShapeProfile from raw entities,
        /// normalizes winding, and returns the corrected entity list.
        /// </summary>
        public static List<Entity> NormalizeEntities(IEnumerable<Entity> entities)
        {
            var cloned = entities.CloneAll();
            // Break cuts are open and their direction says which side is scrap: never re-chain or
            // re-wind them. They follow the contours, in their original order.
            var breakCuts = cloned.Where(e => e.Layer == SpecialLayers.Break).ToList();
            if (breakCuts.Count > 0)
                cloned.RemoveAll(e => e.Layer == SpecialLayers.Break);
            var profile = new ShapeProfile(cloned);
            var result = profile.ToNormalizedEntities();
            result.AddRange(breakCuts);
            return result;
        }

        private static bool IsMark(Shape shape) =>
            shape.Entities.Count > 0 && shape.Entities.All(e => SpecialLayers.IsMark(e.Layer));

        private static void EnsureWinding(Shape shape, RotationType desired)
        {
            var poly = shape.ToPolygon();

            if (poly != null && poly.Vertices.Count >= 3 && poly.RotationDirection() != desired)
            {
                shape.Reverse();
            }
        }
    }
}
