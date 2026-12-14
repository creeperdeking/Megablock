# Phase 6H and shared work capacity

In **City simulation**, the historical comparison options include **Adaptive routes** and **Queued capacity + adaptive routes**. The [spillback option](spillback.md) also uses adaptive work paths and a separate delay estimate. **Preview turn** and **Next turn** use the selection. Advancing saves the method and delay expectations. The next solve rebuilds routes and reservations. See the [turn guide](turns.md) for older saves.

The original 6H comparison includes the following methods. The fixed and strict shared variants remain test controls.

| Experimental method | Work paths per direction | Joint peak limits |
| --- | --- | --- |
| Fixed routes | One representative shortest path | No |
| Shared capacity | Same representative path | Yes |
| Adaptive routes | Primary and one congestion-aware alternative | No |
| Shared capacity + adaptive routes | Same alternatives | Yes |

The [bounded queuing follow-up](work-queues.md) adds two separate methods. Both allow one interval of waiting for shared service. The four methods below describe the original comparison.

**Work capacity** colours each road by its highest fraction reserved on the link or one of its signal movements. Select a road to inspect each share. Red means a positive allowance is exhausted in at least one ten-minute interval. Grey means no work reservation, which includes resources with no work allowance. **Road pressure** shows estimated requests, metering and local delay from the demand entering the last round. The **final check** estimates times again on the resulting hires and served shopping visits. A full work reservation can coexist with a short queue. Test an upgrade on the same input before inferring how many people it would help.

## What changes during a solve

1. Apply the existing free-flow departure screen. Competition, capacity cuts, congestion and allocation residuals never cause emigration. Preserve the existing economic offers, qualification tiers, separate office and ordinary vacancies, and staffed retail capacity. All four variants use the ordinary wage-sensitive proposal and exchange, with no fractional retention or congestion price. The fixed control isolates the change from splitting all equal shortest routes in the earlier experiments.
2. Pick a legal shortest continuation per destination and node, resolving ties deterministically with the existing path probabilities. Price the initial uncapped plan. For 6H, run one reverse search per active destination and direction with the corresponding road and turn delays. Directed link state preserves turn costs. The two paths can coincide. Shopping keeps the original shortest-path split.
3. Reuse those trees for up to five rounds. Move half the path share toward the cheaper alternative when estimates differ by over one second. If arbitrary splits could cross 5,400 s, initially use only the fastest eligible pair. The daily budget includes both connectors on each leg. Retry paths must pass the same combined limit. The two directions need not use the same route. Update expected delays by 25% without reservations. With reservations, keep initial expectations in round one, then use 65% of each new estimate. The uncapped forecast would otherwise exclude workers based on queues the reservations prevent.
4. For each distinct work-bearing profile, freeze road service and a feasible green split using the larger of initial offers and preceding work volumes by direction, plus the preceding shopping estimate. The first active qualification tier sets the plan for all tiers. Available service is clipped at zero after shopping. At every road or turn, **outward fraction × daily outward work vehicles + return fraction × daily return work vehicles** must fit this room. Convert hires to vehicles using attendance, mode share and occupancy. Overlapping peaks draw from the same allowance.
5. Give competing proposals the same fraction at each constraint, apply the tightest grant along each path, then commit only the hires supported on both legs. GP-055 retried proportional offers up to three waves in total. The game uses GP-056. After the first award, visit remaining eligible home and slot pairs once in wage-adjusted time order, breaking ties by home and slot index. Try the fastest legal pair first, then its substitutions in increasing daily time. Reserve the complete trip together, charging a shared resource on both legs if needed. This greedy step can favour short trips and earlier indices. It cannot prove a maximum feasible employment level.
6. Recalculate shopping from actual retail hires and independently rebuild the work volumes using the awarded shares. Fail above 1e-7 vehicles of work overdraw per bin or 1e-6 daily vehicles of reload error per resource and direction. Track any work allocation that would no longer fit after shopping changes separately. This overlap rules out settlement above 1e-7 vehicles per bin. It is measured against the frozen service plan. The congestion estimate recalculates its own signals, metering and queues.
7. Price the final demand without rematching. The check uses expected times by home and employer averaged over their awarded route shares. It compares with the matching estimates in each direction and sums absolute errors, weighted by workers. It cannot identify individual late arrivals. Keep the existing stability checks, require at most 1% movement of route shares and at most 30 s mean absolute discrepancy. The 90-minute eligibility rule is inclusive. Report the share **strictly below** 90 minutes and coverage of **all** positions separately.

All active home and employment pairs are priced, including unchosen ones. GP-057 also prices potential trips to or from inactive sites using expected delays on the original shortest paths. This matters for vacant land and for office-to-office access at the start of a warm turn.

