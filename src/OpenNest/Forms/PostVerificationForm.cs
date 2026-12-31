using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Desktop;
using OpenNest.Diagnostics;

namespace OpenNest.Forms;

/// <summary>
/// One posting attempt: the checks, where the program goes, and the consent to write it. The
/// owner must prevent background nest edits before opening
/// this modal form; cancellation keeps it modal until the read-only worker stops.
/// </summary>
public partial class PostVerificationForm : Form
{
    private enum Status { Running, Clear, Warning, Failed }

    // Most severe first; this order drives both the tiles and the list groups.
    private static readonly (PostVerificationKind Kind, string Label)[] Categories =
    {
        (PostVerificationKind.Incomplete, "Incomplete checks"),
        (PostVerificationKind.Overlap, "Overlaps"),
        (PostVerificationKind.CutOffCrossing, "Cut-offs through parts"),
        (PostVerificationKind.OffPlate, "Off the plate"),
        (PostVerificationKind.RapidCrossing, "Rapid crossings"),
        (PostVerificationKind.LongRapid, "Long rapids"),
        (PostVerificationKind.MissingLeadIn, "Missing lead-ins"),
        (PostVerificationKind.NestedCutOrder, "Nested part order"),
        (PostVerificationKind.NestedLead, "Nested part leads"),
        (PostVerificationKind.LeadContact, "Leads into parts"),
        (PostVerificationKind.FixedLead, "Fixed leads"),
        (PostVerificationKind.PierceZone, "Pierce zones"),
        (PostVerificationKind.PartSpacing, "Part spacing"),
        (PostVerificationKind.EdgeSpacing, "Outside work area"),
        (PostVerificationKind.PartSupport, "Part support"),
        (PostVerificationKind.CommonLine, "Common lines"),
        (PostVerificationKind.TabLeadOut, "Tab lead-outs"),
        (PostVerificationKind.HeadLockSkipped, "Cut-off overcuts skipped"),
        (PostVerificationKind.OtherProcessLeads, "Lead-ins for another process"),
        (PostVerificationKind.TreadSide, "Tread side"),
    };

    internal static PostVerificationKind[] ListedKinds => Categories.Select(c => c.Kind).ToArray();

    // Checks every plate always runs, so their tiles show even at zero.
    private static readonly PostVerificationKind[] CoreChecks =
    {
        PostVerificationKind.Overlap, PostVerificationKind.RapidCrossing, PostVerificationKind.MissingLeadIn,
    };

    private static readonly Color ClearAccent = Color.FromArgb(22, 128, 61);
    private static readonly Color WarningAccent = Color.FromArgb(194, 94, 0);

    private readonly Nest nest;
    private readonly Func<Nest, CancellationToken, Task<PostVerificationReport>> analyze;
    private readonly PostDestination destination;
    private readonly CancellationTokenSource cancellation = new();
    private PostVerificationReport report;
    private bool started;
    private bool analyzing;
    private bool closeRequested;

    public PostVerificationForm(Nest nest, IPostProcessor postProcessor = null,
        PostMachineValues machineValues = null, PostDestination destination = null)
        : this(nest, (value, token) => Task.Run(
            () => PostVerificationAnalyzer.AnalyzeForPost(value, postProcessor, token, machineValues), token),
            destination)
    { }

    internal PostVerificationForm(Nest nest,
        Func<Nest, CancellationToken, Task<PostVerificationReport>> analyze,
        PostDestination destination = null)
    {
        this.destination = destination;
        this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
        this.analyze = analyze ?? throw new ArgumentNullException(nameof(analyze));
        InitializeComponent();
        SetStatus(Status.Running, "Checking nest…",
            "Looking for overlaps, missing lead-ins and rapid crossings on every plate. " +
            "No CNC output has been written.");
        ShowEmpty("Findings will appear here when the checks finish.");
        ShowDestination();
    }

    /// <summary>The path to post to, chosen when the form closes with OK.</summary>
    public string OutputPath { get; private set; }

