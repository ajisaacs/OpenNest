using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Clamps;
using OpenNest.Collections;
using OpenNest.CommonLines;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Support;

namespace OpenNest
{
    public partial class Plate
    {
        private int quadrant;

        public event EventHandler<ItemAddedEventArgs<Part>> PartAdded
        {
            add { Parts.ItemAdded += value; }
            remove { Parts.ItemAdded -= value; }
        }

        public event EventHandler<ItemRemovedEventArgs<Part>> PartRemoved
        {
            add { Parts.ItemRemoved += value; }
            remove { Parts.ItemRemoved -= value; }
        }

        public event EventHandler<ItemChangedEventArgs<Part>> PartChanged
        {
            add { Parts.ItemChanged += value; }
            remove { Parts.ItemChanged -= value; }
        }

        /// <summary>
        /// Raised once after the part order changes without adding or removing parts, including
        /// a committed cutting plan that also installed planned programs. Refresh order- and
        /// program-derived views; quantity accounting is unchanged.
        /// </summary>
        public event EventHandler PartsReordered
        {
            add { Parts.ItemsReordered += value; }
            remove { Parts.ItemsReordered -= value; }
        }

        public Plate()
            : this(60, 120) { }

        public Plate(double width, double length)
            : this(new Size(width, length)) { }

        public Plate(Size size)
        {
            EdgeSpacing = new Spacing();
            Size = size;
            Parts = new ObservableList<Part>();
            Parts.ItemAdded += Parts_PartAdded;
            Parts.ItemRemoved += Parts_PartRemoved;
            CutOffs = new ObservableList<CutOff>();
            CommonLines = new ObservableList<CommonLineGroup>();
            CommonLines.ItemAdded += CommonLines_ItemAdded;
            ClampZones = new ObservableList<ClampZone>();
            ClampZones.ItemAdded += (_, _) => OnClampZonesChanged();
            ClampZones.ItemRemoved += (_, _) => OnClampZonesChanged();
            ClampZones.ItemChanged += (_, _) => OnClampZonesChanged();
            Quadrant = 1;
        }

        private void Parts_PartAdded(object sender, ItemAddedEventArgs<Part> e)
        {
            if (e.Item.IsProduced)
                e.Item.BaseDrawing.Quantity.Nested += Quantity;
        }

        private void Parts_PartRemoved(object sender, ItemRemovedEventArgs<Part> e)
        {
            if (e.Item.IsProduced)
                e.Item.BaseDrawing.Quantity.Nested -= Quantity;
            // A removed part leaves its common-line group; a group left with one part is gone.
            for (var i = CommonLines.Count - 1; i >= 0; i--)
                if (CommonLines[i].Remove(e.Item) && CommonLines[i].Members.Count < 2)
                    CommonLines.RemoveAt(i);
        }

        /// <summary>
        /// The parts the machine cuts, in cut order: every part but the display-only ones
        /// (cut-offs included). Plan Cutting, posts and cut time read only these.
        /// </summary>
        public IEnumerable<Part> CutParts => Parts.Where(part => !part.DisplayOnly);

        /// <summary>
        /// Makes <paramref name="part"/>, a part on this plate, display only or cut again, and
        /// moves its count in or out of its drawing's nested quantity. The only way to toggle the
        /// flag of a part on a plate, so nothing is counted twice.
        /// </summary>
        public void SetDisplayOnly(Part part, bool displayOnly)
        {
            ArgumentNullException.ThrowIfNull(part);
            if (!Parts.Contains(part))
                throw new ArgumentException("The part is not on this plate.", nameof(part));
            if (part.DisplayOnly == displayOnly)
                return;
            var wasProduced = part.IsProduced;
            part.DisplayOnly = displayOnly;
            if (wasProduced != part.IsProduced)
                part.BaseDrawing.Quantity.Nested += part.IsProduced ? Quantity : -Quantity;
        }

        /// <summary>
        /// The spacing between parts.
        /// </summary>
        public double PartSpacing { get; set; }

        /// <summary>
        /// The spacing along the edges of the plate.
        /// </summary>
        public Spacing EdgeSpacing;

        /// <summary>
        /// The size of the plate. A plate following a <see cref="ClampRail"/> re-resolves
        /// its clamp zones for the new size.
        /// </summary>
        public Size Size
        {
            get { return size; }
            set
            {
                // A turned sheet is the same sheet; any other size is no longer the coded item.
                if (stockItemCodes.Count > 0 && !SameSheet(size, value))
                    stockItemCodes = Array.Empty<string>();
                // An outline is a particular sheet; any other size is a rectangle again.
                if (outline != null && (outline.Size.Width != value.Width || outline.Size.Length != value.Length))
                    outline = null;
                size = value;
                ResolveClampRail();
            }
        }

