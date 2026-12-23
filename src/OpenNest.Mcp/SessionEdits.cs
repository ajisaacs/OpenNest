using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Undo;

namespace OpenNest.Mcp
{
    /// <summary>What every tool that edits a plate's layout shares: when it refuses, the cut-off settings and what follows an edit.</summary>
    internal static class SessionEdits
    {
        /// <summary>
        /// The refusal for a nest that Has Been Cut, which no tool here edits (docs/cut-nests.md);
        /// null for any other status.
        /// </summary>
        public static string ReadOnlyRefusal(NestSession session) =>
            NestStatuses.IsReadOnly(session.Nest.Status)
                ? "Error: this nest Has Been Cut, so it is read-only. Change its status first: in the desktop's Nest > Edit, "
                    + "or for a saved nest with update_server_nest, then load_nest it again. Nothing changed."
                : null;

        /// <summary>A scope for the desktops' shared edits: the session keeps no undo history.</summary>
        public static ChangeScope NoHistory(string label) => ChangeScope.Detached();

        /// <summary>
        /// The settings new cut-offs get, as a desktop view of the nest has them: the head lock
        /// last chosen on this PC, then the machine's for the nest's material and thickness.
        /// </summary>
        public static CutOffSettings NewCutOffSettings(Nest nest, MachineSettingsSource machines)
        {
            var settings = new CutOffSettings();
            SavedCutOffHeadLock.Read(UserSettingsFile.Read(UserSettingsFile.DefaultPath)).ApplyTo(settings, nest.Units);
            if (nest.Machine != null && machines?.FindSavedMachine(nest.Machine) is { } machine)
                MachineCuttingDefaults.ApplyTo(settings, machine, nest);
            return settings;
        }

        /// <summary>
        /// Cuts the plate's cut-offs around its parts again after an edit, with the settings they
        /// were last cut with.
        /// </summary>
        public static void RebuildCutOffs(Plate plate)
        {
            if (plate.CutOffs.Count > 0)
                plate.RegenerateCutOffs(plate.CutOffSettings ?? new CutOffSettings());
        }

        /// <summary>
        /// Drops the pending cutting plan when it plans one of the edited <paramref name="plates"/>
        /// and frees the sheets a now empty plate's repeated layout stood for. Returns the line that
        /// says a plan was dropped, or an empty string.
        /// </summary>
        public static string Finish(NestSession session, IReadOnlyCollection<Plate> plates)
        {
            foreach (var plate in plates.Where(plate => !HoldsParts(plate)))
                session.ReleaseStockCopies(plate);
            return session.CuttingProposal?.Plates.Any(planned => plates.Contains(planned.Plate)) == true
                ? DropCuttingProposal(session)
                : "";
        }

        /// <summary>Whether the plate holds any part; the pieces of its cut-offs are none.</summary>
        public static bool HoldsParts(Plate plate) => plate.Parts.Any(part => !part.BaseDrawing.IsCutOff);

        /// <summary>
        /// Adds a fill's <paramref name="parts"/> to <paramref name="plate"/> and trims its cut-offs
        /// around them. Returns what <see cref="Finish"/> does; nothing changes without parts.
        /// </summary>
        public static string AddParts(NestSession session, Plate plate, IReadOnlyCollection<Part> parts)
        {
            if (parts.Count == 0)
                return "";
            plate.Parts.AddRange(parts);
            RebuildCutOffs(plate);
            return Finish(session, new[] { plate });
        }

        /// <summary>
        /// What follows a change of the nest's machine, material, thickness or process: the pending
        /// cutting plan is dropped, and the plates planned for the old one are named. Returns those
        /// lines, or an empty string.
        /// </summary>
        public static string AfterJobChange(NestSession session)
        {
            var planned = session.Nest.Plates.Select((plate, index) => (plate, index))
                .Where(entry => entry.plate.CuttingPlan != null)
                .Select(entry => entry.index)
                .ToList();
            return DropCuttingProposal(session) + (planned.Count == 0 ? "" :
                $"Warning: plate(s) {string.Join(", ", planned)} have an applied cutting plan made for the old machine, "
                + $"material, thickness or process. Plan them again with plan_cutting before posting.{Environment.NewLine}");
        }

        /// <summary>Drops the pending cutting plan, if any, and returns the line that says so.</summary>
        public static string DropCuttingProposal(NestSession session)
        {
            if (session.CuttingProposal == null)
                return "";
            session.CuttingProposal = null;
            return $"Dropped the pending cutting plan; call plan_cutting again.{Environment.NewLine}";
        }
    }
}
