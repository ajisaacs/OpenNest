# Irregular

Part of [nesting engines](../nesting-engines.md), which says what each engine is for.

## Irregular outlines, pairs and no-fit polygons

Irregular keeps nominal orientation bounds for line-only outlines, so an allowed rotation can
fit exactly between the configured plate-edge gaps. These bounds use original rotated line
endpoints, retaining material extents even when polygon cleanup discards short-edge chains.
Curved outlines retain conservative flattening-error padding. This does not relax part-spacing
footprints, no-fit polygons or layout validation tolerances; a part extending beyond the accepted
work-area bounds remains invalid.

On a job whose every sheet is a rectangle with no part spacing, straight sides touch instead
(`FlushSides`): each orientation's bounds are its exact box and its footprint is cut to that box
grown by 0.00015 and rounded outward to Clipper's 0.0001 grid. The flattening margin is kept on
every curve inside it. The growth covers what a position is rounded by, so a packed sheet passes the
layout check before anything is moved, with sides meant to touch up to 0.0006 apart. Each finished
sheet's seams are then closed (`SeamCloser`): gaps up to 0.0007 between facing boxes go and parts
whose boxes overlap move together. A part with nothing beside it to the left (or below) also shifts
by a hair when that lets more sides meet, such as a neighbor resting against two stacks at once. If
the closed layout fails the layout check, the sheet is closed without those shifts. If that fails
too, it is closed with care, again with shifts and then without: every group of interlocked parts
waits for all the parts below any of its members, and none moves past a part or clamp up to 0.2 away
that it faces, not even by a corner. Groups can lie below each other in a ring, as when tags are
stacked between two members of an interlocked group. They are settled in rounds until none moves any
more. When their overlaps keep pushing them on, or when the sheet fails the check that way too, the
groups of each ring move as one instead and stay as packed to each other. Care leaves open the seams
beside parts in each other's way: an interlocked group does not close up inside, so a stack between
two of its members keeps a gap in every column. It can also close fewer seams elsewhere, so it is
not tried first. A sheet that fails every try is kept as packed. On such a job the free rectangles
offered to Lattice blocks are found by cutting all the parts out of the sheet at once: touching
rounded corners leave a free island at every crossing, which made cutting them out in turn take
minutes on a large sheet. Only sides on a part's box coincide; a slanted or recessed side keeps the
margin. A job with an outlined sheet, or with spacing on any sheet, keeps the margins.

Irregular fills gaps and open notches using outer profiles; as an engine it does not place parts
inside enclosed cutouts, but its packer also fills one cutout for the pre-pass described under
[Filling cutouts](filling-cutouts.md). For a part with two or more copies it also offers its best-fit
pairs (two copies interlocked, as the Best Fit viewer shows them) alongside the single copies, and
places a pair where both members' free regions allow it. Each pair's internal spacing is re-checked
with the layout check before it is offered, and only rotations the part's policy allows are used. A
pair may introduce legal rotations beyond the sampled single poses; these remain eligible even when
none of the sampled singles fits the stock. Both members block space separately, leaving their
notches and intervening gaps available for later parts. A concave footprint is split once into
convex pieces (ear clipping, then merging across every diagonal whose removal keeps both ends
convex, all decided with exact integer cross products on the Clipper lattice); each concave no-fit
polygon is the union of the pairwise convex sums of the two footprints' pieces, which is the same
filled Minkowski sum the edge-pair sweep gives, at a fraction of the union's cost for outlines with
many vertices. The sums are unioned in stages, first those of each piece of the moving footprint,
then the results in neighboring pairs: one union of every sum meets each overlap of each pair of
sums, which took minutes for two outlines of a hundred vertices. A footprint the clipper cannot
decompose (self-touching, zero-area runs) keeps the single boundary/containment union. Any remaining
numerical hole is filled only when its entire ring is certified to lie in forbidden space,
preserving genuine enclosed placement pockets without changing spacing tolerances.

As it places nothing inside cutouts, the engine reads every part as its outline alone
(`SolidOutline`): the closed cutouts are left out of the drawings it searches pairs and patterns on
and of the spacing tests that certify them, which takes about a third off the time on perforated
plates. A part whose outline would change in any way without them keeps them. Layouts are checked on
the job's own geometry, holes included.