        private Size size;

        /// <summary>
        /// The sheet's material when it is not a rectangle (see <see cref="SheetOutline"/>), in
        /// plate coordinates; null for a rectangular sheet. Setting one makes <see cref="Size"/> its
        /// bounding box, and setting any other size drops it. Only the Irregular whole-job engine
        /// nests on an outlined sheet; cut-offs are trimmed to it, automatic cut-offs refuse it, and
        /// <see cref="Area"/> is its material area.
        /// </summary>
        public SheetOutline Outline
        {
            get { return outline; }
            set
            {
                outline = value;
                if (value != null)
                    Size = value.Size;
            }
        }

        private SheetOutline outline;

        private static bool SameSheet(Size a, Size b) =>
            a.Width == b.Width && a.Length == b.Length || a.Width == b.Length && a.Length == b.Width;

        /// <summary>
        /// The inventory item each physical sheet of this plate is cut from: entry i names sheet
        /// i of <see cref="Quantity"/>, and sheets past the end are uncoded. Empty when no sheet
        /// is coded. A resize (other than turning the sheet) clears it, lowering
        /// <see cref="Quantity"/> truncates it, and raising it leaves the extra sheets uncoded.
        /// Display and hand-off data only: quantity accounting never reads it.
        /// </summary>
        public IReadOnlyList<string> StockItemCodes
        {
            get { return stockItemCodes; }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (value.Any(string.IsNullOrWhiteSpace))
                    throw new ArgumentException("Stock item codes must not be blank.", nameof(value));
                stockItemCodes = value.Take(System.Math.Max(quantity, 0)).ToArray();
            }
        }

        private IReadOnlyList<string> stockItemCodes = Array.Empty<string>();

        /// <summary>
        /// What one sheet of this plate costs (money, zero for a customer-supplied sheet), or null
        /// to price it from the nest's default sheet cost or its weight (see docs/nest-estimates.md).
        /// Kept as entered when the plate is resized or copied. Saved with the nest.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The cost is negative or not finite.</exception>
        public double? Cost
        {
            get { return cost; }
            set
            {
                if (value is { } amount && !(double.IsFinite(amount) && amount >= 0))
                    throw new ArgumentOutOfRangeException(nameof(value), amount, "A sheet cost must be zero or more.");
                cost = value;
            }
        }

        private double? cost;

        /// <summary>
        /// Whether the whole sheet's cost goes to the plate's parts with no remnant credit (a
        /// custom-ordered oversize sheet or a grade the shop does not stock, whose drop is not
        /// reusable stock); null decides automatically from the shop's stocked sizes and grades.
        /// Saved with the nest.
        /// </summary>
        public bool? ChargeFullSheet { get; set; }

        public CNC.CuttingStrategy.CuttingParameters CuttingParameters { get; set; }

        /// <summary>
        /// What Plan Cutting's Apply last left on this plate: the layout it planned and whether
        /// the plan was verified; null when no plan was applied. Compare it with the plate
        /// (<see cref="CNC.CuttingPlanning.CuttingPlanStamp.Matches"/>) to tell whether the plan is
        /// out of date. Saved with the nest.
        /// </summary>
        public CNC.CuttingPlanning.CuttingPlanStamp CuttingPlan { get; set; }

        /// <summary>
        /// The layout fingerprint (<see cref="CNC.CuttingPlanning.CuttingPlanStamp.FingerprintOf"/>)
        /// this plate had when the desktop last posted it; null when it was never posted. The plate
        /// counts as posted only while its layout still matches. Saved with the nest; a layout copy
        /// is not posted.
        /// </summary>
        public string PostedLayout { get; set; }

        /// <summary>True when the plate was posted and its layout has not changed since.</summary>
        public bool IsPosted =>
            PostedLayout is { } posted
            && string.Equals(posted, CNC.CuttingPlanning.CuttingPlanStamp.PostedFingerprintOf(this), StringComparison.Ordinal);

        /// <summary>
        /// Material grain direction in radians. 0 = horizontal.
        /// </summary>
        public double GrainAngle { get; set; }

        /// <summary>
        /// Grain marks placed by hand (see docs/grain-marks.md), each the center of a mark in plate
        /// coordinates, for material the drop marks do not cover, such as a large cutout kept as a
        /// remnant. Each is etched along <see cref="GrainAngle"/> wherever it was placed, before
        /// anything is cut, whether or not the plate's settings ask for drop marks. Moves and turns
        /// with the plate's contents. Saved with the nest.
        /// </summary>
        public List<Vector> GrainMarkSpots { get; } = new();

