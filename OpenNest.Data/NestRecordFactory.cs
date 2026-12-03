using System.Linq;

namespace OpenNest.Data;

/// <summary>
/// Builds the shareable <see cref="NestRecord"/> metadata from a live <see cref="Nest"/>.
/// Counts are computed here (not carried on <see cref="Nest"/> itself) so every caller
/// that saves to the nest server gets the same definition of "plate" and "part" counts.
/// </summary>
public static class NestRecordFactory
{
    /// <summary>Overlays authoritative current metadata on an archived nest before editing.</summary>
    public static void ApplyMetadata(Nest nest, NestRecord record)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(record);
        nest.Name = record.Name;
        nest.Customer = record.Customer;
        nest.JobNumber = record.JobNumber;
        nest.Notes = record.Comments;
        nest.Status = record.Status;
        nest.MadeBy = record.MadeBy;
        nest.DateLastModified = record.DateModified;
        nest.DateCreated = record.DateCreated;
        nest.Material = NestMaterialSelection.ApplyRecorded(nest.Material, record.Material, record.MaterialGrade);
        nest.Thickness = record.Thickness;
        nest.ThicknessName = record.ThicknessName;
    }

    /// <summary>
    /// Builds a record for uploading <paramref name="nest"/>. <paramref name="id"/> is the
    /// client-tracked id: <see cref="System.Guid.Empty"/> for a first save (the server
    /// assigns one), or the previously returned id to update an existing record.
    /// <paramref name="fileSize"/> is the size of the serialized .nest archive being
    /// uploaded alongside this record; the server also recomputes it independently.
    /// </summary>
    public static NestRecord FromNest(Nest nest, System.Guid id, long fileSize)
    {
        ArgumentNullException.ThrowIfNull(nest);

        return new NestRecord
        {
            Id = id,
            Name = nest.Name ?? "",
            Customer = nest.Customer ?? "",
            JobNumber = nest.JobNumber ?? "",
            DateCreated = nest.DateCreated,
            DateModified = nest.DateLastModified,
            Material = nest.Material?.Name ?? "",
            MaterialGrade = nest.Material?.Grade ?? "",
            Thickness = nest.Thickness,
            ThicknessName = nest.ThicknessName ?? "",
            Units = nest.Units,
            Status = nest.Status,
            // The trailing empty plate is the editor's new-plate slot, not a plate of the nest.
            PlateCount = PlateDisplayNumbering.DisplayedPlateCount(nest.Plates),
            PartCount = nest.Plates.Sum(CountNonCutoffParts),
            // Nest has no separate "comments" field; Notes is the closest analog
            // shown in the nest info dialog, so it round-trips as Comments here.
            Comments = nest.Notes ?? "",
            MadeBy = nest.MadeBy ?? "",
            FileSize = fileSize,
        };
    }

    private static int CountNonCutoffParts(Plate plate) =>
        plate.Parts.Count(part => !part.BaseDrawing.IsCutOff);
}
