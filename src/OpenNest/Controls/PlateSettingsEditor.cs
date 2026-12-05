using System;
using System.ComponentModel;
using System.Windows.Forms;
using OpenNest.Desktop;

namespace OpenNest.Controls
{
    /// <summary>
    /// The settings a plate is laid out by: its size, part spacing, edge spacing and quadrant.
    /// Edit Plate edits one plate's; Edit Nest's Defaults tab edits the ones new plates start from.
    /// </summary>
    public partial class PlateSettingsEditor : UserControl
    {
        private Units units = Units.Inches;

        public PlateSettingsEditor()
        {
            InitializeComponent();
            UpdateUnits();
        }

        /// <summary>The size box's text changed.</summary>
        public event EventHandler SizeTextChanged;

        /// <summary>A spacing value changed.</summary>
        public event EventHandler SpacingChanged;

        /// <summary>The units the spacing boxes show and step in.</summary>
        [DefaultValue(Units.Inches)]
        public Units Units
        {
            get { return units; }
            set
            {
                units = value;
                UpdateUnits();
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string SizeText
        {
            get { return sizeBox.Text; }
            set { sizeBox.Text = value; }
        }

        /// <summary>True while something else, such as a sheet outline, sets the size.</summary>
        [DefaultValue(false)]
        public bool SizeReadOnly
        {
            get { return sizeBox.ReadOnly; }
            set { sizeBox.ReadOnly = value; }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double PartSpacing
        {
            get { return (double)partSpacingBox.Value; }
            set { partSpacingBox.Value = (decimal)value; }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double LeftSpacing
        {
            get { return (double)leftSpacingBox.Value; }
            set { leftSpacingBox.Value = (decimal)value; }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double TopSpacing
        {
            get { return (double)topSpacingBox.Value; }
            set { topSpacingBox.Value = (decimal)value; }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double RightSpacing
        {
            get { return (double)rightSpacingBox.Value; }
            set { rightSpacingBox.Value = (decimal)value; }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double BottomSpacing
        {
            get { return (double)bottomSpacingBox.Value; }
            set { bottomSpacingBox.Value = (decimal)value; }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Quadrant
        {
            get { return quadrantSelect.Quadrant; }
            set { quadrantSelect.Quadrant = value; }
        }

        private void UpdateUnits()
        {
            var suffix = " " + UnitsHelper.GetShortString(units);
            var increment = (decimal)PlateEditValues.SpacingIncrement(units);

            foreach (var box in new[] { partSpacingBox, leftSpacingBox, topSpacingBox, rightSpacingBox, bottomSpacingBox })
            {
                box.Suffix = suffix;
                box.Increment = increment;
                box.Invalidate(true);
            }
        }

        private void sizeBox_TextChanged(object sender, EventArgs e) => SizeTextChanged?.Invoke(this, EventArgs.Empty);

        private void spacing_ValueChanged(object sender, EventArgs e) => SpacingChanged?.Invoke(this, EventArgs.Empty);
    }
}
