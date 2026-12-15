using System;
using System.Linq;
using OpenNest.Data;
using OpenNest.Undo;

namespace OpenNest.Desktop;

/// <summary>
/// The Nest menu's whole-nest commands, toolkit-neutral: Edit (Nest Info) and Clear Nest, each
/// one undo step under its WinForms label opened with <paramref name="beginChange"/> (the
/// window's <c>BeginChange</c>), and the defaults Edit's "Use these defaults for new nests" saves.
/// </summary>
public static class NestCommands
{
    /// <summary>The Clear Nest question, answered Yes to clear.</summary>
    public const string ClearNestQuestion = "Remove all plates and parts from this nest?\nOne empty plate will remain.";

    /// <summary>What a refused Clear Nest tells the user (WinForms also waits for a save).</summary>
    public const string ClearNestBusyMessage = "Finish or cancel the current nesting, save or plate action first.";

    /// <summary>
    /// Writes Nest Info's <paramref name="values"/> to <paramref name="nest"/> as one "Nest Info"
    /// step: a changed material or thickness takes <paramref name="machine"/>'s spacing (the
    /// nest's machine configuration, null when it has none on file), and an untouched trailing
    /// sheet follows the new plate defaults. The name, status, author and creation date stay as
    /// they are through undo, so an edit of only those records nothing.
    /// <paramref name="afterApply"/> runs inside the step, for the view's settings that follow
    /// the material, thickness or units (its cut-off defaults); it is skipped when the step is
    /// refused (a read-only nest), whose edits are rolled back.
    /// </summary>
    /// <returns>Whether the step recorded a change.</returns>
    public static bool EditNestInfo(Nest nest, PlateManager plates, NestInfoValues values, MachineConfig machine,
        Func<string, ChangeScope> beginChange, Action afterApply = null)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(plates);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(beginChange);
        using var change = beginChange("Nest Info");
        var before = NestInfoValues.UndoableKey(nest);
        plates.ChangePlateDefaults(() => MachineCuttingDefaults.ApplySpacingAfter(nest, machine, () => values.ApplyTo(nest)));
        var changed = NestInfoValues.UndoableKey(nest) != before;
        if (changed)
            change.MarkChanged();
        if (!change.IsRefused)
            afterApply?.Invoke();
        change.Complete();
        return changed;
    }

    /// <summary>
    /// The defaults new nests start from when Nest Info's "Use these defaults for new nests" is
    /// checked: the nest's units, plate defaults and common-line usage, and its machine, or the
    /// <paramref name="saved"/> choice for a nest without one.
    /// </summary>
    public static NestDefaults NewNestDefaults(Nest nest, NestDefaults saved)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var defaults = NestDefaults.FromNest(nest);
        defaults.MachineId = nest.Machine?.Id ?? saved?.MachineId;
        return defaults;
    }

    /// <summary>
    /// Nest &gt; Clear Nest, as one "Clear Nest" step: every plate but the first is removed and
    /// the first is emptied. A nest that is already one empty plate records nothing.
    /// </summary>
    public static void ClearNest(PlateManager plates, Func<string, ChangeScope> beginChange)
    {
        ArgumentNullException.ThrowIfNull(plates);
        ArgumentNullException.ThrowIfNull(beginChange);
        using var change = beginChange("Clear Nest");
        if (plates.CanClearAll)
            change.MarkChanged();
        plates.ClearAll();
        change.Complete();
    }

    /// <summary>The undo label of Remove Imported Lead-ins.</summary>
    public const string RemoveImportedLeadInsLabel = "Remove Imported Lead-Ins";

    /// <summary>The title of Remove Imported Lead-ins' messages.</summary>
    public const string RemoveImportedLeadInsTitle = "Remove Imported Lead-ins";

    /// <summary>What Remove Imported Lead-ins says when the nest's drawings have none.</summary>
    public const string NoImportedLeadInsMessage =
        "No lead-ins drawn as cut geometry were found in this nest's drawings.\n\n"
        + "Only a straight line from a pierce point in scrap to a contour, cut again on the way out, is recognized.";

    /// <summary>
    /// Remove Imported Lead-ins' confirmation: what was found on which drawings, at most
    /// <paramref name="maxDrawings"/> of them by name, and what removing it does.
    /// </summary>
    public static string RemoveImportedLeadInsQuestion(ImportedLeadInSummary found, int maxDrawings = 12)
    {
        ArgumentNullException.ThrowIfNull(found);
        var count = found.Drawings.Count;
        var lines = found.Drawings.Take(maxDrawings).Select(drawing => drawing.Describe()).ToList();
        if (count > maxDrawings)
            lines.Add($"... and {count - maxDrawings} more.");
        return $"Lead-ins drawn as cut geometry were found on {count} drawing{(count == 1 ? "" : "s")}:\n\n"
            + string.Join("\n", lines)
            + "\n\nRemove them? The parts stay where they are. Lead-ins already applied to those parts are "
            + "removed too, so plan cutting again afterward.";
    }

    /// <summary>
    /// Nest &gt; Remove Imported Lead-ins, as one "Remove Imported Lead-Ins" step: every lead-in
    /// drawn as cut geometry leaves the nest's drawings and the parts placed from them (see
    /// <see cref="ImportedLeadIns"/>). A nest with none records nothing.
    /// </summary>
    /// <returns>What was removed; nothing when the step is refused (a read-only nest).</returns>
    public static ImportedLeadInSummary RemoveImportedLeadIns(Nest nest, Func<string, ChangeScope> beginChange)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(beginChange);
        using var change = beginChange(RemoveImportedLeadInsLabel);
        // Marked before anything changes, so a failure partway rolls the nest back.
        var removed = ImportedLeadIns.Find(nest);
        if (removed.Any)
        {
            change.MarkChanged();
            removed = ImportedLeadIns.Remove(nest);
        }

        change.Complete();
        // A refused step is rolled back, so nothing was removed.
        return change.IsRefused ? new ImportedLeadInSummary([]) : removed;
    }
}
