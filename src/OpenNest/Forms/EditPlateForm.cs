using System;
using System.IO;
using System.Windows.Forms;
using OpenNest.Desktop;
using OpenNest.IO;
using Timer = System.Windows.Forms.Timer;

namespace OpenNest.Forms
{
    public partial class EditPlateForm : Form
    {
        private readonly Plate plate;
        private readonly Timer timer;

        private Units units;
        private SheetOutline outline;

        public EditPlateForm(Plate plate)
        {
            InitializeComponent();

            this.plate = plate;

            // A WinForms timer ticks on the UI thread. System.Timers.Timer's SynchronizingObject
            // cannot marshal before the dialog has a handle, so a busy UI thread (e.g. an open
            // cut simulator) let it run EnableCheck on a pool thread while the handle was created.
            timer = new Timer { Interval = SystemInformation.KeyboardDelay + 1 };
            timer.Tick += (sender, e) =>
            {
                timer.Stop();
                EnableCheck();
            };
            Disposed += (sender, e) => timer.Dispose();

            Load(plate);
            EnableCheck();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            SetUnits(units);
        }

        public Units Units
        {
            get { return units; }
            set
            {
                units = value;
                SetUnits(value);
            }
        }

        private void SetUnits(Units units) => plateSettings.Units = units;

        public string SizeString
        {
            get { return plateSettings.SizeText; }
            set { plateSettings.SizeText = value; }
        }

        public double LeftSpacing
        {
            get { return plateSettings.LeftSpacing; }
            set { plateSettings.LeftSpacing = value; }
        }

        public double TopSpacing
        {
            get { return plateSettings.TopSpacing; }
            set { plateSettings.TopSpacing = value; }
        }

        public double RightSpacing
        {
            get { return plateSettings.RightSpacing; }
            set { plateSettings.RightSpacing = value; }
        }

        public double BottomSpacing
        {
            get { return plateSettings.BottomSpacing; }
            set { plateSettings.BottomSpacing = value; }
        }

        public double PartSpacing
        {
            get { return plateSettings.PartSpacing; }
            set { plateSettings.PartSpacing = value; }
        }

        public int Quantity
        {
            get { return (int)numericUpDownQty.Value; }
            set { numericUpDownQty.Value = value; }
        }

        public int Quadrant
        {
            get { return plateSettings.Quadrant; }
            set { plateSettings.Quadrant = value; }
        }

        /// <summary>
        /// The sheet outline the plate gets when the dialog is accepted: the plate's own until
        /// one is imported or cleared. An outlined sheet's size is its outline's bounds, so the
        /// size box is read-only while there is one.
        /// </summary>
        public SheetOutline Outline
        {
            get { return outline; }
            set
            {
                outline = value;
                plateSettings.SizeReadOnly = value != null;
                buttonClearOutline.Enabled = value != null;
                if (value != null)
                    plateSettings.SizeText = value.Size.ToString(4);
                labelOutline.Text = PlateEditValues.OutlineText(value);
                EnableCheck();
            }
        }

        public void EnableCheck() => applyButton.Enabled = Values.CanApplyWithSize(SizeString, out _);

        // The values but the size, which the size box holds as typed.
        private PlateEditValues Values => new()
        {
            LeftSpacing = LeftSpacing,
            TopSpacing = TopSpacing,
            RightSpacing = RightSpacing,
            BottomSpacing = BottomSpacing,
            PartSpacing = PartSpacing,
            Quantity = Quantity,
            Quadrant = Quadrant,
            Outline = Outline,
        };

        private new void Load(Plate plate)
        {
            var values = PlateEditValues.FromPlate(plate);
            plateSettings.SizeText = values.Size.ToString();
            LeftSpacing = values.LeftSpacing;
            TopSpacing = values.TopSpacing;
            RightSpacing = values.RightSpacing;
            BottomSpacing = values.BottomSpacing;
            PartSpacing = values.PartSpacing;
            Quantity = values.Quantity;
            Quadrant = values.Quadrant;
            Outline = values.Outline;
        }

        /// <summary>Writes the dialog's values to the plate, as Done does.</summary>
        internal void Apply() => Save();

        // The outline carries its own size; a parsed size would drop it.
        private void Save() =>
            (Values with { Size = Outline?.Size ?? OpenNest.Geometry.Size.Parse(SizeString) }).ApplyTo(plate);

        private void plateSettings_SizeTextChanged(object sender, EventArgs e)
        {
            timer.Stop();
            timer.Start();
        }

        private void button1_Click(object sender, EventArgs e)
        {
            Save();
        }

        private void spacing_ValueChanged(object sender, EventArgs e)
        {
            EnableCheck();
        }

        /// <summary>
        /// Reads a sheet outline from a CAD file: the largest closed contour is the sheet and
        /// every other closed contour an obstacle, in the file's units (as drawings import).
        /// </summary>
        private void buttonImportOutline_Click(object sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Import Sheet Outline",
                Filter = CadFormats.OpenFileFilter,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                var options = new CadImportOptions { DrawingUnits = Units };
                if (!SvgScaleForm.TryResolve(this, dialog.FileName, options))
                    return;
                Outline = SheetOutlineImport.Read(dialog.FileName, Units, options.SvgUserUnitsPerInch);
            }
            catch (Exception exception) when (SheetOutlineImport.IsReadFailure(exception))
            {
                MessageBox.Show(this, SheetOutlineImport.FailureText(exception),
                    "Import Sheet Outline", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void buttonClearOutline_Click(object sender, EventArgs e)
        {
            Outline = null;
        }
    }
}
