using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// The cut-time values last used, in the user settings both apps share (WinForms names and
    /// text, see <see cref="SavedCutTimeSettings"/>).
    /// </summary>
    internal static class CutTimeSettingsFile
    {
        public static SavedCutTimeSettings Read() =>
            SavedCutTimeSettings.Read(UserSettingsFile.Read(UserSettingsFile.DefaultPath));

        /// <summary>
        /// Remembers the feeds, pierce and etch choice, except the rates <paramref name="process"/>
        /// and <paramref name="machine"/> filled the boxes with (see <see cref="SavedCutTimeSettings.Remember"/>).
        /// </summary>
        public static void Save(CutParameters parameters, CutTimeProcess process, MachineConfig machine) =>
            UserSettingsFile.Update(UserSettingsFile.DefaultPath, settings =>
                SavedCutTimeSettings.Read(settings).Remember(parameters, process, machine).WriteTo(settings));
    }
}
