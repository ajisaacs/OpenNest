using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using OpenNest.Desktop;
using OpenNest.Engine.BestFit;
using OpenNest.IO;
using OpenNest.Mcp.Database;
using OpenNest.Shapes;
using CncProgram = OpenNest.CNC.Program;

namespace OpenNest.Mcp.Tools
{
    [McpServerToolType]
    public class InputTools
    {
        private readonly NestSession _session;

        // The nest server load_nest reads saved nests from; null when the session has none.
        private readonly NestServerContext _server;

        // Gives the post reading a program the nest server's settings; null reads with this PC's.
        private readonly MachineSettingsSource _machines;

        public InputTools(NestSession session, NestServerContext server = null, MachineSettingsSource machines = null)
        {
            _session = session;
            _server = server;
            _machines = machines;
        }

        [McpServerTool(Name = "load_nest", Title = "Load Nest", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Load a nest into the session from a .nest file or from the nest server, to inspect, nest, plan, post "
                + "or export it. Also rebuilds the nest a posted CNC program (.cnc, .nc) cuts, read back by the post "
                + "that recognizes it: sheets, material, parts in the program's cut order and each part's own "
                + "pierce, lead-in and cut moves. Replaces the whole session: the nest and any plates and drawings "
                + "created in it. Changes nothing on the server or in the program; save_server_nest saves the session's nest "
                + "to the server and save_nest to a .nest file. "
                + "Returns the nest's material, plates and drawings, and warnings for anything that could not be read."
        )]
        public async Task<string> LoadNest(
            [Description(
                "Absolute path to a .nest file, or a saved nest's id or exact name on the nest server (e.g. N26-0001). "
                    + "Read as a file when it ends in .nest or is a rooted path; otherwise as a server nest."
            )]
                string nest,
            [Description("For a posted program: the post that reads it, as list_posts shows it (default: the one that recognizes it)")]
                string readWith = null,
            [Description("For a posted program: folder holding post processor DLLs (default: Posts beside this server)")]
                string postsDir = null,
            CancellationToken cancellationToken = default
        )
        {
            nest = nest?.Trim() ?? "";
            if (nest.Length == 0)
                return NestServerText.Error("give a .nest file's absolute path, or a saved nest's id or exact name.");
            if (Path.IsPathRooted(nest) && ProgramTools.IsProgramFile(nest, postsDir))
                return OfflineNotice.AddTo(LoadProgram(nest, readWith, postsDir), _machines);
            if (IsNestFile(nest))
                return LoadFile(nest);

            // The file route above needs no server; only a server nest does.
            var unavailable = _server == null ? "this session has no nest server." : _server.Error;
            if (unavailable != null)
                return NestServerText.Error(
                    $"'{nest}' is not a .nest file path, and no saved nest can be read from the nest server: {unavailable}");

            return await _server.RunAsync(async () =>
            {
                var (loaded, record, warnings, error) = await new NestServerLookup(_server).ReadNestAsync(nest, cancellationToken);
                if (loaded == null)
                    return NestServerText.Error(error);
                var answer = Replace(loaded, $"id {record.Id} | revision {record.Revision} | {record.Status}", warnings);
                // save_server_nest saves over this revision only.
                _session.ServerSave.Bind(record.Id, _server.ServerUrl, record.Revision, warnings);
                return answer;
            });
        }

