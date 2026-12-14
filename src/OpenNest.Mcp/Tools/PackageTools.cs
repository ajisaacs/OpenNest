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
using OpenNest.Desktop.Packaging;
using OpenNest.IO;
using OpenNest.Mcp.Database;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// <c>export_package</c>: the desktop's File &gt; Export Package for one or more nests, from
    /// <c>.nest</c> files or the nest server, as one zip. Reads the nests only: none changes on
    /// the server, in the files or in the session. Generic part names are recorded as the desktop does.
    /// </summary>
    [McpServerToolType]
    public class PackageTools
    {
        private readonly NestServerContext _server;
        private readonly MachineSettingsSource _machines;
        private readonly ExportedPackageLog _log;

        public PackageTools(NestServerContext server, MachineSettingsSource machines, ExportedPackageLog log)
        {
            _server = server ?? throw new ArgumentNullException(nameof(server));
            _machines = machines ?? throw new ArgumentNullException(nameof(machines));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>Where a package goes when the call names no folder; the Windows Desktop by default.</summary>
        public string DefaultFolder { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        /// <summary>The clock the reports are stamped with and the neutral name is dated by.</summary>
        public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

        [McpServerTool(Name = "export_package", Title = "Export Package", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Write one zip of nests to email or store, such as for an outside quote: a part list workbook (name, "
                + "quantity, material, thickness), a Parts folder with a DXF of each part, and the nest reports. Keeps "
                + "real names unless genericPartNames or replaceCustomer is given; then the nest names and job numbers "
                + "are hidden too, the package is checked for any hidden name before it is written, and generic part "
                + "names are listed against the real ones in an '... Original Names - INTERNAL.xlsx' beside the zip, "
                + "which must not be sent, and kept in OpenNest (File > Past Packages). The result lists each part and what to check before sending (holes too "
                + "small to laser, quantities the plates do not hold). Changes no nest."
        )]
        public async Task<string> ExportPackage(
            [Description("Saved nests' ids or exact names on the nest server (e.g. N26-0001), or absolute .nest file paths, in the order to package them")]
                string[] nest,
            [Description("The package's name, also the zip's file name; default: the nest's name (the first nest's of several), or 'RFQ' and the date when names are hidden. With hidden names it must not give them away")]
                string name = null,
            [Description("Name the parts '<name>-01', '<name>-02'... instead of their own names")] bool genericPartNames = false,
            [Description("Show this customer instead of the real one; '' shows none. Omit to keep the real customer")]
                string replaceCustomer = null,
            [Description("Names of drawings to leave out, such as test squares (exact names, case ignored)")] string[] exclude = null,
            [Description("Include the nest report PDFs")] bool includeReports = true,
            [Description("Print each nest's notes in its report")] bool includeNotes = false,
            [Description("Include etch marks in the DXFs and draw them on the nest reports; default: yes, but no with genericPartNames, since they may spell out the real part number")]
                bool? includeMarks = null,
            [Description("Folder to write to; default: the Desktop")] string folder = null,
            [Description("Replace a package of that name already in the folder")] bool overwrite = false,
            CancellationToken cancellationToken = default)
        {
            var names = (nest ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
            if (names.Count == 0)
                return Error("Give at least one nest id, name or .nest file path.");

            var options = new NestPackageOptions
            {
                Name = name?.Trim() ?? "",
                GenericPartNames = genericPartNames,
                ReplacementCustomer = replaceCustomer?.Trim(),
                Exclude = (exclude ?? Array.Empty<string>()).Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()).ToList(),
                IncludeReports = includeReports,
                IncludeNotes = includeNotes,
                IncludeMarks = includeMarks,
            };
            var target = Path.GetFullPath(string.IsNullOrWhiteSpace(folder)
                ? DefaultFolder
                : Environment.ExpandEnvironmentVariables(folder.Trim()));
            if (!Directory.Exists(target))
                return Error($"The folder {target} does not exist.");

            // Files need no nest server; only a server nest does.
            return names.All(InputTools.IsNestFile)
                ? await Package()
                : await _server.RunAsync(Package);

            async Task<string> Package()
            {
                var lookup = new NestServerLookup(_server);
                var nests = new List<Nest>();
                var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var given in names)
                {
                    string source;
                    if (InputTools.IsNestFile(given))
                    {
                        if (ToolRefusals.MissingFile(given) is { } missing)
                            return missing;
                        source = Path.GetFullPath(given);
                        try
                        {
                            nests.Add(new NestReader(source).Read());
                        }
                        catch (Exception ex)
                        {
                            return Error($"'{given}' could not be read as a nest ({ex.Message}).");
                        }
                    }
                    else
                    {
                        var (read, record, error) = await lookup.ReadNestAsync(given, cancellationToken);
                        if (read == null)
                            return Error(error);
                        nests.Add(read);
                        source = record.Id.ToString();
                    }
                    if (!sources.Add(source))
                        return Error($"'{given}' is named twice.");
                }

                var drawings = nests.SelectMany(n => n.Drawings).Where(d => !d.IsCutOff).Select(d => d.Name ?? "").Distinct().ToList();
                var unknown = options.Exclude.Where(e => !drawings.Contains(e, StringComparer.OrdinalIgnoreCase)).ToList();
                if (unknown.Count > 0)
                    return Error($"Not in {string.Join(" or ", nests.Select(n => n.Name))}: {string.Join(", ", unknown)}." + Similar(drawings));

                // The exact name when there is one, else every name that differs only in case.
                options = options with
                {
                    Exclude = options.Exclude.SelectMany(e => drawings.Contains(e)
                        ? new[] { e }
                        : drawings.Where(d => string.Equals(d, e, StringComparison.OrdinalIgnoreCase))).ToList(),
                };

                if (options.Name.Length == 0)
                    options = options with
                    {
                        Name = options.IsAnonymous
                            ? NestPackageOptions.NeutralName(Now().DateTime)
                            : NestPackagePlan.FileSafe(nests[0].Name),
                    };
                var machines = _machines.LoadSavedMachines();
                if (NestPackage.Problem(options, NestPackagePlan.Build(nests, options, machines)) is { } problem)
                    return Error(problem);
                var path = Path.Combine(target, options.Name + ".zip");
                var existing = NestPackage.ExistingFiles(path, options);
                if (existing.Count > 0 && !overwrite)
                    return Error($"Already there: {string.Join(", ", existing)}. Give another name, or overwrite to replace it.");

                var usedName = options.GenericPartNames
                    ? ExportedPackageLog.UsedNameWarning(await _log.NamesAsync(cancellationToken), options.Name)
                    : null;
                NestPackageResult result;
                try
                {
                    result = NestPackage.Write(nests, options, machines, Now(), path);
                }
                catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    return Error(ex.Message);
                }
                var unsaved = result.Record == null ? null : await _log.RecordAsync(result.Record);
                return Describe(result, nests, usedName, unsaved);
            }
        }

        private static string Describe(NestPackageResult result, IReadOnlyList<Nest> nests, string usedName, string unsaved)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Wrote {result.ZipPath} ({result.Plan.Parts.Count} part(s), {result.Plan.Parts.Sum(p => (long)p.Quantity)} piece(s)).");
            if (result.NameListPath != null)
                sb.AppendLine($"Original names, INTERNAL, do not send: {result.NameListPath}");
            if (result.Record != null)
                sb.AppendLine(unsaved ?? "The original names are also kept in OpenNest: File > Past Packages.");
            sb.AppendLine("Nests:");
            for (var i = 0; i < nests.Count; i++)
                sb.AppendLine($"- {Renamed(nests[i].Name, result.Plan.NestNames[i])}: {result.Sheets[i]} sheet(s)");
            sb.AppendLine("Parts:");
            foreach (var part in result.Plan.Parts)
                sb.AppendLine($"- {Renamed(part.OriginalName, part.Name)}: {part.Quantity} | {part.Material} | {part.Thickness}");
            var warnings = result.Plan.Warnings.Prepend(usedName).Where(w => w != null).ToList();
            if (warnings.Count > 0)
            {
                sb.AppendLine("Check before sending:");
                foreach (var warning in warnings)
                    sb.AppendLine($"- {warning}");
            }
            return sb.ToString();
        }

        private static string Renamed(string original, string shown) =>
            original == shown ? original : $"{original} -> {shown}";
    }
}
