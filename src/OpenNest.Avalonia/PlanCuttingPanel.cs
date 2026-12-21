using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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
        private readonly CheckBox keepOrder = new()
        {
            Name = "KeepOrder",
            Content = "Keep current part order",
        };
        private readonly Button replan = new() { Name = "Replan", Content = "Replan" };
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
                    // Replan reruns the plan, so it sits at the top as WinForms' beside its scope.
                    replan,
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
                    plateLine,
                    detail,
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
            plateLine.Text = session.PlateLine;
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
