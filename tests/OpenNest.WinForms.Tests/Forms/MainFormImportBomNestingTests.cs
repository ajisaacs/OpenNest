using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Engine;
using OpenNest.Engine.Jobs;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO.Bom;
using OpenNest.Shapes;
using static OpenNest.WinForms.Tests.TestReflection;

namespace OpenNest.WinForms.Tests.Forms;

// File-mode Import BOM nesting what it created, live in the main window. Reads
// Application.OpenForms through MainForm, so it must not overlap fill-lifetime tests.
[Collection("Fill operation lifetime")]
public class MainFormImportBomNestingTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromMinutes(1);

    [Fact]
    public void EachCreatedNestIsNestedInItsOwnTab_InOrder_AndStaysOpenUnsaved() => StaTestThread.Run(() =>
    {
        using var main = new Host();
        var solved = new List<string>();
        main.SolveReleasedNest = (tab, request, cts) =>
        {
            solved.Add(tab.Nest.Name);
            // Auto Nest runs on the nest the operator is shown.
            Assert.Same(tab, main.ActiveMdiChild);
            return Task.Run(() => NestPipeline.Run(
                NestingEngineRegistry.Create("Rectangles"), "Rectangles", request, null, cts.Token));
        };
        var notes = new List<string>();
        main.ShowImportNestingNotes = notes.Add;
        main.Show();
        var first = NestOf("Frame - 0.25 Steel", 6);
        var second = NestOf("Frame - 0.5 Steel", 2);
        main.OpenNewNest(first);
        main.OpenNewNest(second);

        Run(main.NestImportedAsync(new[] { first, second }));

        Assert.Equal(new[] { first.Name, second.Name }, solved);
        Assert.Equal(6, first.Plates.Sum(p => p.Parts.Count * p.Quantity));
        Assert.Equal(2, second.Plates.Sum(p => p.Parts.Count * p.Quantity));
        // Everything was placed, so there is nothing to say.
        Assert.Empty(notes);
        var tabs = Tabs(main);
        Assert.Equal(2, tabs.Count);
        var firstTab = tabs.Single(f => ReferenceEquals(f.Nest, first));
        Assert.Same(firstTab, main.ActiveMdiChild);
        // Each nest's layout is one undoable step, and the nests are the operator's again.
        Assert.All(tabs, tab => Assert.Equal((1, "Auto Nest"), (tab.History.UndoCount, tab.History.UndoLabel)));
        Assert.True(main.TryUndo(firstTab));
        // Undo restores the tab's nest as it was created.
        Assert.DoesNotContain(firstTab.Nest.Plates, p => p.Parts.Count > 0);
    }, TestTimeout, "The Import BOM nesting test did not complete.");

    [Fact]
    public void StoppingAutoNest_LeavesThatNestAndTheRestAsCreated() => StaTestThread.Run(() =>
    {
        using var main = new Host();
        var solved = new List<string>();
        main.SolveReleasedNest = (tab, _, cts) =>
        {
            solved.Add(tab.Nest.Name);
            // The progress window's Stop.
            cts.Cancel();
            return Task.FromException<NestPipelineResult>(new OperationCanceledException(cts.Token));
        };
        var notes = new List<string>();
        main.ShowImportNestingNotes = notes.Add;
        main.Show();
        var first = NestOf("Frame - 0.25 Steel", 4);
        var second = NestOf("Frame - 0.5 Steel", 4);
        main.OpenNewNest(first);
        main.OpenNewNest(second);

        Run(main.NestImportedAsync(new[] { first, second }));

        Assert.Equal(new[] { first.Name }, solved);
        Assert.Empty(notes);
        Assert.Equal(2, Tabs(main).Count);
        Assert.All(new[] { first, second }, nest => Assert.DoesNotContain(nest.Plates, p => p.Parts.Count > 0));
        // The operator is left on the nest they stopped, free to nest it themselves.
        var stoppedTab = Tabs(main).Single(f => ReferenceEquals(f.Nest, first));
        Assert.Same(stoppedTab, main.ActiveMdiChild);
        Assert.Equal(0, stoppedTab.History.UndoCount);
    }, TestTimeout, "The Import BOM nesting stop test did not complete.");

    [Fact]
    public void ANestAutoNestCouldNotFinish_IsNamed_AndTheOthersAreStillNested() => StaTestThread.Run(() =>
    {
        using var main = new Host();
        main.SolveReleasedNest = (_, request, cts) => Task.Run(() => NestPipeline.Run(
            NestingEngineRegistry.Create("Rectangles"), "Rectangles", request, null, cts.Token));
        var notes = new List<string>();
        main.ShowImportNestingNotes = notes.Add;
        main.Show();
        // A part larger than its sheet cannot be placed.
        var tooBig = NestOf("Frame - 0.25 Steel", 1, partSize: 200);
        var fits = NestOf("Frame - 0.5 Steel", 3);
        main.OpenNewNest(tooBig);
        main.OpenNewNest(fits);

        Run(main.NestImportedAsync(new[] { tooBig, fits }));

        var note = Assert.Single(notes);
        Assert.StartsWith(tooBig.Name + ": ", note);
        Assert.DoesNotContain(fits.Name, note);
        Assert.DoesNotContain(tooBig.Plates, p => p.Parts.Count > 0);
        Assert.Equal(3, fits.Plates.Sum(p => p.Parts.Count * p.Quantity));
    }, TestTimeout, "The Import BOM nesting notes test did not complete.");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CreateNests_OpensTheNestInTheMainWindow_AndNestsItOnlyWhenTicked(bool nestAfter) => StaTestThread.Run(() =>
    {
        using var files = new WindowsAcceptanceFiles();
        files.WriteSquare("PT01");
        var rows = BomImportRows.Build(
            new List<BomItem>
            {
                new() { FileName = "PT01", Qty = 5, Material = "Steel", Thickness = 0.25 },
            },
            files.Folder);
        using var main = new Host();
        var solves = 0;
        main.SolveReleasedNest = (_, request, cts) =>
        {
            solves++;
            return Task.Run(() => NestPipeline.Run(
                NestingEngineRegistry.Create("Rectangles"), "Rectangles", request, null, cts.Token));
        };
        var notes = new List<string>();
        main.ShowImportNestingNotes = notes.Add;
        main.Show();
        // With no machines and the stock nest defaults, so the test reads none of this PC's own.
        using var dialog = new BomImportForm(new NestDefaults(), () => new List<MachineConfig>());

        Run(main.RunImportBomAsync(dialog, form =>
        {
            // The operator's part, in place of the modal dialog: list the BOM, then Create.
            form.Show();
            form.LoadRows(rows);
            Field<CheckBox>(form, "chkNestAfter").Checked = nestAfter;
            Field<Button>(form, "btnCreateNests").PerformClick();
            Assert.False(form.Visible);
        }));

        var tab = Assert.Single(Tabs(main));
        Assert.Same(Assert.Single(dialog.CreatedNests), tab.Nest);
        Assert.Equal(5, Assert.Single(tab.Nest.Drawings).Quantity.Required);
        Assert.Empty(notes);
        Assert.Equal(nestAfter ? 1 : 0, solves);
        Assert.Equal(nestAfter ? 5 : 0, tab.Nest.Plates.Sum(p => p.Parts.Count * p.Quantity));
    }, TestTimeout, "The Import BOM create-and-nest test did not complete.");

    [Fact]
    public void WhileAnotherJobRuns_NothingIsNested_AndTheOperatorIsTold() => StaTestThread.Run(() =>
    {
        using var main = new Host();
        var solves = 0;
        main.SolveReleasedNest = (_, _, _) =>
        {
            solves++;
            return Task.FromResult<NestPipelineResult>(null!);
        };
        var notes = new List<string>();
        main.ShowImportNestingNotes = notes.Add;
        main.Show();
        var nest = NestOf("Frame - 0.25 Steel", 4);
        main.OpenNewNest(nest);
        // A fill's progress window is not modal, so Import BOM can be reached while it is open.
        using var cts = new CancellationTokenSource();
        using var fillProgress = new NestProgressForm(cts, showPlateRow: true);
        fillProgress.Show();

        Run(main.NestImportedAsync(new[] { nest }));

        Assert.Equal(0, solves);
        Assert.StartsWith("Auto Nest did not run on the new nests", Assert.Single(notes));
        Assert.DoesNotContain(nest.Plates, p => p.Parts.Count > 0);
    }, TestTimeout, "The Import BOM busy test did not complete.");

    private static Nest NestOf(string name, int quantity, double partSize = 0)
    {
        var nest = new Nest(name) { Units = Units.Inches };
        nest.PlateDefaults.Size = new Size(48, 96);
        var drawing = new RectangleShape
        {
            Name = name + "-A",
            Length = partSize > 0 ? partSize : 4,
            Width = partSize > 0 ? partSize : 2,
        }.GetDrawing();
        drawing.Quantity.Required = quantity;
        nest.Drawings.Add(drawing);
        // As BomNestBuilder leaves it: one empty plate.
        nest.CreatePlate();
        return nest;
    }

    private static List<EditNestForm> Tabs(MainForm main) =>
        main.MdiChildren.OfType<EditNestForm>().Where(f => !f.IsDisposed).ToList();

    private static void Run(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted && DateTime.UtcNow < until)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
        Assert.True(task.IsCompleted, "Timed out.");
        task.GetAwaiter().GetResult();
    }

    private sealed class Host : MainForm
    {
        // No startup migrations/automatic new document, and no settings save at close.
        protected override void OnLoad(EventArgs e) { }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { }
    }
}
