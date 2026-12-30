using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.CutOffs;

namespace OpenNest.Forms;

public partial class AutomaticCutOffForm : Form
{
    private static readonly Color ReadyColor = Color.FromArgb(0, 102, 0);
    private static readonly Color BlockedColor = Color.FromArgb(192, 0, 0);
    private static readonly Color NeutralColor = SystemColors.ControlText;
    internal static readonly Color WarningColor = Color.FromArgb(120, 70, 0);

    private readonly PlateView plateView;
    private readonly Plate plate;
    private readonly Nest nest;
    private readonly AutomaticCutOffSession session;
    private bool minimumStripEdited;
    private bool settingMinimumStrip;
    private bool settingsOnly;

    /// <summary>In settings mode, the options chosen with OK; null otherwise or when canceled.</summary>
    internal AutomaticCutOffOptions SelectedOptions { get; private set; }

    /// <summary>
    /// Opens the same dialog to choose settings for another workflow (Plan Cutting): it previews
    /// on the active plate exactly as usual, but OK only returns the options and adds nothing.
    /// </summary>
    internal static AutomaticCutOffForm ForSettings(PlateView plateView, Units units, Nest nest,
        AutomaticCutOffOptions initial)
    {
        var form = new AutomaticCutOffForm(plateView, units, nest, null) { settingsOnly = true };
        form.Text = AutomaticCutOffSession.SettingsTitle;
        form.applyButton.Text = "&Use These Settings";
        if (initial != null)
        {
            form.spacingBox.Text = initial.Spacing.ToString(CultureInfo.CurrentCulture);
            form.minimumStripBox.Text = (initial.MinimumStripLength ?? initial.Spacing).ToString(CultureInfo.CurrentCulture);
            form.minimumTailBox.Text = initial.MinimumTailLength.ToString(CultureInfo.CurrentCulture);
            form.minimumStripEdited = true; // Keep the given minimum when the spacing is edited.
        }
        return form;
    }

    public AutomaticCutOffForm(PlateView plateView, Units units, Func<bool> isOperationBusy = null)
        : this(plateView, units, null, isOperationBusy) { }

    public AutomaticCutOffForm(PlateView plateView, Nest nest, Func<bool> isOperationBusy = null)
        : this(plateView, (nest ?? throw new ArgumentNullException(nameof(nest))).Units, nest, isOperationBusy) { }

