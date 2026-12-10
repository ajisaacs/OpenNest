using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;
using Timer = System.Windows.Forms.Timer;

namespace OpenNest.Forms
{
    public partial class EditNestInfoForm : Form
    {
        private readonly Timer timer;
        private DateTime dateCreated;
        private DateTime dateLastModified;
        private List<MaterialConfig> materialCatalog = new();
        private string gradeMaterialKey = "";
        private bool offerNewNestDefaults;
        private string shownMadeBy = "";
        private List<MachineConfig> thicknessMachines = new();
        private string suggestedThicknessName = "";
        private double? namedThickness;
        // The default cost the box was filled with and its text: an untouched box keeps the exact value.
        private double? shownDefaultCost;
        private string shownDefaultCostText = "";

        public EditNestInfoForm()
        {
            InitializeComponent();

            foreach (var name in PostProcessorMaterials.Names)
                materialBox.Items.Add(name);

            statusBox.Format += (sender, e) =>
            {
                if (e.ListItem is NestStatus status)
                    e.Value = NestStatuses.DisplayName(status);
            };
            foreach (var status in NestStatuses.WorkflowOrder)
                statusBox.Items.Add(status);
            statusBox.SelectedItem = NestStatus.Quote;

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
            nameBox.TextChanged += (sender, e) => EnableCheck();
            thicknessBox.TextChanged += (sender, e) =>
            {
                EnableCheck();
                RefreshThicknessName(thicknessEdited: true);
            };
            materialBox.TextChanged += (sender, e) =>
            {
                RefreshGrades();
                RefreshThicknessName(thicknessEdited: false);
            };
            gradeBox.TextChanged += (sender, e) => RefreshThicknessName(thicknessEdited: false);
            defaultCostBox.TextChanged += (sender, e) => EnableCheck();
            EnableCheck();
        }

        public string NestName
        {
            get { return nameBox.Text.Trim(); }
            private set { nameBox.Text = value; }
        }

        /// <summary>
        /// Database mode only: in File mode the name is the file name, set by Save As.
        /// </summary>
        public bool AllowRename
        {
            get { return !nameBox.ReadOnly; }
            set { nameBox.ReadOnly = !value; }
        }

        /// <summary>
        /// Shows the Defaults tab's choice to also start new nests from these values. Hidden
        /// by default: the tab otherwise edits only this nest.
        /// </summary>
        public bool OfferNewNestDefaults
        {
            // Not read back from the box: Visible is false once the dialog has closed.
            get { return offerNewNestDefaults; }
            set
            {
                offerNewNestDefaults = value;
                useForNewNestsBox.Visible = value;
            }
        }

        /// <summary>The user chose to save the Defaults tab for new nests.</summary>
        public bool UseForNewNests => OfferNewNestDefaults && useForNewNestsBox.Checked;

        /// <summary>
        /// The drawing set release this nest came from (Database mode), shown beside the
        /// buttons; blank for none.
        /// </summary>
        public string ReleaseOrigin
        {
            get { return releaseLabel.Text; }
            set { releaseLabel.Text = value ?? ""; }
        }

        public string Customer
        {
            get { return customerBox.Text; }
            set { customerBox.Text = value; }
        }

        /// <summary>The job number, or several separated by commas.</summary>
        public string JobNumber
        {
            get { return jobNumberBox.Text; }
            set { jobNumberBox.Text = value; }
        }

        public string Notes
        {
            get { return notesBox.Text; }
            set { notesBox.Text = value; }
        }

        public string SizeString
        {
            get { return plateSettings.SizeText; }
            set { plateSettings.SizeText = value; }
        }

        public DateTime DateCreated
        {
            get { return dateCreated; }
            set
            {
                dateCreated = value;
                UpdateDates();
            }
        }

        public DateTime DateLastModified
        {
            get { return dateLastModified; }
            set
            {
                dateLastModified = value;
                UpdateDates();
            }
        }

        private void UpdateDates() =>
            datesLabel.Text = $"Created {dateCreated.ToShortDateString()}     Last modified {dateLastModified.ToShortDateString()}";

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

        public double Thickness
        {
            get { return thicknessBox.Value; }
            set { thicknessBox.Value = value; }
        }

