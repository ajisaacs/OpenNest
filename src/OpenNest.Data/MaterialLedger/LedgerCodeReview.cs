namespace OpenNest.Data.MaterialLedger;

/// <summary>How a re-check reads MaterialLedger: the free stock of a material and one nest's holds.</summary>
public sealed record LedgerReaders(ReleaseLedgerStock.StockReader ReadStock,
    Func<Guid, CancellationToken, Task<LedgerHoldsResult>> ReadHolds);

/// <summary>
/// The re-check of a nest's ledger item codes before it is saved or posted, shared by the
/// desktop and the MCP server: rereads the ledger's free stock, the nest's own holds and the
/// codes on other open nests. What cannot be read never blocks: <see cref="Note"/> says what
/// was not checked.
/// </summary>
/// <param name="Conflicts">The codes that are no longer the nest's to use, per plate.</param>
/// <param name="Note">What could not be checked and why; null when everything was.</param>
public sealed record LedgerCodeReview(IReadOnlyList<LedgerCodeConflict> Conflicts, string? Note)
{
    private static readonly LedgerCodeReview Clear = new(Array.Empty<LedgerCodeConflict>(), null);

    /// <param name="nest">A nest that can still change: a cut nest's codes are a record, not a claim.</param>
    /// <param name="nestId">
    /// The nest's id on the server, whose own codes and holds are no conflict; empty for a new
    /// nest or a copy, for which the original is another nest.
    /// </param>
    /// <param name="ledger">Null when no ledger is set up: only the other nests are checked.</param>
    /// <param name="readCodesInUse">Reads the codes on every open nest but the one given.</param>
    public static async Task<LedgerCodeReview> RunAsync(Nest nest, Guid nestId, LedgerReaders? ledger,
        Func<Guid, CancellationToken, Task<LedgerCodesInUse>> readCodesInUse, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(readCodesInUse);
        if (!LedgerCodeCheck.HasCodes(nest.Plates))
            return Clear;
        if (ledger == null)
            return OtherNestsOnly(nest, await readCodesInUse(nestId, cancellationToken));
        var material = nest.Material?.Name?.Trim() ?? "";
        if (material.Length == 0 || !(nest.Thickness > 0))
            return Clear;

        try
        {
            var stockTask = ledger.ReadStock(material, nest.Material!.Grade?.Trim() ?? "",
                LedgerStockMapper.ThicknessInches(nest.Thickness, nest.Units), cancellationToken);
            var holdsTask = nestId == Guid.Empty
                ? Task.FromResult<LedgerHoldsResult>(new LedgerHoldsResult.Ok(Array.Empty<LedgerHold>()))
                : ledger.ReadHolds(nestId, cancellationToken);
            var inUseTask = readCodesInUse(nestId, cancellationToken);
            await Task.WhenAll(stockTask, holdsTask, inUseTask);
            return Check(nest, stockTask.Result, holdsTask.Result, inUseTask.Result);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            return NotChecked(ex.Message);
        }
    }

    private static LedgerCodeReview OtherNestsOnly(Nest nest, LedgerCodesInUse inUse) =>
        new(LedgerCodeCheck.FindOnOtherNests(nest.Plates, inUse),
            inUse.IsKnown ? null : $"Ledger codes on other nests not checked: {inUse.Unavailable}");

    private static LedgerCodeReview Check(Nest nest, LedgerStockResult stock, LedgerHoldsResult holds, LedgerCodesInUse inUse)
    {
        // The nest's own holds tell its sheets from ones taken by other work; without them
        // every held sheet would look taken.
        if (stock is not LedgerStockResult.Ok ok || holds is not LedgerHoldsResult.Ok held)
            return (Unavailable(stock) ?? Unavailable(holds)) is { } reason ? NotChecked(reason) : Clear;

        return new LedgerCodeReview(LedgerCodeCheck.Find(nest.Plates, ok.Items, held.Holds, inUse), inUse.IsKnown
            ? null
            : $"Ledger codes checked against MaterialLedger only; other nests not checked: {inUse.Unavailable}");
    }

    private static LedgerCodeReview NotChecked(string reason) =>
        new(Array.Empty<LedgerCodeConflict>(), $"Ledger codes not re-checked: {reason}");

    private static string? Unavailable(LedgerStockResult result) => result switch
    {
        LedgerStockResult.Ok => null,
        LedgerStockResult.NotConfigured => null,
        LedgerStockResult.Unmapped => "MaterialLedger has no mapping for this material",
        LedgerStockResult.Unauthorized => "MaterialLedger rejected the API key",
        LedgerStockResult.Unreachable unreachable => $"MaterialLedger unreachable ({unreachable.Reason})",
        _ => "MaterialLedger did not answer",
    };

    private static string? Unavailable(LedgerHoldsResult result) => result switch
    {
        LedgerHoldsResult.Ok => null,
        LedgerHoldsResult.NotConfigured => null,
        LedgerHoldsResult.Unauthorized => "MaterialLedger rejected the API key",
        LedgerHoldsResult.Unreachable unreachable => $"MaterialLedger unreachable ({unreachable.Reason})",
        _ => "MaterialLedger did not answer",
    };
}
