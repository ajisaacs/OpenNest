using System.Windows.Forms;
using ClosedXML.Excel;
using OpenNest.Data;
using OpenNest.Desktop.Packaging;
using OpenNest.Forms;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

public sealed class PastPackagesFormTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"opennest-past-packages-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    // File mode, so every search completes at once.
    private ExportedPackageLog Log()
    {
        var files = new ExportedPackageFiles(Path.Combine(folder, "kept"));
        foreach (var (name, day, original) in new[] { ("RFQ1211", 11, "1001 A01 PT"), ("RFQ1212", 12, "1001 A09 PT") })
            files.Save(new ExportedPackage
            {
                Id = Guid.NewGuid(),
                Name = name,
                ExportedAt = new DateTimeOffset(2026, 12, day, 12, 0, 0, TimeSpan.Zero),
                Parts = Enumerable.Range(1, 2).Select(i => new ExportedPackagePart
                {
                    Name = $"{name}-0{i}",
                    OriginalName = $"{original}0{i}",
                    Customer = "Acme",
                    Quantity = i,
                }).ToList(),
            }, null);
        return new ExportedPackageLog(() => new NestStorageSettings(), files, "");
    }

    private static T Find<T>(Control form, string name) where T : Control => All<T>(form).Single(c => c.Name == name);

    private static List<string> Column(ListView list, int index) =>
        list.Items.Cast<ListViewItem>().Select(i => i.SubItems[index].Text).ToList();

    [Fact]
    public void ListsTheNewestFirst_AndASearchMarksTheParts() => RunSta(() =>
    {
        using var form = new PastPackagesForm(Log());
        form.Show();
        Application.DoEvents(); // Shown is posted.
        var packages = Find<ListView>(form, "packagesListView");
        var parts = Find<ListView>(form, "partsListView");

        Assert.Equal(["RFQ1212", "RFQ1211"], Column(packages, 1));
        Assert.Equal(["1001 A09 PT01", "1001 A09 PT02"], Column(parts, 1));
        Assert.Equal("2 packages", Find<Label>(form, "statusLabel").Text);

        Find<TextBox>(form, "findBox").Text = "rfq1211-02";
        form.RefreshPackages();
        Assert.Equal(["RFQ1211"], Column(packages, 1));
        Assert.Equal([false, true], parts.Items.Cast<ListViewItem>().Select(i => i.Font.Bold));

        Find<TextBox>(form, "findBox").Text = "missing";
        form.RefreshPackages();
        Assert.Empty(parts.Items);
        Assert.False(Find<Button>(form, "saveButton").Enabled);
        Assert.Equal("Nothing found.", Find<Label>(form, "statusLabel").Text);
    });

    [Fact]
    public void SavesTheNameListAgain() => RunSta(() =>
    {
        using var form = new PastPackagesForm(Log());
        form.Show();
        Application.DoEvents(); // Shown is posted.
        string? suggested = null;
        var path = Path.Combine(folder, "again.xlsx");
        form.ChooseFile = name => { suggested = name; return path; };

        Find<Button>(form, "saveButton").PerformClick();

        Assert.Equal("RFQ1212 Original Names - INTERNAL.xlsx", suggested);
        using var book = new XLWorkbook(path);
        var sheet = book.Worksheet(1);
        Assert.Equal(("RFQ1212-01", "1001 A09 PT01"), (sheet.Cell(2, 1).GetString(), sheet.Cell(2, 2).GetString()));
    });

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(90), "The STA test did not complete.");
}