The pairs and the Lattice blocks below read each part through one private drawing per part
geometry, owned by the engine instance: pairs and blocks share it, and so do a pipeline's cutout
trial and its ordinary solve. The best-fit search itself runs once per part geometry and spacing
in the whole process: every drawing reconstructed from job geometry
(`DrawingJobMapper.CreateDrawing`) takes its unfiltered candidates from a pool in `BestFitCache`
keyed by the snapshot's exact content (mode and every motion value, bit for bit) and the spacing,
so a repeated or re-tuned Auto Nest of the same drawings, a fresh engine instance, another engine
or the cutout pre-pass skips the search and offers the same pairs. Candidates depend on the program
geometry and spacing alone, so a pooled set is the set the search would produce and placements are
unchanged. The search runs in parallel but keeps rotation and slide-offset order through its stable
area sort, so equal-area candidates come out in the same order on every run. The pool keeps the
512 most recently used sets (`BestFitCache.SharedCapacity`), outlives the private drawings
(`Invalidate` releases a drawing's entry, not the pool) and is in-memory only:
the sets saved in a `.nest` file belong to the caller's drawings and are not consulted here.

## Lattice blocks in Irregular

When remaining demand exceeds two, Irregular also offers Lattice patterns as optional
multi-member candidates, not as solid bounding boxes or a whole-job Lattice fallback. It searches
the empty work area and physical leftover space for up to two high-area rectangles. Occupied
outlines are expanded by part spacing before rectangle search. Each sheet prepares blocks initially
and after its first placement, for up to four high-demand-area types; each type has at most eight
new Lattice preparations per spacing per solve. Repeated rectangles reuse private drawing/candidate
caches. Quantity-one and quantity-two requests never run Lattice blocks. A rectangle narrower than
the part at every rotation, or too small for three copies, cannot hold a block, so it is not
filled (for a block or a band); it still counts as a preparation and is charged as one, so the
layouts are those the fill would have given.

Block members are trimmed to remaining demand, mapped back to source-frame rotations, and checked
for legal rotations and internal material clearance before competing with singles and pairs.
Group-only rotations do not expand the single-part rotation choices. Placement intersects all
member free regions and subtracts each placed member separately, preserving usable gaps. A failed
or invalid Lattice proposal leaves singles and pairs available. Blocks, like singles and pairs,
are never placed inside a part's enclosed cutouts: the engine stays hole-agnostic, and the
pipeline fills cutouts before it (see [filling cutouts](filling-cutouts.md)). Pairs or blocks seated
inside a cutout pocket by the engine itself are not implemented. The cutting order of parts nested
in cutouts is not the engine's either: the pipeline lists each insert before its frame, and Plan
Cutting cuts each insert first and refuses a kept order that does not. Operator acceptance of
in-hole nesting on Windows, through cutting and posted output, has not been recorded and remains
open.

## Stock trials

Each sheet of a decode trial-packs every stock still available and keeps the one with the lowest
estimate: its net cost plus the part area it leaves, charged at the best cost per part area any
trial reached. Once the block budget is spent, so no Lattice block can be prepared any more, a tail
re-plan's decode skips a stock whose least possible net cost (the whole sheet, less full salvage
credit) already exceeds the best estimate so far, and that over the remaining part area could not
reach a better ratio than the best so far. Later trials only lower the ratio and the estimates, so
the skipped trial could neither be chosen nor change the choice: each decode picks the sheets it
picked before. The stocks skipped are mostly large ones on the last sheets. Before the budget is
spent a skipped trial would leave block attempts and work unspent that a later trial could use,
changing its fill. The work meter counts only packed trials, so later tail re-plans and passes may
start where before the budget had stopped them. Whole-job variants still pack every trial: a skipped
stock may have finished the job, and their finished plans compete with the decode's.

## Irregular search order

Irregular runs its passes in this order. The quick plan never becomes the best, and each pass
after the strategy variants replaces the best plan only by beating it:

