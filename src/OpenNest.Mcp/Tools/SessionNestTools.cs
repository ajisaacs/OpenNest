using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using ModelContextProtocol.Server;
using OpenNest.CommonLines;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// The session nest's setup: starting one as File > New does, changing its info and machine as
    /// Nest > Edit and Nest > Machine do, and the machines to choose from. Machines and nest
    /// defaults are only read, and nothing here takes a nest number.
    /// </summary>
    [McpServerToolType]
    public class SessionNestTools
    {
        internal const string MachineHelp = "Machine name or id from list_machines";

        private const string MaterialHelp =
            "Material name, such as \"Mild Steel\"; without grade it may end with one the machines have (\"Mild Steel A36\")";

        private readonly NestSession _session;
        private readonly MachineSettingsSource _machines;

        public SessionNestTools(NestSession session, MachineSettingsSource machines)
        {
            _session = session;
            _machines = machines;
        }

        [McpServerTool(Name = "new_nest", Title = "New Nest", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description(
            "Start a new nest in the session, as the desktop's File > New does: the nest defaults, their machine with its "
                + "clamps and support grid, and the machine's spacing for the material and thickness. Replaces the whole "
                + "session: the current nest, its plates and drawings. It has no plates (use create_plate) and takes no nest "
                + "number; nothing is saved. Reports whether the machine has settings for the material and thickness."
        )]
        public string NewNest(
            [Description(MaterialHelp)] string material = null,
            [Description("Material grade")] string grade = null,
            [Description("Thickness in units, greater than zero")] double? thickness = null,
            [Description("inches or millimeters (default: the nest defaults')")] string units = null,
            [Description(MachineHelp + " (default: the nest defaults' machine)")] string machine = null,
            [Description("Nest name (default: none)")] string name = null,
            [Description("Customer")] string customer = null,
            [Description("Job number, or several separated by commas")] string jobNumber = null,
            [Description("Notes")] string notes = null
        ) => OfflineNotice.AddTo(StartNest(units, machine, new NestInfoEdit
        {
            Material = material,
            Grade = grade,
            Thickness = thickness,
            Name = name,
            Customer = customer,
            JobNumber = jobNumber,
            Notes = notes,
        }), _machines);

        private string StartNest(string units, string machineText, NestInfoEdit edit)
        {
            if (edit.Refusal() is { } refusal)
                return Unchanged(refusal);
            if (!TryParseUnits(units, out var chosenUnits, out var error))
                return Unchanged(error);
            var saved = _machines.LoadSavedMachines();
            if (!TryFindMachine(machineText, saved, out var chosen, out error))
                return Unchanged(error);

            var defaults = _machines.LoadSavedNestDefaults(out var status);
            if (chosenUnits is { } unit && unit != defaults.Units)
                defaults = defaults.ConvertedTo(unit);
            defaults.MachineId = chosen?.Id ?? defaults.MachineId;
            var machine = MachineSettingsSource.DefaultMachine(defaults, saved);

            var made = NewNestSource.CreateDefaultNest(defaults, saved, supportGrid: _machines.LoadSupportGridSettings);
            made.DateCreated = made.DateLastModified = DateTime.Now;
            using (var plates = new PlateManager(made))
                edit.ApplyTo(made, plates, machine, Materials(saved));

            var sb = new StringBuilder();
            sb.AppendLine("New nest in the session; not saved, and no nest number was taken.");
            sb.Append(Install(made));
            if (status == NestDefaultsStatus.Invalid)
                sb.AppendLine("Warning: the nest defaults could not be read, so the built-in ones were used.");
            foreach (var (label, value) in NestInfoEdit.Describe(made))
                sb.AppendLine($"  {label}: {value}");
            sb.AppendLine($"  Clamps for new plates: {made.PlateDefaults.ClampRail?.Clamps.Count ?? 0}");
            sb.Append(DescribeMachineSettings(made, machine));
            return sb.ToString();
        }

        private string Install(Nest made)
        {
            var drawings = _session.Nest.Drawings.Count;
            var plates = _session.Nest.Plates.Count;
            _session.Nest = made;
            return drawings > 0 || plates > 0
                ? $"Replaced the session's previous nest: its {drawings} drawing(s) and {plates} plate(s) are no longer "
                    + $"in the session.{Environment.NewLine}"
                : "";
        }

        [McpServerTool(Name = "update_nest", Title = "Update Nest", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Change the session nest's info, machine and plate defaults, as the desktop's Nest > Edit and Nest > Machine do. "
                + "A nest saved on the nest server is changed with update_server_nest instead. "
                + "Omitted fields keep their value; an empty string clears a text field (not name or material). A new "
                + "machine, material or thickness gives the plate defaults the machine's spacing for them, unless spacing is "
                + "given. A new machine also gives every plate its support grid; clamps stay as they are. Plates keep their "
                + "own size and spacing, except an empty last plate still at the old defaults. Units change only while "
                + "the nest has no drawings, plates or plate options. Lists each change, old -> new; saves nothing."
        )]
        public string UpdateNest(
            [Description("Nest name")] string name = null,
            [Description("Customer")] string customer = null,
            [Description("Job number, or several separated by commas")] string jobNumber = null,
            [Description("Notes")] string notes = null,
            [Description(MaterialHelp)] string material = null,
            [Description("Material grade")] string grade = null,
            [Description("Thickness in the nest's units, greater than zero")] double? thickness = null,
            [Description("The shop's name for the thickness, such as \"10 ga\" (default with a new thickness: the machine's name for it)")]
                string thicknessName = null,
            [Description(MachineHelp)] string machine = null,
            [Description("inches or millimeters; plate defaults, clamps and thickness are converted")] string units = null,
            [Description("The process the nest is cut with: a plasma amperage of the machine's post or one of the machine's laser cut profiles; empty for the default. Refused when the machine does not offer it for the material and thickness")]
                string cutProcess = null,
            [Description("any, or oneWay to keep copies of a part turned the same way in Auto Nest")] string partOrientation = null,
            [Description("Default size of new plates, WIDTHxLENGTH, e.g. 60x120")] string plateSize = null,
            [Description("Default spacing between parts")] double? partSpacing = null,
            [Description("Default edge spacing, all sides")] double? edgeSpacing = null,
            [Description("When the desktop's Auto Nest and renest_server_nest may put drawings that allow it on common lines, once the nest is saved: off, whenItAddsParts or whenever. This session's nesting tools never do")]
                string commonLineUsage = null
        )
        {
            if (!TryParseCommonLines(commonLineUsage, out var commonLines, out var refusal))
                return Unchanged(refusal);
            var edit = new NestInfoEdit
            {
                Name = name,
                Customer = customer,
                JobNumber = jobNumber,
                Notes = notes,
                Material = material,
                Grade = grade,
                Thickness = thickness,
                ThicknessName = thicknessName,
                CutProcess = cutProcess,
                CommonLineUsage = commonLines,
                PartSpacing = partSpacing,
                EdgeSpacing = edgeSpacing,
            };
            return OfflineNotice.AddTo(Update(edit, machine, units, partOrientation, plateSize), _machines);
        }

        private string Update(NestInfoEdit edit, string machineText, string unitsText, string orientation, string plateSize)
        {
            var nest = _session.Nest;
            if (edit.Refusal() is { } refusal)
                return Unchanged(refusal);
            if (!TryParseUnits(unitsText, out var units, out var error)
                || !TryParseOrientation(orientation, out var partOrientation, out error)
                || !TryParsePlateSize(plateSize, out var size, out error))
                return Unchanged(error);
            if (units is { } unit && unit != nest.Units
                && (nest.Drawings.Count > 0 || nest.Plates.Count > 0 || nest.PlateOptions.Count > 0))
                return Unchanged("Error: units can change only while the nest has no drawings, plates or plate options.");
            var saved = _machines.LoadSavedMachines();
            if (!TryFindMachine(machineText, saved, out var chosen, out error))
                return Unchanged(error);
            edit = edit with { PartOrientation = partOrientation, PlateSize = size };

            // Tried on a nest without plates first, so a refusal leaves the session's as it was.
            var trial = NestInfoEdit.TrialOf(nest);
            Apply(trial, edit, chosen, units, saved);
            if (!NestInfoEdit.PlateDefaultsFit(trial) && NestInfoEdit.PlateDefaultsFit(nest))
                return Unchanged("Error: the default edge spacing leaves no room on the default plate size.");
            if (!TryFindProcess(trial, edit.CutProcess, out var process, out error))
                return Unchanged(error);

            var before = NestInfoEdit.Describe(nest);
            Apply(nest, edit with { CutProcess = process }, chosen, units, saved);
            var changes = before.Zip(NestInfoEdit.Describe(nest))
                .Where(pair => pair.First.Value != pair.Second.Value)
                .Select(pair => (pair.First.Label, Text: $"{pair.First.Label}: {pair.First.Value} -> {pair.Second.Value}"))
                .ToList();
            if (changes.Count == 0)
                return "Nothing changed: the nest already has these values.";

            var sb = new StringBuilder();
            sb.AppendLine("Updated the session's nest; not saved.");
            foreach (var (_, text) in changes)
                sb.AppendLine($"  {text}");
            // A plan made for another machine, material or process is not the one to apply now.
            if (_session.CuttingProposal != null && changes.Any(change => CuttingFields.Contains(change.Label)))
            {
                _session.CuttingProposal = null;
                sb.AppendLine("  Dropped the pending cutting plan; call plan_cutting again.");
            }
            sb.Append(DescribeMachineSettings(nest, MachineOf(nest, saved)));
            if (_machines.ProcessPostFor(nest) is { } post && nest.CutProcess.Length > 0 && !Offers(post, nest))
                sb.AppendLine($"Warning: the machine has no process {NestServerText.Quoted(nest.CutProcess)} for this "
                    + "material and thickness. Set cutProcess before posting.");
            return sb.ToString();
        }

        private static readonly string[] CuttingFields = { "Machine", "Material", "Thickness", "Process" };

        private void Apply(Nest nest, NestInfoEdit edit, MachineConfig chosen, Units? units, IReadOnlyList<MachineConfig> saved)
        {
            using var plates = new PlateManager(nest);
            if (chosen != null && chosen.Id != nest.Machine?.Id)
                _machines.ApplyMachine(nest, chosen, plates, null);
            var machine = MachineOf(nest, saved);
            if (units is { } unit && unit != nest.Units)
                ConvertUnits(nest, unit, machine);
            edit.ApplyTo(nest, plates, machine, Materials(saved));
        }

        // Only for a nest without drawings, plates or plate options: nothing else holds a length.
        private void ConvertUnits(Nest nest, Units units, MachineConfig machine)
        {
            var clamps = ClampSettings.FromRail(nest.PlateDefaults.ClampRail, nest.Units, enabled: true);
            var thicknessName = nest.ThicknessName;
            var thickness = units == Units.Millimeters ? nest.Thickness * 25.4 : nest.Thickness / 25.4;
            NestDefaults.FromNest(nest).ConvertedTo(units).ApplyTo(nest);
            nest.Thickness = System.Math.Round(thickness, 4, MidpointRounding.AwayFromZero);
            nest.ThicknessName = thicknessName;
            clamps.ApplyToNewNest(nest);
            var grid = _machines.LoadSupportGridSettings(machine);
            nest.SetSupportBed(grid.Enabled ? grid.BedFor(units) : null);
        }

        [McpServerTool(Name = "list_machines", Title = "List Machines", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "List the machines on file (the nest server's shared ones when it holds any): name, id, post, units, and each "
                + "material and grade with its thicknesses and plate sizes, in the machine's units. Use the names in new_nest and update_nest."
        )]
        public string ListMachines(
            [Description("Only materials whose name and grade contain this text (default: all)")] string material = null
        ) => OfflineNotice.AddTo(DescribeMachines(material), _machines);

        private string DescribeMachines(string material)
        {
            var saved = _machines.LoadSavedMachines();
            if (saved.Count == 0)
                return "No machines are on file. Add one in the desktop's Tools > Machine Configuration.";

            var preferred = MachineSettingsSource.DefaultMachine(_machines.LoadSavedNestDefaults(out _), saved);
            var filter = SharedListNames.Key(material);
            var sb = new StringBuilder();
            sb.AppendLine($"{saved.Count} machine(s); new nests get {preferred.Name}.");
            foreach (var machine in saved.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
            {
                sb.AppendLine($"{machine.Name} | id {machine.Id} | post {PostName(machine)} | units {machine.Units.ToString().ToLowerInvariant()}");
                var materials = machine.Materials
                    .Where(m => SharedListNames.Key(NestMaterialChoices.Text(m.Name, m.Grade)).Contains(filter))
                    .ToList();
                foreach (var entry in materials)
                    AppendMaterial(sb, machine, entry);
                if (materials.Count == 0)
                    sb.AppendLine(filter.Length == 0 ? "  (no materials)" : $"  (no material matching {NestServerText.Quoted(material)})");
            }
            return sb.ToString();
        }

        private static void AppendMaterial(StringBuilder sb, MachineConfig machine, MaterialConfig material)
        {
            var unit = machine.Units == UnitSystem.Millimeters ? "mm" : "in";
            sb.AppendLine($"  {NestMaterialChoices.Text(material.Name, material.Grade)}");
            foreach (var thickness in material.Thicknesses.OrderBy(t => t.Value))
            {
                var name = string.IsNullOrWhiteSpace(thickness.Name) ? "" : $" ({thickness.Name.Trim()})";
                var sizes = thickness.PlateSizes is { Count: > 0 } list ? string.Join(", ", list) : "none listed";
                sb.AppendLine($"    {NestServerText.Number(thickness.Value)} {unit}{name}: plate sizes {sizes}");
            }
        }

        private string PostName(MachineConfig machine) =>
            string.IsNullOrWhiteSpace(machine.PostProcessor)
                ? "(none)"
                : MachinePost.Find(new NestMachine(machine.Id, machine.Name), machine, _machines.Posts).Post?.Name
                    ?? $"{MachinePost.ShortName(machine.PostProcessor)} (not installed here)";

        private static string DescribeMachineSettings(Nest nest, MachineConfig machine)
        {
            if (MachineSettingsSource.MissingCuttingSettings(nest, machine) is { } missing)
                return $"No machine cutting settings: {missing} plan_cutting needs them or a settings file.{Environment.NewLine}";

            var sizes = MachineCuttingDefaults.PlateOptionsFor(machine, nest)
                .Select(option => SheetSizes.Format(new Size(option.Width, option.Length)))
                .ToList();
            return $"Machine cutting settings: {MachineSettingsSource.CuttingSourceName(nest, machine)}; "
                + $"plate sizes {(sizes.Count > 0 ? string.Join(", ", sizes) : "none listed")}.{Environment.NewLine}";
        }

        private static MachineConfig MachineOf(Nest nest, IEnumerable<MachineConfig> saved) =>
            nest.Machine == null ? null : saved.FirstOrDefault(machine => machine.Id == nest.Machine.Id);

        private static List<MaterialConfig> Materials(IEnumerable<MachineConfig> saved) =>
            saved.SelectMany(machine => machine.Materials).ToList();

        /// <summary>The machine <paramref name="text"/> names by id or name; true with null when it is omitted.</summary>
        internal static bool TryFindMachine(string text, IReadOnlyList<MachineConfig> saved, out MachineConfig machine, out string error)
        {
            machine = null;
            error = null;
            if (text == null)
                return true;

            var matches = Guid.TryParse(text.Trim(), out var id)
                ? saved.Where(m => m.Id == id).ToList()
                : saved.Where(m => SharedListNames.Key(m.Name) == SharedListNames.Key(text)).ToList();
            if (matches.Count == 1)
            {
                machine = matches[0];
                return true;
            }
            var names = saved.Count == 0 ? "none" : string.Join(", ", saved.Select(m => m.Name));
            error = matches.Count > 1
                ? $"Error: several machines are named {NestServerText.Quoted(text)}; pass the id from list_machines."
                : $"Error: no machine {NestServerText.Quoted(text)} is on file. Machines: {names}.";
            return false;
        }

        /// <summary>
        /// The key of the process <paramref name="text"/> names by key or text among those the
        /// nest's post offers; null when omitted, blank for the post's default.
        /// </summary>
        private bool TryFindProcess(Nest nest, string text, out string key, out string error)
        {
            key = text?.Trim();
            error = null;
            if (string.IsNullOrEmpty(key))
                return true;
            if (_machines.ProcessPostFor(nest) is not { } post)
            {
                error = "Error: the nest's machine offers no amperages or cut profiles to choose from, so cutProcess cannot be set.";
                return false;
            }

            var offered = post.ProcessChoices(nest.Material?.Name ?? "", nest.Thickness, nest.Units);
            var wanted = key;
            var choice = offered.FirstOrDefault(c => string.Equals(c.Key, wanted, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Text, wanted, StringComparison.OrdinalIgnoreCase));
            if (choice == null)
            {
                error = $"Error: the machine has no process {NestServerText.Quoted(text)} for this material and thickness. Offered: "
                    + (offered.Count == 0 ? "none." : string.Join(", ", offered.Select(c => $"{c.Key} ({c.Text})")) + ".");
                return false;
            }
            key = choice.Key;
            return true;
        }

        private static bool Offers(IPostProcessChoices post, Nest nest) =>
            post.ProcessChoices(nest.Material?.Name ?? "", nest.Thickness, nest.Units).Any(choice => choice.Key == nest.CutProcess);

        internal static bool TryParseUnits(string text, out Units? units, out string error)
        {
            units = text?.Trim().ToLowerInvariant() switch
            {
                "inches" => Units.Inches,
                "millimeters" => Units.Millimeters,
                _ => null,
            };
            error = text == null || units != null ? null : $"Error: unknown units {NestServerText.Quoted(text)}. Use inches or millimeters.";
            return error == null;
        }

        private static bool TryParseOrientation(string text, out PartOrientation? orientation, out string error)
        {
            orientation = text?.Trim().ToLowerInvariant() switch
            {
                "any" => PartOrientation.Any,
                "oneway" => PartOrientation.OneWay,
                _ => null,
            };
            error = text == null || orientation != null
                ? null
                : $"Error: unknown partOrientation {NestServerText.Quoted(text)}. Use any or oneWay.";
            return error == null;
        }

        private static bool TryParseCommonLines(string text, out CommonLineUsage? usage, out string error)
        {
            usage = null;
            error = null;
            if (text == null)
                return true;
            if (NestServerText.TryParseName<CommonLineUsage>(text, out var parsed))
                usage = parsed;
            else
                error = $"Error: unknown commonLineUsage {NestServerText.Quoted(text)}. Use off, whenItAddsParts or whenever.";
            return error == null;
        }

        private static bool TryParsePlateSize(string text, out Size? size, out string error)
        {
            size = null;
            error = null;
            if (text == null)
                return true;
            if (SheetSizes.Parse(new[] { text }, out var problem) is not { } sizes)
            {
                error = NestServerText.Error(problem);
                return false;
            }
            size = sizes[0];
            return true;
        }

        private static string Unchanged(string refusal) => refusal + " Nothing changed.";
    }
}
