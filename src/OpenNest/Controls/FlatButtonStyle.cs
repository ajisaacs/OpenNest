using System.Drawing;
using System.Windows.Forms;

namespace OpenNest.Controls
{
    /// <summary>
    /// The looks of the CAD Converter's flat buttons. Only <see cref="Alert"/> is loud, so a
    /// drawing with a problem stands out from one with something to offer.
    /// </summary>
    internal static class FlatButtonStyle
    {
        internal static readonly Color AlertColor = Color.FromArgb(200, 60, 40);
        private static readonly Color BorderColor = Color.FromArgb(173, 173, 173);
        private static readonly Color FixColor = Color.FromArgb(60, 120, 60);
        private static readonly Color FixTextColor = Color.FromArgb(40, 95, 40);

        /// <summary>An ordinary command.</summary>
        public static void Plain(ButtonBase button) =>
            Apply(button, SystemColors.Control, SystemColors.ControlText, BorderColor);

        /// <summary>A fix offered because the drawing needs it.</summary>
        public static void Fix(ButtonBase button) =>
            Apply(button, Color.White, FixTextColor, FixColor);

        /// <summary>The button that carries out what a preview shows.</summary>
        public static void Confirm(ButtonBase button) =>
            Apply(button, FixColor, Color.White, FixColor);

        /// <summary>A problem found on the drawing.</summary>
        public static void Alert(ButtonBase button) =>
            Apply(button, AlertColor, Color.White, AlertColor);

        /// <summary>Ends a pick that is under way.</summary>
        public static void Picking(ButtonBase button) =>
            Apply(button, Color.White, Color.OrangeRed, Color.OrangeRed);

        private static void Apply(ButtonBase button, Color back, Color text, Color border)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.BackColor = back;
            button.ForeColor = text;
            button.FlatAppearance.BorderColor = border;
        }
    }
}
