using System.Runtime.CompilerServices;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// Gives the test process its own empty settings folder (<see cref="AppDataDirectory.Variable"/>),
/// so code that reads stored settings, such as an estimate reading the shop rates, never reads
/// this PC's files or reaches its nest server.
/// </summary>
internal static class IsolatedAppData
{
#pragma warning disable CA2255 // Must run before anything reads the settings folder.
    [ModuleInitializer]
    internal static void Redirect() =>
        Environment.SetEnvironmentVariable(AppDataDirectory.Variable,
            Path.Combine(Path.GetTempPath(), "OpenNest.FrontEnd.Tests", Guid.NewGuid().ToString("N")));
#pragma warning restore CA2255
}