        /// <summary>
        /// The shop's name for the thickness, such as "10 ga". It follows the thickness: a new
        /// thickness, or a new material while the name is blank or the one suggested, takes the
        /// machines' name for it (<see cref="SetThicknessMachines"/>) or the nearest standard gauge.
        /// </summary>
        public string ThicknessName
        {
            get { return thicknessNameBox.Text.Trim(); }
            set { thicknessNameBox.Text = value ?? ""; }
        }

        /// <summary>
        /// The machines whose thickness names the dialog suggests, the nest's own first. Set it
        /// before <see cref="LoadNestInfo"/>.
        /// </summary>
        public void SetThicknessMachines(IEnumerable<MachineConfig> machines)
        {
            thicknessMachines = (machines ?? Enumerable.Empty<MachineConfig>()).Where(m => m != null).ToList();
            RefreshThicknessName(thicknessEdited: false);
        }

        private void RefreshThicknessName(bool thicknessEdited)
        {
            if (!thicknessBox.TryGetValue(out var value))
                return;

            // A picked list entry ("16 ga - 0.0598") names itself.
            var text = thicknessBox.Text.Trim();
            var picked = StandardThicknesses.Entries.FirstOrDefault(entry =>
                string.Equals(StandardThicknesses.Label(entry, GetUnits()), text, StringComparison.OrdinalIgnoreCase));
            // The box then shows a picked entry as its bare number: the same thickness keeps its name.
            if (thicknessEdited && picked == null && namedThickness == value)
                return;
            var suggested = picked?.Name
                ?? ThicknessNames.For(thicknessMachines, MaterialName, MaterialGrade, value, GetUnits());
            var current = ThicknessName;
            // A new thickness replaces any name; a new material only a blank or suggested one.
            if (namedThickness != value || current.Length == 0 || current == suggestedThicknessName)
                ThicknessName = suggested;
            suggestedThicknessName = suggested;
            namedThickness = value;
        }

        public string MaterialName
        {
            get { return materialBox.Text; }
            set { materialBox.Text = value; }
        }

        public string MaterialGrade
        {
            get { return gradeBox.Text; }
            set { gradeBox.Text = value; }
        }

        /// <summary>
        /// Offers the machine configurations' materials: their names join the material
        /// list, and the grade list shows the grades on file for the chosen material.
        /// </summary>
        public void SetMaterialCatalog(IEnumerable<MaterialConfig> materials)
        {
            materialCatalog = materials.ToList();

            var text = materialBox.Text;
            var names = NestInfoValues.MaterialNames(materialBox.Items.Cast<string>(), materialCatalog).ToArray();
            materialBox.Items.Clear();
            materialBox.Items.AddRange(names);
            materialBox.Text = text;
            RefreshGrades();
        }

        /// <summary>
        /// Lists the grades on file for the typed material. A grade belongs to its
        /// material, so changing the material clears a grade the new one does not have.
        /// </summary>
        private void RefreshGrades()
        {
            var grades = NestInfoValues.Grades(materialCatalog, materialBox.Text);
            var text = NestInfoValues.GradeAfterMaterialChange(gradeMaterialKey, materialBox.Text, gradeBox.Text, grades);
            gradeMaterialKey = SharedListNames.Key(materialBox.Text);
            gradeBox.Items.Clear();
            gradeBox.Items.AddRange(grades.ToArray());
            gradeBox.Text = text;
        }

        public NestStatus Status
        {
            get { return statusBox.SelectedItem is NestStatus status ? status : NestStatus.Quote; }
            set { statusBox.SelectedItem = value; }
        }

        public string MadeBy
        {
            get { return madeByBox.Text; }
            set { madeByBox.Text = value; }
        }

        /// <summary>
        /// Remembers a Made By the user typed, so later new nests start from it
        /// (<see cref="NewNestFactory.DefaultMadeBy"/>); clearing the box falls back to the
        /// Windows user name again.
        /// </summary>
        internal void RememberMadeBy()
        {
            if (NestInfoValues.MadeByToRemember(shownMadeBy, MadeBy) is not { } typed)
                return;

            Properties.Settings.Default.MadeBy = typed;
            Properties.Settings.Default.Save();
        }

