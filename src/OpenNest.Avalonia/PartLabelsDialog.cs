using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Reporting;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// File &gt; Part Labels, as the WinForms dialog: the label sheet, which plates, the barcode,
    /// labels per part, the first unused label on the sheet, each drawing's part or box labels or none, and
    /// the most a box label's parts weigh, with how many box labels each drawing takes and the
    /// label and sheet count.
    /// The choices are remembered under the setting names both desktops share
    /// (<see cref="PartLabelSettings"/>). See docs/part-labels.md.
    /// </summary>
    internal sealed class PartLabelsDialog : Window
    {
        private readonly Nest nest;
        private readonly PartLabelSettings saved;
        // Each drawing is checked for room once per layout, however often the count changes.
        private readonly PartLabelFit fit = new();
        private readonly double catalogDensity;
        private readonly NumericUpDown boxWeight = new()
        {
            Minimum = 0,
            Maximum = (decimal)PartLabelSettings.MaximumBoxWeight,
            Increment = 5,
            FormatString = "0.#",
            Width = 120,
        };
        private readonly NumericUpDown offsetX = OffsetBox();
        private readonly NumericUpDown offsetY = OffsetBox();
        private readonly TabItem partsTab = new();
        private readonly CheckBox boxesPerPlate = new() { Content = "Box labels per plate, before each plate's part labels" };
        private readonly Grid drawingRows = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto,Auto"), ColumnSpacing = 10, RowSpacing = 4 };
        private readonly List<(string Name, ComboBox Choice, TextBlock Prints, TextBlock Split)> drawings = new();
        private readonly ComboBox layout = new() { Name = "Layout", HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly RadioButton allPlates = new() { Content = "All plates", IsChecked = true, GroupName = "Plates" };
        private readonly RadioButton chosenPlates = new() { Content = "These plates:", GroupName = "Plates" };
        private readonly StackPanel plateList = new() { Spacing = 2, Margin = new Thickness(20, 0, 0, 0) };
        private readonly CheckBox barcode = new() { Content = "Barcode of the part name (Code 128)" };
        private readonly NumericUpDown copies = new() { Minimum = 1, Maximum = 20, Value = 1, Increment = 1, FormatString = "0", Width = 110 };
        private readonly UniformGrid sheet = new();
        private readonly TextBlock summary = new() { FontWeight = FontWeight.Bold };
        private readonly Button alignment = new() { Content = "_Alignment Page...", MinWidth = 120 };
        private readonly Button view = new() { Content = "_View Labels", IsDefault = true, MinWidth = 90 };
        private readonly Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        private readonly List<(int Number, CheckBox Box)> plates = new();
        private int startRow;
        private int startColumn;
        private bool accepted;

        private PartLabelsDialog(Nest nest, PartLabelSettings saved, double catalogDensity,
            Func<LabelSheetLayout, double, double, Task> showAlignment)
        {
            this.nest = nest;
            this.saved = saved;
            this.catalogDensity = catalogDensity;
            Title = "Part Labels";
            Width = 720;
            Height = 600;
            MinWidth = 640;
            MinHeight = 520;
            CanResize = true;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            layout.ItemsSource = LabelSheetLayout.BuiltIn.Select(l => l.Name).ToList();
            var index = LabelSheetLayout.BuiltIn.ToList().IndexOf(saved.Layout);
            layout.SelectedIndex = index >= 0 ? index : 0;
            barcode.IsChecked = saved.Barcode;
            boxesPerPlate.IsChecked = saved.BoxLabelsPerPlate;
            boxWeight.Value = (decimal)System.Math.Clamp(saved.MaxBoxWeight, 0, PartLabelSettings.MaximumBoxWeight);
            offsetX.Value = (decimal)System.Math.Clamp(saved.OffsetX, -PartLabelOptions.MaximumOffset, PartLabelOptions.MaximumOffset);
            offsetY.Value = (decimal)System.Math.Clamp(saved.OffsetY, -PartLabelOptions.MaximumOffset, PartLabelOptions.MaximumOffset);
            startRow = saved.StartRow;
            startColumn = saved.StartColumn;
            for (var number = 1; number <= nest.Plates.Count; number++)
            {
                var plate = nest.Plates[number - 1];
                var parts = plate?.Parts.Count(part => part?.IsProduced == true) ?? 0;
                if (parts == 0)
                    continue;
                var sheets = plate.Quantity > 1 ? $", {plate.Quantity} sheets" : "";
                var box = new CheckBox { Content = $"Plate {number}: {parts} part{(parts == 1 ? "" : "s")}{sheets}", IsChecked = true };
                box.IsCheckedChanged += (_, _) => Update();
                plates.Add((number, box));
                plateList.Children.Add(box);
            }

            BuildDrawings();
            layout.SelectionChanged += (_, _) => { BuildSheet(); Update(); };
            boxesPerPlate.IsCheckedChanged += (_, _) => Update();
            allPlates.IsCheckedChanged += (_, _) => Update();
            barcode.IsCheckedChanged += (_, _) => Update();
            copies.ValueChanged += (_, _) => Update();
            boxWeight.ValueChanged += (_, _) => Update();
            alignment.Click += async (_, _) => await showAlignment(SelectedLayout,
                (double)(offsetX.Value ?? 0), (double)(offsetY.Value ?? 0));
            view.Click += (_, _) =>
            {
                accepted = true;
                Close();
            };
            cancel.Click += (_, _) => Close();

            var left = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Plates", FontWeight = FontWeight.SemiBold },
                    allPlates,
                    chosenPlates,
                    new ScrollViewer { MaxHeight = 160, Content = plateList },
                    barcode,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children = { new TextBlock { Text = "Labels per part:", VerticalAlignment = VerticalAlignment.Center }, copies },
                    },
                    new TextBlock { Text = "Printer offset (inches)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children =
                        {
                            new TextBlock { Text = "Move right:", VerticalAlignment = VerticalAlignment.Center }, offsetX,
                            new TextBlock { Text = "Move down:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }, offsetY,
                        },
                    },
                    new TextBlock { Text = "Negative moves left or up. The alignment page moves with the labels.", TextWrapping = TextWrapping.Wrap },
                },
            };
            var right = new StackPanel
            {
                Spacing = 6,
                Width = 180,
                Children =
                {
                    new TextBlock { Text = "Start at", FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = "Click the first unused label on the sheet.", TextWrapping = TextWrapping.Wrap },
                    new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Padding = new Thickness(6), Background = Brushes.White, Child = sheet },
                },
            };
            var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
            Grid.SetColumn(right, 1);
            body.Children.Add(left);
            body.Children.Add(right);
            var layoutRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            var caption = new TextBlock { Text = "Label sheet:", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(layout, 1);
            layoutRow.Children.Add(caption);
            layoutRow.Children.Add(layout);
            var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            var right2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { view, cancel } };
            Grid.SetColumn(right2, 2);
            buttons.Children.Add(alignment);
            buttons.Children.Add(right2);

            // The drawings get a tab of their own that grows with the window, so a long list shows at once.
            var boxOptions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    boxesPerPlate,
                    new TextBlock { Text = "Most per box label:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) },
                    boxWeight,
                    new TextBlock { Text = "lb (0: no split)", VerticalAlignment = VerticalAlignment.Center },
                },
            };
            var partsPage = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(boxOptions, Dock.Bottom);
            partsPage.Children.Add(boxOptions);
            partsPage.Children.Add(new ScrollViewer { Content = drawingRows, Margin = new Thickness(0, 0, 0, 8) });
            partsTab.Header = $"Parts ({drawings.Count})";
            partsTab.Content = partsPage;
            var tabs = new TabControl
            {
                ItemsSource = new[]
                {
                    new TabItem { Header = "Sheet", Content = new Border { Margin = new Thickness(0, 8, 0, 0), Child = body } },
                    partsTab,
                },
            };
            var footer = new StackPanel { Spacing = 12, Margin = new Thickness(0, 12, 0, 0), Children = { summary, buttons } };
            var top = new Border { Margin = new Thickness(0, 0, 0, 8), Child = layoutRow };
            var root = new DockPanel { Margin = new Thickness(18) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(footer);
            root.Children.Add(tabs);
            Content = root;
            BuildSheet();
            Update();
        }

        /// <summary>
        /// Shows the dialog over <paramref name="owner"/> with the saved choices. Returns the options
        /// chosen with View Labels, having remembered them, or null when canceled.
        /// <paramref name="catalogDensity"/> weighs parts whose material has no density of its own
        /// (<see cref="PartLabelExport.CatalogDensity"/>).
        /// </summary>
        public static async Task<PartLabelOptions> ShowAsync(Window owner, Nest nest, double catalogDensity,
            Func<LabelSheetLayout, double, double, Task> showAlignment)
        {
            var saved = PartLabelSettings.Read(UserSettingsFile.Read(UserSettingsFile.DefaultPath));
            var dialog = new PartLabelsDialog(nest, saved, catalogDensity, showAlignment);
            await dialog.ShowDialog(owner);
            if (!dialog.accepted)
                return null;
            UserSettingsFile.Update(UserSettingsFile.DefaultPath, dialog.Settings.WriteTo);
            return dialog.Options;
        }

        // A printer offset box: inches either way, in thousandths.
        private static NumericUpDown OffsetBox() => new()
        {
            Minimum = -(decimal)PartLabelOptions.MaximumOffset,
            Maximum = (decimal)PartLabelOptions.MaximumOffset,
            Increment = 0.005m,
            Value = 0,
            FormatString = "0.000",
            Width = 120,
        };

        private LabelSheetLayout SelectedLayout => LabelSheetLayout.BuiltIn[System.Math.Max(0, layout.SelectedIndex)];

        private PartLabelSettings Settings => (saved with
        {
            Layout = SelectedLayout,
            Barcode = barcode.IsChecked == true,
            StartRow = startRow,
            StartColumn = startColumn,
            BoxLabelsPerPlate = boxesPerPlate.IsChecked == true,
            MaxBoxWeight = (double)(boxWeight.Value ?? 0),
            OffsetX = (double)(offsetX.Value ?? 0),
            OffsetY = (double)(offsetY.Value ?? 0),
        }).Remember(Choices());

        // The choices for this print, drawings skipped once included.
        private PartLabelSettings PrintSettings => Settings.WithChoices(Choices());

        private Dictionary<string, PartLabelChoice> Choices()
        {
            var choices = new Dictionary<string, PartLabelChoice>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, box, _, _) in drawings)
                choices[name] = (PartLabelChoice)System.Math.Max(0, box.SelectedIndex);
            return choices;
        }

        // A row per part drawing: its name, nest-wide quantity, Label choice and what it prints.
        private void BuildDrawings()
        {
            var quantities = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
            foreach (var plate in nest.Plates.Where(plate => plate != null))
            {
                foreach (var part in plate.Parts.Where(part => part?.IsProduced == true))
                    quantities[part.BaseDrawing] = quantities.GetValueOrDefault(part.BaseDrawing) + plate.Quantity;
            }
            AddCell(new TextBlock { Text = "Drawing", FontWeight = FontWeight.SemiBold }, 0, 0);
            AddCell(new TextBlock { Text = "Qty", FontWeight = FontWeight.SemiBold }, 0, 1);
            AddCell(new TextBlock { Text = "Label", FontWeight = FontWeight.SemiBold }, 0, 2);
            AddCell(new TextBlock { Text = "Prints", FontWeight = FontWeight.SemiBold }, 0, 3);
            AddCell(new TextBlock { Text = "Box labels", FontWeight = FontWeight.SemiBold }, 0, 4);
            var row = 1;
            foreach (var (drawing, _, _) in PartLabelBuilder.Decisions(nest,
                new PartLabelOptions { Layout = SelectedLayout, Choices = saved.Choices, Fit = fit }))
            {
                if (!quantities.TryGetValue(drawing, out var quantity))
                    continue;
                var name = drawing.Name ?? "";
                var choice = new ComboBox
                {
                    ItemsSource = Enum.GetValues<PartLabelChoice>().Select(PartLabelExport.ChoiceText).ToList(),
                    SelectedIndex = (int)saved.ChoiceFor(name),
                    MinWidth = 100,
                };
                choice.SelectionChanged += (_, _) => Update();
                var prints = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 120 };
                AddCell(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, row, 0);
                AddCell(new TextBlock { Text = quantity.ToString(), VerticalAlignment = VerticalAlignment.Center }, row, 1);
                AddCell(choice, row, 2);
                var split = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 150 };
                AddCell(prints, row, 3);
                AddCell(split, row, 4);
                drawings.Add((name, choice, prints, split));
                row++;
            }
        }

        private void AddCell(Control control, int row, int column)
        {
            while (drawingRows.RowDefinitions.Count <= row)
                drawingRows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            drawingRows.Children.Add(control);
        }

        private IReadOnlyCollection<int> ChosenPlates => chosenPlates.IsChecked == true
            ? plates.Where(p => p.Box.IsChecked == true).Select(p => p.Number).ToList()
            : null;

        private PartLabelOptions Options => PrintSettings.ToOptions(ChosenPlates, (int)(copies.Value ?? 1), fit, catalogDensity);

        // One button per label, the chosen start highlighted and the labels before it grayed as used.
        private void BuildSheet()
        {
            var current = SelectedLayout;
            startRow = System.Math.Clamp(startRow, 1, current.Rows);
            startColumn = System.Math.Clamp(startColumn, 1, current.Columns);
            sheet.Rows = current.Rows;
            sheet.Columns = current.Columns;
            sheet.Children.Clear();
            var cellHeight = 200.0 / current.Rows - 2;
            for (var row = 1; row <= current.Rows; row++)
            {
                for (var column = 1; column <= current.Columns; column++)
                {
                    var (r, c) = (row, column);
                    var cell = new Button { Height = cellHeight, Margin = new Thickness(1), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };
                    ToolTip.SetTip(cell, $"Row {r}, column {c}");
                    cell.Click += (_, _) =>
                    {
                        startRow = r;
                        startColumn = c;
                        PaintSheet();
                        Update();
                    };
                    sheet.Children.Add(cell);
                }
            }
            PaintSheet();
        }

        private void PaintSheet()
        {
            var start = (startRow - 1) * SelectedLayout.Columns + startColumn - 1;
            for (var i = 0; i < sheet.Children.Count; i++)
            {
                var cell = (Button)sheet.Children[i];
                cell.Background = i < start
                    ? new SolidColorBrush(Color.FromRgb(210, 210, 210))
                    : i == start ? new SolidColorBrush(Color.FromRgb(0, 90, 200)) : new SolidColorBrush(Color.FromRgb(240, 246, 255));
            }
        }

        private void Update()
        {
            plateList.IsEnabled = chosenPlates.IsChecked == true;
            var chosen = ChosenPlates;
            var options = Options;
            var decisions = PartLabelBuilder.Decisions(nest, options)
                .GroupBy(item => item.Drawing.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var splits = PartLabelBuilder.BoxSplits(nest, options)
                .GroupBy(item => item.Drawing.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var (name, _, prints, split) in drawings)
            {
                split.Text = splits.TryGetValue(name, out var item) ? item.Text : "";
                prints.Text = decisions.TryGetValue(name, out var decision)
                    ? PartLabelExport.PrintsText(decision.Choice, decision.Kind)
                    : "";
            }
            var count = chosen is { Count: 0 } ? default : PartLabelBuilder.Count(nest, options);
            var unweighed = splits.Values.Any(item => item.Split.NoWeight);
            summary.Text = PartLabelExport.Summary(count, SelectedLayout, startRow, startColumn, unweighed,
                PartLabelBuilder.Skipped(nest, options).Count);
            view.IsEnabled = count.Total > 0;
        }
    }
}
