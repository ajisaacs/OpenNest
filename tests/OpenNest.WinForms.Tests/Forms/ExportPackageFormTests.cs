using System.IO.Compression;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop.Packaging;
using OpenNest.Forms;
using OpenNest.Geometry;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

// Opens EditNestForms and reads Application.OpenForms, like the report tests.
[Collection("Fill operation lifetime")]
public sealed class ExportPackageFormTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"opennest-package-form-{Guid.NewGuid():N}");

    public ExportPackageFormTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    private static Nest Job()
    {
        var nest = new Nest("N26-0001") { Units = Units.Inches, Customer = "Acme", Thickness = 0.25, Material = new Material("Steel", "A36") };
        var plate = new Plate(48, 96) { Quantity = 1 };
        var x = 1.0;
        foreach (var name in new[] { "1001 A01 PT01", "1001 A01 PT02", "Test square" })
        {
            var drawing = new Drawing(name, TestPrograms.Rectangle(4, 2));
            drawing.Quantity.Required = 1;
            nest.Drawings.Add(drawing);
            plate.Parts.Add(new Part(drawing, new Vector(x, 1)));
            x += 6;
        }
        nest.Plates.Add(plate);
        return nest;
    }

    private ExportPackageForm Open()
    {
        var form = new ExportPackageForm(Job(), Array.Empty<MachineConfig>(), folder);
        form.Show();
        return form;
    }

    private static T Find<T>(Control form, string name) where T : Control => All<T>(form).Single(c => c.Name == name);

    private static List<string?> PackageNames(Control form) =>
        Find<DataGridView>(form, "partsGrid").Rows.Cast<DataGridViewRow>().Select(r => (string?)r.Cells[2].Value).ToList();

    [Fact]
    public void StartsWithTheNestsOwnNames() => RunSta(() =>
    {
        using var form = Open();

        Assert.Equal("N26-0001", form.Options.Name);
        Assert.False(form.Options.IsAnonymous);
        Assert.True(form.Options.WritesMarks);
        Assert.Equal("", form.Problem);
        Assert.Equal(["1001 A01 PT01", "1001 A01 PT02", "Test square"], PackageNames(form));
    });

    [Fact]
    public void HidingNames_RenamesPartsAndPackage_AndLeavesOutEtchMarks() => RunSta(() =>
    {
        using var form = Open();
        var neutral = NestPackageOptions.NeutralName(DateTime.Now);

        Find<CheckBox>(form, "genericBox").Checked = true;

        Assert.Equal(neutral, form.Options.Name);
        Assert.Equal([$"{neutral}-01", $"{neutral}-02", $"{neutral}-03"], PackageNames(form));
        Assert.False(form.Options.WritesMarks);

        // An unticked part leaves the package and the others close up.
        Find<DataGridView>(form, "partsGrid").Rows[0].Cells[0].Value = false;
        Assert.Equal(["", $"{neutral}-01", $"{neutral}-02"], PackageNames(form));

        Find<CheckBox>(form, "genericBox").Checked = false;
        Assert.Equal("N26-0001", form.Options.Name);
        Assert.True(form.Options.WritesMarks);
    });

    [Fact]
    public void ATypedNameAndAChosenEtchOptionAreKept() => RunSta(() =>
    {
        using var form = Open();
        Find<TextBox>(form, "nameBox").Text = "Quote 5";
        Find<CheckBox>(form, "marksBox").Checked = false;
        Find<CheckBox>(form, "marksBox").Checked = true;

        Find<CheckBox>(form, "genericBox").Checked = true;

        Assert.Equal("Quote 5", form.Options.Name);
        Assert.True(form.Options.WritesMarks);
    });

    [Fact]
    public void AGenericNameUsedBefore_IsAWarning_NotAProblem() => RunSta(() =>
    {
        using var form = new ExportPackageForm(Job(), Array.Empty<MachineConfig>(), folder)
        {
            LoadUsedNames = () => Task.FromResult<IReadOnlyList<ExportedPackageName>>(
                [new ExportedPackageName { Name = "Quote 5", ExportedAt = DateTimeOffset.Now }]),
        };
        form.Show();
        Application.DoEvents(); // Shown is posted.
        var warnings = Find<TextBox>(form, "warningsBox");
        Find<TextBox>(form, "nameBox").Text = "Quote 5";
        Assert.DoesNotContain("already used", warnings.Text);

        Find<CheckBox>(form, "genericBox").Checked = true;
        Assert.Contains("Quote 5 was already used", warnings.Text);
        Assert.Equal("", form.Problem);

        Find<TextBox>(form, "nameBox").Text = "Quote 6";
        Assert.DoesNotContain("already used", warnings.Text);
    });

    [Fact]
    public void TwoDrawingsOfOneName_AreAProblem_NotACrash() => RunSta(() =>
    {
        var nest = Job();
        nest.Drawings.Last().Name = nest.Drawings.First().Name;

        using var form = new ExportPackageForm(nest, Array.Empty<MachineConfig>(), folder);

        Assert.Contains("two drawings named", form.Problem);
    });

    [Fact]
    public void ProblemsDisableExport() => RunSta(() =>
    {
        using var form = Open();
        var export = Find<Button>(form, "exportButton");
        Assert.True(export.Enabled);

        Find<TextBox>(form, "nameBox").Text = " ";
        Assert.False(export.Enabled);
        Find<TextBox>(form, "nameBox").Text = "a/b";
        Assert.Contains("character", form.Problem);
        Find<TextBox>(form, "nameBox").Text = "Job";
        Find<TextBox>(form, "folderBox").Text = Path.Combine(folder, "missing");
        Assert.Contains("folder", form.Problem);
    });

    [Fact]
    public void Export_AsksBeforeReplacing_AndShowsAFailureWithoutClosing() => RunSta(() =>
    {
        using var form = Open();
        var asked = new List<string>();
        var failures = new List<string>();
        form.Confirm = question => { asked.Add(question); return false; };
        form.ShowFailure = failures.Add;
        var zip = Path.Combine(folder, "N26-0001.zip");
        File.WriteAllText(zip, "mine");

        form.Export();
        Assert.Contains(zip, Assert.Single(asked));
        Assert.Equal("mine", File.ReadAllText(zip));

        // Generic names under the nest's own name would give it away.
        form.Confirm = _ => true;
        Find<CheckBox>(form, "genericBox").Checked = true;
        Find<TextBox>(form, "nameBox").Text = "N26-0001";
        form.Export();
        Assert.Contains("N26-0001", Assert.Single(failures));
        Assert.Null(form.Result);

        Find<CheckBox>(form, "genericBox").Checked = false;
        form.Export();
        Assert.Equal(zip, form.Result!.ZipPath);
        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(5, archive.Entries.Count);
    });

    [Fact]
    public void MenuOpensTheDialogForTheActiveNest_ButNotWhileNesting() => RunSta(() =>
    {
        using var host = new TestMainForm();
        host.Show();
        var menu = (ToolStripMenuItem)host.MainMenuStrip!.Items.Find("mnuFileExportPackage", true).Single();
        Assert.False(menu.Enabled);
        using var form = new EditNestForm(Job()) { MdiParent = host };
        form.PlateView.SetOverlapAutoCheck(null); // Background overlap workers are irrelevant here.
        form.Show();
        Assert.True(menu.Enabled);

        var busy = typeof(MainForm).GetField("nestingInProgress", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        busy.SetValue(host, true);
        menu.PerformClick();
        busy.SetValue(host, false);
        Assert.Single(host.Failures);
        Assert.Empty(host.Dialogs);

        menu.PerformClick();
        Assert.Equal("N26-0001", Assert.Single(host.Dialogs));
    });

    [Fact]
    public void MenuKeepsTheGenericNames_InPastPackages() => RunSta(() =>
    {
        using var host = new TestMainForm();
        host.Show();
        using var form = new EditNestForm(Job()) { MdiParent = host };
        form.PlateView.SetOverlapAutoCheck(null);
        form.Show();
        var name = "Quote " + Guid.NewGuid().ToString("N")[..8];
        host.Use = dialog =>
        {
            dialog.Show();
            Find<TextBox>(dialog, "folderBox").Text = folder;
            Find<CheckBox>(dialog, "genericBox").Checked = true;
            Find<TextBox>(dialog, "nameBox").Text = name;
            dialog.Export();
            return dialog.DialogResult;
        };

        ((ToolStripMenuItem)host.MainMenuStrip!.Items.Find("mnuFileExportPackage", true).Single()).PerformClick();

        Assert.Empty(host.Failures);
        var found = NestStorage.ExportedPackages.SearchAsync(name).GetAwaiter().GetResult();
        Assert.Equal("1001 A01 PT01", Assert.Single(found.Packages).Parts[0].OriginalName);
    });

    private sealed class TestMainForm : MainForm
    {
        public Func<ExportPackageForm, DialogResult>? Use { get; set; }

        public List<string> Failures { get; } = [];
        public List<string> Dialogs { get; } = [];

        protected override void OnLoad(EventArgs e) { }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { }

        internal override void PackageFailure(string message) => Failures.Add(message);

        internal override DialogResult ShowPackageDialog(ExportPackageForm dialog)
        {
            Dialogs.Add(dialog.Options.Name);
            return Use?.Invoke(dialog) ?? DialogResult.Cancel;
        }

        internal override void ShowPackage(string zipPath) { }
    }

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(90), "The STA test did not complete.");
}
