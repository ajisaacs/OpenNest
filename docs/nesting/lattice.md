# Lattice, Strip and Remnant fills

Part of [nesting engines](../nesting-engines.md), which says what each engine is for.

## Leftovers after a fill

The four fill strategies fill the high-demand parts first, then place the leftovers in two orders
and keep whichever the strategy's own comparer ranks better as a whole layout; a tie keeps
pack-first. Neither order wins every job: pairs reach the gaps a fill leaves before singles take
them, but plain rectangles often pack tighter one at a time.

- Pack first packs everything but quantity-two items into the largest remnant, then places those as
  best-fit pairs.
- Pairs first, tried when any leftover has an even quantity, places each even quantity as pairs,
  largest bounding box first, so a part that fits a gap reaches it before a smaller one takes it,
  then packs the rest into the largest remnant left.

A pair may also turn a quarter when its part has no rotation limits, is tried in every remnant, and
is ranked with the layout around it, since a pair's own extent cannot show whether it lengthens the
layout. The chosen pair then slides left and down against the true outlines around it
(`CompactPair`), because remnants are boxes and the closing whole-layout settle moves everything as
one group. Trimming a fill to quantity keeps its interlocked pairs whole, so the spare space stays
one usable cell rather than two half gaps.

The two Remnant strategies rank a fill untrimmed, so a quantity that does not fill whole columns
(rows for Horizontal Remnant) would end in a partial column laid the way that filled the whole
area best. After the trim they step back past up to eight column ends, keep the columns inside
each (interlocked pairs whole) and pack the rest of the quantity around them as boxes at 0 or 90
degrees, clamp keep-outs occupied, down to packing the whole quantity. A repacked layout is kept
only when it places every part and ends sooner along the remnant axis; otherwise the trimmed fill
stands, so a quantity that fills whole columns is unchanged. At most 200 parts a step and 500 in
all are repacked. Round parts keep their disc-by-disc trim, and Strip's strip fills, being remnant
fills, repack the same way.

Lattice and the two Remnant strategies then offer whatever is still unplaced, fill items the fills
left short as well as leftovers, to every remnant of the finished layout (`LeftoverPacker`): the
remnants in order, edge-touching first and then by area, the first that takes a part packed as
boxes at 0 or 90 degrees and the remnants found again around it, until none takes a part. The fills
see each earlier fill as one envelope, so a part's box can still fit between the parts, and the
largest remnant is often a sliver along an edge that holds nothing. Strip packs its leftovers the
same way, in place of the two orders above.

Strip sorts each fill's rows (or columns) shortest first, so the room beside them is a staircase.
Rows whose boxes are nearer than the part spacing interlock, keeping the spacing only as they lie,
so they move as one, and the sorted rows never end farther out than the fill did.

The fillers keep a part, or an interlocked pair, that fits its area to within the geometry
tolerance (0.00001). In whole jobs the four strategies move a part that far past the work area back
to its edge (`PlateNester.PulledInside`); a part farther out is left for the validation to refuse.
The runner's candidate validation and the layout check both allow the same 0.00001, so a part drawn
a few millionths larger than the work area is placed. The part is measured by its own turned
outline, as the validation measures it: where a file's rounding leaves an arc's ends at two radii,
the turned program's box can end up to 0.00001 short of the outline. A part whose arcs are off by
more than that can still be refused.

## Lattice fill rules

Interactive Fill shows its rectangle best-fit (box packing) layout before the best-fit pair
phase, whose first computation for a drawing can take a minute, so **Accept** is available at
once. The box layout is only a fallback: the strategies still run in their usual order and a
completed fill picks the same winner as without it. While the pairs are computed the progress
detail reads "Computing best-fit pairs (may take a minute)...". Accepting or stopping stops
waiting for the pair computation, which finishes in the background and is cached for the next
fill.

For round parts, Lattice's Circle strategy staggers rows edge to edge, stretching each row's pitch
to the sheet. Straight rows, a diameter apart over the last staggered row, climb further per row
but fit more where the sheet leaves too little room for another staggered row, so it tries
switching from staggered to straight rows at every row, all staggered and all straight
included, and keeps whichever places the most; a tie stays staggered. A 9-inch circle on a
60 x 120 sheet at 0.2 spacing fits 89 that way (five staggered rows of 13 and 12, then two
straight rows of 13) against 88 staggered throughout.

Lattice's pairs phase also tiles the strip its grid leaves with one best-fit pair as a grid, and
tries a strip narrower than the part's bounding box when the part fits it turned (the least width
of its convex hull); the grid replaces the rows of pairs only when it places more. Its candidates
are ranked by grid count alone and it stops after ten in a row fail to improve, so it then also
tries the skipped candidates whose grid plus an optimistic estimate of their leftover strips could
still win, keeping one only when it places more parts; the estimate counts parts by their true
area, not their bounding box. An 8" gusset on a 16.85 x 60 strip fills 20 that way: six pairs slid
along their hypotenuse in an 8.75" column, and eight gussets at 45 degrees zigzagging up the strip
beside it, against 14 in a 10.35" column of seven pairs.

