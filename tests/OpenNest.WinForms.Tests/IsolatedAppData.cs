using System.Runtime.CompilerServices;

namespace OpenNest.WinForms.Tests;

/// <summary>
/// Gives the test process its own empty settings folder (<see cref="AppDataDirectory.Variable"/>),
/// so dialogs that read stored settings, such as Edit Plate reading the machines and shop rates,
/// never read this PC's files, reach its nest server, rewrite its shared settings cache or seed
/// its Machines folder. The user settings are redirected separately (<see cref="IsolatedUserSettings"/>).
/// </summary>
internal static class IsolatedAppData
{
#pragma warning disable CA2255 // Must run before anything reads the settings folder.
    [ModuleInitializer]
    internal static void Redirect() =>
        Environment.SetEnvironmentVariable(AppDataDirectory.Variable,
            Path.Combine(Path.GetTempPath(), "OpenNest.WinForms.Tests", Guid.NewGuid().ToString("N"), "AppData"));
#pragma warning restore CA2255
}
