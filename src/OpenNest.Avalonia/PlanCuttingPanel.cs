using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpenNest.Desktop;
using OpenNest.Forms;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// Plate &gt; Plan Cutting's side panel, as the WinForms cutting inspection panel in Plan mode
    /// for the plate on screen, over the shared <see cref="PlanCuttingSession"/>: a colored
    /// headline (with the elapsed time while planning), its remedy, Keep current part order,
    /// Replan, the plate's line, the plan's issues, and Accept the unverified plan, Apply and Close
    /// at the bottom right.
    /// </summary>
    internal sealed class PlanCuttingPanel : UserControl
    {
        private readonly PlanCuttingSession session;
        private readonly Border banner = new()
        {
            Name = "StatusBanner",
            BorderThickness = new Thickness(2),
            Padding = new Thickness(12, 10),
            Margin = new Thickness(0, 0, 0, 8),
        };
        private readonly TextBlock status = new()
        {
            Name = "Status",
            FontWeight = FontWeight.Bold,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
        };
        private readonly TextBlock detail = new()
        {
            Name = "Detail",
            TextWrapping = TextWrapping.Wrap,
        };
        // Offered only while small outline gaps block the plan shown.
        private readonly Button fixDrawing = new()
        {
            Name = "FixDrawing",
            Content = OutlineGapText.FixCommand + "…",
        };
        private readonly CheckBox keepOrder = new()
        {
            Name = "KeepOrder",
            Content = "Keep current part order",
        };
        private readonly Button replan = new() { Name = "Replan", Content = "Replan" };
        // This plate or every plate with parts; shown only when they would plan different plates.
        private readonly ComboBox scope = new() { Name = "Scope", Width = 200 };
        private readonly Button previousPlate = PagerButton("PreviousPlate", "◀", "Previous plate");
        private readonly Button nextPlate = PagerButton("NextPlate", "▶", "Next plate");
        // Set while Show fills the scope list, so filling it is not taken as a choice.
        private bool showingScope;
        private readonly Button settings = new()
        {
            Name = "LeadsAndTabs",
            Content = "Leads & Tabs…"
        };
        private readonly TextBlock settingsText = new()
        {
            Name = "SettingsText",
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 300,
            VerticalAlignment = VerticalAlignment.Center,
        };
        private readonly TextBlock plateLine = new()
        {
            Name = "PlateLine",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        };
        private readonly ListBox issues = new() { Name = "Issues", MinHeight = 80 };
        private readonly CheckBox acceptWarnings = new()
        {
            Name = "AcceptWarnings",
            Content = "Accept the unverified plan",
            VerticalAlignment = VerticalAlignment.Center,
        };
        private readonly Button apply = new()
        {
            Name = "Apply",
            Content = "Apply",
            FontWeight = FontWeight.Bold,
            MinWidth = 80,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        private readonly Button close = new()
        {
            Name = "Close",
            Content = "Close",
            MinWidth = 80,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        // Re-shows the running headline with its elapsed time every second, as WinForms.
        private readonly DispatcherTimer elapsed = new() { Interval = TimeSpan.FromSeconds(1) };

        public PlanCuttingPanel(PlanCuttingSession session)
        {
            this.session = session;
            ToolTip.SetTip(keepOrder,
                "Plan lead-ins and cut direction without changing which part is cut first.");
            ToolTip.SetTip(acceptWarnings,
                "Some checks did not pass. Posting still runs its own checks and asks separately.");
            banner.Child = status;
            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 6,
                Margin = new Thickness(0, 8, 0, 0),
                Children = { acceptWarnings, apply, close },
            };
            var header = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    banner,
                    // Replan reruns the chosen scope, so it sits beside the scope list.
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children = { scope, replan },
                    },
                    DialogLayout.Group("Part cutting", new StackPanel
                    {
                        Spacing = 6,
                        Children =
                        {
                            new StackPanel
                            {
                                Orientation = Orientation.Horizontal,
                                Spacing = 8,
                                Children = { settings, settingsText },
                            },
                            keepOrder,
                        },
                    }),
                    // The pager on the plate line, so it reads as moving between plates.
                    new DockPanel
                    {
                        Children = { PagerRow(), plateLine },
                    },
                    detail,
                    fixDrawing,
                    new TextBlock
                    {
                        Text = "Issues",
                        FontWeight = FontWeight.SemiBold,
                        Margin = new Thickness(0, 6, 0, 0),
                    },
                },
            };
            var layout = new DockPanel { Margin = new Thickness(10) };
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(header);
            layout.Children.Add(footer);
            layout.Children.Add(issues);
            Content = layout;

            keepOrder.IsCheckedChanged += (_, _) => session.KeepOrder = keepOrder.IsChecked == true;
            acceptWarnings.IsCheckedChanged += (_, _) =>
                session.AcceptWarnings = acceptWarnings.IsChecked == true;
            replan.Click += (_, _) => session.Replan();
            fixDrawing.Click += (_, _) => FixRequested?.Invoke(this, EventArgs.Empty);
            scope.SelectionChanged += (_, _) => OnScopeChosen();
            previousPlate.Click += (_, _) => session.ShowPreviousPlate();
            nextPlate.Click += (_, _) => session.ShowNextPlate();
            settings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
            apply.Click += (_, _) => session.Apply();
            close.Click += (_, _) => session.RequestClose();
            elapsed.Tick += (_, _) => status.Text = session.StatusText;
            session.Changed += (_, _) => Show();
            session.Closed += (_, _) => elapsed.Stop();
            Show();
        }

        /// <summary>Raised by Leads &amp; Tabs: the window shows the cutting settings
        /// dialog.</summary>
        public event EventHandler SettingsRequested;

        /// <summary>Raised by Fix Drawing: the window asks first, then has the session fix.</summary>
        public event EventHandler FixRequested;

        /// <summary>Shows the session's state.</summary>
        private void Show()
        {
            status.Text = session.StatusText;
            settingsText.Text = session.SettingsText;
            // As WinForms: Leads & Tabs stays live while a plan runs (OK restarts it).
            settings.IsEnabled = session.CanEditSettings;
            banner.IsVisible = !string.IsNullOrEmpty(session.Headline);
            var (back, ink) = Colors(session.Tone);
            banner.Background = back;
            banner.BorderBrush = ink;
            status.Foreground = ink;
            detail.Text = session.Detail;
            detail.IsVisible = !string.IsNullOrEmpty(session.Detail);
            fixDrawing.IsVisible = session.FixableDrawings.Count > 0;
            plateLine.Text = session.PlateLine;
            ShowScope();
            ShowPager();
            issues.ItemsSource = session.Issues.Select(Describe).ToList();
            acceptWarnings.IsVisible = session.ShowAcceptWarnings;
            acceptWarnings.IsChecked = session.AcceptWarnings;
            acceptWarnings.IsEnabled = !session.IsPlanning;
            // Planning inputs stay live while a plan runs: a change restarts it.
            replan.IsEnabled = keepOrder.IsEnabled = !session.IsClosing;
            apply.IsEnabled = session.CanApply;
            close.IsEnabled = !session.IsClosing;
            if (session.IsPlanning && !session.IsClosing)
                elapsed.Start();
            else
                elapsed.Stop();
        }

        private void ShowScope()
        {
            showingScope = true;
            try
            {
                // Refilled only when the choices changed, so a list left open stays open.
                var choices = session.ScopeChoices;
                var shown = scope.ItemsSource as IEnumerable<string>;
                if (shown == null || !shown.SequenceEqual(choices))
                    scope.ItemsSource = choices.ToList();
                scope.SelectedIndex = session.ScopeIndex;
            }
            finally
            {
                showingScope = false;
            }
            scope.IsVisible = session.ShowScope;
            scope.IsEnabled = !session.IsClosing;
        }

        private void OnScopeChosen()
        {
            if (!showingScope && scope.SelectedIndex >= 0)
                session.ChangeScope(scope.SelectedIndex);
        }

        private void ShowPager()
        {
            previousPlate.IsVisible = nextPlate.IsVisible = session.ShowPager;
            previousPlate.IsEnabled = session.CanShowPreviousPlate;
            nextPlate.IsEnabled = session.CanShowNextPlate;
        }

        // As WinForms, the arrows sit on the plate line's row, centered on its text.
        private Control PagerRow()
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Margin = new Thickness(0, 6, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Children = { previousPlate, nextPlate },
            };
            DockPanel.SetDock(row, Dock.Left);
            return row;
        }

        private static Button PagerButton(string name, string arrow, string tip)
        {
            var button = new Button { Name = name, Content = arrow, Padding = new Thickness(6, 2) };
            ToolTip.SetTip(button, tip);
            return button;
        }

        private static string Describe(OpenNest.Engine.CuttingPlanning.CuttingPlanDiagnosticRow row)
        {
            var part = row.PartNumber is int number ? $"  Part {number}" : string.Empty;
            var with = row.OtherPartNumber is int other ? $"  With {other}" : string.Empty;
            return $"Plate {row.PlateNumber}{part}{with}:  {row.Message}";
        }

        // A pale tint with dark text and border in the same hue, as the WinForms banner.
        private static (IBrush Back, IBrush Ink) Colors(CuttingPlanTone tone) => tone switch
        {
            CuttingPlanTone.Good => (Brush(221, 240, 214), Brush(28, 88, 28)),
            CuttingPlanTone.Warning => (Brush(252, 241, 200), Brush(118, 78, 0)),
            CuttingPlanTone.Bad => (Brush(248, 215, 215), Brush(132, 20, 20)),
            _ => (Brush(236, 236, 236), Brush(60, 60, 60)),
        };

        private static IBrush Brush(byte r, byte g, byte b) =>
            new SolidColorBrush(Color.FromRgb(r, g, b));
    }
}