        public void SetUnits(Units units)
        {
            switch (units)
            {
                case OpenNest.Units.Inches:
                    inchesButton.Checked = true;
                    break;

                case OpenNest.Units.Millimeters:
                    millimetersButton.Checked = true;
                    break;
            }

            UpdateUnitSuffix();
        }

        public Units GetUnits()
        {
            if (inchesButton.Checked)
                return Units.Inches;

            if (millimetersButton.Checked)
                return Units.Millimeters;

            return OpenNest.Units.Inches;
        }

        private void UpdateUnitSuffix()
        {
            plateSettings.Units = GetUnits();
            thicknessBox.Units = GetUnits();
        }

        public int Quadrant
        {
            get { return plateSettings.Quadrant; }
            set { plateSettings.Quadrant = value; }
        }

        /// <summary>The nest's default sheet cost as typed; blank for none.</summary>
        public string DefaultCostText
        {
            get { return defaultCostBox.Text; }
            set { defaultCostBox.Text = value ?? ""; }
        }

        public void EnableCheck()
        {
            var costValid = TryDefaultCost(out _);
            applyButton.Enabled = GetValues().CanApply(thicknessBox.IsValid) && costValid;
            defaultCostHint.Text = costValid
                ? "For plates of the default size; blank for none"
                : "Enter a number of zero or more, or leave it blank.";
        }

        // The typed default cost; the shown one when the box is untouched, so a round trip never changes it.
        private bool TryDefaultCost(out double? cost)
        {
            if (defaultCostBox.Text == shownDefaultCostText)
            {
                cost = shownDefaultCost;
                return true;
            }
            return Desktop.Estimating.MoneyText.TryParseCost(defaultCostBox.Text, out cost);
        }

        /// <summary>The values shown, as Done writes them.</summary>
        public NestInfoValues GetValues() => new()
        {
            Name = NestName,
            Units = GetUnits(),
            Notes = Notes,
            Customer = Customer,
            JobNumber = JobNumber,
            DateCreated = DateCreated,
            DateLastModified = DateLastModified,
            Thickness = Thickness,
            ThicknessName = ThicknessName,
            MaterialName = MaterialName,
            MaterialGrade = MaterialGrade,
            Status = Status,
            MadeBy = MadeBy,
            SizeText = SizeString,
            PartSpacing = PartSpacing,
            LeftSpacing = LeftSpacing,
            TopSpacing = TopSpacing,
            RightSpacing = RightSpacing,
            BottomSpacing = BottomSpacing,
            Quadrant = Quadrant,
            DefaultSheetCost = TryDefaultCost(out var cost) ? cost : shownDefaultCost,
        };

        public void LoadNestInfo(Nest nest)
        {
            var values = NestInfoValues.FromNest(nest);
            NestName = values.Name;
            Notes = values.Notes;
            Customer = values.Customer;
            JobNumber = values.JobNumber;
            DateCreated = values.DateCreated;
            DateLastModified = values.DateLastModified;
            Thickness = values.Thickness;
            MaterialName = values.MaterialName;
            MaterialGrade = values.MaterialGrade;
            // A stored name stands; a nest without one shows the suggested name.
            if (!string.IsNullOrWhiteSpace(values.ThicknessName))
                ThicknessName = values.ThicknessName;
            Status = values.Status;
            MadeBy = values.MadeBy;
            shownMadeBy = MadeBy;
            SizeString = values.SizeText;
            PartSpacing = values.PartSpacing;
            LeftSpacing = values.LeftSpacing;
            TopSpacing = values.TopSpacing;
            RightSpacing = values.RightSpacing;
            BottomSpacing = values.BottomSpacing;
            Quadrant = values.Quadrant;
            shownDefaultCost = values.DefaultSheetCost;
            defaultCostBox.Text = shownDefaultCostText = Desktop.Estimating.MoneyText.FormatCost(values.DefaultSheetCost);

            SetUnits(values.Units);
        }

        public void SaveNestInfo(Nest nest)
        {
            GetValues().ApplyTo(nest);
            RememberMadeBy();
        }

        private void sizeBox_TextChanged(object sender, System.EventArgs e)
        {
            timer.Stop();
            timer.Start();
        }

        private void Units_Changed(object sender, EventArgs e)
        {
            var radioButton = sender as RadioButton;

            if (radioButton == null || !radioButton.Checked)
                return;

            UpdateUnitSuffix();
        }
    }
}
