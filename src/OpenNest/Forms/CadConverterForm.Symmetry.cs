using System;
using OpenNest.Symmetry;

namespace OpenNest.Forms
{
    // View > Symmetry: the lines the shown part mirrors across. It only shows; see
    // docs/part-symmetry.md.
    public partial class CadConverterForm
    {
        private void OnShowSymmetryChanged(object sender, EventArgs e) => RefreshSymmetry();

        // Call it when what is cut, or a bend line, changes.
        private void RefreshSymmetry()
        {
            var item = mnuShowSymmetry.Checked ? CurrentItem : null;
            entityView1.Symmetry = item == null
                ? null
                : SymmetryFinder.Find(
                    VisibleEntities(item), item.Bends, SymmetryFinder.ToleranceFor(DrawingUnits));
            entityView1.Invalidate();
        }
    }
}
