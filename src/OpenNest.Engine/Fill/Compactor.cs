using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.Fill
{
    /// <summary>
    /// Pushes a group of parts left and down to close gaps after placement.
    /// Uses the same directional-distance logic as PlateView.PushSelected
    /// but operates on Part objects directly.
    /// </summary>
    public static class Compactor
    {
        /// <summary>
        /// The plate's clamp keep-outs (zones grown square by the clamp clearance) as static push
        /// obstacles (C1), held at zero spacing rather than the part spacing. Unlike ordinary already-overlapping parts,
        /// a clamp stays a wall even when a selected member straddles it: dropping it would
        /// let other clear members move into the zone. Empty zone lists change every
        /// caller's arithmetic by nothing (C2).
        /// </summary>
        private static ObstacleSet ZoneObstacles(Plate plate) =>
            new(Jobs.InteractiveClamps.ObstacleParts(plate), 0);

        /// <summary>
        /// Pushes movingParts to the first contact with the work-area edge, another part, a
        /// clamp keep-out or, on an outlined sheet, the edge of its usable material. A part
        /// that already overlaps another is not held by the material it is in, only by that
        /// part's walls still ahead of it, such as the far side of a cutout. One that starts
        /// closer than the part spacing can slide along or away but never gets closer.
        /// </summary>
        public static double Push(List<Part> movingParts, Plate plate, PushDirection direction) =>
            Push(movingParts, plate, SpatialQuery.DirectionToOffset(direction, 1.0));

        /// <summary>
        /// Pushes movingParts along an arbitrary angle (radians, 0 = right, π/2 = up).
        /// </summary>
        public static double Push(List<Part> movingParts, Plate plate, double angle) =>
            Push(movingParts, plate, new Vector(PortableMath.Cos(angle), PortableMath.Sin(angle)));

        private static double Push(List<Part> movingParts, Plate plate, Vector direction) =>
            Push(movingParts, plate, direction, Jobs.InteractiveOutline.Of(plate));

        private static double Push(List<Part> movingParts, Plate plate, Vector direction,
            Jobs.InteractiveOutline outline)
        {
            var obstacleParts = plate.Parts.Where(p => !movingParts.Contains(p)).ToList();
            var contours = new Dictionary<Part, NativeContours>();
            var startGaps = new Dictionary<(Part Moving, Part Obstacle), double>();
            foreach (var obstacle in obstacleParts)
                foreach (var moving in movingParts)
                    if (GapInsideSpacing(moving, obstacle, plate.PartSpacing, contours) is { } gap)
                        startGaps.Add((moving, obstacle), gap);

            return Push(movingParts, plate.WorkArea(), direction, outline,
                new ObstacleSet(obstacleParts, plate.PartSpacing) { StartGaps = startGaps },
                ZoneObstacles(plate));
        }

        // Material this far apart less than the spacing still counts as resting at it: a gap
        // between arcs is measured up to two chord tolerances short.
        private const double RestingSlack = 4 * NativeContours.ChordTolerance;

        /// <summary>The gap between two parts that start closer than the spacing, zero for ones
        /// that touch and negative for ones that share material. Null for parts the spacing
        /// already separates.</summary>
        private static double? GapInsideSpacing(Part moving, Part obstacle, double spacing,
            Dictionary<Part, NativeContours> contours)
        {
            if (SharesMaterial(obstacle, moving))
                return -1;
            if (obstacle.BaseDrawing.IsCutOff
                || !SpacingBounds(moving.BoundingBox, spacing).Intersects(obstacle.BoundingBox)
                || Contours(moving, contours) is not { } movingContours
                || Contours(obstacle, contours) is not { } obstacleContours)
                return null;

            var gap = movingContours.GapTo(obstacleContours, spacing, out _);
            return gap < spacing ? gap : null;
        }

        /// <summary>The plate's other parts that no moving part overlaps.</summary>
        private static List<Part> ClearOf(List<Part> movingParts, Plate plate) =>
            plate.Parts
                .Where(p => !movingParts.Contains(p)
                    && !movingParts.Any(moving => SharesMaterial(p, moving)))
                .ToList();

        /// <summary>
        /// Moves movingParts one repeat step along <paramref name="direction"/>: the
        /// distance at which a copy left behind would sit at the plate's part spacing,
        /// measured on the parts' geometry like a fill's copy distance, so shapes that
        /// nest into their own copy step less than their size. Unlike a push it always
        /// moves the full step, like a nudge: it ignores the work-area edge and other
        /// parts, so it can land off the plate or on a part. Returns the distance moved.
        /// </summary>
        public static double Step(List<Part> movingParts, Plate plate, PushDirection direction)
        {
            if (movingParts.Count == 0)
                return 0;

            var pattern = new Pattern();
            pattern.Parts.AddRange(movingParts);
            pattern.UpdateBounds();
            var axis = SpatialQuery.IsHorizontalDirection(direction)
                ? NestDirection.Horizontal
                : NestDirection.Vertical;
            var step = new FillLinear(plate.WorkArea(), plate.PartSpacing).CopyDistance(pattern, axis);
            if (!double.IsFinite(step) || step <= 0)
                return 0;

            var offset = SpatialQuery.DirectionToOffset(direction, step);
            foreach (var part in movingParts)
                part.Offset(offset);
            return step;
        }

        /// <summary>
        /// Pushes movingParts along an arbitrary angle (radians, 0 = right, π/2 = up).
        /// </summary>
        public static double Push(
            List<Part> movingParts,
            List<Part> obstacleParts,
            Box workArea,
            double partSpacing,
            Vector direction
        ) => Push(movingParts, workArea, direction, new ObstacleSet(obstacleParts, partSpacing));

        /// <summary>
        /// Pushes movingParts to the first contact with the work-area edge or an obstacle,
        /// keeping each obstacle set's own spacing.
        /// </summary>
        internal static double Push(
            List<Part> movingParts,
            Box workArea,
            Vector direction,
            params ObstacleSet[] obstacleSets
        ) => Push(movingParts, workArea, direction, null, obstacleSets);

        /// <summary>As the push above, also stopping at the walls of an outlined sheet
        /// (<paramref name="outline"/>; null for none).</summary>
        private static double Push(
            List<Part> movingParts,
            Box workArea,
            Vector direction,
            Jobs.InteractiveOutline outline,
            params ObstacleSet[] obstacleSets
        )
        {
            var opposite = -direction;
            var distance = double.MaxValue;

            foreach (var moving in movingParts)
            {
                var edgeDist = SpatialQuery.EdgeDistance(moving.BoundingBox, workArea, direction);
                if (edgeDist <= 0)
                    distance = 0;
                else if (edgeDist < distance)
                    distance = edgeDist;

                foreach (var set in obstacleSets)
                    distance = set.Travel(moving, direction, opposite, distance);

                if (outline != null)
                    distance = outline.Travel(moving, direction, distance);
            }

            if (distance < double.MaxValue && distance > 0)
            {
                var offset = direction * distance;
                foreach (var moving in movingParts)
                    moving.Offset(offset);
                return distance;
            }

            return 0;
        }

        /// <summary>
        /// Obstacles kept at one spacing, with their bounds and spacing-offset contours
        /// cached for one push.
        /// </summary>
        internal sealed class ObstacleSet
        {
            private readonly List<Part> parts;
            private readonly Box[] spacingBoxes;
            private readonly List<Entity>[] entities;
            private readonly double halfSpacing;

            public ObstacleSet(List<Part> parts, double spacing)
            {
                this.parts = parts;
                Spacing = System.Math.Max(0, spacing);
                halfSpacing = Spacing / 2;
                Boxes = new Box[parts.Count];
                spacingBoxes = new Box[parts.Count];
                entities = new List<Entity>[parts.Count];
                for (var i = 0; i < parts.Count; i++)
                {
                    Boxes[i] = parts[i].BoundingBox;
                    spacingBoxes[i] = SpacingBounds(Boxes[i], halfSpacing);
                }
            }

            public double Spacing { get; }

            public Box[] Boxes { get; }

            /// <summary>The gap of each pair that starts closer than the spacing, negative for
            /// one that shares material. Null except for a push on the plate.</summary>
            public Dictionary<(Part Moving, Part Obstacle), double> StartGaps { get; init; }

            /// <summary>The shorter of <paramref name="distance"/> and how far
            /// <paramref name="moving"/> travels before it comes within the spacing.</summary>
            public double Travel(Part moving, Vector direction, Vector opposite, double distance)
            {
                var movingBox = moving.BoundingBox;
                List<Entity> movingEntities = null;

                // Check if any obstacle is inside the moving part — only then
                // do we need cutout entities on the moving part.
                var needCutouts = false;
                for (var i = 0; i < Boxes.Length; i++)
                {
                    if (movingBox.Contains(Boxes[i]))
                    {
                        needCutouts = true;
                        break;
                    }
                }

                // Broad-phase bounds must enclose the spacing-offset contours.
                // Raw bounds can miss near passes and overestimate the safe travel.
                var movingSpacingBox = SpacingBounds(movingBox, halfSpacing);
                for (var i = 0; i < Boxes.Length; i++)
                {
                    var obstacleSpacingBox = spacingBoxes[i];
                    var reverseGap = SpatialQuery.DirectionalGap(
                        movingSpacingBox,
                        obstacleSpacingBox,
                        opposite
                    );
                    // An obstacle wholly behind the moving part, its bounds touching
                    // included, can only fall further behind. A part placed exactly at the
                    // spacing touches its neighbor's offset contour, and rounding in that
                    // contact can make the slide kernel block the push away from it.
                    if (IsBehind(reverseGap))
                        continue;

                    var gap = SpatialQuery.DirectionalGap(
                        movingSpacingBox,
                        obstacleSpacingBox,
                        direction
                    );
                    if (gap >= distance)
                        continue;

                    if (
                        !SpatialQuery.PerpendicularOverlap(
                            movingSpacingBox,
                            obstacleSpacingBox,
                            direction
                        )
                    )
                        continue;

                    if (StartGaps != null
                        && StartGaps.TryGetValue((moving, parts[i]), out var startGap))
                    {
                        distance = System.Math.Min(distance,
                            TravelFromInsideSpacing(moving, parts[i], direction, startGap));
                        continue;
                    }

                    if (StartGaps != null)
                    {
                        movingEntities ??= needCutouts
                            ? PartGeometry.GetPushEntities(moving, halfSpacing)
                            : PartGeometry.GetPushPerimeterEntities(moving, halfSpacing);
                        entities[i] ??= PartGeometry.GetPushEntities(parts[i], halfSpacing);
                        distance = System.Math.Min(distance,
                            Slide(movingEntities, entities[i], direction, startsOverlapped: false));
                        continue;
                    }

                    movingEntities ??=
                        halfSpacing > 0
                            ? (
                                needCutouts
                                    ? PartGeometry.GetOffsetPartEntities(moving, halfSpacing)
                                    : PartGeometry.GetOffsetPerimeterEntities(moving, halfSpacing)
                            )
                            : (
                                needCutouts
                                    ? PartGeometry.GetPartEntities(moving)
                                    : PartGeometry.GetPerimeterEntities(moving)
                            );

                    // A moving part can be inside an obstacle's cutout. Omitting that
                    // loop would let it cross the inner wall before seeing the perimeter.
                    entities[i] ??=
                        halfSpacing > 0
                            ? PartGeometry.GetOffsetPartEntities(parts[i], halfSpacing)
                            : PartGeometry.GetPartEntities(parts[i]);

                    // Contacts left by a previous push only block directions that would
                    // push material into material; the kernel classifies them.
                    var d = SpatialQuery.DirectionalDistance(
                        movingEntities,
                        entities[i],
                        direction
                    );

                    if (d < distance)
                        distance = d;
                }

                return distance;
            }

            /// <summary>How far <paramref name="moving"/> travels before it comes within the
            /// spacing of a wall of <paramref name="obstacle"/> it was clear of, or, when the two
            /// start apart, closer than <paramref name="startGap"/> to any of it.</summary>
            private double TravelFromInsideSpacing(Part moving, Part obstacle, Vector direction,
                double startGap)
            {
                var toNewWall = SlideAround(
                    moving, obstacle, halfSpacing, direction, startsOverlapped: true);
                if (startGap < 0)
                    return toNewWall;

                // Just under the gap, so the walls it was measured to do not count as touching.
                var held = System.Math.Max(0, startGap - RestingSlack) / 2;
                var toHeldGap = SlideAround(
                    moving, obstacle, held, direction, startsOverlapped: false);
                // Taking up that slack is no travel: repeated pushes would creep closer.
                return toHeldGap <= 2 * RestingSlack ? 0 : System.Math.Min(toNewWall, toHeldGap);
            }

            /// <summary>The travel between two parts grown by <paramref name="offset"/>, where a
            /// cutout too small for the other part is only a gap in the material it
            /// crosses.</summary>
            private static double SlideAround(Part moving, Part obstacle, double offset,
                Vector direction, bool startsOverlapped) =>
                Slide(
                    PartGeometry.GetPushEntities(moving, offset, obstacle),
                    PartGeometry.GetPushEntities(obstacle, offset, moving),
                    direction, startsOverlapped);

            private static double Slide(List<Entity> moving, List<Entity> stationary,
                Vector direction, bool startsOverlapped) =>
                SpatialQuery.DirectionalDistance(moving, stationary, direction,
                    new SlideContactClassifier(moving, stationary)
                    {
                        StartsOverlapped = startsOverlapped,
                        PassesGrazes = true,
                    });
        }

        /// <summary>True when an obstacle's bounds end at or behind the moving bounds'
        /// trailing side (<paramref name="reverseGap"/> measured against the push).</summary>
        private static bool IsBehind(double reverseGap) => reverseGap >= -Tolerance.Epsilon;

        private static Box SpacingBounds(Box box, double spacing)
        {
            return new Box(
                box.Left - spacing,
                box.Bottom - spacing,
                box.Length + 2 * spacing,
                box.Width + 2 * spacing
            );
        }

        private static bool SharesMaterial(Part first, Part second)
        {
            if (!first.BoundingBox.Intersects(second.BoundingBox))
                return false;

            // Part.Intersects compares outer perimeters only, overcuts included. A valid insert
            // in a cutout must remain an obstacle, not be treated as already overlapping.
            var a = new ShapeProfile(PartGeometry.GetPushEntities(first, 0));
            var b = new ShapeProfile(PartGeometry.GetPushEntities(second, 0));
            return Collision.HasOverlap(
                a.Perimeter.ToPolygonWithTolerance(0.001),
                b.Perimeter.ToPolygonWithTolerance(0.001),
                a.Cutouts.Select(hole => hole.ToPolygonWithTolerance(0.001)).ToList(),
                b.Cutouts.Select(hole => hole.ToPolygonWithTolerance(0.001)).ToList());
        }

        public static double Push(
            List<Part> movingParts,
            List<Part> obstacleParts,
            Box workArea,
            double partSpacing,
            PushDirection direction
        )
        {
            var vector = SpatialQuery.DirectionToOffset(direction, 1.0);
            return Push(movingParts, obstacleParts, workArea, partSpacing, vector);
        }

        /// <summary>
        /// Pushes movingParts using bounding-box distances only (no geometry lines).
        /// Much faster but less precise — use as a coarse positioning pass before
        /// a full geometry Push.
        /// </summary>
        public static double PushBoundingBox(
            List<Part> movingParts,
            Plate plate,
            PushDirection direction
        ) => PushBoundingBox(movingParts, plate, direction, null);

        private static double PushBoundingBox(
            List<Part> movingParts,
            Plate plate,
            PushDirection direction,
            Jobs.InteractiveOutline outline
        )
        {
            var obstacleParts = ClearOf(movingParts, plate);
            var zones = ZoneObstacles(plate);

            return PushBoundingBox(
                movingParts,
                plate.WorkArea(),
                direction,
                outline ?? Jobs.InteractiveOutline.Of(plate),
                (BoundingBoxes(obstacleParts), plate.PartSpacing),
                (zones.Boxes, zones.Spacing)
            );
        }

        public static double PushBoundingBox(
            List<Part> movingParts,
            List<Part> obstacleParts,
            Box workArea,
            double partSpacing,
            PushDirection direction
        ) => PushBoundingBox(movingParts, workArea, direction, null, (BoundingBoxes(obstacleParts), partSpacing));

        private static Box[] BoundingBoxes(List<Part> parts)
        {
            var boxes = new Box[parts.Count];
            for (var i = 0; i < parts.Count; i++)
                boxes[i] = parts[i].BoundingBox;
            return boxes;
        }

        private static double PushBoundingBox(
            List<Part> movingParts,
            Box workArea,
            PushDirection direction,
            Jobs.InteractiveOutline outline,
            params (Box[] Boxes, double Spacing)[] obstacleSets
        )
        {
            var opposite = SpatialQuery.OppositeDirection(direction);
            var isHorizontal = SpatialQuery.IsHorizontalDirection(direction);
            var vector = SpatialQuery.DirectionToOffset(direction, 1.0);
            var distance = double.MaxValue;

            foreach (var moving in movingParts)
            {
                var edgeDist = SpatialQuery.EdgeDistance(moving.BoundingBox, workArea, direction);
                if (edgeDist <= 0)
                    distance = 0;
                else if (edgeDist < distance)
                    distance = edgeDist;

                var movingBox = moving.BoundingBox;

                foreach (var (obstacleBoxes, spacing) in obstacleSets)
                {
                    for (var i = 0; i < obstacleBoxes.Length; i++)
                    {
                        var reverseGap = SpatialQuery.DirectionalGap(
                            movingBox,
                            obstacleBoxes[i],
                            opposite
                        );
                        if (IsBehind(reverseGap))
                            continue;

                        // An obstacle beside the path but nearer than the spacing blocks
                        // too: passing it would leave the boxes closer than the spacing.
                        // One exactly at the spacing is slid along.
                        var sideGap = isHorizontal
                            ? System.Math.Max(movingBox.Bottom - obstacleBoxes[i].Top,
                                obstacleBoxes[i].Bottom - movingBox.Top)
                            : System.Math.Max(movingBox.Left - obstacleBoxes[i].Right,
                                obstacleBoxes[i].Left - movingBox.Right);

                        if (sideGap >= (spacing > 0 ? spacing - Tolerance.Epsilon : 0))
                            continue;

                        var gap = SpatialQuery.DirectionalGap(movingBox, obstacleBoxes[i], direction);
                        var d = gap - spacing - 0.002;
                        if (d < 0)
                            d = 0;
                        if (d < distance)
                            distance = d;
                    }
                }

                // An outlined sheet's edge is a wall for the box, as the work area is.
                if (outline != null)
                    distance = outline.Travel(movingBox, vector, distance);
            }

            if (distance < double.MaxValue && distance > 0)
            {
                var offset = SpatialQuery.DirectionToOffset(direction, distance);
                foreach (var moving in movingParts)
                    moving.Offset(offset);
                return distance;
            }

            return 0;
        }

        /// <summary>
        /// Settles a copied placement against the plate. <see cref="SettleOrder.ClosestToCorner"/>
        /// tries both axis orders and keeps the group closest to the quadrant's work-area
        /// corner; the other orders push along the named axis first. A coarse box pass
        /// runs only when no moving box starts inside an existing part's box. A group that starts
        /// on a part leaves the side it is in and stops at that part's walls ahead, so it can
        /// end inside the spacing or still on the part: an order that keeps the part spacing
        /// always beats one that does not, and a named order that does not falls back to the
        /// other one. When no order keeps it, the group first backs off the other way, out of a
        /// cutout's near side, and settles from there. With
        /// <paramref name="boundingBoxesOnly"/> every push uses bounding boxes alone, so the
        /// group stops at the part spacing from obstacles' boxes, never nesting into their shapes.
        /// </summary>
        public static void SettlePlacement(
            List<Part> movingParts,
            Plate plate,
            PushDirection horizontal,
            PushDirection vertical,
            int maxIterations = 20,
            SettleOrder order = SettleOrder.ClosestToCorner,
            bool boundingBoxesOnly = false
        )
        {
            if (movingParts.Count == 0)
                return;

            var workArea = plate.WorkArea();
            // Built once: every push of every trial meets the same walls.
            var outline = Jobs.InteractiveOutline.Of(plate);
            var skipBoxes = boundingBoxesOnly || movingParts.Any(moving =>
                plate.Parts.Any(obstacle => moving.BoundingBox.Intersects(obstacle.BoundingBox))
            );
            double PushOnce(List<Part> trial, PushDirection direction) => boundingBoxesOnly
                ? PushBoundingBox(trial, plate, direction, outline)
                : Push(trial, plate,
                    SpatialQuery.DirectionToOffset(direction, 1.0), outline);
            var bestScore = double.MaxValue;
            var bestKeepsSpacing = false;
            Vector[] best = null;
            // A named order's opposite comes last, tried only when the named one ends too close.
            var firstAxes = order switch
            {
                SettleOrder.HorizontalFirst => new[] { horizontal, vertical },
                SettleOrder.VerticalFirst => new[] { vertical, horizontal },
                _ => new[] { horizontal, vertical },
            };
            var fallbacks = order == SettleOrder.ClosestToCorner ? 0 : 1;

            var away = SpatialQuery.OppositeDirection(horizontal);
            var up = SpatialQuery.OppositeDirection(vertical);
            var backOffs = new[]
            {
                new[] { away }, new[] { up }, new[] { away, up }, new[] { up, away },
            };

            for (var attempt = 0; attempt < firstAxes.Length + backOffs.Length; attempt++)
            {
                var backOff = attempt < firstAxes.Length
                    ? null : backOffs[attempt - firstAxes.Length];
                if (backOff != null && (boundingBoxesOnly || bestKeepsSpacing))
                    break;

                var isFallback = backOff == null && attempt >= firstAxes.Length - fallbacks;
                if (isFallback && bestKeepsSpacing)
                    continue;

                var first = firstAxes[backOff == null ? attempt : 0];
                var second = first == horizontal ? vertical : horizontal;
                var trial = movingParts.Select(p => (Part)p.Clone()).ToList();
                foreach (var direction in backOff ?? [])
                    PushOnce(trial, direction);
                if (!skipBoxes)
                {
                    PushBoundingBox(trial, plate, first, outline);
                    PushBoundingBox(trial, plate, second, outline);
                }

                for (var i = 0; i < maxIterations; i++)
                {
                    var moved = PushOnce(trial, first) + PushOnce(trial, second);
                    if (moved < 0.01)
                        break;
                }

                var bounds = trial.GetBoundingBox();
                var dx = horizontal == PushDirection.Left
                    ? bounds.Left - workArea.Left : workArea.Right - bounds.Right;
                var dy = vertical == PushDirection.Down
                    ? bounds.Bottom - workArea.Bottom : workArea.Top - bounds.Top;
                var score = dx * dx + dy * dy;
                var keepsSpacing = KeepsSpacing(trial, movingParts, plate);
                if (backOff != null && !keepsSpacing)
                    continue;
                if (best == null || (keepsSpacing && !bestKeepsSpacing)
                    || (!isFallback && keepsSpacing == bestKeepsSpacing && score < bestScore))
                {
                    bestScore = score;
                    bestKeepsSpacing = keepsSpacing;
                    best = trial.Select(p => p.Location).ToArray();
                }
            }

            for (var i = 0; i < movingParts.Count; i++)
                movingParts[i].Location = best[i];
        }

        /// <summary>
        /// True when no settled part shares material with a placed part or sits closer to it
        /// than the plate's part spacing, measured as the spacing review measures it.
        /// </summary>
        private static bool KeepsSpacing(List<Part> settled, List<Part> movingParts, Plate plate)
        {
            var spacing = plate.PartSpacing;
            if (!Diagnostics.PartSpacingReview.Enforces(spacing))
                return !settled.Any(part => plate.Parts.Any(placed => !movingParts.Contains(placed)
                    && !settled.Contains(placed) && SharesMaterial(placed, part)));

            var contours = new Dictionary<Part, NativeContours>();
            foreach (var part in settled)
            {
                var reach = SpacingBounds(part.BoundingBox, spacing);
                foreach (var obstacle in plate.Parts)
                {
                    if (obstacle.BaseDrawing.IsCutOff || movingParts.Contains(obstacle)
                        || settled.Contains(obstacle) || !reach.Intersects(obstacle.BoundingBox))
                        continue;
                    if (Contours(part, contours) is { } moved && Contours(obstacle, contours) is { } placed
                        && moved.TooClose(placed, spacing))
                        return false;
                }
            }

            return true;
        }

        /// <summary>A part's world-space material; null when it has no closed perimeter.</summary>
        private static NativeContours Contours(Part part, Dictionary<Part, NativeContours> cache)
        {
            if (cache.TryGetValue(part, out var cached))
                return cached;

            var entities = PartGeometry.GetPartEntities(part);
            var profile = entities.Count == 0 ? null : new ShapeProfile(entities);
            var contours = profile?.Perimeter == null ? null : NativeContours.Of(profile, new Vector(0, 0));
            cache[part] = contours;
            return contours;
        }

        /// <summary>
        /// Repeatedly pushes parts left then down until total movement per
        /// iteration falls below the given threshold.
        /// </summary>
        public static void Settle(
            List<Part> parts,
            Box workArea,
            double partSpacing,
            double threshold = 0.01,
            int maxIterations = 20
        )
        {
            if (parts.Count < 2)
                return;

            var noObstacles = new List<Part>();

            for (var i = 0; i < maxIterations; i++)
            {
                var moved = 0.0;
                moved += Push(parts, noObstacles, workArea, partSpacing, PushDirection.Left);
                moved += Push(parts, noObstacles, workArea, partSpacing, PushDirection.Down);

                if (moved < threshold)
                    break;
            }
        }

        /// <summary>
        /// As <see cref="Settle(List{Part}, Box, double, double, int)"/>, settling inside the
        /// plate's work area with its clamp zones as static obstacles: settling never parks
        /// a part inside a keep-out (C1), and a clear cluster still compacts against zones
        /// like any other obstacle. With no zones this behaves exactly like settling in the
        /// plate's work area (C2).
        /// </summary>
        public static void Settle(
            List<Part> parts,
            Plate plate,
            double threshold = 0.01,
            int maxIterations = 20
        ) => Settle(parts, plate, plate.WorkArea(), threshold, maxIterations);

        /// <summary>Keep a fill group's own work-area bounds while excluding plate clamps.</summary>
        public static void Settle(
            List<Part> parts,
            Plate plate,
            Box workArea,
            double threshold = 0.01,
            int maxIterations = 20
        )
        {
            if (parts.Count < 2)
                return;

            var obstacles = plate.Parts.Where(part => !parts.Contains(part)
                && !part.BaseDrawing.IsCutOff).ToList();
            var zones = Jobs.InteractiveClamps.ObstacleParts(plate);
            var outline = Jobs.InteractiveOutline.Of(plate);

            for (var i = 0; i < maxIterations; i++)
            {
                var moved = 0.0;
                foreach (var direction in new[] { PushDirection.Left, PushDirection.Down })
                    moved += Push(parts, workArea, SpatialQuery.DirectionToOffset(direction, 1.0),
                        outline,
                        new ObstacleSet(obstacles, plate.PartSpacing),
                        new ObstacleSet(zones, 0));

                if (moved < threshold)
                    break;
            }
        }
    }
}
