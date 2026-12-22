using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenNest.Avalonia.Rendering;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Desktop;
using OpenNest.Desktop.Rendering;
using SkiaSharp;
using Vector = OpenNest.Geometry.Vector;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// Plan Cutting's Leads &amp; Tabs, as the WinForms Cutting Parameters dialog: the leads in a
    /// column of their own (Outside and Holes tabs, each with its lead-in and lead-out type, the
    /// type's fields and a preview of the leads on a sample part) beside the tab, cutout, mark,
    /// pierce, heat and head raise settings, with where they are saved above. OK returns the
    /// edited settings; Cancel, Esc or closing the window returns null.
    /// </summary>
    internal sealed class CuttingSettingsDialog : Window
    {
        private static readonly IBrush HintBrush = Brushes.Gray;

        // Wide enough beside the spinner for the WinForms format: up to 9999 with 4 decimals.
        private const double NumberBoxWidth = 170;

        // Whole degrees up to 90.
        private const double AngleIncrementBoxWidth = 120;

        private readonly CuttingSettingsValues values;
        private readonly LeadsColumn outside;
        private readonly LeadsColumn holes;
        private readonly CheckBox roundLeadInAngles = Check("RoundLeadInAngles",
            "Round lead-in angles to every");
        private readonly SpecBox leadInAngleIncrement;
        private readonly CheckBox supportTabs = Check("SupportTabs",
            "Add tabs to hold parts in the sheet");
        private readonly SpecBox tabSize;
        private readonly RadioButton tabSupportGrid = new()
        {
            Name = "TabSupportGrid",
            Content = "Tab parts the support grid can't hold level",
            GroupName = "TabMode",
        };
        private readonly RadioButton tabBySize = new()
        {
            Name = "TabBySize",
            Content = "Tab parts by size",
            GroupName = "TabMode",
        };
        private readonly SpecBox tabSizeMinWidth;
        private readonly SpecBox tabSizeMaxWidth;
        private readonly StackPanel tabOptions = new()
        {
            Spacing = 4,
            Margin = new Thickness(16, 0, 0, 0),
        };
        private readonly CheckBox sliceSlugs = Check("SliceSlugs",
            "Slice slugs the support grid can't hold level");
        private readonly ComboBox labelMode = new()
        {
            Name = "LabelMode",
            Width = 220,
            ItemsSource = new[] { "Off", "Part number", "Part number and bend groups" },
        };
        private readonly SpecBox bendLabelHeight;
        private readonly CheckBox grainMarks = Check("GrainMarks", "Etch the grain on drops");
        private readonly SpecBox pierceClearance;
        private readonly SpecBox pierceDiameter;
        private readonly SpecBox heatStartLimit;
        private readonly SpecBox longRapidRaise;
        private bool loading;

        private CuttingSettingsDialog(CuttingParameters parameters, bool machineLeads,
            string source, Units units, TemperatureUnit temperatureUnit)
        {
            Title = "Cutting Parameters";
            SizeToContent = SizeToContent.WidthAndHeight;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            values = new CuttingSettingsValues(temperatureUnit) { LengthUnits = units };
            values.Load(parameters);
            loading = true;

            var unit = UnitsHelper.GetShortString(units);
            outside = new LeadsColumn(this, ContourType.External,
                LeadOptions.For(machineLeads, ContourType.External), unit);
            holes = new LeadsColumn(this, ContourType.Internal,
                LeadOptions.For(machineLeads, ContourType.Internal), unit);
            leadInAngleIncrement = Box("LeadInAngleIncrement",
                CuttingSettingsValues.LeadInAngleIncrementSpec, AngleIncrementBoxWidth);
            tabSize = Box("TabSize", CuttingSettingsValues.TabSizeSpec);
            tabSizeMinWidth = Box("TabSizeMinWidth", CuttingSettingsValues.TabSizeMinWidthSpec);
            tabSizeMaxWidth = Box("TabSizeMaxWidth", CuttingSettingsValues.TabSizeMaxWidthSpec);
            bendLabelHeight = Box("BendLabelHeight", CuttingSettingsValues.BendLabelHeightSpec);
            pierceClearance = Box("PierceClearance", CuttingSettingsValues.PierceClearanceSpec);
            pierceDiameter = Box("PierceDiameter", CuttingSettingsValues.PierceDiameterSpec);
            heatStartLimit = Box("HeatStartLimit", values.HeatStartLimitSpec);
            longRapidRaise = Box("LongRapidRaise",
                CuttingSettingsValues.LongRapidRaiseDistanceSpec);
            bendLabelHeight.Changed += OnBendLabelHeightChanged;

            var leadTabs = new TabControl
            {
                Name = "LeadTabs",
                ItemsSource = new[]
                {
                    new TabItem { Header = "Outside", Content = outside.View },
                    new TabItem { Header = "Holes", Content = holes.View },
                },
            };
            ToolTip.SetTip(leadTabs, CuttingSettingsTips.LeadTabs);
            var leadsColumn = new StackPanel
            {
                Width = 400,
                Spacing = 4,
                Children =
                {
                    Section("Leads", first: true),
                    leadTabs,
                    Inline(roundLeadInAngles, leadInAngleIncrement.Box, Hint("°")),
                },
            };
            var optionsColumn = new StackPanel
            {
                Spacing = 4,
                Margin = new Thickness(20, 0, 0, 0),
                Children =
                {
                    Section("Tabs", first: true),
                    supportTabs,
                    tabOptions,
                    Section("Cutouts"),
                    sliceSlugs,
                    Section("Marks"),
                    Row("Etch part label:", labelMode),
                    Row("Bend letter size:", Inline(bendLabelHeight.Box, Hint("0 = auto"))),
                    grainMarks,
                    Section("Pierce"),
                    Row("Clearance from contour:", pierceClearance.Box),
                    Row("Pierce zone diameter:", Inline(pierceDiameter.Box, Hint("0 = off"))),
                    Section("Heat"),
                    Row($"Don't start above ({TemperatureRise.Symbol(temperatureUnit)} rise):",
                        Inline(heatStartLimit.Box, Hint("0 = off"))),
                    Section("Head raise"),
                    Row("Safety raise rapids over:", Inline(longRapidRaise.Box, Hint("0 = off"))),
                },
            };
            tabOptions.Children.Add(Row("Tab size:", tabSize.Box));
            tabOptions.Children.Add(tabSupportGrid);
            tabOptions.Children.Add(tabBySize);
            tabOptions.Children.Add(Row("Narrow side from:",
                Inline(tabSizeMinWidth.Box, Hint("to"), tabSizeMaxWidth.Box)));
            SetTips();

            var ok = new Button { Name = "Ok", Content = "OK", IsDefault = true, MinWidth = 80 };
            // OK with a value that cannot be saved names it and keeps the dialog open.
            var problem = new TextBlock
            {
                Name = "Problem",
                Foreground = Brushes.Firebrick,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 480,
                IsVisible = false,
            };
            ok.Click += (_, _) =>
            {
                ReadControls();
                var message = values.TryBuild(out var parameters);
                problem.Text = message;
                problem.IsVisible = message != null;
                if (message == null)
                    Close(parameters);
            };
            var cancel = new Button
            {
                Name = "Cancel",
                Content = "Cancel",
                IsCancel = true,
                MinWidth = 80
            };
            cancel.Click += (_, _) => Close(null);
            var columns = new StackPanel { Orientation = Orientation.Horizontal };
            columns.Children.Add(leadsColumn);
            columns.Children.Add(optionsColumn);
            var content = new StackPanel { Margin = new Thickness(12), Spacing = 6 };
            if (!string.IsNullOrEmpty(source))
                content.Children.Add(new TextBlock
                {
                    Name = "Source",
                    Text = source,
                    Foreground = HintBrush
                });
            content.Children.Add(columns);
            content.Children.Add(problem);
            content.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { ok, cancel },
            });
            Content = content;

            ShowValues();
            supportTabs.IsCheckedChanged += (_, _) =>
                tabOptions.IsEnabled = supportTabs.IsChecked == true;
            roundLeadInAngles.IsCheckedChanged += (_, _) =>
                leadInAngleIncrement.Box.IsEnabled = roundLeadInAngles.IsChecked == true;
            labelMode.SelectionChanged += (_, _) =>
            {
                values.LabelMode = SelectedLabelMode();
                bendLabelHeight.Box.IsEnabled = values.BendLabelHeightEnabled;
            };
            loading = false;
            UpdatePreviews();
            Closed += (_, _) =>
            {
                outside.DisposePreview();
                holes.DisposePreview();
            };

            // Esc cancels, as the WinForms dialog's Cancel button.
            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Escape)
                    return;
                e.Handled = true;
                Close(null);
            }, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }

        /// <summary>
        /// Shows <paramref name="parameters"/> for editing; the edited copy, or null for Cancel.
        /// </summary>
        /// <param name="machineLeads">Offers only the leads a machine thickness can hold.</param>
        /// <param name="source">Where the settings are saved, shown above them.</param>
        /// <param name="units">The nest's units, which set the bend letter size's minimum.</param>
        /// <param name="temperatureUnit">The Options unit the heat start limit is shown in.</param>
        public static Task<CuttingParameters> ShowAsync(Window owner, CuttingParameters parameters,
            bool machineLeads, string source, Units units, TemperatureUnit temperatureUnit) =>
            new CuttingSettingsDialog(parameters, machineLeads, source, units, temperatureUnit)
                .ShowDialog<CuttingParameters>(owner);

        private void ShowValues()
        {
            outside.Show(values.ExternalLeadIn, values.ExternalLeadOut);
            holes.Show(values.InternalLeadIn, values.InternalLeadOut);
            roundLeadInAngles.IsChecked = values.RoundLeadInAngles;
            leadInAngleIncrement.Value = values.LeadInAngleIncrement;
            leadInAngleIncrement.Box.IsEnabled = values.RoundLeadInAngles;
            supportTabs.IsChecked = values.SupportTabs;
            tabOptions.IsEnabled = values.SupportTabs;
            tabBySize.IsChecked = values.TabBySize;
            tabSupportGrid.IsChecked = !values.TabBySize;
            tabSize.Value = values.TabSize;
            tabSizeMinWidth.Value = values.TabSizeMinWidth;
            tabSizeMaxWidth.Value = values.TabSizeMaxWidth;
            sliceSlugs.IsChecked = values.SliceTippingSlugs;
            labelMode.SelectedIndex = (int)values.LabelMode;
            bendLabelHeight.Value = values.BendLabelHeight;
            bendLabelHeight.Box.IsEnabled = values.BendLabelHeightEnabled;
            grainMarks.IsChecked = values.EtchGrainMarks;
            pierceClearance.Value = values.PierceClearance;
            pierceDiameter.Value = values.PierceDiameter;
            heatStartLimit.Value = values.HeatStartLimit;
            longRapidRaise.Value = values.LongRapidRaiseDistance;
        }

        private void ReadControls()
        {
            values.ExternalLeadIn = outside.LeadIn;
            values.ExternalLeadOut = outside.LeadOut;
            values.InternalLeadIn = holes.LeadIn;
            values.InternalLeadOut = holes.LeadOut;
            values.RoundLeadInAngles = roundLeadInAngles.IsChecked == true;
            values.LeadInAngleIncrement = leadInAngleIncrement.Value;
            values.SupportTabs = supportTabs.IsChecked == true;
            values.TabBySize = tabBySize.IsChecked == true;
            values.TabSize = tabSize.Value;
            values.TabSizeMinWidth = tabSizeMinWidth.Value;
            values.TabSizeMaxWidth = tabSizeMaxWidth.Value;
            values.SliceTippingSlugs = sliceSlugs.IsChecked == true;
            values.LabelMode = SelectedLabelMode();
            values.EtchGrainMarks = grainMarks.IsChecked == true;
            values.PierceClearance = pierceClearance.Value;
            values.PierceDiameter = pierceDiameter.Value;
            values.HeatStartLimit = heatStartLimit.Value;
            values.LongRapidRaiseDistance = longRapidRaise.Value;
        }

        private CuttingParameters Build()
        {
            ReadControls();
            return values.Build();
        }

        // 0 is automatic; any other size is at least the smallest standard one (see
        // CuttingSettingsValues.BendLabelHeight). Showing the corrected value runs this again.
        private void OnBendLabelHeightChanged(object sender, EventArgs e)
        {
            if (loading)
                return;
            values.BendLabelHeight = bendLabelHeight.Value;
            if (bendLabelHeight.Value != values.BendLabelHeight)
                bendLabelHeight.Value = values.BendLabelHeight;
        }

        private void UpdatePreviews()
        {
            if (loading)
                return;
            var parameters = Build();
            outside.Preview(parameters);
            holes.Preview(parameters);
        }

        private void SetTips()
        {
            ToolTip.SetTip(roundLeadInAngles, CuttingSettingsTips.RoundLeadInAngles);
            ToolTip.SetTip(supportTabs, CuttingSettingsTips.SupportTabs);
            ToolTip.SetTip(tabSupportGrid, CuttingSettingsTips.TabSupportGrid);
            ToolTip.SetTip(tabBySize, CuttingSettingsTips.TabBySize);
            ToolTip.SetTip(tabSizeMinWidth.Box, CuttingSettingsTips.TabSizeRange);
            ToolTip.SetTip(tabSizeMaxWidth.Box, CuttingSettingsTips.TabSizeRange);
            ToolTip.SetTip(sliceSlugs, CuttingSettingsTips.SliceSlugs);
            ToolTip.SetTip(labelMode, CuttingSettingsTips.LabelMode);
            ToolTip.SetTip(bendLabelHeight.Box, CuttingSettingsTips.BendLabelHeight);
            ToolTip.SetTip(grainMarks, CuttingSettingsTips.GrainMarks);
            ToolTip.SetTip(pierceClearance.Box, CuttingSettingsTips.PierceClearance);
            ToolTip.SetTip(pierceDiameter.Box, CuttingSettingsTips.PierceDiameter);
            ToolTip.SetTip(heatStartLimit.Box, CuttingSettingsTips.HeatStartLimit);
            ToolTip.SetTip(longRapidRaise.Box, CuttingSettingsTips.LongRapidRaise);
        }

        // The list's order is PartLabelMode's.
        private PartLabelMode SelectedLabelMode() =>
            (PartLabelMode)System.Math.Max(0, labelMode.SelectedIndex);

        private SpecBox Box(string name, NumberSpec spec, double width = NumberBoxWidth)
        {
            var box = new SpecBox(name, spec, width);
            box.Changed += (_, _) => UpdatePreviews();
            return box;
        }

        private static CheckBox Check(string name, string text) => new()
        {
            Name = name,
            Content = text
        };

        private static Control Section(string title, bool first = false) => new Border
        {
            BorderBrush = Brush.Parse("#C8CDD2"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, first ? 4 : 12, 0, 4),
            Child = new TextBlock { Text = title, FontWeight = FontWeight.Bold },
        };

        private static Control Row(string label, Control input, bool bold = false)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("170,Auto") };
            var text = new TextBlock
            {
                Text = label,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(input, 1);
            grid.Children.Add(text);
            grid.Children.Add(input);
            return grid;
        }

        private static Control Inline(params Control[] controls)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var control in controls)
            {
                control.VerticalAlignment = VerticalAlignment.Center;
                panel.Children.Add(control);
            }
            return panel;
        }

        private static TextBlock Hint(string text) =>
            new()
            {
                Text = text,
                Foreground = HintBrush,
                VerticalAlignment = VerticalAlignment.Center
            };

        /// <summary>
        /// A number box as the WinForms ones: typed values are clipped to the range, and an
        /// emptied box keeps the last value it held.
        /// </summary>
        private sealed class SpecBox
        {
            private readonly NumberSpec spec;
            private decimal last;

            public SpecBox(string name, NumberSpec spec, double width)
            {
                this.spec = spec;
                last = spec.Minimum;
                Box = new NumericUpDown
                {
                    Name = name,
                    Minimum = spec.Minimum,
                    Maximum = spec.Maximum,
                    Increment = spec.Increment,
                    ClipValueToMinMax = true,
                    FormatString = "F" + spec.Decimals,
                    Value = last,
                    Width = width,
                    HorizontalContentAlignment = HorizontalAlignment.Right,
                };
                Box.ValueChanged += (_, e) =>
                {
                    // Emptied while typing: the last value stays.
                    if (e.NewValue is not { } value)
                        return;
                    last = System.Math.Clamp(value, spec.Minimum, spec.Maximum);
                    Changed?.Invoke(this, EventArgs.Empty);
                };
                Box.LostFocus += (_, _) => Box.Value ??= last;
            }

            public NumericUpDown Box { get; }

            public decimal Value
            {
                get => last;
                set => Box.Value = last = System.Math.Clamp(value, spec.Minimum, spec.Maximum);
            }

            /// <summary>Shows <paramref name="value"/> as the box can: clamped, the minimum when
            /// not finite.</summary>
            public void Load(double value) => Value = spec.Clamp(value);

            public event EventHandler Changed;
        }

        /// <summary>One contour type's lead-in and lead-out (WinForms <c>LeadsEditor</c>) and its
        /// preview.</summary>
        private sealed class LeadsColumn
        {
            private const int PreviewWidth = 340;
            private const int PreviewHeight = 150;

            private readonly CuttingSettingsDialog dialog;
            private readonly ContourType emphasis;
            private readonly LeadOptions options;
            private readonly string lengthUnit;
            private readonly ComboBox leadInType = new() { Width = 150 };
            private readonly ComboBox leadOutType = new() { Width = 150 };
            private readonly StackPanel leadInFields = new()
            {
                Spacing = 2,
                Margin = new Thickness(16, 0, 0, 0)
            };
            private readonly StackPanel leadOutFields = new()
            {
                Spacing = 2,
                Margin = new Thickness(16, 0, 0, 0)
            };
            private readonly Dictionary<string, SpecBox> leadInBoxes = new();
            private readonly Dictionary<string, SpecBox> leadOutBoxes = new();
            private readonly Image preview = new() { Width = PreviewWidth, Height = PreviewHeight };

            public LeadsColumn(CuttingSettingsDialog dialog, ContourType emphasis,
                LeadOptions options, string lengthUnit)
            {
                this.dialog = dialog;
                this.emphasis = emphasis;
                this.options = options;
                this.lengthUnit = lengthUnit;
                var prefix = emphasis == ContourType.External ? "Outside" : "Holes";
                leadInType.Name = prefix + "LeadInType";
                leadOutType.Name = prefix + "LeadOutType";
                preview.Name = prefix + "Preview";
                leadInType.SelectionChanged += (_, _) =>
                {
                    BuildFields(leadInFields, leadInBoxes,
                        LeadChoices.LeadInFields(leadInType.SelectedItem as string, options),
                        HasLead(leadInType));
                    dialog.UpdatePreviews();
                };
                leadOutType.SelectionChanged += (_, _) =>
                {
                    BuildFields(leadOutFields, leadOutBoxes,
                        LeadChoices.LeadOutFields(leadOutType.SelectedItem as string),
                        HasLead(leadOutType));
                    dialog.UpdatePreviews();
                };
                View = new StackPanel
                {
                    Spacing = 4,
                    Margin = new Thickness(6),
                    Children =
                    {
                        Row("Lead-in:", leadInType, bold: true),
                        leadInFields,
                        Row("Lead-out:", leadOutType, bold: true),
                        leadOutFields,
                        preview,
                    },
                };
            }

            public Control View { get; }

            public LeadIn LeadIn => LeadChoices.BuildLeadIn(
                leadInType.SelectedItem as string, key => Field(leadInBoxes, key));

            public LeadOut LeadOut => LeadChoices.BuildLeadOut(
                leadOutType.SelectedItem as string, key => Field(leadOutBoxes, key));

            public void Show(LeadIn leadIn, LeadOut leadOut)
            {
                var type = LeadChoices.TypeOf(leadIn);
                var offered = LeadChoices.LeadInTypes(options);
                leadInType.ItemsSource = LeadChoices.Offered(offered, type);
                leadInType.SelectedItem = type;
                SetFields(leadInBoxes, LeadChoices.Values(leadIn));
                leadOutType.ItemsSource = LeadChoices.LeadOutTypes;
                leadOutType.SelectedItem = LeadChoices.TypeOf(leadOut);
                SetFields(leadOutBoxes, LeadChoices.Values(leadOut));
            }

            /// <summary>Draws the whole plate's leads, this contour's strong and the other's
            /// faint.</summary>
            public void Preview(CuttingParameters parameters)
            {
                var old = preview.Source as IDisposable;
                preview.Source = LeadPreviewImage.Render(
                    parameters, emphasis, PreviewWidth, PreviewHeight, dialog.RenderScaling);
                old?.Dispose();
            }

            /// <summary>Frees the preview's bitmap once the dialog closed.</summary>
            public void DisposePreview()
            {
                var old = preview.Source as IDisposable;
                preview.Source = null;
                old?.Dispose();
            }

            private static double? Field(Dictionary<string, SpecBox> boxes, string key) =>
                boxes.TryGetValue(key, out var box) ? (double)box.Value : null;

            private static void SetFields(Dictionary<string, SpecBox> boxes,
                IReadOnlyDictionary<string, double> values)
            {
                foreach (var (key, value) in values)
                {
                    if (boxes.TryGetValue(key, out var box))
                        box.Load(value);
                }
            }

            private static bool HasLead(ComboBox type) =>
                type.SelectedItem is string selected && selected != LeadChoices.None;

            // As WinForms: the Feed % row comes last and keeps its value when the type changes;
            // with no lead it shows but takes no edits.
            private void BuildFields(StackPanel panel, Dictionary<string, SpecBox> boxes,
                IReadOnlyList<LeadField> fields, bool hasLead)
            {
                var feed = Field(boxes, LeadChoices.FeedPercent) ?? LeadFeed.Full;
                panel.Children.Clear();
                boxes.Clear();
                foreach (var field in fields)
                {
                    var box = new SpecBox(field.Key, field.Spec, NumberBoxWidth)
                    {
                        Value = field.Spec.Clamp(field.Default),
                    };
                    box.Changed += (_, _) => dialog.UpdatePreviews();
                    boxes[field.Key] = box;
                    panel.Children.Add(Row(field.Label,
                        Inline(box.Box, Hint(field.IsAngle ? "°" : lengthUnit))));
                }

                var prefix = emphasis == ContourType.External ? "Outside" : "Holes";
                var lead = panel == leadInFields ? "LeadIn" : "LeadOut";
                var feedBox = new SpecBox(prefix + lead + "Feed", LeadChoices.FeedPercentSpec,
                    NumberBoxWidth)
                {
                    Value = LeadChoices.FeedPercentSpec.Clamp(feed),
                };
                feedBox.Box.IsEnabled = hasLead;
                feedBox.Changed += (_, _) => dialog.UpdatePreviews();
                boxes[LeadChoices.FeedPercent] = feedBox;
                panel.Children.Add(Row("Feed:", Inline(feedBox.Box, Hint("%"))));
            }
        }
    }

    /// <summary>
    /// The lead preview's picture, drawn as the WinForms <c>LeadPreview</c> paints it: the
    /// <see cref="LeadPreviewSample"/> part with its hole, fitted 10 pixels inside, y up, the
    /// leads of <c>emphasis</c> strong and the other contour's faint, each with its pierce point.
    /// </summary>
    internal static class LeadPreviewImage
    {
        private const float Inset = 10;
        private static readonly SKColor MaterialColor = new(232, 236, 240);
        private static readonly SKColor ContourColor = new(70, 70, 70);
        private static readonly SKColor LeadColor = new(255, 69, 0);
        private static readonly SKColor FaintLeadColor = new(255, 69, 0, 110);

        public static Bitmap Render(CuttingParameters parameters, ContourType emphasis,
            int width, int height, double scaling)
        {
            var outsideReach = Reach(parameters.ExternalLeadIn, parameters.ExternalLeadOut,
                LeadPreviewSample.OutsideNormal, LeadPreviewSample.OutsideTurn);
            var holeReach = Reach(parameters.InternalLeadIn, parameters.InternalLeadOut,
                LeadPreviewSample.HoleNormal, LeadPreviewSample.HoleTurn);
            var sample = LeadPreviewSample.For(outsideReach, holeReach);

            using var material = new SKPath { FillType = SKPathFillType.EvenOdd };
            material.AddRect(new SKRect(0, 0, (float)sample.Width, (float)sample.Height));
            material.AddCircle((float)sample.HoleCenter.X, (float)sample.HoleCenter.Y,
                (float)sample.HoleRadius);
            using var outsideLeads = LeadPath(
                parameters.ExternalLeadIn, parameters.ExternalLeadOut, sample.OutsidePoint,
                LeadPreviewSample.OutsideNormal, LeadPreviewSample.OutsideTurn);
            using var holeLeads = LeadPath(
                parameters.InternalLeadIn, parameters.InternalLeadOut, sample.HolePoint,
                LeadPreviewSample.HoleNormal, LeadPreviewSample.HoleTurn);
            var outsidePierce = LeadPreviewSample.Pierce(
                parameters.ExternalLeadIn, sample.OutsidePoint,
                LeadPreviewSample.OutsideNormal, LeadPreviewSample.OutsideTurn);
            var holePierce = LeadPreviewSample.Pierce(
                parameters.InternalLeadIn, sample.HolePoint,
                LeadPreviewSample.HoleNormal, LeadPreviewSample.HoleTurn);

            var bounds = material.Bounds;
            foreach (var path in new[] { outsideLeads, holeLeads })
                if (path.PointCount > 0)
                    bounds = SKRect.Union(bounds, path.TightBounds);
            foreach (var point in new[] { outsidePierce, holePierce })
                bounds = SKRect.Union(bounds, PointRect(point));

            var pixelWidth = System.Math.Max(1, (int)System.Math.Round(width * scaling));
            var pixelHeight = System.Math.Max(1, (int)System.Math.Round(height * scaling));
            using var surface = SKSurface.Create(new SKImageInfo(
                pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.White);
            var viewWidth = width - 2 * Inset;
            var viewHeight = height - 2 * Inset;
            if (viewWidth > 0 && viewHeight > 0 && bounds.Width > 0 && bounds.Height > 0)
            {
                // Fit and center, flipping Y so the preview reads like the plate view.
                var scale = System.Math.Min(viewWidth / bounds.Width, viewHeight / bounds.Height);
                canvas.Scale((float)scaling);
                canvas.Translate(Inset + (viewWidth - bounds.Width * scale) / 2,
                    Inset + (viewHeight + bounds.Height * scale) / 2);
                canvas.Scale(scale, -scale);
                canvas.Translate(-bounds.Left, -bounds.Top);
                var pixel = 1 / scale;
                using (var fill = new SKPaint { IsAntialias = true, Color = MaterialColor })
                    canvas.DrawPath(material, fill);
                using (var outline = Stroke(ContourColor, 1.5f * pixel))
                    canvas.DrawPath(material, outline);
                var outsideStrong = emphasis == ContourType.External;
                DrawLeads(canvas, outsideLeads, outsidePierce, outsideStrong, pixel);
                DrawLeads(canvas, holeLeads, holePierce, !outsideStrong, pixel);
            }

            using var snapshot = surface.Snapshot();
            using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = new MemoryStream();
            png.SaveTo(stream);
            stream.Position = 0;
            return new Bitmap(stream);
        }

        private static void DrawLeads(SKCanvas canvas, SKPath leads, Vector pierce, bool strong,
            float pixel)
        {
            var color = strong ? LeadColor : FaintLeadColor;
            using (var pen = Stroke(color, (strong ? 2f : 1.25f) * pixel))
                canvas.DrawPath(leads, pen);
            using var brush = new SKPaint { IsAntialias = true, Color = color };
            canvas.DrawCircle((float)pierce.X, (float)pierce.Y, (strong ? 3f : 2f) * pixel, brush);
        }

        private static SKPaint Stroke(SKColor color, float width) => new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            Color = color,
            StrokeWidth = width,
        };

        // An empty rectangle at a point, to take into bounds.
        private static SKRect PointRect(Vector point) =>
            new((float)point.X, (float)point.Y, (float)point.X, (float)point.Y);

        // How far a contour's leads reach from their contour point.
        private static double Reach(LeadIn leadIn, LeadOut leadOut, double normal,
            RotationType turn)
        {
            using var path = LeadPath(leadIn, leadOut, Vector.Zero, normal, turn);
            var bounds = PointRect(LeadPreviewSample.Pierce(leadIn, Vector.Zero, normal, turn));
            if (path.PointCount > 0)
                bounds = SKRect.Union(bounds, path.TightBounds);
            return LeadPreviewSample.Reach(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        }

        private static SKPath LeadPath(LeadIn leadIn, LeadOut leadOut, Vector point,
            double normal, RotationType turn)
        {
            var program = LeadPreviewSample.LeadProgram(leadIn, leadOut, point, normal, turn);
            var figures = ProgramGeometry.Figures(
                program, ProgramGeometry.IsLeadLayer, bridgeTabs: false, out _);
            return SkiaFigures.ToPath(figures, SKPathFillType.Winding);
        }
    }
}