        // A .nest file when the text ends in .nest or is a rooted path; otherwise a server nest's id or name.
        internal static bool IsNestFile(string nest) =>
            nest.EndsWith(".nest", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(nest);

        private string LoadFile(string path)
        {
            if (ToolRefusals.MissingFile(path) is { } missing)
                return missing;

            try
            {
                var reader = new NestReader(path) { BestFitStore = BestFitCacheStore.Shared };
                var loaded = reader.Read();
                return Replace(loaded, $"file {Path.GetFullPath(path)}", reader.Warnings);
            }
            catch (Exception ex)
            {
                return $"Error: '{path}' could not be read as a nest ({ex.Message}); the session is unchanged.";
            }
        }

        private string LoadProgram(string path, string readWith, string postsDir)
        {
            var program = ProgramTools.Read(path, readWith, postsDir, _machines, out var summary, out var error);
            if (program == null)
                return error + " The session is unchanged.";

            var built = OpenNest.CNC.Reading.PostedNestBuilder.Build(program);
            if (built.Nest.Plates.Count == 0)
                return $"Error: '{path}' holds no sheet to rebuild; the session is unchanged.";

            var sb = new StringBuilder(summary);
            ProgramTools.AppendWarnings(sb, built.Warnings.ToList());
            sb.Append(Replace(built.Nest, $"program {Path.GetFullPath(path)} (not saved)"));
            _session.ProgramSource = (Path.GetFullPath(path), program.Sha256);
            return sb.ToString();
        }

        // The one place a whole nest enters the session, from a file or from the server: it replaces
        // the session's nest with its plates and drawings, and drops a plan made for those plates.
        private string Replace(Nest loaded, string source, IReadOnlyList<string> warnings = null)
        {
            // Summarized before the swap, so a nest that cannot be read through leaves the session as it was.
            var summary = Summarize(loaded);
            var replaced = _session.Replace(loaded);

            var sb = new StringBuilder();
            sb.AppendLine($"Loaded nest: {(string.IsNullOrWhiteSpace(loaded.Name) ? "(unnamed)" : loaded.Name)} | {source}");
            if (warnings is { Count: > 0 })
                sb.AppendLine($"Not everything could be read ({warnings.Count}); the session's nest is without it:")
                    .Append(NestServerText.WarningLines(warnings));
            return sb.Append(replaced).Append(summary).ToString();
        }

        // What load_nest says of a nest, whichever source it came from.
        private static string Summarize(Nest loaded)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Material: {MaterialOf(loaded)} | units {loaded.Units}");
            sb.AppendLine($"Plates: {loaded.Plates.Count}");

            for (var i = 0; i < loaded.Plates.Count; i++)
            {
                var plate = loaded.Plates[i];
                var work = plate.WorkArea();
                sb.AppendLine(
                    $"  Plate {i}: {SheetSizes.Format(plate.Size)}, "
                        + $"parts={plate.Parts.Count}, "
                        + $"utilization={plate.Utilization():P1}, "
                        + $"work area={work.Width:F1} x {work.Length:F1}"
                );
            }

            var drawings = loaded.Drawings.Where(d => !d.IsCutOff).ToList();
            sb.AppendLine($"Drawings: {drawings.Count}");

            foreach (var dwg in drawings)
            {
                var bbox = dwg.Program.BoundingBox();
                sb.AppendLine(
                    $"  {dwg.Name}: bbox={bbox.Width:F2} x {bbox.Length:F2}, "
                        + $"required={dwg.Quantity.Required}, nested={dwg.Quantity.Nested}"
                        + (RotationLimits.Describe(dwg) is var limits && limits != "any" ? $", rotation={limits}" : "")
                );
            }

            return sb.ToString();
        }

        // Material, grade and thickness with the shop's name for it, or (none) for a nest that has neither.
        private static string MaterialOf(Nest nest)
        {
            if (string.IsNullOrWhiteSpace(nest.Material?.Name) && nest.Thickness == 0)
                return "(none)";
            var text = NestServerText.Material(nest.Material?.Name, nest.Material?.Grade, nest.Thickness, nest.Units);
            return nest.ThicknessName.Length > 0 ? $"{text} ({nest.ThicknessName})" : text;
        }

