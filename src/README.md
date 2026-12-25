# OpenNest Projects

The production projects. Everything targets .NET 8; projects marked *Windows* run on Windows only.

## Apps

| Project | Purpose |
|---------|---------|
| [OpenNest](OpenNest) | WinForms desktop app (*Windows*) |
| [OpenNest.Avalonia](OpenNest.Avalonia) | Cross-platform desktop app, in progress |
| [OpenNest.Console](OpenNest.Console) | Headless batch nesting |
| [OpenNest.Mcp](OpenNest.Mcp) | MCP server for AI tool integration; [nest server tools](../docs/mcp-nest-server-tools.md) |
| [OpenNest.Server](OpenNest.Server) | HTTP service that stores nests, drawings and shared settings |
| [OpenNest.Server.Worker](OpenNest.Server.Worker) | Runs Auto Nest jobs queued on the server; [server nesting](../docs/server-nesting.md) |

## Libraries

| Project | Purpose |
|---------|---------|
| [OpenNest.Core](OpenNest.Core) | Domain model, geometry, CNC primitives; [material-overlap diagnostics](../docs/geometry/visual-overlap-check.md) |
| [OpenNest.Engine](OpenNest.Engine) | Nesting algorithms and whole-job contracts; [nesting engines](../docs/nesting-engines.md) |
| [OpenNest.IO](OpenNest.IO) | DXF/DWG/SVG, `.nest`, G-code, BOM I/O; CAD import |
| [OpenNest.Api](OpenNest.Api) | Programmatic nesting pipeline |
| [OpenNest.Data](OpenNest.Data) | Nest server client and storage contracts; machine and cutting-parameter data |
| [OpenNest.Desktop](OpenNest.Desktop) | Desktop logic shared by the WinForms and Avalonia apps |
| [OpenNest.Reporting](OpenNest.Reporting) | PDF nest reports and part printouts; [nest reports](../docs/nest-reports.md) |

## Post processors

Plugins in [Posts](Posts), loaded from the `Posts/` folder beside the host app.

| Project | Purpose |
|---------|---------|
| [OpenNest.Posts.AmadaAmncF](Posts/OpenNest.Posts.AmadaAmncF) | Amada lasers with the AMNC-F control, from the manual (not run on a machine yet); [output](../docs/amada-amnc-f-post-output.md) |
| [OpenNest.Posts.Cincinnati](Posts/OpenNest.Posts.Cincinnati) | Cincinnati CL lasers; [output](../docs/cincinnati-post-output.md) |
| [OpenNest.Posts.CincinnatiCIFiber](Posts/OpenNest.Posts.CincinnatiCIFiber) | Cincinnati CI Fiber lasers; [output](../docs/cincinnati-ci-fiber-post-output.md) |
| [OpenNest.Posts.GravographIS](Posts/OpenNest.Posts.GravographIS) | Gravograph IS8000 |
| [OpenNest.Posts.HyperthermPhoenix](Posts/OpenNest.Posts.HyperthermPhoenix) | Hypertherm EDGE Pro / Phoenix plasma (HPR260XD); [output](../docs/hypertherm-phoenix-post-output.md) |

## Development tools

| Project | Purpose |
|---------|---------|
| [OpenNest.Benchmark](OpenNest.Benchmark) | Head-to-head engine comparison |
| [OpenNest.Training](OpenNest.Training) | ML data collection (*Windows*) and the [sketch search](OpenNest.Training/sketch-search/README.md) prototype |
