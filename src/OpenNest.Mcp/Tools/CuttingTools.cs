using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using ModelContextProtocol.Server;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Desktop;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.IO;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Cut planning in two steps, like the desktop panel: plan_cutting reports a proposal and
    /// changes nothing; apply_cutting_plan installs that exact proposal, all plates or none.
    /// </summary>
    [McpServerToolType]
    public class CuttingTools
    {
        private readonly NestSession _session;
        private readonly MachineSettingsSource _machines;

        /// <param name="machines">Where the machine's cutting settings come from; null plans without them.</param>
        public CuttingTools(NestSession session, MachineSettingsSource machines = null)
        {
            _session = session;
            _machines = machines;
        }

        [McpServerTool(Name = "plan_cutting", Title = "Plan Cutting", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description(
            "Plan cutting for one plate or every occupied plate: whole-part order, contour order, entries and "
                + "lead-ins regenerated from confirmed cutting settings. Locked parts keep their programs. Nothing "
                + "changes until apply_cutting_plan. Settings come from cuttingParametersPath, else the plates' "
                + "own saved settings when they agree and were not recorded for another machine, material, thickness or process kerf, else the nest's machine for its material and thickness (see "
                + "update_nest); without any of them it is refused. The first line names the source. Part numbers in the report are "
                + "1-based positions in the plate's part list."
        )]
        public string PlanCutting(
            [Description("Index of the plate to plan, or -1 for every occupied plate")] int plateIndex = -1,
            [Description("Keep the current whole-part order (contour order and entries are still planned)")]
                bool keepPartOrder = false,
            [Description("Absolute path to a cutting settings JSON file (the desktop's cutting settings format); omit to use saved settings")]
                string cuttingParametersPath = null,
            [Description("Which saved settings: auto (default: the plates' own when they agree and are for this job, else the machine's), machine (the machine's, even on planned plates) or plate (only the plates' own, even from another job, with a warning). Not with cuttingParametersPath")]
                string settings = "auto",
            CancellationToken cancellationToken = default
        ) => OfflineNotice.AddTo(Plan(plateIndex, keepPartOrder, cuttingParametersPath, settings, cancellationToken), _machines);

        private string Plan(int plateIndex, bool keepPartOrder, string cuttingParametersPath, string settings,
            CancellationToken cancellationToken)
        {
            // A new attempt replaces the previous proposal, whatever its outcome.
            _session.CuttingProposal = null;

            var all = _session.AllPlates();
            IEnumerable<Plate> candidates;
            if (plateIndex == -1)
                // A plate cleared down to its cut-offs is not occupied, but can be planned by its index.
                candidates = all.Where(SessionEdits.HoldsParts);
            else
            {
                if (!_session.TryGetPlate(plateIndex, out var plate, out var plateError))
                    return plateError;
                candidates = new[] { plate };
            }

            var scope = candidates.Where(p => p.Parts.Count > 0).ToArray();
            if (scope.Length == 0)
                return plateIndex == -1
                    ? "Error: no occupied plates to plan cutting for"
                    : $"Error: plate {plateIndex} has no parts to plan cutting for";

            if (!TryFindSettings(scope, cuttingParametersPath, settings, out var parameters, out var source, out var error))
                return error;

            var batch = CuttingPlanBatch.Capture(scope, parameters, keepPartOrder,
                scope.Select(p => all.FindIndex(candidate => ReferenceEquals(candidate, p))).ToArray(),
                cancellationToken, units: _session.Nest.Units);
            var proposal = batch.Plan(token: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var sb = new StringBuilder();
            sb.AppendLine($"Cutting settings: {source}");
            foreach (var line in proposal.Describe(UnitsHelper.GetShortString(_session.Nest.Units),
                "Pass cuttingParametersPath settings that select"))
                sb.AppendLine(line);
            sb.AppendLine();
            if (proposal.CanApply)
                sb.AppendLine("Nothing has changed yet. Call apply_cutting_plan to apply this plan.");
            else if (proposal.RequiresWarningAcceptance)
                sb.AppendLine("Nothing has changed yet. Review the warnings; to apply this unverified plan, call "
                    + "apply_cutting_plan with acceptWarnings=true.");
            else
                sb.AppendLine("Nothing can be applied. Resolve the findings and call plan_cutting again.");

            if (proposal.CanApplyWithWarnings)
                _session.CuttingProposal = proposal;
            return sb.ToString();
        }

        [McpServerTool(Name = "apply_cutting_plan", Title = "Apply Cutting Plan", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description(
            "Apply the last plan_cutting proposal to every plate in it, or to none. Refused if any planned plate "
                + "changed since planning; plan again then. Accepting warnings applies only this proposal and is not "
                + "consent to post CNC output."
        )]
        public string ApplyCuttingPlan(
            [Description("Explicitly accept this unverified plan's warnings and apply it anyway")] bool acceptWarnings = false,
            CancellationToken cancellationToken = default
        )
        {
            if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                return readOnly;
            var proposal = _session.CuttingProposal;
            if (proposal == null)
                return "Error: no cutting plan to apply. Call plan_cutting first.";

            var all = _session.AllPlates();
            if (proposal.Plates.Any(planned => !all.Any(p => ReferenceEquals(p, planned.Plate))))
            {
                _session.CuttingProposal = null;
                return "Error: a planned plate is no longer in the session. Call plan_cutting again. Nothing changed.";
            }

            if (!proposal.CanApply && !acceptWarnings)
                return "Error: this plan is unverified. Review its warnings, then call apply_cutting_plan with "
                    + "acceptWarnings=true to apply it. Nothing changed.";

            var commit = proposal.Apply(acceptWarnings, cancellationToken);
            if (commit.Status == CuttingCommitStatus.Canceled)
                return "Apply canceled. Nothing changed.";

            // Applied or refused, a proposal is used at most once.
            _session.CuttingProposal = null;
            if (commit.Status != CuttingCommitStatus.Applied)
                return commit.Status == CuttingCommitStatus.Stale
                    ? "Error: a plate changed since planning. Call plan_cutting again. Nothing changed."
                    : $"Error: cutting plan not applied ({commit.Status}): {commit.Message} Nothing changed.";

            var plates = string.Join(", ", proposal.Plates.Select(p => p.PlateNumber));
            return $"Applied cutting plan to plate(s) {plates}: "
                + $"{proposal.Plates.Sum(p => p.RegeneratedCount)} part program(s) regenerated, "
                + $"{proposal.Plates.Count(p => p.OrderChanged)} plate(s) with a new part order. "
                + "Save with save_nest (a file) or save_server_nest (the nest server) to keep it.";
        }

        /// <summary>
        /// The settings to plan <paramref name="scope"/> with and where they came from; false with
        /// the refusal when none are confirmed.
        /// </summary>
        private bool TryFindSettings(IReadOnlyList<Plate> scope, string path, string choice,
            out CuttingParameters parameters, out string source, out string error)
        {
            parameters = null;
            source = null;
            error = null;
            var wanted = (choice ?? "auto").Trim().ToLowerInvariant();
            if (wanted is not ("auto" or "machine" or "plate"))
                error = $"Error: unknown settings {NestServerText.Quoted(choice)}. Use auto, machine or plate. Nothing changed.";
            else if (path != null && wanted != "auto")
                error = "Error: cuttingParametersPath cannot be combined with settings. Nothing changed.";
            if (error != null)
                return false;

            if (path != null)
            {
                source = path;
                return TryReadSettings(path, out parameters, out error);
            }

            var own = wanted == "machine" ? null : CuttingParametersSerializer.SharedBy(scope);
            var mismatch = own == null ? null : _machines?.CuttingSettingsMismatch(own, _session.Nest);
            if (own != null && (mismatch == null || wanted == "plate"))
            {
                parameters = own;
                source = "saved with the plates"
                    + (mismatch == null ? "" : $"{Environment.NewLine}Warning: {mismatch}. Check that they suit this job.");
                return true;
            }
            if (wanted == "plate")
            {
                error = "Error: no confirmed cutting settings: the plates do not all carry the same saved settings. "
                    + "Use settings=machine or pass cuttingParametersPath. Nothing changed.";
                return false;
            }

            var missing = "no machines are available.";
            if (_machines?.SavedMachineCuttingSettings(_session.Nest, out missing) is { } machine)
            {
                parameters = machine.Parameters;
                source = $"machine {machine.Source}"
                    + (mismatch == null ? "" : $"{Environment.NewLine}Note: the plates' own settings were not used: {mismatch}.")
                    + (machine.NotFromMachine is { } note ? $"{Environment.NewLine}Note: {note}." : "");
                return true;
            }
            var plates = mismatch != null ? $"the plates' own settings were not used: {mismatch}; and "
                : wanted == "auto" ? "the plates do not all carry the same saved settings, and "
                : "";
            error = $"Error: no confirmed cutting settings: {plates}{missing} Set the machine, material and thickness "
                + "with update_nest, or pass cuttingParametersPath. Nothing changed.";
            return false;
        }

        private static bool TryReadSettings(string path, out CuttingParameters parameters, out string error)
        {
            parameters = null;
            error = null;
            try
            {
                parameters = CuttingParametersSerializer.DeserializeExplicit(File.ReadAllText(path));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                or NotSupportedException or ArgumentException)
            {
                error = $"Error: cannot read cutting settings '{path}': {ex.Message}";
                return false;
            }
        }
    }
}
