using System.Reflection;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Properties;
using OpenNest.Reporting;

namespace OpenNest.WinForms.Tests.Forms;

// Reads Application.OpenForms for the busy guards, as the nest report tests do.
[Collection("Fill operation lifetime")]
public class PartLabelsFormTests
{
    [Fact]
    public void DialogShowsTheSavedChoicesAndCountsLabels() => RunSta(() =>
    {
        var saved = new PartLabelSettings { Layout = LabelSheetLayout.Avery5163, Barcode = true, StartRow = 2, StartColumn = 2 };
        using var dialog = new PartLabelsForm(CreateJob("label job"), saved);

        Assert.Equal(1, dialog.LayoutCombo.SelectedIndex);
        Assert.Equal(saved, dialog.Settings);
        // Plate 1 has one part; plate 2 one part on two sheets. A 2" x 4" label does not fit on
        // the 4" x 2" part, so its three parts share one box label.
        Assert.Equal(2, dialog.PlatesList.Items.Count);
        Assert.Equal("Box label (auto)", dialog.PrintsFor("1001 A01 PT01"));
        Assert.Equal("1 box label on 1 sheet", dialog.Summary);
        Assert.True(dialog.CanView);
        Assert.Null(dialog.Options.Plates);
    });

    [Fact]
    public void CountFollowsPlatesCopiesAndStart() => RunSta(() =>
    {
        using var dialog = new PartLabelsForm(CreateJob("label job"), new PartLabelSettings());

        dialog.ChosenPlatesRadio.Checked = true;
        dialog.PlatesList.SetItemChecked(1, false);
        Assert.Equal("1 label on 1 sheet", dialog.Summary);
        Assert.Equal([1], dialog.Options.Plates);

        dialog.CopiesBox.Value = 2;
        Assert.Equal("2 labels on 1 sheet", dialog.Summary);

        dialog.LayoutCombo.SelectedIndex = 1;
        dialog.SetChoice("1001 A01 PT01", PartLabelChoice.PerPart);
        dialog.SheetPicker.SetStart(5, 2);
        Assert.Equal("2 labels on 2 sheets", dialog.Summary);
        Assert.Equal((5, 2), (dialog.Options.StartRow, dialog.Options.StartColumn));

        dialog.PlatesList.SetItemChecked(0, false);
        Assert.Equal("No parts to label.", dialog.Summary);
        Assert.False(dialog.CanView);
    });

    [Fact]
    public void EachDrawingChoosesPartOrBoxLabels() => RunSta(() =>
    {
        var nest = CreateJob("label job");
        var tab = new Drawing("SYN-TAB", TestPrograms.Rectangle(1, 0.75));
        nest.Drawings.Add(tab);
        nest.Plates[0].Parts.Add(new Part(tab, new Vector(10, 2)));
        nest.Plates[1].Parts.Add(new Part(tab, new Vector(10, 4)));
        using var dialog = new PartLabelsForm(nest, new PartLabelSettings());

        Assert.Equal(2, dialog.DrawingsGrid.Rows.Count);
        Assert.Equal("Part labels (auto)", dialog.PrintsFor("1001 A01 PT01"));
        Assert.Equal("Box label (auto)", dialog.PrintsFor("SYN-TAB"));
        Assert.Equal("3 part labels + 1 box label on 1 sheet", dialog.Summary);

        dialog.BoxesPerPlateBox.Checked = true;
        Assert.Equal("3 part labels + 2 box labels on 1 sheet", dialog.Summary);
        Assert.True(dialog.Options.BoxLabelsPerPlate);

        dialog.SetChoice("SYN-TAB", PartLabelChoice.PerPart);
        dialog.SetChoice("1001 A01 PT01", PartLabelChoice.Box);
        Assert.Equal("Part labels", dialog.PrintsFor("SYN-TAB"));
        Assert.Equal("Box label", dialog.PrintsFor("1001 A01 PT01"));
        Assert.Equal("3 part labels + 2 box labels on 1 sheet", dialog.Summary);
        Assert.Equal(PartLabelChoice.Box, dialog.Settings.ChoiceFor("1001 A01 PT01"));
        Assert.Equal(PartLabelChoice.PerPart, dialog.Options.ChoiceFor("syn-tab"));
    });

