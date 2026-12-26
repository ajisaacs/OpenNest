# Plans and time limits

Part of [nesting engines](../nesting-engines.md), which says what each engine is for.

## Best plan so far

Whole-job engines report each better whole-job plan as `NestJobStage.PlanImproved` with the plan
in `NestJobProgress.Plan`; desktop Auto Nest shows it as its "Best plan so far" sheet strip (see
[automatic nesting](../automatic-nesting.md)). Plans are unvalidated proposals with no committed
counts, and the last one is the returned layout. They come before the plate commits, except the
fixed-strategy engines', which are their commits so far. Reporting never changes the search:
layouts are identical with or without a progress sink.

- Irregular reports whenever one of its passes beats its best plan so far: a strategy variant, a
  tail re-plan, a rationed, large-first, grouped or banded variant, a sheet reduction, a
  last-sheet squeeze or an interlocked last sheet. Under a time limit it reports a quick plan before them and, after them, any
  seeded variant that beats the best (see [time limits](#time-limits)). It also
  reports such a plan with its last sheet banded (see [last-sheet bands](irregular.md#last-sheet-bands)) when
  that beats every plan reported, and then skips the search's next best plans until one beats it.
- Rectangles makes its cost-first run and up to three large-first runs (see
  [large parts first](rectangles.md#large-parts-first)) and reports the best finished job as its one plan.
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
nesting](../automatic-nesting.md)). Alternatives are optional, unranked and unvalidated, never the
engine's result, and reporting them never changes the search. Irregular reports the strategy,
grouped, banded and large-first variants and the best rationed one that did not beat its best (not
the seeded decodes of a search until cancelled), and with several stock sizes the plans each of
those passes found on a stock other than the one it chose: the sheets chosen so far plus a trial
sheet that took every remaining part (at most six from each decode). Default and a time-limited
solve report a valid plan or candidate result that did not beat the one shown. The nest server's
worker drops them.

## Time limits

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

MCP `autonest_job` (see [automatic nesting](../automatic-nesting.md)) and `estimate_set` take a limit
(`timeLimitSeconds`), as do the desktop's set estimates and MCP `renest_server_nest`, which spreads
one limit over its sheet-size trials (see [MCP nest server tools](../mcp-nest-server-tools.md)).
Console and desktop Auto Nest and the server worker apply none. `DeadlineNestingEngine` starts its clock
with each solve, and a pipeline run can solve a job more than once (see
[filling cutouts](filling-cutouts.md) and [common lines](../nesting-engines.md#common-lines)), each time with the whole limit.

The cutout pre-pass runs before the engine but inside its limit, through `ICutoutPrepassLimiter`: under
`DeadlineNestingEngine` it may use up to half the limit and the solve after it gets the rest. When its
time is up it stops, keeps the bundles it had finished and leaves every other part as ordinary demand;
the layout is validated as always. An engine that wraps a limited one must pass the interface on.
Engines without a limit do not implement it and get the whole pre-pass, so their results are unchanged.
