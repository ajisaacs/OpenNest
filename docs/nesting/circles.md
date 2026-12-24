# Circles

Part of [nesting engines](../nesting-engines.md), which says what each engine is for.

Circles (`src/OpenNest.Engine/NestingEngines/Circles/`) packs every part as its minimum enclosing
circle (`CirclePacking/Item`): the circle covers the layout check's outward-flattened perimeter,
so packing is never more lenient than the check. When any readable part fills less than 0.8 of
that circle (a square fills 0.64, a gear about 0.85), it returns everything unplaced without
reporting progress, and Default discards it at almost no cost. Holes are not used here; rings in
rings come from the cutout pre-pass, which hands the engine each nested chain as its outer frame.

Each disc goes, higher priority number first and then largest first, to the best feasible center
tangent to two of: the work-area walls, placed discs, and clamp zones grown by the clamp
clearance (square-cornered, as the layout check grows them). Discs keep the part spacing plus
twice `NestTolerances.ValidationOutline` between them. Bottom-left fills rows and left-bottom
fills columns; each also runs seeded with a hexagonal lattice of the type with the most remaining
area, and bottom-left runs over a square lattice too, which wins when only a few discs span the
sheet. A disc with no feasible tangent center for one radius is skipped for that radius and larger
ones. Sheets and stock are chosen by the loop Rectangles uses (`NestingEngines/SheetByStock`):
salvage-credited look-ahead cost, priority first, and repeated completed layouts. That per-sheet
estimate can take a large sheet first and still need a second, so Circles runs the whole job once
with a free stock choice and once preferring each offered stock, and keeps the best result as
Default ranks candidates (valid, fewest unplaced, lowest cost). The last sheet, and the last two
sheets together, are then re-packed onto each single stock and replaced when that lowers the
whole job's cost, so a small remainder does not finish on a large sheet.

Largest first sets two large discs side by side before any smaller one is placed, so a disc that
would fit between them, were they a little further apart, ends up beyond both. Rows and columns
therefore each run once more with the order searched (`DiscPacker.PackSqueezed`): the sheet's
discs are placed again by the same rule in other orders, taking the best move of one disc to
another position while a move makes the layout end sooner along the fill axis, and the room that
frees is refilled from the remaining demand (at most three rounds). Only sheets of 24 discs or
fewer are searched, within 600 decodes, and a sheet no order shortens offers no extra layout. A
shortened layout is listed first, along the sheet's longer side first, so it wins an exact tie
with the layout it shortens; a plain layout that leaves a larger compactness offcut still wins.
A 54, a 53 and a 20 inch disc on 60 x 120 at 0.25 spacing end at 111.1 with the 20 against the
top edge between the other two, rather than at the end of the sheet, and a 21 inch disc then
fits on the same sheet.

Decided for round parts, for future work:

- A round part's rotation, bolt-hole patterns included, does not matter after nesting. Rotating
  round parts to help the cut sequence was judged too complex for now; do not add it unless asked.
- Shortening the used sheet length is worth pursuing: it serves the same goal as the Vertical and
  Horizontal Remnant fills, the largest remnant a nest leaves.
- Keeping round slugs (the discs cut from ring and flange bores) as stock must be a setting, off or
  thresholded by default (for example by diameter and thickness); shops choose differently.
