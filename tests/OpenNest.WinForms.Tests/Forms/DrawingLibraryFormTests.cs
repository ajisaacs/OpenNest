using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.IO;
using OpenNest.Shapes;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

public class DrawingLibraryFormTests
{
    private const string Server = "http://library.test:8090";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public void ListsTheNestFilteredPage_AndAddThenAddAgainRaisesTheQuantity()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-101", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "Deburr both sides");
                var nest = MatchingNest();
                var messages = new List<string>();

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, _, _) => { messages.Add(text); return DialogResult.OK; };
                // Only the adds' downloads are counted here; the preview has its own test.
                form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                var notes = Field<TextBox>(form, "notesBox");
                var quantity = Field<NumericUpDown>(form, "quantityBox");

                PumpUntilListed(grid, "the library page");
                var query = Assert.Single(library.Queries);
                Assert.Equal(("Synthetic Steel", "Grade A", (double?)0.25), (query.MaterialName, query.MaterialGrade, query.Thickness));
                Assert.Equal("SYN-101", grid.Rows[0].Cells["nameColumn"].Value);
                Assert.Equal("Laser", grid.Rows[0].Cells["cutTypeColumn"].Value);
                Assert.Equal("Deburr both sides", notes.Text);

                quantity.Value = 3;
                Add(form);
                quantity.Value = 2;
                Add(form);

                Assert.Empty(messages);
                var drawing = Assert.Single(nest.Drawings);
                Assert.Equal(5, drawing.Quantity.Required);
                Assert.Equal((Server, record.Id, record.Revision), (drawing.Library!.ServerKey, drawing.Library.Id, drawing.Library.Revision));
                Assert.Same(drawing, Assert.Single(form.AddedDrawings));
                Assert.Equal(new[] { (record.Id, record.Revision), (record.Id, record.Revision) }, library.Downloads);
            },
            TestTimeout,
            "The drawing library dialog test did not complete.");
    }

    [Fact]
    public void EachAdd_ShowsTheBannerAndRaisesNestChangedWhileTheDialogIsOpen()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-111", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                var nest = MatchingNest();
                var changed = new List<Drawing>();

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                form.NestChanged += (_, drawing) => changed.Add(drawing);
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                var banner = Field<OpenNest.Controls.NoticeBanner>(form, "addedBanner");
                var quantity = Field<NumericUpDown>(form, "quantityBox");

                PumpUntilListed(grid, "the library page");
                Assert.False(banner.Visible);

                quantity.Value = 3;
                Add(form);
                var drawing = Assert.Single(nest.Drawings);
                Assert.False(banner.InvokeRequired);
                Assert.True(banner.Visible);
                Assert.Equal($"Added 'SYN-111' revision {record.Revision} to the nest, quantity 3.", banner.Message);
                Assert.Same(drawing, Assert.Single(changed));

                quantity.Value = 2;
                Add(form);
                Assert.Equal("Added 2 more of 'SYN-111' to the nest (now 5 required).", banner.Message);
                Assert.Equal(new[] { drawing, drawing }, changed);

                // The In This Nest tab's quantity edits are listed behind the dialog too.
                var nestGrid = Field<DataGridView>(form, "nestGrid");
                Field<TabControl>(form, "tabControl").SelectedTab = Field<TabPage>(form, "nestTab");
                nestGrid.CurrentCell = nestGrid.Rows[0].Cells["nestRequiredColumn"];
                Assert.True(nestGrid.BeginEdit(true));
                nestGrid.EditingControl!.Text = "7";
                nestGrid.NotifyCurrentCellDirty(true);
                Assert.True(nestGrid.EndEdit());
                Assert.Equal(3, changed.Count);
                Assert.Equal(7, drawing.Quantity.Required);
            },
            TestTimeout,
            "The drawing library banner test did not complete.");
    }

    [Fact]
    public void RefusedAdd_ShowsNoBannerAndRaisesNothing()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                library.Add("SYN-313", "Synthetic Steel", "Grade A", 0.25, Units.Millimeters, "");
                var nest = MatchingNest();
                var changed = 0;

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (_, _, _) => DialogResult.OK;
                form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                form.NestChanged += (_, _) => changed++;
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");

                PumpUntilListed(grid, "the library page");
                Add(form);

                Assert.Empty(nest.Drawings);
                Assert.False(Field<OpenNest.Controls.NoticeBanner>(form, "addedBanner").Visible);
                Assert.Equal(0, changed);
            },
            TestTimeout,
            "The drawing library refused-add banner test did not complete.");
    }

    [Fact]
    public void SelectingADrawing_ShowsItsDetailsAndPreviewsItsGeometry()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-505", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                var nest = MatchingNest();

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                var preview = Field<OpenNest.Controls.ShapePreviewControl>(form, "previewBox");

                PumpUntilListed(grid, "the library page");
                Assert.Equal("SYN-505", Field<Label>(form, "detailNameLabel").Text);
                Assert.Equal("Synthetic Steel Grade A", Field<Label>(form, "materialValue").Text);
                Assert.Equal("0.25 in", Field<Label>(form, "thicknessValue").Text);

                Run(form.View.LoadSelectedPreviewAsync());
                PumpUntil(() => preview.Plate.Parts.Count > 0, "the preview");
                Assert.NotNull(Assert.Single(preview.Plate.Parts).BaseDrawing.Program);

                // A cached revision is shown again without another download.
                Run(form.View.LoadSelectedPreviewAsync());
                Assert.Single(preview.Plate.Parts);
                Assert.Single(library.Downloads, d => d == (record.Id, record.Revision));
                Assert.Empty(nest.Drawings);
            },
            TestTimeout,
            "The drawing library preview test did not complete.");
    }

    [Fact]
    public void InThisNestTab_ListsTheNestsDrawings_AndEditsTheirRequiredQuantity()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-606", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                var nest = MatchingNest();
                var local = new RectangleShape { Name = "LOCAL-1", Length = 3, Width = 1 }.GetDrawing();
                local.Quantity.Required = 4;
                nest.Drawings.Add(local);
                var cutoff = new RectangleShape { Name = "CUTOFF", Length = 1, Width = 1 }.GetDrawing();
                cutoff.IsCutOff = true;
                nest.Drawings.Add(cutoff);

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                var nestGrid = Field<DataGridView>(form, "nestGrid");
                var nestTab = Field<TabPage>(form, "nestTab");

                Assert.Equal("In This Nest (1)", nestTab.Text);
                Assert.Equal("LOCAL-1", Assert.Single(nestGrid.Rows.Cast<DataGridViewRow>()).Cells["nestNameColumn"].Value);
                Assert.Equal("Not from the library", nestGrid.Rows[0].Cells["nestLibraryColumn"].Value);

                PumpUntilListed(grid, "the library page");
                Field<NumericUpDown>(form, "quantityBox").Value = 2;
                Add(form);
                Assert.Equal("In This Nest (2)", nestTab.Text);
                Assert.Equal($"Revision {record.Revision}", nestGrid.Rows[1].Cells["nestLibraryColumn"].Value);
                Assert.Equal(2, nestGrid.Rows[1].Cells["nestRequiredColumn"].Value);

                Field<TabControl>(form, "tabControl").SelectedTab = nestTab;
                var required = nestGrid.Rows[0].Cells["nestRequiredColumn"];

                nestGrid.CurrentCell = required;
                Assert.True(nestGrid.BeginEdit(true));
                nestGrid.EditingControl!.Text = "-1";
                nestGrid.NotifyCurrentCellDirty(true);
                // Leaving the cell validates it and keeps the editor open on a bad number.
                Assert.Throws<InvalidOperationException>(() => nestGrid.CurrentCell = nestGrid.Rows[0].Cells["nestNameColumn"]);
                Assert.NotEmpty(nestGrid.Rows[0].ErrorText);
                // A commit that skips validation is refused when it is applied.
                nestGrid.EndEdit();
                Assert.Equal(4, local.Quantity.Required);
                Assert.Equal(4, required.Value);
                Assert.False(form.QuantitiesChanged);

                Assert.True(nestGrid.BeginEdit(true));
                nestGrid.EditingControl!.Text = "9";
                nestGrid.NotifyCurrentCellDirty(true);
                Assert.True(nestGrid.EndEdit());
                Assert.Equal(9, local.Quantity.Required);
                Assert.Equal(9, nestGrid.Rows[0].Cells["nestRemainingColumn"].Value);
                Assert.True(form.QuantitiesChanged);
                Assert.Contains("11 parts required", Field<Label>(form, "nestSummaryLabel").Text);
            },
            TestTimeout,
            "The In This Nest tab test did not complete.");
    }

    [Fact]
    public void MismatchWarning_IsShownBeforeTheAdd_AndCancelLeavesTheNestAlone()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                library.Add("SYN-202", "Other Steel", "Grade B", 0.1875, Units.Inches, "");
                var nest = MatchingNest();
                var answers = new Queue<DialogResult>(new[] { DialogResult.Cancel, DialogResult.OK });
                var messages = new List<string>();

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, buttons, _) =>
                {
                    messages.Add(text);
                    Assert.Equal(MessageBoxButtons.OKCancel, buttons);
                    return answers.Dequeue();
                };
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                var showAll = Field<CheckBox>(form, "showAllCheckBox");

                showAll.Checked = true;
                PumpUntilListed(grid, "the unfiltered page");
                Assert.Equal(("", "", (double?)null), (library.Queries[^1].MaterialName, library.Queries[^1].MaterialGrade, library.Queries[^1].Thickness));

                Add(form);
                Assert.Empty(nest.Drawings);
                Add(form);

                Assert.Equal(2, messages.Count);
                Assert.Contains("thickness 0.1875 (nest 0.25)", messages[0]);
                Assert.Contains("cut pins are dropped", messages[0]);
                Assert.Single(nest.Drawings);
            },
            TestTimeout,
            "The drawing library mismatch test did not complete.");
    }

    [Fact]
    public void Refusal_IsShownAndNothingIsAdded()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                library.Add("SYN-303", "Synthetic Steel", "Grade A", 0.25, Units.Millimeters, "");
                var nest = MatchingNest();
                var messages = new List<string>();

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, buttons, _) => { messages.Add(text); return DialogResult.OK; };
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");

                PumpUntilListed(grid, "the library page");
                Add(form);

                Assert.Contains("millimeters", Assert.Single(messages));
                Assert.Empty(nest.Drawings);
                Assert.Empty(form.AddedDrawings);
            },
            TestTimeout,
            "The drawing library refusal test did not complete.");
    }

    [Fact]
    public void EditSettings_SavesCutFirstAsANewRevision_AndTheAddAppliesIt()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-404", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "Test square");
                var nest = MatchingNest();

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                form.View.EditDrawing = edit =>
                {
                    using var editor = new EditLibraryDrawingForm(edit) { LoadMaterialCatalog = Array.Empty<MaterialConfig> };
                    editor.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                    editor.Show();
                    var save = Field<Button>(editor, "saveButton");
                    Assert.False(save.Enabled);
                    Field<CheckBox>(editor, "cutFirstCheckBox").Checked = true;
                    Assert.True(save.Enabled);
                    Run(editor.SaveAsync());
                    return editor.Saved;
                };
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                PumpUntilListed(grid, "the library page");
                Assert.Equal("", grid.Rows[0].Cells["cutFirstColumn"].Value);

                Run(form.View.EditSelectedAsync());
                PumpUntil(() => Equals(grid.Rows[0].Cells["revisionColumn"].Value, record.Revision + 1), "the reloaded page");

                var update = Assert.Single(library.MetadataUpdates);
                Assert.Equal((record.Id, record.Revision), (update.Id, update.ExpectedRevision));
                Assert.True(update.Record.Settings.CutFirst);
                Assert.Equal("Test square", update.Record.Notes);
                Assert.Equal("Yes", grid.Rows[0].Cells["cutFirstColumn"].Value);

                SelectFirstRow(grid);
                Add(form);
                Assert.True(Assert.Single(nest.Drawings).CutFirst);
            },
            TestTimeout,
            "The drawing library edit test did not complete.");
    }

    [Fact]
    public void EditDrawing_SavesNewDetailsAsANewRevision_KeepingUnits()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-405", "", "", 0, Units.Inches, "Test square");
                var nest = MatchingNest();

                using var form = new DrawingLibraryForm(library, Server, nest);
                form.View.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                form.View.EditDrawing = edit =>
                {
                    using var editor = new EditLibraryDrawingForm(edit) { LoadMaterialCatalog = Array.Empty<MaterialConfig> };
                    editor.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                    editor.Show();
                    var save = Field<Button>(editor, "saveButton");
                    Assert.Equal("SYN-405", Field<TextBox>(editor, "nameBox").Text);
                    Assert.Equal("in", Field<Label>(editor, "unitsLabel").Text);
                    Assert.False(save.Enabled);
                    Field<TextBox>(editor, "nameBox").Text = "SYN-405B";
                    Field<ComboBox>(editor, "materialBox").Text = "Synthetic Stainless";
                    Field<ComboBox>(editor, "gradeBox").Text = "304";
                    Field<OpenNest.Controls.ThicknessComboBox>(editor, "thicknessBox").Value = 0.1875;
                    Field<ComboBox>(editor, "cutTypeBox").SelectedItem = "Waterjet";
                    Assert.True(save.Enabled);
                    Field<TextBox>(editor, "nameBox").Text = " ";
                    Assert.False(save.Enabled);
                    Field<TextBox>(editor, "nameBox").Text = "SYN-405B";
                    Run(editor.SaveAsync());
                    return editor.Saved;
                };
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                PumpUntilListed(grid, "the library page");

                Run(form.View.EditSelectedAsync());
                PumpUntil(() => Equals(grid.Rows[0].Cells["nameColumn"].Value, "SYN-405B"), "the reloaded page");

                var update = Assert.Single(library.MetadataUpdates);
                Assert.Equal((record.Id, record.Revision), (update.Id, update.ExpectedRevision));
                Assert.Equal(("SYN-405B", "Synthetic Stainless", "304", 0.1875, CutType.Waterjet, Units.Inches),
                    (update.Record.Name, update.Record.MaterialName, update.Record.MaterialGrade, update.Record.Thickness,
                        update.Record.CutType, update.Record.Units));
                Assert.Equal("Waterjet", grid.Rows[0].Cells["cutTypeColumn"].Value);
            },
            TestTimeout,
            "The drawing library details edit test did not complete.");
    }

    [Fact]
    public void EditDrawing_WarnsBeforeDuplicatingAnotherDrawing_AndCancelSavesNothing()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-606", "", "", 0, Units.Millimeters, "No material yet");
                var twin = library.Add("SYN-707", "Synthetic Steel", "Grade A", 6.35, Units.Millimeters, "");
                var warnings = new List<string>();
                var answer = DialogResult.Cancel;

                using var editor = new EditLibraryDrawingForm(new DrawingLibraryEditSession(library, record, "Synthetic operator"))
                {
                    LoadMaterialCatalog = Array.Empty<MaterialConfig>,
                };
                editor.ShowMessage = (text, _, _) => { warnings.Add(text); return answer; };
                editor.Show();
                Field<TextBox>(editor, "nameBox").Text = "SYN-707";
                Field<ComboBox>(editor, "materialBox").Text = "Synthetic Steel";
                Field<ComboBox>(editor, "gradeBox").Text = "Grade A";
                Field<OpenNest.Controls.ThicknessComboBox>(editor, "thicknessBox").Value = 6.35;

                // The new details duplicate SYN-707: canceling the warning saves nothing.
                Run(editor.SaveAsync());
                Assert.Contains("'SYN-707'", Assert.Single(warnings));
                Assert.Empty(library.MetadataUpdates);
                Assert.Null(editor.Saved);

                Field<TextBox>(editor, "nameBox").Text = "SYN-606";
                Field<ComboBox>(editor, "cutTypeBox").SelectedItem = "Plasma";
                answer = DialogResult.OK;
                Run(editor.SaveAsync());

                Assert.Single(warnings);
                var update = Assert.Single(library.MetadataUpdates);
                Assert.Equal(("SYN-606", "Synthetic Steel", "Grade A", 6.35, Units.Millimeters, CutType.Plasma),
                    (update.Record.Name, update.Record.MaterialName, update.Record.MaterialGrade, update.Record.Thickness,
                        update.Record.Units, update.Record.CutType));
                Assert.NotEqual(twin.Id, editor.Saved!.Id);
            },
            TestTimeout,
            "The edit drawing duplicate warning test did not complete.");
    }

    [Fact]
    public void EditDrawing_OffersTheLibrarysAndCatalogsValues_WithoutChangingTheEdit()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-801", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                library.Add("SYN-802", "synthetic  steel", "Grade B", 0.1875, Units.Inches, "");
                library.Add("SYN-803", "Synthetic Brass", "", 3, Units.Millimeters, "");

                using var editor = new EditLibraryDrawingForm(new DrawingLibraryEditSession(library, record, "Synthetic operator"))
                {
                    LoadMaterialCatalog = () => new[] { new MaterialConfig { Name = "Synthetic Steel", Grade = "Grade C" } },
                };
                editor.Show();
                Run(editor.LoadChoicesAsync());

                Assert.Contains("Synthetic customer", Field<ComboBox>(editor, "customerBox").Items.Cast<string>());
                var materials = Field<ComboBox>(editor, "materialBox").Items.Cast<string>().ToList();
                Assert.Contains("Synthetic Brass", materials);
                Assert.Single(materials, m => SharedListNames.Key(m) == "SYNTHETIC STEEL");
                Assert.Equal(new[] { "Grade A", "Grade B", "Grade C" }, Field<ComboBox>(editor, "gradeBox").Items.Cast<string>());
                var thickness = Field<OpenNest.Controls.ThicknessComboBox>(editor, "thicknessBox");
                Assert.Equal(StandardThicknesses.Format(0.25, Units.Inches), thickness.Items[0]);

                // Without a grade the material's other thicknesses are listed first too; millimeter ones never are.
                Field<ComboBox>(editor, "gradeBox").Text = "";
                Assert.Equal(new object[] { StandardThicknesses.Format(0.1875, Units.Inches), StandardThicknesses.Format(0.25, Units.Inches) },
                    thickness.Items.Cast<object>().Take(2));
                Field<ComboBox>(editor, "gradeBox").Text = "Grade A";
                Assert.False(Field<Button>(editor, "saveButton").Enabled);
                Assert.Equal(record.Thickness, editor.ReadDetails().Thickness);
            },
            TestTimeout,
            "The edit drawing choices test did not complete.");
    }

    [Fact]
    public void EditDrawing_ColorCanBeMadeAutomatic_AndResetToTheStoredColor()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-811", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                var custom = System.Drawing.Color.FromArgb(255, 40, 50, 60).ToArgb();
                record.Settings = new DrawingNestingSettings { ColorArgb = custom };

                using var editor = new EditLibraryDrawingForm(new DrawingLibraryEditSession(library, record, "Synthetic operator"))
                {
                    LoadMaterialCatalog = Array.Empty<MaterialConfig>,
                };
                editor.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                editor.Show();
                var save = Field<Button>(editor, "saveButton");
                var automatic = Field<Button>(editor, "automaticColorButton");
                var reset = Field<Button>(editor, "resetColorButton");
                Assert.Equal((true, false), (automatic.Enabled, reset.Enabled));
                Assert.StartsWith("Custom: #28323C", Field<Label>(editor, "colorModeLabel").Text);

                automatic.PerformClick();
                Assert.Equal(0, editor.ReadSettings().ColorArgb);
                Assert.Equal((false, true, true), (automatic.Enabled, reset.Enabled, save.Enabled));
                Assert.StartsWith("Automatic", Field<Label>(editor, "colorModeLabel").Text);

                reset.PerformClick();
                Assert.Equal(custom, editor.ReadSettings().ColorArgb);
                Assert.Equal((true, false, false), (automatic.Enabled, reset.Enabled, save.Enabled));

                automatic.PerformClick();
                Run(editor.SaveAsync());
                Assert.Equal(0, Assert.Single(library.MetadataUpdates).Record.Settings.ColorArgb);
            },
            TestTimeout,
            "The edit drawing color test did not complete.");
    }

    [Fact]
    public void EditDrawing_RotationDialAndAngleBoxesStayInStep()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-821", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                record.Settings = new DrawingNestingSettings
                {
                    StartAngle = 0,
                    EndAngle = System.Math.PI / 2,
                    StepAngle = OpenNest.Math.Angle.ToRadians(15),
                };

                using var editor = new EditLibraryDrawingForm(new DrawingLibraryEditSession(library, record, "Synthetic operator"))
                {
                    LoadMaterialCatalog = Array.Empty<MaterialConfig>,
                };
                editor.Show();
                var dial = Field<OpenNest.Controls.RotationRangeDial>(editor, "rotationDial");
                var summary = Field<Label>(editor, "rotationSummaryLabel");
                Assert.Equal((0d, 90d, 15d), (dial.StartAngle, dial.EndAngle, dial.StepAngle));
                Assert.Contains("tries 7 angles", summary.Text);
                Assert.False(Field<Button>(editor, "saveButton").Enabled);

                Field<NumericUpDown>(editor, "endBox").Value = 120;
                Assert.Equal(120d, dial.EndAngle);

                dial.ActiveHandle = OpenNest.Controls.DialHandle.Start;
                dial.MoveActive(15);
                Assert.Equal(15m, Field<NumericUpDown>(editor, "startBox").Value);
                Assert.Equal(OpenNest.Math.Angle.ToRadians(15), editor.ReadSettings().StartAngle, 12);
                Assert.Contains("15° to 120° every 15°: tries 8 angles", summary.Text);

                Field<CheckBox>(editor, "allow180CheckBox").Checked = true;
                Assert.True(dial.Allow180Equivalent);
                Assert.Contains("tries 16 angles", summary.Text);
                Assert.True(Field<Button>(editor, "saveButton").Enabled);
            },
            TestTimeout,
            "The edit drawing rotation dial test did not complete.");
    }

    [Theory]
    [InlineData(0, 0, 0, false, "Automatic")]
    [InlineData(90, 0, 15, false, "end is before the start")]
    [InlineData(45, 45, 360, false, "Fixed at 45°: tries 1 angle.")]
    [InlineData(0, 90, 90, false, "0° to 90° every 90°: tries 2 angles.")]
    [InlineData(0, 90, 45, true, "0° to 90° every 45°, and 180° from each: tries 6 angles.")]
    public void DescribeRotation_SaysWhatTheEnginesTry(double start, double end, double step, bool allow180, string expected) =>
        Assert.Contains(expected, EditLibraryDrawingForm.DescribeRotation(start, end, step, allow180));

    [Fact]
    public void WithoutANest_ListsEveryDrawing_HasNoAdd_AndEditsOnDoubleClick()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-909", "", "", 0, Units.Inches, "");
                var edited = new List<DrawingLibraryEditSession>();

                using var form = new DrawingLibraryForm(library, Server, null);
                form.View.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException(text);
                form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                form.View.EditDrawing = edit =>
                {
                    edited.Add(edit);
                    var save = edit.SaveAsync(edit.Details with { MaterialName = "Synthetic Steel", Thickness = 0.25 },
                        edit.Listed.Notes, edit.Listed.Settings ?? new DrawingNestingSettings());
                    return Run(save);
                };
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                PumpUntilListed(grid, "the library page");

                var query = Assert.Single(library.Queries);
                Assert.Equal(("", "", (double?)null), (query.MaterialName, query.MaterialGrade, query.Thickness));
                Assert.DoesNotContain(Field<TabPage>(form, "nestTab"), Field<TabControl>(form, "tabControl").TabPages.Cast<TabPage>());
                Assert.False(Field<Button>(form, "addButton").Visible);
                Assert.Equal("Edit Drawing...", Field<Button>(form, "editButton").Text);
                Add(form);
                Assert.Empty(library.Downloads);

                typeof(DataGridView).GetMethod("OnCellDoubleClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(grid, new object[] { new DataGridViewCellEventArgs(0, 0) });
                PumpUntil(() => Equals(grid.Rows[0].Cells["revisionColumn"].Value, record.Revision + 1), "the reloaded page");

                Assert.Equal(record.Id, Assert.Single(edited).Listed.Id);
                Assert.Equal("Synthetic Steel", grid.Rows[0].Cells["materialColumn"].Value);
            },
            TestTimeout,
            "The library-only dialog test did not complete.");
    }

    [Fact]
    public void FilterButton_SendsTheChosenFilter_AndListsMeasuredSizeAndHoles()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var record = library.Add("SYN-WASHER", "Synthetic Steel", "Grade A", 0.1046, Units.Inches, "");
                record.Geometry = new DrawingGeometrySummary { Version = 1, Length = 3.5, Width = 2, Area = 6, Holes = 2 };
                var chosen = new DrawingLibraryFilter { MinThickness = 0.0598, MaxThickness = 0.1875, MaxLength = 4, MinHoles = 2 };
                DrawingLibraryFilter offered = null!;
                IReadOnlyList<string> customers = null!;

                using var form = new DrawingLibraryForm(library, Server, nest: null);
                form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                form.View.ChooseFilter = (filter, names) => { offered = filter; customers = names; return chosen; };
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                PumpUntilListed(grid, "the library page");
                Assert.Equal("3.5 x 2", grid.Rows[0].Cells["sizeColumn"].Value);
                Assert.Equal(2, grid.Rows[0].Cells["holesColumn"].Value);

                Run(form.View.ChangeFilterAsync());

                Assert.Same(DrawingLibraryFilter.None, offered);
                Assert.Equal(new[] { "Synthetic customer" }, customers);
                Assert.Same(chosen, library.Queries[^1].Filter);
                Assert.Equal("Filter (on)...", Field<Button>(form, "filterButton").Text);
                Assert.EndsWith("Filter: Thickness 0.0598-0.1875 in (or none); Length up to 4 in; Holes 2+.",
                    Field<Label>(form, "filterLabel").Text);

                // Choosing the same filter again sends nothing.
                var sent = library.Queries.Count;
                Run(form.View.ChangeFilterAsync());
                Assert.Equal(sent, library.Queries.Count);
            },
            TestTimeout,
            "The drawing library filter test did not complete.");
    }

    [Fact]
    public void Export_SavesTheSelectedDrawing_AndTheListedPageToAFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"opennest-library-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            StaTestThread.Run(
                () =>
                {
                    var library = new FakeLibrary();
                    var record = library.Add("SYN-EXPORT", "", "", 0, Units.Millimeters, "");
                    var messages = new List<string>();

                    using var form = new DrawingLibraryForm(library, Server, nest: null);
                    form.View.ShowMessage = (text, _, _) => { messages.Add(text); return DialogResult.OK; };
                    form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                    var single = Path.Combine(folder, "one.svg");
                    form.View.ChooseExportFile = chosen =>
                    {
                        Assert.Same(record, chosen);
                        return (single, new OpenNest.Desktop.LibraryExportChoice("SVG (*.svg)", OpenNest.Desktop.LibraryExportFormat.Svg));
                    };
                    form.View.ChooseExportFolder = () => folder;
                    form.Show();
                    var grid = Field<DataGridView>(form, "drawingGrid");
                    PumpUntilListed(grid, "the library page");
                    Assert.True(Field<Button>(form, "exportButton").Enabled);

                    RunFromUi(form.View.ExportSelectedAsync);
                    Assert.Contains("mm", File.ReadAllText(single));
                    Assert.StartsWith("Exported 'SYN-EXPORT' revision 2", Field<Label>(form, "statusLabel").Text);

                    RunFromUi(() => form.View.ExportListedAsync(OpenNest.Desktop.LibraryExportFormat.Dxf));
                    Assert.NotEmpty(Dxf.GetGeometry(Path.Combine(folder, "SYN-EXPORT.dxf")));

                    // A second run asks once before replacing the file it wrote.
                    RunFromUi(() => form.View.ExportListedAsync(OpenNest.Desktop.LibraryExportFormat.Dxf));
                    Assert.Contains("1 of the 1 files already exist", Assert.Single(messages));
                    Assert.Equal(3, library.Downloads.Count);
                },
                TestTimeout,
                "The drawing library export test did not complete.");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static Nest MatchingNest() => new("Synthetic job")
    {
        Units = Units.Inches,
        Thickness = 0.25,
        Material = new Material("Synthetic Steel", "Grade A"),
    };

    /// <summary>Adds the selected drawing and waits for it, as from the button (see <see cref="RunFromUi"/>).</summary>
    private static void Add(DrawingLibraryForm form) => RunFromUi(form.View.AddSelectedAsync);

    /// <summary>Prints the label queue and waits for it, as from the button (see <see cref="RunFromUi"/>).</summary>
    private static void Print(DrawingLibraryForm form) => RunFromUi(form.View.PrintLabelQueueAsync);

    /// <summary>
    /// Starts a view command and waits for it as its button would. Each DoEvents leaves a plain
    /// synchronization context on the thread, so the WinForms one is put back first: as in the
    /// dialog's own message loop, the command's awaits and progress updates then return to the UI
    /// thread. On the thread pool, setting a label's text can fail to create a window handle and
    /// crash the test host.
    /// </summary>
    private static void RunFromUi(Func<Task> command)
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Run(command());
    }

    // A faulted task rethrows here, so a failed step reports its own error instead of a later timeout.
    private static void Run(Task task)
    {
        PumpUntil(() => task.IsCompleted, "the command to finish");
        task.GetAwaiter().GetResult();
    }

    private static T Run<T>(Task<T> task)
    {
        Run((Task)task);
        return task.Result;
    }

    [Fact]
    public void LabelQueue_GathersDrawingsAndPrintsThemInOneRun()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new FakeLibrary();
                var plate = library.Add("SYN-201", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                library.Add("SYN-202", "Synthetic Steel", "Grade A", 0.25, Units.Inches, "");
                var bracket = library.Add("SYN-203", "Synthetic Steel", "Grade A", 0.1345, Units.Inches, "");
                var messages = new List<string>();
                var queue = new OpenNest.Desktop.LibraryLabelQueue();
                var offers = new List<IReadOnlyList<OpenNest.Reporting.LibraryLabelItem>>();
                var accept = false;
                string shown = null;
                var uiThread = Environment.CurrentManagedThreadId;
                var offThread = new List<string>();

                using var form = new DrawingLibraryForm(library, Server, nest: null);
                form.View.ShowMessage = (text, _, _) => { messages.Add(text); return DialogResult.OK; };
                form.View.LoadPreview = (_, _) => Task.FromResult<Drawing>(null!);
                form.View.LoadMachines = () => [];
                form.View.LabelQueue = queue;
                form.View.ChooseLabels = items =>
                {
                    if (Environment.CurrentManagedThreadId != uiThread)
                        offThread.Add("ChooseLabels");
                    offers.Add(items);
                    return (accept, items.Select((item, index) => item with { Quantity = index == 0 ? 3 : 2 }).ToList(),
                        new OpenNest.Reporting.PartLabelOptions());
                };
                form.View.ShowLabels = (path, _) =>
                {
                    if (Environment.CurrentManagedThreadId != uiThread)
                        offThread.Add("ShowLabels");
                    shown = path;
                };
                form.Show();
                var grid = Field<DataGridView>(form, "drawingGrid");
                var button = Field<Button>(form, "labelQueueButton");
                PumpUntil(() => grid.Rows.Count == 3, "the library page");
                Assert.False(button.Enabled);

                // Two separate picks (as from two searches) gather in one queue; a repeat is not doubled.
                grid.ClearSelection();
                grid.Rows[0].Selected = true;
                form.View.AddSelectedToLabelQueue();
                grid.ClearSelection();
                grid.Rows[0].Selected = true;
                grid.Rows[2].Selected = true;
                form.View.AddSelectedToLabelQueue();
                Assert.Equal(new[] { plate.Id, bracket.Id }, queue.Entries.Select(entry => entry.Record.Id));
                Assert.Equal("Label Queue (2)...", button.Text);
                Assert.True(button.Enabled);

                // Canceling keeps the drawings and the quantities entered.
                Print(form);
                Assert.Null(shown);
                Assert.Equal(new[] { 3L, 2L }, queue.Entries.Select(entry => entry.Quantity));

                accept = true;
                Print(form);

                Assert.Empty(messages);
                // The dialogs are asked for on the UI thread, as from the button.
                Assert.Empty(offThread);
                Assert.Equal(new[] { "SYN-201", "SYN-203" }, offers[1].Select(item => item.Drawing.Name));
                Assert.Equal(new[] { 3L, 2L }, offers[1].Select(item => item.Quantity));
                Assert.Equal("Synthetic customer", offers[1][0].Customer);
                Assert.NotNull(shown);
                Assert.True(File.Exists(shown));
                Assert.Equal(0, queue.Count);
                Assert.Equal("Label Queue (0)...", button.Text);
                OpenNest.Forms.NestReportViewerForm.DeleteReportFolder(shown);
            },
            TestTimeout,
            "The library labels test did not complete.");
    }

    /// <summary>
    /// Waits for the one-row page, then makes that row current. The grid only picks a current
    /// row on its own when the row is already laid out as displayed, which a CI desktop does not
    /// guarantee; without one every Add/Edit is a silent no-op.
    /// </summary>
    private static void PumpUntilListed(DataGridView grid, string what)
    {
        PumpUntil(() => grid.Rows.Count == 1, what);
        SelectFirstRow(grid);
    }

    private static void SelectFirstRow(DataGridView grid) => grid.CurrentCell = grid.Rows[0].Cells["nameColumn"];

    private static T Field<T>(object owner, string name) =>
        TestReflection.Field<T>(owner is DrawingLibraryForm dialog ? dialog.View : owner, name);

    /// <summary>Serves every record (ignoring filters) and real packages by revision.</summary>
    private sealed class FakeLibrary : IDrawingLibraryStore
    {
        private readonly List<DrawingLibraryRecord> _records = new();
        private readonly Dictionary<(Guid, int), byte[]> _packages = new();

        public List<DrawingLibraryQuery> Queries { get; } = new();

        public List<(Guid, int)> Downloads { get; } = new();

        public DrawingLibraryRecord Add(string name, string material, string grade, double thickness, Units units, string notes)
        {
            var drawing = new RectangleShape { Name = name, Length = 4, Width = 2 }.GetDrawing();
            var package = DrawingPackage.Write(drawing, units);
            var record = new DrawingLibraryRecord
            {
                Id = Guid.NewGuid(),
                Revision = 2,
                Name = name,
                Customer = "Synthetic customer",
                MaterialName = material,
                MaterialGrade = grade,
                Thickness = thickness,
                Units = units,
                CutType = CutType.Laser,
                Notes = notes,
                PackageSha256 = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant(),
                SavedAt = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc),
            };
            _records.Add(record);
            _packages[(record.Id, record.Revision)] = package;
            return record;
        }

        public Task<DrawingLibraryPage> QueryAsync(DrawingLibraryQuery query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return Task.FromResult(new DrawingLibraryPage
            {
                Items = _records.ToArray(),
                Total = _records.Count,
                Offset = query.Offset,
                Limit = query.Limit,
            });
        }

        public Task<byte[]?> GetRevisionPackageAsync(Guid id, int revision, CancellationToken cancellationToken = default)
        {
            Downloads.Add((id, revision));
            return Task.FromResult(_packages.TryGetValue((id, revision), out var package) ? package : null);
        }

        public List<(Guid Id, int ExpectedRevision, DrawingLibraryRecord Record)> MetadataUpdates { get; } = new();

        /// <summary>Replaces the listed record with the next revision, keeping its package.</summary>
        public Task<DrawingLibraryRecord> UpdateMetadataAsync(Guid id, DrawingLibraryRecord record, int expectedRevision,
            CancellationToken cancellationToken = default)
        {
            MetadataUpdates.Add((id, expectedRevision, record));
            var index = _records.FindIndex(r => r.Id == id);
            var current = _records[index];
            if (current.Revision != expectedRevision)
                throw new DrawingLibraryConflictException(current);
            var saved = new DrawingLibraryRecord
            {
                Id = id,
                Revision = current.Revision + 1,
                Name = record.Name,
                Customer = record.Customer,
                MaterialName = record.MaterialName,
                MaterialGrade = record.MaterialGrade,
                Thickness = record.Thickness,
                Units = record.Units,
                CutType = record.CutType,
                Notes = record.Notes,
                Settings = record.Settings,
                PackageSha256 = current.PackageSha256,
                SavedAt = current.SavedAt.AddMinutes(1),
            };
            _records[index] = saved;
            _packages[(id, saved.Revision)] = _packages[(id, current.Revision)];
            return Task.FromResult(saved);
        }

        public Task<DrawingLibraryRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DrawingLibraryPage?> GetRevisionsAsync(Guid id, int offset = 0,
            int limit = DrawingLibraryRules.DefaultRevisionLimit, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UploadAsync(DrawingLibraryRecord record, byte[] package,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UpdatePackageAsync(Guid id, DrawingLibraryRecord record, byte[] package,
            int expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
