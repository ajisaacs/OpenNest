using System.IO;
using System.Text.Json;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>Tools &gt; Shop Rates: read-only rates cannot be saved, a save keeps unknown fields, and bad values are refused.</summary>
public class ShopRatesFormTests
{
    private static ShopRates Stored() => ShopRates.Parse("""
        {
          "machines": { "Laser 1": { "hourlyRate": 100, "packingPerPound": 6.5, "setupMinutes": 5 } },
          "materials": [ { "name": "Mild Steel", "grade": "", "pricePerPound": 0.5 } ],
          "materialMarkup": 1.25, "setupMinutes": 12, "laborRate": 40,
          "handling": { "loadMinutesPerSheet": 3, "craneMinutes": 5, "cranePounds": 150, "flimsyRatio": 400 },
          "futureField": 7
        }
        """, out _);

    [Fact]
    public void ReadOnlySourceDisablesSave() => RunSta(() =>
    {
        using var form = new ShopRatesForm(Stored(), new[] { "Laser 1" }, Array.Empty<string>(),
            ("Shared, read-only: the server cannot be reached.", true));
        var saved = false;
        form.SaveRates = _ => saved = true;

        Assert.False(Control<Button>(form, "saveButton").Enabled);
        Assert.True(Control<DataGridView>(form, "machinesGrid").ReadOnly);
        Assert.False(Control<DataGridView>(form, "materialsGrid").AllowUserToAddRows);
        Assert.False(Control<GroupBox>(form, "otherGroup").Enabled);
        Assert.False(Control<GroupBox>(form, "handlingGroup").Enabled);
        Assert.Equal("Shared, read-only: the server cannot be reached.", Control<Label>(form, "sourceLabel").Text);

        Click(form);
        Assert.False(saved);
    });

    [Fact]
    public void SaveKeepsUnknownFieldsAndTheEditedRates() => RunSta(() =>
    {
        using var form = new ShopRatesForm(Stored(), new[] { "Laser 1", "Laser 2" }, new[] { "Mild Steel" }, ("Saved on this PC.", false));
        ShopRates? saved = null;
        form.SaveRates = rates => saved = rates;
        var grid = Control<DataGridView>(form, "machinesGrid");
        Assert.Equal(2, grid.Rows.Count);
        grid.Rows[1].Cells[1].Value = 75.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Assert.Equal(6.5.ToString(System.Globalization.CultureInfo.CurrentCulture), grid.Rows[0].Cells[2].Value);
        grid.Rows[1].Cells[2].Value = 2.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Assert.Equal(5.ToString(System.Globalization.CultureInfo.CurrentCulture), grid.Rows[0].Cells[3].Value);
        grid.Rows[0].Cells[3].Value = "";
        grid.Rows[1].Cells[3].Value = 4.ToString(System.Globalization.CultureInfo.CurrentCulture);

        Click(form);

        Assert.NotNull(saved);
        Assert.Equal(DialogResult.OK, form.DialogResult);
        Assert.Equal(75, saved!.FindMachine("Laser 2")!.HourlyRate);
        Assert.Equal(100, saved.FindMachine("Laser 1")!.HourlyRate);
        Assert.Equal((6.5, 2.0), (saved.FindMachine("Laser 1")!.PackingPerPound, saved.FindMachine("Laser 2")!.PackingPerPound));
        // Blank returns Laser 1 to the shop's setup minutes.
        Assert.Equal(((double?)null, (double?)4), (saved.FindMachine("Laser 1")!.SetupMinutes, saved.FindMachine("Laser 2")!.SetupMinutes));
        Assert.Equal(1.25, saved.MaterialMarkup);
        Assert.Equal(40, saved.LaborRate);
        Assert.Equal((3, 5, 150, 400.0), (saved.Handling.LoadMinutesPerSheet, saved.Handling.CraneMinutes,
            saved.Handling.CranePounds, saved.Handling.FlimsyRatio));
        using var json = JsonDocument.Parse(saved.ToJson());
        Assert.Equal(7, json.RootElement.GetProperty("futureField").GetInt32());
    });