These are strategic estimates. The peak constraint applies departure profiles everywhere along a path and allows no waiting to move work demand between bins during hiring. It can rule out commutes a queue could serve later. Frozen shopping, green splits and two paths per direction also limit the result. The estimate omits physical storage, spillback, arrivals and activity accounting. No LTM step, held or stranded vehicle stock, or physical return obligation applies. GP-027 remains unmeasured.

## Evidence and decision

**Keep the new methods experimental.** GP-053 splits 1,800 peak-hour places equally between two identical origins. Doubling bridge supply recovers all 3,600 hires. A simultaneous shopping peak leaves 900 places for work. Overlapping work curves also share a single limit. GP-054 opens a slower bypass and recovers the 1,800 missing hires. Moving the bottleneck to the evening switches the affected leg. Closing the return route triggers the free-flow departure rule. A closed or too-long bypass provides no relief.

GP-054 also checks an asymmetric bypass at the daily limit. Its 2,100 s outward and 3,300 s return costs add to 5,400 s at free flow. The initial test expected the extra 1,800 hires to persist. That expectation ignored the existing volume-dependent running time below capacity. The test checks 3,600 placements in the first round and 1,800 after positive delay pushes the bypass over budget. Adding 0.2 s to the alternative excludes it in the first round too, even though a blend with the shorter path could average under budget. The eligibility threshold is unchanged.

Each metropolitan layout has 2,000 blocks, ten million residents, five million workers and five million jobs, including 4.64 million office positions. All three use the same grid, homes, shops and job totals. Only the office locations differ. No workers left. Each result below used five rounds. **Changed** measures workers changing employer or employment status in the last round. **Error** measures the final commute discrepancy. **Reroute** means adaptive routes and **Both** combines them with reservations.

### GP-055 — original proportional retries

| Layout | Method | Hired (M) | Under 90 (hires) | Under 90 (positions) | Mean min | Changed | Error (s) | Wall (s) |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| distributed | Fixed | 5.000 | 99.39% | 99.39% | 43.0 | 0.68% | 113.13 | 60.3 |
| distributed | Shared | 1.815 | 100.00% | 36.30% | 31.2 | 0.98% | 2.99 | 119.6 |
| distributed | Reroute | 5.000 | 99.96% | 99.96% | 33.7 | 6.53% | 586.32 | 50.3 |
| distributed | Both | 1.853 | 100.00% | 37.07% | 31.5 | 0.94% | 2.88 | 114.3 |
| one | Fixed | 2.868 | 65.22% | 37.42% | 78.7 | 31.80% | 2807.81 | 49.0 |
| one | Shared | 0.731 | 100.00% | 14.61% | 28.5 | 0.08% | 0.03 | 46.2 |
| one | Reroute | 2.914 | 61.05% | 35.58% | 82.4 | 28.17% | 2974.76 | 54.9 |
| one | Both | 0.739 | 100.00% | 14.77% | 28.8 | 0.15% | 0.05 | 54.1 |
| four | Fixed | 4.156 | 58.41% | 48.56% | 83.3 | 44.00% | 2684.52 | 59.5 |
| four | Shared | 1.063 | 100.00% | 21.26% | 29.7 | 0.19% | 0.47 | 32.4 |
| four | Reroute | 4.171 | 56.91% | 47.47% | 86.0 | 40.83% | 2855.93 | 54.9 |
| four | Both | 1.090 | 100.00% | 21.81% | 29.9 | 0.56% | 1.71 | 58.3 |

[Round traces and input hashes](validation/network-results.json) include unmet shopping, pending gate demand, deferred offers, metering residuals, spillback risks, pay and staffing. Each work reservation passed its hard checks. The fixed control shows why matching alone is difficult. One-centre and four-centre match changes exceeded 30%, and repricing put many hires over budget. Rerouting alone shifted some demand but reduced below-budget coverage in both concentrated layouts. Reservations greatly reduced reversals while leaving 3.15–4.27 million workers unresolved. Retrying similar proportional offers repeatedly exposed each trip to its tightest constraint.

### GP-056 — ordered retries

| Layout | Method | Hired (M) | Under 90 (hires) | Under 90 (positions) | Mean min | Changed | Error (s) | Wall (s) |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| distributed | Shared | 4.916 | 100.00% | 98.32% | 10.2 | 0.73% | 0.01 | 65.1 |
| distributed | Both | 4.921 | 100.00% | 98.42% | 10.3 | 0.96% | 0.01 | 109.2 |
| one | Shared | 1.876 | 100.00% | 37.52% | 8.7 | 0.24% | 0.30 | 52.0 |
| one | Both | 1.896 | 100.00% | 37.92% | 9.1 | 0.92% | 0.34 | 57.7 |
| four | Shared | 2.437 | 100.00% | 48.74% | 9.6 | 0.39% | 0.22 | 48.0 |
| four | Both | 2.463 | 100.00% | 49.26% | 10.1 | 1.99% | 0.45 | 53.5 |