1. Under a time limit, a quick plan without Lattice blocks (see [time limits](plans-and-time-limits.md#time-limits)).
2. Six whole-job strategy variants, each also keeping a stock that finished the job when the
   per-sheet estimate passed it over for a plan that ended up dearer, then a tail re-plan of the
   best.
3. When a Lattice block request asked for more copies than its rectangle can hold, the same six
   variants again with blocks rationed per remaining demand: each demand gets its own pattern and
   charge, so later sheets go without blocks, which some jobs need to fit on fewer sheets. A box
   that came back with fewer copies than asked in either pass answers the other's larger requests
   without another Fill, charged as if filled.
4. [Large-first variants](#large-first-variants).
5. [Grouped variants](#grouped-variants).
6. The [banded variant](#banded-variant).
7. The [thinnest sheets again](#thin-sheets).
8. [Value correction](#value-correction).
9. [Sheet reduction](#sheet-reduction).
10. The [last-sheet squeeze](#last-sheet-squeeze).
11. The [interlocked sheets](#interlocked-sheets).
12. The [sheet gaps](#sheet-gaps).
13. Under a time limit, seeded variants until the limit (see [time limits](plans-and-time-limits.md#time-limits)).

Each plan that becomes the best also has its last sheet packed again as bands, beside the search
(see [last-sheet bands](#last-sheet-bands)).

## Large-first variants

The decode picks each sheet's stock by its look-ahead cost, which favors the densest sheet, and a
sheet of small parts packs densest; on a job mixing large parts with small ones it spends the first
sheets on the small parts and leaves each large part's sheet nothing to fill its gaps (see [large
parts first](rectangles.md#large-parts-first) for the same trap in Rectangles). So after the strategy variants
and the rationed ones, Irregular decodes the variants again with the large types ranked first on
every sheet: the frontier packer places a small type only when no large one fits, so the small parts
take the large parts' gaps and the stock choice weighs sheets built around the large parts. The
types split as in Rectangles, at a drop in minimum box area to half or less of the next larger type
with demand, the three widest drops each tried, widest first; ranks serve after priority, so a split
is skipped when no priority holds both a large and a small type. Each split's variants run on one
work budget (the first always runs); a plan replaces the result only by beating it, with its own
tail re-plan.

The pass runs on a work meter of its own and prepares no Lattice blocks, using only those the
strategy variants kept, so the grouped and banded variants after it run as without it: a job it
does not improve keeps its layout. It comes before them because they can take minutes on a big
job, and the large-first plan is often the one worth showing.

On a 288-part shop job of long bars, strips, small plates and triangles, the variants before it took
12 sheets and this pass 8.

## Grouped variants

After the large-first variants, Irregular decodes the job again with like parts
grouped (`GroupedFill`), when at least two types have demand and one has three or more copies. Each
sheet packs every such type as one group, in turn: the packer serves a type only when no type of
the same priority and lower group rank can still be placed. The copies held back from the groups
and the types with one or two copies then fill around them under the usual rule. Holding copies
back keeps groups dense: a group's last few copies often start a row of their own and block room
the next group could use whole, while placed last they drop into whatever gaps remain.

Per sheet, the search packs every order of up to four groups (more groups use the orders by total
area, part area and part size, each largest first and last), then holds back zero to four copies of
each group in turn, keeping each count that improves the sheet, for the three best orders. When the
sheet then holds everything, the best candidates and every order are packed again inside a strip
ending a quarter unit short of the best front (the packer's `reach`), at most four times, while that
still holds everything and improves the sheet. Sheets rank by part area placed, then net cost, then
compactness offcut. Grouped fills use singles and pairs only: Lattice blocks made each fill several
times slower for no denser groups.

The grouped variants front along the stock's length, and also across it when some stock is taller
than it is long. Like the other variants, none starts once the work budget is spent; each then has a
budget of its own. They run after the ungrouped search, so that search and its result are unchanged;
a grouped plan replaces the result only by beating it, and then has its own tail re-plan. The search
until cancelled takes grouped decodes in turn with the variants, with the same seeded weights. On
the help tutorial's parts the layout ends at 34.9 rather than 38.1.

## Banded variant

Irregular then decodes the job once more in full-height strips along X (`BandedFill`), when the
grouped variants apply and every part has the same priority. A sheet that cannot take all the
remaining part area keeps whichever places more part area, the ordinary fill, the ordinary fill
offered Lattice blocks (one part's pattern alone is often the densest sheet) or strips largest part
first with one partial sheet carried: large and awkward parts go on the early sheets, and small,
skinny parts stay for the gaps of the later ones. Every other sheet is packed as bands, as
strips and as strips of columns alone, and the best kept (a tie keeps the bands, then the strips).
A person nesting many copies of a few parts lays them out
in tidy columns; packing one part at a time instead leaves each group's last column ragged and
scatters the smallest parts into the gaps between groups.

- Bands: each type of three or more copies as its Lattice pattern (the pattern interactive Fill
  gives that part alone: circles stacked or staggered, hexagons tiled, L brackets interlocked in
  pairs) in the narrowest strip of full work-area height that holds all its copies. Bands stand side
  by side a part spacing apart, longest first, shortest first or largest part first, whichever packs
  better; then the copies held back from them and the types with one or two copies fill the gaps
  under the usual rule. On the better order each type's narrower bands holding fewer copies (at most
  four, or a third, fewer; at most two per type) are tried in turn, kept when they improve the
  sheet. So are each type's lower bands: up to three, each asked for just short of the last band's
  height, so each is a row or so lower (its search steps through three lengths and makes no
  halvings). A lower band leaves a strip along the sheet that the held-back copies and other parts
  fill, and can sit past a clamp rail whole. When the full band is taller than the height clear of
  the clamps lining the bottom or top edge, the first lower band is asked for at that height and
  searched like the full band, since it is the type's full band wherever a clamp is in the way. A
  lower band no longer than the full one, of as many copies, stands first in the full band's place:
  it takes the same length of sheet and leaves a strip beside it for the copies held back. The
  trials go round the types, every type's first alternative before any type's second, and may spend
  25,000 work whatever the budget: building the patterns is charged to the same meter and could
  otherwise leave the last types no trial at all.
- That one pass stops at the first sheet no single exchange improves, which is often a band or
  two from a shorter one: a narrower band pays only once another band leaves room for the copies
  it holds back. So the search goes on from the bands the trials chose, taking the best single
  change round after round: one band exchanged for another of its type, or two bands trading
  places. When neither improves the sheet it tries every two bands exchanged at once, and ends
  when that fails too or after 1,000,000 work. Then it goes on the same way with one more choice, no
  band at all for a type, its copies left to fill the others' gaps; offered from the start, that
  choice can lead the search away from a better sheet of all the bands. A change is packed only
  when its bands alone,
  credited every part, would beat the best sheet so far (the gap fill can only add to them), which
  leaves about a fifth of the changes to pack; once a sheet holds every part, a change whose bands
  run past the sheet's end is dropped the same way.
- Strips: each strip holds the largest remaining part, as its band (full or narrower) or as a
  column one to three copies wide that the part fills first, and every other part fills the
  strip's gaps, the largest piece at its leftmost, lowest point first, looking back one part
  length behind the strip. A pair counts as twice its part's area there, so without the part
  filling its own column first, pairs of smaller parts would take its strip. A beam of
  the four partial sheets densest so far (part area per length used) is carried strip to strip,
  so a strip is judged by what it leaves for the rest of the sheet, not by its own density; the
  best finished sheet wins. The strips are also packed as columns alone, which build no patterns:
  with bands in the beam a column that ends better can be crowded out.
- Patterns grow in whole rows or columns, so each type's band is found by asking for the pattern
  just short of the last one's length, at most six times, then halving three times toward the area
  bound; types search in parallel, each on its own patterns, so the result does not depend on the
  order. Short of the length the parts' outlines take, that is: a part with arcs has bounds grown by
  its flattening tolerance, so just short of its bounds Fill returned the same pattern and the steps
  ended there (twelve 8" flanges kept two straight columns, 16.3" long, and never reached the
  staggered pair, 15.1"). A band cut short at the sheet's end that ends exactly there is likewise
  asked for again short by that tolerance, or its last parts would stand past the work area. So is a
  pattern that takes the whole height it was given: its bounds stand past it, and without the second
  request the type would have no band at all. Lower
  bands step down in height the same way. Before each strip, the searches the beam's partial sheets
  will need run ahead in parallel, each filling its own copy of the drawing; a pattern built ahead
  charges no work and adds no orientation until a search in strip order asks for it, so the work
  meter and the layout are those of building each pattern in turn. Patterns are filled one Clipper
  grid unit (0.0001) wider than the part spacing and certified at the spacing as the layout check
  and the runner judge it (`NestLayoutCheck.KeepsSpacing`): a pair the spacing outlines put too
  close is rejected only when the native contours agree. Pairs and Lattice blocks are certified the
  same way. The outlines circumscribe arcs by more than the spacing slack, so on the outlines alone
  (`Clears`) round-sided parts set exactly the spacing apart fail and lose their densest pair, block
  and band. On a job of two round-ended links, keeping the larger link's band
  ends the layout at 63.9 rather than 68.7.
  Fill can also set copies in neighboring columns closer than the spacing (24 gussets in 59 inches
  of height came back 0.04 apart at 0.3 spacing). The certification rejects such a pattern, and the
  search asks again just short of its length, where Fill has to choose another (at most as many
  retries as steps).
- A band sits flush to the bottom. When that leaves members in a clamp keep-out, it also tries
  flush to the top and just past the clamps lining the bottom or top edge (the work area with that
  side moved in past the keep-outs, as the sheet-reduction pass packs it), keeping whichever holds
  the most; members still inside a keep-out go to the gap fill. Where a lower band of the type,
  of as many copies, would stand whole in place of a band that loses members, the bands are
  searched a second time with every such band replaced by the first one that does, and the
  better sheet is kept (a tie keeps the first search). Outlined sheets do not band.

Neither way wins every sheet: on one sheet holding all the README sample parts
(`test-data/readme-parts`) bands are kept, while on about twice their quantities over two sheets,
strips end the second sheet at 99.9 rather than 106.2. The pass starts while the work spent stays
under three work budgets and replaces the result only by beating it, with its own tail re-plan.

Building the patterns is most of the pass's time, each a whole Fill of its own, so three things
hold it down:

- A box that came back with fewer copies than were asked for holds no more, so its pattern also
  answers every other quantity of at least as many. It is charged as if filled, so the layout is
  the one filling it again would give.
- A stock is not packed when the sheets so far, that sheet and the least the parts left over could
  cost (their material at the cheapest rate any stock offers, or in whole sheets when there is one
  stock) already cost more than the best plan. The pass ends when no stock is left.
- The plan may build 300 patterns of plain parts (`MaxBandEffort`). A part of more than 50 outline
  points counts by the square of its points, because Fill tests outline against outline: a pattern
  of a part with 300 points takes a minute or more, a plain part's about a second. The types of one
  sheet's bands share what is left evenly and stop refining their bands when their share is spent,
  each keeping at least its first pattern; strips started after that are columns only, and the
  sheets after it take the ordinary fill. Banding the last sheet has the same limit, per sheet. The
  work budget alone does not bound the pass, since it is read only between strips and trials.

Bands cost seconds of Lattice fills whatever their size, so each band pattern is charged at least
100,000 work when the search first asks for it (about two seconds of frontier work), and the strip
fills of one stock share one work budget over all the plan's sheets; once it is spent the sheet
keeps its ordinary fill. Charged by copies alone, a short band would barely move the budget; on a
292-part job the charge cut the variant from 120 s to 55 s for the same layout.

## Last-sheet bands

The frontier packer is offered Lattice blocks only on an empty sheet and after its first
placement, a type gets at most eight block preparations a solve, none once the work budget is
spent, and the large-first and grouped variants prepare none. So the like parts that end a job,
behind whatever else is on the last sheet, go down one copy at a time and end ragged, and the
banded variant, which would lay them out as a person does, runs minutes later and replaces the
plan only by beating all of it. Someone stopping the search on an early plan got that ragged
sheet.

So each time a plan becomes the best, and again after its tail re-plan, Irregular packs its last
sheet again as bands (`BandedFill.Fill`): each type of three or more copies on it as its Lattice
pattern in the narrowest full-height strip, the bands side by side in the best of the three
orders, narrower bands tried in turn, the rest filling the gaps. Only full-height bands are
searched (no lower bands, no strips), which takes about half the Lattice fills of the banded
variant's sheet; a last sheet banded once is not banded again, and a plan the banded variant
made only when its tail re-plan changes it. It needs a complete plan, a rectangular last sheet
and a job of one priority.

The banded sheet stays beside the search. The search keeps its own best plan and runs as without the
pass, on the same work meter and Lattice catalogs: the pass has its own (its orientations are
numbered apart, as no-fit polygons are kept per orientation). A plan with the banded sheet is
reported when it beats every plan reported, and returned when the search ends without a plan that
beats it, so a result is never worse for it. The passes run one at a time on a worker beside the
search, which goes on meanwhile, so they add no wall time unless the search ends first (it then
waits for them). Plans are still reported in order: a plan the search finds after a banding waits
until that banding has finished and been reported.

On the large-first job above, an early plan's last sheet ended at 120.8 and banded at 114.6.

## Thin sheets

The decode commits sheet after sheet, so the parts it leaves for last fill their sheets badly, and
the tail re-plan takes up only the last three. On a job of many parts those sheets also go without
Lattice blocks: a type gets eight block preparations a solve and none once the work budget is spent,
so its last copies go down one at a time. So on a complete plan, Irregular takes the parts off every
sheet filled below the plan's average, and off the last sheet, and decodes them again under the six
variants as a job of their own, on a work meter and Lattice catalogs of their own, within the stock
and plate limit the other sheets leave. Then it tries the thinner half of those sheets, and so on
while there are four or more: on production jobs fewer never saved material, only time. Sheets that
beat the plan's replace them and the sets start over from the new plan; two sets in a row that save
no material end the pass.

On a job of 700 parts of four types on 60 x 120, one type packs 14 to a sheet alone, but its last 16
sheets held 12 each; packed again, the job takes 48 sheets rather than 50.

## Value correction

Then Irregular decodes the variants again, two rounds of six, each with per-type weights on the
placement rule corrected by the plan before it (sequential value correction). A copy costs the sheet
area its sheet spends per unit of part area; a type whose copies cost more than the plan's average
gains weight and one packed densely loses it, within a factor of ten either way. So a type left on
thin sheets is favored in the next decode while there are still other parts to fill its gaps. The
pass needs three sheets and two part types, runs on a work meter of its own with at most one work
budget, and prepares no Lattice blocks. Four part types of 6 to 35 copies on 48 x 96 took 10 sheets
rather than 11.

## Sheet reduction

Then Irregular tries to drop a sheet from a complete plan of at most 40 parts on one rectangular
stock. It splits the parts over one sheet fewer (by area, largest first onto the lightest sheet,
then the same parts dealt out in a snake) and packs each sheet edge first (`EdgeFirstFill`); a
split that packs every sheet replaces the plan when it beats it, and the pass repeats while it
can. The frontier packer grows a layout from one side, so parts that fit only when the outer ones
hug opposite edges never meet there.

- Parts under 15% of the largest part's area wait for the gaps. Each large part is tried as the
  key, largest first (at most four); the others go to the corners, each in one of its two best
  corner poses, depth first, at most eight arrangements per key. A pose ranks by its gap to the
  corner, then the length of outline on the sheet edges, then how thin it is across the sheet,
  then its distance from the parts already placed.
- Clamps along a side move that side in past their keep-outs, as a larger edge spacing would, so
  edge parts sit flush with one straight line; a clamp off every side stays an obstacle. The
  small parts fill around the real clamps.
- The key takes any sampled orientation that fits. Failing that, `ContactFit` starts it in the
  largest free pocket and turns it by its contacts: every footprint vertex inside or near a
  neighbor, every neighbor vertex inside or near it and every outline vertex at the work-area
  edge is a linear constraint on a small move (dx, dy, rotation), and the least move meeting them
  all is taken until nothing overlaps. Three contacts then hold the part, so the neighbors set its
  angle; no angle list is sampled. Rotation-locked parts are never turned.
- The solver only proposes the angle. Orientations flattened at it, then 0.1 degree steps out to
  two degrees either side, are checked on the exact free region (no-fit polygons, unchanged
  spacing) until one fits.

On a job of ten one-off brackets (four 112-inch tapered bars, four gussets, two small plates) on
60 x 120 with a clamp rail, the bars stacked three to a sheet and the plan took three sheets; the
pass packs two bars, two gussets and a plate per sheet, the middle bar turned 4.4 degrees, on two.

## Last-sheet squeeze

Then Irregular shortens the last sheet of a complete
plan (`OrderedSqueeze`), when that sheet is rectangular and holds 2 to 30 parts. The frontier rule
lets the sheet state pick the next part and sends small parts first, so a part as long as the layout
can end up behind them and set the sheet's length. A person lays the big parts along one edge,
stacks the rest on them and drops the small ones into the gaps.

- The sheet's parts are packed again inside a strip ending 0.5% of the work area short of where
  they reach now. They go in a given order, largest first to begin with, each at the lowest point
  any of its orientations reaches across the strip, then nearest the strip's start. A part that
  does not fit is left out.
- A local search over the order looks for one that leaves none out: the best move of one part to
  another position, while a move improves the decode (less part area left out, then parts sitting
  lower), then the best order so far with three swaps from a fixed seed. Decodes that share the
  first parts of an order share those placements.
- A strip that takes every part is followed by a shorter one, starting from the order that
  worked, until a strip's search spends its work (600,000 counted blockers for 11 parts or more,
  less by the fourth power of the count below that) or the squeeze its total (3,000,000), or the
  strip has less room than the parts' area. Orders already decoded cost no work, so a search also
  ends after two rounds per part in a row that place nothing new: a few parts have few orders.
- A part that may turn freely is also offered every 30 degrees beside its catalog orientations;
  a part with a rotation policy keeps the catalog's. Positions are vertices of exact free regions
  (no-fit polygons, clamps, unchanged spacing), as everywhere in this engine.
- The strip runs along the stock's length, and across it too when the stock is taller than it is
  long; a job's `OffcutCut` picks the one axis its offcut counts on. The squeezed sheet replaces
  the plan's only when the plan then ranks better, so a result is never worse for it.

On a job of eleven one-off parts (two 55-inch plates, two rings, four sectors, an arc and two
strips on 48 x 96 with a clamp rail) the search ended the layout at 75.2 with a 55-inch plate
behind the sectors; the squeeze stacks both plates along the bottom with everything else above
and beside them, ends at 62.1, and leaves a 33.4 x 47.5 drop rather than 20.3 x 47.5.

## Interlocked sheets

Next, Irregular searches again each sheet of a complete plan that is rectangular and holds only a few parts (`InterlockSqueeze`): 2 to 12, in at most 64
different part mixes (the product of each type's count plus one). The last sheet goes first, then
the others in order; sheets of one stock holding the same parts are searched once, and the layout
found replaces them all. Which parts share a sheet never changes. The squeeze above orders the parts
but gives each the rotation that lies lowest, so parts that interlock only when some stand up, or
when one is turned to lie along another's slanted side, never do.

- Every rotation of every part left is tried on each partial sheet, as near the strip's start as it
  goes, then lowest. The strip ends 0.5% of the work area short of where the parts reach now.
- Partial sheets are compared only with others holding the same parts. Up to 400 are carried from
  part to part, shared evenly by the mixes and at most 200 for one: those that end soonest, then
  whose material lies nearest the start.
- A part that may turn freely is offered its quarter turns and up to 24 rotations that lay one of
  its two longest hull edges along one of a neighbor's (`ContactAngles`), the neighbor at a quarter
  turn. A part with a rotation policy keeps the catalog's rotations.
- Positions, clamps, spacing and the axes tried are the squeeze's. A sheet's search stops,
  keeping the sheet, at the first level that would start past 3,000,000 counted blockers, and no
  further sheet is searched once all of them have spent that much. A sheet replaces the plan's only
  when the plan then ranks better.

Three 48 x 31 plates with one slanted side and a smaller wedge on 60 x 120 left a 22.8-inch drop;
interlocked they leave 37.8.

## Sheet gaps

Last, before the seeded search under a time limit, Irregular moves parts of one sheet of a complete
plan into the scrap of the others. The passes before it pack whole sheets, so the room beside a
large tilted or slanted part stays empty while small parts shorten another sheet's drop.

- Each sheet's parts are offered to the others in turn, the last sheet's first. The frontier packer
  fills around the parts a sheet has, largest first, each as low as it goes; those stay where they
  are.
- A sheet with a drop takes parts only within the box its own parts reach, so its drop never
  shrinks. One without a drop is filled anywhere.
- The sheet the parts leave keeps the copies that reach least along it, or least across it when that
  leaves the larger drop, and is not packed again. With none left it is saved.
- The moves off a sheet are kept only when the plan then ranks better: a sheet saved, or more drop
  in all.
- Skipped for outlined stock, for jobs of more than one priority, as parts change sheets, and for
  jobs whose sides may touch (zero spacing), where moved parts would lose the edges they share.
- It ends before the sheet whose parts would take it past 150,000 counted blockers. Each better plan
  is reported as it is found, so a time limit keeps it.

On a 48 x 120 job whose last sheet held a long panel tilted to fit beside two more, the 20 small
plates beside the parts of the sheet before moved into the triangles the tilt left, and that sheet's
drop grew from 33.7 to 47.1 inches.