        [McpServerTool(Name = "save_nest", Title = "Save Nest to File", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Save the session's nest (all its drawings and plates) to a .nest file.")]
        public string SaveNest(
            [Description("Absolute path for the output .nest file")] string path,
            [Description("Name for the nest (optional)")] string name = null
        )
        {
            var nest = _session.Nest;

            if (nest.Drawings.Count == 0)
                return "Error: no drawings in session to save";

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            // A name given here renames the session's nest once the file is written. Without one
            // an unnamed nest is saved under the file's name, for that file only.
            var sessionName = nest.Name;
            nest.Name = name ?? DefaultName(path);
            var written = false;
            try
            {
                var writer = new NestWriter(nest) { BestFitStore = BestFitCacheStore.Shared };
                written = writer.Write(path);
            }
            finally
            {
                if (!written || name == null)
                    nest.Name = sessionName;
            }

            if (!written)
                return "Error: failed to write nest file";

            return $"Saved nest to {path}\n  Drawings: {nest.Drawings.Count}\n  Plates: {nest.Plates.Count}";
        }

        private string DefaultName(string path) =>
            string.IsNullOrWhiteSpace(_session.Nest.Name) ? Path.GetFileNameWithoutExtension(path) : _session.Nest.Name;

        [McpServerTool(Name = "import_drawing", Title = "Import Drawing File", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Import a DXF, DWG or SVG file as a new session drawing. Returns drawing name and bounding box.")]
        public string ImportDrawing(
            [Description("Absolute path to the drawing file")] string path,
            [Description("Name for the drawing (defaults to filename without extension)")]
                string name = null,
            [Description("How many of an SVG's units make an inch; required only when the file does not state its real-world size")]
                double? svgUnitsPerInch = null
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (ToolRefusals.MissingFile(path) is { } missing)
                return missing;

            try
            {
                var drawing = CadImporter.ImportDrawing(
                    path,
                    new CadImportOptions
                    {
                        Name = name,
                        DrawingUnits = _session.Nest.Units,
                        SvgUserUnitsPerInch = svgUnitsPerInch,
                    },
                    out var warnings
                );
                if (!_session.TryAddDrawing(drawing))
                    return NameClash(drawing.Name, "imported");

                var bbox = drawing.Program.BoundingBox();
                return $"Imported drawing '{drawing.Name}': bbox={bbox.Width:F2} x {bbox.Length:F2}"
                    + ImportWarnings(warnings);
            }
            catch (System.Exception ex)
            {
                return $"Error: failed to import '{path}': {ex.Message}";
            }
        }

        // What import said about the file, each on its own line after the result.
        private static string ImportWarnings(IReadOnlyList<string> warnings) =>
            warnings.Count == 0
                ? ""
                : Environment.NewLine + NestServerText.WarningLines(warnings).TrimEnd();

        [McpServerTool(Name = "create_drawing", Title = "Create Drawing", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "Create a session drawing from a built-in shape or G-code string. Shape can be: rectangle, circle, l_shape, t_shape, gcode."
        )]
        public string CreateDrawing(
            [Description("Name for the drawing")] string name,
            [Description("Shape type: rectangle, circle, l_shape, t_shape, gcode")] string shape,
            [Description("Width of the shape (not used for circle or gcode)")] double width = 10,
            [Description("Length of the shape (not used for circle or gcode)")] double length = 10,
            [Description("Radius for circle shape")] double radius = 5,
            [Description("G-code string (only used when shape is 'gcode')")] string gcode = null
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            // A nest keeps one drawing per name, and a drawing without one cannot join it.
            if (name == null)
                return "Error: name is required";
            if (_session.GetDrawing(name) != null)
                return NameClash(name, "created");

            ShapeDefinition shapeDef;

            switch (shape.ToLower())
            {
                case "rectangle":
                    shapeDef = new RectangleShape
                    {
                        Name = name,
                        Width = width,
                        Length = length,
                    };
                    break;

                case "circle":
                    shapeDef = new CircleShape { Name = name, Diameter = radius * 2 };
                    break;

                case "l_shape":
                    shapeDef = new LShape
                    {
                        Name = name,
                        Width = width,
                        Height = length,
                    };
                    break;

                case "t_shape":
                    shapeDef = new TShape
                    {
                        Name = name,
                        Width = width,
                        Height = length,
                    };
                    break;

                case "gcode":
                    if (string.IsNullOrWhiteSpace(gcode))
                        return "Error: gcode parameter is required when shape is 'gcode'";
                    var pgm = ParseGcode(gcode);
                    if (pgm == null)
                        return "Error: failed to parse G-code";
                    var gcodeDrawing = new Drawing(name, pgm);
                    gcodeDrawing.Color = Drawing.GetNextColor();
                    if (!_session.TryAddDrawing(gcodeDrawing))
                        return NameClash(name, "created");
                    var gcodeBbox = pgm.BoundingBox();
                    return $"Created drawing '{name}': bbox={gcodeBbox.Width:F2} x {gcodeBbox.Length:F2}";

                default:
                    return $"Error: unknown shape '{shape}'. Use: rectangle, circle, l_shape, t_shape, gcode";
            }

            var drawing = shapeDef.GetDrawing();
            drawing.Color = Drawing.GetNextColor();
            if (!_session.TryAddDrawing(drawing))
                return NameClash(drawing.Name, "created");

            var bbox = drawing.Program.BoundingBox();
            return $"Created drawing '{name}': bbox={bbox.Width:F2} x {bbox.Length:F2}";
        }

        private static string NameClash(string name, string action) =>
            $"Error: a drawing named '{name}' is already in the session, and a nest keeps one drawing per name. "
            + $"Nothing was {action}; use a different name.";

        private static CncProgram ParseGcode(string gcode)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(gcode));
            var reader = new ProgramReader(stream);
            var pgm = reader.Read();
            reader.Close();
            return pgm;
        }
    }
}
