namespace OpenNest.Data;

/// <summary>
/// The drawing library reads and writes that saving a nest drawing to the library uses.
/// <see cref="RemoteDrawingLibrary"/> is the only production implementation.
/// </summary>
public interface IDrawingLibraryStore : IDrawingLibrary
{
    /// <summary>The current record, including an archived one, or null for an unknown id.</summary>
    Task<DrawingLibraryRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>One page of immutable revisions, newest first, or null for an unknown id.</summary>
    Task<DrawingLibraryPage?> GetRevisionsAsync(Guid id, int offset = 0,
        int limit = DrawingLibraryRules.DefaultRevisionLimit, CancellationToken cancellationToken = default);

    /// <summary>Stores revision 1 under the caller-allocated <c>record.Id</c>.</summary>
    Task<DrawingLibraryRecord> UploadAsync(DrawingLibraryRecord record, byte[] package,
        CancellationToken cancellationToken = default);

    /// <summary>Saves the next revision when <paramref name="expectedRevision"/> is current.</summary>
    Task<DrawingLibraryRecord> UpdatePackageAsync(Guid id, DrawingLibraryRecord record, byte[] package,
        int expectedRevision, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves new details and nesting settings, keeping the package, as the next revision
    /// when <paramref name="expectedRevision"/> is current.
    /// </summary>
    Task<DrawingLibraryRecord> UpdateMetadataAsync(Guid id, DrawingLibraryRecord record, int expectedRevision,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores the size and hole count measured for a saved package (the server never parses
    /// packages; its worker measures any left without one); false when it was not stored.
    /// </summary>
    Task<bool> StoreGeometryAsync(string sha256, DrawingGeometrySummary summary,
        CancellationToken cancellationToken = default) => Task.FromResult(false);
}

internal static class DrawingLibraryStoreExtensions
{
    /// <summary>
    /// Measures <paramref name="drawing"/>, just saved as <paramref name="saved"/>, and stores the
    /// summary so the library lists its size and holes at once. Best effort: the save already
    /// succeeded, and the server's worker measures any package left without one.
    /// </summary>
    public static async Task StoreMeasuredGeometryAsync(this IDrawingLibraryStore library, DrawingLibraryRecord saved,
        Drawing drawing, Units units, CancellationToken cancellationToken)
    {
        if (saved.Geometry is { Version: >= DrawingGeometrySummary.CurrentVersion } || string.IsNullOrEmpty(saved.PackageSha256))
            return;
        try
        {
            var summary = await Task.Run(() => DrawingGeometrySummary.Measure(drawing, units), cancellationToken);
            if (await library.StoreGeometryAsync(saved.PackageSha256.ToLowerInvariant(), summary, cancellationToken))
                saved.Geometry = summary;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
        }
    }
}