    [Fact]
    public void ChoosingKilogramsConvertsTheShownWeightsAndRelabelsThem() => RunSta(() =>
    {
        using var form = new ShopRatesForm(Stored(), new[] { "Laser 1" }, Array.Empty<string>(), ("Saved on this PC.", false));
        ShopRates? saved = null;
        form.SaveRates = rates => saved = rates;
        var materials = Control<DataGridView>(form, "materialsGrid");
        Assert.Equal("Price per lb", materials.Columns[2].HeaderText);

        Control<ComboBox>(form, "weightUnitBox").SelectedIndex = 1;

        Assert.Equal("Price per kg", materials.Columns[2].HeaderText);
        Assert.Equal("Packing / kg", Control<DataGridView>(form, "machinesGrid").Columns[2].HeaderText);
        Assert.Equal(1.1023113.ToString(System.Globalization.CultureInfo.CurrentCulture), materials.Rows[0].Cells[2].Value);
        var crane = Control<OpenNest.Controls.NumericUpDown>(form, "craneWeightBox");
        Assert.Equal("kg", crane.Suffix);
        Assert.Equal(68.038856, (double)crane.Value, 6);

        Click(form);

        Assert.Equal(WeightUnit.Kilograms, saved!.WeightUnit);
        Assert.Equal(0.5, saved.Materials.Single().PricePerPound, 6);
        Assert.Equal(6.5, saved.FindMachine("Laser 1")!.PackingPerPound, 6);
        Assert.Equal(150, saved.Handling.CranePounds, 5);
        Assert.Equal(100, saved.FindMachine("Laser 1")!.HourlyRate);

        using var reopened = new ShopRatesForm(saved, new[] { "Laser 1" }, Array.Empty<string>(), ("Saved on this PC.", false));
        Assert.Equal(1, Control<ComboBox>(reopened, "weightUnitBox").SelectedIndex);
        Assert.Equal("1.1023113".Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator),
            Control<DataGridView>(reopened, "materialsGrid").Rows[0].Cells[2].Value);
    });

    [Fact]
    public void ANegativeHourlyRateIsNotSaved() => RunSta(() =>
    {
        using var form = new ShopRatesForm(Stored(), new[] { "Laser 1" }, Array.Empty<string>(), ("Saved on this PC.", false));
        var saved = false;
        string? message = null;
        form.SaveRates = _ => saved = true;
        form.ShowMessage = (text, _) => message = text;
        Control<DataGridView>(form, "machinesGrid").Rows[0].Cells[1].Value = "-8";

        Click(form);

        Assert.False(saved);
        Assert.NotEqual(DialogResult.OK, form.DialogResult);
        Assert.Contains("Laser 1: the hourly rate", message);
    });

    [Fact]
    public void ASaveTheServerRefusesShowsWhy() => RunSta(() =>
    {
        using var form = new ShopRatesForm(Stored(), new[] { "Laser 1" }, Array.Empty<string>(), ("Shared with every workstation on the nest server.", false));
        string? message = null;
        form.SaveRates = _ => throw new IOException("Someone else saved the shop rates first.");
        form.ShowMessage = (text, _) => message = text;

        Click(form);

        Assert.NotEqual(DialogResult.OK, form.DialogResult);
        Assert.Contains("Someone else saved the shop rates first.", message);
        Assert.Null(form.SavedRates);
    });

    // Made-up rates as an older version saved them.
    private static ShopRates WithEfficiency() => ShopRates.Parse("""
        {
          "machines": { "Laser 1": { "hourlyRate": 100, "efficiency": 0.8 } },
          "laborRate": 40,
          "futureField": 7
        }
        """, out _);

    [Fact]
    public void AStoredEfficiencyIsNoticedAndFoldsIntoTheHourlyRate() => RunSta(() =>
    {
        using var form = new ShopRatesForm(WithEfficiency(), new[] { "Laser 1" }, Array.Empty<string>(), ("Saved on this PC.", false));
        ShopRates? saved = null;
        form.SaveRates = rates => saved = rates;
        FormTesting.Show(form);
        var notice = Control<Label>(form, "efficiencyNotice");
        var culture = System.Globalization.CultureInfo.CurrentCulture;

        Assert.True(Control<Panel>(form, "efficiencyPanel").Visible);
        Assert.True(Control<Button>(form, "foldEfficiencyButton").Enabled);
        Assert.Equal($"Shop rates for 'Laser 1' still hold efficiency {0.8.ToString(culture)}, which estimates no longer apply; "
            + $"fold it into the hourly rate (100 / {0.8.ToString(culture)} = 125).", notice.Text);

        UndoTestEnv.Invoke(form, "foldEfficiencyButton_Click", null, EventArgs.Empty);

        Assert.Equal(125.ToString(culture), Control<DataGridView>(form, "machinesGrid").Rows[0].Cells[1].Value);
        Assert.False(Control<Panel>(form, "efficiencyPanel").Visible);
        // Folding saves nothing: the user saves as usual.
        Assert.Null(saved);

        Click(form);

        Assert.Equal(125, saved!.FindMachine("Laser 1")!.HourlyRate);
        Assert.Null(saved.FindMachine("Laser 1")!.StoredEfficiency);
        using var json = JsonDocument.Parse(saved.ToJson());
        Assert.False(json.RootElement.GetProperty("machines").GetProperty("Laser 1").TryGetProperty("efficiency", out _));
        Assert.Equal(7, json.RootElement.GetProperty("futureField").GetInt32());
    });

    [Fact]
    public void TheEfficiencyNoticeFollowsTheRowsAsTheyAreEdited() => RunSta(() =>
    {
        using var form = new ShopRatesForm(WithEfficiency(), new[] { "Laser 1" }, Array.Empty<string>(), ("Saved on this PC.", false));
        FormTesting.Show(form);
        var grid = Control<DataGridView>(form, "machinesGrid");
        var culture = System.Globalization.CultureInfo.CurrentCulture;

        grid.CurrentCell = grid.Rows[0].Cells[1];
        Assert.True(grid.BeginEdit(true));
        grid.EditingControl.Text = "200";
        Assert.True(grid.EndEdit());

        Assert.Contains($"(200 / {0.8.ToString(culture)} = 250)", Control<Label>(form, "efficiencyNotice").Text);

        grid.ClearSelection();
        grid.Rows[0].Selected = true;
        UndoTestEnv.Invoke(grid, "ProcessDeleteKey", Keys.Delete);

        Assert.Empty(grid.Rows);
        Assert.False(Control<Panel>(form, "efficiencyPanel").Visible);
    });

    [Fact]
    public void SavingWithoutFoldingKeepsTheEfficiency() => RunSta(() =>
    {
        using var form = new ShopRatesForm(WithEfficiency(), new[] { "Laser 1" }, Array.Empty<string>(), ("Saved on this PC.", false));
        ShopRates? saved = null;
        form.SaveRates = rates => saved = rates;

        Click(form);

        Assert.Equal(100, saved!.FindMachine("Laser 1")!.HourlyRate);
        Assert.Equal(0.8, saved.FindMachine("Laser 1")!.StoredEfficiency);
    });

    [Fact]
    public void RatesWithoutAnEfficiencyShowNoNotice() => RunSta(() =>
    {
        using var form = new ShopRatesForm(Stored(), new[] { "Laser 1" }, Array.Empty<string>(), ("Saved on this PC.", false));
        FormTesting.Show(form);

        Assert.False(Control<Panel>(form, "efficiencyPanel").Visible);
        Assert.Equal("", Control<Label>(form, "efficiencyNotice").Text);
    });

    private static void Click(ShopRatesForm form) => UndoTestEnv.Invoke(form, "saveButton_Click", null, EventArgs.Empty);

    private static T Control<T>(Form form, string name) where T : Control =>
        Assert.IsType<T>(form.Controls.Find(name, true).Single());

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(30), "The Shop Rates test did not complete.");
}
