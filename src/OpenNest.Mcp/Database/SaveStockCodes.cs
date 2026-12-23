using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;
using OpenNest.Data.MaterialLedger;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Database;

/// <summary>
/// What a save does with ledger stock codes that are no longer the nest's to use, by the
/// desktop's own re-check (<see cref="LedgerCodeReview"/>): refuse, keep them or take them off.
/// </summary>
/// <param name="Refusal">Why the save is refused; null when it may go on.</param>
/// <param name="Removed">The codes to take off the plates.</param>
/// <param name="Report">Lines for the answer: conflicts kept or removed, and what was not checked.</param>
internal sealed record SaveStockCodes(string Refusal, IReadOnlyList<string> Removed, string Report)
{
    public const string Keep = "keep";
    public const string Remove = "remove";

    private static readonly SaveStockCodes None = new(null, Array.Empty<string>(), "");

    /// <summary>The refusal for a choice that is neither <see cref="Keep"/> nor <see cref="Remove"/>; null for one of them or none.</summary>
    public static string ChoiceRefusal(string choice) =>
        choice == null || Is(choice, Keep) || Is(choice, Remove) ? null
            : $"unknown stockCodes {Quoted(choice)}. Use keep or remove. Nothing was saved.";

    /// <param name="recordId">The record the save replaces; empty for a new nest, whose original is another nest.</param>
    /// <param name="status">The status the nest is saved with; a cut nest's codes are a record of its sheets, not a claim.</param>
    public static async Task<SaveStockCodes> ReviewAsync(NestServerContext server, Nest nest, Guid recordId,
        NestStatus status, string choice, CancellationToken token)
    {
        if (NestStatuses.IsReadOnly(status))
            return None;
        var review = await LedgerCodeReview.RunAsync(nest, recordId, server.LedgerReaders,
            async (id, cancel) => WithCutOriginal(nest, await LedgerCodesInUse.ReadAsync(server.Nests, id, cancel)), token);
        var note = review.Note == null ? "" : $"Note: {Echo(review.Note)}.{Environment.NewLine}";
        if (review.Conflicts.Count == 0)
            return new SaveStockCodes(null, Array.Empty<string>(), note);

        var conflicts = string.Concat(review.Conflicts.Select(Describe));
        if (choice == null)
            return new SaveStockCodes("MaterialLedger stock codes on this nest are not its to use, and another job may cut the "
                + $"same sheet:{Environment.NewLine}{conflicts}{note}Nothing was saved. Pass stockCodes: remove to take these codes off the "
                + "plates (the layout stays), or keep to save with them.", Array.Empty<string>(), "");
        return Is(choice, Keep)
            ? new SaveStockCodes(null, Array.Empty<string>(),
                $"Saved with MaterialLedger stock codes that may be taken:{Environment.NewLine}{conflicts}{note}")
            : new SaveStockCodes(null, review.Conflicts.Select(c => c.ItemCode).Distinct(StringComparer.Ordinal).ToList(),
                $"Removed MaterialLedger stock codes; their sheets are matched by size:{Environment.NewLine}{conflicts}{note}");
    }

    // The server lists the codes of open nests only. A copy of a cut nest starts open, and the
    // sheets its codes name went to the original.
    private static LedgerCodesInUse WithCutOriginal(Nest nest, LedgerCodesInUse inUse) =>
        !inUse.IsKnown || !NestStatuses.IsReadOnly(nest.Status)
            ? inUse
            : LedgerCodesInUse.Known(inUse.Uses.Concat(nest.Plates.SelectMany(plate => plate.StockItemCodes)
                .Distinct(StringComparer.Ordinal)
                .Select(code => new NestStockCodeUse { ItemCode = code, NestName = $"{nest.Name} (Has Been Cut)" })));

    // Plates are numbered as the session's tools number them.
    private static string Describe(LedgerCodeConflict conflict) =>
        $"- plate {conflict.PlateNumber - 1}: {Echo(conflict.ItemCode)}: {Echo(conflict.Reason)}{Environment.NewLine}";

    private static bool Is(string choice, string name) => string.Equals(choice.Trim(), name, StringComparison.OrdinalIgnoreCase);
}
