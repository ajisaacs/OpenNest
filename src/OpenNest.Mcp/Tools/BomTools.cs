using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Desktop.Packaging;
using OpenNest.IO;
using OpenNest.IO.Bom;
using OpenNest.Mcp.Database;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Imports a BOM (a part list workbook and a folder of drawings) as the desktop's File &gt; Import
    /// BOM does. See docs/bom-import.md.
    /// </summary>
    [McpServerToolType]
    public class BomTools
    {
        private const string PathHelp = "Absolute path to the BOM workbook (.xlsx, .xlsm)";
        private const string FolderHelp = "Absolute path of the folder of .dxf and .dwg drawings (default: the workbook's folder)";
        private const string UnitsHelp = "inches or millimeters: the units of the nests and of the BOM's thicknesses (default: the nest defaults')";
        private const string MachineHelp = SessionNestTools.MachineHelp + " (default: the nest defaults' machine)";

        private readonly NestSession _session;
        private readonly MachineSettingsSource _machines;

        // The nest server a drawing set is made on; null when the session has none.
        private readonly NestServerContext _server;

        public BomTools(NestSession session, MachineSettingsSource machines, NestServerContext server = null)
        {
            _session = session;
            _machines = machines;
            _server = server;
        }

        [McpServerTool(Name = "read_bom", Title = "Read BOM", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "Read a BOM or part list workbook and match its rows to drawing files, without changing anything. Lists each row "
                + "(worksheet row number, name, quantity, material, thickness, drawing, status), those that need something first, "
                + "and the nests import_bom would make: one per material and thickness, with the machine's plate sizes and spacing."
        )]
        public string ReadBom(
            [Description(PathHelp)] string path,
            [Description(FolderHelp)] string drawingsFolder = null,
            [Description(UnitsHelp)] string units = null,
            [Description(MachineHelp)] string machine = null
        ) => OfflineNotice.AddTo(Read(path, drawingsFolder, units, machine), _machines);

        private string Read(string path, string drawingsFolder, string units, string machine)
        {
            var plan = BomImportPlan.Read(_machines, path, drawingsFolder, units, machine, out var error);
            if (plan == null)
                return Unchanged(error);

            var sb = new StringBuilder(plan.DescribeSource());
            AppendList(sb, "Rows to resolve, or leave out", plan.Unresolved.Select(plan.Describe));
            AppendList(sb, "Ready rows", plan.Rows.Except(plan.Unresolved).Select(plan.Describe));
            var jobName = BomImportRows.JobName(plan.BomPath);
            AppendList(sb, "Nests to make", plan.Groups.Select(group => plan.Describe(group, jobName)));
            return sb.ToString();
        }

        [McpServerTool(Name = "import_bom", Title = "Import BOM", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Make nests from a BOM workbook and its drawings, as the desktop's Import BOM does: one per material and thickness, "
                + "with the machine's plate sizes, spacing, clamps and support grid. Preview with read_bom. With outputFolder it "
                + "writes one .nest file per nest; with setName it makes a drawing set on the nest server instead, storing new or "
                + "changed drawings in the library, for plan_release and make_nests; with neither, a BOM of one material and "
                + "thickness replaces the session's nest. Nothing is nested. Refused, listing them, while rows have no drawing, "
                + "several drawings or missing details, unless overrides settle them or skipUnresolved leaves them out."
        )]
        public async Task<string> ImportBom(
            [Description(PathHelp)] string path,
            [Description(FolderHelp)] string drawingsFolder = null,
            [Description("Values to use for rows in place of the BOM's; omitted fields keep the BOM's")] BomRowInput[] overrides = null,
            [Description("Leave out the rows that cannot be imported and report each")] bool skipUnresolved = false,
            [Description("Absolute path of the folder to write the .nest files to; made when missing")] string outputFolder = null,
            [Description("With outputFolder: replace .nest files already there")] bool overwrite = false,
            [Description("Name of the drawing set to make on the nest server; refused when a set has it")] string setName = null,
            [Description("Nests are named \"job name - thickness material\" (default: the workbook's name without BOM); not used with setName")]
                string jobName = null,
            [Description("Customer of the nests, or of the set and its library drawings")] string customer = null,
            [Description(MachineHelp)] string machine = null,
            [Description(UnitsHelp)] string units = null,
            [Description("With setName: Laser, Waterjet or Plasma (default Laser)")] string cutType = null,
            CancellationToken cancellationToken = default
        )
        {
            var cut = CutType.Laser;
            if (outputFolder != null && setName != null)
                return Unchanged(Error("give outputFolder or setName, not both"));
            if (outputFolder != null && !Path.IsPathRooted(outputFolder.Trim()))
                return Unchanged(Error("outputFolder must be an absolute path"));
            if (setName != null && string.IsNullOrWhiteSpace(setName))
                return Unchanged(Error("setName cannot be blank"));
            if (jobName != null && string.IsNullOrWhiteSpace(jobName))
                return Unchanged(Error("jobName cannot be blank"));
            if (cutType != null && !TryParseName(cutType, out cut))
                return Unchanged(Error($"unknown cut type {Quoted(cutType)}. Use Laser, Waterjet or Plasma"));

            var plan = BomImportPlan.Read(_machines, path, drawingsFolder, units, machine, out var error);
            error ??= plan.Apply(overrides) ?? RowsRefusal(plan, skipUnresolved);
            if (error != null)
                return OfflineNotice.AddTo(Unchanged(error), _machines);

            jobName = jobName?.Trim() ?? BomImportRows.JobName(plan.BomPath);
            customer = customer?.Trim() ?? "";
            var answer = setName != null
                ? await ImportSetAsync(plan, setName.Trim(), customer, cut, skipUnresolved, cancellationToken)
                : outputFolder != null
                    ? WriteNests(plan, jobName, customer, outputFolder.Trim(), overwrite)
                    : LoadOneNest(plan, jobName, customer);
            return OfflineNotice.AddTo(answer, _machines);
        }

        private static string RowsRefusal(BomImportPlan plan, bool skipUnresolved)
        {
            var unresolved = plan.Unresolved;
            if (unresolved.Count > 0 && !skipUnresolved)
                return Error($"{unresolved.Count} row(s) cannot be imported. Settle them with overrides, or pass skipUnresolved "
                    + $"to leave them out:{Lines(unresolved.Select(plan.Describe))}");
            return plan.Groups.Count == 0 ? Error("no row of the BOM is left to import") : null;
        }

        private string LoadOneNest(BomImportPlan plan, string jobName, string customer)
        {
            var groups = plan.Groups;
            if (groups.Count > 1)
                return Unchanged(Error($"the BOM makes {groups.Count} nests and the session holds one. Give outputFolder for .nest "
                    + $"files, or setName for a drawing set:{Lines(groups.Select(group => plan.Describe(group, jobName)))}"));

            var result = BuildNest(plan, groups[0], jobName, customer);
            if (result.Nest == null)
                return NothingImported(result.Errors);

            var sb = new StringBuilder();
            sb.AppendLine(Echo($"The BOM's nest {result.Nest.Name} is in the session; not nested and not saved."));
            sb.Append(_session.Replace(result.Nest));
            AppendList(sb, "Drawings NOT imported", result.Errors.Select(Echo));
            AppendList(sb, ImportNotesHeading, result.Notes.Select(Echo));
            AppendList(sb, "Nests", new[] { plan.Describe(groups[0], jobName) });
            AppendList(sb, "Drawings", result.Nest.Drawings.Select(d => Echo($"{d.Name}: {d.Quantity.Required} required")));
            AppendRowNotes(sb, plan);
            sb.AppendLine("Next: autonest_job on plate 0 with these drawings (list other plate sizes in its sheets), then save_nest "
                + "or save_server_nest.");
            return sb.ToString();
        }

        private static string WriteNests(BomImportPlan plan, string jobName, string customer, string folder, bool overwrite)
        {
            var files = plan.Groups.Select(group => (Group: group, Path: NestPath(folder, jobName, group))).ToList();
            var clash = files.GroupBy(file => file.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1);
            if (clash != null)
                return Unchanged(Error($"{clash.Count()} nests would be written to {clash.Key}. Give their rows one material and "
                    + "thickness with overrides"));
            var existing = files.Where(file => File.Exists(file.Path)).Select(file => file.Path).ToList();
            if (existing.Count > 0 && !overwrite)
                return Unchanged(Error($"already there: {string.Join(", ", existing)}. Give another jobName or outputFolder, or overwrite"));

            // Every nest is built before the first is written.
            var built = files.Select(file => (file.Group, file.Path, Result: BuildNest(plan, file.Group, jobName, customer))).ToList();
            var made = built.Where(nest => nest.Result.Nest != null).ToList();
            var errors = built.SelectMany(nest => nest.Result.Errors).ToList();
            if (made.Count == 0)
                return NothingImported(errors);
            if (Write(made.Select(nest => (nest.Result.Nest, nest.Path)), folder) is { } failure)
                return failure;

            var sb = new StringBuilder();
            sb.AppendLine($"Wrote {made.Count} nest(s) to {folder}; not nested yet, and the session is unchanged.");
            AppendList(sb, "Drawings NOT imported", errors.Select(Echo));
            AppendList(sb, ImportNotesHeading,
                made.SelectMany(nest => nest.Result.Notes).Select(Echo));
            AppendList(sb, "Nests NOT made: none of their drawings could be imported",
                built.Except(made).Select(nest => plan.Describe(nest.Group, jobName)));
            AppendList(sb, "Nests", made.Select(nest =>
                $"{Path.GetFileName(nest.Path)}: {plan.Describe(nest.Group, jobName)}"));
            AppendRowNotes(sb, plan);
            sb.AppendLine("Next, for each file: load_nest, create_plate (a file keeps no empty plate), autonest_job on plate 0 "
                + "(list other plate sizes in its sheets), save_nest.");
            return sb.ToString();
        }

        private static string NestPath(string folder, string jobName, BomImportGroup group) =>
            Path.Combine(folder, NestPackagePlan.FileSafe(BomNestBuilder.NestName(jobName, group)) + ".nest");

        // What went wrong, saying which files were written before it; null when all were.
        private static string Write(IEnumerable<(Nest Nest, string Path)> nests, string folder)
        {
            var written = new List<string>();
            var target = folder;
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var (nest, path) in nests)
                {
                    target = path;
                    if (!new NestWriter(nest).Write(path))
                        throw new IOException("the nest could not be written.");
                    written.Add(path);
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                var before = written.Count == 0 ? "No nest was written." : $"Already written: {string.Join(", ", written)}.";
                return Error($"could not write {target}: {Echo(ex.Message)} {before}");
            }
        }

        private static BomNestBuildResult BuildNest(BomImportPlan plan, BomImportGroup group, string jobName, string customer)
        {
            var user = new NewNestUserSettingsFile(UserSettingsFile.DefaultPath);
            var result = plan.Build(group, jobName, NewNestSource.MadeByOrUserName(user.MadeBy));
            if (result.Nest != null)
                result.Nest.Customer = customer;
            return result;
        }

        private static string NothingImported(IEnumerable<string> errors) =>
            Unchanged(Error($"none of the drawings could be imported:{Lines(errors.Select(Echo))}"));

        private async Task<string> ImportSetAsync(BomImportPlan plan, string setName, string customer, CutType cutType,
            bool skipUnresolved, CancellationToken token)
        {
            if (_server == null)
                return Unchanged(Error("this session has no nest server"));
            return await _server.RunAsync(async () =>
            {
                var existing = await new NestServerLookup(_server).FindSetsByNameAsync(setName, token);
                if (existing.Count > 0)
                    return Unchanged(Error($"a set named {Quoted(existing[0].Name)} already exists (id {existing[0].Id})"));
                var edit = new DrawingSetEditSession(_server.Sets, null, _server.UserName)
                {
                    Name = setName,
                    Customer = customer,
                    Notes = BomSetItems.Notes(Path.GetFileName(plan.BomPath)),
                };
                if (edit.GetError() is { } ruleError)
                    return Unchanged(Error(ruleError));

                var ready = plan.Rows.Except(plan.Unresolved);
                var drawings = BomSetDrawings.Build(ready, plan.Units);
                var import = await DrawingSetImport.PlanAsync(_server.Library,
                    BomSetItems.From(drawings, customer, plan.Units, cutType, _server.UserName),
                    DrawingPackage.GeometryKey, token);
                return SetRefusal(import, drawings, skipUnresolved) is { } refusal
                    ? Unchanged(refusal)
                    : await SaveSetAsync(plan, drawings, import, edit, token);
            });
        }

        private static string SetRefusal(DrawingSetImport import, BomSetDrawings drawings, bool skipUnresolved)
        {
            var skipped = SkippedEntries(import).ToList();
            if (skipped.Count > 0 && !skipUnresolved)
                return Error($"{skipped.Count} drawing(s) cannot join the set. Settle them with overrides or in the library, or "
                    + $"pass skipUnresolved to leave them out:{Lines(skipped)}");
            var count = import.Imported.Count();
            if (count == 0)
                return Error($"none of the drawings could be imported:{Lines(FailedFiles(drawings).Concat(skipped))}");
            return count > DrawingSetRules.MaxMembers
                ? Error($"the BOM has {count} drawings, and a set may have at most {DrawingSetRules.MaxMembers}")
                : null;
        }

        private async Task<string> SaveSetAsync(BomImportPlan plan, BomSetDrawings drawings, DrawingSetImport import,
            DrawingSetEditSession edit, CancellationToken token)
        {
            var written = await import.ApplyAsync(_server.Library, edit, token);
            DrawingSetRecord saved;
            try
            {
                saved = await edit.SaveAsync(token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Error($"the nest server did not confirm the set, so it may or may not hold it (search_sets): {Echo(ex.Message)} "
                    + $"{written.Count} library drawing(s) were stored; importing again reuses them.");
            }

            var sb = new StringBuilder();
            sb.AppendLine("Created the drawing set.");
            AppendList(sb, "Drawings NOT imported", FailedFiles(drawings).Concat(SkippedEntries(import)));
            AppendList(sb, ImportNotesHeading, drawings.Notes.Select(Echo));
            AppendList(sb, "Library", import.Imported.Select(entry => Echo($"{entry.Item.Label}: {entry.Describe()}")));
            AppendRowNotes(sb, plan);
            sb.Append(FormatSet(saved));
            sb.AppendLine("Next: plan_release and make_nests with this set.");
            return sb.ToString();
        }

        // Heads what import said about drawings it did import (one read from a layout, say).
        private const string ImportNotesHeading = "Drawings to check";

        private static IEnumerable<string> SkippedEntries(DrawingSetImport import) =>
            import.Entries.Where(entry => entry.Action == DrawingSetImportAction.Skip)
                .Select(entry => Echo($"{entry.Item.Label}: {entry.Reason}"));

        private static IEnumerable<string> FailedFiles(BomSetDrawings drawings) =>
            drawings.Skipped.Select(skip => Echo($"Row {skip.Row.SheetRow}: {skip.Name}: {skip.Reason}"));

        private static void AppendRowNotes(StringBuilder sb, BomImportPlan plan)
        {
            AppendList(sb, "Rows left out: they could not be imported", plan.Unresolved.Select(plan.Describe));
            AppendList(sb, "Rows skipped as asked", plan.Skipped.Select(plan.Describe));
            AppendList(sb, "Rows without a BOM quantity, taken as 1",
                plan.Rows.Except(plan.Unresolved).Where(row => row.QtyAssumed).Select(plan.Describe));
        }

        private static string Lines(IEnumerable<string> lines) =>
            string.Concat(lines.Select(line => $"{Environment.NewLine}  {line}")) + Environment.NewLine;

        private static string Unchanged(string refusal)
        {
            refusal = refusal.TrimEnd();
            return refusal.Contains('\n') ? $"{refusal}{Environment.NewLine}Nothing changed." : $"{refusal.TrimEnd('.')}. Nothing changed.";
        }

        // Nothing for an empty list.
        private static void AppendList(StringBuilder sb, string heading, IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0)
                return;
            sb.AppendLine($"{heading} ({list.Count}):");
            foreach (var line in list)
                sb.AppendLine("  " + line);
        }
    }
}
