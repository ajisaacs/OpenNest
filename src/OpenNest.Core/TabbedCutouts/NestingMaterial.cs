using System.Collections.Generic;
using System.Linq;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest
{
    public static class NestingMaterial
    {
        /// <summary>
        /// The footprint nesting and layout validation place parts against: the material
        /// <see cref="ForNestingWithoutMarks"/> keeps, with its perimeter grown over any etch
        /// marks outside it (<see cref="MarkClearance"/>), so no other part covers a label etched
        /// beside its part. Entities with no mark outside their perimeter pass through as
        /// <see cref="ForNestingWithoutMarks"/> returns them.
        /// </summary>
        public static List<Entity> ForNesting(this IEnumerable<Entity> entities)
        {
            var all = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
            return ClearMarks(all.ForNestingWithoutMarks(), all);
        }

        /// <summary>
        /// The material entities parts are made of as the sheet is cut: those
        /// <see cref="SpecialLayers.IsMaterial"/> keeps, except that a tabbed cutout's slug stays
        /// attached while the sheet is cut, so a closed hole with <see cref="SpecialLayers.Tab"/>
        /// spans is dropped and its slug counts as part. Area, overlap diagnostics and cutting
        /// keep the hole. Entities without tab spans pass through unchanged. Support, common
        /// lines and anything else that needs real edges use this rather than
        /// <see cref="ForNesting"/>.
        /// </summary>
        public static List<Entity> ForNestingWithoutMarks(this IEnumerable<Entity> entities)
        {
            var material = entities.Where(e => SpecialLayers.IsMaterial(e.Layer)).ToList();
            if (!material.Exists(e => e.Layer == SpecialLayers.Tab))
                return material;

            var kept = new List<Entity>();
            foreach (var shape in ShapeBuilder.GetShapes(material))
                if (!shape.Entities.Exists(e => e.Layer == SpecialLayers.Tab))
                    kept.AddRange(shape.Entities);
            return kept;
        }

        /// <summary>
        /// <paramref name="material"/> with a tabbed contour closed across its tab. A perimeter
        /// tab stops the cut short of its entry, so a planned outside is an open chain, yet the
        /// part's material still reaches across the gap. Offsetting the open chain gives a
        /// contour that does not close, and the slide kernel blocks every contact against a
        /// boundary it cannot close, freezing the part and its neighbors where they touch.
        /// The trimmed last cut is restored along its own line or arc when the entry lies on
        /// it, which is exact; when the tab swallowed whole entities the gap is bridged by its
        /// chord, as flattening the contour to a polygon closes it. Only a single gap is
        /// closed: material with no open chain is returned unchanged, and so is material with
        /// several gaps (a contour cut in pieces) or a lone line.
        /// </summary>
        internal static List<Entity> ClosedAcrossTab(this List<Entity> material)
        {
            const double tolerance = Tolerance.ChainTolerance;

            // Runs of entities chained end to start in list order. A planned contour is one
            // run; regrouping by shape can split it where its first entity is an arc.
            List<(int First, int Last, Vector Start, Vector End)> open = null;
            for (var i = 0; i < material.Count; i++)
            {
                if (!EntityEndpoints.TryGet(material[i], out var start, out var end))
                    continue;

                var first = i;
                while (end.DistanceTo(start) > tolerance
                    && i + 1 < material.Count
                    && EntityEndpoints.TryGet(material[i + 1], out var nextStart, out var nextEnd)
                    && nextStart.DistanceTo(end) <= tolerance)
                {
                    end = nextEnd;
                    i++;
                }

                if (end.DistanceTo(start) > tolerance)
                    (open ??= new List<(int, int, Vector, Vector)>()).Add((first, i, start, end));
            }

            if (open == null)
                return material;

            // The tab gap runs from the one end no open run starts at to the one start no
            // open run ends at; both must belong to the same chain of runs.
            var tail = -1;
            var head = -1;
            for (var r = 0; r < open.Count; r++)
            {
                var run = open[r];
                if (!open.Exists(other => other.Start.DistanceTo(run.End) <= tolerance))
                {
                    if (tail >= 0)
                        return material;
                    tail = r;
                }

                if (!open.Exists(other => other.End.DistanceTo(run.Start) <= tolerance))
                {
                    if (head >= 0)
                        return material;
                    head = r;
                }
            }

            if (tail < 0 || head < 0)
                return material;

            var at = head;
            for (var steps = 0; at != tail; steps++)
            {
                var from = open[at].End;
                at = open.FindIndex(other => other.Start.DistanceTo(from) <= tolerance);
                if (at < 0 || steps >= open.Count)
                    return material;
            }

            var index = open[tail].Last;
            var last = material[index];
            var gapStart = open[tail].End;
            var gapEnd = open[head].Start;
            var alone = head == tail && open[head].First == index;

            switch (last)
            {
                case Line when alone:
                    return material;

                // A round outside cut as one arc that stops short of its own start.
                case Arc arc when alone && OnCircle(arc, gapEnd, tolerance):
                    material[index] = new Circle(arc.Center, arc.Radius)
                    {
                        Rotation = arc.IsReversed ? RotationType.CW : RotationType.CCW,
                        Layer = arc.Layer,
                    };
                    return material;

                case Arc arc when OnCircle(arc, gapEnd, tolerance):
                    var extended = new Arc(arc.Center, arc.Radius, arc.StartAngle,
                        arc.Center.AngleTo(gapEnd), arc.IsReversed)
                    {
                        Layer = arc.Layer,
                    };
                    var added = extended.SweepAngle() - arc.SweepAngle();
                    if (added > 0 && added < System.Math.PI)
                    {
                        material[index] = extended;
                        return material;
                    }

                    break;

                case Line line when Continues(line, gapEnd, tolerance):
                    material[index] = new Line(line.StartPoint, gapEnd) { Layer = line.Layer };
                    return material;
            }

            material.Insert(index + 1, new Line(gapStart, gapEnd) { Layer = last.Layer });
            return material;
        }

        /// <summary>
        /// <paramref name="material"/> with every contour that runs on past its own start cut
        /// back to it. Some converted drawings overrun a closure by a few hundredths, with or
        /// without a cut back to the start. That leaves the contour open, or two cuts lying on
        /// each other, and the slide kernel blocks a contact it cannot place on one side of the
        /// boundary. The overrun follows a cut that is there already, so the outline is the same.
        /// Material without one is returned unchanged.
        /// </summary>
        internal static List<Entity> WithoutOvercuts(this List<Entity> material)
        {
            for (var first = 0; first < material.Count; first++)
            {
                if (!EntityEndpoints.TryGet(material[first], out var start, out var end))
                    continue;

                // One contour: entities chained end to start in list order.
                var last = first;
                while (end.DistanceTo(start) > Tolerance.ChainTolerance
                    && last + 1 < material.Count
                    && EntityEndpoints.TryGet(
                        material[last + 1], out var nextStart, out var nextEnd)
                    && nextStart.DistanceTo(end) <= Tolerance.ChainTolerance)
                {
                    end = nextEnd;
                    last++;
                    var overrun = CutBackTo(material[last - 1], material[last], sameWay: false);
                    if (overrun != null)
                    {
                        material[last - 1] = overrun;
                        material.RemoveAt(last);
                        last--;
                    }
                }

                if (last > first && end.DistanceTo(start) > Tolerance.ChainTolerance
                    && CutBackTo(material[last], material[first], sameWay: true) is { } closing)
                    material[last] = closing;

                first = last;
            }

            return material;
        }

        /// <summary><paramref name="cut"/> shortened to where <paramref name="other"/>, running
        /// over it, starts (the same way) or ends (back over it). Null when it does not.</summary>
        private static Entity CutBackTo(Entity cut, Entity other, bool sameWay)
        {
            EntityEndpoints.TryGet(cut, out var cutStart, out var cutEnd);
            EntityEndpoints.TryGet(other, out var otherStart, out var otherEnd);
            var to = sameWay ? otherStart : otherEnd;
            if (to.DistanceTo(cutStart) <= Tolerance.ChainTolerance
                || to.DistanceTo(cutEnd) <= Tolerance.ChainTolerance
                || SlideContactGeometry.DistanceTo(cut, to) > Tolerance.ChainTolerance
                || SlideContactGeometry.DistanceTo(other, cutEnd) > Tolerance.ChainTolerance)
                return null;

            switch (cut, other)
            {
                case (Line line, Line over):
                    var along = line.EndPoint - line.StartPoint;
                    var overAlong = over.EndPoint - over.StartPoint;
                    var forward = along.X * overAlong.X + along.Y * overAlong.Y > 0;
                    return forward == sameWay
                        ? new Line(line.StartPoint, to) { Layer = line.Layer }
                        : null;

                case (Arc arc, Arc over) when arc.IsReversed == over.IsReversed == sameWay
                    && arc.Center.DistanceTo(over.Center) <= Tolerance.ChainTolerance:
                    return new Arc(arc.Center, arc.Radius, arc.StartAngle,
                        arc.Center.AngleTo(to), arc.IsReversed)
                    {
                        Layer = arc.Layer,
                    };

                default:
                    return null;
            }
        }

        private static bool OnCircle(Arc arc, Vector point, double tolerance) =>
            System.Math.Abs(arc.Center.DistanceTo(point) - arc.Radius) <= tolerance;

        /// <summary>True when <paramref name="point"/> lies on the extension of
        /// <paramref name="line"/> past its end.</summary>
        private static bool Continues(Line line, Vector point, double tolerance)
        {
            var dx = line.EndPoint.X - line.StartPoint.X;
            var dy = line.EndPoint.Y - line.StartPoint.Y;
            var length = System.Math.Sqrt(dx * dx + dy * dy);
            if (length <= tolerance)
                return false;

            var px = point.X - line.EndPoint.X;
            var py = point.Y - line.EndPoint.Y;
            return System.Math.Abs(dx * py - dy * px) / length <= tolerance
                && dx * px + dy * py > 0;
        }

        /// <summary>
        /// <see cref="SpecialLayers.IsMaterial"/> entities with the perimeter grown over etch marks
        /// outside it, for outline heuristics (rotation, classification, bounds) that keep tabbed
        /// holes as holes.
        /// </summary>
        public static List<Entity> WithMarkClearance(this IEnumerable<Entity> entities)
        {
            var all = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
            return ClearMarks(all.Where(e => SpecialLayers.IsMaterial(e.Layer)).ToList(), all);
        }

        /// <summary>True when an etch mark reaches outside the perimeter and so claims room on the sheet.</summary>
        public static bool HasMarkClearance(this IEnumerable<Entity> entities)
        {
            var all = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
            return Outline(all.ForNestingWithoutMarks(), all, out _) != null;
        }

        /// <summary>
        /// <paramref name="material"/> with its perimeter grown over the etch marks among
        /// <paramref name="all"/> that lie outside it, for callers that pick their own material.
        /// </summary>
        public static List<Entity> ClearMarks(List<Entity> material, IReadOnlyCollection<Entity> all)
        {
            var outline = Outline(material, all, out var others);
            if (outline == null)
                return material;

            var layer = SpecialLayers.Cut;
            var result = new List<Entity>();
            foreach (var line in outline.ToLines())
            {
                line.Layer = layer;
                line.Color = layer.Color;
                result.Add(line);
            }
            result.AddRange(others);
            return result;
        }

        private const double TouchTolerance = 0.001;

        private static bool EndsOn(Entity mark, List<Entity> material)
        {
            switch (mark)
            {
                case Line line:
                    return Touches(line.StartPoint, material) || Touches(line.EndPoint, material);
                case Arc arc:
                    return Touches(arc.StartPoint(), material) || Touches(arc.EndPoint(), material);
                default:
                    return false;
            }
        }

        private static bool Touches(Vector point, List<Entity> material)
        {
            foreach (var entity in material)
            {
                if (entity.ClosestPointTo(point).DistanceTo(point) <= TouchTolerance)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The grown perimeter, or null when no mark claims room; <paramref name="others"/> is the
        /// material other than the perimeter (cutouts and open cuts) when it is not null.
        /// </summary>
        private static Polygon Outline(List<Entity> material, IReadOnlyCollection<Entity> all, out List<Entity> others)
        {
            others = null;
            if (material.Count == 0)
                return null;
            // A mark with an end on the material touches the part and claims nothing (a bend tick):
            // settled before building any contour, so the common case stays cheap.
            var marks = all.Where(e => ScribeLayerRepair.IsMarkLayer(e.Layer) && !EndsOn(e, material)).ToList();
            if (marks.Count == 0)
                return null;

            // ShapeBuilder reverses entities in place; work on copies so a part whose marks claim
            // nothing hands its callers the material exactly as before.
            var shapes = ShapeBuilder.GetShapes(material.Select(e => e.Clone()).ToList());
            var closed = shapes.Where(s => s.IsClosed()).ToList();
            if (closed.Count == 0)
                return null;

            var perimeter = ShapeProfile.FromShapes(closed).Perimeter;
            var outline = MarkClearance.Outline(perimeter, marks);
            if (outline == null)
                return null;

            others = shapes.Where(s => !ReferenceEquals(s, perimeter)).SelectMany(s => s.Entities).ToList();
            return outline;
        }
    }
}
