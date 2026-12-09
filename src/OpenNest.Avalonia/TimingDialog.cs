using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using OpenNest.Forms;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// Calculate Cut Time's result, as the WinForms Timing Information window: a Summary tab with
    /// cut time, cut and rapid distance, pierces and intersections, then the feed, rapid and
    /// pierce time used; then Breakdown, Plates and Parts tabs showing where the time goes, each
    /// copyable as tab-separated text.
    /// </summary>
    internal sealed class TimingDialog : Window
    {
        private readonly TabControl tabs;
        private readonly Button copy;

        private TimingDialog(CutTimeReport report)
        {
            Title = "Timing Information";
            Width = 900;
            Height = 480;
            MinWidth = 340;
            MinHeight = 320;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var tables = new (string Header, IReadOnlyList<string> Columns, IReadOnlyList<CutTimeRow> Rows, int TextColumn)[]
            {
                ("Breakdown", CutTimeReport.BreakdownColumns, report.BreakdownRows, 0),
                ("Plates", CutTimeReport.PlateColumns, report.PlateRows, -1),
                ("Parts", CutTimeReport.PartColumns, report.PartRows, 2),
            };

            tabs = new TabControl { Name = "Tabs" };
            var items = new List<TabItem> { new() { Header = "Summary", Content = Summary(report) } };
            foreach (var (header, columns, rows, textColumn) in tables)
            {
                items.Add(new TabItem
                {
                    Header = header,
                    Content = new ScrollViewer
                    {
                        Name = header + "Table",
                        HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        Content = Table(columns, rows, textColumn),
                    },
                });
            }
            tabs.ItemsSource = items;
            tabs.SelectedIndex = 0;

            copy = new Button { Name = "Copy", Content = "Copy", MinWidth = 80, IsEnabled = false };
            copy.Click += async (_, _) =>
            {
                var index = tabs.SelectedIndex - 1;
                if (index < 0 || index >= tables.Length || GetTopLevel(this)?.Clipboard is not { } clipboard)
                    return;
                await clipboard.SetTextAsync(CutTimeReport.ToTabSeparated(tables[index].Columns, tables[index].Rows));
            };
            tabs.SelectionChanged += (_, _) => copy.IsEnabled = tabs.SelectedIndex > 0;

            var close = new Button
            {
                Name = "Close",
                Content = "Close",
                IsDefault = true,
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
            panel.Children.Add(tabs);
            Content = panel;
            AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Escape)
                    return;
                e.Handled = true;
                Close();
            }, RoutingStrategies.Tunnel);
        }

        private static Control Summary(CutTimeReport report)
        {
            var rows = new (string Label, string Value, string Name)[]
            {
                ("Cut Time :", report.CutTimeText, "CutTime"),
                ("Cut Distance :", report.CutDistanceText, "CutDistance"),
                ("Rapid Distance :", report.RapidDistanceText, "RapidDistance"),
                ("# of Pierces :", report.PierceCountText, "Pierces"),
                ("# of Intersections :", report.IntersectionCountText, "Intersections"),
                (null, null, null),
                ("Feedrate :", report.FeedrateText, "Feedrate"),
                ("Rapid Feedrate :", report.RapidText, "Rapid"),
                ("Pierce Time :", report.PierceTimeText, "PierceTime"),
            };
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,Auto"),
                ColumnSpacing = 16,
                RowSpacing = 6,
                Margin = new Thickness(4, 8),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            for (var i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var (label, value, name) = rows[i];
                if (label == null)
                {
                    var line = new Border { Height = 1, Background = Brushes.Silver, Margin = new Thickness(0, 4) };
                    Grid.SetRow(line, i);
                    Grid.SetColumnSpan(line, 2);
                    grid.Children.Add(line);
                    continue;
                }
                var caption = new TextBlock { Text = label };
                Grid.SetRow(caption, i);
                grid.Children.Add(caption);
                var text = new TextBlock { Name = name, Text = value };
                Grid.SetRow(text, i);
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);
            }
            return grid;
        }

        // The first column and textColumn are left-aligned; numbers are right-aligned. Totals are bold.
        private static Control Table(IReadOnlyList<string> columns, IReadOnlyList<CutTimeRow> rows, int textColumn)
        {
            var grid = new Grid { ColumnSpacing = 14, RowSpacing = 3, Margin = new Thickness(4, 8) };
            for (var c = 0; c < columns.Count; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

            void Cell(string text, int row, int column, bool bold)
            {
                var block = new TextBlock
                {
                    Text = text,
                    FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                    HorizontalAlignment = column == 0 || column == textColumn
                        ? HorizontalAlignment.Left
                        : HorizontalAlignment.Right,
                };
                Grid.SetRow(block, row);
                Grid.SetColumn(block, column);
                grid.Children.Add(block);
            }

            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns.Count; c++)
                Cell(columns[c], 0, c, bold: true);

            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var rule = new Border { Height = 1, Background = Brushes.Silver };
            Grid.SetRow(rule, 1);
            Grid.SetColumnSpan(rule, columns.Count);
            grid.Children.Add(rule);

            for (var r = 0; r < rows.Count; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for (var c = 0; c < rows[r].Cells.Count; c++)
                    Cell(rows[r].Cells[c], r + 2, c, rows[r].IsTotal);
            }
            return grid;
        }

        public static Task ShowAsync(Window owner, CutTimeReport report) =>
            new TimingDialog(report).ShowDialog(owner);
    }
}
