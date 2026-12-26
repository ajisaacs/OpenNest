using System.Drawing;
using System.Windows.Forms;

namespace OpenNest.Controls
{
    /// <summary>
    /// Keeps a label/field table packed at the top and scrolls it when the panel is too short.
    /// The table always leaves room for the scroll bar: if the bar narrowed it by appearing, a
    /// hint could wrap and push the last row past the end of the scroll range.
    /// </summary>
    internal sealed class FieldScroller : Panel
    {
        private readonly TableLayoutPanel fields;

        public FieldScroller(TableLayoutPanel fields)
        {
            this.fields = fields;
            fields.Dock = DockStyle.None;
            fields.Location = Point.Empty;
            Controls.Add(fields);
            AutoScroll = true;
        }

        // The table is sized first, so the scroll range is worked out from its final height.
        protected override void OnLayout(LayoutEventArgs e)
        {
            // The base constructor can lay the panel out before it has a table.
            if (fields != null)
            {
                var width = System.Math.Max(1, Width - SystemInformation.VerticalScrollBarWidth);
                fields.Size = new Size(width, fields.GetPreferredSize(new Size(width, 0)).Height);
            }
            base.OnLayout(e);
        }
    }
}
