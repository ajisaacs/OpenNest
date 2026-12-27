using System.Data;
using System.Reflection;
using System.Windows.Forms;
using ClosedXML.Excel;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.IO.Bom;
using static OpenNest.WinForms.Tests.TestReflection;

namespace OpenNest.WinForms.Tests.Forms;

[Collection("Fill operation lifetime")]
public class BomImportFormTests
{
    [Fact]
    public void FileNameWithDxfExtension_RealRowBuilderShowsReady()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var path = files.WriteSquare("acceptance-square");
            var row = Assert.Single(BomImportRows.Build(
                new List<BomItem> { Item("acceptance-square.dxf", qty: 2) }, files.Folder));
            using var form = Show(out var parts);

            form.LoadRows(new[] { row });

            Assert.True(form.Visible);
            Assert.Equal(path, row.DxfPath);
            Assert.Same(row, parts.Rows[0].DataBoundItem);
            Assert.Equal("acceptance-square.dxf", parts.Rows[0].Cells["colFileName"].Value);
            Assert.Equal("Ready", parts.Rows[0].Cells["colStatus"].Value);
            Assert.Equal(BomRowStatus.Ready, row.Status);
            Assert.Single(GroupsTable(form).Rows);
            Assert.Equal(2, GroupTotal(form, 0));
            Assert.True(Field<Button>(form, "btnCreateNests").Enabled);
        });
    }

    [Fact]
    public void BlankThickness_RealRowBuilderResolvesDrawingAndGridEditMakesReadyGroup()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var path = files.WriteSquare("acceptance-square");
            var item = Item("acceptance-square", qty: 3);
            item.Thickness = null;
            var row = Assert.Single(BomImportRows.Build(new List<BomItem> { item }, files.Folder));
            using var form = Show(out var parts);
            form.LoadRows(new[] { row });

            Assert.True(form.Visible);
            Assert.Equal(path, row.DxfPath);
            Assert.Null(row.Thickness);
            Assert.True(row.IsEditable);
            Assert.Equal("Needs thickness", parts.Rows[0].Cells["colStatus"].Value);
            Assert.Empty(GroupsTable(form).Rows);
            Assert.False(Field<Button>(form, "btnCreateNests").Enabled);

            Assert.True(Edit(parts, 0, "colThickness", 0.25.ToString()));

            Assert.Equal(0.25, row.Thickness);
            Assert.Equal(BomRowStatus.Ready, row.Status);
            Assert.Equal("Ready", parts.Rows[0].Cells["colStatus"].Value);
            var group = Assert.Single(GroupsTable(form).Rows.Cast<DataRow>());
            Assert.Equal("Stainless", group["Material"]);
            Assert.Equal(0.25, group["Thickness"]);
            Assert.Equal(1, group["Parts"]);
            Assert.Equal(3, group["Total Qty"]);
            Assert.Equal("1 ready", Field<Label>(form, "lblSummary").Text);
            Assert.True(Field<Button>(form, "btnCreateNests").Enabled);
        });
    }

    [Fact]
    public void AQuantityThatIsNotAWholeNumber_CreatesNothingUntilItIsTyped()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            files.WriteSquare("acceptance-square");
            var item = Item("acceptance-square", qty: 1);
            item.Qty = null;
            item.UnreadQty = "12 EA";
            using var form = Show(out var parts);
            form.LoadRows(BomImportRows.Build(new List<BomItem> { item }, files.Folder));

            Assert.Equal("Qty \"12 EA\" not read", parts.Rows[0].Cells["colStatus"].Value);
            Assert.False(Field<Button>(form, "btnCreateNests").Enabled);

            Assert.True(Edit(parts, 0, "colQty", "12"));

            Assert.Equal("Ready", parts.Rows[0].Cells["colStatus"].Value);
            Assert.Equal(12, GroupTotal(form, 0));
            Assert.True(Field<Button>(form, "btnCreateNests").Enabled);
        });
    }

    [Fact]
    public void DuplicateRows_CreateNestsButtonImportsOneDrawingWithCombinedQuantity()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var path = files.WriteSquare("acceptance-square");
            var rows = BomImportRows.Build(
                new List<BomItem>
                {
                    Item("acceptance-square", qty: 2),
                    Item("acceptance-square.dxf", qty: 3),
                }, files.Folder);
            using var host = new Form { IsMdiContainer = true };
            host.Show();
            using var form = Show(out var parts);
            form.ShowNest = OpenIn(host);
            Field<TextBox>(form, "txtJobName").Text = "Acceptance job";
            form.LoadRows(rows);
            Assert.True(Edit(Field<DataGridView>(form, "dgvGroups"), 0, "colPlateSizes", "10x20"));

            Assert.Equal(2, parts.Rows.Count);
            Assert.All(rows, row => Assert.Equal(path, row.DxfPath));
            Assert.Equal(5, GroupTotal(form, 0));
            var create = Field<Button>(form, "btnCreateNests");
            Assert.True(create.Enabled);

            var messages = new List<string>();
            form.ShowMessage = (text, _) => messages.Add(text);

            try
            {
                create.PerformClick();

                // The nest opening is the result; nothing went wrong, so nothing is said.
                Assert.Empty(messages);
                Assert.False(form.Visible);
                var editor = Assert.IsType<EditNestForm>(Assert.Single(host.MdiChildren));
                Assert.True(editor.Visible);
                var nest = editor.Nest;
                // The main window nests what was created once the dialog has closed.
                Assert.Same(nest, Assert.Single(form.CreatedNests));
                var drawing = Assert.Single(nest.Drawings);
                Assert.Equal("acceptance-square", drawing.Name);
                Assert.Equal(5, drawing.Quantity.Required);
                Assert.NotEmpty(drawing.Program.Codes);
                Assert.Equal(4, drawing.Area, precision: 6);
                Assert.Equal($"Acceptance job - {0.25:0.####} Stainless", nest.Name);
                Assert.Equal("Stainless", nest.Material.Name);
                Assert.Equal(0.25, nest.Thickness);
                Assert.Equal((10.0, 20.0), (nest.PlateDefaults.Size.Width, nest.PlateDefaults.Size.Length));
                Assert.Empty(nest.PlateOptions);
            }
            finally
            {
                foreach (var child in host.MdiChildren)
                    child.Dispose();
            }
        });
    }

    [Fact]
    public void CreateNests_DrawingThatCannotBeImported_SaysSoAndStaysOpen()
    {
        RunSta(() =>
        {
            using var form = Show(out _);
            var messages = new List<string>();
            form.ShowMessage = (text, _) => messages.Add(text);
            form.LoadRows(new[] { Ready("PT01", qty: 1) });

            Field<Button>(form, "btnCreateNests").PerformClick();

            var message = Assert.Single(messages);
            Assert.StartsWith("0 nests created.", message);
            Assert.Contains("PT01: DXF file not found", message);
            Assert.True(form.Visible);
        });
    }

    [Fact]
    public void CreateNests_DrawingReadFromALayout_SaysSoAndMakesTheNest()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var row = Ready("PT07", qty: 1);
            row.DxfPath = OpenNest.IO.Tests.LayoutOnlyDxf.Write(
                Path.Combine(files.Folder, "PT07.dxf"), 10, 4);
            using var form = Show(out _);
            var messages = new List<string>();
            var shown = new List<Nest>();
            form.ShowMessage = (text, _) => messages.Add(text);
            form.ShowNest = nest => shown.Add(nest);
            form.LoadRows(new[] { row });

            Field<Button>(form, "btnCreateNests").PerformClick();

            var message = Assert.Single(messages);
            Assert.StartsWith("1 nest created.", message);
            Assert.Contains(
                "Check these drawings:\nPT07: " + OpenNest.IO.Tests.LayoutOnlyDxf.Note, message);
            Assert.Equal("PT07", Assert.Single(Assert.Single(shown).Drawings).Name);
        });
    }

    [Fact]
    public void LoadBom_PackagePartList_ListsItsPartsFromTheSubfoldersAtOnce()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            Directory.CreateDirectory(Path.Combine(files.Folder, "Parts", "Steel A36 - 3-8 in (0.375)"));
            var square = Path.Combine(files.Folder, "Parts", "Steel A36 - 3-8 in (0.375)", "RFQ1211-01.dxf");
            File.Move(files.WriteSquare("square"), square);
            var bom = WriteWorkbook(files.Folder, "RFQ1211 Part List.xlsx", "RFQ1211",
                ["Part Name", "Qty", "Material", "Thickness"],
                ["RFQ1211-01", 4, "Steel A36", "0.375\" (3/8)"],
                ["RFQ1211-02", 1, "Steel A36", "0.375\" (3/8)"]);
            using var form = Show(out var parts);
            Assert.False(parts.Visible);
            Assert.Contains("Choose a BOM file", Field<Label>(form, "lblEmpty").Text);

            form.LoadBom($"\"{bom}\"");

            Assert.True(parts.Visible);
            Assert.Equal(bom, Field<TextBox>(form, "txtBomFile").Text);
            Assert.Equal(files.Folder, Field<TextBox>(form, "txtDxfFolder").Text);
            Assert.Equal("RFQ1211", Field<TextBox>(form, "txtJobName").Text);
            Assert.Equal(new[] { "Ready", "No drawing found" }, parts.Rows.Cast<DataGridViewRow>().Select(r => r.Cells["colStatus"].Value));
            Assert.Equal(square, ((BomPartRow)parts.Rows[0].DataBoundItem!).DxfPath);
            var group = Assert.Single(GroupsTable(form).Rows.Cast<DataRow>());
            Assert.Equal(("Steel A36", 0.375, 4), ((string)group["Material"], (double)group["Thickness"], (int)group["Total Qty"]));
            Assert.Equal("Parts (2)", Field<Label>(form, "lblParts").Text);
            Assert.Equal("Create Nest", Field<Button>(form, "btnCreateNests").Text);
            Assert.Equal(
                "1 ready, 1 no drawing found, 1 drawing from a subfolder",
                Field<Label>(form, "lblSummary").Text);
            Assert.Contains("\"RFQ1211 - 0.375 Steel A36\"", Field<Label>(form, "lblNestNames").Text);
        });
    }

    [Fact]
    public void LoadBom_ThatCannotBeRead_SaysWhyInPlaceOfTheParts()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var bom = WriteWorkbook(files.Folder, "Frame BOM.xlsx", "Sheet1", ["Description"], ["Gusset"]);
            using var form = Show(out var parts);
            form.LoadRows(new[] { Ready("PT01", qty: 1) });

            form.LoadBom(bom);

            Assert.False(parts.Visible);
            Assert.Empty(parts.Rows);
            Assert.Contains("'File Name' or 'Part Name'", Field<Label>(form, "lblEmpty").Text);
            Assert.False(Field<Button>(form, "btnCreateNests").Enabled);

            form.LoadBom(Path.Combine(files.Folder, "missing.xlsx"));

            Assert.Contains("does not exist", Field<Label>(form, "lblEmpty").Text);
        });
    }

    [Fact]
    public void LoadBom_KeepsAFolderAndJobNameTheOperatorTyped_AndFollowsTheBomOtherwise()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var other = Directory.CreateDirectory(Path.Combine(files.Folder, "other")).FullName;
            var first = WriteWorkbook(files.Folder, "Frame A BOM.xlsx", "Parts", ["File Name"], ["PT01"]);
            var second = WriteWorkbook(other, "Frame B BOM.xlsx", "Parts", ["File Name"], ["PT01"]);
            using var form = Show(out _);
            var folder = Field<TextBox>(form, "txtDxfFolder");
            var job = Field<TextBox>(form, "txtJobName");

            form.LoadBom(first);
            Assert.Equal((files.Folder, "Frame A"), (folder.Text, job.Text));

            form.LoadBom(second);
            Assert.Equal((other, "Frame B"), (folder.Text, job.Text));

            folder.Text = files.Folder;
            job.Text = "1001-88R";
            form.LoadBom(first);
            Assert.Equal((files.Folder, "1001-88R"), (folder.Text, job.Text));
        });
    }

    [Fact]
    public void ChangingTheDrawingsFolder_MatchesTheRowsAgain_KeepingWhatWasTyped()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var drawings = Directory.CreateDirectory(Path.Combine(files.Folder, "drawings")).FullName;
            var square = Path.Combine(drawings, "PT01.dxf");
            File.Move(files.WriteSquare("square"), square);
            var bomFolder = Directory.CreateDirectory(Path.Combine(files.Folder, "bom")).FullName;
            var bom = WriteWorkbook(bomFolder, "Frame A BOM.xlsx", "Parts",
                ["File Name", "Qty", "Material", "Thickness"], ["PT01", 2, "Stainless", ""]);
            using var form = Show(out var parts);
            form.LoadBom(bom);
            var row = (BomPartRow)parts.Rows[0].DataBoundItem!;
            Assert.Equal(BomRowStatus.NoDrawing, row.Status);
            row.Thickness = 0.25;

            var folder = Field<TextBox>(form, "txtDxfFolder");
            folder.Focus();
            folder.Text = drawings;
            SendKeys(folder, Keys.Enter);

            Assert.Same(row, parts.Rows[0].DataBoundItem);
            Assert.Equal(square, row.DxfPath);
            Assert.Equal(0.25, row.Thickness);
            Assert.Equal("Ready", parts.Rows[0].Cells["colStatus"].Value);
            Assert.Equal(2, GroupTotal(form, 0));
            Assert.Equal("1 ready", Field<Label>(form, "lblSummary").Text);

            folder.Text = Path.Combine(files.Folder, "missing");
            SendKeys(folder, Keys.Enter);

            Assert.Equal(BomRowStatus.NoDrawing, row.Status);
            Assert.Equal("The drawings folder does not exist. 0 ready, 1 no drawing found", Field<Label>(form, "lblSummary").Text);
        });
    }

    [Fact]
    public void EnterInTheDrawingsFolderBox_MatchesTheSameFolderAgain()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            files.WriteSquare("PT01");
            var bom = WriteWorkbook(files.Folder, "Frame A BOM.xlsx", "Parts",
                ["File Name", "Qty", "Material", "Thickness"],
                ["PT01", 1, "Stainless", 0.25], ["PT02", 1, "Stainless", 0.25]);
            using var form = Show(out var parts);
            form.LoadBom(bom);
            var missing = (BomPartRow)parts.Rows[1].DataBoundItem!;
            Assert.Equal(BomRowStatus.NoDrawing, missing.Status);

            // The drawing arrives in the folder after the BOM was read.
            var added = files.WriteSquare("PT02");
            SendKeys(Field<TextBox>(form, "txtDxfFolder"), Keys.Enter);

            Assert.Equal(added, missing.DxfPath);
            Assert.Equal("2 ready", Field<Label>(form, "lblSummary").Text);
        });
    }

    [Fact]
    public void PressOnCreateThatLoadsAnotherBom_DoesNotCreateItsNestsUnseen()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            files.WriteSquare("PT01");
            var first = WriteWorkbook(files.Folder, "Frame A BOM.xlsx", "Parts",
                ["File Name", "Qty", "Material", "Thickness"], ["PT01", 1, "Stainless", 0.25]);
            var second = WriteWorkbook(files.Folder, "Frame B BOM.xlsx", "Parts",
                ["File Name", "Qty", "Material", "Thickness"], ["PT01", 4, "Aluminum", 0.5]);
            using var host = new Form { IsMdiContainer = true };
            host.Show();
            using var form = Show(out var parts);
            form.ShowNest = OpenIn(host);
            form.LoadBom(first);
            var create = Field<Button>(form, "btnCreateNests");
            var box = Field<TextBox>(form, "txtBomFile");
            var onValidated = typeof(Control).GetMethod("OnValidated", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Another path is pasted and the next thing touched is Create: leaving the box loads it.
            form.PressingCreate = () => true;
            box.Text = second;
            onValidated.Invoke(box, new object[] { EventArgs.Empty });
            Assert.Equal("Aluminum", ((BomPartRow)parts.Rows[0].DataBoundItem!).Material);

            try
            {
                create.PerformClick();

                Assert.Empty(host.MdiChildren);
                Assert.True(form.Visible);

                // The list has been seen now; the next click creates.
                create.PerformClick();

                var editor = Assert.IsType<EditNestForm>(Assert.Single(host.MdiChildren));
                Assert.Equal("Aluminum", editor.Nest.Material.Name);
                Assert.False(form.Visible);
            }
            finally
            {
                foreach (var child in host.MdiChildren)
                    child.Dispose();
            }
        });
    }

    [Fact]
    public void NestAfterCreating_IsTickedAtFirst_AndRemembersOnlyTheOperatorsClick()
    {
        RunSta(() =>
        {
            var settings = OpenNest.Properties.Settings.Default;
            var saved = settings.BomNestAfterCreate;
            try
            {
                settings.BomNestAfterCreate = true;
                using (var first = Show(out _))
                {
                    var box = Field<CheckBox>(first, "chkNestAfter");
                    Assert.True(first.NestAfterCreate);
                    // Set by code, it is not remembered; clicked by the operator, it is.
                    box.Checked = false;
                    Assert.False(first.NestAfterCreate);
                    Assert.True(settings.BomNestAfterCreate);
                    box.Checked = true;
                    typeof(CheckBox).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(box, new object[] { EventArgs.Empty });
                    Assert.False(first.NestAfterCreate);
                    Assert.False(settings.BomNestAfterCreate);
                }

                using var second = Show(out _);
                Assert.False(second.NestAfterCreate);
            }
            finally
            {
                settings.BomNestAfterCreate = saved;
                settings.Save();
            }
        });
    }

    [Fact]
    public void CellHoldingRefusedText_DoesNotKeepTheDialogOpen()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            form.LoadRows(new[] { Ready("PT01", qty: 1) });
            var groups = Field<DataGridView>(form, "dgvGroups");
            Assert.False(Edit(groups, 0, "colPlateSizes", "48x96 60x120"));
            Assert.True(groups.IsCurrentCellInEditMode);

            Field<Button>(form, "btnClose").PerformClick();

            Assert.False(form.Visible);
        });
    }

    [Fact]
    public void TypingInOneOfSeveralSelectedRows_FillsThemAll()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var rows = new[] { Ready("PT01", qty: 1), Ready("PT02", qty: 1), Ready("PT03", qty: 1), Ready("PT04", qty: 1) };
            foreach (var row in rows)
                row.Thickness = null;
            rows[2].DxfPath = null;
            form.LoadRows(rows);
            Assert.Empty(GroupsTable(form).Rows);

            parts.CurrentCell = parts.Rows[0].Cells["colThickness"];
            parts.Rows[1].Selected = true;
            parts.Rows[2].Selected = true;
            Assert.True(Edit(parts, "3/8"));

            // The typed row and the other selected rows that can be imported; not the unselected one.
            Assert.Equal(new double?[] { 0.375, 0.375, null, null }, rows.Select(r => r.Thickness));
            Assert.Equal(2, GroupTotal(form, 0));
            Assert.Equal("2 ready, 1 needs a thickness, 1 no drawing found", Field<Label>(form, "lblSummary").Text);

            // A canceled edit fills nothing.
            parts.ClearSelection();
            parts.CurrentCell = parts.Rows[0].Cells["colMaterial"];
            parts.Rows[1].Selected = true;
            Assert.True(parts.BeginEdit(selectAll: true));
            parts.EditingControl!.Text = "Aluminum";
            parts.CancelEdit();
            Assert.True(parts.EndEdit());
            Assert.Equal(new[] { "Stainless", "Stainless" }, rows.Take(2).Select(r => r.Material));
        });
    }

    [Fact]
    public void RowWithoutADrawing_TakesTheFileTheOperatorChooses()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var row = Ready("PT01", qty: 3);
            row.DxfPath = null;
            form.LoadRows(new[] { row });
            Assert.Empty(GroupsTable(form).Rows);
            var asked = 0;
            form.ChooseDrawingFile = () => asked++ == 0 ? null : @"C:\drawings\rev B\PT01.dxf";
            var doubleClick = typeof(DataGridView).GetMethod("OnCellDoubleClick", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // Canceling the file dialog changes nothing.
            doubleClick.Invoke(parts, new object[] { new DataGridViewCellEventArgs(0, 0) });
            Assert.Equal(BomRowStatus.NoDrawing, row.Status);

            doubleClick.Invoke(parts, new object[] { new DataGridViewCellEventArgs(0, 0) });

            Assert.Equal(2, asked);
            Assert.Equal(@"C:\drawings\rev B\PT01.dxf", row.DxfPath);
            Assert.Equal("Ready", parts.Rows[0].Cells["colStatus"].Value);
            Assert.Equal(3, GroupTotal(form, 0));

            // A row with its drawing is edited by a double-click, not asked for a file.
            doubleClick.Invoke(parts, new object[] { new DataGridViewCellEventArgs(0, 0) });
            Assert.Equal(2, asked);
        });
    }

    [Fact]
    public void Nests_StartOnThePlateSizesTheirMachineSettingsList()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var square = files.WriteSquare("PT01");
            var machine = Machine();
            var defaults = new NestDefaults { MachineId = machine.Id };
            using var host = new Form { IsMdiContainer = true };
            host.Show();
            using var form = new BomImportForm(defaults, () => new List<MachineConfig> { machine }) { ShowNest = OpenIn(host) };
            form.Show();
            var listed = Ready("PT01", qty: 2);
            listed.Material = "Steel A36";
            listed.DxfPath = square;
            var unlisted = Ready("PT02", qty: 1);
            unlisted.Material = "Steel A36";
            unlisted.Thickness = 0.5;
            unlisted.DxfPath = square;

            form.LoadRows(new[] { listed, unlisted });

            var groups = Field<DataGridView>(form, "dgvGroups");
            var nestDefault = $"{defaults.Size.Width:0.####} x {defaults.Size.Length:0.####}";
            // 0.25 lists its sizes, shorter side first; 0.5 lists none and gets the nest default.
            Assert.Equal(new[] { "48 x 96, 60 x 120, 50 x 100.0001", nestDefault }, PlateSizes(form));
            Assert.Contains("Auto Nest chooses among them", CellToolTip(groups, 0, "colPlateSizes"));
            Assert.Contains("lists no plate sizes", CellToolTip(groups, 1, "colPlateSizes"));
            Assert.Equal(0.3, (double)GroupsTable(form).Rows[0]["Part Spacing"]);

            // Text that is not plate sizes is refused; sizes typed for a nest are its own.
            Assert.False(Edit(groups, 1, "colPlateSizes", "48 by 96"));
            Assert.StartsWith("Enter plate sizes as width x length", groups.CurrentCell!.ErrorText);
            groups.CancelEdit();
            Assert.True(groups.EndEdit());
            Assert.False(Edit(groups, 1, "colEdgeLeft", "abc"));
            groups.CancelEdit();
            Assert.True(groups.EndEdit());
            Assert.True(Edit(groups, 1, "colPlateSizes", "72x144;  60 X 120"));
            Assert.Equal(new[] { "48 x 96, 60 x 120, 50 x 100.0001", "72 x 144, 60 x 120" }, PlateSizes(form));
            Assert.StartsWith("Typed here", CellToolTip(groups, 1, "colPlateSizes"));

            // Regrouping keeps what was typed for a nest.
            unlisted.Qty = 7;
            Assert.Equal(new[] { "48 x 96, 60 x 120, 50 x 100.0001", "72 x 144, 60 x 120" }, PlateSizes(form));

            try
            {
                Field<Button>(form, "btnCreateNests").PerformClick();

                var nests = host.MdiChildren.Cast<EditNestForm>().Select(f => f.Nest).OrderBy(n => n.Thickness).ToList();
                Assert.Equal(new[] { 0.25, 0.5 }, nests.Select(n => n.Thickness));
                Assert.All(nests, n => Assert.Equal(("Steel", "A36"), (n.Material.Name, n.Material.Grade)));
                // The machine's sizes exactly, not as the grid rounds them to show.
                Assert.Equal(
                    new[] { (48.0, 96.0), (60.0, 120.0), (50.0, 100.00006) },
                    nests[0].PlateOptions.Select(o => (o.Width, o.Length)));
                Assert.Equal((48.0, 96.0), (nests[0].PlateDefaults.Size.Width, nests[0].PlateDefaults.Size.Length));
                Assert.Equal((48.0, 96.0), (nests[0].Plates[0].Size.Width, nests[0].Plates[0].Size.Length));
                Assert.Equal(new[] { (72.0, 144.0), (60.0, 120.0) }, nests[1].PlateOptions.Select(o => (o.Width, o.Length)));
                Assert.Equal((72.0, 144.0), (nests[1].PlateDefaults.Size.Width, nests[1].PlateDefaults.Size.Length));
            }
            finally
            {
                foreach (var child in host.MdiChildren)
                    child.Dispose();
            }
        });
    }

    // Steel A36 in 1/4 with three plate sizes and its own part spacing; no other thickness.
    private static MachineConfig Machine() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Acceptance laser",
        Units = UnitSystem.Inches,
        Materials =
        [
            new MaterialConfig
            {
                Name = "Steel",
                Grade = "A36",
                Thicknesses =
                [
                    new ThicknessConfig { Value = 0.25, PartSpacing = 0.3, PlateSizes = ["48x96", "60x120", "100.00006 x 50"] },
                ],
            },
        ],
    };

    private static string[] PlateSizes(BomImportForm form) =>
        GroupsTable(form).Rows.Cast<DataRow>().Select(row => (string)row["Plate Sizes"]).ToArray();

    // Reading a bound cell's tooltip asks the grid's CellToolTipTextNeeded handler for it.
    private static string CellToolTip(DataGridView grid, int row, string column) =>
        grid.Rows[row].Cells[column].ToolTipText;

    [Fact]
    public void LeavingRowsOut_RemovesThemFromThePartsAndTheNests()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var keep = Ready("PT02", qty: 3);
            form.LoadRows(new[] { Ready("PT01", qty: 2), keep });
            parts.CurrentCell = parts.Rows[0].Cells["colFileName"];

            Field<ToolStripMenuItem>(form, "mnuRemoveRows").PerformClick();

            Assert.Same(keep, Assert.Single(parts.Rows.Cast<DataGridViewRow>()).DataBoundItem);
            Assert.Equal(3, GroupTotal(form, 0));
            Assert.Equal("Parts (1)", Field<Label>(form, "lblParts").Text);
        });
    }

    [Fact]
    public void RightClickMenu_SetsMaterialGradeAndThicknessOnEverySelectedRowWithADrawing()
    {
        RunSta(() =>
        {
            var machine = Machine();
            machine.Materials[0].Thicknesses.Add(new ThicknessConfig { Value = 0.5 });
            machine.Materials.Add(new MaterialConfig
            {
                Name = "Steel",
                Grade = "A572",
                Thicknesses = [new ThicknessConfig { Value = 0.375 }],
            });
            machine.Materials.Add(new MaterialConfig { Name = "Aluminum", Grade = "5052" });
            using var form = new BomImportForm(
                new NestDefaults { MachineId = machine.Id },
                () => new List<MachineConfig> { machine });
            form.Show();
            var parts = Field<DataGridView>(form, "dgvParts");
            var first = Ready("PT01", qty: 1);
            var second = Ready("PT02", qty: 2);
            second.Thickness = null;
            var noDrawing = new BomPartRow { FileName = "PT03", Material = "Brass", Thickness = 0.125, Qty = 1 };
            var unselected = Ready("PT04", qty: 1);
            form.LoadRows(new[] { first, second, noDrawing, unselected });
            parts.ClearSelection();
            foreach (var index in new[] { 0, 1, 2 })
                parts.Rows[index].Selected = true;

            // The materials on file, by name; the grades wait for rows of one material on file.
            Assert.Equal(new[] { "Steel", "Aluminum" }, OpenPartsMenu(form, "mnuSetMaterial"));
            Assert.Empty(OpenPartsMenu(form, "mnuSetGrade"));
            Assert.False(Field<ToolStripMenuItem>(form, "mnuSetGrade").Enabled);
            ClickSetItem(form, "mnuSetMaterial", "Steel");
            Assert.Equal(new[] { "Steel", "Steel", "Brass", "Stainless" },
                new[] { first, second, noDrawing, unselected }.Select(p => p.Material));

            Assert.Equal(new[] { "A36", "A572" }, OpenPartsMenu(form, "mnuSetGrade"));
            ClickSetItem(form, "mnuSetGrade", "A572");
            Assert.Equal(new[] { "Steel A572", "Steel A572", "Brass" },
                new[] { first, second, noDrawing }.Select(p => p.Material));
            // Picking another grade replaces the one the rows name.
            ClickSetItem(form, "mnuSetGrade", "A36");
            Assert.Equal(new[] { "Steel A36", "Steel A36" }, new[] { first, second }.Select(p => p.Material));

            // The thicknesses on file for the rows' material and grade.
            Assert.Equal(new[] { 0.25.ToString("0.####"), 0.5.ToString("0.####") }, OpenPartsMenu(form, "mnuSetThickness"));
            ClickSetItem(form, "mnuSetThickness", 0.5.ToString("0.####"));
            Assert.Equal(new double?[] { 0.5, 0.5, 0.125, 0.25 },
                new[] { first, second, noDrawing, unselected }.Select(p => p.Thickness));

            // The rows are regrouped: two Steel A36 parts in 1/2, and the row left alone.
            Assert.Equal(BomRowStatus.Ready, second.Status);
            var groups = GroupsTable(form).Rows.Cast<DataRow>()
                .Select(g => ((string)g["Material"], (double)g["Thickness"], (int)g["Parts"]))
                .ToList();
            Assert.Equal(2, groups.Count);
            Assert.Contains(("Steel A36", 0.5, 2), groups);
            Assert.Contains(("Stainless", 0.25, 1), groups);

            // Only rows without a drawing selected: nothing to set, and the menus say so.
            parts.ClearSelection();
            parts.Rows[2].Selected = true;
            Assert.Empty(OpenPartsMenu(form, "mnuSetMaterial"));
            Assert.False(Field<ToolStripMenuItem>(form, "mnuSetMaterial").Enabled);
            Assert.False(Field<ToolStripMenuItem>(form, "mnuSetThickness").Enabled);
            Assert.Equal("Select rows that have a drawing.", Field<ToolStripMenuItem>(form, "mnuSetMaterial").ToolTipText);
        });
    }

    [Fact]
    public void RightClickMenu_ActsOnWhatIsTyped_AndDropsTextItsCellRefuses()
    {
        RunSta(() =>
        {
            var machine = Machine();
            machine.Materials.Add(new MaterialConfig
            {
                Name = "Aluminum",
                Grade = "5052",
                Thicknesses = [new ThicknessConfig { Value = 0.125 }],
            });
            using var form = new BomImportForm(
                new NestDefaults { MachineId = machine.Id },
                () => new List<MachineConfig> { machine });
            form.Show();
            var parts = Field<DataGridView>(form, "dgvParts");
            var first = Ready("PT01", qty: 1);
            var second = Ready("PT02", qty: 1);
            first.Material = second.Material = "Steel A36";
            form.LoadRows(new[] { first, second });
            parts.ClearSelection();
            parts.Rows[0].Selected = parts.Rows[1].Selected = true;

            // A material still being typed in one of the selected rows when the menu opens is
            // committed first (to both rows), so the lists are for it, not for what it replaces.
            parts.CurrentCell = parts.Rows[0].Cells["colMaterial"];
            parts.Rows[1].Selected = true;
            Assert.True(parts.BeginEdit(selectAll: true));
            parts.EditingControl!.Text = "Aluminum";
            Assert.Equal(new[] { "5052" }, OpenPartsMenu(form, "mnuSetGrade"));
            Assert.False(parts.IsCurrentCellInEditMode);
            Assert.Equal(new[] { "Aluminum", "Aluminum" }, new[] { first, second }.Select(p => p.Material));
            Assert.Equal(new[] { 0.125.ToString("0.####") }, OpenPartsMenu(form, "mnuSetThickness"));

            // Text the thickness cell refuses does not keep a pick from being made.
            Assert.False(Edit(parts, 0, "colThickness", "16GA"));
            Assert.True(parts.IsCurrentCellInEditMode);
            parts.Rows[1].Selected = true;
            ClickSetItem(form, "mnuSetThickness", 0.125.ToString("0.####"));
            Assert.False(parts.IsCurrentCellInEditMode);
            Assert.Equal("", parts.Rows[0].Cells["colThickness"].ErrorText);
            Assert.Equal(new double?[] { 0.125, 0.125 }, new[] { first, second }.Select(p => p.Thickness));
        });
    }

    [Fact]
    public void RightClickMenu_ListsAMillimeterMachinesThicknessesInTheNestsUnits()
    {
        RunSta(() =>
        {
            var machine = Machine();
            machine.Units = UnitSystem.Millimeters;
            machine.Materials[0].Thicknesses[0].Value = 6;
            // Nests are made in inches (the stock nest defaults).
            using var form = new BomImportForm(
                new NestDefaults { MachineId = machine.Id },
                () => new List<MachineConfig> { machine });
            form.Show();
            var parts = Field<DataGridView>(form, "dgvParts");
            var row = Ready("PT01", qty: 1);
            row.Material = "Steel A36";
            form.LoadRows(new[] { row });
            parts.Rows[0].Selected = true;

            var offered = Assert.Single(OpenPartsMenu(form, "mnuSetThickness"));
            Assert.Equal((6 / 25.4).ToString("0.####"), offered);
            ClickSetItem(form, "mnuSetThickness", offered);

            Assert.Equal(6 / 25.4, row.Thickness!.Value, precision: 9);
            // The nest's row finds the machine's plate sizes for that sheet again.
            Assert.NotEqual(
                $"{new NestDefaults().Size.Width:0.####} x {new NestDefaults().Size.Length:0.####}",
                Assert.Single(PlateSizes(form)));
        });
    }

    [Fact]
    public void RightClickMenu_WithNoMaterialsOnFile_LeavesTheSetMenusOff()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            form.LoadRows(new[] { Ready("PT01", qty: 1) });
            parts.Rows[0].Selected = true;

            Assert.Empty(OpenPartsMenu(form, "mnuSetMaterial"));
            Assert.All(
                new[] { "mnuSetMaterial", "mnuSetGrade", "mnuSetThickness" },
                name => Assert.False(Field<ToolStripMenuItem>(form, name).Enabled));
            Assert.True(Field<ToolStripMenuItem>(form, "mnuRemoveRows").Enabled);
        });
    }

    // Opens the parts grid's right-click menu as a right-click would and lists a submenu's items.
    private static string[] OpenPartsMenu(BomImportForm form, string submenu)
    {
        var menu = Field<ContextMenuStrip>(form, "partsMenu");
        typeof(ToolStripDropDown).GetMethod("OnOpening", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(menu, new object[] { new System.ComponentModel.CancelEventArgs() });
        return Field<ToolStripMenuItem>(form, submenu).DropDownItems.Cast<ToolStripItem>().Select(i => i.Text!).ToArray();
    }

    private static void ClickSetItem(BomImportForm form, string submenu, string text)
    {
        OpenPartsMenu(form, submenu);
        Field<ToolStripMenuItem>(form, submenu).DropDownItems.Cast<ToolStripItem>().Single(i => i.Text == text).PerformClick();
    }

    private static void SendKeys(Control control, Keys key)
    {
        var onKeyDown = typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
        onKeyDown.Invoke(control, new object[] { new KeyEventArgs(key) });
    }

    private static string WriteWorkbook(string folder, string fileName, string sheetName, object[] headers, params object[][] rows)
    {
        var path = Path.Combine(folder, fileName);
        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add(sheetName);
        var all = rows.Prepend(headers).ToList();
        for (var row = 0; row < all.Count; row++)
        {
            for (var column = 0; column < all[row].Length; column++)
                sheet.Cell(row + 1, column + 1).Value = XLCellValue.FromObject(all[row][column]);
        }
        book.SaveAs(path);
        return path;
    }

    private static BomItem Item(string fileName, int qty) => new()
    {
        FileName = fileName,
        Material = "Stainless",
        Thickness = 0.25,
        Qty = qty,
    };

    [Fact]
    public void PartColumns_KeepBomOrderAndOnlyMaterialThicknessAndQtyAreEditable()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);

            Assert.Equal(
                new[] { "Item #", "File Name", "Description", "Material", "Thickness", "Qty", "Status" },
                parts.Columns.Cast<DataGridViewColumn>().OrderBy(c => c.DisplayIndex).Select(c => c.HeaderText)
            );
            Assert.All(
                parts.Columns.Cast<DataGridViewColumn>(),
                c => Assert.Equal(DataGridViewColumnSortMode.NotSortable, c.SortMode)
            );
            Assert.Equal(
                new[] { "colMaterial", "colThickness", "colQty" },
                parts.Columns.Cast<DataGridViewColumn>().Where(c => !c.ReadOnly).Select(c => c.Name)
            );
        });
    }

    [Fact]
    public void EditingQty_ChangesThatPartAndTheGroupTotal()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var first = Ready("PT01", qty: 2);
            var second = Ready("PT02", qty: 3);
            form.LoadRows(new[] { first, second });
            Assert.Equal(5, GroupTotal(form, 0));

            Assert.True(Edit(parts, 0, "colQty", "5"));

            Assert.Equal(5, first.Qty);
            Assert.Equal(3, second.Qty);
            Assert.Equal(8, GroupTotal(form, 0));
            Assert.Equal("Ready", parts.Rows[0].Cells["colStatus"].Value);
        });
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("2.5")]
    [InlineData("abc")]
    [InlineData("")]
    public void InvalidQty_IsRefusedAndTheOldValueKept(string text)
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var part = Ready("PT01", qty: 2);
            form.LoadRows(new[] { part });

            Assert.False(Edit(parts, 0, "colQty", text));
            Assert.True(parts.IsCurrentCellInEditMode);
            Assert.False(string.IsNullOrEmpty(parts.CurrentCell.ErrorText));

            parts.CancelEdit();
            Assert.True(parts.EndEdit());

            Assert.Equal(2, part.Qty);
            Assert.Equal(2, GroupTotal(form, 0));
        });
    }

    [Theory]
    [InlineData("colQty", "0")]
    [InlineData("colQty", "abc")]
    [InlineData("colThickness", "-1")]
    [InlineData("colThickness", "abc")]
    public void ProgrammaticCommitOfInvalidText_KeepsTheRowsValue(string column, string text)
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var part = Ready("PT01", qty: 2);
            form.LoadRows(new[] { part });

            parts.CurrentCell = parts.Rows[0].Cells[column];
            Assert.True(parts.BeginEdit(selectAll: true));
            parts.EditingControl!.Text = text;
            Assert.True(parts.EndEdit());

            Assert.Equal(2, part.Qty);
            Assert.Equal(0.25, part.Thickness);
            Assert.Equal(BomRowStatus.Ready, part.Status);
        });
    }

    [Fact]
    public void Edits_ChangeThePartShownInThatRow_AfterTheRowsAreReloadedInAnotherOrder()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var a = Ready("PT01", qty: 1);
            var b = Ready("PT02", qty: 1);
            var c = Ready("PT03", qty: 1);
            form.LoadRows(new[] { a, b, c });

            Assert.True(Edit(parts, 2, "colMaterial", "Aluminum"));
            Assert.Equal("Aluminum", c.Material);
            Assert.Equal("Stainless", a.Material);

            form.LoadRows(new[] { c, a, b });
            Assert.Same(c, parts.Rows[0].DataBoundItem);

            Assert.True(Edit(parts, 0, "colQty", "9"));
            Assert.Equal(9, c.Qty);
            Assert.Equal(1, a.Qty);
        });
    }

    [Fact]
    public void RowsWithoutADrawing_CannotEnterEditMode()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var noDrawing = Ready("PT01", qty: 1);
            noDrawing.DxfPath = null;
            form.LoadRows(new[] { noDrawing, Ready("PT02", qty: 1) });

            parts.CurrentCell = parts.Rows[0].Cells["colQty"];
            Assert.False(parts.BeginEdit(selectAll: true));
            Assert.False(parts.IsCurrentCellInEditMode);

            parts.CurrentCell = parts.Rows[1].Cells["colQty"];
            Assert.True(parts.BeginEdit(selectAll: true));
            parts.CancelEdit();
        });
    }

    [Fact]
    public void BlankingMaterialOrThickness_MarksTheRowAndDropsItFromTheGroups()
    {
        RunSta(() =>
        {
            using var form = Show(out var parts);
            var first = Ready("PT01", qty: 1);
            var second = Ready("PT02", qty: 1);
            form.LoadRows(new[] { first, second });

            Assert.True(Edit(parts, 0, "colMaterial", " "));
            Assert.Equal("", first.Material);
            Assert.Equal("Needs material", parts.Rows[0].Cells["colStatus"].Value);

            Assert.False(Edit(parts, 1, "colThickness", "abc"));
            parts.CancelEdit();
            Assert.True(parts.EndEdit());
            Assert.Equal(0.25, second.Thickness);

            Assert.True(Edit(parts, 1, "colThickness", ""));
            Assert.Null(second.Thickness);
            Assert.Equal("Needs thickness", parts.Rows[1].Cells["colStatus"].Value);

            Assert.Empty(GroupsTable(form).Rows);
            Assert.Equal("0 ready, 1 needs a material, 1 needs a thickness", Field<Label>(form, "lblSummary").Text);
        });
    }

    // Opens a created nest as the main window would: in a tab of the MDI host.
    private static Action<Nest> OpenIn(Form host) => nest => new EditNestForm(nest) { MdiParent = host }.Show();

    // With no machines and the stock nest defaults, so no test reads this PC's own.
    private static BomImportForm Show(out DataGridView parts)
    {
        var form = new BomImportForm(new NestDefaults(), () => new List<MachineConfig>());
        form.Show();
        parts = Field<DataGridView>(form, "dgvParts");
        return form;
    }

    /// <summary>
    /// Types <paramref name="text"/> into the cell and presses Enter, which
    /// validates the cell the way the operator's commit does. Returns true
    /// when the edit was accepted (the cell left edit mode).
    /// </summary>
    private static bool Edit(DataGridView grid, int row, string column, string text)
    {
        grid.CurrentCell = grid.Rows[row].Cells[column];
        return Edit(grid, text);
    }

    /// <summary>As <see cref="Edit(DataGridView, int, string, string)"/>, in the current cell with the selection as it is.</summary>
    private static bool Edit(DataGridView grid, string text)
    {
        Assert.True(grid.BeginEdit(selectAll: true));
        grid.EditingControl!.Text = text;
        var processEnterKey = typeof(DataGridView).GetMethod(
            "ProcessEnterKey",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;
        processEnterKey.Invoke(grid, new object[] { Keys.Enter });
        return !grid.IsCurrentCellInEditMode;
    }

    private static DataTable GroupsTable(BomImportForm form) =>
        Assert.IsType<DataTable>(Field<DataGridView>(form, "dgvGroups").DataSource);

    private static int GroupTotal(BomImportForm form, int group) =>
        (int)GroupsTable(form).Rows[group]["Total Qty"];

    private static BomPartRow Ready(string fileName, int qty) =>
        new()
        {
            FileName = fileName,
            DxfPath = $@"C:\drawings\{fileName}.dxf",
            Material = "Stainless",
            Thickness = 0.25,
            Qty = qty,
        };

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(30), "The BOM import dialog test did not complete.");
}
