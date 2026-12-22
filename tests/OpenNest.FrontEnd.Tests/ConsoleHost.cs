using System.Reflection;
using OpenNest.Desktop;

namespace OpenNest.FrontEnd.Tests;

/// <summary>Runs the console front end in-process. Import with <c>using static</c>.</summary>
internal static class ConsoleHost
{
    /// <summary>Calls <c>NestConsole.Run</c> and returns its exit code.</summary>
    public static int RunConsole(params string[] args) => (int)Method("Run").Invoke(null, [args])!;

    /// <summary>Calls <c>NestConsole.RunWith</c>, so the run uses <paramref name="shared"/> as its shared settings.</summary>
    public static int RunConsoleWith(SharedSettingsSource shared, params string[] args) =>
        (int)Method("RunWith").Invoke(null, [args, () => shared])!;

    private static MethodInfo Method(string name) => Assembly.Load("OpenNest.Console").GetType("NestConsole")!
        .GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
}
