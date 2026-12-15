# Shared commuting routes / GP-162

14 December 2026. Working tree based on a40efef. The active method remains Fractional + spillback + adaptive routes on the quadtree, with development, shopping feedback, the daily 5,400-second eligibility test and the final independent review. This change concerns estimated employment bids. It does not simulate physical vehicle movement.

## How the allocation works

The all-tier capacity check already grouped trips by destination. Its road-only passes used a general tree traversal that also decoded turns. During refill, each bid walked both paths individually, with a second walk to find grants and reload accepted workers. [The previous capacity study](bids.md) describes the path caches.

1. [RoadSweep](../../../src/Model/WorkTree.cs) reads one destination tree at a time. For a file-backed tree, copy its compact road and suffix entries and origin offsets into reusable buffers. The order already puts the step nearer the destination before any step that feeds it. Sweep backwards to sum requests, forwards to find each path's tightest road grant. Local trips without an entry road contribute no load and get a ratio of one.
2. [WorkDirection](../../../src/Model/WorkDirection.cs) uses these road sweeps for the initial grants and subsequent availability checks. [RefillBatch](../../../src/Model/RefillBatch.cs) indexes bids by workplace for the morning and uses the existing home order for the return. Several slots at one employer remain distinct. The batch keeps an eight-byte pair of indices and an eight-byte ratio per bid, plus linear offsets. Buffers grow to the largest batch used in the market. No per-bid path arrays are retained.
3. [CorridorBudget](../../../src/Model/CorridorBudget.cs) uses the same service windows, remaining capacity and simultaneous bid rule. Route shares stay fixed. Only branches with positive shares participate in the minimum across both directions. Reload accepted quantities on both legs before committing usage. Release each cut in original home and slot order. Preserve the initial all-tier guarantees separately. The later congestion and travel-cost passes still include movements, signal waits and spillback.
4. The batching heuristic requires at least 32 bids per simulation site on average. Smaller retries retain the existing per-bid walker to avoid traversing nearly empty trees. This is a performance choice. No work or shopping opportunities are discarded.

[SharedRouteTests](../../../tests/SharedRouteTests.cs) checks the two implementations with known branch proportions, including detour replacement, slot multiplicity, grant minima, sparse retries and cancellation. The tests exercise both managed and file-backed route storage. Addition order differs when demand converges on a shared suffix, so live binary64 outcomes can differ in their last digits.

## Dense district

One cold Release run per implementation, .NET 8.0.34 x64, 144 ten-minute service bins, 298 simulation areas from 253 original blocks. The isolated crop excludes external opportunities. Timing covers snapshot through in-memory commit, excluding loading, building, Godot, archiving, saving and the diagnostic fingerprint. Allocation and peak memory include fingerprint collection. Elapsed time varies with system load.

| Measurement | Before | Shared trees |
|---|---:|---:|
| Complete turn, s | 113.065 | 91.266 |
| Refill requests, s | 15.820 | 5.534 |
| Refill grants and reload, exclusive s | 16.178 | 8.675 |
| Refill commit, s | 1.671 | 1.142 |
| Retention, s | 16.519 | 16.261 |
| Cumulative allocated MB | 7,966 | 7,967 |
| Peak process MB | 705 | 641 |

The two refill passes fell from 32.00 to 14.21 seconds (2.25 times faster). Total elapsed time fell by 19.3%. All 32,683,837 refill requests in 285 batches used the new traversal. Both runs made 130 retries, reached the 30-update limit unsettled and had zero held stock, deferred demand, residual offers and departures. Estimated queued and outstanding demand were below 2e-9 in both. Each reported 399,715.345 employed workers, a mean daily commute of 1,341.10 seconds, 158,789.766 served shopping visits and 113,505.667 unmet visits.

### Numerical comparison

