# Cutting-planner native curve reuse

The opt-in 144-part synthetic grid probe measures only `CuttingPlanService.Plan`, not build,
fixture creation, assertions, desktop rendering or posting:

```sh
OPENNEST_RUN_CUTTING_PERF=1 dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj -c Release \
  --filter 'FullyQualifiedName~ReorderSearchTests.DenseGrid144_PerformanceProbe' \
  --logger 'console;verbosity=detailed'
```

Run separate fresh processes on the same machine with build and filesystem caches warm;
there is no in-process plan/JIT warmup, so these are first-call measurements. Compare
`Cutting144 elapsedMs`, `expansions`, `status` and `executionSha256`. The hash covers,
in planned cut order, each part's source ordinal, location and rotation, then its expanded
owned motions (including called hole programs): layer, rapid flag, exact start/end
coordinate bits, curve type and arc/circle parameters; it does
not claim byte-identical authored G-code flags or post output. The test also requires
a Ready, independently replayed result and exact source-part conservation. Without
the environment flag it skips. Timing is diagnostic, not a deadline assertion.

Each curve lazily keeps one private native `Entity` for its repeated contact and containment
queries; `ToEntity()` still returns a fresh object to every other caller. Lead scans skip a
material's contact queries (and a pierce zone skips the material) only when
`Extent.IsClearOfQueriesFrom` holds: the extents are finite, within
`Extent.WellConditionedLimit`, and apart by more than `ClearMargin` plus the query's reach plus
`SpanRounding` times their combined span. A fixed margin would be unsafe, because a long lead
beside a tiny circle can produce a numerical contact far from both extents. Rapid scans skip a
completed contour on `IsClearOf` (`ClearMargin` alone). After changing
either rule, retest the cutting-planner and native-contact regressions, especially near
tangencies, repeated or concurrent queries and incomplete material. Do not infer posted NC or
machine acceptance from this probe.
