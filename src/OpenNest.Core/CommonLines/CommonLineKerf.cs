using OpenNest.CNC.CuttingStrategy;

namespace OpenNest.CommonLines
{
    /// <summary>The kerf cutting settings give a nesting job for its common lines.</summary>
    public static class CommonLineKerf
    {
        /// <summary>The kerf of <paramref name="parameters"/>, or zero (no common lines) when they give none.</summary>
        public static double Of(CuttingParameters parameters)
        {
            var kerf = parameters?.Kerf ?? 0;
            return double.IsFinite(kerf) && kerf > 0 ? kerf : 0;
        }
    }
}