    /// <summary>The existing programs the user agreed to replace.</summary>
    public IReadOnlyList<string> Replaceable { get; private set; } = [];

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await VerifyAsync();
    }

    internal async Task VerifyAsync()
    {
        if (started)
            return;
        started = true;
        analyzing = true;
        try
        {
            var result = await analyze(nest, cancellation.Token);
            if (closeRequested || IsDisposed)
                return;
            report = result;
            ShowReport();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            closeRequested = true;
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                report = null;
                SetStatus(Status.Failed, "Verification failed — posting is blocked",
                    "The verification could not finish. Cancel, correct the problem, and try again."
                    + Environment.NewLine + ex.Message);
                ShowEmpty("No findings are available because the verification did not finish.");
            }
        }
        finally
        {
            analyzing = false;
            if (!IsDisposed)
            {
                UpdatePostPermission();
                if (closeRequested)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            }
        }
    }

    private void ShowReport()
    {
        var findings = report.Findings;
        if (!report.HasWarnings)
        {
            SetStatus(Status.Clear, "No warnings found",
                "Every plate passed these checks. You can continue posting.");
        }
        else if (findings.Any(finding => finding.Kind == PostVerificationKind.Incomplete))
        {
            SetStatus(Status.Warning, "Verification incomplete",
                "Some checks could not finish. Review every finding before deciding whether to post.");
        }
        else
        {
            var plates = findings.Where(finding => finding.PlateNumber > 0)
                .Select(finding => finding.PlateNumber).Distinct().Count();
            var headline = Plural(findings.Count, "warning")
                + (plates > 0 ? $" on {Plural(plates, "plate")}" : "");
            SetStatus(Status.Warning, headline, "Review every finding before deciding whether to post.");
        }

        BuildTiles();
        BuildList();
        acknowledgePanel.Visible = report.HasWarnings;
        acknowledgeBox.Enabled = report.HasWarnings;
        acknowledgeBox.Checked = false;
        postButton.Text = report.HasWarnings ? "Post Anyway" : "Continue Posting";
        copyButton.Enabled = true;
    }

    private void SetStatus(Status status, string headline, string detail)
    {
        var (back, fore, glyph) = status switch
        {
            Status.Clear => (Color.FromArgb(225, 244, 230), Color.FromArgb(20, 83, 45), ""),
            Status.Warning => (Color.FromArgb(255, 241, 208), Color.FromArgb(124, 63, 0), ""),
            Status.Failed => (Color.FromArgb(253, 228, 228), Color.FromArgb(145, 24, 24), ""),
            _ => (Color.FromArgb(230, 239, 250), Color.FromArgb(28, 70, 128), ""),
        };
        banner.BackColor = back;
        headlineLabel.ForeColor = fore;
        detailLabel.ForeColor = fore;
        statusIcon.ForeColor = fore;
        statusIcon.Text = glyph;
        headlineLabel.Text = headline;
        detailLabel.Text = detail;
        progressBar.Visible = status == Status.Running;
    }

    private void BuildTiles()
    {
        tilesPanel.SuspendLayout();
        tilesPanel.Controls.Clear();
        foreach (var (kind, label) in Categories)
        {
            var count = report.Findings.Count(finding => finding.Kind == kind);
            if (count == 0 && !CoreChecks.Contains(kind))
                continue;
            tilesPanel.Controls.Add(CreateTile(kind, label, count));
        }
        tilesPanel.ResumeLayout();
    }

    private Control CreateTile(PostVerificationKind kind, string label, int count)
    {
        var accent = count == 0 ? ClearAccent : WarningAccent;
        var tile = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            MinimumSize = new Size(118, 0),
            Margin = new Padding(3, 3, 8, 3),
            Padding = new Padding(10, 6, 10, 8),
            BackColor = count == 0 ? Color.FromArgb(242, 248, 244) : Color.FromArgb(255, 246, 228),
            Cursor = count == 0 ? Cursors.Default : Cursors.Hand,
            AccessibleName = $"{label}: {count}",
        };
        var number = new Label
        {
            AutoSize = true,
            Text = count == 0 ? "✓ 0" : count.ToString(),
            Font = new Font("Segoe UI Semibold", 16F, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = accent,
            Margin = new Padding(0),
        };
        var caption = new Label
        {
            AutoSize = true,
            Text = label,
            ForeColor = Color.FromArgb(70, 70, 70),
            Margin = new Padding(1, 0, 0, 0),
        };
        tile.Controls.Add(number, 0, 0);
        tile.Controls.Add(caption, 0, 1);
        if (count != 0)
        {
            EventHandler jump = (_, _) => SelectFirst(kind);
            tile.Click += jump;
            number.Click += jump;
            caption.Click += jump;
            number.Cursor = caption.Cursor = Cursors.Hand;
        }
        return tile;
    }

    private void BuildList()
    {
        findingsList.BeginUpdate();
        findingsList.Items.Clear();
        findingsList.Groups.Clear();
        foreach (var (kind, label) in Categories)
        {
            var findings = report.Findings.Where(finding => finding.Kind == kind).ToList();
            if (findings.Count == 0)
                continue;
            var group = new ListViewGroup($"{label} ({findings.Count})")
            {
                Name = kind.ToString(),
                CollapsedState = ListViewGroupCollapsedState.Expanded,
            };
            findingsList.Groups.Add(group);
            foreach (var finding in findings)
            {
                var item = new ListViewItem(new[]
                {
                    finding.PlateNumber == 0 ? "Post" : finding.PlateNumber.ToString(),
                    finding.PartNumber?.ToString() ?? "",
                    finding.OtherPartNumber?.ToString() ?? "",
                    finding.Message,
                }, group)
                {
                    Tag = finding,
                    ToolTipText = finding.Message,
                };
                findingsList.Items.Add(item);
            }
        }
        findingsList.EndUpdate();
        FitMessageColumn();

        if (report.HasWarnings)
        {
            findingsList.Visible = true;
            emptyLabel.Visible = false;
            findingDetailLabel.Visible = true;
            findingDetailLabel.Text = "Select a finding to read it in full.";
        }
        else
        {
            ShowEmpty("✓  Nothing to review.");
        }
    }

    private void ShowEmpty(string text)
    {
        findingsList.Visible = false;
        findingDetailLabel.Visible = false;
        emptyLabel.Text = text;
        emptyLabel.Visible = true;
    }

    private void SelectFirst(PostVerificationKind kind)
    {
        var item = findingsList.Items.Cast<ListViewItem>()
            .FirstOrDefault(candidate => ((PostVerificationFinding)candidate.Tag).Kind == kind);
        if (item == null)
            return;
        findingsList.SelectedItems.Clear();
        item.Selected = true;
        item.Focused = true;
        item.EnsureVisible();
        findingsList.Focus();
    }

    private void FindingsList_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (findingsList.SelectedItems.Count == 0 ||
            findingsList.SelectedItems[0].Tag is not PostVerificationFinding finding)
        {
            findingDetailLabel.Text = "Select a finding to read it in full.";
            return;
        }
        var where = finding.PlateNumber == 0 ? "Post processor" : $"Plate {finding.PlateNumber}";
        if (finding.PartNumber is { } part)
            where += $", part {part}";
        if (finding.OtherPartNumber is { } other)
            where += $" and part {other}";
        findingDetailLabel.Text = $"{where}: {finding.Message}";
    }

    private void FindingsList_Resize(object sender, EventArgs e) => FitMessageColumn();

    private void FitMessageColumn()
    {
        var used = plateColumn.Width + partColumn.Width + otherPartColumn.Width;
        messageColumn.Width = System.Math.Max(200,
            findingsList.ClientSize.Width - used - SystemInformation.VerticalScrollBarWidth);
    }

    private void CopyButton_Click(object sender, EventArgs e)
    {
        if (report != null)
            Clipboard.SetText(report.ToDisplayText());
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    // Checked again on every click; an enabled button alone is not consent enforcement.
    private bool CanPost => !analyzing && !closeRequested && report?.CanPost(acknowledgeBox.Checked) == true;

    private void UpdatePostPermission() => postButton.Enabled = elsewhereButton.Enabled = CanPost;

    private void AcknowledgeBox_CheckedChanged(object sender, EventArgs e) => UpdatePostPermission();

    private void PostButton_Click(object sender, EventArgs e)
    {
        if (!CanPost)
            return;
        if (destination == null)
            Accept(null, []);
        else if (destination.Machine == null)
            PostElsewhere();
        else
            PostToFolder();
    }

    private void ElsewhereButton_Click(object sender, EventArgs e)
    {
        if (CanPost && destination != null)
            PostElsewhere();
    }

    private void ChangeFolderButton_Click(object sender, EventArgs e) => PickFolder();

    private void FileNameBox_TextChanged(object sender, EventArgs e) => destination.FileName = fileNameBox.Text;

    // Enter would otherwise cancel the post while its name is being typed.
    private void FileNameBox_Enter(object sender, EventArgs e) => AcceptButton = null;

    private void FileNameBox_Leave(object sender, EventArgs e) => AcceptButton = cancelButton;

    private void ShowDestination()
    {
        destinationPanel.Visible = destination != null;
        elsewhereButton.Visible = changeFolderButton.Visible = destination?.Machine != null;
        if (destination == null)
            return;
        sendToLabel.Text = destination.Machine == null ? "Send to:" : $"Send to {destination.Machine.Name}:";
        fileNameBox.Text = destination.FileName;
        fileNameBox.TextChanged += FileNameBox_TextChanged;
        ShowFolder();
    }

    private void ShowFolder()
    {
        folderLabel.Text = destination.Folder
            ?? (destination.Machine == null
                ? "You pick the folder when you post."
                : "No folder yet. You pick it when you post, and it is remembered on this PC.");
        toolTip.SetToolTip(folderLabel, destination.Folder);
    }

    private void PostToFolder()
    {
        if (destination.Folder == null && !PickFolder())
            return;
        if (destination.Problem() is { } problem)
            ShowProblem(problem);
        else
            PostTo(destination.FilePath);
    }

    private void PostElsewhere()
    {
        if (AskFile(destination.FileName) is { } path)
            PostTo(path);
    }

    private bool PickFolder()
    {
        if (AskFolder(destination.Folder) is not { } folder)
            return false;
        if (!destination.ChangeFolder(folder))
            ShowProblem("This folder is used now, but it could not be remembered for next time.");
        ShowFolder();
        return true;
    }

    private void PostTo(string path)
    {
        var existing = destination.ExistingFiles(path);
        if (existing.Count == 0 || ConfirmReplace(existing))
            Accept(path, existing);
    }

    private void Accept(string path, IReadOnlyList<string> replaceable)
    {
        OutputPath = path;
        Replaceable = replaceable;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>Asks for the machine's folder; null when canceled.</summary>
    internal virtual string AskFolder(string current)
    {
        using var dialog = new FolderBrowserDialog
        {
            SelectedPath = current ?? "",
            UseDescriptionForTitle = true,
            Description = $"Send {destination.Machine.Name} programs to",
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    /// <summary>The save dialog's filter: the extension the post's programs are saved with.</summary>
    internal string FileFilter => $"CNC File (*{destination.Extension})|*{destination.Extension}";

    /// <summary>
    /// Asks where to save this one post; null when canceled. It never asks about replacing a file,
    /// because a post may write other names: <see cref="ConfirmReplace"/> covers them all.
    /// </summary>
    internal virtual string AskFile(string fileName)
    {
        using var dialog = new SaveFileDialog
        {
            Filter = FileFilter,
            FileName = fileName,
            OverwritePrompt = false,
        };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    internal virtual bool ConfirmReplace(IReadOnlyList<string> existing) =>
        MessageBox.Show(this,
            "Already in the folder, and may not have been sent to the machine yet:\n\n"
                + string.Join("\n", existing.Select(Path.GetFileName)) + "\n\nReplace?",
            "Replace Programs", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    internal virtual void ShowProblem(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (analyzing)
        {
            closeRequested = true;
            cancellation.Cancel();
            postButton.Enabled = elsewhereButton.Enabled = false;
            cancelButton.Enabled = false;
            SetStatus(Status.Running, "Canceling verification…",
                "Waiting for the running checks to stop. No CNC output has been written.");
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }
}
