using System.Security.Cryptography;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;
using static OpenNest.WinForms.Tests.TestReflection;

namespace OpenNest.WinForms.Tests.Forms;

public class UpdateDrawingsFormTests
{
    private const string Server = "http://library.test:8090";

    [Fact]
    public void ListsNewerRevisionsFirst_ChecksThem_AndPlansTheUpdate() => UndoTestEnv.Run(env =>
    {
        var store = new Store();
        var square = LinkSquare(env.Nest, store);
        env.Nest.Drawings.Add(new Drawing("a local part", UndoTestEnv.Square(2)));
        using var form = new UpdateDrawingsForm(store, Server, env.Nest);
        form.ShowMessage = (text, _, _) => throw new Xunit.Sdk.XunitException("Unexpected message: " + text);
        form.Show();
        var update = Field<Button>(form, "updateButton");
        PumpUntil(() => update.Enabled, "the library check");

        var rows = Field<DataGridView>(form, "drawingGrid").Rows;
        Assert.Equal(new object[] { true, "square", "1", "2", 5, "Newer revision available" }, Cells(rows[0]));
        Assert.Equal(new object[] { false, "a local part", "", "", 0, "Not from the library" }, Cells(rows[1]));
        Assert.True(rows[1].Cells[0].ReadOnly);
        Assert.Equal("1 drawing has a newer library revision.", Field<Label>(form, "statusLabel").Text);

        rows[0].Cells[0].Value = false;
        Assert.False(update.Enabled);
        Field<Button>(form, "checkAllButton").PerformClick();
        Assert.False((bool)rows[1].Cells[0].Value);
        update.PerformClick();
        PumpUntil(() => form.DialogResult == DialogResult.OK, "the download");

        Assert.Same(square, Assert.Single(form.PlannedUpdate.Updates).Previous);
        Assert.Same(square, env.Nest.Drawings.Single(d => d.Name == "square"));
    });

    [Fact]
    public void FromADrawing_OnlyThatOneStartsChecked() => UndoTestEnv.Run(env =>
    {
        var store = new Store();
        LinkSquare(env.Nest, store);
        var other = new Drawing("other", UndoTestEnv.Square(2));
        env.Nest.Drawings.Add(other);
        store.Link(other, UndoTestEnv.Square(2));
        using var form = new UpdateDrawingsForm(store, Server, env.Nest, other);
        form.Show();
        PumpUntil(() => Field<Button>(form, "updateButton").Enabled, "the library check");

        var rows = Field<DataGridView>(form, "drawingGrid").Rows.Cast<DataGridViewRow>();
        Assert.Equal(new[] { ("other", true), ("square", false) },
            rows.Select(r => ((string)r.Cells[1].Value, (bool)r.Cells[0].Value)));
    });

    [Fact]
    public void Warnings_AreShownFirst_AndCancelKeepsTheDialogOpen() => UndoTestEnv.Run(env =>
    {
        var store = new Store();
        LinkSquare(env.Nest, store, side: 12);
        var messages = new List<string>();
        using var form = new UpdateDrawingsForm(store, Server, env.Nest);
        form.ShowMessage = (text, _, _) => { messages.Add(text); return DialogResult.Cancel; };
        form.Show();
        PumpUntil(() => Field<Button>(form, "updateButton").Enabled, "the library check");

        var task = form.UpdateCheckedAsync();
        PumpUntil(() => task.IsCompleted, "the download");

        Assert.Contains("size changes from 10 x 10 to 12 x 12", Assert.Single(messages));
        Assert.Null(form.PlannedUpdate);
        Assert.True(form.Visible);
    });

    [Fact]
    public void AFailedRequest_IsReported() => UndoTestEnv.Run(env =>
    {
        var store = new Store { Failure = new IOException("no server") };
        LinkSquare(env.Nest, store);
        var messages = new List<string>();
        using var form = new UpdateDrawingsForm(store, Server, env.Nest);
        form.ShowMessage = (text, _, _) => { messages.Add(text); return DialogResult.OK; };
        form.Show();
        PumpUntil(() => messages.Count > 0, "the message");

        Assert.Equal("Could not read the drawing library: no server", Assert.Single(messages));
        Assert.False(Field<Button>(form, "updateButton").Enabled);
    });

