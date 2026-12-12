using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Math;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

[Collection("Fill operation lifetime")]
public class PlateExportTests
{
    [Fact]
    public void CancelWritesNothingAndNotifiesNothing() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        var path = files.PathFor("cancel.txt");
        form.DialogResults.Enqueue(null);

        Assert.False(form.Export());

        Assert.Single(form.DialogRequests);
        Assert.Empty(form.WriteRequests);
        Assert.Empty(form.Failures);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(files.DirectoryPath));
    });

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    public void CoordinatesPreserveFormatAndReleaseFile(string cultureName) => RunSta(() =>
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            using var files = new ExportFiles();
            using var form = ShowJob();
            var path = files.PathFor("coordinates.txt");
            var expected = ExpectedLines(form.PlateView.Plate);
            form.DialogResults.Enqueue((path, 9));

            Assert.True(form.Export());

            Assert.True(File.Exists(path));
            Assert.Equal(expected, File.ReadAllLines(path));
            Assert.Empty(form.Failures);
            AssertFileReleased(path);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    });

    [Fact]
    public void JpegRendersShownPlateAndReleasesFile() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        var path = files.PathFor("plate.jpg");
        Assert.True(form.Visible);
        Assert.True(form.PlateView.IsHandleCreated);
        Assert.True(form.PlateView.Width > 0);
        Assert.True(form.PlateView.Height > 0);
        form.DialogResults.Enqueue((path, 8));

        Assert.True(form.Export());

        var bytes = File.ReadAllBytes(path);
        Assert.True(bytes.Length > 2);
        Assert.Equal(0xff, bytes[0]);
        Assert.Equal(0xd8, bytes[1]);
        using (var image = new Bitmap(path))
        {
            Assert.Equal(System.Drawing.Imaging.ImageFormat.Jpeg.Guid, image.RawFormat.Guid);
            Assert.Equal(form.PlateView.Width, image.Width);
            Assert.Equal(form.PlateView.Height, image.Height);
        }
        Assert.Empty(form.Failures);
        AssertFileReleased(path);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9)]
    public void MissingParentDirectoryReportsOneFailure(int filterIndex) => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        var path = files.PathFor(Path.Combine("missing", "plate"));
        form.DialogResults.Enqueue((path, filterIndex));

        Assert.False(form.Export());

        var failure = Assert.Single(form.Failures);
        Assert.Equal(path, failure.Destination);
        Assert.False(string.IsNullOrWhiteSpace(failure.Error.Message));
        Assert.Single(form.WriteRequests);
        Assert.False(File.Exists(path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(9)]
    public void FailureAfterPartialWriteIsNotSuccess(int filterIndex) => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        var path = files.PathFor("partial-export");
        var error = new IOException("Injected failure after partial write.");
        form.WriteAction = (_, destination, _) =>
        {
            File.WriteAllText(destination, "partial");
            throw error;
        };
        form.DialogResults.Enqueue((path, filterIndex));

        Assert.False(form.Export());

        var failure = Assert.Single(form.Failures);
        Assert.Equal(path, failure.Destination);
        Assert.Same(error, failure.Error);
        Assert.Equal("partial", File.ReadAllText(path));
        AssertFileReleased(path);
    });

    [Fact]
    public void FlushFailureDuringWriterDisposalIsNotSuccess() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        var path = files.PathFor("flush-failure.txt");
        FlushFailureStream? stream = null;
        var writeBodyCompleted = false;
        form.WriteAction = (_, destination, _) =>
        {
            using (stream = new FlushFailureStream(destination))
            using (var writer = new StreamWriter(stream))
            {
                writer.WriteLine("partial");
                writeBodyCompleted = true;
                Assert.False(stream.FlushAttempted);
            }
        };
        form.DialogResults.Enqueue((path, 9));

        Assert.False(form.Export());

        Assert.True(writeBodyCompleted);
        Assert.NotNull(stream);
        Assert.True(stream.FlushAttempted);
        Assert.True(stream.Disposed);
        var failure = Assert.Single(form.Failures);
        Assert.Equal(path, failure.Destination);
        Assert.IsType<IOException>(failure.Error);
        Assert.Equal("Injected flush failure during disposal.", failure.Error.Message);
        Assert.Equal("partial" + Environment.NewLine, File.ReadAllText(path));
        AssertFileReleased(path);
    });

    [Fact]
    public void UnsupportedFilterReportsFailureWithoutCreatingFile() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        var path = files.PathFor("unsupported");

        Assert.False(form.TryExportPlate(form.PlateView.Plate, path, 99));

        var failure = Assert.Single(form.Failures);
        Assert.Equal(path, failure.Destination);
        var error = Assert.IsType<ArgumentException>(failure.Error);
        Assert.Equal("filterIndex", error.ParamName);
        Assert.False(File.Exists(path));
        Assert.Empty(form.DialogRequests);
    });

    [Fact]
    public void CoordinateExportLeavesDocumentAndJobStateUntouched() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        form.PlateManager.LoadAt(1);
        var nest = form.Nest;
        var savedPath = files.PathFor("saved-job.nest");
        form.Document.SaveAs(savedPath);
        form.Document.BindRemote(Guid.NewGuid(), "https://nest-storage.example.test");
        var remoteSession = (NestSaveSession)typeof(Document)
            .GetField("remoteSession", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(form.Document)!;
        var remoteId = form.Document.RemoteId;
        var serverUrl = remoteSession.ServerUrl;
        var lastSaveDate = form.Document.LastSaveDate;
        var lastModified = nest.DateLastModified;
        var name = nest.Name;
        var title = form.Text;
        var savedBytes = File.ReadAllBytes(savedPath);
        var plates = nest.Plates.ToArray();
        var plateQuantities = plates.Select(plate => plate.Quantity).ToArray();
        var drawings = nest.Drawings.ToArray();
        var drawingQuantities = drawings.Select(drawing => drawing.Quantity).ToArray();
        var parts = plates.SelectMany(plate => plate.Parts).ToArray();
        var poses = parts.Select(part => (part.Location.X, part.Location.Y, part.Rotation)).ToArray();
        var partCounts = plates.Select(plate => plate.Parts.Count).ToArray();
        var layoutDirty = form.PlateView.Parts.Select(part => part.IsDirty).ToArray();
        var plateChanged = 0;
        form.PlateChanged += (_, _) => plateChanged++;
        var path = files.PathFor("read-only-export.txt");
        form.DialogResults.Enqueue((path, 9));

        Assert.True(form.Export());

        Assert.Equal(ExpectedLines(plates[1]), File.ReadAllLines(path));
        Assert.Equal(savedPath, form.Document.LastSavePath);
        Assert.True(form.Document.HasSavePath);
        Assert.Equal(savedBytes, File.ReadAllBytes(savedPath));
        Assert.Equal(remoteId, form.Document.RemoteId);
        Assert.Equal(serverUrl, remoteSession.ServerUrl);
        Assert.Equal(lastSaveDate, form.Document.LastSaveDate);
        Assert.Equal(lastModified, nest.DateLastModified);
        Assert.Equal(name, nest.Name);
        Assert.Equal(title, form.Text);
        Assert.Equal(1, form.PlateManager.CurrentIndex);
        Assert.Equal(plates, nest.Plates.ToArray());
        Assert.Equal(plateQuantities, nest.Plates.Select(plate => plate.Quantity).ToArray());
        // Drawing.Equals compares names, so reference identity is asserted explicitly.
        Assert.Equal(drawings, nest.Drawings.ToArray());
        foreach (var (expected, actual) in drawings.Zip(nest.Drawings))
            Assert.Same(expected, actual);
        Assert.Equal(drawingQuantities, nest.Drawings.Select(drawing => drawing.Quantity).ToArray());
        Assert.Equal(partCounts, nest.Plates.Select(plate => plate.Parts.Count).ToArray());
        Assert.Equal(parts, nest.Plates.SelectMany(plate => plate.Parts).ToArray());
        Assert.Equal(poses, parts.Select(part => (part.Location.X, part.Location.Y, part.Rotation)).ToArray());
        Assert.Equal(layoutDirty, form.PlateView.Parts.Select(part => part.IsDirty).ToArray());
        Assert.Equal(0, plateChanged);
        Assert.Empty(form.Failures);
    });

    [Theory]
    [InlineData(1, ".dxf")]
    [InlineData(8, ".jpg")]
    [InlineData(9, ".txt")]
    public void ExportAllAsksOnceAndWritesEveryPlateWithParts(int filterIndex, string extension) => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        // EditNestForm adds an empty sentinel plate, which is not exported.
        var plates = form.Nest.Plates.Take(3).ToArray();
        Assert.Equal(4, form.Nest.Plates.Count);
        form.PlateManager.LoadAt(1);
        var shownWhenWritten = new List<Plate>();
        form.Written = () => shownWhenWritten.Add(form.PlateView.Plate);

        var summary = form.ExportAllTo(files.DirectoryPath, filterIndex);

        Assert.Equal($"Exported all 3 plates to {files.DirectoryPath}", summary);
        Assert.Empty(form.DialogRequests);
        Assert.Equal(plates, form.WriteRequests.Select(request => request.Plate).ToArray());
        Assert.All(form.WriteRequests, request => Assert.Equal(filterIndex, request.FilterIndex));
        Assert.Equal(new[] { 1, 2, 3 }.Select(n => files.PathFor($"renamed-P{n}{extension}")),
            Directory.GetFiles(files.DirectoryPath).Order());
        // An image is of the shown plate; the plate that was shown comes back after.
        if (extension == ".jpg")
            Assert.Equal(plates, shownWhenWritten);
        Assert.Equal(1, form.PlateManager.CurrentIndex);
        Assert.Empty(form.Failures);
    });

    [Fact]
    public void ExportAllKeepsExistingFilesWhenReplacingIsDeclined() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        File.WriteAllText(files.PathFor("renamed-P2.txt"), "keep");
        form.ReplaceFiles = false;

        Assert.Null(form.ExportAllTo(files.DirectoryPath, 9));

        Assert.Contains("renamed-P2.txt", Assert.Single(form.Questions));
        Assert.Empty(form.WriteRequests);
        Assert.Equal("keep", File.ReadAllText(files.PathFor("renamed-P2.txt")));
    });

    [Fact]
    public void ExportAllStopsAtFirstWriteFailureAndSaysWhichPlate() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        form.WriteAction = (_, destination, _) =>
        {
            if (destination.Contains("-P2"))
                throw new IOException("Injected failure.");
        };

        var summary = form.ExportAllTo(files.DirectoryPath, 9);

        Assert.Equal($"Exported 1 of 3 plates to {files.DirectoryPath}", summary);
        Assert.Equal(2, form.WriteRequests.Count);
        var message = Assert.Single(form.AllFailures);
        Assert.Contains("plate 2", message);
        Assert.Contains("Injected failure.", message);
        Assert.Contains("1 of 3 plates were exported", message);
    });

    [Fact]
    public void ExportAllClosedPartWayStopsAfterThePlateBeingWritten() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();
        form.Written = () => form.AllDialog!.Close();

        var summary = form.ExportAllTo(files.DirectoryPath, 9);

        Assert.Equal($"Exported 1 of 3 plates to {files.DirectoryPath}", summary);
        Assert.Single(form.WriteRequests);
        Assert.Empty(form.AllFailures);
    });

    [Fact]
    public void ExportAllNeedsAFolderThatExists() => RunSta(() =>
    {
        using var files = new ExportFiles();
        using var form = ShowJob();

        Assert.Null(form.ExportAllTo(files.PathFor("missing"), 9));

        Assert.Empty(form.WriteRequests);
    });

    [Fact]
    public void ViewInCadWritesDxfAndOpensItThroughTheShell() => RunSta(() =>
    {
        using var form = ShowJob();
        form.PlateManager.LoadAt(1);

        form.OpenCurrentPlate();

        var path = Assert.Single(form.Launches);
        try
        {
            Assert.Equal(Path.Combine(Path.GetTempPath(), "export job-P2.dxf"), path);
            Assert.Same(form.Nest.Plates[1], Assert.Single(form.WriteRequests).Plate);
            Assert.True(new FileInfo(path).Length > 0);
            Assert.Empty(form.Failures);
            Assert.True(EditNestForm.ExternalCadStartInfo(path).UseShellExecute);
        }
        finally
        {
            File.Delete(path);
        }
    });

    [Fact]
    public void ViewInCadReportsLaunchFailureInsteadOfThrowing() => RunSta(() =>
    {
        using var form = ShowJob();
        var error = new System.ComponentModel.Win32Exception("No application is associated with .dxf.");
        form.LaunchAction = _ => throw error;

        form.OpenCurrentPlate();

        var failure = Assert.Single(form.Failures);
        File.Delete(failure.Destination);
        Assert.Same(error, failure.Error);
    });

    [Theory]
    [InlineData("job 1", 3, "job 1-P3.dxf")]
    [InlineData("A/B:C*?", 1, "A_B_C__-P1.dxf")]
    [InlineData("  ", 2, "Nest-P2.dxf")]
    public void ViewInCadFileNameIsAlwaysUsable(string nestName, int plateNumber, string expected) =>
        Assert.Equal(expected, EditNestForm.ExternalCadFileName(nestName, plateNumber));

    private static TestEditNestForm ShowJob()
    {
        var form = new TestEditNestForm(CreateJob());
        try
        {
            form.PlateView.SetOverlapAutoCheck(null);
            form.Show();
        }
        catch
        {
            form.Dispose();
            throw;
        }

        return form;
    }

    private static Nest CreateJob()
    {
        var nest = new Nest("export job") { Units = Units.Inches };
        var drawing = new Drawing("rect", TestPrograms.Rectangle(4, 2));
        drawing.Source.Path = @"C:\drawings\rect.dxf";
        drawing.Source.Offset = new Vector(1.234567891, -0.987654321);
        drawing.Quantity.Required = 12;
        nest.Drawings.Add(drawing);
        var spare = new Drawing("spare", TestPrograms.Rectangle(4, 2));
        spare.Source.Path = @"C:\drawings\spare.dxf";
        spare.Source.Offset = new Vector(-0.25, 0.5);
        spare.Quantity.Required = 5;
        nest.Drawings.Add(spare);
        for (var i = 0; i < 3; i++)
        {
            var plate = new Plate(24, 48) { Quantity = i + 1 };
            var part = new Part(drawing, new Vector(6.123456789 + i, 8.987654321 + i));
            part.Rotate(Angle.ToRadians(15.25 + i * 30));
            plate.Parts.Add(part);
            plate.Parts.Add(new Part(spare, new Vector(14.5 + i, 16.25 + i)));
            nest.Plates.Add(plate);
        }
        return nest;
    }

    private static string[] ExpectedLines(Plate plate) => plate.Parts.Select(part =>
    {
        var pt = part.BaseDrawing.Source.Offset.Rotate(part.Rotation);
        return string.Format("{0}|{1},{2}|{3}", part.BaseDrawing.Source.Path,
            System.Math.Round(part.Location.X - pt.X, 8),
            System.Math.Round(part.Location.Y - pt.Y, 8),
            Angle.ToDegrees(part.Rotation));
    }).ToArray();

    private static void AssertFileReleased(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(stream.CanRead);
    }

    private sealed class TestEditNestForm(Nest nest) : EditNestForm(nest)
    {
        public Queue<(string Destination, int FilterIndex)?> DialogResults { get; } = [];
        public List<string> DialogRequests { get; } = [];
        public List<(Plate Plate, string Destination, int FilterIndex)> WriteRequests { get; } = [];
        public List<(string Destination, Exception Error)> Failures { get; } = [];
        public System.Action<Plate, string, int>? WriteAction { get; set; }

        internal override (string Destination, int FilterIndex)? ShowPlateExportDialog(string suggestedFileName)
        {
            DialogRequests.Add(suggestedFileName);
            return DialogResults.Dequeue();
        }

        internal override void WritePlateExport(Plate plate, string destination, int filterIndex)
        {
            WriteRequests.Add((plate, destination, filterIndex));
            if (WriteAction != null)
                WriteAction(plate, destination, filterIndex);
            else
                base.WritePlateExport(plate, destination, filterIndex);
            Written?.Invoke();
        }

        public System.Action? Written { get; set; }
        public bool ReplaceFiles { get; set; } = true;
        public List<string> Questions { get; } = [];
        public List<string> AllFailures { get; } = [];
        public ExportPlatesForm? AllDialog { get; private set; }
        private (string Folder, int FilterIndex) allOptions;

        public string? ExportAllTo(string folder, int filterIndex)
        {
            allOptions = (folder, filterIndex);
            return ExportAll();
        }

        internal override void ShowExportPlatesDialog(ExportPlatesForm dialog)
        {
            AllDialog = dialog;
            dialog.Confirm = question => { Questions.Add(question); return ReplaceFiles; };
            dialog.ShowFailure = AllFailures.Add;
            dialog.Show();
            All<TextBox>(dialog).Single(c => c.Name == "nameBox").Text = "renamed";
            All<TextBox>(dialog).Single(c => c.Name == "folderBox").Text = allOptions.Folder;
            All<ComboBox>(dialog).Single().SelectedIndex = allOptions.FilterIndex - 1;
            var export = dialog.ExportAsync();
            PumpUntil(() => export.IsCompleted, "the export to finish");
            export.GetAwaiter().GetResult();
        }

        internal override void ReportPlateExportFailure(string destination, Exception error) =>
            Failures.Add((destination, error));

        public List<string> Launches { get; } = [];
        public System.Action<string>? LaunchAction { get; set; }

        internal override void LaunchExternalCad(string path)
        {
            Launches.Add(path);
            LaunchAction?.Invoke(path);
        }

        internal override void ReportExternalCadFailure(string path, Exception error) =>
            Failures.Add((path, error));
    }

    private sealed class FlushFailureStream(string path) : FileStream(path, FileMode.Create)
    {
        public bool FlushAttempted { get; private set; }
        public bool Disposed { get; private set; }

        public override void Flush()
        {
            FlushAttempted = true;
            base.Flush();
            throw new IOException("Injected flush failure during disposal.");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Disposed = true;
        }
    }

    private sealed class ExportFiles : IDisposable
    {
        public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), $"opennest-plate-export-{Guid.NewGuid():N}");

        public ExportFiles() => Directory.CreateDirectory(DirectoryPath);

        public string PathFor(string name) => Path.Combine(DirectoryPath, name);

        public void Dispose() => Directory.Delete(DirectoryPath, true);
    }

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(90), "The STA test did not complete.");
}
