using OpenNest.Desktop;

namespace OpenNest.Mcp
{
    /// <summary>
    /// Says in a tool's answer that the nest server could not be reached. Every such answer says
    /// so, not only the session's first, because each is read on its own.
    /// </summary>
    internal static class OfflineNotice
    {
        /// <summary>
        /// <paramref name="answer"/> after a warning line when the last read of the server's shared
        /// settings failed; <paramref name="answer"/> as it is otherwise, in File mode, or without
        /// <paramref name="machines"/>.
        /// </summary>
        public static string AddTo(string answer, MachineSettingsSource machines) =>
            machines?.Shared.OfflineWarning is { } warning
                ? $"Warning: {SharedSettingsSource.OneLine(warning)}\n{answer}"
                : answer;
    }
}
