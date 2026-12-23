using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Clamps;
using OpenNest.Collections;
using OpenNest.CommonLines;
using OpenNest.Geometry;
using OpenNest.Support;

namespace OpenNest
{
    public class Nest
    {
        public ObservableList<Plate> Plates;
        public DrawingCollection Drawings;

        public Nest()
            : this(string.Empty) { }

        public Nest(string name)
        {
            Name = name;
            Plates = new ObservableList<Plate>();
            Plates.ItemRemoved += Plates_PlateRemoved;
            Plates.ItemAdded += Plates_PlateAdded;
            Drawings = new DrawingCollection();
            PlateDefaults = new PlateSettings();
            Material = new Material();
            Customer = string.Empty;
            Notes = string.Empty;
        }

        private static void Plates_PlateRemoved(object sender, ItemRemovedEventArgs<Plate> e)
        {
            e.Item.Parts.Clear();
        }

        // Every sheet of the nest rests on the same machine bed and is drawn in the nest's units.
        private void Plates_PlateAdded(object sender, ItemAddedEventArgs<Plate> e)
        {
            if (e.Item == null)
                return;
            e.Item.SupportBed = SupportBed;
            e.Item.Units = Units;
        }

        public string Name { get; set; }

        public string Customer { get; set; }

        /// <summary>
        /// The job (or jobs) this nest cuts parts for, such as "1001-88R"; several are separated
        /// by commas ("1001-88R, 1002-02"). Setting it trims each number, drops empty ones and
        /// joins them with ", "; blank when the nest has none.
        /// </summary>
        public string JobNumber
        {
            get { return jobNumber; }
            set { jobNumber = NormalizeJobNumbers(value); }
        }

        private string jobNumber = "";

        /// <summary>
        /// <paramref name="text"/> as <see cref="JobNumber"/> stores it: each comma-separated
        /// number trimmed, empty ones dropped, joined with ", ".
        /// </summary>
        public static string NormalizeJobNumbers(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            var numbers = text.Split(',')
                .Select(n => n.Trim())
                .Where(n => n.Length > 0);
            return string.Join(", ", numbers);
        }

        public string Notes { get; set; }

        public string AssistGas { get; set; } = "";

        public NestStatus Status { get; set; } = NestStatus.Quote;

        public string MadeBy { get; set; } = "";

        /// <summary>
        /// The stock thickness. A different value clears every plate's <see cref="Plate.StockItemCodes"/>
        /// and the <see cref="ThicknessName"/>, which named the old value.
        /// </summary>
        public double Thickness
        {
            get { return thickness; }
            set
            {
                if (value != thickness)
                {
                    ClearStockItemCodes();
                    ThicknessName = "";
                }
                thickness = value;
            }
        }

        private double thickness;

        /// <summary>
        /// The name the shop calls <see cref="Thickness"/>, such as a gauge ("10 ga") or a fraction
        /// ("1/4\""); blank when it has none. Set it after the thickness: a new thickness clears it.
        /// </summary>
        public string ThicknessName
        {
            get { return thicknessName; }
            set { thicknessName = value?.Trim() ?? ""; }
        }

        private string thicknessName = "";

        /// <summary>
        /// The key of the process the nest is cut with, such as a plasma post's amperage or a
        /// laser's cut profile (<see cref="PostProcessChoice.Key"/>); blank for the default. A new material
        /// or thickness keeps it: the post refuses a key it does not have for them, so the
        /// process never changes unseen.
        /// </summary>
        public string CutProcess
        {
            get { return cutProcess; }
            set { cutProcess = value?.Trim() ?? ""; }
        }

        private string cutProcess = "";

        /// <summary>
        /// The stock material. A different name or grade (ignoring case and spacing) clears every
        /// plate's <see cref="Plate.StockItemCodes"/>: the coded items are another material.
        /// </summary>
        public Material Material
        {
            get { return material; }
            set
            {
                if (!SameStock(material, value))
                    ClearStockItemCodes();
                material = value;
            }
        }

        private Material material;

        private static bool SameStock(Material a, Material b) =>
            NameKey(a?.Name) == NameKey(b?.Name) && NameKey(a?.Grade) == NameKey(b?.Grade);

