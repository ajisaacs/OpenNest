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
        /// The saved feed, hole feed, rapid, pierce and etch choice, plus the saved machine's
        /// acceleration in <paramref name="units"/>. Settings never saved (1, 1, 0) would crawl, so
        /// they fall back to <see cref="CutParameters.Default"/>.
        /// </summary>
        public static CutParameters Load(Units units) => Load(units, null);

        /// <summary>
        /// As <see cref="Load(Units)"/> in the nest's units, with the rates the nest's machine
        /// sets for its material and thickness in place of the saved ones.
        /// </summary>
        public static CutParameters Load(Nest nest) => Load(nest.Units, ProcessFor(nest));

        /// <summary>As <see cref="Load(Units)"/>, with every rate <paramref name="process"/> sets in place of the saved one.</summary>
        public static CutParameters Load(Units units, CutTimeProcess process)
        {
            var saved = Current();
            var machine = SavedCutTimeSettings.ChooseMachine(MachineSettings.LoadMachines(), saved.Machine);
            return saved.ToCutParameters(units, machine, process);
        }

        /// <summary>The process rates of the nest's machine for its thickness, or null.</summary>
        public static CutTimeProcess ProcessFor(Nest nest) =>
            nest == null ? null : CutTimeProcess.For(MachineSettings.FindMachine(nest.Machine), nest);

        /// <summary>
        /// Remembers <paramref name="parameters"/>, except the rates <paramref name="process"/>
        /// filled the dialog with (see <see cref="SavedCutTimeSettings.Remember"/>).
        /// </summary>
        public static void Save(CutParameters parameters, CutTimeProcess process = null)
        {
            var saved = Current().Remember(parameters, process);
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
                settings.CutTimeSkipEtch,
                settings.CutTimeMachine);
        }
    }
}
