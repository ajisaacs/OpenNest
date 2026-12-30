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
    /// <c>print_nest</c>: the desktop's nest report, part printouts and part labels (File &gt; View
    /// Nest Report, Part Printouts and Part Labels) of nests saved on the nest server or in
    /// <c>.nest</c> files, as one PDF. Captured as the desktop captures them, from the same
    /// machines, materials and user settings; it changes no nest and writes only the PDF it names.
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
        [Description("Write the nest report, the part printouts, or both of saved nests on the nest server or .nest files as one PDF, as the desktop's File > Nest Report and File > Part Printouts make them; or the nests' stick-on part labels, as File > Part Labels makes them. Several nests, or both kinds, go into one PDF in the order given, each nest's report before its printouts. Replaces an existing file at the output path. Changes no nest.")]
        public Task<string> PrintNest(
            [Description("Saved nests' ids or exact names on the nest server (e.g. N26-0001), or absolute .nest file paths, in the order to print them")] string[] nest,
            [Description("'nest' (the nest report), 'parts' (one printout page per drawing), 'both', or 'labels' (part labels on label sheets, one per part in unload order, or box labels per drawing for parts too small to take one, split by maxBoxWeight)")] string what,
            [Description("Only these drawings' printouts (exact names, case ignored); each must be in one of the nests. Default: every drawing except cut-offs")] string[] drawings = null,
            [Description("PDF path to write; default: the Desktop, named after the nests (e.g. 'N26-0001.printout.pdf')")] string output = null,
            [Description("Bend angle on the printouts: 'both', 'bend' (from flat, as SolidWorks gives it) or 'included' (press brake); default: the desktop's Options choice")] string bendAngle = null,
            [Description("Label sheet for 'labels': '5160' (Avery 5160/5520, 1 x 2-5/8 in, 30 per sheet) or '5163' (Avery 5163, 2 x 4 in, 10 per sheet, with a plate picture); default: the desktop's last choice")] string labelLayout = null,
            [Description("For 'labels': print the part name as a Code 128 barcode; default: the desktop's last choice")] bool? barcode = null,
            [Description("For 'labels': the first unused label on the first sheet as 'row,column' counted from 1 (e.g. '4,2'); default '1,1'")] string startPosition = null,
            [Description("For 'labels': drawings (exact names, case ignored) whose parts get one box label with their quantity instead of a label each. Drawings not named in boxLabels or partLabels keep the desktop's last choice (Never gives no labels, and the result names them), else Auto: a label each when one fits on a clear flat spot of the part, else a box label")] string[] boxLabels = null,
            [Description("For 'labels': drawings (exact names, case ignored) that get a label on each part even where it does not fit")] string[] partLabels = null,
            [Description("For 'labels': print box labels per plate, each just before its plate's part labels with that plate's quantity, instead of one per drawing for the whole nest, first; default: the desktop's last choice")] bool? boxLabelsPerPlate = null,
            [Description("For 'labels': the most a box label's parts may weigh, in pounds; a drawing's box label quantity is split over as many labels as that takes ('1 of 3 · Qty 40'), the last taking the remainder. 0 does not split; default: the desktop's last choice (40 lb unless changed)")] double? maxBoxWeight = null,
            CancellationToken cancellationToken = default)
        {
            var names = Names(nest);
            // Files need no nest server; only a server nest does.
            return names.Count > 0 && names.All(InputTools.IsNestFile) ? Print() : _server.RunAsync(Print);

            async Task<string> Print()
            {
                if (names.Count == 0)
                    return Error("Give at least one nest id, name or .nest file path.");
                if (!TryParseWhat(what, out var report, out var parts, out var labels))
                    return Error($"'{what}' is not a choice; use nest, parts, both or labels.");
                var wanted = (drawings ?? Array.Empty<string>()).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).ToList();
                if (wanted.Count > 0 && !parts)
                    return Error("drawings chooses part printouts; use what 'parts' or 'both' with it.");
                var settings = UserSettingsFile.Read(UserSettingsPath);
                PrintoutBendAngle angle;
                if (bendAngle == null)
                    angle = PrintoutBendAngleOption.Parse(settings.GetValueOrDefault(PrintoutBendAngleOption.SettingName));
                else if (!TryParseBendAngle(bendAngle, out angle))
                    return Error($"'{bendAngle}' is not a bend angle; use both, bend or included.");
                var savedLabels = PartLabelSettings.Read(settings);
                var labelSheet = labelLayout == null ? savedLabels.Layout : LabelSheetLayout.Find(labelLayout);
                if (labelSheet == null)
                    return Error($"'{labelLayout}' is not a label sheet; use {string.Join(" or ", LabelSheetLayout.BuiltIn.Select(l => l.Id))}.");
                var (startRow, startColumn) = (1, 1);
                if (startPosition != null && !TryParseStart(startPosition, labelSheet, out startRow, out startColumn))
                    return Error($"'{startPosition}' is not a label on a {labelSheet.Id} sheet; give 'row,column' with rows 1-{labelSheet.Rows} and columns 1-{labelSheet.Columns}.");
                var boxNames = Names(boxLabels);
                var partNames = Names(partLabels);
                if ((boxNames.Count > 0 || partNames.Count > 0 || boxLabelsPerPlate != null || maxBoxWeight != null) && !labels)
                    return Error("boxLabels, partLabels, boxLabelsPerPlate and maxBoxWeight choose part labels; use what 'labels' with them.");
                if (maxBoxWeight is { } limit && !(double.IsFinite(limit) && limit >= 0 && limit <= PartLabelSettings.MaximumBoxWeight))
                    return Error($"maxBoxWeight must be 0 to {PartLabelSettings.MaximumBoxWeight} lb.");
                var both = boxNames.FirstOrDefault(n => partNames.Contains(n, StringComparer.OrdinalIgnoreCase));
                if (both != null)
                    return Error($"'{both}' is named in both boxLabels and partLabels.");
                var choices = savedLabels
                    .WithChoices(boxNames.Select(n => new KeyValuePair<string, PartLabelChoice>(n, PartLabelChoice.Box)))
                    .WithChoices(partNames.Select(n => new KeyValuePair<string, PartLabelChoice>(n, PartLabelChoice.PerPart)))
                    .Choices;
                var labelOptions = new PartLabelOptions
                {
                    Layout = labelSheet,
                    Barcode = barcode ?? savedLabels.Barcode,
                    StartRow = startRow,
                    StartColumn = startColumn,
                    Choices = choices,
                    BoxLabelsPerPlate = boxLabelsPerPlate ?? savedLabels.BoxLabelsPerPlate,
                    Fit = new PartLabelFit(),
                    MaxBoxWeight = maxBoxWeight ?? savedLabels.MaxBoxWeight,
                    // The printer's correction set in the Part Labels dialog.
                    OffsetX = savedLabels.OffsetX,
                    OffsetY = savedLabels.OffsetY,
                };

                var (read, refusal) = await _lookup.ReadNestsOrFilesAsync(names, cancellationToken);
                if (read == null)
                    return refusal;
                var nests = read.Select((n, i) => (Nest: n, Name: PrintedName(n, names[i]))).ToList();

                // Each nest's printable drawings, in the nest's own order, as the desktop prints them.
                var chosen = nests.Select(n => Printable(n.Nest, wanted)).ToList();
                var missing = wanted
                    .Where(w => !chosen.Any(c => c.Any(d => SameName(d.Name, w))))
                    .ToList();
                if (missing.Count > 0)
                {
                    var known = nests.SelectMany(n => Printable(n.Nest, null)).Select(d => d.Name);
                    return Error($"Not in {string.Join(" or ", nests.Select(n => n.Name))}: {string.Join(", ", missing)}."
                        + Similar(known));
                }

                var path = Path.GetFullPath(output == null
                    ? Path.Combine(DefaultFolder, labels
                        ? DefaultLabelFileName(nests.Select(n => n.Name))
                        : DefaultFileName(nests.Select(n => n.Name), report, parts))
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
                        var (current, title) = nests[i];
                        var machine = current.Machine == null ? null : machines.FirstOrDefault(m => m.Id == current.Machine.Id);
                        if (current.Machine != null && machine == null)
                            notes.Add($"{title}: its machine ({current.Machine.Name}) was not found, so densities and thickness names come from the material catalog only.");
                        if (report)
                        {
                            var file = Path.Combine(work, $"{sections.Count}.pdf");
                            NestReportExport.Write(NestReportExport.Capture(
                                current, now, _machines.LinkedMachines(machines, current), settings), file);
                            sections.Add(new Section(title, $"{title} nest report", file, null));
                        }
                        if (parts && chosen[i].Count > 0)
                        {
                            var file = Path.Combine(work, $"{sections.Count}.pdf");
                            PartPrintoutWriter.Write(CapturePrintouts(current, chosen[i], machines, angle, now), file);
                            sections.Add(new Section(title, $"{title} part printouts", file,
                                chosen[i].Select(d => d.Name).ToList()));
                        }
                        if (labels)
                        {
                            var skipped = PartLabelBuilder.Skipped(current, labelOptions);
                            if (skipped.Count > 0)
                                notes.Add($"{title}: no labels for {string.Join(", ", skipped.Select(d => d.Name))} (set to Never in the desktop's Part Labels; name them in boxLabels or partLabels to label them).");
                            if (PartLabelBuilder.Count(current, labelOptions).Total == 0)
                            {
                                if (skipped.Count == 0)
                                    notes.Add($"{title}: no labels (it has no parts on its plates).");
                                continue;
                            }
                            var file = Path.Combine(work, $"{sections.Count}.pdf");
                            var snapshot = PartLabelExport.Capture(current, now, machines, labelOptions);
                            PartLabelExport.Write(snapshot, file);
                            sections.Add(new Section(title, $"{title} part labels", file, null)
                            {
                                Labels = snapshot.Labels.Length,
                                BoxLabels = snapshot.BoxLabelCount,
                                Splits = SplitLines(snapshot),
                            });
                            foreach (var problem in snapshot.BarcodeProblems)
                                notes.Add($"{title}: no barcode for {problem}");
                        }
                    }

                    if (sections.Count == 0)
                        return Error(string.Join(" ", notes));
                    var pages = Combine(sections, path, work);
                    var sb = new StringBuilder();
                    sb.AppendLine($"Wrote {path} ({pages} page(s)).");
                    foreach (var section in sections)
                        sb.AppendLine(section.Labels > 0
                            ? section.BoxLabels == section.Labels
                                ? $"- {section.Title}: {section.BoxLabels} box label(s) on {section.Pages} sheet(s)"
                            : section.BoxLabels > 0
                                ? $"- {section.Title}: {section.Labels - section.BoxLabels} part label(s) + {section.BoxLabels} box label(s) on {section.Pages} sheet(s)"
                                : $"- {section.Title}: {section.Labels} label(s) on {section.Pages} sheet(s)"
                            : section.Drawings == null
                            ? $"- {section.Title}: {section.Pages} page(s)"
                            : $"- {section.Title}: {string.Join(", ", section.Drawings)}");
                    foreach (var section in sections)
                    {
                        foreach (var line in section.Splits)
                            sb.AppendLine($"  - {line}");
                    }
                    if (parts)
                    {
                        sb.AppendLine($"Bend angles: {PrintoutBendAngleOption.Choices.First(c => c.Angle == angle).Text}.");
                        foreach (var (_, title) in nests.Where((_, i) => chosen[i].Count == 0))
                            sb.AppendLine($"{title}: no printouts (none of the drawings asked for are in it).");
                    }
                    if (labels)
                    {
                        sb.AppendLine($"Label sheet: {labelSheet.Name}, starting at row {startRow}, column {startColumn}"
                            + (labelOptions.Barcode ? ", with barcodes." : "."));
                        foreach (var name in boxNames.Concat(partNames)
                            .Where(n => !nests.Any(x => x.Nest.Drawings.Any(d => string.Equals(d.Name?.Trim(), n, StringComparison.OrdinalIgnoreCase)))))
                            sb.AppendLine($"'{name}' is not a drawing in these nests.");
                        if (labelOptions.BoxLabelsPerPlate)
                            sb.AppendLine("Box labels print per plate, before each plate's part labels.");
                        sb.AppendLine(labelOptions.MaxBoxWeight > 0
                            ? $"Box labels hold at most {PartLabelExport.WeightText(labelOptions.MaxBoxWeight)} lb of parts each."
                            : "Box labels are not split by weight.");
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
            }
        }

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
            public int Labels { get; init; }

            public int BoxLabels { get; init; }

            /// <summary>Each box-labeled drawing's labels, one line each.</summary>
            public IReadOnlyList<string> Splits { get; init; } = [];
        }

        /// <summary>
        /// "SYN-TAB: 3 box labels (40, 40, 12)", per plate "SYN-TAB, plate 2: 1 box label (15)",
        /// saying when parts have no weight, so they were not split, or one part is over the limit.
        /// </summary>
        internal static IReadOnlyList<string> SplitLines(PartLabelSnapshot snapshot)
        {
            var lines = new List<string>();
            var boxes = snapshot.Labels.Where(label => label.Kind == PartLabelKind.Box)
                .DistinctBy(label => (label.PartName, label.PlateNumber, label.BoxIndex));
            foreach (var group in boxes.GroupBy(label => (label.PartName, label.PlateNumber)))
            {
                var first = group.First();
                var count = group.Count();
                var where = first.PlateNumber > 0 ? $"{first.PartName}, plate {first.PlateNumber}" : first.PartName;
                var counts = string.Join(", ", group.Select(label => label.Total.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                var line = $"{where}: {count} box label{(count == 1 ? "" : "s")} ({counts})";
                if (first.NoWeight)
                    line += ", not split: no material density or thickness to weigh the parts";
                else if (first.OverLimit)
                    line += ", one part each: a part weighs more than the limit";
                lines.Add(line);
            }
            return lines;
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

        /// <summary>The default labels file name: the nests' names joined by " + ", then ".labels.pdf".</summary>
        public static string DefaultLabelFileName(IEnumerable<string> nestNames)
        {
            var invalid = Path.GetInvalidFileNameChars();
            return string.Join(" + ", nestNames.Select(n => new string(n.Select(c => invalid.Contains(c) ? '_' : c).ToArray())))
                + ".labels.pdf";
        }

        /// <summary>The nest's name, or the file's for a nest file whose nest has none.</summary>
        private static string PrintedName(Nest nest, string given) =>
            string.IsNullOrWhiteSpace(nest.Name) && InputTools.IsNestFile(given)
                ? Path.GetFileNameWithoutExtension(given)
                : nest.Name;

        private static List<string> Names(string[] names) =>
            (names ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToList();

        private static bool TryParseStart(string text, LabelSheetLayout layout, out int row, out int column)
        {
            row = column = 0;
            var pieces = text.Split(',');
            return pieces.Length == 2
                && int.TryParse(pieces[0].Trim(), out row) && int.TryParse(pieces[1].Trim(), out column)
                && row >= 1 && row <= layout.Rows && column >= 1 && column <= layout.Columns;
        }

        private static bool TryParseWhat(string what, out bool report, out bool parts, out bool labels)
        {
            report = parts = labels = false;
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
                case "labels":
                case "label":
                case "part labels":
                    labels = true;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryParseBendAngle(string text, out PrintoutBendAngle angle) =>
            Enum.TryParse(text.Trim(), ignoreCase: true, out angle) && Enum.IsDefined(angle);
    }
}