    [Fact]
    public void Applying_IsOneUndoStep_AndUpdatesTheView() => UndoTestEnv.Run(env =>
    {
        var store = new Store();
        LinkSquare(env.Nest, store, side: 8);
        env.Editor.PlateManager.LoadAt(0);
        // Recorded first, so the update alone is what Undo reverts.
        env.Editor.RecordChange("Link", () => { });
        var plateCount = env.Nest.Plates.Count;
        var found = Pumped(LibraryDrawingUpdate.FindAsync(env.Nest, Server, store), "the library check");
        var plan = Pumped(Desktop.LibraryUpdateDownload.PlanAsync(env.Nest, Server, store, found), "the download");
        string? shown = null;

        env.AssertOneUndoableEdit("Update Drawings", () =>
        {
            var apply = env.Editor.ApplyLibraryUpdateAsync(plan, (text, _) => shown = text);
            PumpUntil(() => apply.IsCompleted, "the layout check");
            Assert.Equal(plateCount, env.Nest.Plates.Count);
            Assert.Equal(env.View.Plate.Parts, env.View.LayoutParts.Select(layout => layout.BasePart));
        });

        Assert.Contains("Updated 'square' from revision 1 to 2.", shown);
        Assert.Contains("Replaced 5 placed parts on 3 plates.", shown);
        // AssertOneUndoableEdit ends on Redo; the link follows the history too.
        Assert.Equal(2, env.Nest.Drawings.Single().Library!.Revision);
        Assert.True(env.Host.TryUndo(env.Editor));
        Assert.Equal(1, env.Nest.Drawings.Single().Library!.Revision);
    });

    private static T Pumped<T>(Task<T> task, string what)
    {
        PumpUntil(() => task.IsCompleted, what);
        return task.Result;
    }

    [Fact]
    public void TheDrawingListMenu_OffersItForTheSelectedDrawing_InDatabaseModeOnly() =>
        StaTestThread.Run(() =>
        {
            using var list = new DrawingListBox { SaveToLibraryUnavailableReason = "Database mode only" };
            var drawing = new Drawing("a", new CNC.Program());
            list.Items.Add(drawing);
            list.SelectedItem = drawing;
            var requested = new List<Drawing>();
            list.UpdateDrawingsRequested += (_, d) => requested.Add(d);
            var item = list.ContextMenuStrip!.Items["mnuUpdateDrawings"]!;

            UndoTestEnv.Invoke(list.ContextMenuStrip, "OnOpening", new System.ComponentModel.CancelEventArgs());
            Assert.True(item.Available);
            Assert.Equal((false, "Database mode only"), (item.Enabled, item.ToolTipText));

            list.SaveToLibraryUnavailableReason = null;
            UndoTestEnv.Invoke(list.ContextMenuStrip, "OnOpening", new System.ComponentModel.CancelEventArgs());
            item.PerformClick();
            Assert.Same(drawing, Assert.Single(requested));
        }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    private static object[] Cells(DataGridViewRow row) => row.Cells.Cast<DataGridViewCell>().Select(c => c.Value).ToArray();

    private static Drawing LinkSquare(Nest nest, Store store, double side = 10)
    {
        var square = nest.Drawings.Single(d => d.Name == "square");
        store.Link(square, UndoTestEnv.Square(side));
        return square;
    }

    /// <summary>A library whose drawings are all at revision 2.</summary>
    private sealed class Store : IDrawingLibraryStore
    {
        private readonly Dictionary<Guid, (DrawingLibraryRecord Record, byte[] Package)> _drawings = new();

        public Exception? Failure { get; init; }

        /// <summary>Links <paramref name="drawing"/> to revision 1 and stores <paramref name="latest"/> as revision 2.</summary>
        public void Link(Drawing drawing, CNC.Program latest)
        {
            var package = DrawingPackage.Write(new Drawing(drawing.Name, latest), Units.Inches);
            var record = new DrawingLibraryRecord
            {
                Id = Guid.NewGuid(),
                Revision = 2,
                Name = drawing.Name,
                PackageSha256 = Convert.ToHexString(SHA256.HashData(package)).ToLowerInvariant(),
            };
            _drawings[record.Id] = (record, package);
            drawing.Library = new DrawingLibraryLink(Server, record.Id, 1, CutType.Laser, 0, "", "", Units.Inches, "", "");
        }

        public Task<DrawingLibraryRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            Failure != null ? Task.FromException<DrawingLibraryRecord?>(Failure)
                : Task.FromResult<DrawingLibraryRecord?>(_drawings[id].Record);

        public Task<byte[]?> GetRevisionPackageAsync(Guid id, int revision, CancellationToken cancellationToken = default) =>
            Task.FromResult<byte[]?>(_drawings[id].Package);

        public Task<DrawingLibraryPage> QueryAsync(DrawingLibraryQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DrawingLibraryPage?> GetRevisionsAsync(Guid id, int offset = 0, int limit = 0,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UploadAsync(DrawingLibraryRecord record, byte[] package,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UpdatePackageAsync(Guid id, DrawingLibraryRecord record, byte[] package,
            int expectedRevision, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DrawingLibraryRecord> UpdateMetadataAsync(Guid id, DrawingLibraryRecord record, int expectedRevision,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
