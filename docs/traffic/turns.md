# Employment feedback and block history

## Playing a turn

The default turn uses up to three rounds. In Job access choose **Fractional hiring** for the [6F experiment](fractional-hiring.md) or **Fractional + congestion prices** for the [6G experiment](congestion-prices.md). Both allow up to 14 rounds. **Show hiring rounds** compares employment, changed assignments, losses at the commute limit and restored flows in all modes.

1. Open **Traffic simulation → Job access → Preview turn**. This runs independently of **Calculate access**. Inspect job reach, travel costs, employment and the pressure map. A preview never advances the calendar. Temporary workplace moves and service tests from the [fixed-demand comparison](congestion.md) do not change the inputs to a turn.
2. Select a block in a block layer and scroll below the local summary. Edit the percentages and choose **Save this block and recalculate access** to change the actual scenario. Run **Preview turn** again to price the new traffic. The recalculated free-flow view makes it possible to distinguish supply changes from congestion.
3. **Next turn** on either tab accepts an unchanged preview or computes a new one. It saves the latest employment estimates and advances two years. While calculating, **Cancel** leaves the year and employment unchanged. A change to the input prevents the background result from being published. **Previous turn** is disabled because there is no restorable earlier city. Editor undo and redo stop at a committed turn.

The census shows the most recently saved result with its year. An **unsettled** result is provisional. The full turn view reports vacancies, departures, unmatched workers and the estimated commute distribution. [Adaptive averaging](adaptive-averaging.md) is a separate investigation of longer feedback runs.

## Who leaves

Before matching, check every worker group against active compatible positions, including filled jobs. A worker leaves if there is at least one such job in the city and every compatible job either lacks a legal road round trip or requires **more than 5,400 seconds even at free flow**. Count the worker as too far if some round trip exists and cut off otherwise. Exactly 90 minutes remains eligible. Missing cost information, no compatible employers, competition, congestion and failure to converge cannot trigger departures. This conservative rule applies to the current boulevard mode. Revisit it when other modes or housing searches are available.

The preview reports who would leave and estimates traffic for the remaining residents. **Next turn** applies those exits once. Each departing worker removes one resident. Other household members remain. Occupied dwelling equivalents fall proportionally and construction stays in place. The block records the remaining workforce share and qualification mix. Applying the old citywide worker rate to the smaller population every turn would repeatedly convert non-workers into workers and cause spurious exits. An explicit change to the city participation rate overrides the local share. Additional residents entered by the player supply workers at the city rate. Demolition and template downsizing have a separate displacement ledger.

## What changes during the calculation

- The solver freezes footprint, residents, active jobs, shopping demand and settings. It builds the existing directed boulevard network, compiles each shortest-route policy once and reads free-flow times from those same searches. A matching network and policy fingerprint allows reuse of the compiled routes in memory. Previous expected delays are saved per road and movement group for each work direction. They can be used after reloading. The key covers ordered geometry, connectors, capacities, legal directions and settings. Departure percentages are rounded to ten decimal places only for hashing to tolerate floating-point renormalization on load.
- Starting with those expected delays or free flow, allocate workers against available jobs. Each of at most three rounds aggregates the current employment trips plus shopping visits served under current staffing, estimates pressure and queues over 144 ten-minute bins, reprices all pairs, then rematches. The first cold observation gets full weight. Subsequent observations have weight 0.5 and the prior expectation has weight 0.5. Linearity of the fixed route splits lets the solver smooth gate delays before one cost sweep. It never averages assignments.
- Every resulting match must have legal access both ways and an expected door-to-door total at most 5,400 seconds. Check every home and employer balance with tolerance max(1e-7, 1e-10 × stock). Jobs within reach include unchosen opportunities. The [market calculation](markets.md) weights office and ordinary offers by expected pay and total commute time, with capacity constraints and a limited exchange repair. Some unmatched workers can reflect imperfect matching.
- Changed share is the minimum fraction of workers whose destination or employment status changed. Sum the common mass at each home and workplace and the common non-employed mass at each home, then subtract from the workforce. The matched time changes are mean absolute changes weighted by the preceding round's workers in each direction. The potential trip metric covers compatible, free-flow-feasible pairs weighted by workers times compatible positions. This detects changing costs even if everyone initially loses access. Count lost and restored home–work pairs separately from affected workers.
- Stop early when the changed worker and shopping shares are each at most 1%, at most 0.01 visits are numerically unresolved, both the sum of directional absolute changes and the potential mean change are at most 30 seconds, no eligible pair crosses the budget and at most 0.01 workers remain numerically unresolved or exceed the latest unsmoothed budget. Pending queues or metering residuals above 0.01 gate offers still flag the result as unsettled. These are engineering checks. Stability does not establish accuracy.

