using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;
using OpenNest.Data.MaterialLedger;
using OpenNest.Undo;

namespace OpenNest.Mcp.Database;

/// <summary>
/// The session nest's place on the nest server, kept in the desktop's <see cref="NestSaveSession"/>:
/// the record and revision a save replaces, and what became of a save whose reply was lost. One
/// belongs to one nest; a nest that replaces it in the session starts without a record.
/// </summary>
internal sealed class SessionNestSave
{
    private readonly Nest _nest;
    private readonly NestSaveSession _session = new();

    // What an unconfirmed save sent: a new revision's archive, and what it changed in the nest.
    private byte[] _sentRevision;
    private AppliedSave _applied;
    private int _savedFingerprint;

    public SessionNestSave(Nest nest)
    {
        _nest = nest;
    }

    /// <summary>True when the nest is a record on the server, which a plain save gives its next revision.</summary>
    public bool IsBound => _session.RemoteId != Guid.Empty;

    public Guid Id => _session.RemoteId;

    /// <summary>The revision the session's nest was read or last saved at.</summary>
    public int Revision => _session.Revision;

    /// <summary>The id a new nest was sent under when no reply confirmed it; empty otherwise.</summary>
    public Guid UnconfirmedNewId => _session.PendingCreateId;

    /// <summary>
    /// What the nest lacks because it could not be read from the record it would be saved over;
    /// empty once a save has gone through.
    /// </summary>
    public IReadOnlyList<string> ReadWarnings { get; private set; } = Array.Empty<string>();

    /// <summary>Makes the nest the record it was read from, with the warnings it was read with.</summary>
    public void Bind(Guid id, string serverUrl, int revision, IReadOnlyList<string> readWarnings)
    {
        _session.Bind(id, serverUrl, revision);
        ReadWarnings = readWarnings;
        _savedFingerprint = Fingerprint();
    }

    /// <summary>
    /// Whether the nest differs from <see cref="Revision"/>: changed since, or missing something
    /// the server's copy has.
    /// </summary>
    public bool IsEdited => ReadWarnings.Count > 0 || Fingerprint() != _savedFingerprint;

    private int Fingerprint() => HashCode.Combine(NestFingerprint.Compute(_nest), _nest.Name, _nest.Customer,
        _nest.Material?.Name, _nest.Material?.Grade, _nest.Thickness, _nest.Machine?.Name, _nest.CutProcess);

    /// <summary>
    /// Looks for an earlier save whose reply was lost. Its record, which the nest is then bound
    /// to, when the server holds it; null when there was none or it was not stored. Throws when
    /// the server cannot say, or when a new nest was changed on the server since.
    /// </summary>
    public async Task<NestRecord> FindUnconfirmedAsync(NestServerContext server, CancellationToken token)
    {
        var found = UnconfirmedNewId != Guid.Empty
            ? await _session.ReconcilePendingCreateAsync(server.Nests, server.ServerUrl, token)
            : await FindSentRevisionAsync(server, token);
        if (found == null)
            _applied?.Undo(_nest);
        else
            ReadWarnings = Array.Empty<string>();
        _applied = null;
        return found;
    }

    /// <summary>
    /// Saves the nest with <paramref name="values"/>: as its record's next revision, or as a new
    /// record when it has none or <paramref name="asNew"/>. A failed save is looked up on the
    /// server at once. Null and an error saying what the server holds when it was not stored
    /// or that cannot be told; the nest is then as it was before unless it may be stored.
    /// </summary>
    public async Task<(NestRecord Saved, string Error)> SaveAsync(NestServerContext server, SaveValues values,
        bool asNew, CancellationToken token)
    {
        var copy = asNew && IsBound;
        // A copy that never reached the server must not hold up a save of the nest itself.
        if (_session.PendingCreateWasCopy && !copy)
            _session.Bind(Id, _session.ServerUrl, Revision);

        _applied = new AppliedSave(_nest, values);
        var archive = SheetSizeTrials.Write(_nest);
        _sentRevision = IsBound && !copy ? archive : null;
        try
        {
            var saved = await _session.SaveAsync(server.Nests, server.ServerUrl, _nest, archive, copy, token);
            _sentRevision = null;
            _applied = null;
            ReadWarnings = Array.Empty<string>();
            _savedFingerprint = Fingerprint();
            return (saved, null);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            return await ConfirmAsync(server, ex, token);
        }
    }

    // The save failed, but the server may have stored it before its reply was lost.
    private async Task<(NestRecord Saved, string Error)> ConfirmAsync(NestServerContext server, Exception failure,
        CancellationToken token)
    {
        try
        {
            var found = await FindUnconfirmedAsync(server, token);
            if (found != null)
                _savedFingerprint = Fingerprint();
            return found != null ? (found, null) : (null, $"Nothing was saved. {failure.Message}");
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return (null, $"The nest server did not confirm the save, so it may or may not hold it: {failure.Message} "
                + "Call save_server_nest again: it looks for this save first and never makes a second nest of it.");
        }
    }

    private async Task<NestRecord> FindSentRevisionAsync(NestServerContext server, CancellationToken token)
    {
        if (_sentRevision == null)
            return null;
        var now = await server.Nests.GetMetadataAsync(Id, token);
        var stored = now?.Revision == Revision + 1 ? await server.Nests.GetFileAsync(Id, token) : null;
        var isOurs = stored != null && stored.AsSpan().SequenceEqual(_sentRevision);
        // Someone else's revision leaves the nest on the one it was read at, so saving stays refused.
        if (isOurs || now?.Revision == Revision)
            _session.Bind(Id, _session.ServerUrl, now.Revision);
        _sentRevision = null;
        return isOurs ? now : null;
    }

    /// <summary>A save's values put into the nest, and what they replaced.</summary>
    private sealed class AppliedSave
    {
        private readonly SaveValues _values;
        private readonly (string Name, string Notes, NestStatus Status) _old;
        private readonly List<(Plate Plate, IReadOnlyList<string> Old, IReadOnlyList<string> Kept)> _codes = new();

        public AppliedSave(Nest nest, SaveValues values)
        {
            _values = values;
            _old = (nest.Name, nest.Notes, nest.Status);
            (nest.Name, nest.Notes, nest.Status) = (values.Name, values.Notes, values.Status);
            foreach (var plate in nest.Plates)
            {
                var old = plate.StockItemCodes.ToList();
                if (LedgerCodeCheck.Remove(new[] { plate }, values.RemovedStockCodes) > 0)
                    _codes.Add((plate, old, plate.StockItemCodes.ToList()));
            }
        }

        /// <summary>Puts back what was replaced, except a value changed since.</summary>
        public void Undo(Nest nest)
        {
            if (nest.Name == _values.Name)
                nest.Name = _old.Name;
            if (nest.Notes == _values.Notes)
                nest.Notes = _old.Notes;
            if (nest.Status == _values.Status)
                nest.Status = _old.Status;
            foreach (var (plate, old, kept) in _codes)
            {
                if (plate.StockItemCodes.SequenceEqual(kept))
                    plate.StockItemCodes = old;
            }
        }
    }
}

/// <summary>What a save sets in the nest it saves: its text, its status and the ledger codes it takes off the plates.</summary>
internal sealed record SaveValues(string Name, string Notes, NestStatus Status, IReadOnlyList<string> RemovedStockCodes);