        private static string NameKey(string name) =>
            name == null ? "" : string.Join(' ', name.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

        private void ClearStockItemCodes()
        {
            // Plates is a public field a caller may have replaced.
            if (Plates == null)
                return;
            foreach (var plate in Plates)
                plate.StockItemCodes = Array.Empty<string>();
        }

        /// <summary>
        /// The units of the nest's geometry; every plate follows it (<see cref="Plate.Units"/>).
        /// </summary>
        public Units Units
        {
            get => units;
            set
            {
                units = value;
                // Plates is a public field a caller may have replaced.
                foreach (var plate in Plates ?? Enumerable.Empty<Plate>())
                    if (plate != null)
                        plate.Units = value;
            }
        }

        private Units units;

        /// <summary>The machine this nest is cut on, or null when none is assigned.</summary>
        public NestMachine Machine { get; set; }

        public DateTime DateCreated { get; set; }

        public DateTime DateLastModified { get; set; }

        public PlateSettings PlateDefaults { get; set; }

        public List<PlateOption> PlateOptions { get; set; } = new();

        public double SalvageRate { get; set; } = 0.5;

        /// <summary>
        /// When Auto Nest and the fills may place parts on common lines (only drawings with
        /// <see cref="Drawing.AllowCommonLine"/>). Off unless the nest or the new-nest defaults say so.
        /// </summary>
        public CommonLineUsage CommonLineUsage { get; set; }

        /// <summary>
        /// Whether Auto Nest may turn copies of one part type differently on a sheet when that does
        /// not help the layout (see docs/part-orientation.md). <see cref="PartOrientation.Any"/>
        /// unless the nest or the new-nest defaults say so.
        /// </summary>
        public PartOrientation PartOrientation { get; set; }

        /// <summary>
        /// The smallest side, in model units, of an offcut credited as salvage or reported as the
        /// plate's expected remnant (<see cref="PlateRemnant.Expected"/>). Auto Nest records the
        /// minimum it last used.
        /// </summary>
        public double MinimumRemnantDimension { get; set; } = DefaultMinimumRemnantDimension;

        /// <summary>Auto Nest's default minimum remnant side.</summary>
        public const double DefaultMinimumRemnantDimension = 12.0;

        public Plate CreatePlate()
        {
            var plate = PlateDefaults.CreateNew();
            Plates.Add(plate);
            return plate;
        }

        /// <summary>
        /// Makes <paramref name="rail"/> this nest's machine clamp rail: new plates follow it
        /// (<see cref="PlateSettings.ClampRail"/>) and every existing plate re-resolves its
        /// zones from it. Null, or a rail without clamps, removes the rail and every plate's
        /// zones; the rail is nest-wide, so per-plate zones are replaced either way.
        /// </summary>
        public void SetClampRail(ClampRail rail)
        {
            if (rail != null && rail.Clamps.Count == 0)
                rail = null;
            PlateDefaults.ClampRail = rail;
            foreach (var plate in Plates)
                plate.SetClampRail(rail);
        }

        /// <summary>
        /// The machine support bed every sheet of this nest rests on, or null for none. Set
        /// through <see cref="SetSupportBed"/>; plates added later follow it too.
        /// </summary>
        public SupportBed SupportBed { get; private set; }

        /// <summary>Makes <paramref name="bed"/> this nest's support bed and every plate's.</summary>
        public void SetSupportBed(SupportBed bed)
        {
            SupportBed = bed;
            foreach (var plate in Plates)
                plate.SupportBed = bed;
        }

        public void UpdateDrawingQuantities()
        {
            foreach (var drawing in Drawings)
            {
                drawing.Quantity.Nested = 0;
            }

            foreach (var plate in Plates)
            {
                foreach (var part in plate.Parts.Where(part => part.IsProduced))
                {
                    part.BaseDrawing.Quantity.Nested += plate.Quantity;
                }
            }
        }

        public class PlateSettings
        {
            private readonly Plate plate;

            public PlateSettings()
            {
                plate = new Plate();
            }

            public int Quadrant
            {
                get { return plate.Quadrant; }
                set { plate.Quadrant = value; }
            }

            public Size Size
            {
                get { return plate.Size; }
                set { plate.Size = value; }
            }

            public Spacing EdgeSpacing
            {
                get { return plate.EdgeSpacing; }
                set { plate.EdgeSpacing = value; }
            }

            public double PartSpacing
            {
                get { return plate.PartSpacing; }
                set { plate.PartSpacing = value; }
            }

            /// <summary>
            /// The machine clamp rail new plates follow, or null for none. Set through
            /// <see cref="Nest.SetClampRail"/> to also update existing plates.
            /// </summary>
            public ClampRail ClampRail { get; set; }

            /// <summary>
            /// The nest's default sheet cost (money per sheet): what a plate of the default
            /// <see cref="Size"/> (either way round) without its own <see cref="Plate.Cost"/> costs;
            /// null for none. New plates do not copy it. Saved with the nest.
            /// </summary>
            /// <exception cref="ArgumentOutOfRangeException">The cost is negative or not finite.</exception>
            public double? Cost
            {
                get { return plate.Cost; }
                set { plate.Cost = value; }
            }

            public void SetFromExisting(Plate plate)
            {
                Quadrant = plate.Quadrant;
                Size = plate.Size;
                EdgeSpacing = plate.EdgeSpacing;
                PartSpacing = plate.PartSpacing;
            }

            public Plate CreateNew()
            {
                var created = new Plate()
                {
                    Size = Size,
                    EdgeSpacing = EdgeSpacing,
                    PartSpacing = PartSpacing,
                    Quadrant = Quadrant,
                    Quantity = 1,
                };
                if (ClampRail != null)
                    created.SetClampRail(ClampRail);
                return created;
            }
        }
    }
}
