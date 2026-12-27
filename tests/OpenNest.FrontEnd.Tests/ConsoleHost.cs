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

    /// <summary>Runs the console; returns its exit code and all it wrote, errors too.</summary>
    public static (int Code, string Output) RunConsoleCaptured(params string[] args)
    {
        var (output, error) = (Console.Out, Console.Error);
        var writer = new StringWriter();
        Console.SetOut(writer);
        Console.SetError(writer);
        try
        {
            return (RunConsole(args), writer.ToString());
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(error);
        }
    }

    private static MethodInfo Method(string name) => Assembly.Load("OpenNest.Console").GetType("NestConsole")!
        .GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
}
