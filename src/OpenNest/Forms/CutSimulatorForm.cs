using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.CNC.Thermal;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Desktop.Interaction;
using OpenNest.Support;
using NumericUpDown = OpenNest.Controls.NumericUpDown;

namespace OpenNest.Forms
{
    /// <summary>
    /// Playback controls for a <see cref="CutSimulationOverlay"/> on a nest's plate view. Follows
    /// the current plate and rebuilds the timeline when parts are added, removed or resequenced.
    /// While it is open the nest is view-only, as in Plan Cutting: the canvas pans and zooms and
    /// plates can be stepped through, but nothing that edits is enabled.
    /// </summary>
    public sealed class CutSimulatorForm : Form
    {
        private const int TrackResolution = 1000;
        private static readonly IReadOnlyList<double> Speeds = CutSimulationPlayback.Speeds;

        private readonly EditNestForm nestForm;
        private readonly CutSimulationOverlay overlay;
        private readonly Button restartButton, playButton, endButton;
        private readonly Button previousPartButton, previousContourButton, nextContourButton, nextPartButton;
        private readonly ComboBox speedBox;
        private readonly TrackBar trackBar;
        private readonly Label timeLabel, partLabel, drawingLabel, stateLabel;
        private readonly NumericUpDown feedBox, holeFeedBox, rapidBox, pierceBox;
        private readonly CheckBox skipEtchBox, skipPiercesBox;
        private readonly MachineConfig machine;
        private readonly CutTimeProcess process;
        // The exact values the rate boxes were filled with; a box rounds what it shows (see CutTimeEntry.Entered).
        private readonly decimal shownFeed, shownHoleFeed, shownRapid, shownPierce;
        private readonly Label machineLabel;
        private readonly ComboBox heatBox;
        private readonly NumericUpDown heatPowerBox;
        private readonly LinkLabel heatLabel;
        private readonly TabControl tabs;
        private readonly TableLayoutPanel jumps;
        private readonly ValidationInspectionScope scope;
        private Plate plate;
        private bool updatingTrack;
        private bool rebuildQueued;
        private readonly ToolTip tips;
        // The heat model shown, kept to show again when a rebuilt timeline has the same moves.
        private HeatEstimate heatEstimate;
        private HeatInput heatInput;
        private CancellationTokenSource heatRun;

        public CutSimulatorForm(EditNestForm nestForm)
        {
            this.nestForm = nestForm;
            overlay = nestForm.PlateView.CutSimulation;

            Text = "Cut Simulator";
            // Fixed size: the window fits its controls once and never follows the status text.
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            KeyPreview = true;
            MinimumSize = new Size(420, 0);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            restartButton = TransportButton("⏮", 44, 12f);
            playButton = TransportButton("▶", 80, 18f);
            endButton = TransportButton("⏭", 44, 12f);
            speedBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70, Anchor = AnchorStyles.Left };
            foreach (var speed in Speeds)
                speedBox.Items.Add(CutSimulationStatus.SpeedText(speed));
            speedBox.SelectedIndex = CutSimulationPlayback.DefaultSpeedIndex;

            previousPartButton = JumpButton("◀◀ Part");
            previousContourButton = JumpButton("◀ Cutout");
            nextContourButton = JumpButton("Cutout ▶");
            nextPartButton = JumpButton("Part ▶▶");
            // Four equal columns, inset in OnLoad so the row spans exactly the slider's track.
            jumps = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 4 };
            for (var i = 0; i < 4; i++)
                jumps.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            jumps.Controls.AddRange(new Control[] { previousPartButton, previousContourButton, nextContourButton, nextPartButton });

            var transport = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            transport.Controls.AddRange(new Control[]
            {
                restartButton,
                playButton,
                endButton,
                new Label { Text = "Speed", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(12, 0, 0, 0) },
                speedBox,
            });

