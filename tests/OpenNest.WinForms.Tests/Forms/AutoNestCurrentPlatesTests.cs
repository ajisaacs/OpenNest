using System.Diagnostics;
using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.Controls;
using OpenNest.Engine;
using OpenNest.Engine.Jobs;
using OpenNest.Forms;
using OpenNest.Forms.Commands;
using OpenNest.Geometry;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>Auto Nest on a plate that already holds parts, from the progress window to the plate.</summary>
public class AutoNestCurrentPlatesTests
{
    private static Program Rectangle(double x, double y)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(x, 0);
        program.LineTo(x, y);
        program.LineTo(0, y);
        program.LineTo(0, 0);
        return program;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFinishedSearchOffersAlternativesAndKeepsOnlyThePick(bool use) => StaTestThread.Run(() =>
    {
        var nest = new Nest();
        var plate = nest.CreatePlate();
        plate.Size = new Size(30, 40);
        plate.PartSpacing = 0;
        plate.EdgeSpacing = new Spacing();
        var placed = new Drawing("placed", Rectangle(10, 10));
        plate.Parts.Add(new Part(placed, new Vector(0, 0)));
        var items = new List<NestItem>();
        foreach (var (name, x, y, quantity) in new[] { ("a", 9, 11, 5), ("b", 9, 8, 4), ("c", 4, 13, 1) })
        {
            var drawing = new Drawing(name, Rectangle(x, y));
            nest.Drawings.Add(drawing);
            items.Add(new NestItem { Drawing = drawing, Quantity = quantity, Priority = 10 });
        }
        nest.Drawings.Add(placed);

        using var editor = new EditNestForm(nest);
        editor.Show();
        using var cts = new CancellationTokenSource();
        var command = new AutoNestCommand(editor, editor, items, null!, "Lattice", 0, 0)
        {
            PlateSource = NestPlateSource.Current,
        };
        var offered = 0;
        Part[]? picked = null;
        using var clicker = new System.Windows.Forms.Timer { Interval = 50 };
        clicker.Tick += (_, _) =>
        {
            var window = Application.OpenForms.OfType<NestProgressForm>().SingleOrDefault();
            if (window?.Text != "Nesting Finished")
                return;
            clicker.Stop();
            offered = window.Layouts.Count;
            // One that places everything: the others end in the message naming what was left out.
            var alternative = window.Layouts.Last(l => l.PartCount == 10);
            picked = alternative.Sheets[0].Parts.ToArray();
            Descendants(window).OfType<LayoutChoiceList>().Single().Pick(alternative);
            ((Button)window.Controls.Find(use ? "useLayoutButton" : "stopButton", true).Single()).PerformClick();
        };
        clicker.Start();

        var run = command.RunAsync(cts);
        var waited = Stopwatch.StartNew();
        while (!run.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(60))
            Application.DoEvents();

        Assert.True(run.IsCompletedSuccessfully);
        Assert.Equal(3, offered);
        // No review followed: the pick was the whole proposal.
        Assert.Equal(use ? picked! : Array.Empty<Part>(), plate.Parts.Skip(1));
    }, TimeSpan.FromSeconds(120), "The Auto Nest run did not complete.");

    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(c => Descendants(c).Prepend(c));
}
