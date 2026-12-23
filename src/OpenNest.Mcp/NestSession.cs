using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp
{
    /// <summary>
    /// The MCP server's state: one nest, empty until a tool loads one or builds on it. Created
    /// plates and imported or created drawings join that nest, so every tool reads and writes the
    /// same <see cref="Nest"/> a save writes.
    /// </summary>
    public class NestSession
    {
        private Nest nest = new();

        public NestSession()
        {
            ServerSave = new SessionNestSave(nest);
        }

        /// <summary>
        /// The session's nest; never null. Assigning one replaces the whole session: a cutting
        /// proposal, the program the old nest was read from and its place on the nest server go
        /// with the old nest.
        /// </summary>
        public Nest Nest
        {
            get => nest;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                nest = value;
                ServerSave = new SessionNestSave(value);
                CuttingProposal = null;
                ProgramSource = null;
                ReconcileStockReservations();
            }
        }

        /// <summary>
        /// Assigns <see cref="Nest"/> and gives the line an answer says it with: what is no longer in
        /// the session, or nothing when it held no drawings or plates.
        /// </summary>
        internal string Replace(Nest replacement)
        {
            var (drawings, plates) = (nest.Drawings.Count, nest.Plates.Count);
            Nest = replacement;
            return drawings > 0 || plates > 0
                ? $"Replaced the session's previous nest: its {drawings} drawing(s) and {plates} plate(s) are no longer "
                    + $"in the session.{Environment.NewLine}"
                : "";
        }

        /// <summary>
        /// Which nest server record the session's nest is, for save_server_nest: none until
        /// load_nest reads it from the server or a save creates it there.
        /// </summary>
        internal SessionNestSave ServerSave { get; private set; }

        /// <summary>
        /// The program file load_nest rebuilt the session's nest from, and the SHA-256 of what it
        /// read; null when the nest came from anywhere else. compare_programs warns when that file
        /// has changed since.
        /// </summary>
        internal (string Path, string Sha256)? ProgramSource { get; set; }

        // A repeated layout owns its otherwise-empty physical sheet placeholders.
        // Clearing/removing that owner releases only its copies, never another layout's.
        // User-authored plates and pre-existing quantities imply no reservations.
        private readonly Dictionary<Plate, HashSet<Plate>> stockReservations = new(ReferenceEqualityComparer.Instance);

        internal bool IsConsumedStockPlate(Plate plate)
        {
            ReconcileStockReservations();
            return stockReservations.Values.Any(copies => copies.Contains(plate));
        }

        internal void ReserveStockCopies(Plate owner, IEnumerable<Plate> copies)
        {
            var reserved = new HashSet<Plate>(copies, ReferenceEqualityComparer.Instance);
            if (reserved.Count > 0)
                stockReservations[owner] = reserved;
        }

        /// <summary>
        /// Frees the sheets <paramref name="owner"/>'s repeated layout no longer uses once it is cut
        /// fewer times: it keeps one reserved sheet, the first in the nest, for each copy but its own.
        /// </summary>
        internal void TrimStockCopies(Plate owner)
        {
            if (!stockReservations.TryGetValue(owner, out var copies))
                return;
            var kept = Nest.Plates.Where(copies.Contains).Take(System.Math.Max(owner.Quantity - 1, 0)).ToList();
            ReleaseStockCopies(owner);
            ReserveStockCopies(owner, kept);
        }

        internal void ReleaseStockCopies(Plate owner) => stockReservations.Remove(owner);

        private void ReconcileStockReservations()
        {
            if (stockReservations.Count == 0)
                return;

            // The nest's plates are publicly mutable. Reconcile by reference, not index,
            // so removals/replacements cannot retain stale plates or free unrelated stock.
            var live = new HashSet<Plate>(Nest.Plates, ReferenceEqualityComparer.Instance);
            foreach (var (owner, copies) in stockReservations.ToArray())
            {
                if (!live.Contains(owner) || !SessionEdits.HoldsParts(owner))
                {
                    stockReservations.Remove(owner);
                    continue;
                }
                copies.RemoveWhere(copy => !live.Contains(copy));
                if (copies.Count == 0)
                    stockReservations.Remove(owner);
            }
        }

        /// <summary>
        /// Whole-job engine <c>autonest_plate</c> uses when a call does not pass an explicit
        /// <c>engine</c> argument; fill tools default to the Fill strategy instead. Instance state
        /// only — the process-global legacy registry is never read or written.
        /// </summary>
        public string DefaultEngineName { get; set; } = "Default";

        /// <summary>
        /// The last applicable <c>plan_cutting</c> proposal, awaiting <c>apply_cutting_plan</c>.
        /// Apply re-checks every plate against its captured state, so edits since planning make it stale.
        /// </summary>
        internal CuttingPlanProposal CuttingProposal { get; set; }

        public Plate GetPlate(int index) =>
            index >= 0 && index < Nest.Plates.Count ? Nest.Plates[index] : null;

        /// <summary>
        /// The plate at <paramref name="index"/>. False when there is none, with the refusal a tool
        /// answers in <paramref name="error"/>.
        /// </summary>
        public bool TryGetPlate(int index, out Plate plate, out string error)
        {
            plate = GetPlate(index);
            error = plate == null ? $"Error: plate {index} not found" : null;
            return plate != null;
        }

        /// <summary>
        /// <see cref="TryGetPlate"/> for a tool that places parts or takes the plate as stock: it also
        /// refuses an empty entry a repeated layout already consumed.
        /// </summary>
        public bool TryGetUnconsumedPlate(int index, out Plate plate, out string error)
        {
            if (!TryGetPlate(index, out plate, out error))
                return false;
            if (!IsConsumedStockPlate(plate))
                return true;

            plate = null;
            error = "Error: this empty entry was consumed by a repeated layout; select or create an unused stock plate. Nothing committed.";
            return false;
        }

        /// <summary>Remove only a genuinely unused sheet; later plate indices shift down by one.</summary>
        public bool TryDeleteEmptyPlate(int index, out string reason)
        {
            var plate = GetPlate(index);
            if (plate == null)
            {
                reason = $"plate {index} not found";
                return false;
            }

            if (SessionEdits.HoldsParts(plate))
            {
                reason = $"plate {index} is occupied";
                return false;
            }

            if (plate.CutOffs.Count != 0)
            {
                reason = $"plate {index} has cutoff definitions";
                return false;
            }

            Nest.Plates.RemoveAt(index);
            ReconcileStockReservations();
            reason = null;
            return true;
        }

        public Drawing GetDrawing(string name)
        {
            foreach (var d in Nest.Drawings)
            {
                if (d.Name == name)
                    return d;
            }

            return null;
        }

        /// <summary>
        /// The drawing named <paramref name="name"/>. False when there is none, with the refusal a
        /// tool answers in <paramref name="error"/>.
        /// </summary>
        public bool TryGetDrawing(string name, out Drawing drawing, out string error)
        {
            drawing = GetDrawing(name);
            error = drawing == null ? DrawingNotFound(name) : null;
            return drawing != null;
        }

        /// <summary>The refusal for a drawing name the session does not hold.</summary>
        internal static string DrawingNotFound(string name) => $"Error: drawing '{name}' not found";

        /// <summary>
        /// Adds <paramref name="drawing"/> to the nest. A nest identifies its drawings by name
        /// (<see cref="OpenNest.Collections.DrawingCollection"/> keeps one per name), so a drawing whose
        /// name is already in the session is refused and nothing changes.
        /// </summary>
        public bool TryAddDrawing(Drawing drawing)
        {
            ArgumentNullException.ThrowIfNull(drawing);
            return GetDrawing(drawing.Name) == null && Nest.Drawings.Add(drawing);
        }

        public List<Plate> AllPlates()
        {
            ReconcileStockReservations();
            return new List<Plate>(Nest.Plates);
        }

        public List<Drawing> AllDrawings() => new(Nest.Drawings);
    }
}