    [Fact]
    public void DrawingsCanBeSkippedOnceOrNeverLabeled() => RunSta(() =>
    {
        var nest = CreateJob("label job");
        var tab = new Drawing("SYN-TAB", TestPrograms.Rectangle(1, 0.75));
        nest.Drawings.Add(tab);
        nest.Plates[0].Parts.Add(new Part(tab, new Vector(10, 2)));
        using var dialog = new PartLabelsForm(nest, new PartLabelSettings());

        dialog.SetChoice("SYN-TAB", PartLabelChoice.Never);
        Assert.Equal("No labels", dialog.PrintsFor("SYN-TAB"));
        Assert.Equal("", dialog.BoxLabelsFor("SYN-TAB"));
        Assert.Equal("3 labels on 1 sheet, 1 drawing skipped", dialog.Summary);

        dialog.SetChoice("1001 A01 PT01", PartLabelChoice.SkipOnce);
        Assert.Equal("No parts to label, 2 drawings skipped.", dialog.Summary);
        Assert.False(dialog.CanView);

        // Both are left out of this print; only Never is remembered for the next.
        Assert.Equal(PartLabelChoice.SkipOnce, dialog.Options.ChoiceFor("1001 A01 PT01"));
        Assert.Equal(PartLabelChoice.Never, dialog.Options.ChoiceFor("SYN-TAB"));
        Assert.Equal(PartLabelChoice.Auto, dialog.Settings.ChoiceFor("1001 A01 PT01"));
        Assert.Equal(PartLabelChoice.Never, dialog.Settings.ChoiceFor("SYN-TAB"));
    });

    [Fact]
    public void TheLabelColumnFitsEveryChoice() => RunSta(() =>
    {
        // Every drawing starts on Auto, the shortest choice, when the grid sizes its columns.
        using var dialog = new PartLabelsForm(CreateJob("label job"), new PartLabelSettings());
        dialog.Show();
        dialog.Tabs.SelectedTab = dialog.PartsTab;
        Application.DoEvents();
        var column = dialog.DrawingsGrid.Columns["choiceColumn"]!;

        foreach (var choice in Enum.GetValues<PartLabelChoice>())
        {
            dialog.SetChoice("1001 A01 PT01", choice);
            var needed = column.GetPreferredWidth(DataGridViewAutoSizeColumnMode.AllCells, true);
            Assert.True(column.Width >= needed, $"{choice}: {column.Width} px wide, needs {needed}.");
        }
        dialog.Close();
    });

    [Fact]
    public void TheDrawingsHaveATabOfTheirOwnThatGrowsWithTheDialog() => RunSta(() =>
    {
        var nest = CreateJob("label job");
        for (var i = 0; i < 24; i++)
        {
            var drawing = new Drawing($"SYN-{i:00}", TestPrograms.Rectangle(4, 2));
            nest.Drawings.Add(drawing);
            nest.Plates[0].Parts.Add(new Part(drawing, new Vector(1 + i % 4 * 5, 6 + i / 4 * 3)));
        }
        using var dialog = new PartLabelsForm(nest, new PartLabelSettings());
        dialog.Show();

        Assert.Equal(["Sheet", "Parts (25)"], dialog.Tabs.TabPages.Cast<TabPage>().Select(page => page.Text).ToArray());
        Assert.Same(dialog.PartsTab, dialog.DrawingsGrid.Parent);
        dialog.Tabs.SelectedTab = dialog.PartsTab;
        Assert.True(dialog.DrawingsGrid.Height > 300, $"The list is {dialog.DrawingsGrid.Height} px tall.");

        // Windows caps a form at the screen's working area (small on CI runners), so grow
        // it from below its opening size and expect the list to follow what the dialog did.
        dialog.Height -= 150;
        var dialogHeight = dialog.Height;
        var height = dialog.DrawingsGrid.Height;
        dialog.Height += 200;
        var grown = dialog.Height - dialogHeight;
        Assert.True(grown >= 150, $"The dialog grew {grown} px.");
        Assert.Equal(height + grown, dialog.DrawingsGrid.Height);
        dialog.Close();
    });

