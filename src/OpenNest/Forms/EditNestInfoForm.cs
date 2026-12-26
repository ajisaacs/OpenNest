using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Controls;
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
        private MachineConfig machine;
        // The material and grade last set and the text they showed (see ReadMaterial).
        private (string Name, string Grade) setMaterial = ("", "");
        private string setMaterialText = "";
        private bool offerNewNestDefaults;
        private string shownMadeBy = "";
        private List<MachineConfig> thicknessMachines = new();
        // The nest's stored thickness name and the thickness and material text it was shown
        // with: while both are untouched, the stored name stands.
        private string loadedThicknessName = "";
        private double loadedThickness;
        private string loadedThicknessText;
        private string loadedMaterialText;
        // The default cost the box was filled with and its text: an untouched box keeps the exact value.
        private double? shownDefaultCost;
        private string shownDefaultCostText = "";
        private IPostProcessChoices processPost;
        private NestProcessPicker process = new(null, new NestInfoValues());
        private bool showingProcess;
        private const int ProcessRowHeight = 32;
        private PreviousJobs previousJobs;
        private readonly JobNumberOwner jobNumberOwner = new();
        private bool fillingJobLists;

        public EditNestInfoForm()
        {
            InitializeComponent();

            RefreshMaterials();
            ShowPreviousJobs(RememberedJobs());
            customerBox.TextChanged += (sender, e) => CustomerChanged();
            customerBox.Leave += (sender, e) => jobNumberOwner.CustomerEntered(Customer);
            jobNumberBox.TextChanged += (sender, e) => JobNumberChanged();
            machineWarningLabel.ForeColor = MainStatusBar.WarningColor;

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
                RefreshMachineWarning();
                RefreshProcess();
            };
            materialBox.TextChanged += (sender, e) =>
            {
                RefreshMachineThicknesses();
                RefreshMachineWarning();
                RefreshProcess();
                EnableCheck();
            };
            processBox.SelectedIndexChanged += (sender, e) =>
            {
                if (!showingProcess)
                    process.Pick(processBox.SelectedIndex);
            };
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

        /// <summary>
        /// The thickness in the box. While it shows the nest's thickness as loaded, that exact
        /// value: a listed label reads as its entry's value, which may differ in the last digits.
        /// </summary>
        public double Thickness
        {
            get { return loadedThicknessText != null && thicknessBox.Text == loadedThicknessText ? loadedThickness : thicknessBox.Value; }
            set { thicknessBox.Value = value; }
        }

        /// <summary>
        /// The shop's name for the thickness, such as "10 ga", saved with the nest. It comes with
        /// the thickness: a machine thickness picked or typed by name carries its configured name,
        /// a picked standard entry its own; any other takes the machines' name for the value (<see cref="SetThicknessMachines"/>) or
        /// the nearest standard gauge or fraction. A nest's stored name stands while its thickness
        /// and material are untouched.
        /// </summary>
        public string ThicknessName
        {
            get
            {
                if (loadedThicknessName.Length > 0 && thicknessBox.Text == loadedThicknessText
                    && materialBox.Text == loadedMaterialText)
                    return loadedThicknessName;
                if (!thicknessBox.TryGetValue(out var value) || value <= 0)
                    return "";
                if (thicknessBox.UsedName is { Length: > 0 } configured)
                    return configured;
                // A picked standard entry ("16 ga - 0.0598") names itself.
                var text = thicknessBox.Text.Trim();
                if (StandardThicknesses.Entries.FirstOrDefault(entry => string.Equals(
                        StandardThicknesses.Label(entry, GetUnits()), text, StringComparison.OrdinalIgnoreCase)) is { } picked)
                    return picked.Name;
                var (name, grade) = ReadMaterial();
                return ThicknessNames.For(thicknessMachines.Prepend(machine), name, grade, value, GetUnits());
            }
        }

        /// <summary>
        /// The machines whose thickness names the dialog suggests, the nest's own first. Set it
        /// before <see cref="LoadNestInfo"/>.
        /// </summary>
        public void SetThicknessMachines(IEnumerable<MachineConfig> machines)
        {
            thicknessMachines = (machines ?? Enumerable.Empty<MachineConfig>()).Where(m => m != null).ToList();
            RefreshMachineWarning();
        }

        /// <summary>The material named in the box (<see cref="NestMaterialChoices.Parse"/>).</summary>
        public string MaterialName
        {
            get { return ReadMaterial().Name; }
            set
            {
                // A grade belongs to its material: a new material keeps it only when it has it too.
                var (name, grade) = ReadMaterial();
                if (SharedListNames.Key(value) != SharedListNames.Key(name))
                {
                    var grades = NestInfoValues.Grades(materialCatalog, value);
                    grade = NestInfoValues.GradeAfterMaterialChange(SharedListNames.Key(name), value, grade, grades);
                }
                ShowMaterial(value, grade);
            }
        }

        /// <summary>The grade named in the box after its material.</summary>
        public string MaterialGrade
        {
            get { return ReadMaterial().Grade; }
            set { ShowMaterial(ReadMaterial().Name, value); }
        }

        // The material and grade the box shows. The pair last set reads back exactly (the box may
        // recase it to a listed entry) unless it splits a listed entry differently, such as an old
        // ("Mild Steel HR", "") beside the machine's ("Mild Steel", "HR"): that reads as the entry.
        private (string Name, string Grade) ReadMaterial()
        {
            var text = materialBox.Text;
            // The nest's machine splits its own entries first.
            var known = (machine?.Materials ?? Enumerable.Empty<MaterialConfig>()).Concat(materialCatalog);
            var parsed = NestMaterialChoices.Parse(text, known, PostProcessorMaterials.Names);
            if (SharedListNames.Key(text) != SharedListNames.Key(setMaterialText))
                return parsed;
            if (SharedListNames.Key(parsed.Name) == SharedListNames.Key(setMaterial.Name)
                && SharedListNames.Key(parsed.Grade) == SharedListNames.Key(setMaterial.Grade))
                return setMaterial;
            var listed = materialBox.Items.Cast<string>().Any(item => SharedListNames.Key(item) == SharedListNames.Key(text));
            return listed ? parsed : setMaterial;
        }

        private void ShowMaterial(string name, string grade)
        {
            setMaterial = (name ?? "", grade ?? "");
            setMaterialText = NestMaterialChoices.Text(name, grade);
            materialBox.Text = setMaterialText;
        }

        /// <summary>
        /// The machine configurations' materials, for the material list when the nest's machine
        /// has none and for reading a typed material and grade apart.
        /// </summary>
        public void SetMaterialCatalog(IEnumerable<MaterialConfig> materials)
        {
            materialCatalog = (materials ?? Enumerable.Empty<MaterialConfig>()).Where(m => m != null).ToList();
            RefreshMaterials();
        }

        /// <summary>
        /// The nest's machine: the material list shows its materials and grades, the thickness
        /// list its thicknesses of the chosen one first, and the dialog warns when it has no
        /// cutting settings for the material and thickness. Null lists every machine's materials.
        /// </summary>
        public void SetMachine(MachineConfig nestMachine)
        {
            machine = nestMachine;
            RefreshMaterials();
        }

        private void RefreshMaterials()
        {
            var text = materialBox.Text;
            materialBox.BeginUpdate();
            materialBox.Items.Clear();
            materialBox.Items.AddRange(NestMaterialChoices.Texts(machine, materialCatalog, PostProcessorMaterials.Names).ToArray());
            materialBox.EndUpdate();
            if (materialBox.Text != text)
                materialBox.Text = text;
            RefreshMachineThicknesses();
            RefreshMachineWarning();
        }

        // The machine's thicknesses of the chosen material lead the thickness list.
        private void RefreshMachineThicknesses()
        {
            var (name, grade) = ReadMaterial();
            thicknessBox.SetUsedValues(NestMaterialChoices.MachineThicknesses(machine, name, grade, GetUnits()));
        }

        /// <summary>The warning shown under the material; blank when the machine has the settings.</summary>
        internal string MachineWarning => machineWarningLabel.Text;

        private void RefreshMachineWarning()
        {
            var (name, grade) = ReadMaterial();
            var warning = thicknessBox.TryGetValue(out var thickness)
                ? NestMaterialChoices.MachineMismatch(machine, name, grade, thickness, GetUnits(), ThicknessName)
                : null;
            machineWarningLabel.Text = warning ?? "";
        }

        /// <summary>
        /// The post of the nest's machine when it offers processes (such as amperages) to choose
        /// between, or null. Set it before <see cref="LoadNestInfo"/>.
        /// </summary>
        public void SetProcessPost(IPostProcessChoices post) => processPost = post;

        private void RefreshProcess()
        {
            process.Refresh(ReadMaterial().Name, thicknessBox.TryGetValue(out _) ? Thickness : 0, GetUnits());
            ShowProcess();
        }

        // Lists the processes, or takes the whole row away when there is nothing to choose.
        private void ShowProcess()
        {
            showingProcess = true;
            processBox.BeginUpdate();
            processBox.Items.Clear();
            processBox.Items.AddRange(process.Entries.Select(entry => entry.Text).ToArray());
            processBox.SelectedIndex = process.SelectedIndex;
            processBox.EndUpdate();
            showingProcess = false;

            var height = process.IsShown ? ProcessRowHeight : 0;
            var grow = height - (int)materialTable.RowStyles[1].Height;
            labelProcess.Visible = processBox.Visible = process.IsShown;
            materialTable.RowStyles[1].Height = height;
            materialGroup.Height += grow;
            datesLabel.Top += grow;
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

        private static PreviousJobs RememberedJobs() =>
            PreviousJobs.FromSettings(Properties.Settings.Default.PreviousCustomers, Properties.Settings.Default.PreviousJobNumbers);

        private void ShowPreviousJobs(PreviousJobs previous)
        {
            previousJobs = previous;
            fillingJobLists = true;
            customerBox.SetSuggestions(previous.Customers);
            fillingJobLists = false;
            RefreshJobNumbers();
        }

        // Lists the chosen customer's jobs; the job number already in the box stays.
        private void RefreshJobNumbers()
        {
            fillingJobLists = true;
            jobNumberBox.SetSuggestions(previousJobs.JobNumbersFor(Customer));
            fillingJobLists = false;
        }

        // A job number belongs to its customer, so another customer starts with an empty box.
        private void CustomerChanged()
        {
            // Filling a list can blank its box for a moment.
            if (fillingJobLists)
                return;
            if (jobNumberOwner.IsAnotherCustomers(Customer))
                JobNumber = "";
            RefreshJobNumbers();
        }

        private void JobNumberChanged()
        {
            if (!fillingJobLists)
                jobNumberOwner.JobNumberChanged(Customer, JobNumber);
        }

        /// <summary>
        /// Adds the customers and job numbers of the nests on the server to the two lists, in the
        /// background; a null repository is File mode, which lists only those entered on this PC.
        /// </summary>
        internal async Task AddSavedJobsAsync(Func<INestRepository> openRepository)
        {
            var previous = await RememberedJobs().WithSavedNestsAsync(openRepository);
            if (!IsDisposed)
                ShowPreviousJobs(previous);
        }

        /// <summary>
        /// Remembers what Done accepted for later nests: the customer and job numbers for their
        /// lists, and a Made By the user typed.
        /// </summary>
        internal void RememberEntries()
        {
            RememberJobs();
            RememberMadeBy();
        }

        private void RememberJobs()
        {
            var settings = Properties.Settings.Default;
            settings.PreviousCustomers = PreviousJobs.RememberCustomer(settings.PreviousCustomers, Customer);
            settings.PreviousJobNumbers = PreviousJobs.RememberJobNumbers(settings.PreviousJobNumbers, Customer, JobNumber);
            settings.Save();
        }

        // Later new nests start from a typed Made By (NewNestFactory.DefaultMadeBy); clearing the
        // box falls back to the Windows user name again.
        private void RememberMadeBy()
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
            RefreshMachineThicknesses();
            RefreshMachineWarning();
            RefreshProcess();
            EnableCheck();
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
            CutProcess = process.Key,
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
            ShowMaterial(values.MaterialName, values.MaterialGrade);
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
            // Set once the units and the machine's thicknesses are, so it shows under its listed label.
            Thickness = values.Thickness;
            loadedThickness = values.Thickness;
            loadedThicknessName = (values.ThicknessName ?? "").Trim();
            loadedThicknessText = thicknessBox.Text;
            loadedMaterialText = materialBox.Text;
            RefreshMachineWarning();
            process = new NestProcessPicker(processPost, values);
            ShowProcess();
        }

        public void SaveNestInfo(Nest nest)
        {
            GetValues().ApplyTo(nest);
            RememberEntries();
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
