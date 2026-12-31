using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Desktop;

namespace OpenNest.Forms
{
    public partial class EditDrawingForm : Form
    {
        private const int PreviewInset = 24;

        private Drawing drawing;
        private DrawingProperties properties;

        public EditDrawingForm()
        {
            InitializeComponent();
            pictureBox1.SizeChanged += (_, _) => UpdateImage();
        }

        private string DrawingName
        {
            get { return nameBox.Text; }
            set { nameBox.Text = value; }
        }

        private string Customer
        {
            get { return customerBox.Text; }
            set { customerBox.Text = value; }
        }

        private int Quantity
        {
            get { return (int)qtyBox.Value; }
            set { qtyBox.Value = value; }
        }

        private int Priority
        {
            get { return (int)priorityBox.Value; }
            set { priorityBox.Value = value; }
        }

        private bool CutFirst
        {
            get { return cutFirstBox.Checked; }
            set { cutFirstBox.Checked = value; }
        }

        private bool Formed
        {
            get { return formedBox.Checked; }
            set { formedBox.Checked = value; }
        }

        private UnloadHandling? Unload
        {
            get { return DrawingProperties.UnloadChoices[System.Math.Max(unloadBox.SelectedIndex, 0)].Handling; }
            set { unloadBox.SelectedIndex = DrawingProperties.UnloadChoiceIndex(value); }
        }

        private TreadSide TreadSide
        {
            get { return (TreadSide)System.Math.Max(treadSideBox.SelectedIndex, 0); }
            set { treadSideBox.SelectedIndex = (int)value; }
        }

        private bool AllowCommonLine
        {
            get { return allowCommonLineBox.Checked; }
            set { allowCommonLineBox.Checked = value; }
        }

        private Image DrawingImage
        {
            get { return pictureBox1.Image; }
            set { pictureBox1.Image = value; }
        }

        private void UpdateImage()
        {
            if (drawing == null)
                return;

            var size = pictureBox1.ClientSize;
            if (size.Width <= PreviewInset || size.Height <= PreviewInset)
                return;

            var brush = new SolidBrush(colorDialog1.Color);
            var pen = new Pen(ColorScheme.Default.GetPartOutlineColor(colorDialog1.Color));
            var previous = DrawingImage;
            DrawingImage = drawing.Program.GetImage(
                new Size(size.Width - PreviewInset, size.Height - PreviewInset), pen, brush);
            previous?.Dispose();

            pen.Dispose();
            brush.Dispose();
        }

        private void UpdateColor()
        {
            colorSwatch.BackColor = colorDialog1.Color;
            properties.Color = colorDialog1.Color;
            colorModeLabel.Text = properties.ColorModeText;
            automaticColorButton.Enabled = properties.CanUseAutomaticColor;
            UpdateImage();
        }

        private void UpdateNestedLabel()
        {
            if (drawing == null)
                return;

            properties.Quantity = Quantity;
            nestedLabel.Text = properties.NestedText;
        }

        private void LoadDetails()
        {
            sizeLabel.Text = properties.SizeText;
            areaLabel.Text = properties.AreaText;
            sourceLabel.Text = properties.SourceText;
            toolTip.SetToolTip(sourceLabel, properties.SourcePath);
        }

        public void LoadDrawing(Drawing drawing, Nest nest = null)
        {
            this.drawing = drawing;
            properties = new DrawingProperties(drawing, nest);

            colorDialog1.Color = properties.Color;
            DrawingName = properties.Name;
            Customer = properties.Customer;
            Quantity = properties.Quantity;
            Priority = properties.Priority;
            CutFirst = properties.CutFirst;
            AllowCommonLine = properties.AllowCommonLine;
            Formed = properties.Formed;
            if (unloadBox.Items.Count == 0)
                unloadBox.Items.AddRange(DrawingProperties.UnloadChoices.Select(choice => (object)choice.Text).ToArray());
            Unload = properties.Unload;
            if (treadSideBox.Items.Count == 0)
                treadSideBox.Items.AddRange(DrawingProperties.TreadSideChoices.ToArray<object>());
            TreadSide = properties.TreadSide;
            Text = properties.Title;
            LoadDetails();
            UpdateNestedLabel();
            UpdateColor();
        }

        public void SaveDrawing(Drawing drawing)
        {
            properties.Name = DrawingName;
            properties.Customer = Customer;
            properties.Quantity = Quantity;
            properties.Priority = Priority;
            properties.CutFirst = CutFirst;
            properties.AllowCommonLine = AllowCommonLine;
            properties.Formed = Formed;
            properties.Unload = Unload;
            properties.TreadSide = TreadSide;
            // The dialog's color is the one shown; a pending Automatic holds while it is unchanged.
            properties.Color = colorDialog1.Color;
            properties.ApplyTo(drawing);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            nameBox.SelectAll();
            nameBox.Focus();
        }

        private void QtyBox_ValueChanged(object sender, EventArgs e) => UpdateNestedLabel();

        private void ChangeColor_Click(object sender, EventArgs e)
        {
            if (colorDialog1.ShowDialog(this) != DialogResult.OK)
                return;

            // A picked color cancels a pending Automatic.
            properties.PickColor(colorDialog1.Color);
            UpdateColor();
        }

        private void AutomaticColor_Click(object sender, EventArgs e)
        {
            properties.UseAutomaticColor();
            colorDialog1.Color = properties.Color;
            UpdateColor();
        }
    }
}