        /// <summary>
        /// True when the plate holds no parts and no grain marks placed by hand: Auto Nest may lay a
        /// fresh layout on it, and the nest may keep it as its trailing empty sheet. A placed mark
        /// stands for material someone means to keep, so nothing is nested over it.
        /// </summary>
        public bool IsBlank => Parts.Count == 0 && GrainMarkSpots.Count == 0;

        /// <summary>
        /// The parts that the plate contains.
        /// </summary>
        public ObservableList<Part> Parts { get; set; }

        /// <summary>
        /// The machine support bed this sheet rests on (its nest's, see
        /// <see cref="Nest.SetSupportBed"/>), or null for none. Display, analysis and support
        /// tabs only: never material, spacing or a keep-out.
        /// </summary>
        public SupportBed SupportBed { get; set; }

        /// <summary>
        /// A new, unowned plate with this plate's sheet and layout: size, outline, spacing,
        /// quadrant, grain and hand-placed grain marks, clamps, support bed, sheet cost and charge-full-sheet choice, parts
        /// (programs and lead-in state included),
        /// common-line groups and cut-off definitions, regenerated in their places in the
        /// sequence. It is one sheet (<see cref="Quantity"/> 1) with no stock item codes, since
        /// those name particular physical sheets. Adding the parts counts them as nested at once,
        /// as every plate does, so callers add the copy to a nest.
        /// <see cref="CuttingParameters"/> is shared; callers that need an independent copy
        /// replace it.
        /// </summary>
        public Plate CopyLayout()
        {
            var copy = new Plate(Size)
            {
                Quantity = 1,
                Quadrant = Quadrant,
                PartSpacing = PartSpacing,
                EdgeSpacing = EdgeSpacing,
                GrainAngle = GrainAngle,
                CuttingParameters = CuttingParameters,
                SupportBed = SupportBed,
                Units = Units,
                CutCommonLinesTwice = CutCommonLinesTwice,
                CuttingPlan = CuttingPlan,
                Cost = Cost,
                ChargeFullSheet = ChargeFullSheet,
            };
            copy.Outline = Outline;
            copy.GrainMarkSpots.AddRange(GrainMarkSpots);

            if (ClampRail != null)
                copy.SetClampRail(ClampRail, RemovedClamps);
            else
                foreach (var zone in ClampZones)
                    copy.ClampZones.Add(new ClampZone(zone.Id, zone.Bounds));

            var copies = new Dictionary<Part, Part>();
            foreach (var part in Parts.Where(p => !p.BaseDrawing.IsCutOff))
            {
                var clone = (Part)part.Clone();
                copy.Parts.Add(clone);
                copies[part] = clone;
            }

            foreach (var group in CommonLines)
            {
                var members = group.Members.Where(copies.ContainsKey).Select(member => copies[member]).ToList();
                if (members.Count >= 2)
                    copy.CommonLines.Add(new CommonLineGroup(members, group.Kerf));
            }

            if (CutOffs.Count == 0)
                return copy;

            // Cut-off segments keep their places among the parts, as a save and reload does.
            var places = new Dictionary<CutOff, IReadOnlyList<int>>();
            foreach (var cutoff in CutOffs)
            {
                var duplicate = new CutOff(cutoff.Position, cutoff.Axis)
                {
                    StartLimit = cutoff.StartLimit,
                    EndLimit = cutoff.EndLimit,
                    HeadLockOvercut = cutoff.HeadLockOvercut,
                    FarEdgeFirst = cutoff.FarEdgeFirst,
                    SafetyRaises = cutoff.SafetyRaises,
                    Gaps = cutoff.Gaps,
                };
                copy.CutOffs.Add(duplicate);

                var segments = CutOffSegments.Of(this, cutoff)
                    .Select(segment => Parts.IndexOf(segment.Part))
                    .Where(index => index >= 0)
                    .ToArray();
                if (segments.Length > 0)
                    places[duplicate] = segments;
            }

            copy.RegenerateCutOffs(CutOffSettings ?? new CutOffSettings(), places, null);
            return copy;
        }

        /// <summary>
        /// The number of times to cut the plate. Lowering it drops the
        /// <see cref="StockItemCodes"/> of the sheets no longer cut.
        /// </summary>
        public int Quantity
        {
            get { return quantity; }
            set
            {
                quantity = value;
                if (stockItemCodes.Count > System.Math.Max(value, 0))
                    stockItemCodes = stockItemCodes.Take(System.Math.Max(value, 0)).ToArray();
            }
        }

        private int quantity;

        /// <summary>
        /// The quadrant the plate is located in.
        /// 1 = TopRight
        /// 2 = TopLeft
        /// 3 = BottomLeft
        /// 4 = BottomRight
        /// </summary>
        public int Quadrant
        {
            get { return quadrant; }
            set
            {
                quadrant = value <= 4 && value > 0 ? value : 1;
                ResolveClampRail();
            }
        }
    }
}
