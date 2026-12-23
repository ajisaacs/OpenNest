using System;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenNest;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Desktop.Packaging;
using OpenNest.Engine.Jobs;
using OpenNest.Mcp;
using OpenNest.Mcp.Database;
using OpenNest.Mcp.Tools;

NestingEngineRegistry.LoadPlugins(Path.Combine(AppContext.BaseDirectory, "Engines"));
var builder = Host.CreateApplicationBuilder(args);

// stdout carries the JSON-RPC stream; console logs must go to stderr or they corrupt it.
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

using var toolGate = new SessionToolGate();
builder.Services.AddSingleton<NestSession>();
// Database-mode tools read storage.json and the desktop settings once, at first use.
builder.Services.AddSingleton(_ => NestServerContext.Load());
// estimate_nest reads the nest's machine (process rates, acceleration, leads) and the shop rates as
// the desktop does, through one shared-settings source the host disposes: its copy of the server's
// shared settings is re-read only when stale, not on every call.
builder.Services.AddSingleton(_ => SharedSettingsSource.FromStorageFile());
builder.Services.AddSingleton(services => new MachineSettingsSource(services.GetRequiredService<SharedSettingsSource>(),
    new MachineUserSettingsFile(UserSettingsFile.DefaultPath))
{
    // Their processes give nests their kerf, feeds and pierce time, as in the desktop.
    Posts = PostProcessorLoader.Load(OutputTools.DefaultPostsDirectory).PostProcessors,
});
// export_package keeps what generic part names stand for where the desktop does.
builder.Services.AddSingleton(_ =>
{
    var storage = NestStorageSettings.Load(NestStorageSettings.DefaultPath);
    return new ExportedPackageLog(() => storage, new ExportedPackageFiles(ExportedPackageFiles.DefaultDirectory), Environment.UserName);
});
builder.Services.AddSingleton(services => MachineLookup.From(services.GetRequiredService<MachineSettingsSource>()));
builder.Services.AddSingleton(services => ShopRatesLookup.From(services.GetRequiredService<MachineSettingsSource>()));
builder
    .Services.AddMcpServer()
    // One tool at a time; a failed call (an "Error:" line, or an exception) is marked isError.
    .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrorResults.CallToolFilter(toolGate)))
    .WithStdioServerTransport()
    .WithToolsFromAssembly(typeof(Program).Assembly);

var app = builder.Build();
await app.RunAsync();
