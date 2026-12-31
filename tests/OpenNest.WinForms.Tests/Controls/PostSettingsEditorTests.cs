using System.ComponentModel;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.PostSettings;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Controls;

public class PostSettingsEditorTests
{
    [Fact]
    public void UnchangedEditor_AppliesTheSameValues()
    {
        Run(() =>
        {
            var config = new SampleConfig();
            using var editor = NewEditor(config);

            Assert.True(editor.TryApply(out var error), error);

            Assert.Null(config.Threshold);
            Assert.Equal(2000, config.Raise);
            var range = Assert.Single(config.Ranges);
            Assert.Equal("Steel", range.Name);
            Assert.Equal(0.125, range.Size);
            Assert.Equal(7, range.Code);
            Assert.Equal("STEEL", config.Selected);
        });
    }

    [Fact]
    public void ClearingAnOptionalNumber_AppliesNull_AndCheckingItAppliesTheBox()
    {
        Run(() =>
        {
            var config = new SampleConfig();
            using var editor = NewEditor(config);

            Find<CheckBox>(editor, "Raise enabled").Checked = false;
            Find<CheckBox>(editor, "Threshold enabled").Checked = true;

            Assert.True(editor.TryApply(out var error), error);
            Assert.Null(config.Raise);
            Assert.Equal(0, config.Threshold);
        });
    }

    [Fact]
    public void MalformedTableCell_LeavesTheConfigUnchanged()
    {
        Run(() =>
        {
            var config = new SampleConfig();
            using var editor = NewEditor(config);
            var grid = All<DataGridView>(editor).Single();

            grid.Rows[0].Cells[1].Value = "wide";
            Find<CheckBox>(editor, "Raise enabled").Checked = false;

            Assert.False(editor.TryApply(out var error));
            Assert.Contains("Row 1", error);
            Assert.Equal(2000, config.Raise);
            Assert.Equal(0.125, Assert.Single(config.Ranges).Size);
        });
    }

    [Fact]
    public void Suggestions_ListTheTablesCurrentRows()
    {
        Run(() =>
        {
            var config = new SampleConfig();
            using var editor = NewEditor(config);
            var grid = All<DataGridView>(editor).Single();
            grid.Rows.Add("Aluminum", "0.25", "9", "AL250");

            var combo = All<ComboBox>(editor).Single(c => c.DropDownStyle == ComboBoxStyle.DropDown);
            combo.DroppedDown = true;
            combo.DroppedDown = false;

            Assert.Equal(new object[] { "", "AL250", "STEEL" }, combo.Items.Cast<object>());
            Assert.Equal("STEEL", combo.Text);
        });
    }

    [Fact]
    public void CodeTable_ListsCodesUnderHeadings_AndOnlyTheCodeCanBeEdited()
    {
        RunCodes(new CodeConfig(), (_, _, grid) =>
        {
            Assert.Equal(["Program", "Start", "End", "Each cut", "Setup"], Column(grid, 0));
            Assert.Equal(["", "BEGIN", "", "", "L0"], Column(grid, 1));
            Assert.False(grid.AllowUserToAddRows || grid.AllowUserToDeleteRows);
            foreach (DataGridViewRow row in grid.Rows)
                foreach (DataGridViewCell cell in row.Cells)
                    Assert.Equal(row.Tag == null || cell.ColumnIndex != 1, cell.ReadOnly);
        });
    }

    [Fact]
    public void CodeTable_AppliesTheEditInProgress_AndKeepsTheOtherCodes()
    {
        var config = new CodeConfig();
        RunCodes(config, (form, editor, grid) =>
        {
            grid.Focus();
            grid.CurrentCell = grid.Rows[4].Cells[1];
            grid.BeginEdit(true);
            grid.EditingControl.Text = "/L \"L16\"";
            grid.NotifyCurrentCellDirty(true);

            Assert.True(editor.TryApply(out var error), error);
        });

        Assert.Equal("/L \"L16\"", config.Setup);
        Assert.Equal("BEGIN", config.Start);
        Assert.Equal("", config.End);
        Assert.Equal(3, config.Count);
    }

    [Fact]
    public void AnotherSettingThatIsWrong_LeavesTheCodesUnchanged()
    {
        var config = new CodeConfig();
        RunCodes(config, (_, editor, grid) =>
        {
            grid.Rows[4].Cells[1].Value = "CHANGED";
            var sizes = All<DataGridView>(editor).Single(table => table is not PostCodeGrid);
            sizes.Rows[0].Cells[1].Value = "wide";
            Assert.False(editor.TryApply(out string _));
        });

        Assert.Equal("L0", config.Setup);
    }