    [Fact]
    public void ThePrinterOffsetIsRememberedAndMovesTheAlignmentPage() => RunSta(() =>
    {
        using var dialog = new PartLabelsForm(CreateJob("offset job"), new PartLabelSettings { OffsetY = 0.056 });
        (LabelSheetLayout Layout, double X, double Y)? shown = null;
        dialog.ShowAlignmentPage = (layout, x, y) => shown = (layout, x, y);

        Assert.Equal(0m, dialog.OffsetXBox.Value);
        Assert.Equal(0.056m, dialog.OffsetYBox.Value);

        dialog.OffsetXBox.Value = -0.02m;
        Assert.Equal(-0.02, dialog.Settings.OffsetX);
        Assert.Equal(0.056, dialog.Options.OffsetY);

        dialog.Show();
        dialog.AlignmentButton.PerformClick();
        Assert.Equal((LabelSheetLayout.Avery5160, -0.02, 0.056), shown);
        dialog.Close();
    });

    [Fact]
    public void TheWeightLimitSplitsBoxLabels() => RunSta(() =>
    {
        // 1" x 3/4" x 1/8" steel tabs weigh 0.0266 lb: 37 to a 1 lb label, so 40 take two.
        var nest = CreateJob("label job");
        var tab = new Drawing("SYN-TAB", TestPrograms.Rectangle(1, 0.75));
        nest.Drawings.Add(tab);
        for (var i = 0; i < 40; i++)
            nest.Plates[0].Parts.Add(new Part(tab, new Vector(8 + i % 10 * 1.5, 2 + i / 10 * 1.5)));
        using var dialog = new PartLabelsForm(nest, new PartLabelSettings());

        Assert.Equal(40m, dialog.BoxWeightBox.Value);
        Assert.Equal("1", dialog.BoxLabelsFor("SYN-TAB"));
        Assert.Equal("", dialog.BoxLabelsFor("1001 A01 PT01"));
        Assert.Equal("3 part labels + 1 box label on 1 sheet", dialog.Summary);

        dialog.BoxWeightBox.Value = 1;
        Assert.Equal("2 (37 each)", dialog.BoxLabelsFor("SYN-TAB"));
        Assert.Equal("3 part labels + 2 box labels on 1 sheet", dialog.Summary);
        Assert.Equal(1, dialog.Settings.MaxBoxWeight);
        Assert.Equal(1, dialog.Options.MaxBoxWeight);

        dialog.BoxWeightBox.Value = 0.02m;
        Assert.Equal("40 (1 each: a part weighs over 0.02 lb)", dialog.BoxLabelsFor("SYN-TAB"));
    });

    [Fact]
    public void WithNoDensityTheBoxLabelsAreNotSplitAndTheCountSaysWhy() => RunSta(() =>
    {
        var nest = CreateJob("label job");
        nest.Material = new Material("Mystery", "", 0);
        var tab = new Drawing("SYN-TAB", TestPrograms.Rectangle(1, 0.75));
        nest.Drawings.Add(tab);
        nest.Plates[0].Parts.Add(new Part(tab, new Vector(10, 2)));

        using var dialog = new PartLabelsForm(nest, new PartLabelSettings());
        Assert.Equal("1 (no weight: not split)", dialog.BoxLabelsFor("SYN-TAB"));
        Assert.EndsWith(PartLabelExport.NoWeightNote, dialog.Summary);

        // The machine catalog's density weighs them.
        using var weighed = new PartLabelsForm(nest, new PartLabelSettings(), 0.2836);
        Assert.Equal("1", weighed.BoxLabelsFor("SYN-TAB"));
        Assert.Equal("3 part labels + 1 box label on 1 sheet", weighed.Summary);
    });