[Ordered retry traces](validation/spare-results.json) show fewer than 0.01 unprocessed workers per layout. In the combined method, retries accounted for 3.78, 1.54 and 1.90 million hires respectively. Employment changed by less than 0.03% of the workforce in each final step. All assigned mean OD commutes were below 90 minutes, yet only 37.92% and 49.26% of positions in the concentrated cities were filled. The 55–65 minute mean target was missed everywhere. Short commutes reflect both selection for proximity and the exclusion of much of the workforce. The timing and turnover improvements do not establish that the real city could not serve these missing workers.

| Combined result | Unmatched workers | Full road or turn limits | Shopping overlap (vehicles/bin) | Metering residual | Deferred gate offers | Unmet visits |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Distributed | 78,946 | 538 | 4.836 | 0 | 0 | 0 |
| One centre | 3,103,918 | 392 | 0.049 | 3.38 | 892 | 20,572 |
| Four centres | 2,537,222 | 869 | 0.130 | 2.36 | 1,179 | 0 |

All six ordered runs remain unsettled. Work reservations against the frozen plan had at most 5.7e-14 vehicles of numerical excess. The subsequent change in shopping demand exceeded the room available on at least one resource in each run. Both concentrated layouts also had unsettled metering. The combined four-centre run moved 1.49% of directional shares and 1.99% of workers, above the 1% settlement thresholds even though it met the 2% diagnostic turnover target. Final pending local demand and spillback risk counts were zero in the combined runs. A deferred offer is an estimate at a resource and may count the same trip at multiple resources.

**Follow-up.** GP-058 varies peak width and allows bounded waiting on the bridge. GP-059 compares both queued methods on the metropolitan inputs. The [queue results](work-queues.md) distinguish local reservations from commute estimates.

### Combined run with inactive-site costs

After GP-057, the [combined rerun](validation/network-confirmation.json) reproduced every recorded non-timing outcome from GP-056 on the same three hashes. With the inactive-site sweep, solve times were 95.8, 64.8, 54.7 seconds in distributed, one-centre and four-centre order. Cumulative thread allocations were 6.02, 3.80, 3.82 GB and process peak was 2.37 GB. The repeat covers the combined method only.

### Local interface check

On the editable Uniform zoning map with 548,000 residents, a hidden Godot 4.7.2 .NET preview showed about 246,427 hires, 13.4 minutes per round trip, 62.6% coverage of all positions and an unsettled result. One road showed 13.8% reserved, with the through/right movement at 100%. The preview cleared when switching methods. This was an interface check only. No turn was committed.

## Reproduction

Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428, working tree with planning changes based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8`. The workspace moved to `4150727a616507e2aa589a9a9d965ed0281681e5` during development. The archived runs include uncommitted changes. The generator in `tests/MarketTests.cs` hashes parcels, active sector stocks and settings with SHA-256. All recorded hashes match GP-051 for their layout.

Each series ran sequentially, single-threaded, one cold solve per method and layout after a tiny warmup. Timing includes graph creation, route and market preparation, matching, congestion feedback, and final repricing. It excludes compilation, startup, scenario generation, input hashing, result serialization, UI and save. Congestion profiles grouped the 144 ten-minute bins into 19 periods. Work reservations separately check every distinct combination of the four trip fractions during work bins. Times are indicative on a shared machine. Compare with the 180 s review target per layout. Small differences are inconclusive.

Thread allocation totals ranged from 2.57 to 9.05 GB per solve in GP-055 and 3.18 to 6.02 GB in GP-056. Process peaks were 1.64 and 1.75 GB respectively and include earlier layouts. GP-055 preceded adding the cached suffix index for ordered retries. Both series preceded adding the extra cost sweep for inactive sites in GP-057. All timings in the comparison tables refer to those runs. Archived reports use `Review.Filled` for total hires. Top-level `filled` counts only office staff. The round field `Refilled` was added with GP-056.

```powershell
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
& $dotnet build Megablock.csproj --nologo -v q
& $dotnet test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/network-' + [guid]::NewGuid().ToString('N')
$env:MEGABLOCK_NETWORK_MODE = 'None'
& $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.NetworkMetropolis
& $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.SpareCapacity
$env:MEGABLOCK_NETWORK_MODE = 'Both'
$env:MEGABLOCK_RESULTS = '.godot/confirm-' + [guid]::NewGuid().ToString('N')
& $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.SpareCapacity
```