    [Fact]
    public void CodeTable_ClearedCode_AppliesBlank()
    {
        var config = new CodeConfig();
        RunCodes(config, (_, editor, grid) =>
        {
            grid.Focus();
            grid.CurrentCell = grid.Rows[1].Cells[1];
            grid.BeginEdit(true);
            grid.EditingControl.Text = "";
            grid.NotifyCurrentCellDirty(true);
            Assert.True(editor.TryApply(out var error), error);
        });

        Assert.Equal("", config.Start);
    }

    [Fact]
    public void CodeTable_ShowsTheSelectedRowsHelp()
    {
        RunCodes(new CodeConfig(), (_, editor, grid) =>
        {
            var help = Find<Label>(editor, "Code help");

            grid.CurrentCell = grid.Rows[4].Cells[1];
            Assert.Equal("Each cut: Setup\nGets the cut ready.", help.Text);
            grid.CurrentCell = grid.Rows[3].Cells[0];
            Assert.StartsWith("Select a row", help.Text);
        });
    }

    [Fact]
    public void CodeTable_IsAsTallAsItsRows()
    {
        RunCodes(new CodeConfig(), (form, _, grid) =>
        {
            var rows = grid.ColumnHeadersHeight + 2
                + grid.Rows.GetRowsHeight(DataGridViewElementStates.Visible);
            Assert.Equal(rows, grid.Height);
            form.Width = 420;
            Application.DoEvents();
            Assert.Equal(rows + SystemInformation.HorizontalScrollBarHeight, grid.Height);
            Assert.Equal(grid.Rows.Count, grid.DisplayedRowCount(false));
        });
    }

    private static IEnumerable<string> Column(DataGridView grid, int column) =>
        grid.Rows.Cast<DataGridViewRow>().Select(row => (string)row.Cells[column].Value);

    private static void RunCodes(CodeConfig config, Action<Form, PostSettingsEditor, PostCodeGrid> body) =>
        Run(() =>
        {
            using var form = new Form { ClientSize = new System.Drawing.Size(860, 600) };
            var editor = new PostSettingsEditor(config, PostSettingsLayout.TryBuild(typeof(CodeConfig)))
            {
                Dock = DockStyle.Fill,
            };
            form.Controls.Add(editor);
            form.Show();
            Application.DoEvents();
            body(form, editor, All<PostCodeGrid>(editor).Single());
        });

    public sealed class CodeConfig
    {
        [Description("Starts the program.")]
        [PostSetting("Codes", 0)]
        [PostCode("Program", "Start", "Starts")]
        public string Start { get; set; } = "BEGIN";

        [Description("Ends the program.")]
        [PostSetting("Codes", 1)]
        [PostCode("Program", "End", "Ends")]
        public string End { get; set; }

        [Description("Gets the cut ready.")]
        [PostSetting("Codes", 2)]
        [PostCode("Each cut", "Setup", "Readies")]
        public string Setup { get; set; } = "L0";

        [Description("A number beside the codes.")]
        [PostSetting("Codes", 3)]
        public int Count { get; set; } = 3;

        [Description("Rows with a number.")]
        [PostSetting("Codes", 4)]
        public List<SampleRow> Sizes { get; set; } = new() { new() { Name = "Steel", Size = 1 } };
    }

    private static PostSettingsEditor NewEditor(SampleConfig config)
    {
        var editor = new PostSettingsEditor(config, PostSettingsLayout.TryBuild(typeof(SampleConfig)))
        {
            Size = new System.Drawing.Size(700, 500),
        };
        editor.CreateControl();
        return editor;
    }

    private static T Find<T>(Control root, string accessibleName) where T : Control =>
        All<T>(root).Single(c => c.AccessibleName == accessibleName);

    private static void Run(Action body) =>
        StaTestThread.Run(body, TimeSpan.FromSeconds(30), "PostSettingsEditor test timed out.");

    public sealed class SampleConfig
    {
        [Description("Optional decimal.")]
        [PostSetting("Main", 0, Minimum = 0, Maximum = 100)]
        public double? Threshold { get; set; }

        [Description("Optional integer.")]
        [PostSetting("Main", 1, Minimum = 0, Maximum = 100000)]
        public int? Raise { get; set; } = 2000;

        [Description("Rows.")]
        [PostSetting("Main", 2)]
        public List<SampleRow> Ranges { get; set; } =
            new() { new() { Name = "Steel", Size = 0.125, Code = 7, Library = "STEEL" } };

        [Description("Picks a row.")]
        [PostSetting("Main", 3, SuggestionsTable = nameof(Ranges), SuggestionsColumn = nameof(SampleRow.Library))]
        public string Selected { get; set; } = "STEEL";
    }

    public sealed class SampleRow
    {
        public string Name { get; set; } = "";
        public double Size { get; set; }
        public int Code { get; set; }
        public string Library { get; set; } = "";
    }
}
