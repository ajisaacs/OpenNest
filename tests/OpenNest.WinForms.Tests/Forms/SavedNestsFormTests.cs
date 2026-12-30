using System.Reflection;
using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;
using static OpenNest.WinForms.Tests.TestReflection;

namespace OpenNest.WinForms.Tests.Forms;

public class SavedNestsFormTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public void HighlightedNestShowsItsPlatesAndDrawings_AndEnterOpensIt()
    {
        StaTestThread.Run(
            () =>
            {
                var first = Record("First job");
                var second = Record("Second job");
                var repository = new FakeRepository(first, second);
                repository.Files[first.Id] = NestFile((Quantity: 2, Parts: 3));
                repository.Files[second.Id] = NestFile((Quantity: 1, Parts: 1));

                using var form = new SavedNestsForm(repository, "http://nest-server:5000");
                form.Show();
                var nests = Field<DataGridView>(form, "nestGrid");
                var plates = Field<DataGridView>(form, "platesGrid");
                var drawings = Field<DataGridView>(form, "drawingsGrid");

                PumpUntil(() => nests.Rows.Count == 2, "the nest page");
                Assert.Equal("First job", nests.Rows[0].Cells[0].Value);
                Assert.Equal("1", nests.Rows[0].HeaderCell.Value);
                Assert.Contains("http://nest-server:5000", form.Text);
                Assert.Contains("Showing 1-2 of 2 nests", form.Text);

                PumpUntil(() => plates.Rows.Count == 1, "the first nest's plates");
                Assert.Equal(2, plates.Rows[0].Cells["Duplicates"].Value);
                Assert.Equal(3, plates.Rows[0].Cells["Parts"].Value);
                Assert.Equal("Plate size (in)", plates.Columns["PlateSize"].HeaderText);
                Assert.Equal(6, drawings.Rows[0].Cells["Nested"].Value);

                nests.CurrentCell = nests.Rows[1].Cells[0];
                PumpUntil(
                    () => plates.Rows.Count == 1 && Equals(plates.Rows[0].Cells["Duplicates"].Value, 1),
                    "the second nest's plates");
                Assert.Equal(1, drawings.Rows[0].Cells["Nested"].Value);

                // Selecting a row does not guarantee keyboard focus after pumping UI events.
                Assert.True(nests.Focus());
                Assert.True(nests.Focused);
                Assert.True(ProcessKey(form, Keys.Enter));
                Assert.Equal(DialogResult.OK, form.DialogResult);
                Assert.Equal(second.Id, form.SelectedId);
            },
            TestTimeout,
            "The saved-nest dialog test did not complete.");
    }

    [Fact]
    public void SelectingAHistoricalVersion_ShowsItsPlatesInTheDetailsAndPreview()
    {
        StaTestThread.Run(
            () =>
            {
                var job = Record("Versioned job");
                var current = NestFile((Quantity: 1, Parts: 1));
                var earlier = NestFile((Quantity: 1, Parts: 3), (Quantity: 1, Parts: 2));
                job.Revision = 3;
                job.FileSize = current.Length;
                var repository = new FakeRepository(job);
                repository.Files[job.Id] = current;
                repository.RevisionFiles[(job.Id, 2)] = earlier;
                repository.Revisions[job.Id] =
                [
                    new NestRecord { Id = job.Id, Revision = 3, Name = job.Name, FileSize = current.Length },
                    new NestRecord { Id = job.Id, Revision = 2, Name = job.Name, FileSize = earlier.Length },
                ];

                using var form = new SavedNestsForm(repository);
                form.Show();
                var plates = Field<DataGridView>(form, "platesGrid");
                var preview = Field<OpenNest.Controls.PlateView>(form, "platePreview");
                var status = Field<Label>(form, "detailsStatus");
                PumpUntil(() => plates.Rows.Count == 1, "the current version's plates");
                var currentPlate = preview.Plate;

                Field<TabControl>(form, "detailsTabs").SelectedIndex = 2;
                NestHistoryForm? history = null;
                PumpUntil(
                    () => (history = Field<NestHistoryForm>(form, "historyView")) != null
                        && Field<DataGridView>(history, "revisions").Rows.Count == 2,
                    "the version history");
                var revisions = Field<DataGridView>(history!, "revisions");

                revisions.CurrentCell = revisions.Rows[1].Cells[0];
                PumpUntil(() => plates.Rows.Count == 2 && status.Text.StartsWith("Version 2"), "version 2's plates");
                Assert.Equal("Plates (2)", Field<TabControl>(form, "detailsTabs").TabPages[0].Text);
                Assert.NotSame(currentPlate, preview.Plate);
                Assert.Equal(3, preview.Plate.Parts.Count);
                Assert.True(preview.Visible);

                revisions.CurrentCell = revisions.Rows[0].Cells[0];
                PumpUntil(() => plates.Rows.Count == 1 && !status.Text.StartsWith("Version"), "the current version again");
                Assert.Single(preview.Plate.Parts);
            },
            TestTimeout,
            "The version preview test did not complete.");
    }

    [Fact]
    public void PlatePreview_StepsThroughThePlates_AndFollowsThePlatesTable()
    {
        StaTestThread.Run(
            () =>
            {
                var job = Record("Two plates");
                var repository = new FakeRepository(job);
                repository.Files[job.Id] = NestFile((Quantity: 1, Parts: 3), (Quantity: 1, Parts: 1));

                using var form = new SavedNestsForm(repository);
                form.Show();
                var plates = Field<DataGridView>(form, "platesGrid");
                var preview = Field<OpenNest.Controls.PlateView>(form, "platePreview");
                var label = Field<Label>(form, "plateLabel");
                var previous = Field<Button>(form, "previousPlateButton");
                var next = Field<Button>(form, "nextPlateButton");

                PumpUntil(() => plates.Rows.Count == 2, "the nest's plates");
                Assert.True(preview.Visible);
                Assert.Equal("Plate 1 of 2", label.Text);
                Assert.Equal(3, preview.Plate.Parts.Count);
                Assert.False(previous.Enabled);
                Assert.True(next.Enabled);

                next.PerformClick();
                Assert.Equal("Plate 2 of 2", label.Text);
                Assert.Single(preview.Plate.Parts);
                Assert.Equal(1, plates.CurrentRow!.Index);
                Assert.Equal(1, plates.SelectedRows[0].Index);
                Assert.True(previous.Enabled);
                Assert.False(next.Enabled);

                plates.CurrentCell = plates.Rows[0].Cells[0];
                Assert.Equal("Plate 1 of 2", label.Text);
                Assert.Equal(3, preview.Plate.Parts.Count);
            },
            TestTimeout,
            "The saved-nest dialog test did not complete.");
    }

    [Fact]
    public void PartBox_FiltersTheListWithTheFindText_AndShowsTheMatchingParts()
    {
        StaTestThread.Run(
            () =>
            {
                var repository = new FakeRepository(Record("First job"), Record("Second job"));
                using var form = new SavedNestsForm(repository);
                form.Show();
                var nests = Field<DataGridView>(form, "nestGrid");
                var part = Field<TextBox>(form, "partBox");
                PumpUntil(() => nests.Rows.Count == 2, "the nest page");
                Assert.False(nests.Columns["PartMatches"]!.Visible);

                // Typing in both boxes sends one request once it pauses.
                var sent = repository.Queries.Count;
                Field<TextBox>(form, "searchBox").Text = "job";
                part.Text = "PT01";
                PumpUntil(() => nests.Columns["PartMatches"]!.Visible, "the part matches");
                var query = Assert.Single(repository.Queries.Skip(sent));
                Assert.Equal(("job", "PT01"), (query.Search, query.Part));
                Assert.Equal("PT01 (3)", nests.Rows[0].Cells["PartMatches"].Value);
                Assert.Equal(1, nests.Columns["PartMatches"]!.DisplayIndex);
                Assert.Equal("First job", nests.Rows[0].Cells[0].Value);

                part.Text = "";
                PumpUntil(() => !nests.Columns["PartMatches"]!.Visible, "the unfiltered list");
                Assert.Equal("", repository.Queries[^1].Part);

                // Enter searches at once and moves to the results instead of opening a nest.
                part.Text = "PT02";
                Assert.True(part.Focus());
                sent = repository.Queries.Count;
                Assert.True(ProcessKey(form, Keys.Enter));
                Assert.Equal("PT02", Assert.Single(repository.Queries.Skip(sent)).Part);
                Assert.Equal(DialogResult.None, form.DialogResult);
                Assert.True(nests.Focused);
            },
            TestTimeout,
            "The part search test did not complete.");
    }

    [Fact]
    public void MissingArchive_ShowsTheErrorInTheDetailsLine_AndEscapeCancels()
    {
        StaTestThread.Run(
            () =>
            {
                var gone = Record("Deleted elsewhere");
                using var form = new SavedNestsForm(new FakeRepository(gone));
                form.Show();
                var status = Field<Label>(form, "detailsStatus");

                PumpUntil(() => status.Text.Contains("no longer exists"), "the missing-nest message");
                Assert.Equal(0, Field<DataGridView>(form, "platesGrid").Rows.Count);
                Assert.False(Field<OpenNest.Controls.PlateView>(form, "platePreview").Visible);
                Assert.Equal("", Field<Label>(form, "plateLabel").Text);

                Assert.True(ProcessKey(form, Keys.Escape));
                Assert.Equal(DialogResult.Cancel, form.DialogResult);
                Assert.Equal(Guid.Empty, form.SelectedId);
            },
            TestTimeout,
            "The saved-nest dialog test did not complete.");
    }

    [Fact]
    public void OpensAsALargeNormalWindowInsideTheOwnersScreen()
    {
        StaTestThread.Run(
            () =>
            {
                using var owner = new Form { StartPosition = FormStartPosition.Manual, Bounds = new(40, 40, 400, 300) };
                owner.Show();
                using var form = new SavedNestsForm(new FakeRepository());
                form.Show(owner);
                var area = Screen.FromControl(owner).WorkingArea;

                // A maximized dialog with fixed MaximizedBounds landed off-screen on a secondary
                // monitor, hiding the modal dialog behind a disabled main window.
                Assert.Equal(FormWindowState.Normal, form.WindowState);
                Assert.True(area.Contains(form.Bounds), $"Dialog bounds {form.Bounds} are outside the working area {area}.");
                Assert.True(
                    form.Width >= area.Width * 8 / 10 && form.Height >= area.Height * 8 / 10,
                    $"Dialog size {form.Size} is small for the working area {area}.");
            },
            TestTimeout,
            "The saved-nest dialog test did not complete.");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void NestInformation_SavesOnlyOnAccept_AndRefusesStaleWrites(bool accept, bool conflict)
    {
        StaTestThread.Run(() =>
        {
            var record = Record("Current name");
            record.Revision = 3;
            record.Comments = "Current metadata notes";
            record.Status = NestStatus.ToBeCut;
            record.Material = "Aluminum";
            record.Thickness = 0.375;
            record.DateCreated = new DateTime(2026, 1, 1);
            var repository = new FakeRepository(record) { Conflict = conflict };
            repository.Files[record.Id] = NestFile((Quantity: 2, Parts: 3));
            record.FileSize = repository.Files[record.Id].Length;
            var original = repository.Files[record.Id].ToArray();
            using var form = new SavedNestsForm(repository, "http://nest-server:5000");
            form.Show();
            PumpUntil(() => Field<DataGridView>(form, "nestGrid").Rows.Count == 1, "the nest page");
            var shown = false;
            form.ShowNestInfoDialog = dialog =>
            {
                shown = true;
                Assert.Equal(record.Name, dialog.NestName);
                Assert.Equal(record.Comments, dialog.Notes);
                Assert.Equal(NestStatus.ToBeCut, dialog.Status);
                Assert.Equal("Aluminum", dialog.MaterialName);
                Assert.Equal(0.375, dialog.Thickness);
                Assert.Equal(new DateTime(2026, 1, 1), dialog.DateCreated);
                dialog.Customer = "Updated customer";
                dialog.Notes = "Updated notes";
                dialog.Status = NestStatus.HasBeenCut;
                dialog.MadeBy = "Operator";
                var nameBox = Assert.IsType<TextBox>(dialog.Controls.Find("nameBox", true).Single());
                Assert.False(nameBox.ReadOnly);
                nameBox.Text = "Renamed job";
                return accept ? DialogResult.OK : DialogResult.Cancel;
            };
            var button = Field<Button>(form, "infoButton");
            Assert.True(button.Enabled);
            Assert.Contains(Field<DataGridView>(form, "nestGrid").ContextMenuStrip!.Items.Cast<ToolStripItem>(),
                item => item.Text == "Nest Information...");
            button.PerformClick();
            PumpUntil(() => shown && form.Enabled, "the information edit");
            Assert.True(shown);
            Assert.True(form.Enabled);
            Assert.Equal(DialogResult.None, form.DialogResult);
            Assert.Equal(Guid.Empty, form.SelectedId);
            Assert.Equal(accept ? 1 : 0, repository.UpdateAttempts);
            if (accept && !conflict)
            {
                Assert.Equal(3, repository.ExpectedRevision);
                Assert.Equal(4, record.Revision);
                Assert.Equal("Updated customer", record.Customer);
                Assert.Equal("Updated notes", record.Comments);
                Assert.Equal("Renamed job", record.Name);
                using var stream = new MemoryStream(repository.Files[record.Id]);
                var nest = new NestReader(stream).Read();
                Assert.Equal("Updated customer", nest.Customer);
                Assert.Equal("Updated notes", nest.Notes);
                Assert.Equal(NestStatus.HasBeenCut, nest.Status);
                Assert.Equal("Operator", nest.MadeBy);
                Assert.Equal("Aluminum", nest.Material.Name);
                Assert.Equal(0.375, nest.Thickness);
                Assert.Equal(new DateTime(2026, 1, 1), nest.DateCreated);
                Assert.Equal("Aluminum", record.Material);
                Assert.Equal(0.375, record.Thickness);
                Assert.Equal(new DateTime(2026, 1, 1), record.DateCreated);
                Assert.Single(nest.Plates);
                Assert.Equal(2, nest.Plates[0].Quantity);
                Assert.Equal(3, nest.Plates[0].Parts.Count);
                Assert.Equal("Updated customer", Field<DataGridView>(form, "nestGrid").Rows[0].Cells["Customer"].Value);
            }
            else
            {
                Assert.Equal(original, repository.Files[record.Id]);
                Assert.Equal(3, record.Revision);
                if (conflict)
                    Assert.Contains("409", Field<Label>(form, "summaryLabel").Text);
            }
        }, TestTimeout, "The information edit did not complete.");
    }

    [Fact]
    public void NestInformation_PendingOperationBlocksReentryAndClose_AndRefreshesWarmedDetails()
    {
        StaTestThread.Run(() =>
        {
            var record = Record("Busy job");
            record.Revision = 1;
            var repository = new FakeRepository(record);
            repository.Files[record.Id] = NestFile((Quantity: 1, Parts: 2));
            record.FileSize = repository.Files[record.Id].Length;
            using var form = new SavedNestsForm(repository, "http://nest-server:5000");
            form.Show();
            PumpUntil(() => Field<DataGridView>(form, "platesGrid").Rows.Count == 1, "warmed details");
            var oldDetails = Field<NestDetailsSession>(form, "details");
            repository.ReadGate = new TaskCompletionSource<bool>();
            repository.SaveGate = new TaskCompletionSource<bool>();
            var shown = false;
            form.ShowNestInfoDialog = dialog =>
            {
                shown = true;
                dialog.Notes = "Saved after wait";
                return DialogResult.OK;
            };
            var operation = form.EditSelectedInfoAsync();
            Assert.False(operation.IsCompleted);
            Assert.False(form.Enabled);
            Assert.False(Field<ToolStripMenuItem>(form, "infoMenuItem").Enabled);
            form.Close();
            Assert.False(form.IsDisposed);
            Assert.True(form.EditSelectedInfoAsync().IsCompletedSuccessfully);
            Assert.False(shown);
            repository.ReadGate.SetResult(true);
            PumpUntil(() => repository.UpdateAttempts == 1, "pending save");
            Assert.True(shown);
            Assert.False(operation.IsCompleted);
            Assert.False(form.Enabled);
            repository.SaveGate.SetResult(true);
            PumpUntil(() => operation.IsCompleted, "completed save");
            Assert.Null(operation.Exception);
            Assert.True(form.Enabled);
            Assert.NotSame(oldDetails, Field<NestDetailsSession>(form, "details"));
            PumpUntil(() => Field<DataGridView>(form, "platesGrid").Rows.Count == 1, "reloaded details");
            Assert.Equal("Saved after wait", record.Comments);
        }, TestTimeout, "The pending information edit did not complete.");
    }

    [Fact]
    public void SelectingSeveralNests_DisablesSingleNestCommands_AndGetMaterialsSumsTheirSheets()
    {
        StaTestThread.Run(
            () =>
            {
                var first = Record("1004-01");
                first.Material = "Mild Steel";
                first.Thickness = 0.25;
                var second = Record("1004-02");
                second.Material = "Mild Steel";
                second.Thickness = 0.25;
                var repository = new FakeRepository(first, second);
                repository.Files[first.Id] = NestFile((Quantity: 2, Parts: 3));
                repository.Files[second.Id] = NestFile((Quantity: 3, Parts: 1));

                using var form = new SavedNestsForm(repository);
                form.Show();
                var nests = Field<DataGridView>(form, "nestGrid");
                PumpUntil(() => nests.Rows.Count == 2, "the nest page");

                nests.SelectAll();
                Application.DoEvents();
                Assert.Equal(2, nests.SelectedRows.Count);
                Assert.False(Field<Button>(form, "infoButton").Enabled);
                Assert.False(Field<ToolStripMenuItem>(form, "duplicateMenuItem").Enabled);
                Assert.Equal("Get Materials for 2 Nests...", Field<ToolStripMenuItem>(form, "materialsMenuItem").Text);

                var records = nests.SelectedRows.Cast<DataGridViewRow>().Select(row => (NestRecord)row.Tag).ToList();
                using var materials = new NestMaterialsForm(
                    repository, _ => Task.FromResult<IReadOnlyList<NestRecord>>(records), "2 selected nests");
                materials.Show();
                var grid = Field<DataGridView>(materials, "grid");
                PumpUntil(() => grid.Rows.Count == 1, "the materials list");
                Assert.Equal("Mild Steel", grid.Rows[0].Cells["Material"].Value);
                Assert.Equal("48 x 96", grid.Rows[0].Cells["Size"].Value);
                Assert.Equal(5, grid.Rows[0].Cells["Quantity"].Value);
                Assert.Equal("1004-01 (2), 1004-02 (3)", grid.Rows[0].Cells["Nests"].Value);
            },
            TestTimeout,
            "The materials test did not complete.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Duplicate_SavesACopyUnderTheConfirmedName_AndHighlightsIt(bool accept)
    {
        StaTestThread.Run(() =>
        {
            var source = SavedRecord("Cut job", out var file);
            source.Status = NestStatus.HasBeenCut;
            var repository = new FakeRepository(source) { NextNumber = 17 };
            repository.Files[source.Id] = file;
            using var form = new SavedNestsForm(repository, "http://nest-server:5000");
            form.Show();
            var nests = Field<DataGridView>(form, "nestGrid");
            PumpUntil(() => nests.Rows.Count == 1, "the nest page");
            nests.CurrentCell = nests.Rows[0].Cells[0];
            var shown = false;
            form.ShowDuplicateNameDialog = dialog =>
            {
                shown = true;
                var box = All<TextBox>(dialog).Single();
                Assert.Equal(NestNames.Format(DateTime.Now.Year, 17), box.Text);
                Assert.Equal("Duplicate Nest", dialog.Text);
                box.Text = "Second run";
                return accept ? DialogResult.OK : DialogResult.Cancel;
            };

            var item = nests.ContextMenuStrip!.Items.Cast<ToolStripItem>().Single(i => i.Text == "Duplicate...");
            Assert.True(item.Enabled);
            item.PerformClick();
            PumpUntil(() => shown && form.Enabled, "the copy");

            Assert.Equal(DialogResult.None, form.DialogResult);
            Assert.Equal(file, repository.Files[source.Id]);
            Assert.Equal((NestStatus.HasBeenCut, "Cut job"), (source.Status, source.Name));
            var summary = Field<Label>(form, "summaryLabel").Text;
            if (!accept)
            {
                Assert.Empty(repository.Uploads);
                Assert.Equal("Showing 1-1 of 1 nests", summary);
                return;
            }

            var copy = Assert.Single(repository.Uploads);
            Assert.Equal(("Second run", NestStatus.Quote), (copy.Name, copy.Status));
            Assert.Equal("Duplicated Cut job as Second run.", summary);
            Assert.Equal(2, nests.Rows.Count);
            Assert.Equal(copy.Id, Assert.Single(nests.SelectedRows.Cast<DataGridViewRow>()).Cells["Id"].Value);
        }, TestTimeout, "The duplicate did not complete.");
    }

    [Fact]
    public void Duplicate_WithoutAServerNumber_SuggestsTheOldName_AndReportsARefusedSave()
    {
        StaTestThread.Run(() =>
        {
            var source = SavedRecord("Job", out var file);
            var repository = new FakeRepository(source) { RefuseUpload = true };
            repository.Files[source.Id] = file;
            using var form = new SavedNestsForm(repository, "http://nest-server:5000");
            form.Show();
            var nests = Field<DataGridView>(form, "nestGrid");
            PumpUntil(() => nests.Rows.Count == 1, "the nest page");
            nests.CurrentCell = nests.Rows[0].Cells[0];
            var suggested = "";
            form.ShowDuplicateNameDialog = dialog =>
            {
                suggested = dialog.NestName;
                return DialogResult.OK;
            };

            var operation = form.DuplicateSelectedAsync();
            // The window waits for the copy: no second command and no closing meanwhile.
            Assert.False(form.Enabled);
            Assert.True(form.DuplicateSelectedAsync().IsCompletedSuccessfully);
            form.Close();
            Assert.False(form.IsDisposed);
            PumpUntil(() => operation.IsCompleted, "the refused copy");

            Assert.Null(operation.Exception);
            Assert.Equal("Job - Copy", suggested);
            Assert.True(form.Enabled);
            Assert.Contains("Nothing was saved", Field<Label>(form, "summaryLabel").Text);
            Assert.True(Field<ToolStripMenuItem>(form, "duplicateMenuItem").Enabled);
        }, TestTimeout, "The refused duplicate did not complete.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Duplicate_TheListDoesNotShow_LeavesNothingForEnterToOpen(bool listFails)
    {
        StaTestThread.Run(() =>
        {
            var source = SavedRecord("Job", out var file);
            var repository = new FakeRepository(source)
            {
                HideUploads = true,
                FailQueriesAfterUpload = listFails,
            };
            repository.Files[source.Id] = file;
            using var form = new SavedNestsForm(repository, "http://nest-server:5000");
            form.Show();
            var nests = Field<DataGridView>(form, "nestGrid");
            PumpUntil(() => nests.Rows.Count == 1, "the nest page");
            nests.CurrentCell = nests.Rows[0].Cells[0];
            form.ShowDuplicateNameDialog = _ => DialogResult.OK;

            var operation = form.DuplicateSelectedAsync();
            PumpUntil(() => operation.IsCompleted, "the copy");

            Assert.Null(operation.Exception);
            Assert.Single(repository.Uploads);
            Application.DoEvents();
            Assert.Empty(nests.SelectedRows);
            ProcessKey(form, Keys.Enter);
            Assert.Equal((DialogResult.None, Guid.Empty), (form.DialogResult, form.SelectedId));
            var summary = Field<Label>(form, "summaryLabel").Text;
            Assert.StartsWith("Duplicated Job as Job - Copy.", summary);
            Assert.Contains(listFails ? "Could not load nests" : "does not show it", summary);
        }, TestTimeout, "The unlisted duplicate did not complete.");
    }

    private static NestRecord SavedRecord(string name, out byte[] file)
    {
        var record = Record(name);
        record.Revision = 1;
        record.DateCreated = new DateTime(2026, 1, 1);
        file = NestFile((Quantity: 2, Parts: 3));
        record.FileSize = file.Length;
        return record;
    }

    private static NestRecord Record(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, SavedAt = DateTime.Now };

    private static byte[] NestFile(params (int Quantity, int Parts)[] plates)
    {
        var nest = new Nest("Job") { Units = Units.Inches };
        var program = new OpenNest.CNC.Program();
        program.Codes.Add(new RapidMove(new Vector(0, 0)));
        program.Codes.Add(new LinearMove(new Vector(10, 0)));
        program.Codes.Add(new LinearMove(new Vector(10, 10)));
        program.Codes.Add(new LinearMove(new Vector(0, 10)));
        program.Codes.Add(new LinearMove(new Vector(0, 0)));
        var drawing = new Drawing("Square", program);
        drawing.Quantity.Required = 10;
        nest.Drawings.Add(drawing);

        foreach (var (quantity, parts) in plates)
        {
            var plate = nest.CreatePlate();
            plate.Size = new OpenNest.Geometry.Size(48, 96);
            plate.Quantity = quantity;
            for (var i = 0; i < parts; i++)
                plate.Parts.Add(new Part(drawing, new Vector(i * 12, 0)));
        }

        using var stream = new MemoryStream();
        new NestWriter(nest).Write(stream);
        return stream.ToArray();
    }

    private static bool ProcessKey(Form form, Keys key)
    {
        var method = form.GetType().GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (bool)method.Invoke(form, new object[] { new Message(), key })!;
    }

    /// <summary>Serves one page of the given records and archives by id.</summary>
    private sealed class FakeRepository : INestRepository
    {
        private readonly List<NestRecord> _records;

        public FakeRepository(params NestRecord[] records) => _records = records.ToList();

        public TaskCompletionSource<bool>? ReadGate { get; set; }
        public TaskCompletionSource<bool>? SaveGate { get; set; }
        public bool Conflict { get; set; }
        public int UpdateAttempts { get; private set; }
        public int ExpectedRevision { get; private set; }
        public Dictionary<Guid, byte[]> Files { get; } = new();
        public Dictionary<(Guid Id, int Revision), byte[]> RevisionFiles { get; } = new();
        public Dictionary<Guid, NestRecord[]> Revisions { get; } = new();

        public Task<byte[]?> GetRevisionFileAsync(Guid id, int revisionNumber, CancellationToken cancellationToken = default) =>
            RevisionFiles.TryGetValue((id, revisionNumber), out var file)
                ? Task.FromResult<byte[]?>(file)
                : GetFileAsync(id, cancellationToken);

        public Task<NestRevisionPage> GetRevisionsAsync(Guid id, int offset = 0, int limit = 100, CancellationToken cancellationToken = default) =>
            Task.FromResult(Revisions.TryGetValue(id, out var items)
                ? new NestRevisionPage { Items = items, Total = items.Length, Offset = offset, Limit = limit }
                : new NestRevisionPage());

        public async Task<NestRecord> UpdateFileAsync(Guid id, byte[] bytes, NestRecord metadata, int expectedRevision,
            CancellationToken cancellationToken = default)
        {
            UpdateAttempts++;
            ExpectedRevision = expectedRevision;
            if (SaveGate != null) await SaveGate.Task;
            if (Conflict) throw new IOException("409: changed on another PC");
            var current = _records.Single(r => r.Id == id);
            Assert.Equal(current.Revision, expectedRevision);
            current.Revision++;
            current.Name = metadata.Name;
            current.Customer = metadata.Customer;
            current.JobNumber = metadata.JobNumber;
            current.Comments = metadata.Comments;
            current.Material = metadata.Material;
            current.Thickness = metadata.Thickness;
            current.Status = metadata.Status;
            current.MadeBy = metadata.MadeBy;
            current.DateModified = metadata.DateModified;
            current.DateCreated = metadata.DateCreated;
            current.FileSize = bytes.Length;
            Files[id] = bytes;
            return current;
        }

        public List<NestQuery> Queries { get; } = new();

        public Task<NestPage> QueryAsync(NestQuery query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            if (FailQueriesAfterUpload && Uploads.Count > 0)
                throw new IOException("offline");
            return Task.FromResult(new NestPage
            {
                Items = _records.ToArray(),
                Total = _records.Count,
                Offset = query.Offset,
                Limit = query.Limit,
                PartMatches = query.NormalizedPart.Length == 0 ? null : _records.Select(record => new NestPartMatch
                {
                    NestId = record.Id,
                    Parts = [new NestPartCount { Name = query.NormalizedPart, Required = 5, Nested = 3 }],
                }).ToArray(),
            });
        }

        public Task<byte[]?> GetFileAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Files.TryGetValue(id, out var file) ? file : null);

        public Task<IReadOnlyList<NestRecord>> ListAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task<NestRecord?> GetMetadataAsync(Guid id, CancellationToken cancellationToken = default)
        {
            if (ReadGate != null) await ReadGate.Task;
            return _records.SingleOrDefault(r => r.Id == id);
        }

        /// <summary>The number the server gives the next nest; 0 for a server that gives none.</summary>
        public int NextNumber { get; set; }
        public bool RefuseUpload { get; set; }

        /// <summary>Leaves uploads out of the list, as a search they do not match does.</summary>
        public bool HideUploads { get; set; }
        public bool FailQueriesAfterUpload { get; set; }
        public List<NestRecord> Uploads { get; } = new();

        public Task<int> AllocateNestNumberAsync(int year, CancellationToken cancellationToken = default) =>
            NextNumber > 0 ? Task.FromResult(NextNumber) : throw new NotSupportedException();

        public Task<NestRecord> UploadAsync(byte[] nestFile, NestRecord record, CancellationToken cancellationToken = default)
        {
            if (RefuseUpload)
                throw new IOException("507: the disk is full");
            record.Revision = 1;
            Uploads.Add(record);
            if (!HideUploads)
                _records.Add(record);
            Files[record.Id] = nestFile;
            return Task.FromResult(record);
        }

        public Task<NestRecord> UpdateFileAsync(
            Guid id, byte[] nestFile, NestRecord record, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<NestRecord> UpdateMetadataAsync(Guid id, NestRecord record, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
