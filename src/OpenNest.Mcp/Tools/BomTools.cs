using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using ModelContextProtocol.Server;
using OpenNest.Desktop;
using OpenNest.IO.Bom;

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

        private readonly MachineSettingsSource _machines;

        public BomTools(MachineSettingsSource machines)
        {
            _machines = machines;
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

        private static string Unchanged(string refusal) => $"{refusal.TrimEnd().TrimEnd('.')}. Nothing changed.";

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
