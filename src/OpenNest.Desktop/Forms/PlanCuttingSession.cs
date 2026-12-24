using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CNC.Thermal;
using OpenNest.Desktop;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.IO;
using OpenNest.Undo;

namespace OpenNest.Forms;

/// <summary>
/// What a Plan Cutting session needs from the window that shows it: the plate on screen,
/// putting a plate on screen, the nest's undo history and the UI thread.
/// </summary>
public interface IPlanCuttingHost
{
    /// <summary>The plate the view shows now.</summary>
    Plate ShownPlate { get; }

    /// <summary>Shows <paramref name="plate"/>; false when it is no longer in the nest.</summary>
    bool ShowPlate(Plate plate);

    /// <summary>Opens one undoable edit of the nest.</summary>
    ChangeScope BeginChange(string label);

    /// <summary>Runs <paramref name="action"/> later on the UI thread.</summary>
    void Post(Action action);

    /// <summary>
    /// Saves cutting settings edited for the nest: on its machine's thickness when it has one,
    /// otherwise as this PC's (see <c>MachineSettingsSource.SaveCuttingParameters</c>).
    /// </summary>
    void SaveCuttingParameters(CuttingParameters parameters);

    /// <summary>The nest's plates, in order.</summary>
    IReadOnlyList<Plate> NestPlates { get; }

    /// <summary>
    /// Remembers the scope chosen in the panel (WinForms' <c>CuttingPlanAllPlates</c>). Only the
    /// WinForms toolbar's Plan Cutting reads it back; the menus keep their own scope.
    /// </summary>
    void RememberScope(bool allPlates);
}

/// <summary>
/// Plan Cutting for the plate on screen, toolkit-neutral (the WinForms cutting inspection
/// panel's planning): plans on a worker through <see cref="CuttingProposalInspection"/>, shows
/// the headline, the plate line and the issues, previews the proposal while it still matches
/// the plate, and applies it as one "Plan Cutting" undo step. Planning inputs stay live while a
/// plan runs: changing one cancels the run and starts a fresh one once the cancellation lands.
/// Closing never leaves the plates changed by an unapplied plan, and waits for a running worker.
/// Every member runs on the UI thread.
/// </summary>
public sealed class PlanCuttingSession
{
    public const string Title = "Cutting Inspection — Plan / Validate";
    public const string ChangeLabel = "Plan Cutting";
    public const string NoPreview = "No current preview.";
    public const string PlateChangedMessage =
        "The plate changed. Replan to continue; nothing was applied.";

    public const string CurrentPlateScope = "Current plate only";

    /// <summary>The scope list's index of the current plate choice.</summary>
    public const int CurrentPlateScopeIndex = 0;

    /// <summary>The scope list's index of the all plates choice.</summary>
    public const int AllPlatesScopeIndex = 1;

    /// <summary>The remembered scope's setting name, shared with WinForms.</summary>
    public const string AllPlatesSetting = "CuttingPlanAllPlates";

    private readonly IPlanCuttingHost host;
    // The plate on screen when the panel opened: the current plate when it leaves the nest,
    // and the plate closing puts back on screen.
    private readonly Plate openedPlate;
    // The plates planned, in nest order.
    private Plate[] plates;
    // Each planned plate's one-based number in the nest.
    private int[] plateNumbers;
    // The index, in plates, of the plate shown with its plan.
    private int selectedPlate;
    private bool allPlates;
    // The scope chosen while a run was canceling, applied when it lands.
    private bool? pendingScope;
    // The scope list's texts and whether it shows, counted once per scope change or plan.
    private IReadOnlyList<string> scopeChoices = [];
    private bool showScope;
    private CuttingParameters parameters;
    private readonly Units units;
    private readonly double effort;
    private readonly CutParameters cutTimes;
    private readonly ThermalMaterial thermalMaterial;
    private readonly Stopwatch planningClock = new();
    private CuttingProposalInspection inspection = new();
    private TaskCompletionSource planning;
    private int generation;
    private bool pendingReplan;
    private bool closeRequested;
    private bool invalidated = true;
    private bool keepOrder;
    private bool acceptWarnings;

