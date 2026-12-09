using System.Threading;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// Nest &gt; Cost Estimate: it estimates a copy off the UI thread, so the open nest never changes
/// (not even for plates it plans), and unknown money shows as a dash.
/// </summary>
public class CostEstimateFormTests
{
    private static (NestEstimateOptions, ShopRatesStatus) NoRates() =>
        (new NestEstimateOptions { ShopRates = new ShopRates(), PlanUnplanned = true }, ShopRatesStatus.Missing);

    [Fact]
    public void EstimatingNeverChangesTheOpenNest() => RunSta(() =>
    {
        var nest = UndoTestEnv.BuildNest();
        var before = UndoTestEnv.Describe(nest);
        Nest? estimated = null;
        using var form = new CostEstimateForm(nest) { Prepare = NoRates };
        form.Estimator = (copy, options, token) =>
        {
            estimated = copy;
            return NestEstimator.Estimate(copy, options, token);
        };

        ShowAndWait(form);

        Assert.NotNull(form.Report);
        Assert.NotSame(nest, estimated);
        Assert.Equal(before, UndoTestEnv.Describe(nest));
        Assert.All(nest.Plates, plate => Assert.Null(plate.CuttingPlan));
        Assert.All(nest.Plates.SelectMany(p => p.Parts), part => Assert.False(part.HasManualLeadIns));
    });

    [Fact]
    public void UnknownMoneyShowsADash() => RunSta(() =>
    {
        using var form = new CostEstimateForm(UndoTestEnv.BuildNest()) { Prepare = NoRates };

        ShowAndWait(form);

        Assert.Equal(MoneyText.Unknown, Control<Label>(form, CostEstimateForm.TotalValueName("Total")).Text);
        Assert.True(Control<LinkLabel>(form, "warningsLink").Visible); // no shop rates is a warning
        var drawing = Control<DataGridView>(form, "drawingsGrid").Rows[0];
        Assert.Equal("square", drawing.Cells[0].Value);
        Assert.Equal(MoneyText.Unknown, drawing.Cells[9].Value);
        var plates = Control<DataGridView>(form, "platesGrid");
        Assert.Equal(3, plates.Rows.Count); // the occupied plates
        Assert.All(plates.Rows.Cast<DataGridViewRow>(), row => Assert.Equal(MoneyText.Unknown, row.Cells[7].Value));
        // Only handling and idle read zero: no handling minutes are set, so there is nothing to charge.
        Assert.Equal("$0.00", Control<Label>(form, CostEstimateForm.TotalValueName("Handling")).Text);
        Assert.Equal("$0.00", Control<Label>(form, CostEstimateForm.TotalValueName("Idle")).Text);
        Assert.Equal("$0.00", drawing.Cells[8].Value); // idle
        Assert.Equal(4, form.Report!.ToTabSeparated().Split("$0.00").Length - 1); // handling and idle, total and the drawing's
        Assert.True(Control<Button>(form, "copyButton").Enabled);
    });

    [Fact]
    public void SavingShopRatesEstimatesAgain() => RunSta(() =>
    {
        var runs = 0;
        using var form = new CostEstimateForm(UndoTestEnv.BuildNest())
        {
            Prepare = () =>
            {
                runs++;
                return NoRates();
            },
            EditShopRates = _ => true,
        };

        ShowAndWait(form);
        UndoTestEnv.Invoke(form, "shopRatesButton_Click", null, EventArgs.Empty);
        Wait(form);

        Assert.Equal(2, runs);
    });

    [Fact]
    public void AFailedRerunClearsTheLastFigures() => RunSta(() =>
    {
        using var form = new CostEstimateForm(UndoTestEnv.BuildNest()) { Prepare = NoRates };
        ShowAndWait(form);
        Assert.NotEmpty(form.Controls.Find(CostEstimateForm.TotalValueName("Total"), true));

        form.Estimator = (_, _, _) => throw new InvalidOperationException("No machine.");
        form.Rerun();
        Wait(form);

        Assert.Null(form.Report);
        Assert.Empty(form.Controls.Find(CostEstimateForm.TotalValueName("Total"), true));
        Assert.Empty(Control<DataGridView>(form, "drawingsGrid").Rows.Cast<DataGridViewRow>());
        Assert.False(Control<LinkLabel>(form, "warningsLink").Visible);
        Assert.StartsWith("The estimate failed", Control<Label>(form, "statusLabel").Text);
    });

    [Fact]
    public void CancelStopsTheEstimate() => RunSta(() =>
    {
        using var started = new ManualResetEventSlim();
        using var form = new CostEstimateForm(UndoTestEnv.BuildNest()) { Prepare = NoRates };
        form.Estimator = (_, _, token) =>
        {
            started.Set();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The estimate was not canceled.");
        };
        form.Show();
        Pump(() => started.IsSet);

        UndoTestEnv.Invoke(form, "stopButton_Click", null, EventArgs.Empty);
        Wait(form);

        Assert.Null(form.Report);
        Assert.Equal("Estimate canceled.", Control<Label>(form, "statusLabel").Text);
        Assert.True(Control<Button>(form, "shopRatesButton").Enabled);
    });

    private static void ShowAndWait(CostEstimateForm form)
    {
        form.Show();
        Pump(() => form.Report != null || form.Running.IsCompleted && !Control<ProgressBar>(form, "progressBar").Visible);
        Wait(form);
        Assert.True(form.Report != null, Control<Label>(form, "statusLabel").Text);
    }

    private static void Wait(CostEstimateForm form) => Pump(() => form.Running.IsCompleted);

    private static void Pump(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the estimate.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static T Control<T>(Form form, string name) where T : Control =>
        Assert.IsType<T>(form.Controls.Find(name, true).Single());

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromMinutes(1), "The Cost Estimate test did not complete.");
}
