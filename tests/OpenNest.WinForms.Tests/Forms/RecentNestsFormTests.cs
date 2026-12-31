using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.TestReflection;

namespace OpenNest.WinForms.Tests.Forms;

// Drives MainForm, so it must not overlap the fill-lifetime tests.
[Collection("Fill operation lifetime")]
public sealed class RecentNestsFormTests : IDisposable
{
    private const string Server = "http://nests.example:8090";

    private readonly string directory = Path.Combine(
        Path.GetTempPath(), "OpenNest.WinForms.Tests", Guid.NewGuid().ToString("N"));
    private readonly RecentNests recent;

    public RecentNestsFormTests()
    {
        Directory.CreateDirectory(directory);
        recent = new RecentNests(Path.Combine(directory, "recent"));
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Fact]
    public void ListsTheNestsThatOpenHereLatestFirstAndOpensTheSelectedOne() => RunSta(() =>
    {
        recent.Add(FileNest("older", minutesAgo: 2), NestPicture.Render(UndoTestEnv.BuildNest()));
        recent.Add(FileNest("newer", minutesAgo: 1), [1, 2, 3]); // Not a picture.
        recent.Add(RecentNest.ForServer(Guid.NewGuid(), Server, "on the server", DateTime.UtcNow), null);

        using var form = new RecentNestsForm(recent, new NestStorageSettings());
        FormTesting.Show(form);
        var list = List(form);

        Assert.Equal(new[] { "newer", "older" }, list.Items.Cast<ListViewItem>().Select(item => item.Text));
        Assert.True(list.Items[0].Selected);

        list.Items[1].Selected = true;
        form.AcceptButton!.PerformClick();

        Assert.Equal(DialogResult.OK, form.DialogResult);
        Assert.Equal("older", form.ChosenNest.Name);
    });

    [Fact]
    public void RemoveSelectsTheNextNestAndTheLastOneLeavesTheEmptyText() => RunSta(() =>
    {
        recent.Add(FileNest("older", minutesAgo: 2), null);
        recent.Add(FileNest("newer", minutesAgo: 1), null);
        using var form = new RecentNestsForm(recent, new NestStorageSettings());
        FormTesting.Show(form);

        form.RemoveSelected();

        Assert.Equal("older", Assert.Single(recent.List()).Name);
        Assert.Equal("older", Assert.Single(List(form).SelectedItems.Cast<ListViewItem>()).Text);

        form.RemoveSelected();

        Assert.Empty(recent.List());
        Assert.False(List(form).Visible);
        Assert.True(form.Controls["emptyLabel"]!.Visible);
        form.AcceptButton!.PerformClick();
        Assert.Null(form.ChosenNest);
    });