The pressure map reflects the demand **entering** the final round. The employment report uses the **updated** expected costs. The **Final check** prices the final assignments once more with their own work and shopping demand, without further matching. Report the worker-weighted mean daily round trip, share of filled jobs strictly below 90 minutes and that same count divided by all active positions. Exactly 90 minutes counts toward neither the strict under-90 metric nor the over-budget count. No matches means no mean or filled-job rate. The review targets are at least 90% under 90 minutes and a mean around 60 minutes (55–65 for reporting). They never lengthen short journeys or relax eligibility.

The [queue approximation](congestion.md) omits finite storage, spillback, dynamic route choice and later downstream arrivals from deferred requests. A virtual gate count can include the same trip at several resources. There are no physical departure, parking, stranded vehicle or return credits in this calculation. GP-027 remains unmeasured.

## What a saved block contains

City format 2 attaches a stable ID and independent stock record to each top-level placement. Nested templates remain design references. Version 1 copies and new stamps initialize fully built, occupied and active to preserve existing scenarios. Repainting an identical copy preserves the ID. Opening a legacy map initializes these values in memory and its next save persists them. The template format is unchanged.

- Housing built is a share of the zoned design. Occupancy is a share of the built stock. Dwellings are statistical equivalents derived from each zone's household size, including inherited designs. If any resident capacity lacks a size the dwelling count is unknown. A built vacant home differs from unbuilt capacity. The model can identify a block with occupied homes and no employed residents. It cannot infer the exact count of jobless households within a partially employed block.
- Each copy has a seed year for its age and sex distribution. Existing population schedules apportion the rounded headcount for display. The census pyramid still shows the citywide schedule for the current year. Local births, ageing, construction, internal moves, rents and immigration are future work.
- Built and active positions are stored by office, commercial, industrial, services and other uses. The manual percentages scale all sectors together. Staff and active commercial floor jointly constrain retail capacity. The last observation also holds economic indexes, payroll, staffing and shopping outcomes. The last employment observation retains worker, filled position, vacancy inputs, residual and commute information separately from current stocks.
- Reducing a template caps the affected built and occupied stocks. Increasing the design leaves room for development. The census records residents displaced and active positions removed by downsizing, replacement and demolition. Displaced residents are outside housed demand until a future housing policy handles them. Undo restores those counts along with the copy. Manual population edits directly set the scenario's starting totals. They are separate from displacement and simulation outcomes.
- The optional qualification test defaults to zero for both shares. Qualified workers compete first for restricted jobs. All remaining workers compete together for general jobs. Within a home, remaining qualified and other workers share general placements proportionally. Industry is independent of skill. Compatible catchments are averaged over the resident or job mix before capacity competition. Identical destinations are combined for travel. The physical weekday keeps its own single-group assignment and arrival ledger.

## Reproduce the checks

GP-037 through GP-040 are in the [validation registry](validation/scenarios.json). Use .NET 8, run the normal Release suite, then run one benchmark process at a time. The saved-city case reads the local open map. Each case saves only to a new scratch directory under the results folder. The synthetic templates supply statistical inputs directly, so their output folders are timing artifacts. Use the history test for actual round-trip save validation.

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/turn-' + [guid]::NewGuid().ToString('N')
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --no-build --filter 'FullyQualifiedName~TurnTests.SavedCity|FullyQualifiedName~TurnTests.Metropolis'
Get-ChildItem $env:MEGABLOCK_RESULTS -Recurse -Filter 'run-*.json' | ForEach-Object { Get-Content $_.FullName }
```

## Measurements on 12 December 2026

These historical timings precede the departure screen and additional final check. The raw over-budget counts below used the preceding demand, before final-demand repricing was introduced.

Working tree based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8`, Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428. One sequential model worker. One final cold and one subsequent warm sample per layout. The benchmark initializes a tiny one-site example before the two metropolitan layouts. The first turn uses the GP-036 inputs. For the second, the first residential site's occupancy is set to 95% with no change to the network. The saved city is the local **Uniform zoning** map and can change. All measured scenarios used one worker group.