    [Fact]
    public void ChoicesForOtherNestsDrawingsAreKept() => RunSta(() =>
    {
        var saved = new PartLabelSettings().WithChoices(
            [new KeyValuePair<string, PartLabelChoice>("SYN-ELSEWHERE", PartLabelChoice.Box),
             new KeyValuePair<string, PartLabelChoice>("1001 A01 PT01", PartLabelChoice.Box)]);
        using var dialog = new PartLabelsForm(CreateJob("label job"), saved);

        Assert.Equal("Box label", dialog.PrintsFor("1001 A01 PT01"));
        dialog.SetChoice("1001 A01 PT01", PartLabelChoice.Auto);

        Assert.Equal(PartLabelChoice.Box, dialog.Settings.ChoiceFor("SYN-ELSEWHERE"));
        Assert.Equal(PartLabelChoice.Auto, dialog.Settings.ChoiceFor("1001 A01 PT01"));
        Assert.Equal("3 labels on 1 sheet", dialog.Summary);
    });

    [Fact]
    public void SwitchingToASmallerSheetKeepsTheStartOnIt() => RunSta(() =>
    {
        using var dialog = new PartLabelsForm(CreateJob("label job"), new PartLabelSettings { StartRow = 9, StartColumn = 3 });

        dialog.LayoutCombo.SelectedIndex = 1;

        Assert.Equal((5, 2), (dialog.SheetPicker.StartRow, dialog.SheetPicker.StartColumn));
    });

    [Fact]
    public void MenuWritesLabelsAndRemembersTheChoices() => RunSta(() =>
    {
        using var host = new TestMainForm();
        host.Show();
        var nest = CreateJob("label job");
        using var form = new EditNestForm(nest) { MdiParent = host };
        form.PlateView.SetOverlapAutoCheck(null);
        form.Show();
        var menu = (ToolStripMenuItem)host.MainMenuStrip!.Items.Find("mnuFileViewPartLabels", true).Single();
        Assert.True(menu.Enabled);
        host.Choose = dialog => dialog.LayoutCombo.SelectedIndex = 1;

        menu.PerformClick();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (host.Viewed.Count == 0 && host.Failures.Count == 0 && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }

        Assert.Empty(host.Failures);
        var path = Assert.Single(host.Viewed);
        try
        {
            Assert.Equal("label job.labels.pdf", Path.GetFileName(path));
            using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            Assert.Equal(1, pdf.PageCount);
            var remembered = PartLabelSettings.Read(UserSettingsFile.Read(AppDataSettingsProvider.DefaultPath));
            Assert.Same(LabelSheetLayout.Avery5163, remembered.Layout);
        }
        finally
        {
            NestReportViewerForm.DeleteReportFolder(path);
            UserSettingsFile.Update(AppDataSettingsProvider.DefaultPath, settings =>
            {
                settings.Remove(PartLabelSettings.LayoutName);
                settings.Remove(PartLabelSettings.BarcodeName);
                settings.Remove(PartLabelSettings.StartRowName);
                settings.Remove(PartLabelSettings.StartColumnName);
                settings.Remove(PartLabelSettings.BoxesPerPlateName);
                settings.Remove(PartLabelSettings.ChoicesName);
            });
        }
    });

