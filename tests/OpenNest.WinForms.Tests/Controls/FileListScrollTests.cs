using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;

namespace OpenNest.WinForms.Tests.Controls;

public class FileListScrollTests
{
    [Fact]
    public void NameWiderThanTheListScrollsSideways() => RunSta(() =>
    {
        using var form = new Form { ClientSize = new Size(260, 400) };
        var list = new FileListControl { Dock = DockStyle.Fill };
        form.Controls.Add(list);
        form.Show();

        list.AddItem(new FileListItem { Name = "1001 A01 PT01" });
        Assert.False(Bar<HScrollBar>(list).Visible);

        list.AddItem(new FileListItem { Name = "Acme 1001-88R - Left side panel with a long name" });
        Assert.True(Bar<HScrollBar>(list).Visible);
        Assert.False(Bar<VScrollBar>(list).Visible);

        list.RemoveAt(list.Items.ToList().FindIndex(item => item.Name.StartsWith("Acme")));
        Assert.False(Bar<HScrollBar>(list).Visible);
    });

    [Fact]
    public void TheSidewaysBarLeavesTheLastRowReachable() => RunSta(() =>
    {
        using var form = new Form { ClientSize = new Size(260, 200) };
        var list = new FileListControl { Dock = DockStyle.Fill };
        form.Controls.Add(list);
        form.Show();

        // Four 48 px rows fit 200 px, but not once the sideways bar takes its height.
        for (var i = 0; i < 3; i++)
            list.AddItem(new FileListItem { Name = $"Part {i}" });
        list.AddItem(new FileListItem { Name = "Acme 1001-88R - Left side panel with a long name" });

        Assert.True(Bar<HScrollBar>(list).Visible);
        Assert.True(Bar<VScrollBar>(list).Visible);
    });

    private static T Bar<T>(FileListControl list)
        where T : ScrollBar => list.Controls.OfType<T>().Single();

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromMinutes(1), "The STA test did not complete.");
}
