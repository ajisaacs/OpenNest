using System;
using Avalonia.Controls;
using Avalonia.Layout;
using OpenNest.Desktop;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// A number box with its unit beside it, going back to the value it had when emptied and
    /// keeping values within its range, as the WinForms boxes do. The exact value it was filled
    /// with stays its value while the box shows it rounded (see <see cref="CutTimeEntry.Entered"/>).
    /// </summary>
    internal sealed class NumberField
    {
        private readonly decimal minimum;
        private readonly decimal maximum;
        private readonly int decimals;
        private decimal last;
        // The value when the box was last entered.
        private decimal entered;

        public NumberField(string name, double value, decimal minimum, decimal maximum, int decimals, string unit,
            double width = 120, double unitWidth = 0)
        {
            this.minimum = minimum;
            this.maximum = maximum;
            this.decimals = decimals;
            last = entered = CutTimeEntry.Clamp(value, minimum, maximum);
            Box = new NumericUpDown
            {
                Name = name,
                Minimum = minimum,
                Maximum = maximum,
                Increment = decimals == 0 ? 10 : 0.1m,
                ClipValueToMinMax = true,
                FormatString = decimals == 0 ? "0" : "0.0",
                Value = last,
                Width = width,
            };
            Box.ValueChanged += (_, e) =>
            {
                // Emptied: the value it had before the typing, not the last digit that was in it.
                last = e.NewValue is { } v ? CutTimeEntry.Entered(v, last, this.decimals) : entered;
                Changed?.Invoke(this, EventArgs.Empty);
            };
            Box.GotFocus += (_, _) => entered = last;
            Box.LostFocus += (_, _) => Box.Value ??= last;
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            panel.Children.Add(Box);
            panel.Children.Add(new TextBlock { Text = unit, MinWidth = unitWidth, VerticalAlignment = VerticalAlignment.Center });
            View = panel;
        }

        public NumericUpDown Box { get; }

        /// <summary>The box with its unit.</summary>
        public Control View { get; }

        public decimal Value => System.Math.Clamp(last, minimum, maximum);

        /// <summary>Raised when a new value is entered.</summary>
        public event EventHandler Changed;
    }
}
