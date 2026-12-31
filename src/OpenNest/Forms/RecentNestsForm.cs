using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OpenNest.Data;

namespace OpenNest.Forms;

/// <summary>
/// File &gt; Recent Nests, or R: the nests this PC opened or saved lately, as pictures with their
/// names. Closes with OK and <see cref="ChosenNest"/>, or with Retry to browse for another nest.
/// </summary>
internal sealed class RecentNestsForm : Form
{
    private const int TileColumns = 5;
    private const int TileRows = 3;
    private const int LabelSlack = 6;
    private const int LVM_SETICONSPACING = 0x1000 + 53;

    private static readonly Size PictureSize = new(168, 126);
    private static readonly Size TileSize = new(192, 176);
    private static readonly Color SelectedFill = Color.FromArgb(217, 235, 249);
    private static readonly Color SelectedBorder = Color.FromArgb(0, 120, 215);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private readonly RecentNests recentNests;
    private readonly ImageList pictures = new()
    {
        ColorDepth = ColorDepth.Depth32Bit,
        ImageSize = PictureSize,
    };
    private readonly ListView nestList;
    private readonly Label locationLabel;
    private readonly Label usedLabel;
    private readonly Label emptyLabel;
    private readonly Button openButton;
    private readonly ToolStripMenuItem openMenuItem;
    private readonly ToolStripMenuItem removeMenuItem;

    public RecentNestsForm(RecentNests recentNests, NestStorageSettings storage)
    {
        this.recentNests = recentNests;

        Text = "Recent Nests";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        ClientSize = new Size(
            TileSize.Width * TileColumns + SystemInformation.VerticalScrollBarWidth + 32,
            TileSize.Height * TileRows + 88);
        MinimumSize = new Size(480, 360);

        nestList = new BufferedListView
        {
            Name = "nestList",
            Dock = DockStyle.Fill,
            View = View.LargeIcon,
            LargeImageList = pictures,
            MultiSelect = false,
            HideSelection = false,
            OwnerDraw = true,
            AccessibleName = "Recent nests",
        };
        nestList.DrawItem += NestList_DrawItem;
        nestList.HandleCreated += (_, _) => ApplyTileSpacing();
        nestList.SelectedIndexChanged += (_, _) => ShowSelection();
        nestList.ItemActivate += (_, _) => OpenSelected();
        nestList.KeyDown += NestList_KeyDown;

        openMenuItem = new ToolStripMenuItem("Open", null, (_, _) => OpenSelected());
        removeMenuItem = new ToolStripMenuItem("Remove from List", null, (_, _) => RemoveSelected())
        {
            ShortcutKeyDisplayString = "Del",
        };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[] { openMenuItem, removeMenuItem });
        nestList.ContextMenuStrip = menu;

        locationLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        usedLabel = new Label
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            Padding = new Padding(12, 6, 0, 0),
        };
        emptyLabel = new Label
        {
            Name = "emptyLabel",
            Dock = DockStyle.Fill,
            Text = "No recent nests yet. Nests you open or save are shown here.",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = SystemColors.GrayText,
        };
        var header = new Panel { Dock = DockStyle.Top, Height = 28 };
        header.Controls.Add(locationLabel);
        header.Controls.Add(usedLabel);

        openButton = new Button { Text = "Open", AutoSize = true };
        openButton.Click += (_, _) => OpenSelected();
        var browseButton = new Button { Text = "Browse...", AutoSize = true, DialogResult = DialogResult.Retry };
        var cancelButton = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 6, 0, 0),
        };
        buttons.Controls.AddRange(new Control[] { cancelButton, openButton, browseButton });

        Padding = new Padding(8);
        Controls.Add(nestList);
        Controls.Add(emptyLabel);
        Controls.Add(header);
        Controls.Add(buttons);
        AcceptButton = openButton;
        CancelButton = cancelButton;
        ActiveControl = nestList;

        AddNests(recentNests.List().Where(nest => nest.OpensWith(storage)));
        SelectNearest(0);
    }

    /// <summary>The nest to open once the window closes with OK.</summary>
    public RecentNest ChosenNest { get; private set; }

    private RecentNest SelectedNest =>
        nestList.SelectedItems.Count == 1 ? (RecentNest)nestList.SelectedItems[0].Tag : null;

    private void AddNests(IEnumerable<RecentNest> nests)
    {
        // Until its handle exists, the list keeps the bitmaps themselves instead of copying them.
        _ = pictures.Handle;
        foreach (var nest in nests)
        {
            using var picture = LoadPicture(nest);
            pictures.Images.Add(picture);
            nestList.Items.Add(new ListViewItem(nest.Name, pictures.Images.Count - 1) { Tag = nest });
        }
    }

    private Bitmap LoadPicture(RecentNest nest)
    {
        var tile = new Bitmap(PictureSize.Width, PictureSize.Height);
        using var graphics = Graphics.FromImage(tile);
        var area = new Rectangle(Point.Empty, PictureSize);
        if (!TryDrawPicture(graphics, area, recentNests.ReadPicture(nest)))
        {
            graphics.Clear(SystemColors.Control);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var centered = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            graphics.DrawString("No preview", Font, SystemBrushes.GrayText, area, centered);
        }
        graphics.DrawRectangle(SystemPens.ControlDark, 0, 0, area.Width - 1, area.Height - 1);
        return tile;
    }

    private static bool TryDrawPicture(Graphics graphics, Rectangle area, byte[] png)
    {
        if (png == null)
            return false;
        try
        {
            using var stream = new MemoryStream(png);
            using var picture = Image.FromStream(stream);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(picture, area);
            graphics.PixelOffsetMode = PixelOffsetMode.Default;
            return true;
        }
        catch (ArgumentException)
        {
            return false; // Not a picture: the file was damaged.
        }
    }

    private void ApplyTileSpacing()
    {
        var spacing = (TileSize.Height << 16) | TileSize.Width;
        SendMessage(nestList.Handle, LVM_SETICONSPACING, IntPtr.Zero, (IntPtr)spacing);
    }

    // Windows marks a selected picture with a checkerboard over it, which hides the nest.
    private void NestList_DrawItem(object sender, DrawListViewItemEventArgs e)
    {
        if (e.Item.Selected)
        {
            using var fill = new SolidBrush(SelectedFill);
            using var border = new Pen(SelectedBorder);
            var frame = new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
            e.Graphics.FillRectangle(fill, frame);
            e.Graphics.DrawRectangle(border, frame);
        }

        var icon = e.Item.GetBounds(ItemBoundsPortion.Icon);
        var left = icon.X + (icon.Width - PictureSize.Width) / 2;
        var top = icon.Y + (icon.Height - PictureSize.Height) / 2;
        pictures.Draw(e.Graphics, left, top, e.Item.ImageIndex);
        // The label is exactly as wide as Windows measured the name, so leave the text some slack.
        var label = Rectangle.Inflate(e.Item.GetBounds(ItemBoundsPortion.Label), LabelSlack, 0);
        TextRenderer.DrawText(e.Graphics, e.Item.Text, nestList.Font, label, nestList.ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    private void ShowSelection()
    {
        var nest = SelectedNest;
        locationLabel.Text = nest == null ? "" : nest.IsOnServer ? $"Nest server: {nest.ServerUrl}" : nest.FilePath;
        usedLabel.Text = nest?.UsedAt.ToLocalTime().ToString("f") ?? "";
        openButton.Enabled = nest != null;
        openMenuItem.Enabled = nest != null;
        removeMenuItem.Enabled = nest != null;
    }

    /// <summary>Selects the nest at <paramref name="index"/>, or the last one when there are fewer.</summary>
    private void SelectNearest(int index)
    {
        nestList.Visible = nestList.Items.Count > 0;
        emptyLabel.Visible = nestList.Items.Count == 0;
        if (nestList.Items.Count > 0)
        {
            var item = nestList.Items[System.Math.Min(index, nestList.Items.Count - 1)];
            item.Selected = true;
            item.Focused = true;
        }
        ShowSelection();
    }

    private void OpenSelected()
    {
        if (SelectedNest is not { } nest)
            return;
        ChosenNest = nest;
        DialogResult = DialogResult.OK;
    }

    private void NestList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyData != Keys.Delete)
            return;
        RemoveSelected();
        e.Handled = true;
    }

    internal void RemoveSelected()
    {
        if (SelectedNest is not { } nest)
            return;
        var index = nestList.SelectedIndices[0];
        recentNests.Remove(nest);
        nestList.Items.RemoveAt(index);
        SelectNearest(index);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            pictures.Dispose();
    }

    // Drawn off screen first, so the tiles do not flicker as the selection moves.
    private sealed class BufferedListView : ListView
    {
        public BufferedListView() => DoubleBuffered = true;
    }
}
