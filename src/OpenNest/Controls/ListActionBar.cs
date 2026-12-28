using System;
using System.Drawing;
using System.Windows.Forms;

namespace OpenNest.Controls
{
    /// <summary>
    /// The row of small buttons above a side panel list. Buttons that act on a row are off
    /// until one is selected.
    /// </summary>
    internal sealed class ListActionBar : FlowLayoutPanel
    {
        public const int BarHeight = 28;

        private readonly ListBox list;

        public ListActionBar(ListBox list)
        {
            this.list = list;
            Dock = DockStyle.Top;
            Height = BarHeight;
            Padding = new Padding(3, 3, 0, 0);
            WrapContents = false;
            list.SelectedIndexChanged += (_, _) => RefreshEnabled();
        }

        /// <summary>Adds a button that acts on the selected row.</summary>
        public void AddRowAction(string text, string name, Action<int> action)
        {
            var button = AddButton(text, name);
            button.Enabled = false;
            button.Click += (_, _) =>
            {
                if (list.SelectedIndex >= 0)
                    action(list.SelectedIndex);
            };
        }

        /// <summary>Adds a button that acts on the whole list.</summary>
        public void AddListAction(string text, string name, Action action)
        {
            var button = AddButton(text, name);
            button.Tag = this;
            button.Click += (_, _) => action();
        }

        /// <summary>Refilling a list can drop its selection without an event.</summary>
        public void RefreshEnabled()
        {
            foreach (Control button in Controls)
                button.Enabled = button.Tag == this || list.SelectedIndex >= 0;
        }

        private Button AddButton(string text, string name)
        {
            var button = SmallButton(text, name);
            Controls.Add(button);
            return button;
        }

        /// <summary>A button sized for a side panel section.</summary>
        internal static Button SmallButton(string text, string name)
        {
            var button = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Font = new Font("Segoe UI", 8f),
                Margin = new Padding(0, 0, 4, 0),
                Name = name,
                Text = text,
            };
            FlatButtonStyle.Plain(button);
            return button;
        }
    }
}
