using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// Holes too small to laser cut in their material, and the etched center cross that marks one
    /// for drilling instead. A laser cannot cut a clean hole whose diameter is under the material
    /// thickness, so the shop drills it at the etched center.
    /// </summary>
    public static class DrillMarks
    {
        /// <summary>The tag on every line of a drill mark.</summary>
        public const string Tag = "DrillMark";

        /// <summary>The name of the layer drill marks are etched on: a mark layer, so they are never cut.</summary>
        public const string LayerName = "ETCH";

        /// <summary>A new, visible <see cref="LayerName"/> layer.</summary>
        public static Layer NewLayer() => new Layer(LayerName)
        {
            Color = Color.Magenta,
            IsVisible = true,
        };

        /// <summary>
        /// The rows of <paramref name="sizes"/> whose diameter is less than
        /// <paramref name="thickness"/>; none when the thickness is not known (zero or less).
        /// </summary>
        public static IReadOnlyList<HoleSize> TooSmall(IEnumerable<HoleSize> sizes, double thickness)
        {
            if (sizes == null || !(thickness > 0) || double.IsInfinity(thickness))
                return Array.Empty<HoleSize>();
            return sizes.Where(s => IsTooSmall(s.Diameter, thickness)).ToList();
        }

        /// <summary>True when a hole of <paramref name="diameter"/> is under <paramref name="thickness"/>.</summary>
        public static bool IsTooSmall(double diameter, double thickness) =>
            thickness > 0 && diameter < thickness - Tolerance.Epsilon;

        /// <summary>
        /// A cross on <paramref name="center"/> as wide as the hole: one line along X and one
        /// along Y, each <paramref name="diameter"/> long, on <paramref name="layer"/> (a new
        /// <see cref="LayerName"/> layer when null) and tagged <see cref="Tag"/>.
        /// </summary>
        public static List<Line> CenterMark(Vector center, double diameter, Layer layer = null)
        {
            layer ??= NewLayer();
            var half = diameter / 2;
            return new List<Line>
            {
                Mark(new Vector(center.X - half, center.Y), new Vector(center.X + half, center.Y), layer),
                Mark(new Vector(center.X, center.Y - half), new Vector(center.X, center.Y + half), layer),
            };
        }

        /// <summary>
        /// Marks every round hole of <paramref name="sizes"/> for drilling: its entities become
        /// display-only in <paramref name="roles"/>, so they stay on screen but are never cut, and
        /// a <see cref="CenterMark"/> for each is added to <paramref name="entities"/>, on the
        /// entities' own <see cref="LayerName"/> layer when they have one. Keyed holes are
        /// skipped: a drill cannot make their key. Returns how many holes were marked.
        /// </summary>
        public static int Apply(List<Entity> entities, IDictionary<Guid, EntityRole> roles, IEnumerable<HoleSize> sizes)
        {
            ArgumentNullException.ThrowIfNull(entities);
            ArgumentNullException.ThrowIfNull(roles);
            if (sizes == null)
                return 0;

            var layer = entities.Select(e => e.Layer)
                .FirstOrDefault(l => string.Equals(l?.Name, LayerName, StringComparison.OrdinalIgnoreCase))
                ?? NewLayer();

            var count = 0;
            foreach (var size in sizes.Where(s => !s.IsKeyed))
            {
                foreach (var id in size.EntityIds)
                    roles[id] = EntityRole.Display;
                foreach (var center in size.Centers)
                {
                    entities.AddRange(CenterMark(center, size.Diameter, layer));
                    count++;
                }
            }
            return count;
        }

        private static Line Mark(Vector start, Vector end, Layer layer) =>
            new Line(start, end)
            {
                Layer = layer,
                Color = layer.Color,
                Tag = Tag,
            };
    }
}