    private AutomaticCutOffForm(PlateView plateView, Units units, Nest nest, Func<bool> isOperationBusy)
    {
        this.plateView = plateView ?? throw new ArgumentNullException(nameof(plateView));
        plate = plateView.Plate ?? throw new ArgumentException("An active plate is required.", nameof(plateView));
        this.nest = nest;
        session = new AutomaticCutOffSession(plate, units, nest,
            () => plateView.IsFillInProgress || isOperationBusy?.Invoke() == true,
            () => plateView.IsDisposed ? null : plateView.Plate);
        InitializeComponent();
        spacingLabel.Text = session.SpacingLabel;
        spacingBox.Text = session.DefaultSpacingText;
        minimumStripLabel.Text = session.MinimumStripLabel;
        minimumTailLabel.Text = session.MinimumTailLabel;
        minimumTailBox.Text = session.DefaultMinimumTailText;
        headLockBox.Text = session.HeadLockLabel;
        headLockBox.Checked = plateView.CutOffSettings.LockHeadHeight;
        headLockOvercutBox.Text = plateView.CutOffSettings.HeadLockOvercut.ToString(CultureInfo.CurrentCulture);
        headLockOvercutBox.Enabled = headLockBox.Checked;
        sheetLabel.Text = session.InitialSheetText;
        diagnosticsLabel.Text = session.DetailsLabel;
        if (nest != null)
        {
            Text = session.DialogTitle;
            applyButton.Text = session.ApplyText;
        }
        else
        {
            plateGrid.Visible = false;
            plateGridRow.Height = 0F;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ShowPreview();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        ClearPreview();
        base.OnFormClosed(e);
    }

    private void ClearPreview()
    {
        if (plateView != null && !plateView.IsDisposed)
            plateView.ClearPreviewParts();
    }

    // Busy and plate checks come before the settings are read, so their message wins.
    private (Plate[] Plates, IReadOnlyList<AutomaticCutOffPlan> Plans) Calculate(bool apply)
    {
        session.EnsureReady();
        return session.Calculate(ParseOptions(), WithHeadLock(plateView.CutOffSettings), apply);
    }

    private AutomaticCutOffOptions ParseOptions() =>
        session.ParseOptions(spacingBox.Text, minimumStripBox.Text, minimumTailBox.Text);

    // The view's settings with this dialog's head-lock choice; the view keeps its own until OK.
    private CutOffSettings WithHeadLock(CutOffSettings current) =>
        session.WithHeadLock(current, headLockBox.Checked, headLockOvercutBox.Text);

    // New cut-offs from here on, including Plan Cutting's and the manual tool's, use the choice.
    private void KeepHeadLock()
    {
        var saved = session.KeepHeadLock(plateView.CutOffSettings, WithHeadLock(plateView.CutOffSettings));
        CutOffHeadLockDefaults.Save(saved);
    }

    private void HeadLockBox_CheckedChanged(object sender, EventArgs e)
    {
        headLockOvercutBox.Enabled = headLockBox.Checked;
        SettingsBox_TextChanged(sender, e);
    }

    private void SetStatus(string message, Color color)
    {
        statusLabel.Text = message;
        statusLabel.ForeColor = color;
    }

    private static Color ColorOf(AutomaticCutOffTone tone) => tone switch
    {
        AutomaticCutOffTone.Ready => ReadyColor,
        AutomaticCutOffTone.Blocked => BlockedColor,
        AutomaticCutOffTone.Unchanged => SystemColors.GrayText,
        _ => NeutralColor,
    };

    private void DisplayPlans(Plate[] plates, IReadOnlyList<AutomaticCutOffPlan> plans)
    {
        var summary = session.Summarize(plates, plans, WithHeadLock(plateView.CutOffSettings), settingsOnly);
        occupiedLabel.Text = summary.Occupied;
        usedLabel.Text = summary.Used;
        separatorLabel.Text = summary.Separator;
        tailLabel.Text = summary.Tail;
        stripCutsLabel.Text = summary.StripCuts;
        applyButton.Enabled = summary.CanApply;
        diagnosticsBox.Text = summary.Details;
        SetStatus(summary.Status, ColorOf(summary.StatusTone));

        if (nest == null)
            return;

        sheetLabel.Text = summary.SheetText;
        FillPlateGrid(summary.Rows);
    }

    private void FillPlateGrid(IReadOnlyList<AutomaticCutOffPlateRow> rows)
    {
        plateGrid.BeginUpdate();
        plateGrid.Items.Clear();
        foreach (var row in rows)
        {
            var item = new ListViewItem(row.Plate);
            item.SubItems.Add(row.CutOffs);
            item.SubItems.Add(row.Occupied);
            item.SubItems.Add(row.Used);
            item.SubItems.Add(row.Tail);
            item.SubItems.Add(row.Status);
            item.ForeColor = ColorOf(row.Tone);
            plateGrid.Items.Add(item);
        }
        plateGrid.EndUpdate();
    }

    private void ResetSummary()
    {
        occupiedLabel.Text = "—";
        usedLabel.Text = "—";
        separatorLabel.Text = "—";
        tailLabel.Text = "—";
        stripCutsLabel.Text = "—";
        plateGrid.Items.Clear();
    }

    private void ShowError(Exception error)
    {
        ClearPreview();
        ResetSummary();
        applyButton.Enabled = false;
        SetStatus($"Error — {error.Message}", BlockedColor);
        diagnosticsBox.Text = error.Message;
    }

    private void SpacingBox_TextChanged(object sender, EventArgs e)
    {
        if (!minimumStripEdited && AutomaticCutOffSession.MinimumStripFor(spacingBox.Text) is { } minimumStrip)
        {
            settingMinimumStrip = true;
            try
            {
                minimumStripBox.Text = minimumStrip;
            }
            finally
            {
                settingMinimumStrip = false;
            }
        }
        SettingsBox_TextChanged(sender, e);
    }

    private void MinimumStripBox_TextChanged(object sender, EventArgs e)
    {
        if (!settingMinimumStrip)
            minimumStripEdited = true;
        SettingsBox_TextChanged(sender, e);
    }

    private void SettingsBox_TextChanged(object sender, EventArgs e)
    {
        ClearPreview();
        ResetSummary();
        SetStatus("Settings changed — press Preview.", NeutralColor);
        diagnosticsBox.Text = string.Empty;
        applyButton.Enabled = true;
    }

    private void PreviewButton_Click(object sender, EventArgs e) => ShowPreview();

    private void ShowPreview()
    {
        ClearPreview();
        try
        {
            var (plates, plans) = Calculate(apply: false);
            DisplayPlans(plates, plans);
            if (!plans.Any(p => p.HasBlockingDiagnostics))
                plateView.SetActiveParts(session.PreviewParts(plates, plans).ToList());
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ApplyButton_Click(object sender, EventArgs e)
    {
        ClearPreview();
        if (settingsOnly)
        {
            try
            {
                // Validate exactly as planning will, without changing any plate.
                Calculate(apply: false);
                SelectedOptions = ParseOptions();
                KeepHeadLock();
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
            finally
            {
                ClearPreview();
            }
            return;
        }
        try
        {
            // The batch service replans every plate before mutating any; never accept previews.
            // A blocked batch changes nothing.
            session.EnsureReady();
            var (plates, plans) = session.Apply(ParseOptions(), WithHeadLock(plateView.CutOffSettings),
                label => plateView.BeginChange(label));
            DisplayPlans(plates, plans);
            if (!AutomaticCutOffSession.Applied(plans))
                return;

            KeepHeadLock();
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            ClearPreview();
        }
    }
}