    /// <param name="plate">The plate on screen: the one the current plate scope plans.</param>
    /// <param name="parameters">
    /// The nest's cutting settings for the plate; never edited (Leads &amp; Tabs replaces them).
    /// </param>
    /// <param name="effort">Tools &gt; Options &gt; Cut planning effort, clamped.</param>
    /// <param name="cutTimes">The feeds a heat-aware order times with; null for defaults.</param>
    /// <param name="thermalMaterial">The sheet's thermal properties; null for the preset.</param>
    /// <param name="allPlates">
    /// Plans every plate with parts (the current plate when none has) rather than only it.
    /// </param>
    public PlanCuttingSession(IPlanCuttingHost host, Plate plate, CuttingParameters parameters,
        Units units, double effort = CuttingPlanBatch.DefaultBudgetMultiplier,
        CutParameters cutTimes = null, ThermalMaterial thermalMaterial = null,
        bool allPlates = false)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        openedPlate = plate ?? throw new ArgumentNullException(nameof(plate));
        SetPlates(allPlates, plate);
        // Read by every run and never edited; each capture plans with its own copy.
        this.parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
        this.units = units;
        this.effort = CuttingPlanBatch.ClampBudgetMultiplier(effort);
        this.cutTimes = cutTimes;
        this.thermalMaterial = thermalMaterial;
    }

    /// <summary>Raised after anything the panel shows changed.</summary>
    public event EventHandler Changed;

    /// <summary>Raised once the session closed: the panel goes and the view is restored.</summary>
    public event EventHandler Closed;

    /// <summary>The planned plate shown with its plan.</summary>
    public Plate Plate => plates[selectedPlate];

    /// <summary>The plate on screen when the panel opened; closing shows it again.</summary>
    public Plate OpenedPlate => openedPlate;

    /// <summary>True when every plate with parts is planned, not only the current one.</summary>
    public bool AllPlates => pendingScope ?? allPlates;

    /// <summary>The scope list's choice: all plates or the current plate.</summary>
    public int ScopeIndex => AllPlates ? AllPlatesScopeIndex : CurrentPlateScopeIndex;

    /// <summary>How many plates are planned.</summary>
    public int PlateCount => plates.Length;

    /// <summary>The index, among the planned plates, of the one shown.</summary>
    public int SelectedPlate => selectedPlate;

    /// <summary>The scope list: the current plate, or every plate with parts (counted).</summary>
    public IReadOnlyList<string> ScopeChoices => scopeChoices;

    /// <summary>
    /// Whether the scope list is shown: only when the two scopes would plan different plates.
    /// </summary>
    public bool ShowScope => showScope;

    /// <summary>Whether ◀ and ▶ are shown: with more than one plate planned.</summary>
    public bool ShowPager => plates.Length > 1;

    /// <summary>Whether ◀ shows an earlier planned plate.</summary>
    public bool CanShowPreviousPlate => CanPage && selectedPlate > 0;

    /// <summary>Whether ▶ shows a later planned plate.</summary>
    public bool CanShowNextPlate => CanPage && selectedPlate < plates.Length - 1;

    // A current plan, not being replaced, to move through.
    private bool CanPage => !IsPlanning && !invalidated && Proposal != null;

    public CuttingPlanTone Tone { get; private set; }

    /// <summary>
    /// The headline; while planning, without the elapsed time (see <see cref="StatusText"/>).
    /// </summary>
    public string Headline { get; private set; } = string.Empty;

    /// <summary>A remedy or hint under the headline; empty for none.</summary>
    public string Detail { get; private set; } = string.Empty;

    /// <summary>The planned plate's line, or <see cref="NoPreview"/>.</summary>
    public string PlateLine { get; private set; } = NoPreview;

    /// <summary>The plan's issues, one per row.</summary>
    public IReadOnlyList<CuttingPlanDiagnosticRow> Issues { get; private set; } = [];

    /// <summary>True from Start or Replan until the worker's result is shown.</summary>
    public bool IsPlanning => inspection.IsRunning;

    /// <summary>True once the session ended; nothing more happens.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>True once Close was asked for; the worker may still be stopping.</summary>
    public bool IsClosing => closeRequested;

    /// <summary>The headline as shown: while planning, with the run's elapsed time.</summary>
    public string StatusText => IsPlanning && !closeRequested && !pendingReplan
        ? $"{Headline} [{CuttingPlanText.FormatElapsed(planningClock.Elapsed)}]"
        : Headline;

    /// <summary>
    /// Completes when the run under way finishes: its result shown, or canceled by a Replan
    /// (which starts a new run with its own task) or a Close.
    /// </summary>
    public Task PlanningTask => planning?.Task ?? Task.CompletedTask;

    public CuttingPlanProposal Proposal => inspection.Proposal;

    /// <summary>The commit of the last Apply, or null.</summary>
    public CuttingCommitResult CommitResult { get; private set; }

    /// <summary>
    /// What went wrong saving the settings after an applied plan, or null. The plan stays
    /// applied; the window says the settings did not refresh, as WinForms.
    /// </summary>
    public Exception PostApplyError { get; private set; }

    /// <summary>The cutting settings the session plans with.</summary>
    public CuttingParameters Parameters => parameters;

    /// <summary>The settings summary beside Leads &amp; Tabs.</summary>
    public string SettingsText => CuttingPlanText.Settings(parameters);

    /// <summary>Whether Leads &amp; Tabs is offered: until the session is closing.</summary>
    public bool CanEditSettings => !IsClosed && !closeRequested;

    /// <summary>
    /// Leads &amp; Tabs' OK with <paramref name="edited"/>: the same settings keep the current
    /// plan. Otherwise they are saved at once through the host (a plate that will not plan must
    /// not lose the edit) and planning restarts with them, canceling a running plan. False when
    /// nothing changed or the session is closing.
    /// </summary>
    public bool EditSettings(CuttingParameters edited)
    {
        ArgumentNullException.ThrowIfNull(edited);
        if (!CanEditSettings)
            return false;
        if (SameSettings(edited, parameters))
            return false;
        parameters = edited;
        try
        {
            host.SaveCuttingParameters(parameters);
        }
        finally
        {
            // A failed save is the window's to report; the plan still follows the settings held.
            RaiseChanged();
            Replan();
        }
        return true;
    }

    private static bool SameSettings(CuttingParameters a, CuttingParameters b) =>
        CuttingParametersSerializer.Serialize(a) == CuttingParametersSerializer.Serialize(b);

    /// <summary>
    /// The drawings with small outline gaps that block the plan shown; Fix Drawing is offered
    /// while there are any.
    /// </summary>
    public IReadOnlyList<Drawing> FixableDrawings { get; private set; } = [];

    /// <summary>What Fix Drawing asks before <see cref="FixDrawings"/>.</summary>
    public string FixDrawingsQuestion => OutlineGapText.Question(
        DrawingCommands.PreviewOutlineFix(FixableDrawings, host.NestPlates, units), units);

    /// <summary>
    /// Closes the gaps in <see cref="FixableDrawings"/> as one undo step and replans. Does nothing
    /// while a plan runs, whose worker the change would outdate.
    /// </summary>
    public void FixDrawings()
    {
        if (IsClosed || closeRequested || IsPlanning || FixableDrawings.Count == 0)
            return;
        var drawings = FixableDrawings;
        ClearResult();
        try
        {
            DrawingCommands.FixOutlines(drawings, host.NestPlates, units, host.BeginChange);
        }
        catch (Exception ex)
        {
            SetStatus(CuttingPlanTone.Bad, "The drawing could not be fixed. Nothing changed.", ex.Message);
            RaiseChanged();
            return;
        }
        Replan();
    }

    /// <summary>
    /// "Keep current part order": plans lead-ins and direction without reordering; replans.
    /// </summary>
    public bool KeepOrder
    {
        get => keepOrder;
        set
        {
            if (keepOrder == value)
                return;
            keepOrder = value;
            Replan();
        }
    }

    /// <summary>Shown only for a plan that needs its warnings accepted before Apply.</summary>
    public bool ShowAcceptWarnings => !invalidated && Proposal?.RequiresWarningAcceptance == true;

    /// <summary>"Accept the unverified plan".</summary>
    public bool AcceptWarnings
    {
        get => acceptWarnings;
        set
        {
            if (acceptWarnings == value)
                return;
            acceptWarnings = value;
            RaiseChanged();
        }
    }

    public bool CanApply => !invalidated && !IsPlanning && !closeRequested
        && plates.Any(item => item.Parts.Count > 0)
        && (Proposal?.CanApply == true || Proposal?.CanApplyWithWarnings == true && acceptWarnings);

    /// <summary>
    /// The scope list's choice: replans every plate with parts, or only the current plate. A
    /// running plan is canceled first, so the plates never change under it. The choice is
    /// remembered for the next open.
    /// </summary>
    public void ChangeScope(bool all)
    {
        if (IsClosed || closeRequested || all == AllPlates)
            return;
        host.RememberScope(all);
        if (IsPlanning)
        {
            pendingScope = all;
            if (inspection.CloseRequested)
                return; // Already restarting; the scope is applied when that lands.
            pendingReplan = true;
            ClearResult();
            SetStatus(CuttingPlanTone.Neutral, "Restarting…");
            inspection.RequestClose();
            RaiseChanged();
            return;
        }
        ClearResult();
        SetPlates(all, CurrentPlate());
        StartPlanning();
    }

    /// <summary>The scope list's choice by its index (see <see cref="ScopeIndex"/>).</summary>
    public void ChangeScope(int index) => ChangeScope(index == AllPlatesScopeIndex);

    /// <summary>◀: shows the previous planned plate and its plan.</summary>
    public void ShowPreviousPlate() => ShowPlate(selectedPlate - 1);

    /// <summary>▶: shows the next planned plate and its plan.</summary>
    public void ShowNextPlate() => ShowPlate(selectedPlate + 1);

    /// <summary>Shows planned plate <paramref name="index"/> and its plan.</summary>
    public void ShowPlate(int index)
    {
        if (!CanPage || index < 0 || index >= plates.Length)
            return;
        ShowPlateAt(index);
        RaiseChanged();
    }

    /// <summary>
    /// The proposal to draw in place of the plate, or null. Each call rechecks the live plate
    /// (a fingerprint) and builds the preview on first use, so a changed plate never shows a
    /// stale plan.
    /// </summary>
    public Plate CurrentPreview() =>
        !invalidated && !closeRequested && ReferenceEquals(host.ShownPlate, Plate)
            ? inspection.RefreshPreview(selectedPlate)
            : null;

    /// <summary>
    /// True while the preview still matches the plate on screen; otherwise invalidates the plan
    /// (the view checks it before drawing the preview).
    /// </summary>
    public bool IsPreviewCurrent()
    {
        if (!IsClosed && !invalidated && ReferenceEquals(host.ShownPlate, Plate)
            && inspection.RefreshPreview(selectedPlate) != null)
            return true;
        if (invalidated)
            return false;
        Invalidate();
        SetStatus(CuttingPlanTone.Bad, PlateChangedMessage);
        RaiseChanged();
        return false;
    }

    /// <summary>Starts planning when the panel opens, on the plates it opened with.</summary>
    public void Start()
    {
        if (!IsClosed && !closeRequested && !IsPlanning)
            StartPlanning();
    }

    /// <summary>
    /// Replan: plans again with the current settings, canceling a running plan. The scope is
    /// taken again from the nest as it is now, so a plate removed since is no longer planned.
    /// </summary>
    public void Replan()
    {
        if (IsClosed || closeRequested)
            return;
        if (!IsPlanning)
        {
            SetPlates(allPlates, CurrentPlate());
            StartPlanning();
            return;
        }
        if (inspection.CloseRequested)
            return; // Already restarting; the latest settings are read when that lands.
        pendingReplan = true;
        ClearResult();
        SetStatus(CuttingPlanTone.Neutral, "Restarting…");
        inspection.RequestClose();
        RaiseChanged();
    }

    private void StartPlanning()
    {
        ClearResult();
        try
        {
            // Captured on the UI thread; the worker never reads the live plate or settings.
            var batch = CuttingPlanBatch.Capture(plates, parameters, keepOrder, plateNumbers,
                budgetMultiplier: effort, units: units, cutTimes: cutTimes,
                thermalMaterial: thermalMaterial);
            var run = ++generation;
            var completion =
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            planning = completion;
            planningClock.Restart();
            SetStatus(CuttingPlanTone.Neutral, "Planning…");
            var progress = new PlanningProgress(this, run);
            var work = inspection.BeginPlanning(batch, null, progress);
            work.ContinueWith(task => host.Post(() => FinishPlanning(task, run, completion)),
                TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            SetStatus(CuttingPlanTone.Bad, "Couldn't start planning.", ex.Message);
        }
        RaiseChanged();
    }

    private void FinishPlanning(Task<CuttingPlanProposal> work, int run,
        TaskCompletionSource completion)
    {
        try
        {
            inspection.CompletePlanning(work);
            if (closeRequested)
            {
                FinishClose();
                return;
            }
            if (pendingReplan)
            {
                pendingReplan = false;
                inspection = new CuttingProposalInspection();
                // The restart plans the nest's plates as they are now, in the chosen scope.
                SetPlates(pendingScope ?? allPlates, CurrentPlate());
                pendingScope = null;
                StartPlanning();
                return;
            }
            if (work.IsFaulted)
                SetStatus(CuttingPlanTone.Bad, "Planning failed. Replan to try again.",
                    work.Exception.GetBaseException().Message);
            else if (work.IsCanceled)
                SetStatus(CuttingPlanTone.Neutral, "Planning canceled. Nothing changed.");
            else
                ShowProposal();
        }
        catch (Exception ex)
        {
            Invalidate();
            SetStatus(CuttingPlanTone.Bad,
                "Couldn't show the plan. Nothing can be applied until you replan.", ex.Message);
        }
        finally
        {
            completion.TrySetResult();
            // A closed session says nothing more.
            if (!IsClosed)
                RaiseChanged();
        }
    }

    private void ShowProposal()
    {
        invalidated = false;
        Issues = Proposal.DiagnosticRows();
        FixableDrawings = CuttingPlanText.FixableDrawings(Proposal, units);
        var (tone, text, detail) = CuttingPlanText.Headline(Proposal, plates.Length, Issues.Count);
        SetStatus(tone, text, detail);
        ShowPlateAt(selectedPlate);
    }

    // As WinForms: the plate is put on screen to show its plan, and its line describes it. The
    // plate becomes the selected one only once it is on screen.
    private void ShowPlateAt(int index)
    {
        var shown = plates[index];
        if (!ReferenceEquals(host.ShownPlate, shown) && !host.ShowPlate(shown))
        {
            ClearResult();
            SetStatus(CuttingPlanTone.Bad,
                "The selected plate changed after planning. Replan to continue.");
            return;
        }
        if (!ReferenceEquals(host.ShownPlate, shown))
        {
            ClearResult();
            SetStatus(CuttingPlanTone.Bad,
                "The selected plate is no longer current. Replan to continue.");
            return;
        }
        selectedPlate = index;
        CountScopePlates(shown);
        if (shown.Parts.Count == 0)
        {
            PlateLine = "New plate (empty)";
            return;
        }
        var planned = Proposal.Plates[index];
        PlateLine = CuttingPlanText.DescribePlate(planned, PlateName(index), units);
        Detail = CuttingPlanText.Remedy(planned, units)
            ?? (Issues.Count > 0 ? CuttingPlanText.SelectIssueHint : string.Empty);
        // Blocked or stale: the live plate stays on screen, numbered in its current order.
        if (CurrentPreview() == null && planned.CanApplyWithWarnings)
            PlateLine += " No current preview: the plate changed since planning.";
    }

    private string PlateName(int index) => plates.Length > 1
        ? $"Plate {plateNumbers[index]} ({index + 1} of {plates.Length})"
        : $"Plate {plateNumbers[index]}";

    // Scopes the session to the current plate or to every plate with parts. The panel opens on
    // the plate it was given; a later scope change starts from the plate on screen.
    private void SetPlates(bool all, Plate current)
    {
        allPlates = all;
        var nestPlates = host.NestPlates;
        plates = ScopePlates(all, current);
        plateNumbers = plates.Select(item => IndexByReference(nestPlates, item) + 1).ToArray();
        selectedPlate = System.Math.Max(0, Array.IndexOf(plates, current));
        CountScopePlates(current);
    }

    // The scope list's texts and visibility, counted once per scope change or plate shown
    // rather than on every redraw of the panel.
    private void CountScopePlates(Plate current)
    {
        var everyPlate = ScopePlates(true, current);
        scopeChoices = [CurrentPlateScope, $"All plates ({everyPlate.Length})"];
        showScope = allPlates || everyPlate is not [var only] || !ReferenceEquals(only, current);
    }

    // Every plate with parts, or only the current plate; the current one when none has parts.
    private Plate[] ScopePlates(bool all, Plate current)
    {
        Plate[] scoped = all
            ? host.NestPlates.Where(item => item.Parts.Count > 0).ToArray()
            : [current];
        return scoped.Length == 0 ? [current] : scoped;
    }

    // The plate on screen while it is in the nest, otherwise the one the panel opened on.
    private Plate CurrentPlate() =>
        host.ShownPlate != null && IndexByReference(host.NestPlates, host.ShownPlate) >= 0
            ? host.ShownPlate
            : openedPlate;

    private static int IndexByReference(IReadOnlyList<Plate> list, Plate plate)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], plate))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Apply: installs the plan as one "Plan Cutting" step (stamping the plate) and closes. A
    /// refused commit changes nothing and says why; one that throws is rolled back by the
    /// history, which swaps in a restored nest, so the panel asks to be closed and opened again.
    /// </summary>
    public CuttingCommitResult Apply()
    {
        if (!CanApply)
            return null;
        try
        {
            CommitResult = Commit();
        }
        catch (Exception ex)
        {
            ClearResult();
            SetStatus(CuttingPlanTone.Bad,
                "Couldn't apply the plan. Close Plan Cutting and open it again.", ex.Message);
            RaiseChanged();
            return null;
        }
        if (CommitResult.Status == CuttingCommitStatus.Applied)
        {
            // As WinForms: an applied plan saves the settings it was planned with.
            try
            {
                host.SaveCuttingParameters(parameters);
            }
            catch (Exception ex)
            {
                PostApplyError = ex;
            }
            finally
            {
                RequestClose(); // The commit already succeeded; never strand the inspection lock.
            }
            return CommitResult;
        }
        ClearResult();
        SetStatus(CuttingPlanTone.Bad, "Nothing applied. Replan to continue.",
            CommitResult.Message ?? CommitResult.Status.ToString());
        RaiseChanged();
        return CommitResult;
    }

    // Apply rechecks every captured plate against the live one itself. A refused commit changed
    // nothing, so its scope records nothing; a throw leaves the scope marked changed but not
    // completed, so the history puts the nest back as it was.
    private CuttingCommitResult Commit()
    {
        using var change = host.BeginChange(ChangeLabel);
        CuttingCommitResult result;
        try
        {
            result = Proposal.Apply(acceptWarnings);
        }
        catch
        {
            change.MarkChanged();
            throw;
        }
        if (result.Status == CuttingCommitStatus.Applied)
            change.MarkChanged();
        change.Complete();
        return result;
    }

    /// <summary>
    /// Close (×, Esc or Close): drops the preview and ends the session, at once or as soon as a
    /// running worker stops. Nothing is applied.
    /// </summary>
    public void RequestClose()
    {
        if (IsClosed || closeRequested)
            return;
        closeRequested = true;
        pendingReplan = false;
        pendingScope = null;
        ClearResult();
        SetStatus(CuttingPlanTone.Neutral, "Closing… the preview was not applied.");
        var idle = inspection.RequestClose();
        RaiseChanged();
        if (idle)
            FinishClose();
    }

    private void FinishClose()
    {
        if (IsClosed)
            return;
        IsClosed = true;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Invalidate()
    {
        invalidated = true;
        acceptWarnings = false;
        PlateLine = NoPreview;
    }

    private void ClearResult()
    {
        Invalidate();
        Issues = [];
        FixableDrawings = [];
        SetStatus(CuttingPlanTone.Neutral, string.Empty);
    }

    private void SetStatus(CuttingPlanTone tone, string text, string detail = null)
    {
        Tone = tone;
        Headline = text ?? string.Empty;
        Detail = detail ?? string.Empty;
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    // Reports reach the UI thread through the host; a report from an old run is dropped.
    private sealed class PlanningProgress(PlanCuttingSession session, int run)
        : IProgress<CuttingPlanProgress>
    {
        public void Report(CuttingPlanProgress value) => session.host.Post(() =>
        {
            if (session.IsClosed || session.closeRequested || session.inspection.CloseRequested
                || !session.inspection.IsRunning || session.generation != run)
                return;
            session.SetStatus(CuttingPlanTone.Neutral,
                CuttingPlanText.Planning(value, session.plates.Length));
            session.RaiseChanged();
        });
    }
}
