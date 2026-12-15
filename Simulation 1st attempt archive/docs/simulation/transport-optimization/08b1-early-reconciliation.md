# 8B.1 · When to switch from supply sweeps to path searches

15 December 2026 · [GP-183](../../traffic/validation/scenarios.json) · [8A workload](08a-workload.md) · [Implementation plan](08-implementation-plan.md)

**Recommendation.** Use **128 sweeps with local search resets** as the candidate for the next experiment. It cut the median LA opening congestion profile from 97.95 to 53.77 seconds, a **45.1% saving**. Three home–workplace pairs crossed the daily budget. The faster 64-sweep option saved 70.9% but changed 783 classifications and flagged one more ramp. Keep the 384-sweep game default. These timings do not establish how fast a complete LA turn would run.

For [8B.2](08-implementation-plan.md#8b-build-a-reduced-congestion-solver), use the same handoff and reset on the detailed and reduced graphs. Retain the original 384 control as an independent reference. Before any gameplay switch, check a congested live case that actually hands off at 128, including a network edit and a near-budget employer. Neither district reached that handoff. A failed search or ledger check must remain visible.

## What changed

When a road lacks enough incoming supply for its proposed departures, a proportional cut can pass around a loop for hundreds of sweeps. The existing [solver](../../../src/Model/SpillbackStudy.cs) eventually removes the remaining excess along a path to a trip end or a downstream queue. The cut is equal on both sides of each intermediate road. Rechecks catch discrepancies from rounding. Choosing a path earlier can redistribute grants between branches even when the totals agree.

The [benchmark](../../../tools/la-preview/benchmark/AreaWorkEarly.cs) varies two decisions independently.

* **Handoff.** Try path reconciliation if forward work remains after 64, 128 or 384 sweeps. An interval that finishes earlier incurs no search. Reverse storage, per-source searches and rounding rechecks retain their original bounds. All 122,490 directed links, 367,470 road and signal resources and 938,829 movements remain in the LA calculation.
* **Reset.** The original breadth-first search fills a 122,490-entry parent array on every search. The optional local reset fills it once per reconciliation call and records every discovery, including the root, waiting branches and the final spare endpoint. It resets just those entries before the next search. Arc order and arithmetic stay the same. Require identical search counts and SHA-256 digests of every reconciled grant and directional work and shopping price at the same handoff.

The predeclared [registry](../../traffic/validation/scenarios.json) asks for at least 20% lower median LA profile time including paths. Review every budget or settlement change, district differences above 0.1% of assigned workers or served visits and mean daily commute changes above one second. Hard checks apply on every pass. The mixed cycle in [SupplyChecks](../../../tests/SupplyChecks.cs) exercises both early handoffs, the full cap, both resets and the separate storage cycle.

## LA opening on identical movements

The frozen input comes from the live developing **Fractional + spillback + adaptive routes** opening with shopping feedback. It contains 5,638 sites. Of the 144 ten-minute intervals, 114 required processing. All comparisons use the same assignment, road-admitted shopping, coordinated signals, routes, profile weights and initially empty queues. Only the time of handoff can change outcomes.

| Forward limit | Intervals handed off | Searches | Roads dequeued | Rounding rechecks |
| ---: | ---: | ---: | ---: | ---: |
| 384 | 30 | 222,971 | 1,381,915 | 6 |
| 128 | 62 | 2,782,000 | 18,319,712 | 4 |
| 64 | 62 | 2,994,687 | 19,691,346 | 1 |

### Elapsed time in seconds

| Forward limit | Parent reset | Profile runs, in order | Median profile | Median supply | Median paths |
| ---: | --- | --- | ---: | ---: | ---: |
| 384 | Full, current control | 188.87, 97.15, 97.95 | **97.95** | 89.65 | 3.96 |
| 128 | Local | 61.18, 53.77, 53.51 | **53.77** | 45.41 | 3.49 |
| 64 | Local | 36.96, 27.94, 28.53 | **28.53** | 20.36 | 3.50 |
| 384 | Local, identity check | 96.81 | 96.81 | 87.55 | 0.47 |
| 128 | Full | 208.47, 95.15 | 151.81 | 139.76 | 76.67 |
| 64 | Full | 120.98, 74.37 | 97.67 | 86.75 | 65.56 |

Both local candidates cleared the 20% target. The **128** variant saved 44.18 s per opening profile, a 1.82× speedup. At **64** the saving was 69.42 s, a 3.43× speedup. Host speed varied substantially. The first three full-reset trials were slower, including the control. The last two controls agreed within 0.8 s. The two shorter full-reset series are diagnostic. In the second series moving to 128 with the old reset took 95.15 s against 97.15 s for 384. Resetting discovered entries at 128 brought that down to 53.77 s.

Across the 14 LA replays, audit time ranged from 3.20 to 8.19 s, storage from 0.35 to 0.67 s, cumulative managed allocation from 825.9 to 848.4 MB and peak working set from 548.5 to 589.2 MB. Median gross times including grant audits were 101.24 s at 384, 57.37 s at 128 local and 32.06 s at 64 local. The [log checker](../../../tools/la-preview/benchmark/supply_profile.py) verified every repeated digest, search count and price file at each handoff.

### Timing boundaries

The timer starts before coordinated signal setup and stops when the detailed spillback calculation returns. It includes preparation, forward sweeps, all path searches and rechecks, storage, commit and final gate pricing. It subtracts the measured grant snapshot, hashing, stream comparison and final digest cost. The full process also checksums entire checkpoint files outside the timer. Pass counters and small observer setup costs remain. Supply time is a subset of profile time and path time is a subset of supply.

The replay starts with verified movement requests. It excludes city and graph setup, hiring, route aggregation, the corridor audit, postprocessing for reports, door-to-door comparisons, later rounds and development. [GP-180](07-combined-routing.md#time-outside-the-routing-comparison) separately measured demand assembly and verification at 104.27 s. That cost remains. Adding seconds from different runs would confound changes in machine speed with changes in the solver.

The original search clears 489,960 bytes for each path. At 128 sweeps that means approximately 1.36 TB of logical array writes for 2.78 million searches, which dequeue only 6.59 roads each on average. This is a count of writes in the algorithm, independent of how many reach main memory. Local resets kept every grant and price identical at a fixed handoff, including the 384 control. The earlier handoff itself changes results.

### Grants and constraints

Against the original 384 control, compare all **107,026,506** movement grants after storage, just before commit. Absolute differences sum local vehicle-equivalents across movements, purposes and intervals. One journey can contribute on many roads. The control sum was 237,728,107.72.

| Limit | Changed slots | Absolute gap above 0.000001 | Sum of absolute gaps | Largest gap | Blocked roads |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 384 | 0 | 0 | 0 | 0 | 829 |
| 128 | 11,529,510 | 2,003,782 | 269.709 | 0.0941 | 829 |
| 64 | 11,662,159 | 5,118,660 | 26,747.964 | 8.9536 | 830 |

Both earlier handoffs changed grants in 102 intervals. The 128 run retained the exact blocked set. At 64 a single additional ramp, directed link 121215, crossed the blocked-entry threshold. Its control peak queue was 33.14 against storage of 35. Its morning work penalty rose from 3.708 to 3.916 seconds. Blocked entry is an estimated constraint. The model does not load physical queues.

| Limit | Max service excess | Max storage excess | Largest absolute class imbalance | Recorded rounding | Queued at midnight | Held |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 384 | 9.10e-13 | 1.88e-12 | 4.10e-7 | 1.35e-6 | 1.35e-6 | 0 |
| 128 | 9.10e-13 | 1.46e-12 | 1.38e-7 | 4.17e-7 | 4.35e-7 | 0 |
| 64 | 9.10e-13 | 1.31e-12 | 5.23e-8 | 1.51e-7 | 1.60e-7 | 0 |

All three met the 1e-7 service and storage limits and 1e-5 absolute balance limit per class. No shortage was discarded. Each direction requested about 2,336,403 work and 1,278,240 shopping vehicle-equivalents. Unmet shopping remained frozen at 2,199,919.98 visits. Pending downstream requests repeat across roads and cannot be summed as an additional stock. This is a planning estimate. Physical loading and independent empirical accuracy remain unmeasured.

### Travel consequences

The [opening review](../../../tools/la-preview/benchmark/AreaWorkReview.cs) reads all four directional prices per gate and verifies the graph, gates and settings. It uses the normal independent work price reader with cold direct routes, and the normal shopping reader with its weighted route ties. Both include access and parking. It checks free-flow minima and the inclusive **5,400 s combined daily** rule for work only. These are raw prices before smoothing, detour changes or new hiring.

| Limit | Purpose | Directional prices changed out of 734,940 | Changes above 1 s | Maximum absolute change |
| ---: | --- | ---: | ---: | ---: |
| 128 | Work | 244,900 | 0 | 0.0601 s |
| 128 | Shopping | 283,892 | 0 | 0.0501 s |
| 64 | Work | 271,434 | 10 | 2.4375 s |
| 64 | Shopping | 303,206 | 13 | 1.6690 s |

The audit covers 28,436,400 pairs of active residential and employment sites. It separates 10,664 disconnected pairs, leaving 28,425,736 reachable pairs. Of these, 9,965,604 were within budget and 1,786,222 were within five minutes either side of the limit in the control. These counts describe travel eligibility. Job qualifications, vacancies and competing applications can narrow actual choices.

The opening had **8,249,275 assigned pairs** carrying 4,444,298.51 workers. Every assigned pair was reachable. On independent raw pricing, 3,885,588.20 assigned workers were within budget and 209,760.50 within five minutes either side. The control mean was 2,952.952 s per day. This assignment was made before observing congestion. An over-budget result here records exposure before subsequent decisions.

| Limit | Pairs losing / gaining eligibility | Affected homes / workplaces | Assigned workers moving over / back under or onto limit | Homes / workplaces with an assigned crossing |
| ---: | ---: | ---: | ---: | ---: |
| 128 | 1 / 2 | 3 / 3 | 0.00056 / 0.07740 | 3 / 3 |
| 64 | 767 / 16 | 695 / 688 | 53.46152 / 0.10629 | 341 / 330 |

These are gross changes on fixed choices. A worker crossing the budget still holds the opening assignment in this replay. The 64 case skews toward longer return trips. At 128 every crossing must have started within 0.082 s of the threshold. Neither comparison is numerically identical to 384.

| Limit | Weight | Outward MAE | Return MAE | Daily MAE | Largest daily gap | Weight with daily gap over 1 s |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 128 | Reachable pairs | 0.000083 | 0.000745 | 0.000756 | 0.08112 | 0 |
| 128 | Assigned workers | 0.000024 | 0.000284 | 0.000290 | 0.08112 | 0 |
| 128 | Admitted shopping visits | 0.000199 | 0.000193 | 0.000340 | 0.03479 | 0 |
| 64 | Reachable pairs | 0.03389 | 0.28404 | 0.31324 | 4.63322 | 1,674,883 |
| 64 | Assigned workers | 0.01267 | 0.08534 | 0.09469 | 3.83249 | 24,696.70 |
| 64 | Admitted shopping visits | 0.04595 | 0.05330 | 0.09606 | 1.89822 | 6,470.26 |

MAE is the weighted mean absolute difference from 384, in seconds. Daily differences compare the sum of both legs. The worker-weighted mean rose by 0.000061 s at 128 and 0.07769 s at 64. A first audit incorrectly applied the assigned-trip reachability check to every potential pair. The corrected audit permits a disconnected opportunity only when it is also disconnected at free flow and under both price sets. An unreachable assigned journey still fails.

All 27,016,319 positive shopping rows were reachable. They represented 2,793,208.26 admitted visits. Their control mean round trip was 2,760.201 s. The separate comparison of all price sets took 388.56 s including setup, with 5,777.5 MB of cumulative managed allocation and 6,544.6 MB peak working set. That diagnostic stopped after checking both purposes. Its partial turn profile is expected.

## Live district previews

Each isolated [district](03-directional-transfers.md#sha-256-records) ran a cold developing preview once per configuration. Hiring, adaptive routing, shopping feedback, independent final repricing and development ran normally. The 384 control used full resets. The earlier handoffs used local resets. Times cover the forecast including the grant audit. They exclude loading the city and the final outcome fingerprint. The allocation and peak figures cover the process including the fingerprint.

| District | 384 / 128 / 64 elapsed seconds | Supply seconds in the same order | Updates and status | Cumulative managed MB | Peak working set MB |
| --- | --- | --- | --- | ---: | ---: |
| Suburban | 2.806 / 2.836 / 2.687 | 0.042 / 0.041 / 0.039 | 8, settled | 237–238 | 221–241 |
| Dense | 39.315 / 37.998 / 38.358 | 0.458 / 0.432 / 0.486 | 30, unsettled | 4,858–4,875 | 650–679 |

| District | Assigned | Unmatched | Unresolved | Vacancies | Mean daily commute | Visits served | Unmet visits |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Suburban | 32,872.89 | 72,655.95 | 0 | 0 | 1,082.55 s | 32,754.18 | 30,563.12 |
| Dense | 399,649.50 | 33,026.02 | 21,150.20 | 63,377.16 | 1,333.32 s | 158,390.33 | 113,905.10 |

All three settings agree at the precision shown. Both districts reported all assigned workers strictly below 90 minutes on final review. The largest final queue was below 4.3e-9, with zero held entries, deferred or residual offers. The dense hiring result still has unresolved workers.

* **Suburban.** One forward sweep sufficed. All nine grant and price fingerprints and the complete outcome matched [GP-182](08a-workload.md#sha-256-records).
* **Dense, 128.** The busiest interval finished exactly on sweep 128, leaving no shortage for the path solver. All 31 fingerprints and the complete outcome matched the control. This district cannot test a live handoff at 128.
* **Dense, 64.** The solver switched 229 times, using 13,346 searches. Every pricing pass differed from the control. Final assignment rows contained 75,563 pairs versus 75,471. Final assigned workers and unmet visits each changed by less than 0.000001, and mean daily commute changed by less than 0.000001 s. The largest absolute change in any reported 1,024-cell area's assigned workers was below 0.000001. Both final reviews counted 58 blocked roads. The outcome digest was `433F70CCF9C2FFF159FA94BF371E8352D9D8097B04951FF89D684D3E75285283`.

These are feedback checks. Supply occupied about 1% of these previews. Single-run differences here do not establish any district acceleration. Neither district tests behaviour near the commute limit as strongly as the LA opening.

## Reproduce

Run from the repository root with .NET 8. The stages are serial, with a ten-minute cancellation guard per benchmark process. The [GP-180 opening and work prices](07-combined-routing.md#reproduce) and [GP-182 frozen movements](08a-workload.md#run-locally) must refer to the same city, library and graph. The 384 run verifies the original grant and price digest and exact work prices. It writes an 856 MB reference stream in ignored local output. Each limit writes a separate directional price file there. Never combine inputs from different builds without checking their hashes.

```powershell
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --nologo -v q -p:UseSharedCompilation=false
$dll = "tools/la-preview/benchmark/bin/Release/net8.0/Benchmark.dll"
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
$logs = @()
function Invoke-SupplyMeasurement([string]$name, [string[]]$options) {
    $log = "tools/la-preview/out/gp183-$name.log"
    dotnet $dll --preview @options $city | Out-File $log -Width 4096 -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw "Incomplete run $name" }
    if ($name -ne "review") { $script:logs += $log }
}
foreach ($limit in 384,128,64) {
    Invoke-SupplyMeasurement "la-$limit-1" @("--supply-at=$limit")
}
foreach ($limit in 64,128,384) {
    Invoke-SupplyMeasurement "local-$limit-1" @("--supply-at=$limit","--supply-local")
}
Invoke-SupplyMeasurement review @("--la-routing-supply-review")
foreach ($area in "suburban","district") {
    Invoke-SupplyMeasurement "$area-384" @("--$area","--fingerprint","--supply-at=384")
    foreach ($limit in 128,64) {
        Invoke-SupplyMeasurement "$area-$limit" @("--$area","--fingerprint","--supply-at=$limit","--supply-local")
    }
}
Invoke-SupplyMeasurement la-384-2 @("--supply-at=384")
Invoke-SupplyMeasurement local-128-2 @("--supply-at=128","--supply-local")
Invoke-SupplyMeasurement local-64-2 @("--supply-at=64","--supply-local")
Invoke-SupplyMeasurement la-64-2 @("--supply-at=64")
Invoke-SupplyMeasurement la-128-2 @("--supply-at=128")
Invoke-SupplyMeasurement local-64-3 @("--supply-at=64","--supply-local")
Invoke-SupplyMeasurement la-384-3 @("--supply-at=384")
Invoke-SupplyMeasurement local-128-3 @("--supply-at=128","--supply-local")
python tools/la-preview/benchmark/supply_profile.py @logs
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~SupplyChecks|FullyQualifiedName~DecisionStudy.SupplyCycle|FullyQualifiedName~DecisionStudy.StorageCycle|FullyQualifiedName~TrafficRegistryTests"
```

### SHA-256 records

Local Release runs on .NET 8.0.34 X64, SDK 8.0.428, one solver thread, working tree based on `a40efef`. The initial build captured the full resets. The next added the local reset and [door-to-door audit](../../../tools/la-preview/benchmark/AreaWorkReview.cs). The corrected audit build ran the final travel comparison, districts and timing repeats. Input city, library and opening data match the [GP-180 records](07-combined-routing.md#reproduce). The raw logs and binary checkpoints stay local. The game and benchmark built without errors or warnings. All 108 selected live, analytical and registry tests passed.

| Artifact | SHA-256 |
| --- | --- |
| Initial benchmark DLL | `55D0B7B37163EEAF7A32DF1774950981BC4EA2C1273648C99DFD567E937957F0` |
| Benchmark DLL with local reset | `2201A1EE0D2AA601394F3A934605776AE7C6246443B12E1BA35C044C15E04563` |
| Benchmark DLL with separate disconnected opportunity count | `4E55850D8E8BF48E4E05C2CED52BE0D13D77A6AABE0261F77D127086C0834460` |
| Model and IO with both hooks | `947c546972d2209860cb67ed4db2aafabda11a87e15ce8fead49f108ff68830e` |
| Frozen movement file | `F62A133A37F852EC52C916B6A055EF382D9943941EDEA494702847A650AE8F44` |
| Control grant file | `ED855080244D830CB61A51E7CD0E5628EF8EA692C254C3B260F82E7CD9224638` |
| Control grants and prices | `06B4E44E330FFC6831F1DE5177ECB63EF8CF9A97160739CC61B7FACDF0FF646F` |
| 128 grants and prices | `5A9644C245A4646A2AF53496AE83400C07E14DACD2F49FEC1CBC73C0397CA0AE` |
| 64 grants and prices | `CF32E34743B34CD1644514B5267AEA1741BC28EBE41EB74E5AF885605C2749D9` |