A separate replay of both binaries reproduced each run's own fingerprint. The two fingerprints differ. For the 88,804 directed site pairs the largest absolute difference in either work leg was below 6e-11 s and no finite round trip changed sides of 5,400 s. Departure and catchment reports matched exactly. Comparing flows by origin and destination gave maximum changes below 5e-12 workers and 6e-13 visits. The 253 closing placements had identical active and built job totals and built housing per placement. The largest resident change was below 2e-12 people.

Some next-turn preference lists changed order. Matching offers by workplace ID, qualification level and office flag found identical keys. The largest difference in an area development diagnostic was 0.01070 workers in `JointDecisions.FromUnmatched`. The two solutions are very close on this district. Multi-turn equivalence and exact floating-point parity are unproven.

## Full Los Angeles opening

Same named Los Angeles 2019 input, 12,726 editable placements and 5,638 simulation areas. Each run ended at the 600-second guard, during the first refill request in the earlier [quadtree study](quadtree-turns.md) and during opening trade and shopping in the new run. Compare only stages that finished on both. The earlier full run used the same live quadtree solver before publication to editable blocks was wired in. The new run used the Next turn harness, but never reached publication. Some local builds and focused tests overlapped preparation on this machine. The stage timings are indicative single observations.

| Initial shared road check, seconds | Previous | Shared trees |
|---|---:|---:|
| Build offer table | 0.21 | 0.18 |
| Proposed loads | 27.46 | 1.30 |
| Limits and ratios | 53.67 | 6.93 |
| Accepted offers | 14.79 | 3.44 |
| Reload accepted work | 45.85 | 1.96 |
| Check remaining room | 63.97 | 3.84 |
| Total | 205.94 | 17.64 |

Both solves reached the fifth provisional payroll with 388,143,244 proposals. The six timers above cover one completed all-tier check in each run, excluding later refills. The measured stage was 11.7 times faster. The refills have no complete metro baseline. With the new code, 185,578,557 requests across ten batches took 108.24 seconds including limits, reload and commit. Request indexing and loading allocated 339.4 MB cumulatively. There were five road retries. Work proposals took 95.75 seconds, retention 58.83 s and reservation pay 53.98 s.

Peak process memory including load was 7,528 MB with 40,452 MB cumulatively allocated by the cutoff. The old run stopped much earlier in the algorithm, so the two memory peaks cover different workloads. Neither completed a feedback update. Full turn time, convergence, final queues, held and deferred demand, service rates and unmet visits remain unmeasured for the metro. No player save was changed.

## Reproduce

Run each command separately from the repository root with .NET 8 and Python. Fingerprinting is for districts only.

```powershell
python tools/la-preview/benchmark/run.py --district --fingerprint data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
python tools/la-preview/benchmark/run.py --ten-minutes data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~SharedRouteTests|FullyQualifiedName~SimulationBoundaryTests|FullyQualifiedName~CorridorTests|FullyQualifiedName~TurnStorageTests"
```

Local timing logs are `tools/la-preview/out/quad-next-full.log` and `tools/la-preview/out/tree-refill/{before-dense,tree-dense,tree-full}.log`. The latter folder also contains the local numerical audit. SHA-256 identifiers follow.

| Input | SHA-256 |
|---|---|
| City | 76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664 |
| Library | 35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3 |
| Dense district | C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3 |
| Previous metro Model and Io | e4b871111fd2c3081ef51f9a134cdcf6fe6dadffd814b91710c25aba146f96c9 |
| Previous dense Model and Io | 3f2d8af99ca6ae79adbeb5e7317c418ca05152cf1192e31666aa1bfc0a91df73 |
| Shared tree Model and Io | 17b99a584bf16842f203a231531641bfc4ba2ddeea7d352c8248bbc0d755d8f2 |
| Previous dense outcome | 5E4D252968EF74E7EA6FD1D8BB5661169D0EEFC757836FF64C1AEFF450AFD709 |
| Shared tree dense outcome | 09F3C6247D24AD0BFC2EDD9DACA647724F27193B685F5B58DCA449B7C25D6C68 |
