using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using ModelContextProtocol.Server;
using OpenNest.Desktop;
using OpenNest.Diagnostics;
using OpenNest.IO;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// What leaves the session besides a .nest file: a plate or drawing as DXF or SVG, and CNC
    /// output through a post processor, behind the same pre-post verification the desktop and
    /// console run. Also the irregular sheet outline, which only a file can describe.
    /// </summary>
    [McpServerToolType]
    public class OutputTools
    {
        private readonly NestSession _session;
        private readonly MachineSettingsSource _machines;

        /// <param name="session">The open nest.</param>
        /// <param name="machines">
        /// The saved machines, for the nest's machine's post and the assist gas and density a post
        /// reads from it, and the nest server's post settings. Null posts without them: with the
        /// post a call names and its settings on this PC.
        /// </param>
        public OutputTools(NestSession session, MachineSettingsSource machines = null)
        {
            _session = session;
            _machines = machines;
        }

        /// <summary>Where post DLLs are looked for when a call names no directory.</summary>
        internal static string DefaultPostsDirectory => Path.Combine(AppContext.BaseDirectory, "Posts");

        [McpServerTool(Name = "set_plate_outline", Title = "Set Plate Outline", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Make an empty plate an irregular sheet (a remnant, a drop or a damaged sheet) from a DXF, DWG or SVG "
                + "file: its largest closed contour is the sheet and closed contours inside it are areas to keep "
                + "empty. The plate's size becomes the outline's bounding box. Only autonest_plate and autonest_job "
                + "with engine Irregular nest on an outlined sheet. Omit path to make the plate rectangular again "
                + "(it keeps the outline's bounding box as its size)."
        )]
        public string SetPlateOutline(
            [Description("Index of the empty plate")] int plateIndex,
            [Description("Absolute path to the DXF, DWG or SVG outline; omit to remove the plate's outline")]
                string path = null,
            [Description("How many of an SVG's units make an inch; required only when the file does not state its real-world size")]
                double? svgUnitsPerInch = null
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            if (!_session.TryGetPlate(plateIndex, out var plate, out var plateError))
                return plateError;
            if (SessionEdits.HoldsParts(plate))
                return $"Error: plate {plateIndex} has parts; clear it first. Nothing changed.";
            if (plate.CutOffs.Count != 0)
                return $"Error: plate {plateIndex} has cutoff definitions. Nothing changed.";

            if (string.IsNullOrWhiteSpace(path))
            {
                if (plate.Outline == null)
                    return $"Plate {plateIndex} is already rectangular: {plate.Size.Width:F2} x {plate.Size.Length:F2}";
                plate.Outline = null;
                return $"Removed the outline of plate {plateIndex}; it is a {plate.Size.Width:F2} x {plate.Size.Length:F2} rectangle.";
            }

            if (ToolRefusals.MissingFile(path) is { } missing)
                return missing;

            SheetOutline outline;
            try
            {
                var import = CadImporter.Import(
                    path,
                    new CadImportOptions
                    {
                        DrawingUnits = _session.Nest.Units,
                        SvgUserUnitsPerInch = svgUnitsPerInch,
                    }
                );
                outline = SheetOutline.FromGeometry(import.Entities);
            }
            catch (Exception ex)
            {
                return $"Error: no sheet outline from '{path}': {ex.Message} Nothing changed.";
            }

            plate.Outline = outline;
            var work = plate.WorkArea();
            var sb = new StringBuilder();
            sb.AppendLine($"Plate {plateIndex} is now an irregular sheet: {outline}");
            sb.AppendLine($"  Size (bounding box): {plate.Size.Width:F2} x {plate.Size.Length:F2}");
            sb.AppendLine($"  Material area: {outline.Area:F2}");
            sb.AppendLine($"  Areas to keep empty: {outline.Obstacles.Count}");
            sb.AppendLine($"  Work area (bounding box): {work.Width:F2} x {work.Length:F2}");
            sb.AppendLine("Nest it with autonest_plate or autonest_job using engine Irregular.");
            return sb.ToString();
        }

        [McpServerTool(Name = "export_plate", Title = "Export Plate", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Write one plate to a file in the format its extension names: .dxf (the plate and its parts' "
                + "geometry), .svg (in the nest's units) or .txt (one line per part: drawing path | X,Y | rotation). "
                + "The plate is only read."
        )]
        public string ExportPlate(
            [Description("Index of the plate to export")] int plateIndex,
            [Description("Absolute path of the .dxf, .svg or .txt file to write")] string path,
            [Description("For .svg only: write what laser software such as LightBurn needs (only cut and marked "
                + "geometry, each kind in its own layer color)")]
                bool forLaserSoftware = false,
            [Description("Replace the file if it already exists")] bool overwrite = false
        )
        {
            if (!_session.TryGetPlate(plateIndex, out var plate, out var plateError))
                return plateError;

            var format = PlateExport.FromPath(path);
            if (format is null or PlateExportFormat.Image)
                return "Error: the path must end in .dxf, .svg or .txt";
            if (forLaserSoftware)
            {
                if (format != PlateExportFormat.Svg)
                    return "Error: forLaserSoftware applies only to .svg";
                format = PlateExportFormat.SvgForLaser;
            }

            if (PrepareDestination(path, overwrite) is { } refusal)
                return refusal;

            try
            {
                PlateExport.Write(plate, _session.Nest.Units, path, format.Value, writeImage: null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                return $"Error: failed to write '{path}': {ex.Message}";
            }

            return $"Exported plate {plateIndex} ({plate.Parts.Count} parts) to {path}";
        }

        [McpServerTool(Name = "export_drawing", Title = "Export Drawing", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Write one session drawing's cut program to a .dxf or .svg file (SVG in the nest's units). The drawing is only read."
        )]
        public string ExportDrawing(
            [Description("Name of the drawing")] string drawing,
            [Description("Absolute path of the .dxf or .svg file to write")] string path,
            [Description("Replace the file if it already exists")] bool overwrite = false
        )
        {
            if (!_session.TryGetDrawing(drawing, out var found, out var drawingError))
                return drawingError;

            var extension = Path.GetExtension(path ?? "").ToLowerInvariant();
            if (extension is not (".dxf" or ".svg"))
                return "Error: the path must end in .dxf or .svg";

            if (PrepareDestination(path, overwrite) is { } refusal)
                return refusal;

            try
            {
                if (extension == ".svg")
                    Svg.ExportProgram(found.Program, path, _session.Nest.Units);
                else
                    Dxf.ExportProgram(found.Program, path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                return $"Error: failed to write '{path}': {ex.Message}";
            }

            return $"Exported drawing '{found.Name}' to {path}";
        }

        [McpServerTool(Name = "list_posts", Title = "List Post Processors", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("List the post processors post_nest can use, from the Posts folder beside this server or postsDir.")]
        public string ListPosts(
            [Description("Folder holding post processor DLLs (default: Posts beside this server)")] string postsDir = null
        )
        {
            var directory = postsDir ?? DefaultPostsDirectory;
            var loaded = PostProcessorLoader.Load(directory);

            var sb = new StringBuilder();
            if (loaded.PostProcessors.Count == 0)
                sb.AppendLine($"No post processors found in: {directory}");
            else
            {
                sb.AppendLine($"Post processors ({directory}):");
                foreach (var post in loaded.PostProcessors)
                    sb.AppendLine($"  {post.Name}: {post.Description}");
            }
            foreach (var failure in loaded.Failures)
                sb.AppendLine($"  Failed to load {failure}");
            return sb.ToString();
        }

        [McpServerTool(Name = "post_nest", Title = "Post Nest", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Write CNC output (G-code) for every plate in the session through a post processor: the one set on "
                + "the nest's machine unless post names one. Pre-post "
                + "verification runs first, as on the desktop: with any warning nothing is written unless "
                + "acknowledgeRisks is true for this call. Plan cutting (plan_cutting, apply_cutting_plan) first so "
                + "parts have lead-ins and a cut order. In Database mode the post uses the settings the nest server "
                + "holds for it (the last copy read, with a warning, while the server cannot be reached); otherwise "
                + "its saved settings on this PC. No settings are changed."
        )]
        public string PostNest(
            [Description("Absolute path of the CNC file to write; a multi-file post derives its files from it")]
                string outputPath,
            [Description("Post processor name, as list_posts shows it (default: the post of the nest's machine)")]
                string post = null,
            [Description("Explicitly accept the verification warnings this call reports, including possible head "
                + "crashes and machine or material damage, and post anyway. Applies to this call only.")]
                bool acknowledgeRisks = false,
            [Description("Post with the named post even though the nest's machine posts with another. Applies to this call only.")]
                bool allowOtherPost = false,
            [Description("Replace output files that already exist")] bool overwrite = false,
            [Description("Folder holding post processor DLLs (default: Posts beside this server)")] string postsDir = null,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrWhiteSpace(outputPath) || !Path.IsPathFullyQualified(outputPath))
                return "Error: outputPath must be an absolute path";

            var answer = ChooseAndPost(outputPath, post, acknowledgeRisks, allowOtherPost, overwrite, postsDir, cancellationToken);
            return OfflineNotice.AddTo(answer, _machines);
        }

        private string ChooseAndPost(string outputPath, string post, bool acknowledgeRisks, bool allowOtherPost,
            bool overwrite, string postsDir, CancellationToken cancellationToken)
        {
            var directory = postsDir ?? DefaultPostsDirectory;
            var loaded = PostProcessorLoader.Load(directory);
            var machinePost = _machines?.PostFor(_session.Nest, loaded.PostProcessors);
            var named = !string.IsNullOrWhiteSpace(post);
            var processor = named
                ? loaded.PostProcessors.FirstOrDefault(p => string.Equals(p.Name, post, StringComparison.OrdinalIgnoreCase))
                : machinePost?.Post;
            if (processor == null)
            {
                var problem = named
                    ? $"post processor '{post}' not found."
                    : machinePost?.Problem ?? "the saved machines are not available; name the post.";
                var available = loaded.PostProcessors.Count == 0
                    ? $"No post processors found in: {directory}"
                    : $"Available: {string.Join(", ", loaded.PostProcessors.Select(p => p.Name))}";
                return $"Error: {problem} {available}";
            }

            if (!allowOtherPost && machinePost?.Mismatch(processor) is { } mismatch)
                return $"Posting blocked: {mismatch} No output was written. To post it with {processor.Name} anyway, "
                    + "call post_nest again with allowOtherPost=true.";

            if (!_session.Nest.Plates.Any(p => p.Parts.Count != 0))
                return "Error: no plate has parts; nothing to post";

            return PreparePost(processor)
                ?? Post(_session.Nest, processor, _machines?.SavedPostValuesFor(_session.Nest), outputPath, acknowledgeRisks,
                    overwrite, cancellationToken);
        }

        // Gives the post the nest server's settings for it, when the server holds them, and then what
        // it reads from the nest and its machine, as the desktop does before each post. Returns why
        // the server's settings are unusable, or null.
        private string PreparePost(IPostProcessor processor)
        {
            // First: PrepareForNest may choose from the settings, such as Cincinnati CL's cut library.
            if (processor is IJsonConfigPostProcessor json && _machines?.Shared.LoadPostSettings(json) is { } problem)
                return $"Error: {SharedSettingsSource.OneLine(problem)}";

            if (processor is IPostProcessorNestAware nestAware)
                nestAware.PrepareForNest(_session.Nest);

            // The assist gas and density the nest's machine holds, which a post cannot look up.
            if (_machines != null && processor is IPostProcessorMachineAware machineAware)
                machineAware.UseMachineValues(_session.Nest, _machines.SavedPostValuesFor(_session.Nest));

            if (processor is IPostProcessorSourceAware sourceAware)
                sourceAware.UseSource(_session.Nest,
                    new PostSource(
                        Forms.MainStatusText.DisplayVersion(typeof(OutputTools).Assembly), Environment.UserName)
                    {
                        Revision = _session.ServerSave.Revision,
                        Edited = _session.ServerSave.IsEdited,
                    });
            return null;
        }

        private static string Post(Nest nest, IPostProcessor processor, PostMachineValues machineValues, string outputPath,
            bool acknowledgeRisks, bool overwrite, CancellationToken cancellationToken)
        {
            // A common line cut once needs a post that writes it; none falls back to cutting it twice.
            try
            {
                CNC.CommonLineCuts.EnsurePostable(nest, processor);
            }
            catch (InvalidOperationException ex)
            {
                return $"Error: {ex.Message} No output was written.";
            }

            // Verification runs fresh on every call; its consent never outlives this call.
            var verification = PostVerificationAnalyzer.AnalyzeForPost(nest, processor, cancellationToken, machineValues);
            var sb = new StringBuilder();
            sb.AppendLine(verification.ToDisplayText());
            if (!verification.CanPost(acknowledgeRisks))
            {
                sb.AppendLine("Posting blocked: review these warnings. No output was written. To accept the risks, "
                    + "including possible head crashes and machine or material damage, call post_nest again with "
                    + "acknowledgeRisks=true.");
                return sb.ToString();
            }

            var outputs = processor is IMultiFilePostProcessor multiFile
                ? multiFile.GetOutputFiles(nest, outputPath).ToList()
                : new List<string> { outputPath };
            if (!overwrite && outputs.FirstOrDefault(File.Exists) is { } existing)
                return sb + $"Error: {existing} already exists. Pass overwrite=true to replace it. No output was written.";

            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            try
            {
                processor.Post(nest, outputPath);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                return sb + $"Error: {processor.Name} failed: {ex.Message}";
            }

            foreach (var file in outputs)
                sb.AppendLine($"Post: {processor.Name} -> {file}");
            return sb.ToString();
        }

        private static string PrepareDestination(string path, bool overwrite)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                return "Error: path must be an absolute path";
            if (!overwrite && File.Exists(path))
                return $"Error: {path} already exists. Pass overwrite=true to replace it.";

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            return null;
        }
    }
}
