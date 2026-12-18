using System.Linq;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest
{
    public partial class Plate
    {
        /// <summary>
        /// Rotates the plate clockwise or counter-clockwise along with all parts.
        /// </summary>
        /// <param name="rotationDirection"></param>
        /// <param name="keepSameQuadrant"></param>
        public void Rotate90(RotationType rotationDirection, bool keepSameQuadrant = true)
        {
            TurnQuarter(rotationDirection, keepSameQuadrant);
            RegenerateTurnedCutOffs();
        }

        private void TurnQuarter(RotationType rotationDirection, bool keepSameQuadrant)
        {
            const double oneAndHalfPI = System.Math.PI * 1.5;

            var turned = Outline?.Rotated90(rotationDirection);
            Size = new Size(Size.Length, Size.Width);
            Outline = turned;
            // The grain belongs to the sheet, so it turns with it.
            GrainAngle = NormalizeGrainAngle(
                GrainAngle + (rotationDirection == RotationType.CW ? -Angle.HalfPI : Angle.HalfPI));

            // After Size swap above, new Size.Width = old Length (old X extent),
            // new Size.Length = old Width (old Y extent).
            // Convention: Length = X axis, Width = Y axis.
            if (rotationDirection == RotationType.CW)
            {
                RotateContents(oneAndHalfPI, Vector.Zero);

                if (keepSameQuadrant)
                {
                    switch (Quadrant)
                    {
                        case 1:
                            OffsetContents(new Vector(0, Size.Width));
                            break;

                        case 2:
                            OffsetContents(new Vector(-Size.Length, 0));
                            break;

                        case 3:
                            OffsetContents(new Vector(0, -Size.Width));
                            break;

                        case 4:
                            OffsetContents(new Vector(Size.Length, 0));
                            break;

                        default:
                            return;
                    }
                }
                else
                {
                    Quadrant = Quadrant < 2 ? 4 : Quadrant - 1;
                }
            }
            else
            {
                RotateContents(Angle.HalfPI, Vector.Zero);

                if (keepSameQuadrant)
                {
                    switch (Quadrant)
                    {
                        case 1:
                            OffsetContents(new Vector(Size.Length, 0));
                            break;

                        case 2:
                            OffsetContents(new Vector(0, Size.Width));
                            break;

                        case 3:
                            OffsetContents(new Vector(-Size.Length, 0));
                            break;

                        case 4:
                            OffsetContents(new Vector(0, -Size.Width));
                            break;

                        default:
                            return;
                    }
                }
                else
                {
                    Quadrant = Quadrant > 3 ? 1 : Quadrant + 1;
                }
            }
        }

        /// <summary>
        /// A grain angle as a line direction in [0, π): grain has no head or tail, so
        /// angles π apart are the same grain.
        /// </summary>
        public static double NormalizeGrainAngle(double angle)
        {
            var normalized = angle % System.Math.PI;
            if (normalized < 0)
                normalized += System.Math.PI;
            // Values a hair under π are the same line as 0.
            return System.Math.PI - normalized < Tolerance.Epsilon ? 0 : normalized;
        }

        /// <summary>
        /// Rotates the plate 180 degrees along with all parts. The grain's line is unchanged.
        /// </summary>
        /// <param name="keepSameQuadrant"></param>
        public void Rotate180(bool keepSameQuadrant = true)
        {
            TurnHalf(keepSameQuadrant);
            RegenerateTurnedCutOffs();
        }

        private void TurnHalf(bool keepSameQuadrant)
        {
            if (keepSameQuadrant)
            {
                Vector centerpt;

                switch (Quadrant)
                {
                    case 1:
                        centerpt = new Vector(Size.Length * 0.5, Size.Width * 0.5);
                        break;

                    case 2:
                        centerpt = new Vector(-Size.Length * 0.5, Size.Width * 0.5);
                        break;

                    case 3:
                        centerpt = new Vector(-Size.Length * 0.5, -Size.Width * 0.5);
                        break;

                    case 4:
                        centerpt = new Vector(Size.Length * 0.5, -Size.Width * 0.5);
                        break;

                    default:
                        return;
                }

                RotateContents(System.Math.PI, centerpt);
                Outline = Outline?.Rotated180();
            }
            else
            {
                RotateContents(System.Math.PI, Vector.Zero);
                Outline = Outline?.Rotated180();
                // The Quadrant setter turns 0 into 1, so wrap before assigning.
                var quadrant = (Quadrant + 2) % 4;
                Quadrant = quadrant == 0 ? 4 : quadrant;
            }
        }

        /// <summary>
        /// Rebuilds the cut-offs after a turn of the whole sheet, each segment keeping its place in
        /// the cut sequence: a cut-off starts at the origin-side edge, which a turn moves, so the
        /// turned segments would start at the wrong edge and trim around the parts' old places.
        /// </summary>
        private void RegenerateTurnedCutOffs()
        {
            if (CutOffs.Count > 0 || Parts.Any(part => part.BaseDrawing.IsCutOff))
                RegenerateCutOffs(CutOffSettings ?? new CutOffSettings());
        }

        /// <summary>
        /// Rotates the parts on the plate. Cut-off parts are removed; regenerate the cut-offs
        /// once the plate is where it belongs.
        /// </summary>
        /// <param name="angle"></param>
        public void Rotate(double angle)
        {
            RemoveCutOffParts();
            for (var i = 0; i < Parts.Count; ++i)
                Parts[i].Rotate(angle);
            TransformCutOffs(point => point.Rotate(angle));
            TransformGrainMarkSpots(point => point.Rotate(angle));
        }

        /// <summary>
        /// Rotates the parts on the plate around the specified origin. Cut-off parts are removed;
        /// regenerate the cut-offs once the plate is where it belongs.
        /// </summary>
        /// <param name="angle"></param>
        /// <param name="origin"></param>
        public void Rotate(double angle, Vector origin)
        {
            RemoveCutOffParts();
            RotateContents(angle, origin);
        }

        /// <summary>
        /// Offsets the parts on the plate. Cut-off parts are removed; regenerate the cut-offs
        /// once the plate is where it belongs.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        public void Offset(double x, double y) => Offset(new Vector(x, y));

        /// <summary>
        /// Offsets the parts on the plate. Cut-off parts are removed; regenerate the cut-offs
        /// once the plate is where it belongs.
        /// </summary>
        /// <param name="voffset"></param>
        public void Offset(Vector voffset)
        {
            RemoveCutOffParts();
            OffsetContents(voffset);
        }

        private void RemoveCutOffParts()
        {
            for (var i = Parts.Count - 1; i >= 0; i--)
            {
                if (Parts[i].BaseDrawing.IsCutOff)
                    Parts.RemoveAt(i);
            }
        }

        // Every part, cut-off segments included, and the cut-off lines, turned together. The
        // segments stay so regeneration can keep each one's place in the cut sequence.
        private void RotateContents(double angle, Vector origin)
        {
            for (var i = 0; i < Parts.Count; ++i)
                Parts[i].Rotate(angle, origin);
            TransformCutOffs(point => (point - origin).Rotate(angle) + origin);
            TransformGrainMarkSpots(point => (point - origin).Rotate(angle) + origin);
        }

        private void OffsetContents(Vector offset)
        {
            for (var i = 0; i < Parts.Count; ++i)
                Parts[i].Offset(offset);
            TransformCutOffs(point => point + offset);
            TransformGrainMarkSpots(point => point + offset);
        }

        // Hand-placed grain marks stay on the material they were placed on.
        private void TransformGrainMarkSpots(System.Func<Vector, Vector> map)
        {
            for (var i = 0; i < GrainMarkSpots.Count; i++)
                GrainMarkSpots[i] = map(GrainMarkSpots[i]);
        }

        /// <summary>
        /// Moves each cut-off line by <paramref name="map"/>: its position, its axis (a quarter
        /// turn makes a vertical line horizontal) and its limits and gaps, which are coordinates
        /// along the axis. Where the map reverses the axis the limits swap ends, so a line that ran
        /// to a sheet edge still does. A turn clears <see cref="CutOff.FarEdgeFirst"/>, a planner
        /// choice made for the old far edge.
        /// </summary>
        private void TransformCutOffs(System.Func<Vector, Vector> map)
        {
            foreach (var cutoff in CutOffs)
            {
                var position = cutoff.Position;
                var vertical = cutoff.Axis == CutOffAxis.Vertical;
                Vector On(double along) => vertical ? new Vector(position.X, along) : new Vector(along, position.Y);

                var newPosition = map(position);
                var direction = map(On(1)) - map(On(0));
                var nowVertical = System.Math.Abs(direction.Y) > System.Math.Abs(direction.X);
                double Along(double value)
                {
                    var point = map(On(value));
                    return nowVertical ? point.Y : point.X;
                }
                var reversed = (nowVertical ? direction.Y : direction.X) < 0;

                var start = cutoff.StartLimit is double s ? Along(s) : (double?)null;
                var end = cutoff.EndLimit is double e ? Along(e) : (double?)null;
                var gaps = cutoff.Gaps.Select(g => new CutOffGap(
                    System.Math.Min(Along(g.Start), Along(g.End)),
                    System.Math.Max(Along(g.Start), Along(g.End)))).ToList();

                cutoff.Position = newPosition;
                cutoff.Axis = nowVertical ? CutOffAxis.Vertical : CutOffAxis.Horizontal;
                (cutoff.StartLimit, cutoff.EndLimit) = reversed ? (end, start) : (start, end);
                if (cutoff.Gaps.Count > 0)
                    cutoff.Gaps = gaps;
                // The raised segments are listed in ascending order along the line.
                if (reversed)
                    cutoff.SafetyRaises = cutoff.SafetyRaises.Reverse().ToArray();
                // Plan Cutting chose which end to start from for the old far edge; a turn moves it.
                if (reversed || nowVertical != vertical)
                    cutoff.FarEdgeFirst = false;
            }
        }
    }
}
