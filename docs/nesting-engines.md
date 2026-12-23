# Nesting engines

Whole-job engines implement `INestingEngine.Solve(NestJob)` and are selected by name through
`NestingEngineRegistry`. Every automatic nesting front end validates engine output the same way;
see [automatic nesting and validation](automatic-nesting.md).

## Built-in engines

Engines are named for the jobs they suit, not for how or by whom they were built. Raster is the
exception, named for its method: what it offers is a quick first plan, and speed alone does not mark
out a kind of job. The whole-job engines' code lives in
`src/OpenNest.Engine/NestingEngines/<Name>/`, their tests in
`tests/OpenNest.Engine.Tests/NestingEngines/`. Lattice, Strip and the Remnant strategies are fill
code (`src/OpenNest.Engine/Fill/`, `src/OpenNest.Engine/Strategies/`) that whole jobs run through
`src/OpenNest.Engine/Jobs/Placement/`.

| Engine | Best for | Method |
|---|---|---|
| Default | Any job; used when no engine is named | Runs Irregular, Rectangles, Circles and Raster, plus Vertical Remnant and Horizontal Remnant on a job of one part type, checks each layout with the layout check and keeps the best: valid first, then fewest unplaced parts, then lowest salvage-credited cost, then the largest compactness offcut, then the largest free strip at any size; remaining ties go to the earlier candidate in the order Irregular, Rectangles, Circles, Raster, Vertical Remnant, Horizontal Remnant |
| Rectangles | Plain and near-rectangular plates | Each part packed as the box of its material at its minimum-area rotation, using a maximal-rectangles free list, plus packings seeded with a pinwheel of one part type when it holds more than any grid or guillotine layout; the sheet that finishes the job is also squeezed into a shorter or narrower bin; stock chosen sheet by sheet by salvage-credited look-ahead cost, and the whole job also run large parts first with the small parts filling their sheets' gaps |
| Circles | Round parts: blanks, washers, flanges, gears by their tip circle | Each part packed as its minimum enclosing circle at centers tangent to two of walls, placed discs and clamp keep-outs, with hexagonal and square lattice seeds; bids only when every part is round; stock chosen as Rectangles does, plus whole-job runs preferring each stock and a tail re-plan |
| Irregular | Irregular profiles | No-fit-polygon frontier packing with gap filling, best-fit pairs and Lattice blocks, searched over six whole-job strategy variants and a tail re-plan, then rationed-block, [large-first](#large-first-variants), [grouped](#grouped-variants) and [banded](#banded-variant) variants, the [thinnest sheets again](#thin-sheets), [value correction](#value-correction), [sheet reduction](#sheet-reduction) and a [last-sheet squeeze](#last-sheet-squeeze), with each new best plan's [last sheet banded](#last-sheet-bands); under a [time limit](#time-limits) a quick plan first and seeded variants until the limit (see [Irregular search order](#irregular-search-order)) |
| Raster | A fast first plan of irregular parts | Each part rotation rasterized as a bit mask of its material grown by half the part spacing; coarse raster no-fit maps propose positions over the sheet and a grid four times finer settles each one; the job decoded greedily in 48 variants (orders, rotation sets, leftmost or frontier positions) and once offering every variant's sheet each round, stock chosen as Rectangles does, best by Default's ranking kept; in Default it runs second and ranks after Irregular, Rectangles and Circles, ahead of the remnant strategies |
| FlatBar | Flat bar: parts about as wide as the bar | Each stock read as a bar and cut in one row: the CutList packer and a best-fill search on part lengths less their self-nesting gain, then a slide-left pass that nests shaped ends and refills freed length; stock chosen bar by bar by whole-plan cost |
| Lattice, Strip, Vertical Remnant, Horizontal Remnant | Many copies of a few parts | The fixed placement strategies behind interactive fill; Lattice is the multi-phase lattice fill (linear, pairs, rectangle best-fit, remainder; rectangle best-fit also tries Rectangles' unequal-block pinwheels; the pairs phase fills the strip its grid leaves with rows of pairs when they hold more than single parts, and also tiles herringbone pairs: the part turned so a hull edge lies along a sheet axis, nested into its own row, with every other row reversed), and the remnant strategies run it ranked to keep the largest drop. In whole jobs, all four place a plate with any fixed or bounded part rotation by the rotation-aware ordered placer instead |

Each engine's plain description (`NestingEngineInfo.Description`) is shown beside its name in the
desktop engine lists. The main-window selection also picks Fill Area's strategy; a selection that
is not one of the four fill strategies (Lattice, Strip, Vertical Remnant, Horizontal Remnant) leaves
Fill Area on Lattice, and its tooltip says so.

When the job keeps parts one way (`NestJobOptions.PartOrientation`), the pipeline turns copies back
to their type's most common orientation on each sheet after the engine, wherever they fit in place;
the engines search as before. See [keeping parts one way](part-orientation.md).
Without it every engine runs as described here.

### Leftovers after a fill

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
tolerance (0.00001), while the runner's candidate validation holds the work area closer. In whole
jobs the four strategies move a part that far past the work area back to its edge
(`PlateNester.PullInside`); a part farther out is left for the validation to refuse.

### Default

On a job of one part type Default also runs Vertical Remnant and Horizontal Remnant, after Raster
and before Circles and Irregular, last in tie-break order: such jobs are often cut so the drop
beside or above the parts can be kept, and the remnant strategies leave the widest one. Their
layouts are offered like any candidate's (see [best plan so far](#best-plan-so-far)), so Auto Nest
can show a right-edge and a top drop side by side. A job of more than one part type gets no result
from them. Sheets whose drops are all narrower than the minimum salvage dimension tie on cost and
compactness offcut; the larger free strip, measured the same way with no minimum, then decides.

Neither Irregular nor Rectangles wins every job, even within its own lane, so Default runs both
rather than choosing by part shape; Rectangles adds little time and is also the fallback when an
Irregular layout fails the check. Default runs Rectangles first, then Raster, then the remnant
strategies, then Circles, then Irregular, so a search stopped early already holds a valid plan, an
irregular one within seconds from Raster, and Irregular can keep searching last; it chooses only
after all have run, in the order Irregular, Rectangles, Circles, Raster, Vertical Remnant,
Horizontal Remnant, so the run order never changes the choice and Raster wins only with a strictly
better score. A candidate that throws is skipped. Default routes the whole job: engines cannot share
a sheet, so a job mixing plain and irregular parts goes to both engines whole. Circles bids only on
round jobs (see [Circles](#circles)), so a job mixing round and other parts has Irregular,
Rectangles and Raster as its candidates; the remnant strategies take only jobs of one part type.

### Rectangles

Rectangles places irregular parts validly, but only as their bounding boxes; it never nests into a
notch or hole. Box sides account for how the layout check flattens arcs, so round-edged parts stay
valid at box contact.

#### Large parts first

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

#### Squeezing the last sheet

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

#### Pinwheel seeds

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
[the rectangle best-fit paragraph](#lattice-fill-rules) with the other Lattice fill rules).

### Best plan so far

Whole-job engines report each better whole-job plan as `NestJobStage.PlanImproved` with the plan
in `NestJobProgress.Plan`; desktop Auto Nest shows it as its "Best plan so far" sheet strip (see
[automatic nesting](automatic-nesting.md)). Plans are unvalidated proposals with no committed
counts, and the last one is the returned layout. They come before the plate commits, except the
fixed-strategy engines', which are their commits so far. Reporting never changes the search:
layouts are identical with or without a progress sink.

- Irregular reports whenever one of its passes beats its best plan so far: a strategy variant, a
  tail re-plan, a rationed, large-first, grouped or banded variant, a sheet reduction or a
  last-sheet squeeze. Under a time limit it reports a quick plan before them and, after them, any
  seeded variant that beats the best (see [time limits](#time-limits)). It also
  reports such a plan with its last sheet banded (see [last-sheet bands](#last-sheet-bands)) when
  that beats every plan reported, and then skips the search's next best plans until one beats it.
- Rectangles makes its cost-first run and up to three large-first runs (see
  [large parts first](#large-parts-first)) and reports the best finished job as its one plan.
- Raster runs its variants in parallel and reports the best finished job as its one plan.
- Circles reports when a stock-preference run or a tail re-plan beats its best result so far.
- Default scores each candidate plan as it ranks results (valid, fewest unplaced, lowest cost,
  largest compactness offcut, largest free strip, then candidate order) and reports it only when it
  beats every plan Default has reported, so a later candidate never shows a worse plan after a
  better one. A candidate result that reports no plans is offered the same way. When the chosen
  result is not the last plan reported (a candidate's plan can outscore every returned result),
  Default reports it last.
- The fixed-strategy engines (Lattice, Strip, Vertical Remnant, Horizontal Remnant) commit one sheet
  at a time, so after each commit they report the sheets committed so far as the plan; each places
  more parts than the last. A plan is skipped while reporting (receivers rebuild or validate the
  whole plan) has taken a tenth of the run, so a short run reports every sheet and a long one fewer,
  but the plan of a commit that ends the run (every part placed, the sheet limit reached, stock used
  up) is always reported. A plan's stop reason is that limit or, while the run goes on, no placement
  found. Under a time limit (`DeadlineNestingEngine`) they therefore return the sheets committed by
  the limit instead of failing. Desktop Auto Nest offers none of these plans as an alternative to a
  later one: a layout that is a better one cut short never is.

Plug-ins may report plans the same way; FlatBar does not.

An engine may also report a complete plan that lost to its best as `NestJobStage.PlanAlternative`:
another layout the desktop may offer beside the best (see [automatic
nesting](automatic-nesting.md)). Alternatives are optional, unranked and unvalidated, never the
engine's result, and reporting them never changes the search. Irregular reports the strategy,
grouped, banded and large-first variants and the best rationed one that did not beat its best (not
the seeded decodes of a search until cancelled), and with several stock sizes the plans each of
those passes found on a stock other than the one it chose: the sheets chosen so far plus a trial
sheet that took every remaining part (at most six from each decode). Default and a time-limited
solve report a valid plan or candidate result that did not beat the one shown. The nest server's
worker drops them.

### Time limits

`DeadlineNestingEngine` wraps any engine with a wall-clock limit. An engine that finishes in time
keeps its result, as does one that ignores cancellation and returns a result late. At the limit the
search is cancelled and the best reported plan that passes the layout check is returned instead
(ranked like Default ranks candidates, a tie going to the later plan), so the result may leave parts
unplaced; with no valid plan the solve fails with a `TimeoutException`. The caller's own
cancellation still cancels. A limited solve depends on the clock, so it is not reproducible, and it
can overrun the limit by however long the engine takes to notice cancellation. A limit can be any
positive time up to about 49.7 days. A best-fit pair search running when the limit hits cannot be
interrupted: Irregular stops waiting for it, and it finishes in the background and fills the shared
pool, so a later job of the same parts skips it; until then it still uses CPU. The limited engine
sees the job with `NestJobOptions.SearchUntilCancelled` set. Irregular then keeps going after its
normal search: it re-runs its six variants, and its grouped variants when they apply, with seeded
per-type weights on its placement rule (seeds 1, 2, 3, ...; each weight within e^±0.4), re-plans
the tail of any plan that beats its best, and reports it, until the limit cancels it. On Nestbolt's
`b-jakobs1` job, converted to a nest job and solved on one CPU with a 10 s limit, this took 5
sheets down to 4. Default passes the option to its candidates, and other engines ignore it;
Irregular also ignores it when the token cannot be
cancelled, nobody listens for progress, or the job has a single part type. Default runs Irregular
last for this reason.

Under those same conditions, where the solve can end only at the limit, Irregular first decodes
its first variant once without Lattice blocks and reports that quick plan, then runs its normal
search; a job with no type of three or more copies prepares no blocks, so it skips the quick plan.
Preparing blocks for each stock trial of the first sheet takes most of the first decode's time on
a big job, so the quick plan comes well before the normal search's first plan and delays it
little, as the no-fit polygons and pairs it builds serve that search too. The quick decode spends
its own work meter and shares only caches that depend on the job alone (no-fit polygons, pairs,
clamps), so the normal search makes the same decisions and reports the same plans as without it.
The quick plan is never a result of its own: the deadline wrapper keeps the best reported plan
that passes the layout check, which is the quick plan only when nothing reported later beats it,
and a solve that can finish on its own never makes one, so unlimited results are unchanged.

MCP `autonest_job` (see [automatic nesting](automatic-nesting.md)) and `estimate_set` take a limit
(`timeLimitSeconds`), as do the desktop's set estimates and MCP `renest_server_nest`, which spreads
one limit over its sheet-size trials (see [MCP nest server tools](mcp-nest-server-tools.md)).
Console and desktop Auto Nest and the server worker apply none. `DeadlineNestingEngine` starts its clock
with each solve, and a pipeline run can solve a job more than once (see
[filling cutouts](#filling-cutouts) and [common lines](#common-lines)), each time with the whole limit.

The cutout pre-pass runs before the engine but inside its limit, through `ICutoutPrepassLimiter`: under
`DeadlineNestingEngine` it may use up to half the limit and the solve after it gets the rest. When its
time is up it stops, keeps the bundles it had finished and leaves every other part as ordinary demand;
the layout is validated as always. An engine that wraps a limited one must pass the interface on.
Engines without a limit do not implement it and get the whole pre-pass, so their results are unchanged.

### Lattice fill rules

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
search (`PinwheelPattern`, see [Pinwheel seeds](#pinwheel-seeds)) on its work area, with its
evaluation limit, skipping it when the parts in hand already reach the area bound, and uses
that pinwheel only when it holds more parts than the two-block layout and the spiral; ties keep
them. The search answers only with a true pinwheel that beats every guillotine layout of the
same area, so a better guillotine layout it finds is not used here.

Interactive/full-area box packing uses the same 90% work-area slack allowance as Rectangles.
A free box may absorb a slightly oversized side only at its right/top edge when that edge
coincides with the plate work-area boundary. Internal leftover edges keep the strict packing
tolerance, and actual part dimensions still determine spacing away from the plate boundary.

### Irregular outlines, pairs and no-fit polygons

Irregular keeps nominal orientation bounds for line-only outlines, so an allowed rotation can
fit exactly between the configured plate-edge gaps. These bounds use original rotated line
endpoints, retaining material extents even when polygon cleanup discards short-edge chains.
Curved outlines retain conservative flattening-error padding. This does not relax part-spacing
footprints, no-fit polygons or layout validation tolerances; a part extending beyond the accepted
work-area bounds remains invalid.

Irregular fills gaps and open notches using outer profiles; as an engine it does not place parts
inside enclosed cutouts, but its packer also fills one cutout for the pre-pass described under
[Filling cutouts](#filling-cutouts). For a part with two or more copies it also offers its best-fit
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

### Lattice blocks in Irregular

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
pipeline fills cutouts before it (see [filling cutouts](#filling-cutouts)). Pairs or blocks seated
inside a cutout pocket by the engine itself are not implemented. The cutting order of parts nested
in cutouts is not the engine's either: the pipeline lists each insert before its frame, and Plan
Cutting cuts each insert first and refuses a kept order that does not. Operator acceptance of
in-hole nesting on Windows, through cutting and posted output, has not been recorded and remains
open.

### Stock trials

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

### Irregular search order

Irregular runs its passes in this order. The quick plan never becomes the best, and each pass
after the strategy variants replaces the best plan only by beating it:

1. Under a time limit, a quick plan without Lattice blocks (see [time limits](#time-limits)).
2. Six whole-job strategy variants, each also keeping a stock that finished the job when the
   per-sheet estimate passed it over for a plan that ended up dearer, then a tail re-plan of the
   best.
3. When a Lattice block request asked for more copies than its rectangle can hold, the same six
   variants again with blocks rationed per remaining demand: each demand gets its own pattern and
   charge, so later sheets go without blocks, which some jobs need to fit on fewer sheets.
4. [Large-first variants](#large-first-variants).
5. [Grouped variants](#grouped-variants).
6. The [banded variant](#banded-variant).
7. The [thinnest sheets again](#thin-sheets).
8. [Value correction](#value-correction).
9. [Sheet reduction](#sheet-reduction).
10. The [last-sheet squeeze](#last-sheet-squeeze).
11. Under a time limit, seeded variants until the limit (see [time limits](#time-limits)).

Each plan that becomes the best also has its last sheet packed again as bands, beside the search
(see [last-sheet bands](#last-sheet-bands)).

### Large-first variants

The decode picks each sheet's stock by its look-ahead cost, which favors the densest sheet, and a
sheet of small parts packs densest; on a job mixing large parts with small ones it spends the first
sheets on the small parts and leaves each large part's sheet nothing to fill its gaps (see [large
parts first](#large-parts-first) for the same trap in Rectangles). So after the strategy variants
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

On a shop job (58 bars of 82 x 7, 32 strips of 43 x 6, 58 small plates and 140 interlocking
triangles, 1/4 stainless on seven stock sizes with salvage credit) the variants before it took 12
sheets: four of small parts first, then the bars six to a 48 x 96. Rectangles' large-first run had
7 sheets at 55,594 sq in net. Large first, the bars sit eight to a 60-inch-wide sheet with the
triangles nested beside them: 8 sheets at 54,144, reported 100 s into the solve.

### Grouped variants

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
than it is long. Like the other variants, none starts once the work budget is spent; each then has
a budget of its own. They run after the ungrouped search, so that search and its result are
unchanged; a grouped plan replaces the result only by beating it, and then has its own tail
re-plan. The search until cancelled takes grouped decodes in turn with the variants, with the
same seeded weights. On the help tutorial's parts (30 gussets, 20 ells, 10 plates, 12 flanges on
60 x 120 at 0.3 spacing) the layout ends at 34.9 rather than 38.1.

### Banded variant

Irregular then decodes the job once more in full-height strips along X (`BandedFill`), when the
grouped variants apply and every part has the same priority. A sheet that cannot take all the
remaining part area keeps whichever places more part area, the ordinary fill or strips largest part
first with one partial sheet carried: large and awkward parts go on the early sheets, and small,
skinny parts stay for the gaps of the later ones. Every other sheet is packed two ways and the
better sheet kept (a tie keeps the bands). A person nesting many copies of a few parts lays them out
in tidy columns; packing one part at a time instead leaves each group's last column ragged and
scatters the smallest parts into the gaps between groups.

- Bands: each type of three or more copies as its Lattice pattern (the pattern interactive Fill
  gives that part alone: circles stacked or staggered, hexagons tiled, L brackets interlocked in
  pairs) in the narrowest strip of full work-area height that holds all its copies. Bands stand
  side by side a part spacing apart, longest first, shortest first or largest part first,
  whichever packs better;
  then the copies held back from them and the types with one or two copies fill the gaps under
  the usual rule. On the better order each type's narrower bands holding fewer copies (at most
  four, or a third, fewer; at most two per type) are tried in turn, kept when they improve the
  sheet. So are each type's lower bands: up to three, each asked for just short of the last
  band's height, so each is a row or so lower (its search steps through three lengths and makes
  no halvings). A lower band leaves a strip along the sheet that the held-back copies and other
  parts fill, and can sit past a clamp rail whole. When the full band is taller than the height
  clear of the clamps lining the bottom or top edge, the first lower band is asked for at that
  height and searched like the full band, since it is the type's full band wherever a clamp is
  in the way. A lower band no longer than the full one, of as many copies, stands first in the
  full band's place: it takes the same length of sheet and leaves a strip beside it for the
  copies held back. The trials go round the types, every type's first alternative before any type's
  second, and may spend 25,000 work whatever the budget: building the patterns is charged to
  the same meter and can spend the whole budget, which used to leave the last types in the order
  no trial at all.
- That one pass stops at the first sheet no single exchange improves, which is often a band or
  two from a shorter one: a narrower band pays only once another band leaves room for the copies
  it holds back. So the search goes on from the bands the trials chose, taking the best single
  change round after round: one band exchanged for another of its type, or two bands trading
  places. When neither improves the sheet it tries every two bands exchanged at once, and ends
  when that fails too or after 1,000,000 work. A change is packed only when its bands alone,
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
  best finished sheet wins.
- Patterns grow in whole rows or columns, so each type's band is found by asking for the pattern
  just short of the last one's length, at most six times, then halving three times toward the area
  bound; types search in parallel, each on its own patterns, so the result does not depend on the
  order. Short of the length the parts' outlines take, that is: a part with arcs has bounds grown by
  its flattening tolerance, so just short of its bounds Fill returned the same pattern and the steps
  ended there (twelve 8" flanges kept two straight columns, 16.3" long, and never reached the
  staggered pair, 15.1"). A band cut short at the sheet's end that ends exactly there is likewise
  asked for again short by that tolerance, or its last parts would stand past the work area. Lower
  bands step down in height the same way. Before each strip, the
  searches the beam's partial sheets will need run ahead in parallel, each filling its own copy of
  the drawing; a pattern built ahead charges no work and adds no orientation until a search in strip
  order asks for it, so the work meter and the layout are those of building each pattern in turn.
  Patterns are filled one Clipper grid unit (0.0001) wider than the part spacing and certified at
  the spacing as the layout check and the runner judge it (`NestLayoutCheck.KeepsSpacing`): a pair
  the spacing outlines put too close is rejected only when the native contours agree. The outlines
  circumscribe arcs by more than the spacing slack, so certified on the outlines alone (`Clears`, as
  blocks and pairs still are) a part whose rounded end sits the spacing from its neighbor lost its
  band at every length. On a job of 177 and 77 copies of two round-ended links on 48 x 96 the larger
  link then packed one copy at a time, in ragged tilted rows, and the layout ended at 68.7; banded
  (seven interlocked rows of 23 with two rows of eight across the top, beside whole columns of the
  smaller link, whose last three copies sit in the gaps) it ends at 63.9, where a layout made by
  hand with Fill ended at 66.1. The README sample parts end at 102.4 rather than 103.5 for the same
  reason. Fill can also set copies in neighboring columns closer than the spacing (24 gussets in 59
  inches of height came back 0.04 apart at 0.3 spacing). The certification rejects such a pattern,
  and the search asks again just short of its length, where Fill has to choose another (at most as
  many retries as steps); it used to stop, leaving the type without a band.
- A band sits flush to the bottom. When that leaves members in a clamp keep-out, it also tries
  flush to the top and just past the clamps lining the bottom or top edge (the work area with that
  side moved in past the keep-outs, as the sheet-reduction pass packs it), keeping whichever holds
  the most; members still inside a keep-out go to the gap fill. Where a lower band of the type,
  of as many copies, would stand whole in place of a band that loses members, the bands are
  searched a second time with every such band replaced by the first one that does, and the
  better sheet is kept (a tie keeps the first search). Outlined sheets do not band.

Neither way wins every sheet. On the README sample parts (18 L brackets, 14 base plates, 18 clamp
jaws, 12 flanges, 24 gussets, 14 hex covers, 30 links on 60 x 120) bands end the layout at 103.5
(103.8 with the desktop's edge spacing and a bottom clamp rail) rather than 107.7 (108.6); with
about twice those quantities over two sheets, strips end the second sheet at 99.9 rather than 106.2,
and on the help tutorial's parts at 33.6 rather than 34.9. A saved nest of the sample parts on
that clamp-rail sheet, whose drawings start their contours elsewhere, ends at 102.4, where a hand
layout of it ends at 103.1; before the search went on past its one pass over the types' other
bands it ended at 103.1 too (104.0 for the manifest's drawings), and before the gussets banded and
the trials went round the types at 105.8. The longer search costs time: that nest solves in 43
seconds rather than 32. On a production job of 20 formed legs of
each of two sizes on 60 x 120 with a bottom clamp rail, the larger leg's full-height band could
not clear the rail, so three copies went to the gaps and the layout ended at 104.7; its band a row
lower (two rows of nine and two copies turned across the top), flush to the top, clears the rail
and leaves a strip below it for the smaller leg's last two copies, ending the layout at 103.9. It
starts while the work spent stays under three work budgets and replaces the result only by
beating it, with its own tail re-plan.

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
  sheets after it take the ordinary fill. Banding the last sheet has the same limit, per sheet.
  The work budget alone did not bound the pass: it is read only between strips and trials, and a
  job of five detailed parts on four stocks built patterns for hours.

Bands cost seconds of Lattice fills whatever their size, so each band pattern is charged at least
100,000 work when the search first asks for it (about two seconds of frontier work), and the strip
fills of one stock share one work budget over all the plan's sheets; once it is spent the sheet
keeps its ordinary fill. Charged by copies alone, a short band cost a few hundred units, and each
sheet of a job of a dozen sheets searched a minute of bands against a budget that barely moved:
on a job of 292 parts (seven 82" and six 43" strips with small plates) on twelve 48 x 96 sheets
the banded variant took 120 s, and with the charge 55 s, for the same layout.

### Last-sheet bands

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

The banded sheet stays beside the search. The search keeps its own best plan and runs as without
the pass, on the same work meter and Lattice catalogs: the pass has its own (its orientations
are numbered apart, as no-fit polygons are kept per orientation). A plan with the banded sheet
is reported when it beats every plan reported, and returned when the search ends without a plan
that beats it, so a result is never worse for it. The passes run one at a time on a worker beside
the search, which goes on meanwhile, so they add no wall time unless the search ends first (it then
waits for them). Plans are still reported in order: a plan the search finds after a banding
waits until that banding has finished and been reported. On the 292-part job above this took
about 40 s off the solve.

On the large-first job above, the nine-sheet plan reported 80 s into the solve ended its last
sheet (six 43 x 6 strips, 27 small plates and 106 triangles on 48 x 144) at 120.8, the triangles
scattered over the last 45 inches; banded 22 s later it ends at 114.6. The tail re-plan that
follows moves those small plates and triangles to a 48 x 96 ending at 95.8, which bands to 76.4.

### Thin sheets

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

### Value correction

Then Irregular decodes the variants again, two rounds of six, each with per-type weights on the
placement rule corrected by the plan before it (sequential value correction). A copy costs the sheet
area its sheet spends per unit of part area; a type whose copies cost more than the plan's average
gains weight and one packed densely loses it, within a factor of ten either way. So a type left on
thin sheets is favored in the next decode while there are still other parts to fill its gaps. The
pass needs three sheets and two part types, runs on a work meter of its own with at most one work
budget, and prepares no Lattice blocks. Four part types of 6 to 35 copies on 48 x 96 took 10 sheets
rather than 11.

### Sheet reduction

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

### Last-sheet squeeze

Last, before the seeded search under a time limit, Irregular shortens the last sheet of a complete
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

## Raster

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
log](#solve-log) records each that fails). Cutouts stay open, so small parts nest in holes; clamp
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

## Flat bar

FlatBar treats each stock's long work-area axis as the bar's length and lays parts in a single
row along it, so it is a one-dimensional cut list. Each part's length is its material extent at
the shortest rotation whose cross extent fits the bar's width; a part that fits no bar is
unplaced. Lengths carry one part spacing each, like a saw kerf.

Parts with shaped ends nest into their neighbors. FlatBar measures each part's self-nesting
gain once per stock by laying three copies the way the layout pass will and averaging the two
joints (so a part that only nests every other copy is not over-credited), and packs each copy at
its length less that gain; the first copy of each run pays the gain back.

Bar by bar, every available stock offers two candidate bars: the fullest bar of the CutList packer
(first-fit decreasing plus its swap optimization, or an exhaustive fewest-bars search for 25 items
or fewer) and the fullest single bar a bounded subset-sum search can fill from the remaining
demand. Higher priority numbers pack first in both. Each candidate is laid out, then the rest of
the demand is priced at the cheaper of each stock's cut-list plan and its repeated best fills. The
winner has the fewest unplaced parts of the most urgent tier, then the fewest unplaced parts, then
the lowest salvage-credited cost. Searches stop at counted node budgets, so results are
deterministic.

The layout pass starts each part box-to-box after the previous one and slides it back with the
Compactor push, trying each of its shortest rotations (so mitred ends nest by turning alternate
parts). Every slid pose is confirmed with `NestLayoutCheck.Clears` and backed off until it passes;
box-to-box always passes. Parts whose outline fills their box skip the slide. A packed part that
does not fit after all returns to the demand, and length freed at the end of a run is refilled
from it.

Limits: one part per position across the width, so narrow parts waste the rest of it; clamp zones
that reach the row block their whole clearance-expanded length; FlatBar is not a Default
candidate and must be selected by name.

## Irregular stock

A stock whose `NestPlateStock.Outline` is set (see [irregular stock](irregular-stock.md)) is
filled only by Irregular: its usable material (the outline less obstacles, eroded by the largest
edge spacing) becomes the `FrontierPacker`'s `PackBoundary`, built once per stock per solve on
the stock's spacing cache, with the rectangular work area as the packer's bounds. Rectangles,
Circles and FlatBar place nothing on it (`SheetByStock` skips it, their fit tests say no), the
single-plate fill strategies skip it in the runner, and Default keeps Irregular's layout when
it is the only valid one. The layout check rejects a part outside the outline or over an
obstacle, so a plug-in that ignores the outline is caught as any other invalid layout.

## Rectangular clamp zones

Whole-job Rectangles and Irregular exclude each stock's rectangular clamp zones, expanded on all
sides by its clamp clearance (`NestPlateStock.ClampClearance`: the rail's own `Clearance`, else the
bottom edge spacing). Part spacing is not added to clamp clearance; interactive fills, pushes and
the layout check use the same clearance. The fill strategies and pushes hold parts at least the
layout check's spacing slack (0.0005) off a zone whose clearance is smaller, zero included: the
check's keep-out is then the bare zone, and its outlines, rounded to a 0.0001 grid, could put a
flush edge inside it. Default runs and validates both lanes as usual. Empty clamp collections leave
the existing packing path unchanged; clamps never become requested or placed parts.

Every `Plate`, including plates the engine builds from stock, stores clamp zones relative
to the sheet's lower-left corner; `NestPlateStock.ClampZones` carries them in the signed
placement frame of part coordinates. Code that compares a plate's zones with parts, cuts
or motions maps them through `ClampZoneFrame.ToPlacement`, which reproduces the stock's
zones exactly; reading `Plate.ClampZones` bounds directly is wrong in quadrants 2-4.

Irregular prepares static rectangle obstacles and their cached no-fit polygons once
per stock per solve, separately from the part-spacing cache. Every orientation's initial
free region excludes these obstacles, including extra orientations introduced by pairs
or Lattice blocks. Blocks still size their proposals from work-area/placed-part rectangles;
member free regions determine whether the whole proposal can actually fit around clamps.
Open notches and material between clamps remain available. Inflated synthetic rectangles
are enclosed on the existing clipping grid before NFP preparation, retaining at least one
grid interval per axis so positive sub-grid clamps cannot disappear. Existing arc/grid
safety margins, covered-hole certification and cancellation apply without relaxed tolerances.

Rectangles blocks each clamp's keep-out out of its free list. When part spacing is so
large that the spacing-adjusted block would invert, it blocks a zero-width line at the
clamp edge facing the sheet interior instead: parts on that side keep the exact clearance
and the unavoidable extra exclusion falls toward the nearer sheet edge. Keep-outs narrower
than 0.001" on either axis are judged by a tolerance-free rectangle test
(`KeepOutOverlap`) in layout validation, interactive fill and the overlap check, so they
can neither crash validation nor be called clear.

Desktop clamp editing, the stock-size resolution of a nest's clamp rail, last-resort clamp
removal and the other clamp-aware tools are described in
[automatic nesting](automatic-nesting.md#machine-edge-clamps). Other engines and
plug-ins have not gained clamp-aware placement from this change.

## Repeating completed layouts

Rectangles and Irregular can skip repeated sheet searches after selecting one nonempty layout
whose normal sheet search has completed. The repeat count includes the first physical copy and
is limited by the scarcest requirement on that layout, remaining finite stock and the remaining
physical `MaxPlates` allowance. Parts absent from the layout keep their demand. A salvage-worthy
offcut does not prevent repetition: completion means the engine found no further supported
requested placement, not that no geometric packing exists.

Fast-forwarding applies only while exactly one stock entry remains available. Different stock
IDs count as alternatives even at identical dimensions. Irregular's forced-first-stock tail trial
still counts **all** remaining stock entries, not just that trial's restricted shortlist; it commits
the forced first sheet once when alternatives remain and resumes ordinary stock selection.
Candidates that cannot pass the existing candidate validator retain ordinary one-sheet allocation.
Cancellation never certifies a layout and is checked during physical-copy expansion.

Both engines continue automatically with residual demand in the same solve, including when a
layout's repeat count is one. There is no per-layout stop, confirmation or opt-in mode. Rectangles
retains both Global/Ordered packing modes and its priority guard. Irregular retains demand-dependent
singles, pairs and blocks, variant ordering and its existing work-budget semantics; saved work can
allow additional variants to run, so this is not a promise of historical pose equality.

Raw `NestJobResult` output remains one entry per physical sheet, with fresh placements and unique
instance indices, physical stock usage and physical progress counts. Irregular also retains each
physical copy in its working plan: its last-one-to-three-sheet improvement can return the removed
tail's finite stock, repack that demand, and replace just those copies while keeping the prefix.
Default inherits these fast paths by running the two engines; other engines and external plug-ins
keep their existing search behavior. Quantity-bearing presentation is a separate validated-pipeline
representation; repeating does not bypass whole-job validation or change cutting programs.

## Circles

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

## Filling cutouts

Every whole-job `NestPipeline.Run` (desktop Auto Nest, Console, MCP and API) first places parts
inside other parts' enclosed cutouts, before the selected engine, so every engine benefits and
none needs to know about holes. The steps below prepare frame-plus-insert bundles; the engine
places each bundle's frame as an ordinary part and never sees its reserved inserts.

Filling maximizes the job's material seated in cutouts (`CutoutSeatedArea`): every square inch in
a hole is saved from the sheet, so proposals compare insert outline area, never copies, and equal
areas keep the tighter or earlier proposal. A hole takes one large part over a crowd of tiny ones
of less area; a crowd of small copies still wins when it seats more.

`CutoutLatticeFill` (`src/OpenNest.Engine/Jobs/Cutouts/`) fills one closed cutout with copies of one
part. It runs Lattice over the cutout's bounds plus one part step on every side, then shifts that
lattice across a grid of offsets of up to half a step each way. At each offset it keeps the copies
whose spacing-grown outline lies inside the cutout, using the part's inner-fit region of the
inscribed, flattened cutout, and the offset keeping the most copies wins. Every returned pose is
then checked against the frame and the other copies with `NestLayoutCheck.Clears`, the test the
layout check uses. The method suits many small copies in a large cutout; a few large inserts are
meant for no-fit-polygon placement.

The internal `CutoutRouter` can propose copies from the shifted lattice, then search bounded
inner-fit/NFP sample points for remaining copies and other insert requirements. It keeps
original requirement IDs, reindexes accepted copies and checks clearance against the frame
and every previously accepted insert. Lattice shifts account for occupied poses before
quantity trimming; a pre-fill work limit declines giant grids and lets bounded NFP sampling
try instead. A null NFP proposal is not proof of geometric impossibility. No material-area
ratio cutoff rejects a possible placement: the measured 0.10 and 0.35 ratios guide
search order only. Below 0.10 it starts with the lattice fill for three or more copies;
between 0.10 and 0.35 it compares lattice-plus-NFP with NFP-only counts; above 0.35 it tries
NFP first, then the lattice fill if demand remains, taking the higher-count valid proposal.
Those comparisons are between copies of one part, so count and area agree.
A 0.20 NFP-only rule would lose a second 4-inch square in a 10-inch round hole.
Six geometry-only, anonymized shop-job probes and neutral ring fixtures informed
the search-order hints; these limited cases are not a global density guarantee.

Every such hole is also packed by `CutoutPackerProposal`: the Irregular engine's
`FrontierPacker` run with the cutout as its boundary (`PackBoundary`) in place of a rectangular
work area. Each insert orientation's free region starts from its inner-fit polygon of the
inscribed, flattened cutout eroded by half the spacing (the orientation's clearance footprint
carries the other half, so the frame keeps the full spacing exactly as another part would), less
the no-fit polygons of inserts already seated in the hole; the inner fits are computed once per
orientation per boundary. The packer then places every offered requirement at once under its
usual gap-fill and least-advance rule, so copies settle against the wall and each other instead
of at the first sampled point that clears. All six strategy variants pack the hole. The frontier
rule's first move in an empty hole is the least advance per area, which sends narrow small parts
first, so largest-first candidates follow: each of the 12 largest requirements opens the hole on
each axis with as many copies as fit, then up to three fewer (two wide bars can leave room for a
plate that a third bar would take), and the other requirements are offered around them one at a
time, largest first (`FrontierPacker.Fill` takes those seated parts as blockers). A hole's
largest-first candidates share a budget of 60,000 counted region updates and stop there; a single
requirement has none. The candidate seating the most area wins, and ties go to the tighter layout
(smaller bounding box of the placed inserts, then lower, then further left). Every pose is
certified with `NestLayoutCheck.Clears` against the frame, the occupants and the other poses, as
the lattice and NFP poses are; no tolerance is loosened. The router keeps the packer's proposal
when it seats more area than the lattice-and-NFP proposal, or the same area more compactly. Two
bars with quantity two, which the lattice never tries and the sampled NFP search scattered
across a tall window, now stand together against one wall. Without a boundary the packer is
unchanged: rectangular stock still starts from the work-area inner-fit rectangle, so engine
layouts are identical.

A nearly rectangular cutout (at least 0.97 of its bounding box) is also solved as a small knapsack
by `CutoutBoxProposal`. Inside the rectangle the flattened cutout holds, a deterministic beam search
over maximal free rectangles (`MaxRectsSheet.Carve`), bounded by a count of expanded states, places
or gives up the lowest-left free corner, and in other passes the leftmost-low one, to maximize
seated outline area. Boxes come from `BoxCatalog`, so they follow the rotation policy and the layout
check's arc flattening. A part filling under 0.8 of its box with two or more copies is also offered
with its half turn slid against it along each axis, which closes two triangles into one box; the
slide takes a few clearance checks where a best-fit search can take a minute for a new drawing, and
only pairs at least 0.05 denser than a single copy are offered. The three best selections are
certified with `NestLayoutCheck.Clears`, then `CutoutPackerProposal` drops the remaining demand into
what is left, with the boxes as its occupants. The router keeps this proposal only when it seats
more outline area than the others.

When the cutout is one circle and every insert fills at least 0.8 of its enclosing circle (discs,
washers, gears by their tip circle), `CutoutCirclePacker` first packs the whole insert list as
discs: largest first, at centers tangent to two of the hole wall and the placed discs, or at the
hole's center. It tries a wall-first pass, which starts at the hole's lowest point and reaches the
optimal counts for up to nine equal discs, and a center-out pass, and the pass seating more outline
area wins, the wall-first pass on a tie. So a single insert sits against the wall at the lowest
point, not concentric, and the room it leaves is one crescent that smaller round parts fill, largest
first. Each gap is the spacing plus twice `NestTolerances.ValidationOutline`, and every pose passes
`NestLayoutCheck`. Its result is the router's proposal for that hole: the lattice and NFP searches
never placed more there and were slow on round inserts, most of all when demand exceeds what fits.
`CutoutPipelinePrepass` builds quantity-one proxy instances for eligible closed-cutout frames. It
considers legal frame rotations without outer-perimeter symmetry reduction, shifts insert rotation
policies into the local frame, and reserves certified router poses by original requirement ID. It
can fill multiple holes and repeated/different frame requirements; inserts with a different priority
stay independent, and a hole smaller in area than an insert's outline (a bolt hole) is not searched
for it. A part whose every cutout is smaller in area than the job's smallest part outline (a strap
with bolt holes) is an ordinary insert: no part can land in its holes. Frames are bundled smallest
first, so a larger frame's round cutout can take, through `CutoutCirclePacker` only, a round part
with a cutout some part fits (a washer with an empty bore) or an earlier bundle as one insert: a
flange holds a washer that holds a smaller washer that holds a slug. Chains stop at 32 parts deep
(`CutoutPipelinePrepass.MaxLevels`), which only bounds the recursion: 58 ring sizes with random
bores chain ten deep. Lattice and NFP proposals never take such inserts, since they could seat a
part in a ring's bore or over a nested bundle's reserved inserts; non-round frames with such cutouts
stay independent. A frame's proposals and angles are compared by outline area seated, a nested
bundle counting its frame's outline plus its contents (all of that leaves the sheet), and ties keep
the flat router's proposal or the earlier angle. Holes are still filled one after another, frames
smallest first, each taking the most area it can from what remains. It uses the largest offered
spacing for every bundle because the current job contract cannot condition insert demand on the
stock selected later. Remaining demand is offered to the selected engine once. Only actually placed
proxies expand, recursively, to original frame and insert identities. An unplaced proxy's
reservations, including every nested frame and insert, return to the original unplaced demand; they
cannot be packed retroactively in that same solve. Engine indices and metadata are checked, then
every physical pose, stock, rotation, quantity and fulfillment is independently validated before
binding caller drawings. Forged or geometrically invalid composites return no bindable plates even
with invalid-result consent. Candidate evaluation progress is forwarded with unverified proxy
commitment counts zeroed; transformed proxy commits are hidden. Physical commits are reported only
after physical validation. Preparation is bounded to 16 base sweep-angle samples per frame
(automatic quarter-turns are all retained) and to 32 bundles that the lattice and NFP searches were
consulted for; past that a hole is offered to the disc packer alone. Round inserts in a round hole
are packed analytically and do not count, so a job of repeated rings bundles every copy, up to 4,096
bundles; 20 each of 58 ring sizes seats 700 of its 1,160 rings in bores, on 160 sheets of 60 x 120
where 32 bundles left 217. Remaining copies stay ordinary requirements. The spacing check answers a
part lying wholly inside another's cutout without its triangle test (`SpacingOutline.Overlaps`),
which a seated ring made as slow as it gets: every triangle pair overlaps and each piece is
subtracted by the whole cutout. Within one preparation, geometry reads and `NestLayoutCheck.Clears`
answers are replayed (`CutoutMemo`: same geometry, bit-identical poses), so repeated frame instances
and frame angles do not repeat that check, its main cost; layouts are the same as without the
replay. A hole's proposal is also replayed whenever the same frame, hole and offered inserts (ids,
remaining quantities and frame-local rotation policies) come up again: automatic-rotation inserts
ask the same question at every frame angle, and a second instance of the frame asks it again until
the first instance's inserts change the remaining demand. The lattice and NFP searches prepare the
frame's and the occupants' validation outlines once per search (`NestLayoutCheck.Prepare`) and test
each candidate against the small occupants before the frame, so a crowded window no longer
re-outlines and re-triangulates the frame at every candidate; the answers are those of the pairwise
check. Fixed legal proxy orientations are a conservative search choice, not full engine choice among
all legal orientations; unsupported bundles remain ordinary independent requirements.

`NestPipeline.Run` keeps a bundled trial that is valid and complete. Otherwise it also runs the
ordinary solve of the same job (with last-resort clamp removal, which the bundled trial does not
offer) and returns:

- the ordinary solve when the trial was refused, with the refusal on
  `NestPipelineResult.RefusedCutoutTrial` (never in `Violations`, since the refused trial has no
  bindable plates);
- the ordinary solve when the trial was incomplete and the valid ordinary solve places more
  physical parts;
- otherwise the incomplete trial, which is a keepable layout like any other incomplete result.

So with common lines off a job with cutouts may take up to two engine solves, and a job without
eligible frames takes one, exactly as before; common lines add up to two trials more (see [common
lines](#common-lines)). Expanded sheets list each frame's inserts immediately before the frame, at
every level (innermost first), so the committed part order cuts every insert before the cutout that
would release its slug. Leads are not changed: pre-post verification still warns when a host's hole
lead or an insert's lead meets the other part, or when a later reorder (by hand) puts the host first
(see [pre-post verification](post-verification.md)); Plan Cutting cuts each insert before its frame
and refuses a kept order that does not. Engine benchmarks call engines directly and do not run this
pre-pass; internal `NestPipeline.RunWithoutCutouts` is the ordinary-solve baseline for tests.

## Renamed engines

The registry maps names used by earlier releases (the first two shipped as plug-ins) so saved
desktop selections, scripts and API requests keep working:

| Old name | Now |
|---|---|
| `Opus55NestingEngine` | Irregular |
| `RectanglesNestingEngine` | Rectangles |
| `StockLadder` | Default |
| `Fill` | Lattice |

In v0.3.0 and earlier, `Default` was the multi-phase fill engine now named Lattice. `Default` now
names the choosing engine above, so saved selections, scripts and API requests that name it get
that engine. Fill-strategy calls (interactive fill, `PlateFillService`, console fill without
`--autonest`, MCP fill tools) still read `Default` and `Fill` as Lattice.

StockLadder, a greedy constrained-first engine kept out of the desktop list, was retired
because Default matched or beat it on every benchmark job, with and without salvage credit and
mixed sheet sizes. Every whole-job engine chooses among the offered stock sizes.

Gpt6Astra and Qwen38FlashNext are no longer shipped and have no alias. Once their DLLs are
deleted, a saved selection of either falls back to the default engine with the usual status-bar
warning; until then it runs the leftover plug-in (see [plug-ins](#plug-ins)).

## Common lines

Engines do not know about common lines. When the job's `NestJobOptions.CommonLineUsage` is on,
`NestPipeline` solves up to twice more, with each part that allows it offered as kerf-gap pairs (a
compound part): once with as many pairs as each quantity allows and once with about half the copies
paired, skipping a second trial that would pair the same counts. It expands the placed pairs into
parts plus explicit `NestJobCommonLine` groups and keeps a trial only when the level's ranking
prefers it; see [automatic placement](common-line-cutting.md#automatic-placement). Off asks the
engine exactly what it asked before. An engine or plug-in may return groups itself on
`NestJobPlateResult.CommonLines`; `NestLayoutCheck` holds members to the kerf only through that list
and only when the job allows common lines. Benchmark a level with `--common-lines <level> --kerf
<k>` against `--common-lines off`, reporting placed parts and absolute nested area.

## Solve log

To see where Default spends its time and what each part of it contributes, set
`OPENNEST_NEST_LOG` to a directory before starting any front end (desktop, console, MCP, benchmark
or server worker):

```powershell
$env:OPENNEST_NEST_LOG = "$env:TEMP\nest-log"; dotnet run -c Release --project src/OpenNest.Benchmark -- <jobs> --engines Default --parallel 1
```

Each Default solve writes `nest-<time>-<pid>-<n>.jsonl`, one event per line with `t`
(milliseconds since the solve started) and `event`, and a `.summary.txt` beside it. One Auto Nest
may solve more than once (trials by the pipeline), so it may write several. Only Default starts a
log: an engine chosen by name writes none. Utilization is part material over whole-sheet area.

| Event | What it records |
|---|---|
| `job` | Options, parts (quantity, area, size) and stocks |
| `candidate.start`, `candidate.finished`, `candidate.failed`, `candidate.noResult` | Each engine's time, validity and violations, unplaced parts, cost, per-sheet utilization |
| `default.betterPlan`, `default.chosen` | When the best plan improved; the winner, why, and its cost margin over the runner-up |
| `irregular.start`, `irregular.passStart`, `irregular.pass`, `irregular.skip` | Orientations per part type; each pass's time, work and whether it changed the plan; what was skipped and why |
| `irregular.decode` | Each whole-job decode: strategy, time, work, sheet trials, band patterns built, cost and per-sheet utilization |
| `irregular.tailReplan`, `irregular.reduceSplit`, `irregular.bandLastSheet`, `irregular.squeeze` | Whether each improvement attempt packed and what it saved |
| `rectangles.run`, `rectangles.chosen` | The cost-first and large-first runs |
| `raster.variant`, `raster.invalidVariant`, `raster.chosen` | All decode variants, best first |
| `circles.noBid`, `circles.run`, `circles.tailImproved` | Why Circles did not bid, or its runs |
| `solve.aborted` | Last line of a solve that was canceled or failed |

Lines are written as they happen, so a search stopped at a time limit keeps its log. The log only
observes; the variable never changes a layout. Logging adds scoring and file work, so take
benchmark timings without it.

## Changing an engine

Use the [engine benchmarking guide](performance/engine-benchmarking.md) for the command,
candidate-sheet controls, and comparison procedure.

- A change lands only when it beats the engine's current result on `OpenNest.Benchmark` for the
  jobs that engine targets, with every layout valid. Report cost, validity, unplaced parts and time.
- Placement must be deterministic: no clocks, unseeded randomness or environment variables. Budget
  work by counting it; wall time may stop work only through the cancellation token.
- Layouts must also match across platforms. Call `PortableMath` (`OpenNest.Math`) for Sin, Cos,
  Tan, Atan, Atan2, Asin and Acos in Core, Engine, IO and Data: `System.Math` calls the C runtime,
  whose last bit differs between Windows and Linux, and that bit was enough to nest the same job
  differently. `PortableMathTests.LayoutProjects_UsePortableTrigOnly` fails on a runtime call.
- Keep each engine's tests passing, including `EngineContractTests<TEngine>` (quadrants, overflow,
  priority, cancellation, stock and plate limits, determinism). Every layout in those tests is
  checked with `NestLayoutCheck`, the benchmark's validator.
- Engines may share code. Move a helper into shared Engine code when a second engine needs it,
  rather than copying it.

## Plug-ins

External engines still load from an `Engines/` folder beside the desktop, console, MCP or benchmark
executable. A plug-in implements `INestingEngine` with a public parameterless constructor and
registers under its CLR type name. A plug-in whose name matches a built-in engine, or a renamed
engine's old name, is skipped: a leftover `OpenNest.Engine.Opus55.dll` cannot shadow Irregular.
Leftover Gpt6Astra or Qwen38FlashNext DLLs still load as ordinary plug-ins until deleted.

## Cost basis and heuristic limits

`NestPlateStock.Cost` is nullable, immutable and per physical sheet. Every available stock must have
a finite positive cost, or all must omit it. Omitted costs preserve area scoring. The original
constructor and area-valued `NetSheetArea` retain their units. `NetSheetCost` applies proportional
salvage to explicit costs; geometric area still controls fit, utilization and material ordering.

Rectangles uses net cost in sheet trials and remaining-material estimates. Irregular
uses it in look-ahead, strategy comparison and equivalent-demand tail replacement.
Default compares valid equally fulfilled results by generic job score.
Fixed Lattice/Strip/remnant strategies rank priority fulfillment first, then net cost
for priced stock (gross area for legacy unpriced stock), then existing stable ties.
None guarantees globally optimal purchasing or explores every combination of patterns.

Without salvage credit, which desktop Auto Nest applies only when offering several plate sizes,
every complete layout on one stock costs the same. Default, Rectangles, Circles, Raster and
Irregular then break exact cost ties by `NestJobCost.CompactnessOffcut` (Irregular only after
preferring fewer sheets): the largest full-width or full-length edge offcut, measured as salvage
credit measures it but whatever the salvage rate. Unlike salvage credit, which gives nothing
without a positive minimum salvage dimension, the tie-break then counts any offcut; with a
minimum, only offcuts meeting it count. An outlined sheet has no offcut. Larger wins, summed over
a job's sheets. It is never part of
the cost, so it cannot outrank a cheaper layout or change a reported cost. Where offcuts tie, as
when every drop is narrower than the minimum, Default and Circles (and time-limited solves, which
rank as Default does) then take the larger free strip: the same offcut measured with no minimum.

`NestJobOptions.OffcutCut` narrows which strips count, for salvage credit and this tie-break alike:
`CutOffAxis.Horizontal` counts only the full-width strips at the bottom and top (the drop cut off
the end of a sheet), `Vertical` only the full-length ones at the sides. Unset, the largest of the
four counts. Set it when the leftover must come off one way, for example a shop that keeps only end
drops or a benchmark that scores the used length along one axis. Only benchmark manifests and code
that builds `NestJobOptions` directly can set it so far; the API, desktop, Console and MCP do not
offer it, and the desktop's expected-remnant display still shows the largest strip. Fixed strategies
keep their own no-salvage tie-break and ignore it.
