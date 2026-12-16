using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Tests.Data;
using static OpenNest.WinForms.Tests.FormTesting;
using static OpenNest.WinForms.Tests.TestReflection;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>The Library tab's Import Files: files go straight into the library, with no nest.</summary>
public sealed class ImportFilesToLibraryFormTests : IDisposable
{
    private const string Server = "http://library.test:8090";
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(60);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "files-to-library-" + Guid.NewGuid().ToString("N"));

    public ImportFilesToLibraryFormTests()
    {
        Directory.CreateDirectory(folder);
        WriteSquare("PT01", 2);
        WriteSquare("PT02", 3);
    }

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Import_SavesNewDrawingsAndRevisesSameNames_WithTheBatchDetailsInTheLibrarySpelling()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new InMemoryDrawingLibrary();
                var existing = library.Seed("PT01", "Synthetic Steel", 0.25, new byte[] { (byte)'P', (byte)'K', 3, 4 });
                var messages = new List<string>();
                using var form = new ImportFilesToLibraryForm(library, Server, Units.Inches, CutType.Laser, "synthetic operator");
                form.ChooseFiles = () => null;
                form.ShowMessage = (text, _, _) =>
                {
                    messages.Add(text);
                    return DialogResult.OK;
                };
                form.Show();
                Run(form.ChoicesLoaded);
                Field<ComboBox>(form, "customerBox").Text = "Acme";
                Field<ComboBox>(form, "materialBox").Text = "synthetic  STEEL";
                Field<ThicknessComboBox>(form, "thicknessBox").Text = "0.25";

                Run(form.AddFilesAsync(new[] { Path.Combine(folder, "PT01.dxf"), Path.Combine(folder, "PT02.dxf"), Path.Combine(folder, "missing.dxf") }));

                var grid = Field<DataGridView>(form, "drawingGrid");
                Assert.Equal(new object[] { "New revision", "New drawing", "Skip" },
                    grid.Rows.Cast<DataGridViewRow>().Select(r => r.Cells["actionColumn"].Value));
                var status = grid.Rows.Cast<DataGridViewRow>().Select(r => (string)r.Cells["statusColumn"].Value).ToList();
                Assert.StartsWith("'PT01' is in the library (revision 1", status[0]);
                Assert.EndsWith("saves its next revision.", status[0]);
                Assert.Equal("New library drawing.", status[1]);
                Assert.StartsWith("Can't read the file: file not found", status[2]);
                Assert.Equal("3 x 3", grid.Rows[1].Cells["sizeColumn"].Value);
                Assert.Empty(library.Writes);

                Assert.Equal(2, Run(form.ImportAsync()));

                Assert.Empty(messages);
                Assert.Equal(new[] { ("update", existing.Id), ("upload", library.Writes[1].Id) }, library.Writes);
                var revised = library.Get(existing.Id);
                var added = library.Get(library.Writes[1].Id);
                Assert.Equal((2, "Synthetic Steel", 0.25, "Acme"), (revised.Revision, revised.MaterialName, revised.Thickness, revised.Customer));
                Assert.Equal(("PT02", "Synthetic Steel", 0.25, "Acme", CutType.Laser), (added.Name, added.MaterialName, added.Thickness, added.Customer, added.CutType));
                Assert.Equal(new[] { "PT01", "PT02" }, form.Imported.Select(r => r.Name));
                Assert.Equal("Saved as revision 2.", grid.Rows[0].Cells["statusColumn"].Value);
                Assert.True(grid.Rows[1].ReadOnly);

                // Nothing is left to import; a second Import stores nothing.
                Assert.Equal(0, Run(form.ImportAsync()));
                Assert.Equal(2, library.Writes.Count);
            },
            TestTimeout,
            "The Import Files to Library test did not complete.");
    }

    [Fact]
    public void Import_RefusesRowsWithoutMaterialOrThickness_AndAsksAboutNewMaterials()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new InMemoryDrawingLibrary();
                library.Seed("OTHER", "Synthetic Steel", 0.25, new byte[] { (byte)'P', (byte)'K', 3, 4 });
                var messages = new List<string>();
                var answer = DialogResult.Cancel;
                using var form = new ImportFilesToLibraryForm(library, Server, Units.Inches, CutType.Laser, "synthetic operator");
                form.ChooseFiles = () => null;
                form.ShowMessage = (text, _, _) =>
                {
                    messages.Add(text);
                    return answer;
                };
                form.Show();
                Run(form.ChoicesLoaded);

                Run(form.AddFilesAsync(new[] { Path.Combine(folder, "PT01.dxf") }));
                Assert.Equal(0, Run(form.ImportAsync()));
                Assert.Contains("a material is required", Assert.Single(messages));

                // A per-row edit, then a material no library drawing uses yet: asked, declined, then accepted.
                var row = form.Rows.Single();
                row.MaterialName = "Unobtanium";
                row.Thickness = 0.5;
                messages.Clear();
                Assert.Equal(0, Run(form.ImportAsync()));
                Assert.Contains("'Unobtanium'", Assert.Single(messages));
                Assert.Empty(library.Writes);

                answer = DialogResult.OK;
                Assert.Equal(1, Run(form.ImportAsync()));
                Assert.Equal("Unobtanium", library.Current.Single(r => r.Name == "PT01").MaterialName);
            },
            TestTimeout,
            "The Import Files to Library refusal test did not complete.");
    }

    [Fact]
    public void RightClickMenu_SetsTheLibrarysMaterialGradeAndThicknessOnTheSelectedRows()
    {
        StaTestThread.Run(
            () =>
            {
                var library = new InMemoryDrawingLibrary();
                library.Seed("OTHER1", "Synthetic Steel", 0.25, new byte[] { (byte)'P', (byte)'K', 3, 4 }).MaterialGrade = "A36";
                library.Seed("OTHER2", "Synthetic Steel", 0.5, new byte[] { (byte)'P', (byte)'K', 3, 5 }).MaterialGrade = "A572";
                library.Seed("OTHER3", "Synthetic Aluminum", 0.125, new byte[] { (byte)'P', (byte)'K', 3, 6 });
                using var form = new ImportFilesToLibraryForm(library, Server, Units.Inches, CutType.Laser, "synthetic operator");
                form.ChooseFiles = () => null;
                form.Show();
                Run(form.ChoicesLoaded);
                Run(form.AddFilesAsync(new[] { Path.Combine(folder, "PT01.dxf"), Path.Combine(folder, "PT02.dxf"), Path.Combine(folder, "missing.dxf") }));
                var grid = Field<DataGridView>(form, "drawingGrid");
                var rows = form.Rows;
                rows[0].MaterialName = "Synthetic Aluminum";
                grid.ClearSelection();
                foreach (DataGridViewRow gridRow in grid.Rows)
                    gridRow.Selected = true;

                // The library's materials; the grades wait for rows of one material.
                Assert.Contains("Synthetic Steel", OpenRowsMenu(form, "mnuSetMaterial"));
                Assert.Empty(OpenRowsMenu(form, "mnuSetGrade"));
                Assert.Equal("Select rows of one material to set their grade.", Field<ToolStripMenuItem>(form, "mnuSetGrade").ToolTipText);
                ClickSetItem(form, "mnuSetMaterial", "Synthetic Steel");
                Assert.Equal(new[] { "Synthetic Steel", "Synthetic Steel", "" }, rows.Select(r => r.MaterialName ?? ""));
                Assert.Equal("Synthetic Steel", grid.Rows[1].Cells["materialColumn"].Value);

                Assert.Equal(new[] { "A36", "A572" }, OpenRowsMenu(form, "mnuSetGrade"));
                ClickSetItem(form, "mnuSetGrade", "A572");
                Assert.Equal(new[] { "A572", "A572" }, rows.Take(2).Select(r => r.MaterialGrade));

                // The thicknesses library drawings of that material and grade use.
                Assert.Equal(new[] { "0.5" }, OpenRowsMenu(form, "mnuSetThickness"));
                ClickSetItem(form, "mnuSetThickness", "0.5");
                Assert.Equal(new[] { 0.5, 0.5 }, rows.Take(2).Select(r => r.Thickness));

                // Another material drops a grade it does not have.
                ClickSetItem(form, "mnuSetMaterial", "Synthetic Aluminum");
                Assert.Equal(new[] { "", "" }, rows.Take(2).Select(r => r.MaterialGrade));

                // The cells edit in drop-downs that list the same choices for their row and still take typed text.
                var combo = BeginEditIn(grid, 1, "materialColumn");
                Assert.Contains("Synthetic Steel", combo.Items.Cast<string>());
                combo.Text = "Synthetic Steel";
                Assert.True(grid.EndEdit());
                Assert.Equal("Synthetic Steel", rows[1].MaterialName);

                combo = BeginEditIn(grid, 1, "gradeColumn");
                Assert.Equal(new[] { "A36", "A572" }, combo.Items.Cast<string>());
                combo.Text = "A36";
                Assert.True(grid.EndEdit());
                Assert.Equal("A36", rows[1].MaterialGrade);

                combo = BeginEditIn(grid, 1, "thicknessColumn");
                var items = combo.Items.Cast<string>().ToList();
                Assert.Equal(StandardThicknesses.Format(0.25, Units.Inches), items[0]);
                Assert.Contains(StandardThicknesses.Label(StandardThicknesses.Entries[0], Units.Inches), items);
                combo.Text = "0.1875";
                Assert.True(grid.EndEdit());
                Assert.Equal(0.1875, rows[1].Thickness);

                // Only the unreadable row selected: nothing to set, and the menus say so.
                grid.ClearSelection();
                grid.Rows[2].Selected = true;
                Assert.Empty(OpenRowsMenu(form, "mnuSetMaterial"));
                Assert.False(Field<ToolStripMenuItem>(form, "mnuSetMaterial").Enabled);
                Assert.Equal("Select rows that are not saved yet and whose file was read.",
                    Field<ToolStripMenuItem>(form, "mnuSetMaterial").ToolTipText);
            },
            TestTimeout,
            "The Import Files to Library right-click menu test did not complete.");
    }

    private static string[] OpenRowsMenu(ImportFilesToLibraryForm form, string submenu)
    {
        var menu = Field<ContextMenuStrip>(form, "rowsMenu");
        typeof(ToolStripDropDown).GetMethod("OnOpening", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(menu, new object[] { new System.ComponentModel.CancelEventArgs() });
        return Field<ToolStripMenuItem>(form, submenu).DropDownItems.Cast<ToolStripItem>().Select(i => i.Text!).ToArray();
    }

    private static EditableComboBoxEditingControl BeginEditIn(DataGridView grid, int row, string column)
    {
        grid.CurrentCell = grid.Rows[row].Cells[column];
        Assert.True(grid.BeginEdit(selectAll: true));
        return Assert.IsType<EditableComboBoxEditingControl>(grid.EditingControl);
    }

    private static void ClickSetItem(ImportFilesToLibraryForm form, string submenu, string text)
    {
        OpenRowsMenu(form, submenu);
        Field<ToolStripMenuItem>(form, submenu).DropDownItems.Cast<ToolStripItem>().Single(i => i.Text == text).PerformClick();
    }

    private void WriteSquare(string name, double size)
    {
        var shape = new Shape();
        shape.Entities.Add(new Line(new Vector(0, 0), new Vector(size, 0)));
        shape.Entities.Add(new Line(new Vector(size, 0), new Vector(size, size)));
        shape.Entities.Add(new Line(new Vector(size, size), new Vector(0, size)));
        shape.Entities.Add(new Line(new Vector(0, size), new Vector(0, 0)));
        Dxf.ExportProgram(ConvertGeometry.ToProgram(shape), Path.Combine(folder, name + ".dxf"));
    }

    private static void Run(Task task) => PumpUntil(() => task.IsCompleted, "the operation to finish");

    private static T Run<T>(Task<T> task)
    {
        PumpUntil(() => task.IsCompleted, "the operation to finish");
        return task.GetAwaiter().GetResult();
    }
}
