using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using ModelContextProtocol.Server;
using OpenNest.CNC.Reading;
using OpenNest.Desktop;
using OpenNest.IO;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Posted programs read back through the post that reads them: load_nest rebuilds a nest from
    /// one, and compare_programs compares two. See docs/posted-program-import.md.
    /// </summary>
    [McpServerToolType]
    public class ProgramTools
    {
        private const int ShownWarnings = 20;

        private readonly NestSession _session;

        // Gives the reading posts the nest server's settings; null reads with this PC's.
        private readonly MachineSettingsSource _machines;

        public ProgramTools(NestSession session = null, MachineSettingsSource machines = null)
        {
            _session = session;
            _machines = machines;
        }

        [McpServerTool(Name = "compare_programs", Title = "Compare Posted Programs", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "Compare two posted CNC programs (G-code) for the same layout, such as one another CAM system wrote "
                + "and one post_nest wrote: parts, contours by cutting condition, pierces, cut, lead and rapid "
                + "lengths, head raises, estimated time at placeholder feeds, and per contour (matched by "
                + "geometry) the pierce point, direction, compensation side, condition and position in the cut "
                + "order. Each file is read by the post that recognizes it, or readWith. Changes no nest or file; like "
                + "list_posts, it loads the post processor DLLs in postsDir."
        )]
        public string ComparePrograms(
            [Description("Absolute path of the first program (shown as A)")] string programA,
            [Description("Absolute path of the second program (shown as B)")] string programB,
            [Description("Post that reads both files, as list_posts shows it (default: the one that recognizes each)")]
                string readWith = null,
            [Description("Folder holding post processor DLLs (default: Posts beside this server)")] string postsDir = null
        ) => OfflineNotice.AddTo(Compare(programA, programB, readWith, postsDir), _machines);

        private string Compare(string programA, string programB, string readWith, string postsDir)
        {
            var a = Read(programA, readWith, postsDir, _machines, out var summaryA, out var errorA);
            if (a == null)
                return errorA;
            var b = Read(programB, readWith, postsDir, _machines, out var summaryB, out var errorB);
            if (b == null)
                return errorB;

            var result = PostedProgramComparison.Compare(a, b);
            var rows = PostedProgramEstimates.Rows(a, b, CutParameters.Default);
            var changed = SessionSourceChanged(programA, a) ?? SessionSourceChanged(programB, b);
            var sb = new StringBuilder();
            if (changed != null)
                sb.AppendLine(changed);
            sb.Append("A: ").Append(summaryA)
                .Append("B: ").Append(summaryB)
                .AppendLine()
                .Append(PostedProgramComparisonReport.ToText(result, rows));
            if (changed != null)
                sb.AppendLine(changed);
            return sb.ToString();
        }

        // A warning when path is the program load_nest rebuilt the session's nest from and it has
        // changed since: the nest and this comparison then come from different versions of it.
        private string SessionSourceChanged(string path, PostedProgram read)
        {
            if (_session?.ProgramSource is not { } source
                || !string.Equals(source.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                || string.Equals(source.Sha256, read.Sha256, StringComparison.Ordinal))
                return null;
            return $"WARNING: '{path}' changed after load_nest rebuilt the session's nest from it (SHA-256 "
                + $"{PostedProgramFiles.Short(source.Sha256)} then, {PostedProgramFiles.Short(read.Sha256)} now): the "
                + "session's nest and this comparison come from different versions of the file.";
        }

        /// <summary>
        /// True when <paramref name="path"/> is not a nest, zip or CAD file and a post in
        /// <paramref name="postsDir"/> opens its extension.
        /// </summary>
        internal static bool IsProgramFile(string path, string postsDir)
        {
            if (path.EndsWith(NestFormat.FileExtension, StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || CadFormats.IsCadFile(path))
                return false;
            return PostedProgramFiles.IsReadable(Posts(postsDir), path);
        }

        /// <summary>
        /// Reads <paramref name="path"/> with the settings its post posts with: the nest server's from
        /// <paramref name="machines"/> when it holds them, else this PC's. Null with the reason as an
        /// error text when it cannot. <paramref name="summary"/> says what was read, with its notes and
        /// first warnings.
        /// </summary>
        internal static PostedProgram Read(string path, string readWith, string postsDir, MachineSettingsSource machines,
            out string summary, out string error)
        {
            summary = null;
            if (ToolRefusals.MissingFile(path) is { } missing)
            {
                error = missing;
                return null;
            }

            var posts = Posts(postsDir);
            var problems = machines?.Shared.LoadReaderSettings(posts);
            var reader = PostedProgramFiles.FindReader(posts, path, readWith, out var reason);
            if (reader == null)
            {
                error = $"Error: cannot read '{path}': {reason}";
                return null;
            }
            if (problems != null && problems.TryGetValue(reader, out var problem))
            {
                error = $"Error: cannot read '{path}': {SharedSettingsSource.OneLine(problem)}";
                return null;
            }

            PostedProgram program;
            try
            {
                program = PostedProgramFiles.Read(reader, path);
            }
            catch (PostedProgramReadException ex)
            {
                error = $"Error: '{path}' is not a program {reader.Name} reads: {ex.Message}";
                return null;
            }

            error = null;
            var sb = new StringBuilder();
            sb.AppendLine($"{Path.GetFullPath(path)} read by {reader.Name}: {program.Sheets.Count} sheet(s), "
                + $"{program.Sheets.Sum(s => s.Parts.Count(p => !p.IsSheetCuts))} part(s), "
                + $"{program.Sheets.Sum(s => s.Cuts.Count())} cut(s), {program.Warnings.Count} warning(s), "
                + $"SHA-256 {PostedProgramFiles.Short(program.Sha256)}");
            foreach (var note in program.Notes)
                sb.AppendLine($"  Note: {note}");
            AppendWarnings(sb, program.Warnings);
            summary = sb.ToString();
            return program;
        }

        internal static void AppendWarnings(StringBuilder sb, System.Collections.Generic.IReadOnlyCollection<PostedProgramWarning> warnings)
        {
            foreach (var warning in warnings.Take(ShownWarnings))
                sb.AppendLine($"  Warning: {warning}");
            if (warnings.Count > ShownWarnings)
                sb.AppendLine($"  ... and {warnings.Count - ShownWarnings} more warnings");
        }

        private static System.Collections.Generic.IReadOnlyList<IPostProcessor> Posts(string postsDir) =>
            PostProcessorLoader.Load(postsDir ?? OutputTools.DefaultPostsDirectory).PostProcessors;
    }
}
