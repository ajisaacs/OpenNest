using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CommonLines;
using OpenNest.Desktop;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp
{
    /// <summary>The cutting settings whose kerf Auto Nest makes a nest's common lines at, and what the answer says of them.</summary>
    internal static class CommonLineSettings
    {
        /// <summary>
        /// The first of <paramref name="own"/> (the plates' cutting settings) with a kerf that are
        /// not for another job, else the machine's for this one; null when neither is known or the
        /// nest wants no common lines.
        /// </summary>
        public static CuttingParameters For(Nest nest, IEnumerable<CuttingParameters> own, MachineSettingsSource machines)
        {
            if (nest.CommonLineUsage == CommonLineUsage.Off)
                return null;
            return own.FirstOrDefault(settings => CommonLineKerf.Of(settings) > 0
                    && machines?.CuttingSettingsMismatch(settings, nest) == null)
                ?? machines?.SavedMachineCuttingSettings(nest, out _)?.Parameters;
        }

        /// <summary>
        /// Readies <paramref name="nest"/> for a re-nest, which removes every plate and reads the
        /// kerf from them: one empty plate carrying the right settings takes their place. Returns
        /// the kerf; zero, for no common lines, when none is known. A nest that wants none is
        /// left as it is.
        /// </summary>
        public static double GiveToRenest(Nest nest, MachineSettingsSource machines)
        {
            if (nest.CommonLineUsage == CommonLineUsage.Off)
                return 0;
            var settings = For(nest, nest.Plates.Select(plate => plate.CuttingParameters).ToList(), machines);
            nest.Plates.Clear();
            nest.CreatePlate().CuttingParameters = settings;
            return CommonLineKerf.Of(settings);
        }

        /// <summary>The answer's line on the groups made; null when no common lines were wanted.</summary>
        public static string Describe(Nest nest, IEnumerable<Drawing> drawings, IEnumerable<Plate> plates, double kerf)
        {
            if (nest.CommonLineUsage == CommonLineUsage.Off || !drawings.Any(drawing => drawing.AllowCommonLine))
                return null;
            return kerf > 0
                ? $"Common lines: {plates.Sum(plate => plate.CommonLines.Count)} group(s) at kerf {NestServerText.Number(kerf)}"
                : "Common lines: none, because no kerf is known: neither the plate's cutting settings nor the nest's machine "
                    + "gives one for this material and thickness.";
        }
    }
}
