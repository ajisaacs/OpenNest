# Rectangles

Part of [nesting engines](../nesting-engines.md), which says what each engine is for.

Rectangles places irregular parts validly, but only as their bounding boxes; it never nests into a
notch or hole. Box sides account for how the layout check flattens arcs, so round-edged parts stay
valid at box contact.

## Large parts first

Picking each sheet by its look-ahead cost favors the densest sheet, and a sheet of small parts packs
densest. On a job mixing large plates with small parts that spends the first sheets on the small
parts alone and leaves each large plate a sheet with an empty strip beside it. On one shop job (35 x
57 to 65 x 89 plates, 5 x 28 angles and 9 x 4 tabs, 219 parts on five stock sizes) sheet 1 held 109
small parts and the plates followed one or two to a sheet, 28 sheets and 220,032 sq in in all.

So Rectangles also runs the job large parts first. The part types are split at a wide drop in box
area (to half or less of the next larger type; the three widest drops are each tried). The large
types nest alone, sheet by sheet as usual; then each of their sheets, in order, is packed again with
its own large parts and every small part still waiting, keeping the packing that places the most
material without dropping one of its large parts; whatever small parts are left get new sheets of
their own. The cheapest whole job wins (then the larger compactness offcut); a tie keeps the
cost-first run. That job now takes 27 sheets and 203,616 sq in, every sheet but the last
holding a plate with small parts in its gaps.

## Squeezing the last sheet

The fit rules pack into the whole sheet, so when the last sheet has room to spare they spread the
remaining parts out and rarely find the shortest strip that holds them. On one shop job (14 4.168 x
1.5 stops and 14 2 x 2 plates on a clamped 26 x 26 sheet) every rule stopped 8.0 high, while the
hand layout holds all 28 under 7.5 and leaves a half-inch-deeper drop. So when some rule places all
the remaining demand on a sheet, Rectangles packs that demand again into a bin cut shorter, and
separately narrower, running every rule and mode at each size. It keeps the tightest complete layout
along each axis that beats the whole-sheet ones, and the stock loop then picks among all of them by
cost and offcut as before (`SheetSqueeze`).

Whether a greedy packing fits is far from monotonic in the bin size (that job packs at 7.5 but not
at 7.62 or 7.74), so the sizes probed are stack heights, not halves of a range: sums of the parts'
spaced sides along the axis, starting at the bin edge or at the far side of a clamp the layout
reaches. The probes walk down from the best extent so far, spread over the probes left, and a probe
that fails never raises the floor. With more than 2048 stack heights the walk steps through the size
range instead. Each probe repacks every rule and mode, so the squeeze is capped by a count of box
placements (at most 12 probes per axis and 50,000 placements in all): a sheet finishing more than
about 2,000 parts is not squeezed. Sheets that do not finish the job are never squeezed.

## Pinwheel seeds

The free-list rules place one box at a time, so for many copies of one part they find grids and
guillotine layouts but miss non-guillotine ones. A 30.40 x 21.65 plate on a 60 x 120 sheet at 0.25
spacing packs 8 to a sheet greedily, and no guillotine layout does better; a pinwheel holds 9: four
turned and one upright along the bottom, three upright above, and one turned standing on the
bottom-right upright one, reaching into the top row.

So Rectangles also searches the first-order non-guillotine patterns of each part type in its two
turns (`PinwheelPattern`): two cuts along each axis split the bin into four blocks turning around a
center hole, which is filled as a fifth block, in both chiralities. Each block holds the better
single-turn grid, anchored at its lower-left corner, so every cut is a stack of the box's spaced
sides and the cuts are drawn from those stack lengths. Cuts at the edge or equal cuts give the plain
grids and two-block guillotine layouts, so a pattern is used only when it holds more than all of
those. Counts are capped at the type's remaining demand, and ties keep the smallest envelope, then
the first pattern found. Clamps at a sheet edge shrink the region searched by their depth; a clamp
counts as at the edge when the gap between them is narrower than the part's smallest spaced side
(with edge spacing under half the part spacing, clamp keep-outs start a little off the edge). The
pattern's boxes are then placed on the clamped free list, which drops any box a keep-out still
covers. A part type needs two orientations with different boxes; a curved part's turn need not swap
its sides exactly.

Each search is bounded by a count of pattern evaluations (1,000,000, about 10 ms), not a clock; a
part small enough next to the sheet to exceed it is not searched, since such parts already pack well
greedily. Nor is a type whose remaining demand a plain grid of the sheet already holds. Searches are
memoized for the solve by stock, part type, squeeze limits and demand (capped at the pattern's
most), and one solve spends at most 20,000,000 evaluations on them; once that is spent, nothing more
is seeded. A winning pattern seeds two more packings per sheet (best short side, global, and
bottom-left, ordered; one when the pattern meets the whole demand), which fill the rest of the sheet
from the free list and join the plain packings in the usual choice by cost and offcut. The plain
packings keep their order and the squeeze's probe count is set by them alone, so a job where no seed
is produced is unchanged. When a seed is offered but loses, it can still shift how the stock loop
prices the other packings, since its look-ahead charges the demand a packing leaves at the best cost
per placed material among all packings offered.

Only types of the highest priority with demand left are seeded, so higher priority numbers are
still served first. Squeezed bins are seeded the same way.

Lattice's rectangle best-fit phase runs the same search, unmemoized, on its own work area (see
[the rectangle best-fit paragraph](lattice.md#lattice-fill-rules) with the other Lattice fill rules).
