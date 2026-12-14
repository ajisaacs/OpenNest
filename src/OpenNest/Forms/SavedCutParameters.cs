using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Forms
{
    /// <summary>
    /// The cut-time settings last used in Calculate Cut Time or the simulator, shared with
    /// anything else that estimates cut time (such as reports). The rules live in
    /// <see cref="SavedCutTimeSettings"/>; this reads and writes them through the app settings.
    /// </summary>
    internal static class SavedCutParameters
    {
        /// <summary>
        /// What times <paramref name="nest"/>: the saved feed, hole feed, rapid, pierce and etch
        /// choice, with the acceleration and head raise time of the nest's machine, and its rapid speed and the rates it sets
        /// for the nest's thickness in place of the saved ones. A nest with no machine on file has no acceleration.
        /// </summary>
        public static CutParameters Load(Nest nest) => Load(nest, MachineSettings.FindMachine(nest.Machine));

        /// <summary>As <see cref="Load(Nest)"/>, with the nest's <paramref name="machine"/> already found.</summary>
        public static CutParameters Load(Nest nest, MachineConfig machine) => Current().ToCutParameters(nest, machine);

        /// <summary>
        /// Remembers <paramref name="parameters"/>, except the rates <paramref name="process"/>
        /// and <paramref name="machine"/> filled the boxes with (see <see cref="SavedCutTimeSettings.Remember"/>).
        /// </summary>
        public static void Save(CutParameters parameters, CutTimeProcess process, MachineConfig machine)
        {
            var saved = Current().Remember(parameters, process, machine);
            var settings = Properties.Settings.Default;
            settings.LastFeedrate = saved.Feedrate;
            settings.LastHoleFeedrate = saved.HoleFeedrate;
            settings.LastRapidFeedrate = saved.RapidFeedrate;
            settings.LastPierceTime = saved.PierceSeconds;
            settings.CutTimeSkipEtch = saved.SkipEtch;
            settings.Save();
        }

        private static SavedCutTimeSettings Current()
        {
            var settings = Properties.Settings.Default;
            return new SavedCutTimeSettings(
                settings.LastFeedrate,
                settings.LastHoleFeedrate,
                settings.LastRapidFeedrate,
                settings.LastPierceTime,
                settings.CutTimeSkipEtch);
        }
    }
}
