using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

[Collection("Fill operation lifetime")]
public class EditNestInfoFormTests
{
    [Fact]
    public void ShownEditorOk_FileRoundTripPreservesUnchangedMaterialGradeAndDensity()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var nest = AcceptanceNest();

            AcceptShownEditor(nest, materialName: null);

            Assert.Equal("Stainless", nest.Material.Name);
            Assert.Equal("304", nest.Material.Grade);
            Assert.Equal(0.289, nest.Material.Density);
            var restored = files.RoundTrip(nest);
            Assert.Equal("Stainless", restored.Material.Name);
            Assert.Equal("304", restored.Material.Grade);
            Assert.Equal(0.289, restored.Material.Density);
            Assert.Equal("Acceptance nest", restored.Name);
        });
    }

    [Fact]
    public void ShownEditorOk_FileRoundTripClearsOldMetadataWhenMaterialNameChanges()
    {
        RunSta(() =>
        {
            using var files = new WindowsAcceptanceFiles();
            var nest = AcceptanceNest();

            AcceptShownEditor(nest, materialName: "Aluminum");

            Assert.Equal("Aluminum", nest.Material.Name);
            Assert.True(string.IsNullOrEmpty(nest.Material.Grade));
            Assert.Equal(0, nest.Material.Density);
            var restored = files.RoundTrip(nest);
            Assert.Equal("Aluminum", restored.Material.Name);
            Assert.True(string.IsNullOrEmpty(restored.Material.Grade));
            Assert.Equal(0, restored.Material.Density);
            Assert.Equal("Acceptance nest", restored.Name);
        });
    }

    [Fact]
    public void ThicknessBox_ReadsAPickedGauge_AndRejectsUnreadableText()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm();
            var nest = AcceptanceNest();
            form.LoadNestInfo(nest);
            var thickness = (OpenNest.Controls.ThicknessComboBox)form.Controls.Find("thicknessBox", true).Single();
            var apply = form.Controls.Find("applyButton", true).Single();

            Assert.Equal("1/4\" - 0.25", thickness.Text);
            thickness.SelectedItem = "16 ga - 0.0598";
            Assert.Equal(0.0598, form.Thickness);
            Assert.True(apply.Enabled);

            thickness.Text = "sixteen";
            Assert.False(apply.Enabled);

            thickness.Text = "16ga";
            form.SaveNestInfo(nest);
            Assert.Equal(0.0598, nest.Thickness);
        });
    }

    [Fact]
    public void Labels_FitOnOneLine()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm();
            form.LoadNestInfo(AcceptanceNest());
            form.Show();
            Application.DoEvents();

            // A label column narrower than its text wraps the colon onto a second line.
            foreach (var label in Descendants(form).OfType<Label>().Where(l => l.Visible && l.AutoSize))
            {
                var oneLine = label.GetPreferredSize(System.Drawing.Size.Empty).Height; // no width limit: the text on one line
                Assert.True(label.Height <= oneLine, $"\"{label.Text}\" wraps: {label.Height} px high, one line is {oneLine} px");
            }

            form.Close();
        });
    }

    private static IEnumerable<Control> Descendants(Control parent) =>
        parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));

    private sealed class TwoAmperages : IPostProcessChoices
    {
        public IReadOnlyList<PostProcessChoice> ProcessChoices(string material, double thickness, Units units) =>
            thickness == 0.5
                ? [new("260/1", "260 A"), new("130/1", "130 A")]
                : [new("130/1", "130 A")];
    }

    [Fact]
    public void ProcessList_ShowsOnlyWithAChoice_AndSavesIt()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm();
            var nest = AcceptanceNest();
            nest.Thickness = 0.25;
            form.SetProcessPost(new TwoAmperages());
            form.LoadNestInfo(nest);
            form.Show();
            Application.DoEvents();
            var process = (ComboBox)form.Controls.Find("processBox", true).Single();
            var thickness = form.Controls.Find("thicknessBox", true).Single();
            var group = form.Controls.Find("materialGroup", true).Single();
            var dates = form.Controls.Find("datesLabel", true).Single();
            var oneProcessHeight = group.Height;
            Assert.False(process.Visible);

            thickness.Text = "0.5";
            Assert.True(process.Visible);
            Assert.True(group.Height > oneProcessHeight);
            Assert.True(dates.Top >= group.Bottom && dates.Bottom <= dates.Parent!.ClientSize.Height);
            Assert.Equal(new[] { "Default: 260 A", "260 A", "130 A" }, process.Items.Cast<string>());
            process.SelectedIndex = 2;
            form.SaveNestInfo(nest);
            Assert.Equal("130/1", nest.CutProcess);

            thickness.Text = "0.25";
            Assert.True(process.Visible); // the picked 130 A is still what is saved
            process.SelectedIndex = 0;
            thickness.Text = "0.3";
            Assert.False(process.Visible);
            Assert.Equal(oneProcessHeight, group.Height);
            form.Close();
        });
    }

    [Fact]
    public void JobNumber_LoadsAndSavesSeveralJobs()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm();
            var nest = AcceptanceNest();
            nest.Customer = "Acme";
            nest.JobNumber = "1001-88R";
            form.LoadNestInfo(nest);
            Assert.Equal("Acme", form.Customer);
            Assert.Equal("1001-88R", form.JobNumber);

            form.JobNumber = "1001-88R,1002-02 ";
            form.SaveNestInfo(nest);

            Assert.Equal("Acme", nest.Customer);
            Assert.Equal("1001-88R, 1002-02", nest.JobNumber);
        });
    }

    [Fact]
    public void CustomerAndJobNumber_ListWhatEarlierNestsUsed()
    {
        RunSta(() =>
        {
            var settings = Properties.Settings.Default;
            var saved = (settings.PreviousCustomers, settings.PreviousJobNumbers);
            try
            {
                settings.PreviousCustomers = settings.PreviousJobNumbers = "";
                using (var form = new EditNestInfoForm())
                {
                    form.LoadNestInfo(AcceptanceNest());
                    form.Customer = "Acme";
                    form.JobNumber = "1001-88R, 1002-02";
                    form.SaveNestInfo(new Nest());
                }

                using (var form = new EditNestInfoForm())
                {
                    var nest = AcceptanceNest();
                    nest.Customer = "Zenith";
                    nest.JobNumber = "1003";
                    form.LoadNestInfo(nest);
                    var customers = (ComboBox)form.Controls.Find("customerBox", true).Single();
                    var jobs = (ComboBox)form.Controls.Find("jobNumberBox", true).Single();

                    Assert.Equal(new[] { "Acme" }, customers.Items.Cast<string>());
                    Assert.Empty(jobs.Items);

                    customers.SelectedIndex = 0;
                    Assert.Equal(new[] { "1001-88R", "1002-02" }, jobs.Items.Cast<string>());
                    Assert.Equal(("Acme", ""), (form.Customer, form.JobNumber));

                    jobs.SelectedIndex = 1;
                    Assert.Equal("1002-02", form.JobNumber);
                }
            }
            finally
            {
                (settings.PreviousCustomers, settings.PreviousJobNumbers) = saved;
                settings.Save();
            }
        });
    }

    [Fact]
    public void JobNumber_StaysWhenTheListsFillOrItsCustomerIsTypedAfterIt()
    {
        RunSta(() =>
        {
            var settings = Properties.Settings.Default;
            var saved = (settings.PreviousCustomers, settings.PreviousJobNumbers);
            try
            {
                settings.PreviousCustomers = "Acme\nZenith";
                settings.PreviousJobNumbers = "1003\tZenith\n1001-88R\tAcme";
                using var form = new EditNestInfoForm();
                var nest = AcceptanceNest();
                nest.Customer = "Acme";
                nest.JobNumber = "1001-88R";
                form.LoadNestInfo(nest);

                settings.PreviousCustomers = "Acme\nBolt\nZenith";
                Assert.True(form.AddSavedJobsAsync(() => null).IsCompletedSuccessfully);
                Assert.Equal(("Acme", "1001-88R"), (form.Customer, form.JobNumber));

                form.Customer = "";
                Assert.Equal("", form.JobNumber);

                form.JobNumber = "1003";
                foreach (var typed in new[] { "Z", "Ze", "Zenith" })
                    form.Customer = typed;
                Assert.Equal(("Zenith", "1003"), (form.Customer, form.JobNumber));

                form.Show();
                form.Controls.Find("customerBox", true).Single().Focus();
                form.Controls.Find("jobNumberBox", true).Single().Focus();
                form.Customer = "Acme";
                Assert.Equal("", form.JobNumber);
            }
            finally
            {
                (settings.PreviousCustomers, settings.PreviousJobNumbers) = saved;
            }
        });
    }

    [Fact]
    public void ThicknessName_ComesWithTheThickness_FromTheMachineConfiguration()
    {
        RunSta(() =>
        {
            var machine = new Data.MachineConfig
            {
                Name = "Laser 1",
                Materials =
                {
                    new Data.MaterialConfig
                    {
                        Name = "Stainless",
                        Grade = "304",
                        Thicknesses =
                        {
                            new Data.ThicknessConfig { Value = 0.06, Name = "16 ga SS" },
                            new Data.ThicknessConfig { Value = 0.135, Name = "10 ga" },
                        },
                    },
                },
            };
            using var form = new EditNestInfoForm();
            form.SetMaterialCatalog(machine.Materials);
            form.SetMachine(machine);
            form.SetThicknessMachines(new[] { machine });
            var nest = AcceptanceNest();
            form.LoadNestInfo(nest);
            var thickness = (OpenNest.Controls.ThicknessComboBox)form.Controls.Find("thicknessBox", true).Single();

            // The machine's thicknesses lead the list under their configured names.
            Assert.Equal(new[] { "16 ga SS - 0.06", "10 ga - 0.135" }, thickness.Items.Cast<string>().Take(2));
            // A nest without a stored name takes the standard one.
            Assert.Equal("1/4\"", form.ThicknessName);

            thickness.SelectedItem = "16 ga SS - 0.06";
            Assert.Equal(0.06, form.Thickness);
            Assert.Equal("16 ga SS", form.ThicknessName);

            // A configured name typed alone picks the machine's value over the standard gauge.
            thickness.Text = "10 GA";
            Assert.Equal(0.135, form.Thickness);
            Assert.Equal("10 ga", form.ThicknessName);

            // A typed decimal takes the machine's name for it, or the nearest standard one.
            thickness.Text = "0.06";
            Assert.Equal("16 ga SS", form.ThicknessName);
            thickness.SelectedItem = "16 ga - 0.0598";
            Assert.Equal("16 ga", form.ThicknessName);
            thickness.Text = "0.5";
            Assert.Equal("1/2\"", form.ThicknessName);

            form.SaveNestInfo(nest);
            Assert.Equal(0.5, nest.Thickness);
            Assert.Equal("1/2\"", nest.ThicknessName);
        });
    }

    [Fact]
    public void OpenAndDone_LeavesTheThicknessAndItsNameExactlyAsStored()
    {
        RunSta(() =>
        {
            // A millimeter gauge saved as its rounded number, and a stored name on no thickness.
            // (A blank stored name takes the suggested one, as it always has.)
            var metric = new Nest { Material = new Material("Stainless", "304"), Thickness = 1.519, ThicknessName = "16 ga", Units = Units.Millimeters };
            var blank = new Nest { Material = new Material("Stainless", "304"), Thickness = 0, ThicknessName = "TBD" };
            foreach (var nest in new[] { metric, blank })
            {
                using var form = new EditNestInfoForm();
                form.LoadNestInfo(nest);
                var before = OpenNest.Desktop.NestInfoValues.UndoableKey(nest);
                form.SaveNestInfo(nest);
                Assert.Equal(before, OpenNest.Desktop.NestInfoValues.UndoableKey(nest));
            }
            Assert.Equal(1.519, metric.Thickness);
            Assert.Equal("TBD", blank.ThicknessName);
        });
    }

    [Fact]
    public void ANamedThickness_StaysReadable_WhenTheMaterialOrUnitsChange()
    {
        RunSta(() =>
        {
            var machine = new Data.MachineConfig
            {
                Name = "Laser 1",
                Materials =
                {
                    new Data.MaterialConfig
                    {
                        Name = "Stainless", Grade = "304",
                        Thicknesses = { new Data.ThicknessConfig { Value = 0.06, Name = "16 ga SS" } },
                    },
                    new Data.MaterialConfig { Name = "Aluminum", Grade = "5052" },
                },
            };
            using var form = new EditNestInfoForm();
            form.SetMaterialCatalog(machine.Materials);
            form.SetMachine(machine);
            form.LoadNestInfo(AcceptanceNest());
            var thickness = (OpenNest.Controls.ThicknessComboBox)form.Controls.Find("thicknessBox", true).Single();
            var materialBox = Assert.IsType<ComboBox>(form.Controls.Find("materialBox", true).Single());
            var apply = form.Controls.Find("applyButton", true).Single();

            thickness.SelectedItem = "16 ga SS - 0.06";
            materialBox.Text = "Aluminum 5052";
            Assert.True(thickness.IsValid);
            Assert.Equal(0.06, form.Thickness);
            Assert.True(apply.Enabled);

            materialBox.Text = "Stainless 304";
            thickness.SelectedItem = "16 ga SS - 0.06";
            form.SetUnits(Units.Millimeters);
            Assert.True(thickness.IsValid);
            Assert.Equal(0.06, form.Thickness); // The number stays as the units change, as before.
            Assert.True(apply.Enabled);
        });
    }

    [Fact]
    public void ThicknessName_StoredOnTheNest_StandsUntilTheThicknessOrMaterialChanges()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm();
            var nest = AcceptanceNest();
            nest.ThicknessName = "Quarter";
            form.LoadNestInfo(nest);
            var thickness = (OpenNest.Controls.ThicknessComboBox)form.Controls.Find("thicknessBox", true).Single();

            form.SaveNestInfo(nest);
            Assert.Equal("Quarter", nest.ThicknessName);

            thickness.Text = "0.1875";
            Assert.Equal("3/16\"", form.ThicknessName);

            form.LoadNestInfo(nest);
            form.MaterialName = "Aluminum";
            Assert.Equal("1/4\"", form.ThicknessName);
        });
    }

    [Fact]
    public void ThicknessName_ShowsTheStoredName()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm();
            var nest = AcceptanceNest();
            nest.ThicknessName = "Quarter";

            form.LoadNestInfo(nest);

            Assert.Equal("Quarter", form.ThicknessName);
        });
    }

    [Fact]
    public void NewNestDefaultsChoice_NeedsTheOfferAndTheCheck()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm();
            var box = (CheckBox)form.Controls.Find("useForNewNestsBox", true).Single();

            box.Checked = true;
            Assert.False(form.UseForNewNests);

            form.OfferNewNestDefaults = true;
            Assert.True(form.UseForNewNests);

            box.Checked = false;
            Assert.False(form.UseForNewNests);
        });
    }

    private static Nest AcceptanceNest()
    {
        var nest = new Nest("Acceptance nest")
        {
            Material = new Material("Stainless", "304", 0.289),
            Thickness = 0.25,
            Units = Units.Inches,
        };
        nest.PlateDefaults.Size = new Geometry.Size(10, 20);
        nest.CreatePlate();
        return nest;
    }

    private static void AcceptShownEditor(Nest nest, string? materialName)
    {
        using var editor = new EditNestForm(nest);
        editor.Show();
        Assert.True(editor.Visible);
        EditNestInfoForm? info = null;
        Exception? failure = null;
        var deadline = DateTime.UtcNow.AddSeconds(10);
        using var accept = new System.Windows.Forms.Timer { Interval = 20 };
        accept.Tick += (_, _) =>
        {
            info = Application.OpenForms.OfType<EditNestInfoForm>().SingleOrDefault();
            if (info == null)
            {
                if (DateTime.UtcNow >= deadline)
                    throw new TimeoutException("The Nest Info editor was not shown.");
                return;
            }

            accept.Stop();
            try
            {
                Assert.True(info.Visible);
                Assert.True(info.Modal);
                if (materialName != null)
                    Assert.IsType<ComboBox>(info.Controls.Find("materialBox", true).Single()).Text = materialName;
                info.EnableCheck();
                var ok = Assert.IsType<Button>(info.Controls.Find("applyButton", true).Single());
                Assert.True(ok.Enabled);
                Assert.Equal(DialogResult.OK, ok.DialogResult);
                ok.PerformClick();
            }
            catch (Exception ex)
            {
                failure = ex;
                info.DialogResult = DialogResult.Cancel;
                info.Close();
            }
        };

        try
        {
            accept.Start();
            // This is the live Nest Info entry point; it owns LoadNestInfo,
            // ShowDialog and SaveNestInfo after the actual OK button accepts.
            // An unchanged name never checks the server, so this completes without awaiting.
            editor.ShowNestInfoEditorAsync().GetAwaiter().GetResult();
            accept.Stop();
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
            Assert.NotNull(info);
            Assert.Equal(DialogResult.OK, info.DialogResult);
            Assert.False(info.Visible);
        }
        finally
        {
            accept.Stop();
            info?.Dispose();
        }
    }

    [Fact]
    public void Name_IsReadOnlyUnlessRenameIsAllowed()
    {
        RunSta(() =>
        {
            var nest = AcceptanceNest();
            using var form = new EditNestInfoForm();
            form.LoadNestInfo(nest);
            var nameBox = Assert.IsType<TextBox>(form.Controls.Find("nameBox", true).Single());
            Assert.True(nameBox.ReadOnly);

            form.AllowRename = true;
            Assert.False(nameBox.ReadOnly);
            nameBox.Text = "  Renamed job  ";
            form.SaveNestInfo(nest);

            Assert.Equal("Renamed job", nest.Name);
        });
    }

    [Fact]
    public void StatusList_FollowsWorkflowOrder_AndSavesDraft()
    {
        RunSta(() =>
        {
            var nest = AcceptanceNest();
            using var form = new EditNestInfoForm();
            form.LoadNestInfo(nest);
            var statusBox = Assert.IsType<ComboBox>(form.Controls.Find("statusBox", true).Single());

            Assert.Equal(NestStatuses.WorkflowOrder, statusBox.Items.Cast<NestStatus>());

            form.Status = NestStatus.Draft;
            form.SaveNestInfo(nest);

            Assert.Equal(NestStatus.Draft, nest.Status);
        });
    }

    [Fact]
    public void BlankName_DisablesOk()
    {
        RunSta(() =>
        {
            using var form = new EditNestInfoForm { AllowRename = true };
            form.LoadNestInfo(AcceptanceNest());
            form.EnableCheck(); // The size box re-checks on a debounce timer.
            var nameBox = Assert.IsType<TextBox>(form.Controls.Find("nameBox", true).Single());
            var ok = Assert.IsType<Button>(form.Controls.Find("applyButton", true).Single());
            Assert.True(ok.Enabled);

            nameBox.Text = "   ";
            Assert.False(ok.Enabled);
            nameBox.Text = "Job";
            Assert.True(ok.Enabled);
        });
    }

    [Fact]
    public void SaveWithUnchangedMaterial_KeepsGradeAndDensity()
    {
        RunSta(() =>
        {
            var nest = new Nest { Material = new Material("Stainless", "304", 0.289) };
            using var form = new EditNestInfoForm();
            form.LoadNestInfo(nest);

            form.SaveNestInfo(nest);

            Assert.Equal("Stainless", nest.Material.Name);
            Assert.Equal("304", nest.Material.Grade);
            Assert.Equal(0.289, nest.Material.Density);
        });
    }

    [Fact]
    public void SaveWithChangedMaterial_GetsNameOnly()
    {
        RunSta(() =>
        {
            var nest = new Nest { Material = new Material("Stainless", "304", 0.289) };
            using var form = new EditNestInfoForm();
            form.LoadNestInfo(nest);
            form.MaterialName = "Aluminum";

            form.SaveNestInfo(nest);

            Assert.Equal("Aluminum", nest.Material.Name);
            Assert.True(string.IsNullOrEmpty(nest.Material.Grade));
            Assert.Equal(0, nest.Material.Density);
        });
    }

    [Fact]
    public void MaterialBox_JoinsMaterialAndGrade_AndSavesThemApart()
    {
        RunSta(() =>
        {
            var nest = new Nest { Material = new Material("Stainless", "304", 0.289) };
            using var form = new EditNestInfoForm();
            form.SetMaterialCatalog(new[]
            {
                new Data.MaterialConfig { Name = "Stainless", Grade = "316" },
                new Data.MaterialConfig { Name = "Stainless", Grade = "304" },
                new Data.MaterialConfig { Name = "Aluminum", Grade = "5052" },
            });
            form.LoadNestInfo(nest);
            var materialBox = Assert.IsType<ComboBox>(form.Controls.Find("materialBox", true).Single());

            Assert.Contains("Stainless 304", materialBox.Items.Cast<string>());
            Assert.Contains("Stainless 316", materialBox.Items.Cast<string>());
            Assert.Equal("Stainless 304", materialBox.Text);
            Assert.Equal("Stainless", form.MaterialName);
            Assert.Equal("304", form.MaterialGrade);

            // A grade belongs to its material: a new material drops one it does not have.
            form.MaterialName = "aluminum";
            Assert.Equal("", form.MaterialGrade);

            materialBox.Text = "aluminum 5052";
            Assert.Equal("Aluminum", form.MaterialName);
            Assert.Equal("5052", form.MaterialGrade);
            form.SaveNestInfo(nest);

            Assert.Equal("Aluminum", nest.Material.Name);
            Assert.Equal("5052", nest.Material.Grade);
            Assert.Equal(0, nest.Material.Density);

            // A grade the catalog lacks still reads after its material.
            materialBox.Text = "Stainless 430";
            Assert.Equal("Stainless", form.MaterialName);
            Assert.Equal("430", form.MaterialGrade);
        });
    }

    [Fact]
    public void Machine_ListsItsMaterials_LeadsWithItsThicknesses_AndWarnsWithoutSettings()
    {
        RunSta(() =>
        {
            var machine = new Data.MachineConfig
            {
                Name = "Laser 1",
                Materials =
                {
                    new Data.MaterialConfig
                    {
                        Name = "Mild Steel", Grade = "HR",
                        Thicknesses = { new Data.ThicknessConfig { Value = 0.135 }, new Data.ThicknessConfig { Value = 0.075 } },
                    },
                    new Data.MaterialConfig
                    {
                        Name = "Mild Steel", Grade = "A36",
                        Thicknesses = { new Data.ThicknessConfig { Value = 0.1793 } },
                    },
                },
            };
            var nest = new Nest
            {
                Material = new Material("Mild Steel", "HR"),
                Thickness = 0.1793,
                ThicknessName = "7 ga",
                Units = Units.Inches,
            };
            using var form = new EditNestInfoForm();
            form.SetMaterialCatalog(machine.Materials.Append(new Data.MaterialConfig { Name = "Brass", Grade = "260" }));
            form.SetMachine(machine);
            form.LoadNestInfo(nest);
            var materialBox = Assert.IsType<ComboBox>(form.Controls.Find("materialBox", true).Single());
            var thickness = (OpenNest.Controls.ThicknessComboBox)form.Controls.Find("thicknessBox", true).Single();

            // Only the machine's materials are listed.
            Assert.Equal(new[] { "Mild Steel A36", "Mild Steel HR" }, materialBox.Items.Cast<string>());
            // The machine's thicknesses of Mild Steel HR lead the list, thinnest first.
            Assert.Equal(2, thickness.UsedCount);
            Assert.Equal(new[] { "0.075", "0.135" }, thickness.Items.Cast<string>().Take(2));
            Assert.Equal("Laser 1 has no Mild Steel HR in 7 ga (0.1793 in); this PC's cutting settings are used.",
                form.MachineWarning);

            materialBox.Text = "Mild Steel A36";
            Assert.Equal(1, thickness.UsedCount);
            Assert.Equal("", form.MachineWarning);

            materialBox.Text = "Brass 260";
            Assert.Equal(0, thickness.UsedCount);
            Assert.Equal("Laser 1 has no Brass 260; this PC's cutting settings are used.", form.MachineWarning);
        });
    }

    private static Data.MachineConfig HrLaser() => new()
    {
        Name = "Laser 1",
        Materials =
        {
            new Data.MaterialConfig
            {
                Name = "Mild Steel", Grade = "HR", Thicknesses = { new Data.ThicknessConfig { Value = 0.135 } },
            },
        },
    };

    [Fact]
    public void StoredPair_ThatSplitsAListedEntryDifferently_ReadsAsTheEntry()
    {
        RunSta(() =>
        {
            var machine = HrLaser();
            // Another machine holds the whole text as a material with no grade.
            var other = new Data.MaterialConfig { Name = "Mild Steel HR" };
            var nest = new Nest { Material = new Material("Mild Steel HR", "", 0.28), Thickness = 0.135 };
            using var form = new EditNestInfoForm();
            form.SetMaterialCatalog(new[] { other }.Concat(machine.Materials));
            form.SetMachine(machine);
            form.LoadNestInfo(nest);

            Assert.Equal("Mild Steel", form.MaterialName);
            Assert.Equal("HR", form.MaterialGrade);
            Assert.Equal("", form.MachineWarning);
        });
    }

    [Fact]
    public void StoredPair_InAnotherCase_RoundTripsUnchanged()
    {
        RunSta(() =>
        {
            var machine = HrLaser();
            var nest = new Nest { Material = new Material("mild steel", "hr", 0.28), Thickness = 0.135 };
            using var form = new EditNestInfoForm();
            form.SetMaterialCatalog(machine.Materials);
            form.SetMachine(machine);
            form.LoadNestInfo(nest);

            Assert.Equal("", form.MachineWarning);
            form.SaveNestInfo(nest);

            Assert.Equal("mild steel", nest.Material.Name);
            Assert.Equal("hr", nest.Material.Grade);
            Assert.Equal(0.28, nest.Material.Density);
        });
    }

    [Fact]
    public void NoMachine_ListsEveryMachinesMaterials_AndNeverWarns()
    {
        RunSta(() =>
        {
            var nest = new Nest { Material = new Material("Copper", ""), Thickness = 0.25 };
            using var form = new EditNestInfoForm();
            form.SetMaterialCatalog(new[]
            {
                new Data.MaterialConfig { Name = "Mild Steel", Grade = "HR" },
                new Data.MaterialConfig { Name = "Brass", Grade = "260" },
            });
            form.SetMachine(null);
            form.LoadNestInfo(nest);
            var materialBox = Assert.IsType<ComboBox>(form.Controls.Find("materialBox", true).Single());

            Assert.Contains("Mild Steel HR", materialBox.Items.Cast<string>());
            Assert.Contains("Brass 260", materialBox.Items.Cast<string>());
            Assert.Equal("Copper", materialBox.Text);
            Assert.Equal("", form.MachineWarning);
        });
    }

    [Fact]
    public void SaveWithChangedGrade_KeepsNameAndDropsDensity()
    {
        RunSta(() =>
        {
            var nest = new Nest { Material = new Material("Stainless", "304", 0.289) };
            using var form = new EditNestInfoForm();
            form.LoadNestInfo(nest);
            form.MaterialGrade = "316";

            form.SaveNestInfo(nest);

            Assert.Equal("Stainless", nest.Material.Name);
            Assert.Equal("316", nest.Material.Grade);
            Assert.Equal(0, nest.Material.Density);
        });
    }

    [Fact]
    public void NewNestMadeBy_StartsFromTheUserName_AndRemembersATypedName()
    {
        RunSta(() =>
        {
            var settings = Properties.Settings.Default;
            var saved = settings.MadeBy;
            try
            {
                settings.MadeBy = "";
                Assert.Equal(Environment.UserName, NewNestFactory.DefaultMadeBy);

                // Viewing an existing nest's info leaves a blank author blank.
                var existing = new Nest();
                using (var form = new EditNestInfoForm())
                {
                    form.LoadNestInfo(existing);
                    Assert.Equal("", form.MadeBy);
                    form.SaveNestInfo(existing);
                }
                Assert.Equal("", existing.MadeBy);
                Assert.Equal("", settings.MadeBy);

                using (var form = new EditNestInfoForm())
                {
                    form.LoadNestInfo(new Nest());
                    form.MadeBy = "Synthetic operator";
                    form.SaveNestInfo(new Nest());
                }
                Assert.Equal("Synthetic operator", settings.MadeBy);
                Assert.Equal("Synthetic operator", NewNestFactory.DefaultMadeBy);

                // A nest's own author is shown as is and, left alone, is not remembered.
                using (var form = new EditNestInfoForm())
                {
                    form.LoadNestInfo(new Nest { MadeBy = "Synthetic author" });
                    Assert.Equal("Synthetic author", form.MadeBy);
                    form.SaveNestInfo(new Nest());
                }
                Assert.Equal("Synthetic operator", settings.MadeBy);
            }
            finally
            {
                settings.MadeBy = saved;
            }
        });
    }

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(15), "The STA test did not complete.");
}
