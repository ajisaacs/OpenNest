using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Dimensions;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// The CAD Converter's Dimension Check on a 10 x 6 plate whose file dimensions its width as
/// 10.25, its height as 6.00, a note and a width marked not to scale.
/// </summary>
public class CadConverterDimensionCheckTests
{
    [Fact]
    public void DifferingDimensions_FlagTheButton_AndAreListedFirst() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        form.LoadDrawings([Part()]);
        var button = Field<Button>(form, "btnDimensionCheck");
        Assert.Equal("Check Dims...", button.Text);

        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        item.DimensionFindings = Findings(item.Entities);
        Invoke(form, "RefreshDimensionCheck");

        Assert.Equal("Check Dims (2)", button.Text);
        button.PerformClick();
        var table = Assert.Single(form.OwnedForms.OfType<DimensionCheckForm>());
        var grid = table.Controls.OfType<DataGridView>().Single();
        Assert.Equal(
            new[]
            {
                ("10.25", "10.000", "Differs"),
                ("180 NTS", "10.000", "Not to scale"),
                ("SEE NOTE", "10.000", "Not verified: " + DimensionCheck.NotAValue),
                ("6.00", "6.000", "Matches"),
            },
            grid.Rows.Cast<DataGridViewRow>().Select(r =>
                (r.Cells[0].Value!.ToString()!, r.Cells[1].Value!.ToString()!, r.Cells[2].Value!.ToString()!)));
        Assert.Contains("1 match", table.Controls.OfType<Label>().Single().Text);
        form.Close();
    });

    [Fact]
    public void ViewDrawnToScale_FlagsTheFile_AndListsItsDimensions() =>
        ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        form.LoadDrawings([Part()]);
        var view = Field<EntityView>(form, "entityView1");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        // The 10 x 6 plate dimensioned as 5 x 3: drawn at 2:1, with one value off that scale.
        item.DimensionFindings = DimensionCheck.Run(
            [
                Linear(new Vector(0, 0), new Vector(10, 0), 0, "5.00"),
                Linear(new Vector(0, 6), new Vector(10, 6), 0, "5.00"),
                Linear(new Vector(10, 0), new Vector(10, 6), System.Math.PI / 2, "3.00"),
                Linear(new Vector(0, 0), new Vector(0, 6), System.Math.PI / 2, "3.50"),
            ],
            item.Entities
        );
        Invoke(form, "RefreshDimensionCheck");

        var button = Field<Button>(form, "btnDimensionCheck");
        Assert.Equal("Check Dims (2)", button.Text);
        Assert.StartsWith("1 dimension differs, drawn at 2:1", FileListControl.DetailText(item));
        button.PerformClick();
        var table = Assert.Single(form.OwnedForms.OfType<DimensionCheckForm>());
        var grid = table.Controls.OfType<DataGridView>().Single();
        Assert.Equal(
            new[]
            {
                ("3 dimensions", "", "Drawn at 2:1, so it would be cut at double size. Use Tools > Scale... to make it full size"),
                ("3.50", "6.000", "Differs"),
                ("5.00", "10.000", "Double size (drawn at 2:1)"),
                ("5.00", "10.000", "Double size (drawn at 2:1)"),
                ("3.00", "6.000", "Double size (drawn at 2:1)"),
            },
            grid.Rows.Cast<DataGridViewRow>().Select(r =>
                (r.Cells[0].Value!.ToString()!, r.Cells[1].Value!.ToString()!, r.Cells[2].Value!.ToString()!)));

        // The scale's line stands for several dimensions, so it marks nothing on the view.
        grid.Rows[0].Selected = true;
        Assert.Null(view.CheckedSpan);
        grid.Rows[1].Selected = true;
        Assert.NotNull(view.CheckedSpan);
        grid.Rows[4].Selected = true;
        var span = Assert.NotNull(view.CheckedSpan);
        Assert.Equal(new Vector(10, 6), span.To);
        form.Close();
    });

    [Fact]
    public void SelectingARow_ShowsWhatWasMeasuredOnTheView() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        form.LoadDrawings([Part()]);
        var view = Field<EntityView>(form, "entityView1");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        item.DimensionFindings = Findings(item.Entities);
        Field<Button>(form, "btnDimensionCheck").PerformClick();
        var table = Assert.Single(form.OwnedForms.OfType<DimensionCheckForm>());
        var grid = table.Controls.OfType<DataGridView>().Single();
        Assert.Null(view.CheckedSpan);

        grid.Rows[3].Selected = true;
        var span = Assert.NotNull(view.CheckedSpan);
        Assert.Equal(6, span.From.DistanceTo(span.To), 9);

        table.Close();
        Application.DoEvents();
        Assert.Null(view.CheckedSpan);
        form.Close();
    });

    [Fact]
    public void SelectingAHeightBetweenOppositeCorners_MarksItVertically() =>
        ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        form.LoadDrawings([Part()]);
        var view = Field<EntityView>(form, "entityView1");
        var item = Field<FileListControl>(form, "fileList").SelectedItem!;
        item.DimensionFindings = DimensionCheck.Run(
            [Linear(new Vector(0, 6), new Vector(10, 0), System.Math.PI / 2, "6.00")],
            item.Entities);
        Field<Button>(form, "btnDimensionCheck").PerformClick();
        var table = Assert.Single(form.OwnedForms.OfType<DimensionCheckForm>());

        table.Controls.OfType<DataGridView>().Single().Rows[0].Selected = true;

        var span = Assert.NotNull(view.CheckedSpan);
        Assert.Equal(new Vector(0, 6), span.From);
        Assert.Equal(new Vector(0, 0), span.To);
        Assert.Equal(new Vector(10, 0), span.Feature);
        using var bitmap = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(bitmap, new Rectangle(Point.Empty, view.Size));
        form.Close();
    });

    [Theory]
    [InlineData(false, 1, true)]
    [InlineData(true, 1, false)]
    public void Accept_AsksEachTimeADrawingHasADifferingDimension(bool answer, int asked, bool staysOpen) =>
        ArchUnitsTests.RunSta(() =>
        {
            using var form = new AnsweringForm { Answer = answer };
            Show(form);
            form.LoadDrawings([Part()]);
            var item = Field<FileListControl>(form, "fileList").SelectedItem!;
            item.DimensionFindings = Findings(item.Entities);

            form.DialogResult = DialogResult.OK;
            form.Close();

            Assert.Equal(asked, form.Questions.Count);
            Assert.Contains("2 dimensions differ", form.Questions[0]);
            Assert.Equal(staysOpen, form.Visible);
            form.DialogResult = DialogResult.Cancel;
            form.Close();
        });

    [Fact]
    public void Accept_DoesNotAskWhenNothingDiffers_NorOnCancel() => ArchUnitsTests.RunSta(() =>
    {
        using var clear = new AnsweringForm();
        Show(clear);
        clear.LoadDrawings([Part()]);
        clear.DialogResult = DialogResult.OK;
        clear.Close();
        Assert.Empty(clear.Questions);
        Assert.False(clear.Visible);

        using var canceled = new AnsweringForm();
        Show(canceled);
        canceled.LoadDrawings([Part()]);
        var item = Field<FileListControl>(canceled, "fileList").SelectedItem!;
        item.DimensionFindings = Findings(item.Entities);
        canceled.DialogResult = DialogResult.Cancel;
        canceled.Close();
        Assert.Empty(canceled.Questions);
        Assert.False(canceled.Visible);
    });

    [Fact]
    public void FileWithADifferingDimension_IsLightRedInTheList_AndSaysSo() => ArchUnitsTests.RunSta(() =>
    {
        using var host = new Form { ClientSize = new System.Drawing.Size(300, 300) };
        var list = new FileListControl { Dock = DockStyle.Fill };
        host.Controls.Add(list);
        host.Show();
        var entities = Outline();
        list.AddItem(new FileListItem { Name = "A plain", Entities = entities });
        list.AddItem(new FileListItem
        {
            Name = "B flagged",
            Entities = entities,
            DimensionFindings = Findings(entities),
        });

        Assert.StartsWith("2 dimensions differ", FileListControl.DetailText(list.Items[1]));
        Assert.DoesNotContain("differ", FileListControl.DetailText(list.Items[0]));

        // Row 0 is selected, row 1 is flagged; then the flagged row is selected too.
        Assert.NotEqual(FileListControl.FlaggedColor.ToArgb(), RowColor(list, 0));
        Assert.Equal(FileListControl.FlaggedColor.ToArgb(), RowColor(list, 1));
        list.ProcessArrowKey(Keys.Down);
        Assert.Equal(FileListControl.FlaggedSelectedColor.ToArgb(), RowColor(list, 1));
        host.Close();
    });

    // A point in the row's top right corner, clear of its text and its selection bar.
    private static int RowColor(FileListControl list, int row)
    {
        using var bitmap = new Bitmap(list.Width, list.Height);
        list.DrawToBitmap(bitmap, new Rectangle(Point.Empty, list.Size));
        return bitmap.GetPixel(list.Width - 20, row * 48 + 3).ToArgb();
    }

    private sealed class AnsweringForm : CadConverterForm
    {
        public bool Answer { get; init; }

        public List<string> Questions { get; } = [];

        internal override bool ConfirmFlaggedDrawings(string question)
        {
            Questions.Add(question);
            return Answer;
        }
    }

    private static DimensionCheckResult Findings(IReadOnlyList<Entity> geometry) =>
        DimensionCheck.Run(
            [
                Linear(new Vector(10, 0), new Vector(10, 6), System.Math.PI / 2, "6.00"),
                Linear(new Vector(0, 0), new Vector(10, 0), 0, "SEE NOTE"),
                Linear(new Vector(0, 0), new Vector(10, 0), 0, "10.25"),
                Linear(new Vector(0, 0), new Vector(10, 0), 0, "180 NTS"),
            ],
            geometry
        );

    private static SourceDimension Linear(Vector first, Vector second, double direction, string text) =>
        new()
        {
            Kind = SourceDimensionKind.Linear,
            First = first,
            Second = second,
            Direction = direction,
            Text = text,
        };

    private static List<Entity> Outline()
    {
        var entities = new List<Entity>
        {
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 6), new Line(10, 6, 0, 6), new Line(0, 6, 0, 0),
        };
        var layer = new Layer("0") { IsVisible = true };
        foreach (var e in entities)
            e.Layer = layer;
        return entities;
    }

    private static Drawing Part()
    {
        var entities = Outline();
        return CadImporter.BuildDrawing(new CadImportResult { Entities = entities, Name = "plate" }, entities,
            new List<Bend>(), 1, null, null);
    }

    private static T Field<T>(object owner, string name) =>
        (T)typeof(CadConverterForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Invoke(CadConverterForm form, string name, params object?[] args) =>
        typeof(CadConverterForm).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, args);
}
