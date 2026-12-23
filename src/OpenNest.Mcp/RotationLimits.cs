using OpenNest.Engine.Jobs;
using OpenNest.Math;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp
{
    /// <summary>A drawing's rotation limits as whole-job nesting reads them, and as text in degrees.</summary>
    internal static class RotationLimits
    {
        /// <summary>The rotations nesting may give <paramref name="drawing"/>; a zero step means any.</summary>
        public static RotationPolicy Of(Drawing drawing) =>
            drawing.Constraints is { } limits
                ? RotationPolicy.FromLegacy(limits.StepAngle, limits.StartAngle, limits.EndAngle, limits.Allow180Equivalent)
                : RotationPolicy.Automatic;

        /// <summary>"any", "0 only" or "0 to 270 in steps of 90", with "or turned 180" where that is allowed.</summary>
        public static string Describe(Drawing drawing)
        {
            if (drawing.Constraints is not { StepAngle: not 0 } limits)
                return "any";
            var range = limits.EndAngle.IsEqualTo(limits.StartAngle)
                ? $"{Degrees(limits.StartAngle)} only"
                : $"{Degrees(limits.StartAngle)} to {Degrees(limits.EndAngle)} in steps of {Degrees(limits.StepAngle)}";
            return range + (limits.Allow180Equivalent ? ", or turned 180" : "");
        }

        public static string Degrees(double radians) => NestServerText.Number(Angle.ToDegrees(radians));
    }
}
