namespace OpenNest.Data.MaterialLedger;

/// <summary>How a re-check reads MaterialLedger: the free stock of a material and one nest's holds.</summary>
public sealed record LedgerReaders(ReleaseLedgerStock.StockReader ReadStock,
    Func<Guid, CancellationToken, Task<LedgerHoldsResult>> ReadHolds);

/// <summary>
/// The re-check of a nest's ledger item codes before it is saved or posted, shared by the
/// desktop and the MCP server: rereads the ledger's free stock, the nest's own holds and the
/// codes on other open nests. What cannot be read never blocks and leaves the other checks
/// standing: <see cref="Note"/> says what was not checked.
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
            var answerTask = ReadLedgerAsync(nest, material, nestId, ledger, cancellationToken);
            var inUseTask = readCodesInUse(nestId, cancellationToken);
            await Task.WhenAll(answerTask, inUseTask);
            return Check(nest, answerTask.Result, inUseTask.Result);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            return NotChecked(ex.Message);
        }
    }

    // The ledger's stock and holds, or why (Failure) it could not be read; all null when it is not set up.
    private sealed record LedgerAnswer(LedgerStockResult.Ok? Stock, LedgerHoldsResult.Ok? Holds, string? Failure);

    // Never throws for a ledger that fails, so the other nests are checked all the same.
    private static async Task<LedgerAnswer> ReadLedgerAsync(Nest nest, string material, Guid nestId, LedgerReaders ledger,
        CancellationToken cancellationToken)
    {
        try
        {
            var stockTask = ledger.ReadStock(material, nest.Material!.Grade?.Trim() ?? "",
                LedgerStockMapper.ThicknessInches(nest.Thickness, nest.Units), cancellationToken);
            var holdsTask = nestId == Guid.Empty
                ? Task.FromResult<LedgerHoldsResult>(new LedgerHoldsResult.Ok(Array.Empty<LedgerHold>()))
                : ledger.ReadHolds(nestId, cancellationToken);
            await Task.WhenAll(stockTask, holdsTask);
            return new LedgerAnswer(stockTask.Result as LedgerStockResult.Ok, holdsTask.Result as LedgerHoldsResult.Ok,
                Unavailable(stockTask.Result) ?? Unavailable(holdsTask.Result));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
        {
            return new LedgerAnswer(null, null, ex.Message);
        }
    }

    private static LedgerCodeReview OtherNestsOnly(Nest nest, LedgerCodesInUse inUse) =>
        new(LedgerCodeCheck.FindOnOtherNests(nest.Plates, inUse),
            inUse.IsKnown ? null : $"Ledger codes on other nests not checked: {inUse.Unavailable}");

    private static LedgerCodeReview Check(Nest nest, LedgerAnswer ledger, LedgerCodesInUse inUse)
    {
        // The nest's own holds tell its sheets from ones taken by other work; without them
        // every held sheet would look taken.
        if (ledger.Stock is not { } stock || ledger.Holds is not { } holds)
            return ledger.Failure is { } reason ? WithoutLedger(nest, reason, inUse) : OtherNestsOnly(nest, inUse);

        return new LedgerCodeReview(LedgerCodeCheck.Find(nest.Plates, stock.Items, holds.Holds, inUse), inUse.IsKnown
            ? null
            : $"Ledger codes checked against MaterialLedger only; other nests not checked: {inUse.Unavailable}");
    }

    private static LedgerCodeReview WithoutLedger(Nest nest, string reason, LedgerCodesInUse inUse) =>
        !inUse.IsKnown
            ? NotChecked(reason)
            : new LedgerCodeReview(LedgerCodeCheck.FindOnOtherNests(nest.Plates, inUse),
                $"Ledger codes checked on other nests only; the ledger was not checked: {reason}");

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