    private static Nest CreateJob(string name)
    {
        var nest = new Nest(name)
        {
            Units = Units.Inches,
            Customer = "Acme",
            Material = new Material("Steel", "A36", 0.2836),
            Thickness = 0.125,
        };
        var drawing = new Drawing("1001 A01 PT01", TestPrograms.Rectangle(4, 2));
        drawing.Quantity.Required = 3;
        nest.Drawings.Add(drawing);
        var first = new Plate(24, 48) { Quantity = 1 };
        first.Parts.Add(new Part(drawing, new Vector(2, 2)));
        var second = new Plate(24, 48) { Quantity = 2 };
        second.Parts.Add(new Part(drawing, new Vector(4, 4)));
        nest.Plates.Add(first);
        nest.Plates.Add(second);
        return nest;
    }

    private sealed class TestMainForm : MainForm
    {
        public List<string> Failures { get; } = [];
        public List<string> Viewed { get; } = [];
        public Action<PartLabelsForm>? Choose { get; set; }

        protected override void OnLoad(EventArgs e) { }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { }

        internal override DialogResult ShowPartLabelsDialog(PartLabelsForm dialog)
        {
            Choose?.Invoke(dialog);
            return DialogResult.OK;
        }

        internal override void ShowLabelViewer(string pdfPath, string nestName, string suggestedFileName) =>
            Viewed.Add(pdfPath);

        internal override void LabelFailure(Exception error) => Failures.Add(error.Message);

        internal override void LabelNotice(string text) => Failures.Add(text);
    }

    [Fact]
    public void LibraryDialogTakesQuantitiesAndHasNoPlates() => RunSta(() =>
    {
        LibraryLabelItem Item(string name, double length, double width) =>
            new(new Drawing(name, TestPrograms.Rectangle(length, width)), 1)
            {
                Customer = "Acme",
                Material = "0.25\" Steel A36",
                Thickness = 0.25,
                Density = 0.2836,
            };
        using var dialog = new PartLabelsForm([Item("SYN-PLATE", 4, 2), Item("SYN-TAB", 1, 0.75)],
            new PartLabelSettings { MaxBoxWeight = 0 });

        Assert.False(dialog.PlatesList.Parent!.Visible);
        Assert.False(dialog.BoxesPerPlateBox.Visible);
        Assert.Same(dialog.PartsTab, dialog.Tabs.SelectedTab);
        Assert.Equal("Part labels (auto)", dialog.PrintsFor("SYN-PLATE"));
        Assert.Equal("Box label (auto)", dialog.PrintsFor("SYN-TAB"));
        Assert.Equal("1 part label + 1 box label on 1 sheet", dialog.Summary);

        dialog.SetQuantity(0, 12);
        dialog.SetQuantity(1, 50);
        Assert.Equal("12 part labels + 1 box label on 1 sheet", dialog.Summary);
        Assert.Equal([12L, 50L], dialog.Items.Select(item => item.Quantity));

        // 1 lb holds 18 of the 0.053 lb tabs: 50 take three box labels.
        dialog.BoxWeightBox.Value = 1;
        Assert.Equal("3 (18 each)", dialog.BoxLabelsFor("SYN-TAB"));
        Assert.Equal("12 part labels + 3 box labels on 1 sheet", dialog.Summary);

        dialog.SetChoice("SYN-TAB", PartLabelChoice.SkipOnce);
        Assert.Equal("No labels", dialog.PrintsFor("SYN-TAB"));
        Assert.Equal("12 labels on 1 sheet, 1 drawing skipped", dialog.Summary);
        Assert.Equal(PartLabelChoice.SkipOnce, dialog.Options.ChoiceFor("SYN-TAB"));

        dialog.SetQuantity(0, 0);
        dialog.SetQuantity(1, 0);
        Assert.Equal("No parts to label.", dialog.Summary);
        Assert.False(dialog.CanView);

        dialog.SetQuantity(0, LibraryLabelBuilder.MaximumLabels);
        dialog.CopiesBox.Value = 2;
        Assert.False(dialog.CanView);
        Assert.Contains("print fewer at a time", dialog.Summary);
    });

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(90), "The STA test did not complete.");
}
