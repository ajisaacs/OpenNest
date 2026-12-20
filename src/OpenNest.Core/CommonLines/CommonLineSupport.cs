using System;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.CommonLines
{
    /// <summary>Program walking and vector arithmetic shared by the common-line classes.</summary>
    internal static class CommonLineSupport
    {
        /// <summary>An absolute copy of <paramref name="program"/>.</summary>
        public static Program AbsoluteCopy(Program program)
        {
            var copy = (Program)program.Clone();
            copy.Mode = Mode.Absolute;
            return copy;
        }

        /// <summary>
        /// The position after <paramref name="code"/> in an absolute program walked from
        /// <paramref name="position"/>: a motion's end, unknown after a subprogram call.
        /// </summary>
        public static Vector? Advance(Vector? position, ICode code) => code switch
        {
            Motion motion => motion.EndPoint,
            SubProgramCall => null,
            _ => position,
        };

        /// <exception cref="ArgumentOutOfRangeException"><paramref name="kerf"/> is not a positive finite width.</exception>
        public static void ThrowIfInvalidKerf(double kerf)
        {
            if (!double.IsFinite(kerf) || kerf <= 0)
                throw new ArgumentOutOfRangeException(nameof(kerf));
        }

        /// <summary>The angle (radians, 0 to π) a path turns from unit direction <paramref name="din"/> to <paramref name="dout"/>.</summary>
        public static double CornerTurn(Vector din, Vector dout) =>
            PortableMath.Atan2(System.Math.Abs(Cross(din, dout)), Dot(din, dout));

        /// <summary>
        /// How far a leg's end may stop short of, or run past, a corner turning <paramref name="turn"/>:
        /// what the kerf leaves there, <c>kerf/2 · tan(turn/2)</c>, plus twice <paramref name="gap"/>.
        /// </summary>
        public static double CornerReach(double kerf, double turn, double gap) =>
            kerf / 2 * PortableMath.Tan(turn / 2) + 2 * gap;

        public static double Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;

        public static double Cross(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
    }
}
