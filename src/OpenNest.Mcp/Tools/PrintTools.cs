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
using OpenNest.Mcp.Database;
using OpenNest.Reporting;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// <c>print_nest</c>: the desktop's nest report and part printouts (File &gt; View Nest Report
    /// and Part Printouts) of nests saved on the nest server, as one PDF. Captured as the desktop
    /// captures them, from the same machines, materials and user settings; it changes nothing on
    /// the server and writes only the PDF it names.
    /// </summary>
    [McpServerToolType]
    public class PrintTools
    {
        private readonly NestServerContext _server;
        private readonly NestServerLookup _lookup;
        private readonly MachineSettingsSource _machines;

        public PrintTools(NestServerContext server, MachineSettingsSource machines)
        {
            _server = server ?? throw new ArgumentNullException(nameof(server));
            _machines = machines ?? throw new ArgumentNullException(nameof(machines));
            _lookup = new NestServerLookup(server);
        }

        /// <summary>The desktop's user settings (cut-time choices, printout bend angle); the desktop's own file by default.</summary>
        public string UserSettingsPath { get; init; } = UserSettingsFile.DefaultPath;

        /// <summary>Where a PDF goes when the call names none; the Windows Desktop by default.</summary>
        public string DefaultFolder { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        /// <summary>The clock the reports are stamped with.</summary>
        public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.Now;

        [McpServerTool(Name = "print_nest", Title = "Print Nest", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Write the nest report, the part printouts, or both of saved nests on the nest server as one PDF, as the desktop's File > View Nest Report and Part Printouts make them. Several nests, or both kinds, go into one PDF in the order given, each nest's report before its printouts. Replaces an existing file at the output path. Changes nothing on the server.")]
        public Task<string> PrintNest(
            [Description("Nest ids or exact names (e.g. N26-0001), in the order to print them")] string[] nest,
            [Description("'nest' (the nest report), 'parts' (one printout page per drawing) or 'both'")] string what,
            [Description("Only these drawings' printouts (exact names, case ignored); each must be in one of the nests. Default: every drawing except cut-offs")] string[] drawings = null,
            [Description("PDF path to write; default: the Desktop, named after the nests (e.g. 'N26-0001.printout.pdf')")] string output = null,
            [Description("Bend angle on the printouts: 'both', 'bend' (from flat, as SolidWorks gives it) or 'included' (press brake); default: the desktop's Options choice")] string bendAngle = null,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var names = (nest ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();
                if (names.Count == 0)
                    return Error("Give at least one nest id or name.");
                if (!TryParseWhat(what, out var report, out var parts))
                    return Error($"'{what}' is not a choice; use nest, parts or both.");
                var wanted = (drawings ?? Array.Empty<string>()).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).ToList();
                if (wanted.Count > 0 && !parts)
                    return Error("drawings chooses part printouts; use what 'parts' or 'both' with it.");
                var settings = UserSettingsFile.Read(UserSettingsPath);
                PrintoutBendAngle angle;
                if (bendAngle == null)
                    angle = PrintoutBendAngleOption.Parse(settings.GetValueOrDefault(PrintoutBendAngleOption.SettingName));
                else if (!TryParseBendAngle(bendAngle, out angle))
                    return Error($"'{bendAngle}' is not a bend angle; use both, bend or included.");

                var nests = new List<(Nest Nest, NestRecord Record)>();
                foreach (var name in names)
                {
                    var (read, record, error) = await _lookup.ReadNestAsync(name, cancellationToken);
                    if (read == null)
                        return Error(error);
                    if (nests.Any(n => n.Record.Id == record.Id))
                        return Error($"{record.Name} is named twice.");
                    nests.Add((read, record));
                }

                // Each nest's printable drawings, in the nest's own order, as the desktop prints them.
                var chosen = nests.Select(n => Printable(n.Nest, wanted)).ToList();
                var missing = wanted
                    .Where(w => !chosen.Any(c => c.Any(d => SameName(d.Name, w))))
                    .ToList();
                if (missing.Count > 0)
                {
                    var known = nests.SelectMany(n => Printable(n.Nest, null)).Select(d => d.Name);
                    return Error($"Not in {string.Join(" or ", nests.Select(n => n.Record.Name))}: {string.Join(", ", missing)}."
                        + Similar(known));
                }

                var path = Path.GetFullPath(output == null
                    ? Path.Combine(DefaultFolder, DefaultFileName(nests.Select(n => n.Record.Name), report, parts))
                    : Environment.ExpandEnvironmentVariables(output.Trim()));
                if (!string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase))
                    return Error($"The output must be a .pdf file: {path}");
                var folder = Path.GetDirectoryName(path);
                if (!Directory.Exists(folder))
                    return Error($"The folder {folder} does not exist.");

                var machines = _machines.LoadSavedMachines();
                var now = Now();
                var sections = new List<Section>();
                var notes = new List<string>();
                var work = Path.Combine(Path.GetTempPath(), "OpenNest", "Print", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                try
                {
                    for (var i = 0; i < nests.Count; i++)
                    {
                        var (read, record) = nests[i];
                        var machine = read.Machine == null ? null : machines.FirstOrDefault(m => m.Id == read.Machine.Id);
                        if (read.Machine != null && machine == null)
                            notes.Add($"{record.Name}: its machine ({read.Machine.Name}) was not found, so densities and thickness names come from the material catalog only.");
                        if (report)
                        {
                            var file = Path.Combine(work, $"{sections.Count}.pdf");
                            NestReportExport.Write(NestReportExport.Capture(read, now, machines, settings), file);
                            sections.Add(new Section(record.Name, $"{record.Name} nest report", file, null));
                        }
                        if (parts && chosen[i].Count > 0)
                        {
                            var file = Path.Combine(work, $"{sections.Count}.pdf");
                            PartPrintoutWriter.Write(CapturePrintouts(read, chosen[i], machines, angle, now), file);
                            sections.Add(new Section(record.Name, $"{record.Name} part printouts", file,
                                chosen[i].Select(d => d.Name).ToList()));
                        }
                    }

                    var pages = Combine(sections, path, work);
                    var sb = new StringBuilder();
                    sb.AppendLine($"Wrote {path} ({pages} page(s)).");
                    foreach (var section in sections)
                        sb.AppendLine(section.Drawings == null
                            ? $"- {section.Title}: {section.Pages} page(s)"
                            : $"- {section.Title}: {string.Join(", ", section.Drawings)}");
                    if (parts)
                    {
                        sb.AppendLine($"Bend angles: {PrintoutBendAngleOption.Choices.First(c => c.Angle == angle).Text}.");
                        foreach (var (_, record) in nests.Where((_, i) => chosen[i].Count == 0))
                            sb.AppendLine($"{record.Name}: no printouts (none of the drawings asked for are in it).");
                    }
                    foreach (var note in notes)
                        sb.AppendLine(note);
                    return sb.ToString();
                }
                finally
                {
                    try { Directory.Delete(work, recursive: true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            });

        /// <summary>
        /// The part printouts of <paramref name="drawings"/> as the desktop's Part Printouts
        /// captures them (<c>EditNestForm.WritePartPrintouts</c>): the catalog density of the nest's
        /// material from its machine and every machine's materials, the machine's thickness name,
        /// and the given bend angle.
        /// </summary>
        public static PartPrintoutSnapshot CapturePrintouts(Nest nest, IReadOnlyList<Drawing> drawings,
            IReadOnlyList<MachineConfig> machines, PrintoutBendAngle angle, DateTimeOffset now)
        {
            ArgumentNullException.ThrowIfNull(nest);
            ArgumentNullException.ThrowIfNull(machines);
            var machine = nest.Machine == null ? null : machines.FirstOrDefault(m => m.Id == nest.Machine.Id);
            var materials = machines.SelectMany(m => m.Materials ?? new List<MaterialConfig>());
            var material = nest.Material;
            var density = MaterialDensityLookup.Resolve(material?.Name, material?.Grade, machine, materials);
            return PartPrintoutBuilder.Capture(nest, drawings, now, density) with
            {
                ThicknessName = NestReportExport.ThicknessName(machine, nest),
                BendAngle = angle,
            };
        }

        /// <summary>
        /// The default file name: the nests' names joined by " + ", then ".report.pdf",
        /// ".printout.pdf" (the desktop's suggestions) or ".report+printout.pdf".
        /// </summary>
        public static string DefaultFileName(IEnumerable<string> nestNames, bool report, bool parts)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var joined = string.Join(" + ", nestNames.Select(n => new string(n.Select(c => invalid.Contains(c) ? '_' : c).ToArray())));
            var kind = report && parts ? "report+printout" : report ? "report" : "printout";
            return $"{joined}.{kind}.pdf";
        }

        private sealed class Section
        {
            public Section(string nest, string title, string file, IReadOnlyList<string> drawings)
            {
                Nest = nest;
                Title = title;
                File = file;
                Drawings = drawings;
            }

            public string Nest { get; }
            public string Title { get; }
            public string File { get; }
            public IReadOnlyList<string> Drawings { get; }
            public int Pages { get; set; }
        }

        private static List<Drawing> Printable(Nest nest, IReadOnlyCollection<string> wanted) =>
            nest.Drawings
                .Where(d => !d.IsCutOff)
                .Where(d => wanted == null || wanted.Count == 0 || wanted.Any(w => SameName(d.Name, w)))
                .ToList();

        private static bool SameName(string a, string b) =>
            string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Writes the sections to <paramref name="path"/>: a lone section as written (keeping its
        /// bookmarks), several merged in order with a bookmark for each section and, under a
        /// printout section, each drawing's page. The PDF is finished in a work folder before it is copied over the output.
        /// </summary>
        private static int Combine(List<Section> sections, string path, string work)
        {
            foreach (var section in sections)
            {
                using var counted = PdfReader.Open(section.File, PdfDocumentOpenMode.Import);
                section.Pages = counted.PageCount;
            }
            var finished = sections.Count == 1 ? sections[0].File : Path.Combine(work, "merged.pdf");
            if (sections.Count > 1)
            {
                using var merged = new PdfDocument();
                foreach (var section in sections)
                {
                    using var source = PdfReader.Open(section.File, PdfDocumentOpenMode.Import);
                    var first = merged.PageCount;
                    foreach (var page in source.Pages)
                        merged.AddPage(page);
                    var outline = merged.Outlines.Add(section.Title, merged.Pages[first], true);
                    if (section.Drawings != null && section.Drawings.Count == source.PageCount)
                    {
                        for (var i = 0; i < section.Drawings.Count; i++)
                            outline.Outlines.Add(section.Drawings[i], merged.Pages[first + i]);
                    }
                }
                merged.Save(finished);
            }
            File.Copy(finished, path, overwrite: true);
            return sections.Sum(s => s.Pages);
        }

        private static bool TryParseWhat(string what, out bool report, out bool parts)
        {
            report = parts = false;
            switch ((what ?? "").Trim().ToLowerInvariant())
            {
                case "nest":
                case "report":
                case "nest report":
                    report = true;
                    return true;
                case "parts":
                case "part":
                case "printouts":
                case "part printouts":
                    parts = true;
                    return true;
                case "both":
                    report = parts = true;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryParseBendAngle(string text, out PrintoutBendAngle angle) =>
            Enum.TryParse(text.Trim(), ignoreCase: true, out angle) && Enum.IsDefined(angle);
    }
}
