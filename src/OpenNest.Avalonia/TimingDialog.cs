using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Forms;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// Nest &gt; Calculate Cut Time, as the WinForms window: the nest's cut time with a bar splitting
    /// it by kind of motion, the values it was timed with on the left, and tables by kind, drawing,
    /// plate and part, each copyable as tab-separated text. It opens timed with the nest's machine;
    /// the boxes override the rates and the times follow, and Reset puts back the values it opened
    /// with. Rates the machine supplies are never saved over; the others are remembered on closing.
    /// </summary>
    internal sealed class TimingDialog : Window
    {
        private readonly TabControl tabs;
        private readonly TextBlock cutTime = new() { Name = "CutTime", FontSize = 26, FontWeight = FontWeight.Bold };
        private readonly TextBlock scope = new()
        {
            Name = "Scope",
            Foreground = Brushes.Gray,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 5),
        };
        private readonly Grid splitBar = new() { Name = "SplitBar", Height = 14, ColumnSpacing = 2 };
        private readonly StackPanel figures = new() { Name = "Figures", Spacing = 6 };
        private readonly Nest nest;
        private readonly MachineConfig machine;
        private readonly CutTimeProcess process;
        private readonly CutParameters defaults;
        private readonly NumberField feed, holeFeed, rapid, pierce;
        private readonly CheckBox skipEtch;
        // Timing a large nest takes a moment, so a run of changes is timed once it settles.
        private readonly DispatcherTimer recalculate = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private (IReadOnlyList<string> Columns, IReadOnlyList<CutTimeRow> Rows)[] tables = [];
        private CutTimeReport report;
        // The tabs whose tables show an earlier report; each is built when it is opened.
        private readonly HashSet<int> stale = [];

        private TimingDialog(Nest nest, MachineConfig machine, bool saveSettings)
        {
            this.nest = nest;
            this.machine = machine;
            process = CutTimeProcess.For(machine, nest);
            defaults = CutTimeSettingsFile.Read().ToCutParameters(nest, machine);
            Title = $"Cut Time - {nest.Name}";
            Width = 1028;
            Height = 620;
            MinWidth = 620;
            MinHeight = 420;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            tabs = new TabControl
            {
                Name = "Tabs",
                ItemsSource = new[] { "Breakdown", "Drawings", "Plates", "Parts" }.Select(h => new TabItem { Header = h }).ToList(),
                SelectedIndex = 0,
            };

            var rate = UnitsHelper.GetShortTimeUnitPair(nest.Units);
            feed = new NumberField("Feed", defaults.Feedrate, CutTimeEntry.MinimumRate, CutTimeEntry.MaximumRate, 0, rate, unitWidth: 44);
            holeFeed = new NumberField("HoleFeed", defaults.HoleFeedrate ?? defaults.Feedrate, CutTimeEntry.MinimumRate,
                CutTimeEntry.MaximumRate, 0, rate, unitWidth: 44);
            rapid = new NumberField("Rapid", defaults.RapidTravelRate, CutTimeEntry.MinimumRate, CutTimeEntry.MaximumRate, 0, rate, unitWidth: 44);
            pierce = new NumberField("Pierce", defaults.PierceTime.TotalSeconds, 0, CutTimeEntry.MaximumPierce, 1, "s", unitWidth: 44);
            skipEtch = new CheckBox { Name = "SkipEtch", Content = "Skip etch-only contours", IsChecked = defaults.SkipScribe };
            foreach (var field in new[] { feed, holeFeed, rapid, pierce })
                field.Changed += (_, _) => RecalculateSoon();
            skipEtch.IsCheckedChanged += (_, _) => RecalculateSoon();
            recalculate.Tick += (_, _) => Recalculate();

            var copy = new Button { Name = "Copy", Content = "Copy", MinWidth = 80 };
            copy.Click += async (_, _) =>
            {
                var index = tabs.SelectedIndex;
                if (index < 0 || index >= tables.Length || GetTopLevel(this)?.Clipboard is not { } clipboard)
                    return;
                if (recalculate.IsEnabled)
                    Recalculate();
                await clipboard.SetTextAsync(CutTimeReport.ToTabSeparated(tables[index].Columns, tables[index].Rows));
            };

            tabs.SelectionChanged += (_, _) => ShowSelectedTable();

            var close = new Button
            {
                Name = "Close",
                Content = "Close",
                IsCancel = true,
                MinWidth = 80,
            };
            close.Click += (_, _) => Close();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0),
            };
            buttons.Children.Add(copy);
            buttons.Children.Add(close);

            var panel = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            panel.Children.Add(buttons);
            var header = Header();
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            var summary = new ScrollViewer { Content = Settings(), Width = 290, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(summary, Dock.Left);
            panel.Children.Add(summary);
            panel.Children.Add(tabs);
            Content = panel;
            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Escape)
                    return;
                e.Handled = true;
                Close();
            }, RoutingStrategies.Tunnel);
            Closed += (_, _) =>
            {
                recalculate.Stop();
                if (saveSettings)
                    CutTimeSettingsFile.Save(GetCutParameters(), process, machine);
            };
            Recalculate();
        }

        private StackPanel Header()
        {
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            title.Children.Add(cutTime);
            title.Children.Add(scope);
            var header = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 14) };
            header.Children.Add(title);
            header.Children.Add(splitBar);
            return header;
        }

        // What it was timed with, then the distances and counts behind the time.
        private StackPanel Settings()
        {
            var (shownFeed, shownHoleFeed, shownRapid, shownPierce) = (feed.Value, holeFeed.Value, rapid.Value, pierce.Value);
            var reset = new Button { Name = "Reset", Content = "Reset", MinWidth = 80 };
            reset.Click += (_, _) =>
            {
                feed.Box.Value = shownFeed;
                holeFeed.Box.Value = shownHoleFeed;
                rapid.Box.Value = shownRapid;
                pierce.Box.Value = shownPierce;
                skipEtch.IsChecked = defaults.SkipScribe;
            };
            var heading = Pair(Caption("Timed with"), reset);
            var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 12, 0) };
            panel.Children.Add(heading);
            panel.Children.Add(new TextBlock
            {
                Name = "Machine",
                Text = CutTimeEntry.MachineText(machine),
                TextWrapping = TextWrapping.Wrap,
            });
            if (process != null)
            {
                panel.Children.Add(new TextBlock
                {
                    Name = "Process",
                    Text = process.Note,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brushes.Gray,
                });
            }
            panel.Children.Add(Pair(new TextBlock { Text = "Outside feed" }, feed.View));
            panel.Children.Add(Pair(new TextBlock { Text = "Hole feed" }, holeFeed.View));
            panel.Children.Add(Pair(new TextBlock { Text = "Rapid" }, rapid.View));
            panel.Children.Add(Pair(new TextBlock { Text = "Pierce" }, pierce.View));
            panel.Children.Add(skipEtch);
            panel.Children.Add(new Border { Height = 1, Background = Brushes.LightGray, Margin = new Thickness(0, 6) });
            panel.Children.Add(Caption("Nest totals"));
            panel.Children.Add(figures);
            return panel;
        }

        private static TextBlock Caption(string text) =>
            new() { Text = text, FontWeight = FontWeight.Bold, Foreground = Brushes.Gray };

        // A label on the left and its value on the right.
        private static Grid Pair(Control label, Control value)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            label.VerticalAlignment = value.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(value, 1);
            grid.Children.Add(label);
            grid.Children.Add(value);
            return grid;
        }

        private CutParameters GetCutParameters() =>
            CutTimeEntry.Parameters(feed.Value, holeFeed.Value, rapid.Value, pierce.Value,
                skipEtch.IsChecked == true, nest.Units, machine, process?.EtchFeedrate);

        private void RecalculateSoon()
        {
            recalculate.Stop();
            recalculate.Start();
        }

        private void Recalculate()
        {
            recalculate.Stop();
            report = CutTimeReport.ForNest(nest, GetCutParameters());
            tables =
            [
                (CutTimeReport.BreakdownColumns, report.BreakdownRows),
                (CutTimeReport.DrawingColumns, report.DrawingRows),
                (CutTimeReport.PlateColumns, report.PlateRows),
                (CutTimeReport.PartColumns, report.PartRows),
            ];
            cutTime.Text = report.CutTimeText;
            scope.Text = "for " + report.ScopeText;
            ShowSplit(report);
            figures.Children.Clear();
            foreach (var figure in report.Figures)
                figures.Children.Add(Pair(new TextBlock { Text = figure.Label }, new TextBlock { Text = figure.Value }));

            stale.UnionWith(Enumerable.Range(0, tables.Length));
            ShowSelectedTable();
        }

        private void ShowSelectedTable()
        {
            var index = tabs.SelectedIndex;
            if (index < 0 || !stale.Remove(index))
                return;
            var item = tabs.Items.Cast<TabItem>().ElementAt(index);
            // A new rate keeps the rows that were in view.
            var offset = (item.Content as ScrollViewer)?.Offset ?? default;
            var viewer = new ScrollViewer
            {
                Name = item.Header + "Table",
                HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = Table(tables[index].Columns, tables[index].Rows, tables[index].Columns == CutTimeReport.PartColumns ? 2 : 0,
                    report, swatches: index == 0),
            };
            item.Content = viewer;
            if (offset != default)
                Dispatcher.UIThread.Post(() => viewer.Offset = offset, DispatcherPriority.Background);
        }

        // Each kind's share of the width, in the order and colors of the Breakdown rows.
        private void ShowSplit(CutTimeReport report)
        {
            splitBar.Children.Clear();
            splitBar.ColumnDefinitions.Clear();
            for (var kind = 0; kind < report.KindTimes.Count; kind++)
            {
                if (report.KindTimes[kind] <= TimeSpan.Zero)
                    continue;
                var segment = new Border { Background = KindBrush(kind) };
                ToolTip.SetTip(segment, report.KindText(kind));
                Grid.SetColumn(segment, splitBar.ColumnDefinitions.Count);
                splitBar.ColumnDefinitions.Add(
                    new ColumnDefinition(report.KindTimes[kind].TotalSeconds, GridUnitType.Star) { MinWidth = 1 });
                splitBar.Children.Add(segment);
            }
        }

        private static SolidColorBrush KindBrush(int kind) =>
            new(Color.FromUInt32(0xFF000000u | (uint)CutTimeReport.Kinds[kind].Color));

        // The name column is left-aligned and takes the spare width; numbers are right-aligned. Totals
        // are bold, and lines and columns for motion the nest has none of are grayed or left out. Only
        // the rows in view are built, so every row holds its columns to the same widths itself.
        private static StackPanel Table(IReadOnlyList<string> columns, IReadOnlyList<CutTimeRow> rows, int textColumn,
            CutTimeReport report, bool swatches)
        {
            var shown = Enumerable.Range(0, columns.Count).Where(i => !report.IsUnused(columns[i])).ToList();
            // Digits differ in width, so the longest text is measured with its widest ones.
            var widest = shown.Select(c => WideDigits(rows.Select(r => r.Cells[c]).MaxBy(text => text.Length) ?? "")).ToList();

            Grid Row(IReadOnlyList<string> cells, bool bold, bool gray, int swatch)
            {
                var grid = new Grid { ColumnSpacing = 18, Margin = new Thickness(0, 0, 0, 7) };
                for (var c = 0; c < shown.Count; c++)
                {
                    var isText = shown[c] == textColumn;
                    grid.ColumnDefinitions.Add(new ColumnDefinition(isText ? GridLength.Star : GridLength.Auto));
                    var indent = swatches && c == 0 ? 19 : 0;
                    void Add(Control control)
                    {
                        Grid.SetColumn(control, c);
                        grid.Children.Add(control);
                    }
                    foreach (var text in new[] { columns[shown[c]], widest[c] })
                    {
                        Add(new TextBlock
                        {
                            Text = text,
                            FontWeight = FontWeight.Bold,
                            Opacity = 0,
                            Margin = new Thickness(indent, 0, 0, 0),
                            IsHitTestVisible = false,
                        });
                    }
                    if (c == 0 && swatch >= 0)
                    {
                        Add(new Border
                        {
                            Width = 11,
                            Height = 11,
                            HorizontalAlignment = HorizontalAlignment.Left,
                            VerticalAlignment = VerticalAlignment.Center,
                            Background = KindBrush(swatch),
                        });
                    }
                    var cell = new TextBlock
                    {
                        Text = cells[shown[c]],
                        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                        HorizontalAlignment = isText ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                        Margin = new Thickness(ReferenceEquals(cells, columns) ? 0 : indent, 0, 0, 0),
                    };
                    if (gray)
                        cell.Foreground = Brushes.Gray;
                    Add(cell);
                }
                return grid;
            }

            Grid DataRow(int index)
            {
                var isKind = swatches && index < CutTimeReport.Kinds.Count;
                // The last breakdown line is already inside the times above it.
                var gray = swatches && (isKind ? report.KindTimes[index] <= TimeSpan.Zero : index == rows.Count - 1);
                return Row(rows[index].Cells, rows[index].IsTotal, gray, isKind ? index : -1);
            }

            var table = new StackPanel { Margin = new Thickness(4, 8, 14, 8) };
            table.Children.Add(Row(columns, bold: true, gray: false, swatch: -1));
            table.Children.Add(new Border { Height = 1, Background = Brushes.Silver, Margin = new Thickness(0, 0, 0, 7) });
            table.Children.Add(new ItemsControl
            {
                ItemsSource = Enumerable.Range(0, rows.Count).ToList(),
                ItemsPanel = new FuncTemplate<Panel>(() => new VirtualizingStackPanel()),
                ItemTemplate = new FuncDataTemplate<int>((index, _) => DataRow(index)),
            });
            return table;
        }

        private static string WideDigits(string text) =>
            string.Concat(text.Select(ch => char.IsDigit(ch) ? '8' : ch));

        /// <summary>
        /// Times <paramref name="nest"/> with its <paramref name="machine"/> (null for full speed).
        /// <paramref name="saveSettings"/> false leaves the remembered values alone.
        /// </summary>
        public static Task ShowAsync(Window owner, Nest nest, MachineConfig machine, bool saveSettings = true) =>
            new TimingDialog(nest, machine, saveSettings).ShowDialog(owner);
    }
}
