using System;
using OpenNest.Dimensions;

namespace OpenNest.Forms
{
    // The Dimension button: adding dimensions by clicking the drawing (EntityView.IsDimensioning).
    public partial class CadConverterForm
    {
        private void OnDimensionButtonChanged(object sender, EventArgs e)
        {
            // Also raised when SetPickMode follows a mode ended with Escape.
            if (btnDimension.Checked != entityView1.IsDimensioning)
                TogglePickMode(PickTarget.Dimension);
            // Escape and Delete go to the view without a click in it first.
            if (btnDimension.Checked)
                entityView1.Focus();
        }

        private void OnDimensionPlaced(object sender, DrawingDimension placed)
        {
            var item = CurrentItem;
            if (item == null)
                return;

            // Measuring the same thing again moves the dimension it already has.
            var index = item.Dimensions.FindIndex(placed.MeasuresSameAs);
            if (index >= 0)
                item.Dimensions[index] = placed;
            else
            {
                item.Dimensions.Add(placed);
                index = item.Dimensions.Count - 1;
            }
            SelectDimension(item, index);
        }

        private void OnDimensionPressed(object sender, int index)
        {
            if (CurrentItem is { } item)
                SelectDimension(item, index);
        }

        private void SelectDimension(Controls.FileListItem item, int index)
        {
            entityView1.SelectedDimensionIndex = index;
            RefreshDimensions(item);
            entityView1.Invalidate();
        }
    }
}
