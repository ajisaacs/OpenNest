using System;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;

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

    // What an unconfirmed save sent: a new revision's archive, and the name and notes it set.
    private byte[] _sentRevision;
    private SentText _sentText;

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

    public void Bind(Guid id, string serverUrl, int revision) => _session.Bind(id, serverUrl, revision);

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
            _sentText?.Undo(_nest);
        _sentText = null;
        return found;
    }

    /// <summary>
    /// Saves the nest under this name and notes: as its record's next revision, or as a new
    /// record when it has none or <paramref name="asNew"/>. A failed save is looked up on the
    /// server at once. Null and an error saying what the server holds when it was not stored
    /// or that cannot be told; the nest then keeps its name and notes unless it may be stored.
    /// </summary>
    public async Task<(NestRecord Saved, string Error)> SaveAsync(NestServerContext server, string name,
        string notes, bool asNew, CancellationToken token)
    {
        var copy = asNew && IsBound;
        // A copy that never reached the server must not hold up a save of the nest itself.
        if (_session.PendingCreateWasCopy && !copy)
            _session.Bind(Id, _session.ServerUrl, Revision);

        _sentText = new SentText(_nest.Name, name, _nest.Notes, notes);
        _nest.Name = name;
        _nest.Notes = notes;
        var archive = SheetSizeTrials.Write(_nest);
        _sentRevision = IsBound && !copy ? archive : null;
        try
        {
            var saved = await _session.SaveAsync(server.Nests, server.ServerUrl, _nest, archive, copy, token);
            _sentRevision = null;
            _sentText = null;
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

    private sealed record SentText(string OldName, string Name, string OldNotes, string Notes)
    {
        /// <summary>Puts back the old name and notes, except one changed since.</summary>
        public void Undo(Nest nest)
        {
            if (nest.Name == Name)
                nest.Name = OldName;
            if (nest.Notes == Notes)
                nest.Notes = OldNotes;
        }
    }
}
