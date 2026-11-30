using System.Collections.Generic;
using System.Linq;
using OpenNest.Desktop.Interaction;

namespace OpenNest.Forms
{
    /// <summary>
    /// The guard for plate commands (WinForms IsPlateWorkBusy): a running nesting job, or a
    /// busy active tool on any view of the nest. The Select tool counts as busy while anything
    /// is selected, as the WinForms select action does.
    /// </summary>
    public static class PlateWorkGuard
    {
        /// <summary>What a refused plate command tells the user.</summary>
        public const string BusyMessage = "Finish or cancel the current nesting or plate action first.";

        /// <summary>Whether a plate command must wait: <paramref name="jobRunning"/>, or a busy tool among <paramref name="tools"/>.</summary>
        public static bool IsBusy(bool jobRunning, IEnumerable<PlateTool> tools) =>
            jobRunning || (tools ?? Enumerable.Empty<PlateTool>()).Any(tool => tool?.IsBusy == true);
    }
}