A grid tops its last column or row up with the parts of a pair that does not fit whole, which can
fill a strip that would hold more parts. The pair turned 180 degrees has the same bounding box, so
the grid dedup never tiles it to leave that strip open. The pairs phase therefore also tiles each
pair grid with whole pairs only, after the others, and refills the strip it leaves; that grid wins
only by placing more parts. Only fills without a quantity (Fill Plate, Fill Area) try it: in a
capped fill, such as Auto Nest's, the grid that wins by a part can end the sheet later. The cutout
lattice turns it off: it shifts its fill and crops it to the hole, and a regular grid keeps more
parts through the crop than a fuller but irregular one. Best-fit pairs are found by pushing one part
against the other from cross offsets a step apart (0.25"), so a pair held by two contacts at once
lands up to a step short of the second. Each landed pair also slides across its push, both ways, to
the next contact less than a step away. Two columns of 30" J-shaped bars, stacked bar on bar with
each leg tucked past the other bar's end, take 64.9" of a 96" sheet that way rather than 65.3",
leaving a 30.2" strip, where Fill had placed 30.

A strip's densest pair grid is also completed (`GridEndInserter`): the grid is moved to each corner
of the strip, copies of its parts slide in from the open sides at the position that strays least
outside the grid's band, then travel deepest, and the strip beyond is filled with singles and pairs
(without completing again). A completion replaces the strip's layout only when it places more. Each
slide pushes against every part of the grid, so positions are swept coarsely, then finely near the
best; a strip, a grid or a leftover strip is skipped when the parts its area could hold cannot beat
the best so far. Completing the three densest grids made a 60 x 120 sheet of small parts fill 23%
slower; one adds about 3%. The 30.2" strip above holds three bar pairs stood on end and one more bar
dropped 2.3" beside them so its leg passes under its neighbor's, with a pair lying under all seven:
33 parts, as laid out by hand.

Lattice's last strategy, TiltedRemnant, adds tilted parts beside the best layout when the room
left past it on the right or top is too narrow for the part at 0 or 90 degrees, such as a long
part beside a grid of the same part turned 90 degrees. It moves the layout flush to the low end
of that axis, so leftover room on both sides becomes one remnant, and also to either end of the
other axis, so the layout's slack forms one strip a tilted part's corner can tuck into. It tiles
the part at the most upright angles that fit the remnant's height and keeps only copies at least
the part spacing from the layout, tested on the outlines `NestLayoutCheck` uses. It is skipped
for circles, for an explicit rotation range, and once the layout holds the requested quantity.

After the strategies, the end-row refill (`EndRowRefiller`) works on the winning layout's
outermost row on each side. It pushes the row out into the slack before the work-area edge,
then slides it toward one end of the row. Copies of the row's end part then slide in from the
freed end, each at whichever position across the row lets it travel deepest. Every move is a
`Compactor` push, so parts keep the part spacing, and a copy counts only when it stops inside
the work area. The layout is kept only when the policy's comparer prefers it, and the refill
never goes past the requested quantity. A 7-inch hexagon cover on a 60 x 120 sheet at 0.25
spacing fills 180 in ten staggered rows of 18 with 2.7 inches above the top row. Lifting that
row straight over the one below opens a notch at its end where one more hexagon nests, so the
plate holds 181.

On a plate with clamps, interactive Fill (Fill Area and filling from a part) runs up to two
fills and keeps whichever layout the strategy ranks better (a tie keeps the first). When every
clamp in the fill area lies on one edge, the first fills the area with that edge moved just
past the clamp keep-outs, as a larger edge spacing would; it usually wins, so its previews are
the ones worth accepting early. The second fills as if the clamps were absent, then drops every
part that enters a clamp keep-out or sits too close to an existing part, and a whole copy of a
multi-part group when any member does: packing around the clamps usually gives a worse layout
than losing the few parts on them. With clamps on more than one edge only that fill runs. The
second fill reuses the cached best-fit pairs. Progress previews are filtered by the same check
(an unchanged preview is not checked again) and never fall below the first layout, so a preview
accepted early is clamp-clear. When a quantity is
requested and copies were dropped, the fill asks for that many more, up to two more times.
Pack and interactive whole-plate Nest still pack only into the clamp-free areas.

Whole jobs placed by these strategies fill the clamp-free areas first. When a plate has one
drawing to fill and that leaves demand unmet, the job also fills the sheet as if the clamps were
absent, drops the parts on them, and keeps whichever layout the strategy ranks better (a tie
keeps the clamp-free layout). The leftovers packed or placed as pairs after the fill, or on a
sheet with nothing to fill, keep off the clamp keep-outs as well: a pair sliding into place stops
where it touches one.

Lattice's rectangle best-fit phase compares a two-block layout with a spiral: four blocks turning
around a center, with the center filled again. The spiral starts from the rows and columns with
the least waste; those often overlap themselves, so it also tries every other combination of
four non-empty blocks and uses one only if it holds more parts than both. That spiral keeps
diagonal blocks equal, so it cannot make a pinwheel whose rows differ, such as four turned and
one upright along the bottom with three upright and one turned above (a 30.40 x 21.65 rectangle on
a 60 x 120 sheet, 9 instead of 8). The phase then also runs the Rectangles engine's pinwheel
search (`PinwheelPattern`, see [Pinwheel seeds](rectangles.md#pinwheel-seeds)) on its work area, with its
evaluation limit, skipping it when the parts in hand already reach the area bound, and uses
that pinwheel only when it holds more parts than the two-block layout and the spiral; ties keep
them. The search answers only with a true pinwheel that beats every guillotine layout of the
same area, so a better guillotine layout it finds is not used here.

Interactive/full-area box packing uses the same 90% work-area slack allowance as Rectangles.
A free box may absorb a slightly oversized side only at its right/top edge when that edge
coincides with the plate work-area boundary. Internal leftover edges keep the strict packing
tolerance, and actual part dimensions still determine spacing away from the plate boundary.
