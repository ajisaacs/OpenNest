using System.Collections.Generic;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    internal enum ContactSide
    {
        /// <summary>The boundary could not be decomposed into closed loops.</summary>
        Unresolved,

        /// <summary>The point is not on the boundary: a tolerance near-miss, not a contact.</summary>
        Off,

        /// <summary>Several boundary runs meet here, or the corner is a cusp or spike.</summary>
        Ambiguous,

        /// <summary>The material sector is known.</summary>
        Sector,
    }

    /// <summary>
    /// Closed boundary loops of one entity list, prepared so a directional slide can tell
    /// which side of each boundary point is material. Immutable after
    /// <see cref="Prepare"/>, so one instance may be shared by concurrent queries.
    /// </summary>
    /// <remarks>
    /// Loops are recovered from contiguous runs whose end points chain back to their start
    /// (the order produced by <see cref="ShapeBuilder"/> and the offset helpers). Nesting
    /// depth decides holes: material is inside even-depth loops and outside odd-depth ones.
    /// When the list cannot be decomposed that way, every contact query is unresolved.
    /// </remarks>
    public sealed class SlideContactGeometry
    {
        // Contact points are computed from unsnapped ray parameters, so a genuine contact is
        // on both boundaries to floating-point accuracy. This also bounds the overlap sliver a
        // tangential classification can admit, so keep it far below spacing tolerances.
        internal const double IncidenceTolerance = 1e-7;

        // Drawing data fixes arc centers to finite precision, so a tangent joint's arc end
        // can sit a little past its neighbor's end. A contact this close to a joint takes
        // the joint's tangents; otherwise the neighbor reads as a second boundary there.
        internal const double JointTolerance = 1e-6;

        // Loops are recovered with ShapeBuilder's chaining tolerance: a source contour that
        // closes within it (PEP rounding leaves 1e-6 gaps) is a loop everywhere else, and an
        // unrecovered loop leaves every contact with the whole part unresolved and blocking.
        internal const double ChainTolerance = Tolerance.ChainTolerance;

        private readonly List<Entity> entities;
        private readonly int[] loopOf;
        private readonly int[] previous;
        private readonly int[] following;
        private readonly bool[] materialLeft;

        // Per entity, a box holding every point GetMaterialSector could find within the
        // incidence tolerance of it, and per loop its entity count. Null when unresolved.
        private readonly double[] nearMinX;
        private readonly double[] nearMinY;
        private readonly double[] nearMaxX;
        private readonly double[] nearMaxY;
        private readonly int[] loopLength;

        private SlideContactGeometry(
            List<Entity> entities,
            int[] loopOf,
            int[] previous,
            int[] following,
            bool[] materialLeft
        )
        {
            this.entities = entities;
            this.loopOf = loopOf;
            this.previous = previous;
            this.following = following;
            this.materialLeft = materialLeft;
            if (materialLeft == null)
                return;

            var count = entities.Count;
            nearMinX = new double[count];
            nearMinY = new double[count];
            nearMaxX = new double[count];
            nearMaxY = new double[count];
            loopLength = new int[materialLeft.Length];
            for (var i = 0; i < count; i++)
            {
                NearBox(entities[i], out nearMinX[i], out nearMinY[i], out nearMaxX[i], out nearMaxY[i]);
                loopLength[loopOf[i]]++;
            }
        }

        // Slack of the near boxes beyond the incidence tolerance: Box.Contains and
        // Angle.IsBetweenRad accept points Tolerance.Epsilon outside a line's box or past an
        // arc's ends, and DistanceTo measures from what they accept.
        private const double NearPad = 10 * Tolerance.Epsilon;

        /// <summary>
        /// A box no point within <see cref="IncidenceTolerance"/> of the entity, as
        /// <see cref="DistanceTo"/> measures it, lies outside. An entity whose box misses a
        /// point is therefore farther from it than the tolerance without measuring.
        /// </summary>
        internal static void NearBox(Entity entity, out double minX, out double minY, out double maxX, out double maxY)
        {
            switch (entity)
            {
                case Line line:
                    {
                        // The closest point is the foot of the perpendicular when the line's
                        // own box holds it (to Tolerance.Epsilon), else an end point.
                        var box = line.BoundingBox;
                        minX = System.Math.Min(box.Left, System.Math.Min(line.pt1.X, line.pt2.X)) - NearPad;
                        minY = System.Math.Min(box.Bottom, System.Math.Min(line.pt1.Y, line.pt2.Y)) - NearPad;
                        maxX = System.Math.Max(box.Right, System.Math.Max(line.pt1.X, line.pt2.X)) + NearPad;
                        maxY = System.Math.Max(box.Top, System.Math.Max(line.pt1.Y, line.pt2.Y)) + NearPad;
                        break;
                    }
                case Arc arc:
                    {
                        // On the circle at an angle the arc takes (to Tolerance.Epsilon past
                        // either end, a chord of at most radius x Epsilon), else at an end.
                        var r = System.Math.Abs(arc.Radius);
                        var pad = NearPad + r * NearPad;
                        var start = arc.StartPoint();
                        var end = arc.EndPoint();
                        minX = System.Math.Min(start.X, end.X);
                        minY = System.Math.Min(start.Y, end.Y);
                        maxX = System.Math.Max(start.X, end.X);
                        maxY = System.Math.Max(start.Y, end.Y);
                        if (Angle.IsBetweenRad(0, arc.StartAngle, arc.EndAngle, arc.IsReversed))
                            maxX = System.Math.Max(maxX, arc.Center.X + r);
                        if (Angle.IsBetweenRad(Angle.HalfPI, arc.StartAngle, arc.EndAngle, arc.IsReversed))
                            maxY = System.Math.Max(maxY, arc.Center.Y + r);
                        if (Angle.IsBetweenRad(System.Math.PI, arc.StartAngle, arc.EndAngle, arc.IsReversed))
                            minX = System.Math.Min(minX, arc.Center.X - r);
                        if (Angle.IsBetweenRad(3 * Angle.HalfPI, arc.StartAngle, arc.EndAngle, arc.IsReversed))
                            minY = System.Math.Min(minY, arc.Center.Y - r);
                        minX -= pad;
                        minY -= pad;
                        maxX += pad;
                        maxY += pad;
                        break;
                    }
                case Circle circle:
                    {
                        var reach = System.Math.Abs(circle.Radius) * (1 + NearPad) + NearPad;
                        minX = circle.Center.X - reach;
                        minY = circle.Center.Y - reach;
                        maxX = circle.Center.X + reach;
                        maxY = circle.Center.Y + reach;
                        break;
                    }
                default:
                    // DistanceTo never finds such an entity near; its box rejects nothing.
                    minX = minY = double.NegativeInfinity;
                    maxX = maxY = double.PositiveInfinity;
                    break;
            }
            // A box that is not a number rejects nothing either.
            if (double.IsNaN(minX) || double.IsNaN(minY) || double.IsNaN(maxX) || double.IsNaN(maxY))
            {
                minX = minY = double.NegativeInfinity;
                maxX = maxY = double.PositiveInfinity;
            }
        }

        /// <summary>
        /// True when the point is outside the entity's near box, so farther from the entity
        /// than the incidence tolerance. False for a point that is not a number.
        /// </summary>
        private bool FarFrom(int index, double x, double y) =>
            x < nearMinX[index] || x > nearMaxX[index] || y < nearMinY[index] || y > nearMaxY[index];

        /// <summary>True when every entity belongs to a closed loop with a known material side.</summary>
        public bool IsResolved => materialLeft != null;

        public static SlideContactGeometry Prepare(List<Entity> entities)
        {
            var count = entities.Count;
            var loopOf = new int[count];
            var previous = new int[count];
            var following = new int[count];
            var loops = new List<(int First, int Last)>();

            var i = 0;
            while (i < count)
            {
                var first = i;
                if (entities[i] is Circle)
                {
                    i++;
                }
                else
                {
                    if (!EntityEndpoints.TryGet(entities[i], out var start, out _))
                        return Unresolved(entities);

                    var closed = false;
                    while (i < count && EntityEndpoints.TryGet(entities[i], out _, out var end))
                    {
                        // A lone closed arc is a loop; a lone line cannot be, even when it
                        // has zero length and so ends where it starts.
                        if (Near(end, start) && (i > first || entities[i] is Arc))
                        {
                            closed = true;
                            i++;
                            break;
                        }

                        if (
                            i + 1 >= count
                            || !EntityEndpoints.TryGet(entities[i + 1], out var nextStart, out _)
                            || !Near(nextStart, end)
                        )
                            break;

                        i++;
                    }

                    if (!closed)
                        return Unresolved(entities);
                }

                var loop = loops.Count;
                loops.Add((first, i - 1));
                for (var k = first; k < i; k++)
                {
                    loopOf[k] = loop;
                    previous[k] = k == first ? i - 1 : k - 1;
                    following[k] = k == i - 1 ? first : k + 1;
                }
            }

            var materialLeft = new bool[loops.Count];

            for (var loop = 0; loop < loops.Count; loop++)
            {
                var area = SignedArea(entities, loops[loop].First, loops[loop].Last);
                if (System.Math.Abs(area) <= Tolerance.Epsilon)
                    return Unresolved(entities);

                var depth = 0;
                if (loops.Count > 1)
                {
                    var sample = SamplePoint(entities[loops[loop].First]);
                    for (var other = 0; other < loops.Count; other++)
                    {
                        if (other == loop)
                            continue;
                        if (Contains(entities, loops[other].First, loops[other].Last, sample))
                            depth++;
                    }
                }

                materialLeft[loop] = (area > 0) == (depth % 2 == 0);
            }

            return new SlideContactGeometry(entities, loopOf, previous, following, materialLeft);
        }

        private static SlideContactGeometry Unresolved(List<Entity> entities) =>
            new SlideContactGeometry(entities, null, null, null, null);

        /// <summary>
        /// Material directions at a boundary point: an angular sector starting at
        /// <paramref name="start"/> and sweeping CCW by <paramref name="width"/>.
        /// The curve is recorded separately at each sector ray: only the supporting
        /// curve, not an unrelated curve at that corner, can block a tangential slide. It is the
        /// curve's radius, negative where the boundary is concave and zero where it is straight.
        /// Entities wholly inside the incidence tolerance are treated as part of the corner.
        /// </summary>
        internal ContactSide GetMaterialSector(
            Vector point,
            out double start,
            out double width,
            out double startCurve,
            out double endCurve
        )
        {
            start = width = 0;
            startCurve = endCurve = 0;
            if (materialLeft == null)
                return ContactSide.Unresolved;

            // Entities whose near box misses the point are farther than the tolerance: they
            // cannot be the nearest of a point on the boundary, nor make it ambiguous. When
            // every entity is that far the point is off the boundary, as when measured.
            var x = point.X;
            var y = point.Y;
            var best = -1;
            var bestDistance = double.MaxValue;
            for (var i = 0; i < entities.Count; i++)
            {
                if (FarFrom(i, x, y))
                    continue;
                var distance = DistanceTo(entities[i], point);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            if (best < 0 || bestDistance > IncidenceTolerance)
                return ContactSide.Off;

            // Walk to the entities that enter and leave the tolerance disc.
            var loopLength = this.loopLength[loopOf[best]];
            var incoming = best;
            var steps = 0;
            var smoothLoop = loopLength == 1 && (entities[best] is Circle
                || entities[best] is Arc fullArc && fullArc.IsFullCircle());
            while (!smoothLoop && StartsNear(incoming, point))
            {
                incoming = previous[incoming];
                if (++steps >= loopLength)
                    return ContactSide.Ambiguous;
            }

            var outgoing = best;
            steps = 0;
            while (!smoothLoop && EndsNear(outgoing, point))
            {
                outgoing = following[outgoing];
                if (++steps >= loopLength)
                    return ContactSide.Ambiguous;
            }

            // Anything else touching this point (another loop, a spike, a self-crossing)
            // makes the local material side ambiguous.
            for (var i = 0; i < entities.Count; i++)
            {
                if (FarFrom(i, x, y) || InRun(i, incoming, outgoing))
                    continue;
                if (DistanceTo(entities[i], point) <= IncidenceTolerance)
                    return ContactSide.Ambiguous;
            }

            var interior = incoming == best && outgoing == best && !EndsNear(best, point);
            var inTangent = interior ? TangentAt(entities[best], point) : EndTangent(entities[incoming]);
            var outTangent = interior
                ? inTangent
                : StartTangent(entities[outgoing]);

            // A circle has no endpoints, so its point is always interior.
            if (smoothLoop)
                inTangent = outTangent = TangentAt(entities[best], point);

            if (IsZero(inTangent) || IsZero(outTangent))
                return ContactSide.Ambiguous;

            var outAngle = PortableMath.Atan2(outTangent.Y, outTangent.X);
            var inAngle = PortableMath.Atan2(-inTangent.Y, -inTangent.X);
            var left = materialLeft[loopOf[best]];

            start = left ? outAngle : inAngle;
            width = Angle.NormalizeRad((left ? inAngle : outAngle) - start);

            startCurve = CurveRadius(entities[left ? outgoing : incoming], left);
            endCurve = CurveRadius(entities[left ? incoming : outgoing], left);

            return
                width > SlideContact.AngleTolerance
                && width < Angle.TwoPI - 2 * SlideContact.SplitOverlap
                ? ContactSide.Sector
                : ContactSide.Ambiguous;
        }

        /// <summary>
        /// Distance from a point to the nearest boundary along a unit direction, or
        /// double.MaxValue when there is none that way. Entities end exactly where they end:
        /// the ray queries of <see cref="SpatialQuery"/> let a long one run on past it, which
        /// next to an outline shows walls that are not there.
        /// </summary>
        internal double DistanceToBoundary(Vector point, double dirX, double dirY)
        {
            var nearest = double.MaxValue;
            foreach (var entity in entities)
            {
                if (entity is Line line)
                {
                    var from = line.pt1 - point;
                    var to = line.pt2 - point;
                    var fromSide = dirX * from.Y - dirY * from.X;
                    var toSide = dirX * to.Y - dirY * to.X;
                    if ((fromSide > 0) == (toSide > 0))
                        continue;
                    var along = fromSide / (fromSide - toSide);
                    Keep(dirX * (from.X + along * (to.X - from.X))
                        + dirY * (from.Y + along * (to.Y - from.Y)));
                    continue;
                }

                var arc = entity as Arc;
                var circle = entity as Circle;
                if (arc == null && circle == null)
                    continue;
                var center = arc?.Center ?? circle.Center;
                if (!SlideCurvePrimitives.SolveRayCircle(point.X, point.Y, center.X, center.Y,
                    arc?.Radius ?? circle.Radius, dirX, dirY, out var first, out var second))
                    continue;
                foreach (var hit in new[] { first, second })
                {
                    var at = new Vector(point.X + hit * dirX, point.Y + hit * dirY);
                    if (arc == null || IsOn(arc, center.AngleTo(at)))
                        Keep(hit);
                }
            }

            return nearest;

            void Keep(double distance)
            {
                if (distance >= -IncidenceTolerance)
                    nearest = System.Math.Min(nearest, System.Math.Max(0, distance));
            }

            static bool IsOn(Arc arc, double angle)
            {
                const double rounding = 1e-9;
                var turned = Angle.NormalizeRad(
                    arc.IsReversed ? arc.StartAngle - angle : angle - arc.StartAngle);
                return turned <= arc.SweepAngle() + rounding || turned >= Angle.TwoPI - rounding;
            }
        }

        private bool StartsNear(int index, Vector point) =>
            EntityEndpoints.TryGet(entities[index], out var start, out _)
            && start.DistanceTo(point) <= JointTolerance;

        private bool EndsNear(int index, Vector point) =>
            EntityEndpoints.TryGet(entities[index], out _, out var end)
            && end.DistanceTo(point) <= JointTolerance;

        private bool InRun(int index, int first, int last)
        {
            for (var i = first; ; i = following[i])
            {
                if (i == index)
                    return true;
                if (i == last)
                    return false;
            }
        }

        private static bool IsZero(Vector v) => v.X == 0 && v.Y == 0;

        private static double CurveRadius(Entity entity, bool materialLeft)
        {
            // A CCW curve has its center on its left; that center is on the free side
            // (a concave boundary) exactly when material is on the right.
            return entity switch
            {
                Arc arc => materialLeft == arc.IsReversed ? -arc.Radius : arc.Radius,
                Circle circle => materialLeft == (circle.Rotation == RotationType.CW)
                    ? -circle.Radius
                    : circle.Radius,
                _ => 0,
            };
        }

        private static Vector StartTangent(Entity entity) =>
            entity switch
            {
                Line line => Direction(line.pt1, line.pt2),
                Arc arc => ArcTangent(arc.StartAngle, arc.IsReversed),
                _ => new Vector(),
            };

        private static Vector EndTangent(Entity entity) =>
            entity switch
            {
                Line line => Direction(line.pt1, line.pt2),
                Arc arc => ArcTangent(arc.EndAngle, arc.IsReversed),
                _ => new Vector(),
            };

        private static Vector TangentAt(Entity entity, Vector point) =>
            entity switch
            {
                Line line => Direction(line.pt1, line.pt2),
                Arc arc => ArcTangent(arc.Center.AngleTo(point), arc.IsReversed),
                Circle circle => ArcTangent(
                    circle.Center.AngleTo(point),
                    circle.Rotation == RotationType.CW
                ),
                _ => new Vector(),
            };

        private static Vector ArcTangent(double angle, bool clockwise)
        {
            var sign = clockwise ? -1.0 : 1.0;
            return new Vector(-PortableMath.Sin(angle) * sign, PortableMath.Cos(angle) * sign);
        }

        private static Vector Direction(Vector from, Vector to)
        {
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = System.Math.Sqrt(dx * dx + dy * dy);
            return length > 0 ? new Vector(dx / length, dy / length) : new Vector();
        }

        internal static double DistanceTo(Entity entity, Vector point)
        {
            switch (entity)
            {
                case Line line:
                    return point.DistanceTo(line.ClosestPointTo(point));
                case Arc arc:
                    {
                        var angle = arc.Center.AngleTo(point);
                        if (Angle.IsBetweenRad(angle, arc.StartAngle, arc.EndAngle, arc.IsReversed))
                            return System.Math.Abs(arc.Center.DistanceTo(point) - arc.Radius);
                        return System.Math.Min(
                            point.DistanceTo(arc.StartPoint()),
                            point.DistanceTo(arc.EndPoint())
                        );
                    }
                case Circle circle:
                    return System.Math.Abs(circle.Center.DistanceTo(point) - circle.Radius);
                default:
                    return double.MaxValue;
            }
        }

        private static bool Near(Vector a, Vector b) => a.DistanceTo(b) <= ChainTolerance;

        private static double SignedArea(List<Entity> entities, int first, int last)
        {
            var area = 0.0;
            for (var i = first; i <= last; i++)
            {
                switch (entities[i])
                {
                    case Circle circle:
                        var sign = circle.Rotation == RotationType.CW ? -1 : 1;
                        area += sign * System.Math.PI * circle.Radius * circle.Radius;
                        break;
                    case Line line:
                        area += Cross(line.pt1, line.pt2) / 2;
                        break;
                    case Arc arc:
                        var sweep = arc.IsReversed ? -arc.SweepAngle() : arc.SweepAngle();
                        var r = arc.Radius;
                        area += Cross(arc.StartPoint(), arc.EndPoint()) / 2;
                        area += r * r / 2 * (sweep - PortableMath.Sin(sweep));
                        break;
                }
            }
            return area;
        }

        private static double Cross(Vector a, Vector b) => a.X * b.Y - b.X * a.Y;

        private static Vector SamplePoint(Entity entity) =>
            entity switch
            {
                Circle circle => new Vector(circle.Center.X + circle.Radius, circle.Center.Y),
                Arc arc => arc.StartPoint(),
                Line line => line.pt1,
                _ => new Vector(),
            };

        // Exact horizontal-ray parity. Split arcs at Y extrema so every piece is
        // monotone; the same half-open endpoint rule as lines avoids seam double counts.
        // A coarse inscribed polygon can misclassify thin rings as solid material.
        private static bool Contains(List<Entity> entities, int first, int last, Vector point)
        {
            var inside = false;
            for (var i = first; i <= last; i++)
            {
                if (entities[i] is Circle circle)
                    return circle.Center.DistanceTo(point) < circle.Radius;
                if (entities[i] is Line line)
                {
                    var a = line.pt1;
                    var b = line.pt2;
                    if ((a.Y > point.Y) != (b.Y > point.Y)
                        && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                        inside = !inside;
                }
                else if (entities[i] is Arc arc)
                {
                    var sweep = arc.SweepAngle();
                    var sign = arc.IsReversed ? -1.0 : 1.0;
                    var cuts = new List<double> { 0, sweep };
                    foreach (var extreme in new[] { Angle.HalfPI, 3 * Angle.HalfPI })
                    {
                        var t = Angle.NormalizeRad(sign * (extreme - arc.StartAngle));
                        if (t > 0 && t < sweep)
                            cuts.Add(t);
                    }
                    cuts.Sort();
                    for (var k = 1; k < cuts.Count; k++)
                    {
                        var a = arc.StartAngle + sign * cuts[k - 1];
                        var b = arc.StartAngle + sign * cuts[k];
                        var y1 = arc.Center.Y + arc.Radius * PortableMath.Sin(a);
                        var y2 = arc.Center.Y + arc.Radius * PortableMath.Sin(b);
                        if ((y1 > point.Y) == (y2 > point.Y))
                            continue;
                        var dy = point.Y - arc.Center.Y;
                        var dx = System.Math.Sqrt(System.Math.Max(0, arc.Radius * arc.Radius - dy * dy));
                        var x = arc.Center.X + (PortableMath.Cos((a + b) / 2) >= 0 ? dx : -dx);
                        if (point.X < x)
                            inside = !inside;
                    }
                }
            }
            return inside;
        }
    }

    /// <summary>
    /// Contact classifier for one moving/stationary pair of boundaries. Geometry is prepared
    /// on first use, so a slide whose nearest contact is never classified pays nothing; call
    /// <see cref="Prepare"/> before sharing one instance across threads. Each boundary is
    /// given in its own frame; the origins place those frames in the world coordinates used
    /// by slide events.
    /// </summary>
    public sealed class SlideContactClassifier
    {
        private readonly System.Func<List<Entity>> movingSource;
        private readonly System.Func<List<Entity>> stationarySource;
        private SlideContactGeometry moving;
        private SlideContactGeometry stationary;

        public SlideContactClassifier(List<Entity> movingEntities, List<Entity> stationaryEntities)
            : this(movingEntities, Vector.Zero, stationaryEntities, Vector.Zero) { }

        public SlideContactClassifier(
            List<Entity> movingEntities,
            Vector movingOrigin,
            List<Entity> stationaryEntities,
            Vector stationaryOrigin
        )
            : this(() => movingEntities, movingOrigin, () => stationaryEntities, stationaryOrigin)
        { }

        public SlideContactClassifier(
            SlideContactGeometry moving,
            Vector movingOrigin,
            SlideContactGeometry stationary,
            Vector stationaryOrigin
        )
        {
            this.moving = moving;
            this.stationary = stationary;
            MovingOrigin = movingOrigin;
            StationaryOrigin = stationaryOrigin;
        }

        private SlideContactClassifier(
            System.Func<List<Entity>> movingSource,
            Vector movingOrigin,
            System.Func<List<Entity>> stationarySource,
            Vector stationaryOrigin
        )
        {
            this.movingSource = movingSource;
            this.stationarySource = stationarySource;
            MovingOrigin = movingOrigin;
            StationaryOrigin = stationaryOrigin;
        }

        public Vector MovingOrigin { get; }

        public Vector StationaryOrigin { get; }

        /// <summary>
        /// For boundaries that overlap where the slide starts: only a contact the moving
        /// material was clear of just before it blocks. Material it is already in, and is
        /// sliding out of or deeper into, does not, and neither does a contact that cannot be
        /// classified or the floor of a slot the other boundary covers from side to side.
        /// </summary>
        public bool StartsOverlapped { get; init; }

        /// <summary>
        /// The slide passes a rounded place it would graze by no more than drawing rounding
        /// (<see cref="SlideContact.GrazeDepth"/>).
        /// </summary>
        public bool PassesGrazes { get; init; }

        public static SlideContactClassifier FromLines(
            List<Line> movingLines,
            Vector movingOrigin,
            List<Line> stationaryLines,
            Vector stationaryOrigin
        ) =>
            new SlideContactClassifier(
                () => new List<Entity>(movingLines),
                movingOrigin,
                () => new List<Entity>(stationaryLines),
                stationaryOrigin
            );

        public static SlideContactClassifier FromEdges(
            (Vector start, Vector end)[] movingEdges,
            Vector movingOrigin,
            (Vector start, Vector end)[] stationaryEdges,
            Vector stationaryOrigin
        )
        {
            // The kernel sorts edge arrays in place, so snapshot the chain order now.
            var moving = ((Vector start, Vector end)[])movingEdges.Clone();
            var stationary = ((Vector start, Vector end)[])stationaryEdges.Clone();
            return new SlideContactClassifier(
                () => ToLines(moving),
                movingOrigin,
                () => ToLines(stationary),
                stationaryOrigin
            );
        }

        private static List<Entity> ToLines((Vector start, Vector end)[] edges)
        {
            var lines = new List<Entity>(edges.Length);
            foreach (var (start, end) in edges)
                lines.Add(new Line(start, end));
            // Public edge arrays are sorted in place by previous queries. Recover their
            // chains on private line objects; never reverse or reorder caller geometry.
            var ordered = new List<Entity>(lines.Count);
            foreach (var shape in ShapeBuilder.GetShapes(lines))
                ordered.AddRange(shape.Entities);
            return ordered;
        }

        public SlideContactClassifier Prepare()
        {
            moving ??= SlideContactGeometry.Prepare(movingSource?.Invoke() ?? new List<Entity>());
            stationary ??= SlideContactGeometry.Prepare(
                stationarySource?.Invoke() ?? new List<Entity>()
            );
            return this;
        }

        /// <summary>The same prepared boundaries placed at other origins.</summary>
        public SlideContactClassifier At(Vector movingOrigin, Vector stationaryOrigin)
        {
            Prepare();
            return new SlideContactClassifier(moving, movingOrigin, stationary, stationaryOrigin)
            {
                StartsOverlapped = StartsOverlapped,
                PassesGrazes = PassesGrazes,
            };
        }

        /// <summary>
        /// True when moving along (dirX, dirY) from this world-space contact would push
        /// material into material, or the contact cannot be classified.
        /// </summary>
        public bool Blocks(Vector movingPoint, Vector stationaryPoint, double dirX, double dirY)
        {
            Prepare();
            if (!Enters(movingPoint, stationaryPoint, dirX, dirY))
                return false;

            // Material on both sides of the contact was shared before it was reached.
            return !StartsOverlapped
                || !Enters(movingPoint, stationaryPoint, -dirX, -dirY)
                    && !AcrossASlot(movingPoint, stationaryPoint, dirX, dirY);
        }

        // How far before the contact a slot is measured: past rounding, short of any fillet.
        private const double SlotProbe = 1e-4;

        /// <summary>
        /// True when the contact is the floor of a gap in one boundary that the other's material
        /// covers from side to side, in both of its walls already: the gap cannot hold it.
        /// </summary>
        private bool AcrossASlot(
            Vector movingPoint, Vector stationaryPoint, double dirX, double dirY)
        {
            var step = new Vector(dirX * SlotProbe, dirY * SlotProbe);
            var inMoving = movingPoint - MovingOrigin;
            var inStationary = stationaryPoint - StationaryOrigin;
            return Covers(moving, inMoving - step, stationary, inStationary - step, dirX, dirY)
                || Covers(stationary, inStationary + step, moving, inMoving + step, dirX, dirY);
        }

        /// <summary>True when the material around one point reaches past the gap around the
        /// other on both sides, square to the slide.</summary>
        private static bool Covers(SlideContactGeometry material, Vector inMaterial,
            SlideContactGeometry gap, Vector inGap, double dirX, double dirY)
        {
            return ReachesPast(-dirY, dirX) && ReachesPast(dirY, -dirX);

            bool ReachesPast(double x, double y)
            {
                var wall = gap.DistanceToBoundary(inGap, x, y);
                return material.DistanceToBoundary(inMaterial, x, y) > wall + Tolerance.Epsilon;
            }
        }

        private bool Enters(Vector movingPoint, Vector stationaryPoint, double dirX, double dirY) =>
            SlideContact.Blocks(
                moving,
                movingPoint - MovingOrigin,
                stationary,
                stationaryPoint - StationaryOrigin,
                dirX,
                dirY,
                PassesGrazes
            );
    }

    /// <summary>Receives candidate contact events from a directional slide query.</summary>
    public interface ISlideEventSink
    {
        /// <summary>True once further events cannot change this sink's result.</summary>
        bool IsDone { get; }

        /// <param name="distance">Travel to the contact, snapped to zero within Tolerance.Epsilon.</param>
        /// <param name="movingPoint">Contact on the moving boundary, at its start position.</param>
        /// <param name="stationaryPoint">Contact on the stationary boundary.</param>
        void Add(double distance, Vector movingPoint, Vector stationaryPoint);
    }

    /// <summary>
    /// Enumerates every candidate contact of one slide. Must yield the same events each
    /// time it is enumerated.
    /// </summary>
    public interface ISlideEventSource
    {
        void Enumerate<TSink>(ref TSink sink)
            where TSink : struct, ISlideEventSink;
    }

    /// <summary>Keeps the nearest event; stops at a contact that is already touching.</summary>
    public struct NearestSlideEvent : ISlideEventSink
    {
        public bool Found;
        public double Distance;
        public Vector MovingPoint;
        public Vector StationaryPoint;

        public bool IsDone => Found && Distance <= 0;

        public void Add(double distance, Vector movingPoint, Vector stationaryPoint)
        {
            if (Found && distance >= Distance)
                return;

            Found = true;
            Distance = distance;
            MovingPoint = movingPoint;
            StationaryPoint = stationaryPoint;
        }
    }

    internal struct SlideEventList : ISlideEventSink
    {
        public List<(double Distance, Vector MovingPoint, Vector StationaryPoint)> Events;

        public bool IsDone => false;

        public void Add(double distance, Vector movingPoint, Vector stationaryPoint) =>
            Events.Add((distance, movingPoint, stationaryPoint));
    }

    public static class SlideResolver
    {
        /// <summary>
        /// Travel to the first contact that blocks the slide, or double.MaxValue. When the
        /// nearest contact blocks (every contact, for unresolved boundaries), the result is
        /// exactly the nearest event distance and the events are enumerated once.
        /// </summary>
        public static double FirstBlocking<TSource>(
            ref TSource source,
            SlideContactClassifier contacts,
            double dirX,
            double dirY
        )
            where TSource : struct, ISlideEventSource
        {
            var nearest = new NearestSlideEvent();
            source.Enumerate(ref nearest);

            if (!nearest.Found)
                return double.MaxValue;

            if (contacts.Blocks(nearest.MovingPoint, nearest.StationaryPoint, dirX, dirY))
                return nearest.Distance;

            var all = new SlideEventList
            {
                Events = new List<(double, Vector, Vector)>(),
            };
            source.Enumerate(ref all);
            all.Events.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            foreach (var (distance, movingPoint, stationaryPoint) in all.Events)
            {
                if (contacts.Blocks(movingPoint, stationaryPoint, dirX, dirY))
                    return distance;
            }

            return double.MaxValue;
        }
    }

    /// <summary>
    /// Decides whether a first-contact event found by a directional slide stops the slide.
    /// </summary>
    /// <remarks>
    /// Parts that already touch may slide along each other or apart. Only a direction that
    /// would create positive-area overlap blocks: with S the stationary material sector and
    /// M the moving one at the contact point, that is the open Minkowski cone S ⊕ −M.
    /// A direction on that cone's boundary is a tangential slide; it blocks only when an
    /// incident curve is concave, because the second-order bend then closes the gap.
    /// Unresolved or ambiguous topology blocks, which is the previous behavior for every
    /// contact.
    /// </remarks>
    public static class SlideContact
    {
        internal const double AngleTolerance = 1e-7;

        // Rounded arc centers tilt a joint's tangents: a gap g at the end of an arc of
        // radius r turns its end tangent by about g / r (1.6e-5 for a 2e-6 gap on a 5/32"
        // fillet), so two boundaries that touch along a shared edge give a cone a hair wider
        // than a half-plane. A cone wider than a half-plane by at most this slack is read as
        // a half-plane whose boundary rays carry that much noise: directions within the
        // excess of a ray are tangential. A direction admitted that way can enter material
        // by at most travel x excess at this contact, and every other contact of the slide
        // is still classified on its own. Wider cones mean real overlap and block.
        internal const double TangentSlack = 1e-4;

        // Reflex sectors are split into two overlapping convex halves; the overlap keeps
        // the split ray in the interior of the union.
        internal const double SplitOverlap = 1e-3;

        // Rounded coordinates leave two arcs that should just miss or touch meeting a little
        // deep, and the tangent there is tilted by far more than TangentSlack on a small radius.
        internal const double GrazeDepth = 5e-6;

        /// <summary>
        /// True when moving along (dirX, dirY) from this contact would push material into
        /// material, or when the contact cannot be classified. False for a near-miss whose
        /// point is not on both boundaries.
        /// </summary>
        /// <param name="movingPoint">Contact point in the moving entities' own frame.</param>
        /// <param name="stationaryPoint">The same contact in the stationary frame.</param>
        /// <param name="passGrazes">Do not block where the slide only grazes an outward curve,
        /// at most <see cref="GrazeDepth"/> deep.</param>
        public static bool Blocks(
            SlideContactGeometry moving,
            Vector movingPoint,
            SlideContactGeometry stationary,
            Vector stationaryPoint,
            double dirX,
            double dirY,
            bool passGrazes = false
        )
        {
            if (moving == null || stationary == null)
                return true;

            var stationarySide = stationary.GetMaterialSector(
                stationaryPoint,
                out var stationaryStart,
                out var stationaryWidth,
                out var stationaryStartCurve,
                out var stationaryEndCurve
            );
            var movingSide = moving.GetMaterialSector(
                movingPoint,
                out var movingStart,
                out var movingWidth,
                out var movingStartCurve,
                out var movingEndCurve
            );

            if (stationarySide == ContactSide.Unresolved || movingSide == ContactSide.Unresolved)
                return true;

            // Ray tolerances report hits slightly beyond an entity's end; such a point is
            // not on the other boundary, so the parts pass without touching there.
            if (stationarySide == ContactSide.Off || movingSide == ContactSide.Off)
                return false;

            if (stationarySide == ContactSide.Ambiguous || movingSide == ContactSide.Ambiguous)
                return true;

            var direction = PortableMath.Atan2(dirY, dirX);
            var stationaryPieces = Split(stationaryStart, stationaryWidth);
            var movingPieces = Split(movingStart + System.Math.PI, movingWidth);
            var onBoundary = false;
            var rayTolerance = AngleTolerance;
            System.ReadOnlySpan<(double Angle, double Curve)> rays =
            [
                (stationaryStart, stationaryStartCurve),
                (stationaryStart + stationaryWidth, stationaryEndCurve),
                (movingStart + System.Math.PI, movingStartCurve),
                (movingStart + movingWidth + System.Math.PI, movingEndCurve),
            ];

            foreach (var s in stationaryPieces)
            {
                foreach (var m in movingPieces)
                {
                    if (!TryHull(s, m, out var hullStart, out var hullWidth))
                    {
                        if (passGrazes && Grazes(rays, direction, hullWidth - System.Math.PI))
                            continue;
                        return true;
                    }

                    // A cone just past a half-plane is a noisy half-plane: widen its
                    // boundary rays by the excess (see TangentSlack).
                    var tolerance = AngleTolerance + System.Math.Max(0, hullWidth - System.Math.PI);
                    rayTolerance = System.Math.Max(rayTolerance, tolerance);

                    var offset = Angle.NormalizeRad(direction - hullStart);
                    if (offset > tolerance && offset < hullWidth - tolerance)
                    {
                        if (passGrazes
                            && Grazes(rays, direction, System.Math.Min(offset, hullWidth - offset)))
                            continue;
                        return true;
                    }

                    if (
                        offset <= tolerance
                        || offset >= Angle.TwoPI - tolerance
                        || System.Math.Abs(offset - hullWidth) <= tolerance
                    )
                        onBoundary = true;
                }
            }

            if (onBoundary)
            {
                foreach (var (angle, curve) in rays)
                {
                    if (curve < 0 && SameRay(direction, angle, rayTolerance))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when a direction within <paramref name="tilt"/> of the blocked cone's edge only
        /// skims it, or the two boundaries meet that much past flush: the edge follows outward
        /// curves, which bend away again after sinking in by
        /// radius x tilt² / 2 each. A straight edge tilted that much would go on closing in
        /// along its length, and a hollow one faster still.
        /// </summary>
        private static bool Grazes(
            System.ReadOnlySpan<(double Angle, double Curve)> rays, double direction, double tilt)
        {
            var curved = false;
            var depth = 0.0;
            foreach (var (angle, curve) in rays)
            {
                if (!SameRay(direction, angle, tilt + AngleTolerance))
                    continue;
                if (curve < 0 || curve == 0 && !SameRay(direction, angle, AngleTolerance))
                    return false;
                if (curve == 0)
                    continue;
                curved = true;
                var own = System.Math.Abs(Angle.NormalizeRad(direction - angle + System.Math.PI)
                    - System.Math.PI);
                depth += curve * own * own / 2;
            }

            return curved && depth <= GrazeDepth;
        }

        private static bool SameRay(double a, double b, double tolerance)
        {
            var offset = Angle.NormalizeRad(a - b);
            return offset <= tolerance || offset >= Angle.TwoPI - tolerance;
        }

        private static (double Start, double Width)[] Split(double start, double width)
        {
            if (width <= System.Math.PI + AngleTolerance)
                return new[] { (start, width) };

            var half = width / 2;
            return new[]
            {
                (start, half + SplitOverlap),
                (start + half - SplitOverlap, half + SplitOverlap),
            };
        }

        /// <summary>
        /// Convex cone generated by two convex sectors. False when it is the whole plane;
        /// a cone wider than a half-plane by no more than <see cref="TangentSlack"/> is
        /// kept as a noisy half-plane.
        /// </summary>
        private static bool TryHull(
            (double Start, double Width) a,
            (double Start, double Width) b,
            out double start,
            out double width
        )
        {
            var fromA = System.Math.Max(a.Width, Angle.NormalizeRad(b.Start - a.Start) + b.Width);
            var fromB = System.Math.Max(b.Width, Angle.NormalizeRad(a.Start - b.Start) + a.Width);

            if (fromA <= fromB)
            {
                start = a.Start;
                width = fromA;
            }
            else
            {
                start = b.Start;
                width = fromB;
            }

            return width <= System.Math.PI + TangentSlack;
        }
    }
}