Elapsed time includes snapshot, initialization, graph, route compilation or reuse, scoring, employment, commit and a scratch ProjectStore save. Input generation, hashing of the benchmark input, loading, executable build, editor rendering, map catalog copying, the physical weekday and later economic features are excluded. Preparation includes the initial match. Allocation is cumulative on the calling thread, in decimal MB. Peak process working set across cases was 975 MB. The saved city had 21 profile periods and the metropolitan layouts had 19. The local queue calculation used 144 bins of 600 seconds with a cap of 192 metering sweeps per profile period.

| Layout | Start | Prep s | Round times s | Total s | Allocated MB | Last change | Unmatched workers |
|---|---|---:|---|---:|---:|---:|---:|
| 208 blocks | Cold | 0.11 | 0.18 / 0.15 / 0.24 | 1.04 | 98 | 1.78% | 0 |
| 208 blocks | Warm | 0.05 | 0.30 | 0.60 | 30 | 0.30% | 0 |
| Distributed | Cold | 9.09 | 5.52 / 4.31 / 5.37 | 24.84 | 1,942 | 16.39% | 0 |
| Distributed | Warm | 6.55 | 6.26 / 5.89 / 4.73 | 23.61 | 1,351 | 9.84% | 0 |
| Eastern | Cold | 9.72 | 5.06 / 4.32 / 4.25 | 23.53 | 1,579 | 33.24% | 1,517,994 |
| Eastern | Warm | 5.24 | 9.73 / 6.64 / 6.41 | 28.17 | 819 | 35.97% | 1,713,802 |

Only the warm 208-block case settled. Every accepted match respected the smoothed daily budget. The unsmoothed figures below expose the remaining risk. Numerical worker residuals were below 0.01 in all six cases. Final virtual backlog and unmet shopping were zero. There is no physical throughput measurement.

| Layout | Start | Lost / regained pairs | New matches over raw limit | Deferred gate offers | Unresolved offers | Spillback risks |
|---|---|---:|---:|---:|---:|---:|
| 208 blocks | Cold | 0 / 0 | 0 | 10,801 | 0.007 | 32 |
| 208 blocks | Warm | 0 / 0 | 0 | 13,595 | 0.009 | 35 |
| Distributed | Cold | 90 / 80,669 | 853 | 671,124 | 158 | 1,189 |
| Distributed | Warm | 27,718 / 20,126 | 177,845 | 1,145,138 | 206 | 3,344 |
| Eastern | Cold | 485 / 26,262 | 22,862 | 511,887 | 155 | 790 |
| Eastern | Warm | 5,613 / 3,989 | 163,051 | 1,452,450 | 192 | 1,893 |

An earlier development sample before the potential-pair convergence check and optional qualification controls took 28.13 / 26.95 seconds distributed and 31.56 / 21.54 seconds eastern. Preparation reached 13.87 seconds in that run. Timing varies, and route reuse does not guarantee a faster second turn. Both sets meet the one-minute planning target locally. Neither shows a stable equilibrium in the stressed metropolis. Keep reported access changes and job losses provisional, especially in the eastern case. Do not use the unsettled share to drive migration. GP-027 independent validation remains open.

SHA-256 of serialized parcels and traffic settings, cold then warm, from local benchmark records under `.godot/turn45-b` (ignored). The archived source of each synthetic layout is `TurnTests.Metropolis`. The two warm hashes also require the preceding cold turn's expectations to reproduce the solve.

| Layout | Cold | Warm |
|---|---|---|
| 208 blocks | `33604FCE65F9CF8CE19372D9E3164D9D045E8054E8019821F1C331A7D39D0FF6` | `C2E36007D6A9226B6C1FBC535FA2E9B65D519CA037B0FD443096DE193D29EA8F` |
| Distributed | `0154B1AB2AC947ECC0ED87A8565426D3A68DA511ED55C342AFBCAB5F93B005A2` | `436442219CAC43140D7B4D6D9FFEE9600F6723A184FADD77CAC6D435D0EBF44C` |
| Eastern | `6CF07E4BEF86990269D0EC4293460D9F4749CBE70FB69111F0EC20D2221C2EC9` | `3E91A3B5D2F306CC00001B9112DE73AD42382E42F798F4802E4F59C62EEF6B6E` |
