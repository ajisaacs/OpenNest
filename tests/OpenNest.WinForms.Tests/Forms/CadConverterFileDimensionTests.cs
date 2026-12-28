using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using OpenNest.Controls;
using OpenNest.Dimensions;
using OpenNest.Forms;
using static OpenNest.WinForms.Tests.FormTesting;
using CadLine = ACadSharp.Entities.Line;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// The dimensions a file draws show in the CAD Converter without joining what is cut. The file
/// draws two 4 x 4 squares side by side, each with its width dimensioned below it.
/// </summary>
public class CadConverterFileDimensionTests
{
    [Fact]
    public void AddingAFile_ShowsItsDimensions_AndCutsNoneOfThem() => WithFile((form, item) =>
    {
        var view = Field<EntityView>(form, "entityView1");

        Assert.Equal(2, view.FileDimensions.Count);
        Assert.Equal(
            new[] { "4 5/8", "\u00D84.00" },
            view.FileDimensions.Select(d => Assert.Single(d.Texts).Value));
        Assert.All(view.FileDimensions, d => Assert.Single(d.Lines));
        Assert.Equal(8, item.Entities.Count);
        Assert.Empty(item.Dimensions);
        Assert.All(form.GetDrawings(), d => Assert.Equal(8, d.SourceEntities.Count));
    });

    // The squares are 4 wide: the first draws a number its width is not.
    [Fact]
    public void EachDimension_CarriesItsResult_AndTheCheckMarksIt() => WithFile((form, item) =>
    {
        var view = Field<EntityView>(form, "entityView1");
        Assert.Equal(
            new[] { DimensionStatus.NotVerified, DimensionStatus.Matches },
            view.FileDimensions.Select(d => d.Finding.Status));
        Assert.All(
            view.FileDimensions, d => Assert.Contains(d.Finding, item.DimensionFindings.Findings));

        Field<Button>(form, "btnDimensionCheck").PerformClick();
        var window = Assert.Single(form.OwnedForms.OfType<DimensionCheckForm>());
        var grid = window.Controls.OfType<DataGridView>().Single();
        grid.Rows[1].Selected = true;
        Assert.Same(view.FileDimensions[1].Finding, view.CheckedFinding);

        window.Close();
        Application.DoEvents();
        Assert.Null(view.CheckedFinding);
    });

    [Fact]
    public void SeparatingParts_GivesEachItsOwnDimension() => WithFile((form, _) =>
    {
        WaitForParts(form);
        Assert.True(form.SeparateParts(null));

        var items = Field<FileListControl>(form, "fileList").Items;
        Assert.Equal(2, items.Count);
        Assert.Equal(
            new[] { "4 5/8", "\u00D84.00" },
            items
                .OrderBy(i => i.Bounds.Left)
                .Select(i => Assert.Single(Assert.Single(i.FileDimensions).Texts).Value));
    });

    private static void WithFile(Action<CadConverterForm, FileListItem> test) =>
        ArchUnitsTests.RunSta(() =>
        {
            var directory = Directory.CreateTempSubdirectory("opennest-file-dimensions-").FullName;
            try
            {
                var path = Path.Combine(directory, "squares.dxf");
                DxfWriter.Write(path, TwoSquares(), false);
                using var form = new CadConverterForm();
                Show(form);
                form.AddFile(path);
                test(form, Field<FileListControl>(form, "fileList").SelectedItem!);
                form.Close();
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });

    // The parts are found in the background, and loading a file can restart the search.
    private static void WaitForParts(CadConverterForm form)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (form.CurrentBodies is not { Count: 2 } && DateTime.UtcNow < deadline)
            Application.DoEvents();
        Assert.Equal(2, form.CurrentBodies?.Count);
    }

    private static T Field<T>(CadConverterForm form, string name) =>
        (T)typeof(CadConverterForm)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(form)!;

    private static CadDocument TwoSquares()
    {
        var document = new CadDocument();
        document.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Inches;
        AddSquare(document, 0, "\\A1;4{\\H0.7x;\\S5/8;}");
        AddSquare(document, 10, "%%c4.00");
        return document;
    }

    private static void AddSquare(CadDocument document, double left, string value)
    {
        var corners = new[]
        {
            new XYZ(left, 0, 0),
            new XYZ(left + 4, 0, 0),
            new XYZ(left + 4, 4, 0),
            new XYZ(left, 4, 0),
        };
        for (var i = 0; i < corners.Length; i++)
            document.Entities.Add(new CadLine(corners[i], corners[(i + 1) % corners.Length]));

        var drawn = new BlockRecord($"*D{left + 1}");
        drawn.Entities.Add(new CadLine(new XYZ(left, -1, 0), new XYZ(left + 4, -1, 0)));
        drawn.Entities.Add(
            new MText { Value = value, InsertPoint = new XYZ(left + 2, -1, 0), Height = 0.25 });
        document.Entities.Add(
            new DimensionLinear
            {
                FirstPoint = corners[0],
                SecondPoint = corners[1],
                DefinitionPoint = new XYZ(left + 4, -1, 0),
                Block = drawn,
            });
    }
}
