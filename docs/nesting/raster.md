# Raster

Part of [nesting engines](../nesting-engines.md), which says what each engine is for.

Raster (`src/OpenNest.Engine/NestingEngines/Raster/`) nests on two raster grids per part spacing.
The fine cell is an eighth of the part spacing (of 0.25 with none), coarsened only so the largest
part spans at most 2400 cells and the largest sheet 8000; the coarse cell is four fine cells. A mask
marks every cell whose center lies in the part's material, read from the outline the layout check
measures (perimeter arcs circumscribed, cutout arcs inscribed), or within half the spacing plus 0.75
cell of its edges. Two parts closer than the spacing always share a cell (the cell holding the
midpoint of their closest points is within half the spacing plus 0.71 cell of both), so masks that
never share a cell keep the spacing, and every layout is designed to pass the check without a repair
pass. Raster still confirms its variants with `NestLayoutCheck`, best first, and returns the best
one that passes, or its best-scored variant when none does (`raster.invalidVariant` in the [solve
log](../nesting-engines.md#solve-log) records each that fails). Cutouts stay open, so small parts nest in holes; clamp
keep-outs are tested as boxes. The outline's vertices are rounded to a 0.0001 grid, ten times the
work-area slack, so a rotation must also fit the sheet by its geometry's own bounds, and a part
whose geometry would end past the work area is moved inside it (by no more than that rounding, which
the mask margin absorbs).

Each placement picks, over every allowed rotation, the best free coarse position (the coarse
masks are grown less than half the spacing, so they propose optimistically), and settles it at the
leftmost, then lowest, free fine position within a window 1.5 coarse cells around it; a proposal
the fine grid refuses is passed over for the next, at most 4000 per part. A part free to turn
tries quarter turns, eighth turns and the turns laying its two longest convex-hull edges along the
sheet's axes; a limited part tries its legal angles (eight sweep samples at most).

On seven shop jobs (one to 292 parts, `--parallel 1`, 6" minimum salvage) every Raster layout
was valid. It matched Irregular's sheet count on five, in 0.6 to 2.3 s where Irregular took 11 to
78 s, at under 1 to 4% more salvage-credited cost; it took a third sheet where Irregular used two on
a job of ten large plates, and 24 s on a job offering seven stock sizes. It suits a quick look at a
job, not a final layout. Default runs it second, after Rectangles, so its plan is shown early. It
ranks after Irregular, Rectangles and Circles, so it beats them only with a strictly better score,
and ahead of Vertical Remnant and Horizontal Remnant, so it wins a tie with them.

Packing tighter than the spacing (masks grown by exactly half the spacing with no cell margin, and
by half the spacing less one cell, so neighbors may end up closer than the spacing) and opening the
gaps with Fix Spacing was tried on the same jobs: it saved under 0.1% of total cost and took up to
25 times as long, since the 0.75-cell margin is only about a tenth of the spacing per side (0.75 of
a fine cell an eighth of the spacing wide is 0.094 of it). The greedy placement rule, not the
margin, is what leaves Raster behind Irregular.
