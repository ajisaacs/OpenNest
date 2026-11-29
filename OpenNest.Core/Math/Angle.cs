namespace OpenNest.Math
{
    public static class Angle
    {
        /// <summary>
        /// Number of radians equal to 1 degree.
        /// </summary>
        public const double RadPerDeg = System.Math.PI / 180.0;

        /// <summary>
        /// Number of degrees equal to 1 radian.
        /// </summary>
        public const double DegPerRad = 180.0 / System.Math.PI;

        /// <summary>
        /// Half of PI.
        /// </summary>
        public const double HalfPI = System.Math.PI * 0.5;

        /// <summary>
        /// 2 x PI
        /// </summary>
        public const double TwoPI = System.Math.PI * 2.0;

        /// <summary>
        /// Converts radians to degrees.
        /// </summary>
        /// <param name="radians"></param>
        /// <returns></returns>
        public static double ToDegrees(double radians)
        {
            return DegPerRad * radians;
        }

        /// <summary>
        /// Converts degrees to radians.
        /// </summary>
        /// <param name="degrees"></param>
        /// <returns></returns>
        public static double ToRadians(double degrees)
        {
            return RadPerDeg * degrees;
        }

        /// <summary>
        /// Normalizes an angle.
        /// The normalized angle will be in the range from 0 to TwoPI,
        /// where TwoPI itself is not included.
        /// </summary>
        /// <param name="angle"></param>
        /// <returns></returns>
        public static double NormalizeRad(double angle) => Normalize(angle, TwoPI);

        /// <summary>
        /// Normalizes an angle.
        /// The normalized angle will be in the range from 0 to 360,
        /// where 360 itself is not included.
        /// </summary>
        /// <param name="angle"></param>
        /// <returns></returns>
        public static double NormalizeDeg(double angle) => Normalize(angle, 360.0);

        /// <summary>
        /// Whether the given angle is between the two specified angles (a1 & a2).
        /// </summary>
        /// <param name="angle"></param>
        /// <param name="a1"></param>
        /// <param name="a2"></param>
        /// <param name="reversed"></param>
        /// <returns></returns>
        public static bool IsBetweenRad(double angle, double a1, double a2, bool reversed = false) =>
            IsBetween(angle, a1, a2, reversed, TwoPI);

        /// <summary>
        /// Whether the given angle is between the two specified angles (a1 & a2).
        /// </summary>
        /// <param name="angle"></param>
        /// <param name="a1"></param>
        /// <param name="a2"></param>
        /// <param name="reversed"></param>
        /// <returns></returns>
        public static bool IsBetweenDeg(double angle, double a1, double a2, bool reversed = false) =>
            IsBetween(angle, a1, a2, reversed, 360.0);

        /// <summary>
        /// Wraps <paramref name="angle"/> into [0, <paramref name="period"/>).
        /// </summary>
        private static double Normalize(double angle, double period)
        {
            double r = angle % period;
            return r < 0 ? period + r : r;
        }

        private static bool IsBetween(double angle, double a1, double a2, bool reversed, double period)
        {
            if (reversed)
                Generic.Swap(ref a1, ref a2);

            var diff = Normalize(a2 - a1, period);

            // full circle
            if (a2.IsEqualTo(a1))
                return true;

            a1 = Normalize(angle - a1, period);
            a2 = Normalize(a2 - angle, period);

            return diff >= a1 - Tolerance.Epsilon || diff >= a2 - Tolerance.Epsilon;
        }
    }
}
