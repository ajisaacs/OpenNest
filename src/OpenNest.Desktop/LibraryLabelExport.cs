using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;
using OpenNest.IO;
using OpenNest.Reporting;

namespace OpenNest.Desktop;

/// <summary>A library drawing read for labels, or why it could not be.</summary>
/// <param name="Record">The listed revision.</param>
/// <param name="Item">Its label item with quantity 1, or null when <paramref name="Problem"/> says why not.</param>
public sealed record LibraryLabelSource(DrawingLibraryRecord Record, LibraryLabelItem Item, string Problem);

/// <summary>
/// Print Labels in the Drawing Library: reads the chosen revisions into
/// <see cref="LibraryLabelItem"/>s (customer, thickness named as the machines name it, material,
/// catalog density) for <see cref="LibraryLabelBuilder"/>. See docs/part-labels.md (Library labels).
/// </summary>
public static class LibraryLabelExport
{
    /// <summary>The most drawings one Print Labels reads.</summary>
    public const int MaximumDrawings = 200;

    /// <summary>"library-labels.pdf".</summary>
    public const string FileName = "library-labels.pdf";

    /// <summary>
    /// Downloads each record's listed revision, in order. A revision no longer on the server or an
    /// unreadable package is kept with its problem and the rest still load; cancellation stops.
    /// <paramref name="progress"/> receives the drawings read so far.
    /// </summary>
    public static async Task<IReadOnlyList<LibraryLabelSource>> LoadAsync(
        IDrawingLibrary library,
        IReadOnlyList<DrawingLibraryRecord> records,
        IReadOnlyList<MachineConfig> machines,
        IProgress<int> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(records);
        var known = (machines ?? Array.Empty<MachineConfig>()).Where(machine => machine != null).ToList();
        var materials = known.SelectMany(machine => machine.Materials ?? new List<MaterialConfig>()).ToList();
        var result = new List<LibraryLabelSource>();
        for (var i = 0; i < records.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = records[i] ?? throw new ArgumentException("A record is missing.", nameof(records));
            try
            {
                var package = await library.GetRevisionPackageAsync(record.Id, record.Revision, cancellationToken);
                if (package == null)
                {
                    result.Add(new LibraryLabelSource(record, null, $"revision {record.Revision} is no longer on the server"));
                }
                else
                {
                    var contents = await Task.Run(() => DrawingPackage.Read(package), cancellationToken);
                    result.Add(contents.Drawing?.Program == null
                        ? new LibraryLabelSource(record, null, "it has no geometry")
                        : new LibraryLabelSource(record, ToItem(record, contents.Drawing, contents.Units, known, materials), null));
                }
            }
            catch (InvalidDataException ex)
            {
                result.Add(new LibraryLabelSource(record, null, $"its package is unreadable: {ex.Message}"));
            }
            progress?.Report(i + 1);
        }
        return result;
    }

    /// <summary>
    /// The label item for a revision's drawing, quantity 1: the record's customer, thickness and
    /// material (thickness named by <paramref name="machines"/> or the standard gauges), and the
    /// catalog density for its material.
    /// </summary>
    public static LibraryLabelItem ToItem(DrawingLibraryRecord record, Drawing drawing, Units units,
        IReadOnlyList<MachineConfig> machines, IReadOnlyList<MaterialConfig> materials)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(drawing);
        // The record's name is the library's; the package may carry an older one.
        drawing.Name = string.IsNullOrWhiteSpace(record.Name) ? drawing.Name : record.Name.Trim();
        var thicknessName = ThicknessNames.For(machines, record.MaterialName, record.MaterialGrade, record.Thickness,
            record.Units);
        return new LibraryLabelItem(drawing, 1)
        {
            Customer = record.Customer?.Trim() ?? "",
            Material = PartLabelBuilder.MaterialText(record.Thickness, record.Units, thicknessName, record.MaterialName,
                record.MaterialGrade),
            // Weighed in the drawing's own units, which the record's thickness may not share.
            Thickness = record.Units == units ? record.Thickness
                : units == Units.Millimeters ? record.Thickness * 25.4 : record.Thickness / 25.4,
            Units = units,
            Density = MaterialDensityLookup.Resolve(record.MaterialName, record.MaterialGrade, null, materials),
        };
    }
}