    [Fact]
    public void TheSelectedNestsPictureIsNotCoveredByTheHighlight() => RunSta(() =>
    {
        recent.Add(FileNest("red", minutesAgo: 0), SolidPicture(Color.Red));
        using var form = new RecentNestsForm(recent, new NestStorageSettings());
        FormTesting.Show(form);
        Application.DoEvents();
        var list = List(form);
        Assert.True(list.Items[0].Selected);

        using var shot = new Bitmap(list.Width, list.Height);
        list.DrawToBitmap(shot, new Rectangle(Point.Empty, list.Size));

        var icon = list.Items[0].GetBounds(ItemBoundsPortion.Icon);
        var middle = new Point(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
        var colors = from x in Enumerable.Range(middle.X - 10, 20)
                     from y in Enumerable.Range(middle.Y - 10, 20)
                     select shot.GetPixel(x, y).ToArgb();
        Assert.Equal(Color.Red.ToArgb(), Assert.Single(colors.Distinct()));
    });

    [Fact]
    public void ThePictureShowsTheFirstPlateWithPartsAndLeavesTheNestAlone() => RunSta(() =>
    {
        var nest = UndoTestEnv.BuildNest();
        nest.Plates.Insert(0, new Plate(100, 100));
        var before = UndoTestEnv.Describe(nest);
        var nested = nest.Drawings.First().Quantity.Nested;

        var withParts = NestPicture.Render(nest);

        Assert.Equal(before, UndoTestEnv.Describe(nest));
        Assert.Equal(nested, nest.Drawings.First().Quantity.Nested);
        using var picture = new Bitmap(new MemoryStream(withParts));
        Assert.Equal(NestPicture.PixelSize, picture.Size);
        var empty = new Nest("empty");
        empty.Plates.Add(new Plate(100, 100));
        Assert.NotEqual(NestPicture.Render(empty), withParts);
        Assert.Null(NestPicture.Render(new Nest("no plates")));
    });

    [Fact]
    public void RShowsRecentNestsExceptInAMenuOrWithAModifier() => RunSta(() =>
    {
        using var host = new Host();
        host.Show();

        Assert.True(PressKey(host, host, Keys.R));
        Assert.Equal(1, host.Shown);

        PressKey(host, host, Keys.Control | Keys.R);
        PressKey(host, host, Keys.Shift | Keys.R);
        PressKey(host, Field<MenuStrip>(typeof(MainForm), host, "menuStrip1"), Keys.R);
        Assert.Equal(1, host.Shown);
    });

    [Fact]
    public void ControlsThatTakeLettersKeepR() => RunSta(() =>
    {
        using var text = new TextBox();
        using var number = new System.Windows.Forms.NumericUpDown();
        using var choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        using var grid = new DataGridView();
        using var readOnlyGrid = new DataGridView { ReadOnly = true };
        using var view = new PlateView();

        Assert.All(new Control[] { text, number, choice, grid }, c => Assert.True(MainForm.TakesLetters(c)));
        Assert.All(new Control?[] { readOnlyGrid, view, null }, c => Assert.False(MainForm.TakesLetters(c!)));
    });

    [Fact]
    public void ASavedFileIsRememberedAndOpensAgainOrShowsItsTab() => RunSta(() =>
    {
        using var host = new Host();
        host.Show();
        var path = Path.Combine(directory, "N26-0001.nest");
        var editor = OpenEditor(host);
        editor.SaveAs(path);
        editor.PlateManager.LoadAt(0);
        Finish(host.SaveNestAsync(editor));

        var saved = Remembered(path);
        Assert.NotNull(saved);
        Assert.Equal("N26-0001", saved.Name);
        Assert.NotNull(Shared.ReadPicture(saved));

        Finish(host.OpenRecentAsync(saved));
        Assert.Same(editor, Assert.Single(host.MdiChildren));

        editor.CloseDiscardingChanges();
        Finish(host.OpenRecentAsync(saved));
        var reopened = Assert.IsType<EditNestForm>(Assert.Single(host.MdiChildren));
        Assert.NotSame(editor, reopened);
        Assert.True(saved.IsSameNest(reopened.RecentNest));
        Assert.True(Remembered(path)!.UsedAt > saved.UsedAt);
    });

    [Fact]
    public void AMissingFileIsTakenOffTheListOnlyWhenConfirmed() => RunSta(() =>
    {
        using var host = new Host();
        host.Show();
        var missing = FileNest("missing", minutesAgo: 0);
        Shared.Add(missing, null);

        Finish(host.OpenRecentAsync(missing));
        Assert.Equal(1, host.AskedAboutMissing);
        Assert.NotNull(Remembered(missing.FilePath));

        host.RemoveMissing = true;
        Finish(host.OpenRecentAsync(missing));
        Assert.Null(Remembered(missing.FilePath));
        Assert.Empty(host.MdiChildren);
    });

    [Fact]
    public void ANestOpenedFromTheServerIsRememberedByItsRecord() => RunSta(() =>
    {
        using var host = new Host();
        host.Show();
        var record = new NestRecord { Id = Guid.NewGuid(), Name = "undo", Revision = 3 };
        using var archive = new MemoryStream();
        new NestWriter(UndoTestEnv.BuildNest()).Write(archive);
        var reader = new NestReader(new MemoryStream(archive.ToArray()));

        UndoTestEnv.Invoke(host, "LoadServerNest",
            reader.Read(), reader, new NestCurrentSnapshot(record, archive.ToArray(), Server));

        var remembered = Shared.List().Single(nest => nest.ServerId == record.Id);
        Assert.Equal((Server, "undo"), (remembered.ServerUrl, remembered.Name));
        var tab = Assert.IsType<EditNestForm>(Assert.Single(host.MdiChildren));
        Assert.True(remembered.IsSameNest(tab.RecentNest));
    });

    // The list the main window uses, in the test process's own settings folder.
    private static RecentNests Shared => new(RecentNests.DefaultDirectory);

    private static RecentNest? Remembered(string path) =>
        Shared.List().SingleOrDefault(nest => nest.IsSameNest(RecentNest.ForFile(path, default)));

    private RecentNest FileNest(string name, int minutesAgo) =>
        RecentNest.ForFile(Path.Combine(directory, name + ".nest"), DateTime.UtcNow.AddMinutes(-minutesAgo));

    private static byte[] SolidPicture(Color color)
    {
        using var picture = new Bitmap(NestPicture.PixelSize.Width, NestPicture.PixelSize.Height);
        using (var graphics = Graphics.FromImage(picture))
            graphics.Clear(color);
        using var stream = new MemoryStream();
        picture.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        return stream.ToArray();
    }

    private static ListView List(RecentNestsForm form) => (ListView)form.Controls["nestList"]!;

    private static EditNestForm OpenEditor(MainForm host)
    {
        var editor = new EditNestForm(UndoTestEnv.BuildNest()) { MdiParent = host };
        editor.PlateView.SetOverlapAutoCheck(null);
        editor.Show();
        return editor;
    }

    private static bool PressKey(MainForm host, Control target, Keys key)
    {
        var message = Message.Create(target.Handle, 0x0100, (IntPtr)(int)(key & Keys.KeyCode), IntPtr.Zero);
        return (bool)typeof(MainForm).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(host, new object[] { message, key })!;
    }

    private static void Finish(Task task)
    {
        FormTesting.PumpUntil(() => task.IsCompleted, "the nest to open or save");
        task.GetAwaiter().GetResult();
    }

    private static void RunSta(Action body) =>
        StaTestThread.Run(body, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    private sealed class Host : MainForm
    {
        public new int Shown { get; private set; }

        public int AskedAboutMissing { get; private set; }

        public bool RemoveMissing { get; set; }

        internal override DialogResult ShowRecentNestsDialog(RecentNestsForm dialog)
        {
            Shown++;
            return DialogResult.Cancel;
        }

        internal override bool ConfirmRemoveMissing(RecentNest recent)
        {
            AskedAboutMissing++;
            return RemoveMissing;
        }

        // No startup migrations/automatic new document, and no settings save at close.
        protected override void OnLoad(EventArgs e) { }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { }
    }
}
