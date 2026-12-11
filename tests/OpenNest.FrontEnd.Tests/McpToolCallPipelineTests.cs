using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO.Pipelines;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// Tool calls through the SDK's own request pipeline with the call-tool filter Program.cs installs:
/// an in-process server and client joined by pipes, so what is asserted is what a client receives.
/// Only session tools that touch nothing outside the process are registered.
/// </summary>
public sealed class McpToolCallPipelineTests : IAsyncLifetime
{
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(30);

    private readonly Pipe clientToServer = new();
    private readonly Pipe serverToClient = new();
    private readonly CancellationTokenSource stop = new();
    private readonly SessionToolGate gate = new();
    private readonly CapturedLogs logs = new();
    private ServiceProvider provider = null!;
    private Task running = Task.CompletedTask;
    private McpClient client = null!;

    public async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(logs));
        services.AddSingleton<NestSession>();
        services
            .AddMcpServer()
            .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrorResults.CallToolFilter(gate)))
            .WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream())
            .WithTools<SetupTools>()
            .WithTools<InspectionTools>()
            .WithTools<ThrowingTools>();
        provider = services.BuildServiceProvider();
        running = provider.GetRequiredService<McpServer>().RunAsync(stop.Token);
        client = await McpClient.CreateAsync(
            new StreamClientTransport(clientToServer.Writer.AsStream(), serverToClient.Reader.AsStream()))
            .WaitAsync(Watchdog);
    }

    public async Task DisposeAsync()
    {
        await client.DisposeAsync();
        stop.Cancel();
        try
        {
            await running.WaitAsync(Watchdog);
        }
        catch (OperationCanceledException)
        {
        }

        await provider.DisposeAsync();
        gate.Dispose();
        stop.Dispose();
    }

    private async Task<CallToolResult> Call(string tool, params (string Name, object? Value)[] arguments) =>
        await client.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value)).AsTask().WaitAsync(Watchdog);

    private static string OnlyText(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    [Fact]
    public async Task AToolsErrorTextComesBackMarkedAsAnError()
    {
        var result = await Call("inspect_plate", ("plateIndex", 7));

        Assert.True(result.IsError);
        Assert.Equal("Error: plate 7 not found", OnlyText(result));
    }

    [Fact]
    public async Task ASuccessComesBackUnmarked()
    {
        var created = await Call("create_plate", ("width", 60), ("length", 120));
        var inspected = await Call("inspect_plate", ("plateIndex", 0));

        Assert.NotEqual(true, created.IsError);
        Assert.StartsWith("Created plate 0: 60.0 x 120.0", OnlyText(created));
        Assert.NotEqual(true, inspected.IsError);
        Assert.StartsWith("Plate 0:", OnlyText(inspected));
    }

    [Fact]
    public async Task AnExceptionAToolLetsEscapeComesBackAsAnErrorWithItsMessage()
    {
        var result = await Call("throw_failure", ("message", "the strategy failed"));

        Assert.True(result.IsError);
        Assert.Equal("Error: the strategy failed", OnlyText(result));
        // The result carries only the message; the exception itself goes to the log (stderr in the server).
        var logged = Assert.Single(logs.Errors, entry => entry.Category == typeof(ToolErrorResults).FullName);
        Assert.Equal("the strategy failed", Assert.IsType<InvalidOperationException>(logged.Exception).Message);
        Assert.Contains("throw_failure", logged.Message);
    }

    [Fact]
    public async Task AWrongOrMissingArgumentComesBackAsAnErrorThatSaysWhy()
    {
        var wrongType = await Call("inspect_plate", ("plateIndex", "seven"));
        var missing = await Call("inspect_plate");

        // Without the filter the SDK answers both with only "An error occurred invoking 'inspect_plate'."
        Assert.True(wrongType.IsError);
        Assert.StartsWith("Error: ", OnlyText(wrongType));
        Assert.DoesNotContain("An error occurred invoking", OnlyText(wrongType));
        Assert.True(missing.IsError);
        Assert.StartsWith("Error: ", OnlyText(missing));
        Assert.Contains("plateIndex", OnlyText(missing));
    }

    [Fact]
    public async Task AnUnknownToolStaysAProtocolError()
    {
        var error = await Assert.ThrowsAsync<McpProtocolException>(() => Call("no_such_tool"));

        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
        Assert.Contains("no_such_tool", error.Message);
    }

    [Fact]
    public async Task TheSessionStillWorksAfterAFailedCall()
    {
        await Call("throw_failure", ("message", "first"));
        await Call("inspect_plate", ("plateIndex", "seven"));

        var created = await Call("create_plate", ("width", 10), ("length", 20));

        Assert.NotEqual(true, created.IsError);
        Assert.StartsWith("Created plate 0", OnlyText(created));
    }

    private sealed class CapturedLogs : ILoggerProvider
    {
        public ConcurrentQueue<(string Category, string Message, Exception? Exception)> Errors { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Capture(CapturedLogs owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                    owner.Errors.Enqueue((category, formatter(state, exception), exception));
            }
        }
    }

    [McpServerToolType]
    private sealed class ThrowingTools
    {
        [McpServerTool(Name = "throw_failure")]
        [Description("Throws, as a tool does when an engine or a strategy it calls throws.")]
        public static string Throw(string message) => throw new InvalidOperationException(message);
    }
}
