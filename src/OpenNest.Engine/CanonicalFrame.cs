using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine
{
    /// <summary>
    /// Produces transient canonical (MBR-axis-aligned) copies of drawings for engine consumption
    /// and un-rotates placed parts back to the drawing's original frame.
    /// </summary>
    public static class CanonicalFrame
    {
        // Maps each canonical copy to the drawing it was ultimately copied from, so caches keyed
        // by drawing identity hit across the transient copies each fill makes.
        private static readonly ConditionalWeakTable<Drawing, Drawing> sourceOf = new();

        /// <summary>
        /// Returns the drawing a canonical copy was made from (following copies of copies back to
        /// the root), or <paramref name="drawing"/> itself when it is not a canonical copy.
        /// </summary>
        internal static Drawing SourceOf(Drawing drawing)
        {
            if (drawing == null)
                return null;

            return sourceOf.TryGetValue(drawing, out var root) ? root : drawing;
        }

        /// <summary>
        /// Returns a new Drawing whose Program geometry is rotated to the canonical frame.
        /// The source drawing is not mutated.
        /// </summary>
        public static Drawing AsCanonicalCopy(Drawing drawing)
        {
            if (drawing == null)
                return null;

            var angle = drawing.Source?.Angle ?? 0.0;

            // Clone program (never mutate the source).
            var pgm =
                (drawing.Program.Clone() as OpenNest.CNC.Program) ?? new OpenNest.CNC.Program();

            // The turn moves every code but not the origin the first cut starts from.
            if (GetsALeadingRapid(drawing))
                pgm.Codes.Insert(0, new RapidMove(0, 0));
            if (!Tolerance.IsEqualTo(angle, 0))
                pgm.Rotate(angle, pgm.BoundingBox().Center);

            var copy = new Drawing(drawing.Name ?? string.Empty, pgm)
            {
                Color = drawing.Color,
                Constraints = drawing.Constraints,
                Material = drawing.Material,
                Priority = drawing.Priority,
                Customer = drawing.Customer,
                IsCutOff = drawing.IsCutOff,
                Library = drawing.Library,
                Source = new SourceInfo
                {
                    Path = drawing.Source?.Path,
                    Offset = drawing.Source?.Offset ?? new Vector(0, 0),
                    Angle = 0.0,
                },
            };
            sourceOf.AddOrUpdate(copy, SourceOf(drawing));
            return copy;
        }

        /// <summary>
        /// True when the drawing's canonical copy is turned and its program's first move cuts, so
        /// it starts at the origin with no rapid to say so. Nests converted from other software
        /// have such programs; imported drawings start with a rapid.
        /// </summary>
        internal static bool GetsALeadingRapid(Drawing drawing) =>
            !Tolerance.IsEqualTo(drawing.Source?.Angle ?? 0.0, 0)
            && drawing.Program?.Codes.FirstOrDefault(code => code is Motion or SubProgramCall)
                is LinearMove or ArcMove;

        /// <summary>
        /// Rebinds canonical-frame placed parts to the original drawing while preserving each
        /// part's world footprint.
        ///
        /// <see cref="Part.Rotation"/> is cumulative: it includes the rotation already baked into
        /// the drawing's program. The canonical copy carries original + sourceAngle, so a canonical
        /// part's rotation minus the original program's rotation is exactly the rotation (engine
        /// rotation plus sourceAngle) that turns the original into the same shape. Each part is
        /// rebuilt from the original at that rotation and translated to sit where the canonical
        /// part did. Rotating a finished part about its Location instead would shift it out of place.
        /// </summary>
        public static List<Part> RebindToOriginal(List<Part> canonicalParts, Drawing original)
        {
            if (canonicalParts == null || canonicalParts.Count == 0)
                return canonicalParts;

            var baseRotation = original.Program.Rotation;
            // The rapid the canonical copy was given puts the origin in its box.
            var boxHoldsOrigin = GetsALeadingRapid(original);
            for (var i = 0; i < canonicalParts.Count; i++)
            {
                var canonical = canonicalParts[i];
                var rebound = Part.CreateAtOrigin(
                    original,
                    Angle.NormalizeRad(canonical.Rotation - baseRotation)
                );
                var corner = rebound.BoundingBox.Location;
                if (boxHoldsOrigin)
                    corner = new Vector(
                        System.Math.Min(corner.X, rebound.Location.X),
                        System.Math.Min(corner.Y, rebound.Location.Y));
                rebound.Offset(canonical.BoundingBox.Location - corner);
                rebound.UpdateBounds();
                canonicalParts[i] = rebound;
            }

            return canonicalParts;
        }

        /// <summary>
        /// Composes the source drawing's canonical angle onto each placed part so the
        /// returned list is in the drawing's original (visible) frame.
        ///
        /// Derivation: let sourceAngle = S (rotation mapping source -> canonical).
        /// Canonical part at rotation R shows visible orientation R.
        /// Source part at rotation R' shows visible orientation R' + (-S), because the
        /// source geometry is already rotated by -S relative to canonical.
        /// Setting equal gives R' = R + S, so we ADD sourceAngle to each placed part.
        ///
        /// Rotation is performed around the part's Location so its placement position is preserved;
        /// only the orientation composes.
        /// </summary>
        public static List<Part> FromCanonical(List<Part> placed, double sourceAngle)
        {
            if (placed == null || placed.Count == 0)
                return placed;
            if (Tolerance.IsEqualTo(sourceAngle, 0))
                return placed;

            foreach (var p in placed)
                p.Rotate(sourceAngle, p.Location);

            return placed;
        }
    }
}