            trackBar = new TrackBar
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                Height = 30,
                Maximum = TrackResolution,
                TickStyle = TickStyle.None,
                LargeChange = TrackResolution / 20,
                SmallChange = 1,
            };

            // One labeled row per value, each spanning the window, so the status never widens
            // it. Drawing names get two lines; longer ones trim and show in full on hover.
            timeLabel = StatusValue(1);
            timeLabel.Font = new Font(Font, FontStyle.Bold);
            partLabel = StatusValue(1);
            drawingLabel = StatusValue(2);
            stateLabel = StatusValue(1);
            heatBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Anchor = AnchorStyles.Left };
            heatBox.Items.AddRange(new object[] { "Off", "Now", "Peak so far" });
            heatBox.SelectedIndex = 0;
            heatLabel = new BufferedLinkLabel
            {
                AutoSize = false,
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Width = 40,
                Height = Font.Height * 2 + 2,
                Margin = new Padding(3, 2, 3, 2),
                LinkArea = new LinkArea(0, 0),
            };
            heatLabel.LinkClicked += async (_, _) =>
            {
                await nestForm.ShowNestInfoEditorAsync();
                if (!IsDisposed)
                    Rebuild();
            };
            var status = StatusTable();
            status.Controls.AddRange(new Control[]
            {
                StatusCaption("Part"), partLabel,
                StatusCaption("Drawing"), drawingLabel,
                StatusCaption("Motion"), stateLabel,
                StatusCaption("Heat"), heatBox,
            });
            status.Controls.Add(heatLabel);
            status.SetColumnSpan(heatLabel, 2);

            // The time stays in view on both tabs, so a new feed's effect shows as it is typed.
            var timeRow = StatusTable();
            timeRow.Controls.AddRange(new Control[] { StatusCaption("Time"), timeLabel });

            // The inputs live on their own tab; the machine is the nest's (Nest > Machine).
            var units = nestForm.Nest.Units;
            var rateSuffix = " " + UnitsHelper.GetShortTimeUnitPair(units);
            // The rates the machine sets for the nest's thickness fill the boxes in place of the saved ones.
            machine = MachineSettings.FindMachine(nestForm.Nest.Machine);
            process = CutTimeProcess.For(machine, nestForm.Nest);
            var saved = SavedCutParameters.Load(nestForm.Nest, machine);
            machineLabel = new Label
            {
                Text = machine?.Name ?? "None (full speed)",
                AutoSize = true,
                Margin = new Padding(3, 7, 3, 3),
                Anchor = AnchorStyles.Left,
            };
            feedBox = NewNumber(saved.Feedrate, CutTimeEntry.MinimumRate, CutTimeEntry.MaximumRate, 0, rateSuffix);
            holeFeedBox = NewNumber(saved.HoleFeedrate ?? saved.Feedrate, CutTimeEntry.MinimumRate,
                CutTimeEntry.MaximumRate, 0, rateSuffix);
            rapidBox = NewNumber(saved.RapidTravelRate, CutTimeEntry.MinimumRate, CutTimeEntry.MaximumRate, 0, rateSuffix);
            pierceBox = NewNumber(saved.PierceTime.TotalSeconds, 0, CutTimeEntry.MaximumPierce, 1, " s");
            (shownFeed, shownHoleFeed, shownRapid, shownPierce) = (feedBox.Value, holeFeedBox.Value, rapidBox.Value, pierceBox.Value);
            heatPowerBox = NewNumber(1000m, 50, 20000, 0, " W");
            heatPowerBox.Increment = 100;
            skipEtchBox = new CheckBox
            {
                Text = "Skip etch-only contours",
                Checked = saved.SkipScribe,
                AutoSize = true,
                Margin = new Padding(3, 6, 3, 3),
            };
            skipPiercesBox = new CheckBox
            {
                Text = "Skip pierces in playback",
                Checked = Properties.Settings.Default.CutSimulatorSkipPierces,
                AutoSize = true,
                Margin = new Padding(3, 6, 3, 3),
            };
            var settings = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, Padding = new Padding(3, 6, 3, 3) };
            settings.Controls.Add(RateLabel("Machine"));
            settings.Controls.Add(machineLabel);
            settings.SetColumnSpan(machineLabel, 3);
            settings.Controls.AddRange(new Control[]
            {
                RateLabel("Outside feed"), feedBox,
                RateLabel("Hole feed"), holeFeedBox,
                RateLabel("Rapid"), rapidBox,
                RateLabel("Pierce"), pierceBox,
                RateLabel("Heat input"), heatPowerBox,
            });
            settings.Controls.Add(skipEtchBox);
            settings.SetColumnSpan(skipEtchBox, 2);
            settings.Controls.Add(skipPiercesBox);
            settings.SetColumnSpan(skipPiercesBox, 2);
            if (process != null)
            {
                // Wraps rather than widening the Settings tab.
                var processLabel = new Label
                {
                    Name = "processLabel",
                    Text = process.Note,
                    AutoSize = true,
                    MaximumSize = new Size(LogicalToDeviceUnits(380), 0),
                    Margin = new Padding(3, 6, 3, 3),
                };
                settings.Controls.Add(processLabel);
                settings.SetColumnSpan(processLabel, 4);
            }

            status.Padding = new Padding(3, 6, 3, 3);
            tabs = new TabControl { Dock = DockStyle.Fill, Margin = new Padding(3, 6, 3, 3) };
            tabs.TabPages.AddRange(new[] { NewTabPage("Status", status), NewTabPage("Settings", settings) });

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                Padding = new Padding(6),
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            // The timeline leads, as in a media player; the buttons that drive it sit below.
            layout.Controls.Add(trackBar);
            layout.Controls.Add(timeRow);
            layout.Controls.Add(transport);
            layout.Controls.Add(jumps);
            layout.Controls.Add(tabs);
            Controls.Add(layout);

            restartButton.Click += (_, _) => overlay.Step(p => p.Restart());
            endButton.Click += (_, _) => overlay.Step(p => p.End());
            playButton.Click += (_, _) => TogglePlay();
            previousPartButton.Click += (_, _) => overlay.Step(p => p.PreviousPart());
            previousContourButton.Click += (_, _) => overlay.Step(p => p.PreviousContour());
            nextContourButton.Click += (_, _) => overlay.Step(p => p.NextContour());
            nextPartButton.Click += (_, _) => overlay.Step(p => p.NextPart());
            speedBox.SelectedIndexChanged += (_, _) => overlay.Speed = Speeds[speedBox.SelectedIndex];
            trackBar.Scroll += (_, _) => Seek();
            feedBox.ValueChanged += (_, _) => Rebuild();
            holeFeedBox.ValueChanged += (_, _) => Rebuild();
            skipEtchBox.CheckedChanged += (_, _) => Rebuild();
            skipPiercesBox.CheckedChanged += (_, _) => overlay.Playback.SkipPierces = skipPiercesBox.Checked;
            rapidBox.ValueChanged += (_, _) => Rebuild();
            pierceBox.ValueChanged += (_, _) => Rebuild();
            heatBox.SelectedIndexChanged += (_, _) =>
            {
                overlay.HeatMode = (HeatView)heatBox.SelectedIndex;
                Rebuild();
            };
            heatPowerBox.ValueChanged += (_, _) => Rebuild();

            tips = new ToolTip();
            tips.SetToolTip(restartButton, "Restart");
            tips.SetToolTip(playButton, "Play / pause (Space)");
            tips.SetToolTip(endButton, "Jump to end");
            tips.SetToolTip(previousPartButton, "Back to the start of this part, or the part before (Page Up)");
            tips.SetToolTip(previousContourButton, "Back to the start of this cutout or perimeter, or the one before (Ctrl+Left)");
            tips.SetToolTip(nextContourButton, "Next cutout or perimeter (Ctrl+Right)");
            tips.SetToolTip(nextPartButton, "Next part (Page Down)");
            tips.SetToolTip(feedBox, "Feed for outside contours and cut-offs");
            tips.SetToolTip(holeFeedBox, "Feed for holes and other interior contours");
            tips.SetToolTip(skipEtchBox, "Leave out contours that only etch, as the CI Fiber post does by default");
            tips.SetToolTip(skipPiercesBox, "Play past each pierce so the torch keeps moving; the time still counts it");
            tips.SetToolTip(machineLabel, "The nest's machine, whose acceleration limits time the moves (Nest > Machine)");
            tips.SetToolTip(heatBox, "Estimated heat in the sheet: now, or the hottest each area has been so far");
            tips.SetToolTip(heatPowerBox, "Torch power that stays in the sheet as heat (an estimate; most of the beam leaves with the melt)");
            tips.SetToolTip(trackBar, "Drag to scrub through the cut (Left/Right step one move), or click the plate to jump to when the torch passes there");

            overlay.Speed = Speeds[speedBox.SelectedIndex];
            overlay.Playback.SkipPierces = skipPiercesBox.Checked;
            overlay.Changed += Overlay_Changed;
            nestForm.PlateChanged += NestForm_PlateChanged;
            nestForm.FormClosed += NestForm_FormClosed;
            AttachPlate(nestForm.PlateView.Plate);
            Rebuild();

            scope = new ValidationInspectionScope(nestForm, Close, nestForm.PlateNavigation);
            nestForm.PlateView.InspectionCloseRequested = Close;
        }

        internal static decimal Entered(NumericUpDown box, decimal shown) =>
            CutTimeEntry.Entered(box.Value, shown, box.DecimalPlaces);

        internal static NumericUpDown NewNumber(double value, decimal min, decimal max, int decimals, string suffix) =>
            NewNumber(CutTimeEntry.Clamp(value, min, max), min, max, decimals, suffix);

        private static NumericUpDown NewNumber(decimal value, decimal min, decimal max, int decimals, string suffix) =>
            new()
            {
                Minimum = min,
                Maximum = max,
                DecimalPlaces = decimals,
                Increment = decimals == 0 ? 10 : 0.1m,
                Value = System.Math.Clamp(value, min, max),
                Suffix = suffix,
                Width = 110,
            };

        private static Button TransportButton(string glyph, int width, float fontSize) =>
            new()
            {
                Text = glyph,
                AutoSize = false,
                Size = new Size(width, 40),
                Font = new Font("Segoe UI Symbol", fontSize),
                Anchor = AnchorStyles.Left,
            };

        // Stretched across an equal column; a fixed height so the row never grows to fill.
        private static Button JumpButton(string text)
        {
            var button = new Button { Text = text, AutoSize = false, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            button.Size = new Size(80, button.GetPreferredSize(Size.Empty).Height);
            return button;
        }

        private static TableLayoutPanel StatusTable()
        {
            var table = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        private static TabPage NewTabPage(string text, Control content)
        {
            var page = new TabPage(text) { UseVisualStyleBackColor = true };
            content.Dock = DockStyle.Top;
            page.Controls.Add(content);
            return page;
        }

        // A tab control never sizes to its pages, so once the handle exists (and DPI scaling is
        // done) it is given room for the larger page. Fixed after that: switching tabs or new
        // status text never resizes the window.
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var inner = tabs.DisplayRectangle.Size;
            var chrome = tabs.Size - inner;
            var width = 0;
            var height = 0;
            foreach (TabPage page in tabs.TabPages)
            {
                var size = page.Controls[0].GetPreferredSize(new Size(inner.Width, 0));
                width = System.Math.Max(width, size.Width);
                height = System.Math.Max(height, size.Height);
            }
            tabs.MinimumSize = new Size(width + chrome.Width, height + chrome.Height);
            tabs.Height = tabs.MinimumSize.Height;
            AlignJumpsToTrack();
            trackBar.SizeChanged += (_, _) => AlignJumpsToTrack();
        }

        // Insets the jump row so its outer button edges meet the ends of the slider's track line.
        private void AlignJumpsToTrack()
        {
            if (!trackBar.IsHandleCreated)
                return;
            var channel = new NativeRect();
            SendMessage(trackBar.Handle, TbmGetChannelRect, IntPtr.Zero, ref channel);
            var start = trackBar.PointToScreen(new Point(channel.Left, 0)).X;
            var end = trackBar.PointToScreen(new Point(channel.Right, 0)).X;
            var row = jumps.RectangleToScreen(jumps.ClientRectangle);
            var margin = previousPartButton.Margin.Left;
            var left = System.Math.Max(0, start - row.Left - margin);
            var right = System.Math.Max(0, row.Right - end - margin);
            if (jumps.Padding.Left != left || jumps.Padding.Right != right)
                jumps.Padding = new Padding(left, 0, right, 0);
        }

        private const int TbmGetChannelRect = 0x0400 + 26;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref NativeRect lParam);

        private static Label StatusCaption(string text) =>
            new() { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(3, 2, 8, 2) };

        // Fixed height so changing text never resizes the window.
        private Label StatusValue(int lines) =>
            new BufferedLabel
            {
                AutoSize = false,
                AutoEllipsis = true,
                Dock = DockStyle.Fill,
                Width = 40,
                Height = Font.Height * lines + 2,
                Margin = new Padding(3, 2, 3, 2),
            };

        private static Label RateLabel(string text) =>
            new() { Text = text, AutoSize = true, Margin = new Padding(3, 7, 0, 0), Anchor = AnchorStyles.Left };

        private CutParameters GetCutParameters() =>
            CutTimeEntry.Parameters(Entered(feedBox, shownFeed), Entered(holeFeedBox, shownHoleFeed),
                Entered(rapidBox, shownRapid), Entered(pierceBox, shownPierce),
                skipEtchBox.Checked, nestForm.Nest.Units, machine, process?.EtchFeedrate);

        private void Rebuild()
        {
            if (plate == null)
            {
                overlay.Clear();
                return;
            }
            overlay.Load(CutSimulation.Build(plate, GetCutParameters()));
            LoadHeat();
        }

        // Everything the model is built from, apart from the timeline.
        private sealed record HeatInput(double Length, double Width, SheetOutline Outline, int Quadrant,
            string CommonLineParts, ThermalMaterial Material, double Thickness, Units Units, double Power, SupportBed SupportBed);

        // Runs the whole cut off the UI thread to color the layer, then shows it.
        private void LoadHeat()
        {
            heatRun?.Cancel();
            heatRun = null;
            SetHeatText("");
            tips.SetToolTip(heatLabel, null);
            overlay.HeatNotice = null;
            if (heatBox.SelectedIndex == 0 || overlay.Simulation == null)
                return;

            var nest = nestForm.Nest;
            if (!(nest.Thickness > 0))
            {
                ShowHeatProblem(NoThicknessNotice, SetThicknessLink);
                return;
            }

            var sheet = new HeatSheet(plate, nest.Units);
            var input = new HeatInput(sheet.Bounds.Length, sheet.Bounds.Width, sheet.Outline, sheet.Quadrant,
                sheet.CommonLineParts, MachineSettings.ThermalMaterialFor(nest),
                nest.Thickness, nest.Units, (double)heatPowerBox.Value, plate.SupportBed);
            if (input == heatInput && HeatEstimate.SameMoves(heatEstimate.Heat.Simulation, overlay.Simulation))
            {
                ShowHeat();
                return;
            }

            ReleaseHeat();
            SetHeatText("Estimating heat…");
            heatRun = new CancellationTokenSource();
            EstimateHeat(sheet, overlay.Simulation, input, heatRun.Token);
        }

        private async void EstimateHeat(HeatSheet sheet, CutSimulation simulation, HeatInput input,
            CancellationToken cancellationToken)
        {
            HeatEstimate estimate;
            try
            {
                estimate = await Task.Run(() => HeatEstimate.Run(sheet, simulation,
                    new ThermalParameters
                    {
                        Material = input.Material,
                        Thickness = input.Thickness,
                        Units = input.Units,
                        AbsorbedPower = input.Power,
                        SupportBed = input.SupportBed,
                    },
                    cancellationToken), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested && !IsDisposed)
                    ShowHeatProblem($"Could not estimate heat: {ex.Message}", null);
                return;
            }

            // A newer run, or a closed window, makes this one worthless.
            if (cancellationToken.IsCancellationRequested || IsDisposed)
                return;
            heatEstimate = estimate;
            heatInput = input;
            ShowHeat();
        }

        private void ShowHeat()
        {
            var heat = heatEstimate.Heat;
            overlay.LoadHeat(heat, heatEstimate.Scale);
            overlay.TemperatureUnit = TemperatureRise.Parse(Properties.Settings.Default.TemperatureUnit);
            var cooling = !heat.UsesSupportBed ? "cooled by air only (no support bed)"
                : heatInput.SupportBed is SupportSlats ? "cooled by air and slats" : "cooled by air and the support grid";
            var red = TemperatureRise.Format(heatEstimate.Scale, overlay.TemperatureUnit);
            heatScaleText = $"{heatInput.Material.Name}, {cooling}; red is {red} or more above ambient";
            var units = heatInput.Units == Units.Millimeters ? "mm" : "in";
            tips.SetToolTip(heatLabel, $"{heat.CellSize:0.####} {units} cells");
            UpdateHeatLabel(force: true);
        }

        internal const string NoThicknessNotice = "The nest has no thickness, so heat cannot be estimated.";
        private const string SetThicknessLink = "Set thickness…";

        // Plain status text in the usual color, with no link.
        private void SetHeatText(string text)
        {
            heatLabel.ForeColor = SystemColors.ControlText;
            heatLabel.Text = text;
            heatLabel.LinkArea = new LinkArea(0, 0);
        }

        // Why the asked-for heat layer is missing, in warning red here and boxed on the plate,
        // with a link that fixes it when there is one.
        private void ShowHeatProblem(string message, string link)
        {
            heatLabel.ForeColor = Color.Firebrick;
            heatLabel.Text = link == null ? message : $"{message} {link}";
            heatLabel.LinkArea = link == null ? new LinkArea(0, 0) : new LinkArea(message.Length + 1, link.Length);
            overlay.HeatNotice = message;
        }

        private void ReleaseHeat()
        {
            heatEstimate = null;
            heatInput = null;
        }

        private string heatScaleText = "";

        // While playing, the hottest temperature would change every frame, too fast to read.
        private const long HeatLabelIntervalMs = 1000;
        private long heatLabelUpdatedAt;

        private void UpdateHeatLabel(bool force = false)
        {
            if (overlay.Heat == null || heatBox.SelectedIndex == 0)
                return;
            var now = Environment.TickCount64;
            if (!force && overlay.IsPlaying && now - heatLabelUpdatedAt < HeatLabelIntervalMs)
                return;
            heatLabelUpdatedAt = now;
            if (!overlay.AdvanceHeat(overlay.Time))
                return;
            var heat = overlay.Heat;
            var values = heatBox.SelectedIndex == 2 ? heat.Peaks : heat.Temperatures;
            var hottest = heat.HottestCell(values);
            var hottestNow = hottest < 0 ? 0 : values[hottest];
            var hottestText = TemperatureRise.Format(hottestNow, overlay.TemperatureUnit);
            SetHeatText($"Hottest {hottestText} (estimated)\n{heatScaleText}");
        }

        private void AttachPlate(Plate value)
        {
            if (plate != null)
            {
                plate.PartAdded -= Plate_PartsChanged;
                plate.PartRemoved -= Plate_PartsChanged;
                plate.PartsReordered -= Plate_PartsChanged;
            }

            plate = value;

            if (plate != null)
            {
                plate.PartAdded += Plate_PartsChanged;
                plate.PartRemoved += Plate_PartsChanged;
                plate.PartsReordered += Plate_PartsChanged;
            }
        }

        // A fill adds parts one at a time; rebuild once after the batch.
        private void Plate_PartsChanged(object sender, EventArgs e)
        {
            if (rebuildQueued || !IsHandleCreated)
                return;
            rebuildQueued = true;
            BeginInvoke(() =>
            {
                rebuildQueued = false;
                if (!IsDisposed)
                    Rebuild();
            });
        }

        private void NestForm_PlateChanged(object sender, EventArgs e)
        {
            if (nestForm.PlateView.Plate == plate)
                return;
            AttachPlate(nestForm.PlateView.Plate);
            overlay.Pause();
            overlay.Clear();
            Rebuild();
        }

        private void NestForm_FormClosed(object sender, FormClosedEventArgs e) => Close();

        // Parts may have moved since the timeline was built; moves raise no plate event.
        private void TogglePlay() => overlay.Step(p => p.TogglePlay(Rebuild));

        private void Seek()
        {
            if (updatingTrack || overlay.Simulation == null)
                return;
            overlay.Step(p => p.Seek((double)trackBar.Value / TrackResolution));
        }

        private void StepMove(int direction) => overlay.Step(p => p.StepMove(direction));

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (ActiveControl is not System.Windows.Forms.NumericUpDown and not ComboBox)
            {
                switch (keyData)
                {
                    case Keys.Escape:
                        Close();
                        return true;
                    case Keys.Space:
                        TogglePlay();
                        return true;
                    case Keys.Control | Keys.Right:
                        overlay.Step(p => p.NextContour());
                        return true;
                    case Keys.Control | Keys.Left:
                        overlay.Step(p => p.PreviousContour());
                        return true;
                    case Keys.PageDown:
                        overlay.Step(p => p.NextPart());
                        return true;
                    case Keys.PageUp:
                        overlay.Step(p => p.PreviousPart());
                        return true;
                    case Keys.Right:
                        StepMove(1);
                        return true;
                    case Keys.Left:
                        StepMove(-1);
                        return true;
                    case Keys.Home:
                        overlay.Step(p => p.Restart());
                        return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void Overlay_Changed(object sender, EventArgs e)
        {
            if (IsDisposed)
                return;

            var sim = overlay.Simulation;
            playButton.Text = overlay.IsPlaying ? "⏸" : "▶";

            var status = CutSimulationStatus.For(overlay.Playback, plate, nestForm.Nest.Units);
            timeLabel.Text = status.Time;
            partLabel.Text = status.Part;
            drawingLabel.Text = status.Drawing;
            stateLabel.Text = status.Motion;
            UpdateHeatLabel();
            SetTrack(sim is { Steps.Count: > 0 } && sim.TotalTime > TimeSpan.Zero
                ? (int)System.Math.Round(TrackResolution * (overlay.Time / sim.TotalTime))
                : 0);
        }

        private void SetTrack(int value)
        {
            updatingTrack = true;
            trackBar.Value = System.Math.Clamp(value, trackBar.Minimum, trackBar.Maximum);
            updatingTrack = false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SavedCutParameters.Save(GetCutParameters(), process, machine);
            Properties.Settings.Default.CutSimulatorSkipPierces = skipPiercesBox.Checked;
            Properties.Settings.Default.Save();
            overlay.Playback.SkipPierces = false;

            overlay.Changed -= Overlay_Changed;
            heatRun?.Cancel();
            nestForm.PlateChanged -= NestForm_PlateChanged;
            nestForm.FormClosed -= NestForm_FormClosed;
            AttachPlate(null);
            if (!nestForm.PlateView.IsDisposed)
            {
                overlay.Clear();
                nestForm.PlateView.InspectionCloseRequested = null;
            }
            ReleaseHeat();

            base.OnFormClosed(e);

            // Unlock after the editor has forgotten this form, then finish a close it held up.
            scope.Dispose();
            scope.ResumeHostClose();
        }

        // Playback rewrites the status every frame; a plain label erases before it redraws, so it flashes.
        private sealed class BufferedLabel : Label
        {
            public BufferedLabel()
            {
                DoubleBuffered = true;
            }
        }

        private sealed class BufferedLinkLabel : LinkLabel
        {
            public BufferedLinkLabel()
            {
                DoubleBuffered = true;
            }
        }
    }
}
