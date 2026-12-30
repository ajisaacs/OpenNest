using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;
using OpenNest.Engine.BestFit;
using OpenNest.IO;

namespace OpenNest.Desktop;

/// <summary>
/// A nest saved on the nest server, read to be saved there again as a new nest (Duplicate in the
/// Open Nest window). The original is only read. The copy keeps the layout, drawings, quantities
/// and nest information, but starts over as a quote made now: a cut nest's copy could not be
/// edited, and a second To Be Cut nest could be cut by mistake.
/// </summary>
public sealed class SavedNestCopy
{
    private readonly Document document;
    private readonly string serverUrl;

    private SavedNestCopy(Nest nest, IReadOnlyList<string> warnings, string serverUrl)
    {
        document = new Document { Nest = nest };
        SourceName = nest.Name;
        Warnings = warnings;
        this.serverUrl = serverUrl;
    }

    public string SourceName { get; }

    /// <summary>What could not be read from the original, so the copy will not have it.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Reads the current version of a saved nest with its current nest information.</summary>
    public static async Task<SavedNestCopy> ReadAsync(
        INestRepository repository, Guid id, string serverUrl, CancellationToken token = default)
    {
        var snapshot = await NestHistorySession.ReadCurrentAsync(repository, id, serverUrl, token)
            .ConfigureAwait(false);
        return await Task.Run(() => FromSnapshot(snapshot), token).ConfigureAwait(false);
    }

    private static SavedNestCopy FromSnapshot(NestCurrentSnapshot snapshot)
    {
        using var stream = new MemoryStream(snapshot.Archive);
        var reader = new NestReader(stream) { BestFitStore = BestFitCacheStore.Shared };
        var nest = reader.Read();
        // Metadata-only revisions can be newer than the archived fields.
        NestRecordFactory.ApplyMetadata(nest, snapshot.Metadata);
        return new SavedNestCopy(nest, reader.Warnings, snapshot.ServerUrl);
    }

    /// <summary>
    /// Saves the copy to the server as a new nest. An upload whose reply was lost is looked up
    /// before it counts as failed, so trying again does not make a second copy.
    /// </summary>
    /// <exception cref="IOException">The copy was not saved, or the server could not say.</exception>
    public async Task<NestRecord> SaveAsync(
        INestRepository repository, string name, string madeBy, DateTime created)
    {
        StartOver(document.Nest, name, madeBy, created);
        try
        {
            return await Task.Run(() => document.SaveToDatabaseAsync(repository, serverUrl))
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (document.PendingCreateId != Guid.Empty)
        {
            return await FindUnconfirmedAsync(repository).ConfigureAwait(false)
                ?? throw (MayStillArrive(ex)
                    ? Unconfirmed(ex)
                    : new IOException($"Nothing was saved. {ex.Message}", ex));
        }
    }

    private static void StartOver(Nest nest, string name, string madeBy, DateTime created)
    {
        nest.Name = name;
        nest.MadeBy = madeBy;
        nest.DateCreated = created;
        nest.Status = NestStatus.Quote;
        nest.Notes = NestStatuses.WithoutMergedIntoNotes(nest.Notes);
        foreach (var plate in nest.Plates)
        {
            // The codes name real sheets, which the original nest uses.
            plate.StockItemCodes = Array.Empty<string>();
            // The posted program is the original's.
            plate.PostedLayout = null;
        }
    }

    // After a timeout or a dropped connection the server may store the upload later than the
    // lookup; an answer refusing it is final.
    private static bool MayStillArrive(Exception failure) =>
        failure is HttpRequestException or HttpIOException or OperationCanceledException;

    private async Task<NestRecord> FindUnconfirmedAsync(INestRepository repository)
    {
        try
        {
            return await document.ReconcilePendingCreateAsync(repository, serverUrl)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw Unconfirmed(ex);
        }
    }

    private static IOException Unconfirmed(Exception failure) =>
        new("The nest server did not confirm the new nest, so it may or may not have been saved. "
            + $"Refresh the list and look for it before trying again. {failure.Message}", failure);
}
