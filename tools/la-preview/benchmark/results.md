# Los Angeles 2019 performance measurements

14 December 2026 · [Reproduction and timing definitions](README.md)

**Full LA stopped on memory before the first assignment.** The 253-block district completed twice. The largest timed district cost was checking proposed hires against shared road capacity and retrying. The ranking of those later phases across the whole metro remains unknown.

## Full opening

Two cold attempts loaded 12,726 blocks, 1,163 infrastructure edges and 813 freeway exit sites. Loading from the scratch copy took 12.18 and 11.58 seconds outside the turn timer. Snapshot preparation took 0.91 seconds in each. Road graph construction took 20.82 and 19.97 seconds for 47,273 nodes and 120,674 directed links. The second attempt split that graph time as follows.

| Graph work | Seconds |
|---|---:|
| Build perimeter segments, including interior checks | 14.25 |
| Associate access nodes with blocks | 3.09 |
| Split roads at block access points and exits | 2.29 |
| Connect surface roads | 0.25 |
| Build nodes and links and finish graph | 0.08 |

[PerimeterRoad.Edges](../../../src/Model/PerimeterRoad.cs) tests each candidate midpoint against the parcel list. [BoulevardGraph.FromParcels](../../../src/Model/TrafficGraph.cs) scans the access list for each parcel. These are candidates for indexing. The timer covered each entire stage.

The benchmark stopped at 22.52 and 21.40 seconds of turn work, after computing the network key. Windows reported 0.834 and 0.784 GiB of available commit. The next two travel matrices require 2.413 GiB. Route offset arrays alone add 2.844 GiB. The guard prevented an unsafe allocation. No out-of-memory crash was required to establish the limit.

A separate diagnostic ran [AccessRoutes.Compile](../../../src/Model/AccessRoutes.cs) for the same 256 evenly spaced destinations in each attempt. Search took 2.78 and 2.73 seconds, evaluating origin times took 0.07 seconds each, and policy compilation after search took 4.17 and 4.10 seconds. Each sample produced 351,660,760 bytes of policy arrays. Scaling that sample to all destinations gives **16.28 GiB** of retained policy arrays including offsets, or **18.69 GiB with the two travel matrices**. That exceeds the approximately 15.7 GiB remaining managed heap budget even if other applications free memory. This projection excludes object headers, temporary allocations and subsequent stages.

The next memory risk is [WorkDirection.Leg](../../../src/Model/WorkDirection.cs). At the opening's 11,427 worker origins and 9,627 job destinations, two directions × 80 bytes per pair would require another 16.39 GiB if all remain after departure screening. This is a sizing scenario. No work network was allocated. Full turn time, convergence, queues, employment and shopping results are unmeasured.

## Isolated district

Both independent runs used the same 253 blocks, 30 infrastructure sections, 28 exits, 959 nodes and 2,418 links. Cold 2019 to 2021 turns took **90.63 and 89.29 seconds**, excluding 11.30 and 11.36 seconds to load and prepare the cutout. Both finished all 30 updates and 31 congestion estimates, including the final review. Both remained unsettled. District timings cannot be scaled linearly to LA.

The second run added timers inside the job refill passes. The combined refill work took 51.90 seconds (57.3%) on the first run and 50.42 seconds (56.5%) on the second. The table splits the second run into non-overlapping intervals.

| Work | Seconds | Share |
|---|---:|---:|
| Road capacity checks for new hires, review and retry merge | 37.89 | 42.4% |
| Allocate remaining jobs, including retries | 12.53 | 14.0% |
| Recheck and retain prior hires | 9.89 | 11.1% |
| Price traffic, including signals, supply and storage | 5.77 | 6.5% |
| Check whether pay meets worker requirements | 5.41 | 6.1% |
| Monitor economic outcomes | 4.77 | 5.3% |
| Assign shopping visits and check road access | 1.73 | 1.9% |
| Final review, development and in-memory commit | 1.03 | 1.2% |
| Remaining work including setup, routes, initial grants, payroll and audits | 10.27 | 11.5% |

[FractionalHiring.Allocate](../../../src/Model/FractionalHiring.cs) proposes matches for remaining workers, calls [CorridorBudget.Refill](../../../src/Model/CorridorBudget.cs) to constrain both legs, and can retry when a cut frees positions. The 37.89 seconds include 24.70 seconds on the first road check and review and 13.19 on retry checks, review and merging. Individual methods inside those intervals were not timed separately. Across all markets, 1,148 allocation iterations generated 39,019,384 proposals. Proposal generation and acceptance took 5.45 and 4.01 seconds nested within the table.

Both runs allocated 9,747.8 MB cumulatively. Peak process working sets were 649.0 and 565.9 MB. Both ended with about 1.84 × 10⁻⁹ estimated vehicles outstanding, zero residual offers, zero deferred gate demand and 114,029.68 estimated unserved shopping visits. The repeat recorded zero held, with the outstanding amount queued. Physical stranded vehicles and empirical accuracy were not measured.

## Recommended sequence

1. Reduce retained route and worker–job pair storage first. Preserve the legal round-trip paths, both travel directions and eligibility of unassigned opportunities.
2. Profile the two refill passes inside the district, especially repeated route traversals and recalculation of open paths. Compare allocation, pay, shared capacity, unmet visits and commute results before accepting a speedup.
3. Index perimeter and access lookups to reduce the fixed graph construction cost. Verify the same links, gates and connectivity.

## Run identity

Working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5` with local changes. .NET 8.0.34 x64 Release, single-threaded solve, live developing turn with fractional hiring, spillback, adaptive routes and shopping feedback, paused demography, 144 ten-minute bins per price. Inputs below use SHA-256. The script hashes source and library files in its documented iteration order. The city and named save matched before and after the benchmark.

| Input | SHA-256 |
|---|---|
| City | `2AE56A628D6CB2F7B3466C90B72A61CAB760D80A59DEA540893150006DB7D177` |
| District after cropping | `431CACA51D68A8A9B1EC262D5C4E5D8B72822CC2066F7A6429DB45FC04EF9A5D` |
| Roads, templates and zones | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| Model and IO sources | `c3f95f08adb402dc2a6dd41a2b6ee7d021e52862d93890f320dae19702754e1c` |
