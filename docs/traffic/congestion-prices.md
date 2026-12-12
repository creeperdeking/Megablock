# Shared congestion prices for hiring

Choose **Traffic simulation → Job access → Fractional + congestion prices → Preview turn**. Compare **Fractional hiring** on the unchanged city to isolate the effect of prices. **Next turn** uses the selected method and saves the choice. Older saves keep their previous setting. Standard hiring remains the default. **Test averaging** is a separate preview.

The experiment asks whether workers from different homes can avoid overloading the same roads when choosing among available jobs. A price represents the disadvantage of using a scarce road or movement in the employment calculation. A high price can steer hiring towards another employer. No one pays a toll. It adds no time to a commute and changes no wage, shopping price, city revenue or travel eligibility. If every legal offer uses the same bottleneck, the price gives little reason to switch.

## How 6G works

The control is [6F fractional hiring](fractional-hiring.md). Keep its frozen offers, tier and sector accounting, active job stocks, retention, shared vacancies, exchange repair, shopping, directed routes and 14-round limit. No transport route changes during a solve. Departures still require demonstrably infeasible free-flow access to all compatible jobs.

1. Begin with zero hiring prices in each turn. Reuse valid travel expectations as usual. Price work and shopping demand together using the existing metered congestion estimate.
2. For each road, left-turn gate or through/right gate and ten-minute bin, let f be metered vehicle offers and c the bin's service. Use the share `max(0, f − c) / f`, zero when f is zero. Using offers after upstream metering avoids pricing the same suppressed demand again at an unconstrained downstream gate. This local estimate can miss spillback.
3. Compute a separate weighted average of that share for the outward and return work departure curves. Call each average e. Update the corresponding gate price in equivalent seconds with `clamp(0.8 × old + 1200 × vehiclesPerWorker × e, 0, 1800)`. Attendance, car share and occupancy determine vehicles per worker. The persistence, gain and cap are experimental tuning choices. The cap bounds any one gate's effect. Residual price fades when demand subsides.
4. During the existing travel-cost sweep, sum prices along each fixed route with the same equal-path shares and turn movements as delays. Include the outward price towards work and the reverse price towards home. Include unassigned opportunities. The only extra pair data is a reusable penalty row for each active home. Directional times stay separate. There is no extra origin-by-destination-by-time array or route search.
5. For competition over open jobs, add that sum to the existing daily cost after the wage adjustment, before dividing by two for the one-way gravity scale. Exchanges use the same ordering. A candidate still qualifies by the unmodified expected daily cost of at most 5,400 s. Reservations and trial quantities still use 6F. The penalty itself never denies a job or triggers a departure.
6. Retain the strict 6F settlement checks, including independent repricing. Also require no individual directional price to have changed by more than 30 equivalent seconds in the last round. **Road pressure** shows the last matching round's gate penalty beside estimated local delay. The final commute check uses the resulting trips.

This is a bounded heuristic for estimating scarcity. It supplies no proof of an optimal allocation or of physical road throughput. Unsettled traffic estimates remain provisional. Only the method and round summaries persist alongside the usual travel expectations. Prices and candidate rows expire at the end of the calculation.

## Evidence and decision

### GP-050 · Controlled tests

* With two symmetric homes on a constrained bridge and an alternative employer nearby, pricing keeps 3,600 workers employed, preserves symmetry, shifts hiring away from the bridge and reduces the mean commute relative to 6F. The result repeats deterministically. With spare service, all prices are zero and the 6F and 6G commute checks agree.
* The isolated 3,600-worker corridor still settles between 3,231 and 3,232 hires under the 5,400 s limit even though adding the price to the time would exceed it. Closing the return triggers the same free-flow departure rule. A separate zero-car test yields zero penalties.
* With hourly demand of 3,600, upstream service of 1,200 and downstream service of 1,800, the first upstream charge is 800 equivalent seconds. The metered downstream flow of 1,200 draws no charge. Tests also cover equal-cost route splitting, asymmetric return charges, turn-specific signals, price decay, the cap, mixed hiring tiers and save/reload of all three methods.

### GP-051 · Ten million residents and five million jobs

Each layout uses the same inputs as its [6F control](validation/fractional-results.json). The three SHA-256 pairs match. The [6G round traces](validation/shadow-results.json) include economic and congestion outcomes. Filled jobs and jobs strictly under 90 minutes are in millions. Coverage divides the latter by **all** five million positions. Commute statistics come from the independent own-demand check.

| Layout | Method | Filled | Under 90 | Share of hires | Coverage | Mean min | Changed last round | Seconds |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Distributed | 6F | 5.000 | 4.926 | 98.53% | 98.53% | 42.8 | 0.67% | 181.1 |
| Distributed | 6G | 5.000 | 4.967 | 99.34% | 99.34% | 39.8 | 0.62% | 175.3 |
| One centre | 6F | 3.087 | 1.972 | 63.88% | 39.43% | 78.8 | 20.03% | 119.9 |
| One centre | 6G | 3.117 | 1.986 | 63.72% | 39.72% | 81.9 | 20.57% | 154.1 |
| Four centres | 6F | 4.184 | 3.459 | 82.68% | 69.19% | 61.6 | 13.05% | 141.7 |
| Four centres | 6G | 4.224 | 3.428 | 81.16% | 68.57% | 63.3 | 12.90% | 171.6 |

Last-round comparisons use flows, so a restoration describes an increase at a previously reduced home/workplace pair. Net change is the absolute change in employment as a workforce share. The mean shift compares successive expected daily commutes. Final error is the worker-weighted sum of the two absolute directional prediction errors, in minutes.

| Layout | Method | Lost eligibility | Restored | Net change | Mean shift (s) | Final error (min) | Over 90 |
|---|---|---:|---:|---:|---:|---:|---:|
| Distributed | 6F | 9,873 | 666 | 0.00% | 13.3 | 1.81 | 73,510 |
| Distributed | 6G | 4,478 | 445 | 0.00% | 2.8 | 1.37 | 33,140 |
| One centre | 6F | 408,072 | 143,733 | 0.65% | 95.9 | 35.82 | 1,114,800 |
| One centre | 6G | 398,086 | 136,347 | 0.43% | 113.9 | 38.21 | 1,130,679 |
| Four centres | 6F | 181,369 | 193,823 | 0.80% | 24.2 | 12.90 | 724,825 |
| Four centres | 6G | 192,149 | 182,668 | 0.40% | 36.1 | 14.80 | 795,867 |

The 6G diagnostics below count positive gate prices, including fading prices. The largest update is in equivalent seconds, the mean penalty per filled job in equivalent minutes. Gate offers and deferred offers are requests at individual resources. Each worker can contribute to multiple gates.

| Layout | Priced gates | Largest update | Mean penalty | Unmatched | Residual workers | Unmet visits | Deferred offers | Meter residual | Spillback risks | Allocated GB |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Distributed | 12847 | 15.8 | 13.6 | 0 | 0.0050 | 0.0000 | 738,014 | 10.23 | 2079 | 6.46 |
| One centre | 9027 | 233.2 | 19.0 | 1,883,201 | 0.0006 | 0.0046 | 876,611 | 47.00 | 1322 | 3.82 |
| Four centres | 9665 | 169.4 | 22.4 | 775,642 | 0.0016 | 0.0000 | 1,074,122 | 45.31 | 1715 | 3.89 |

Every 6G layout exhausted 14 rounds. Each had zero departures, zero pending virtual offers in the final check and zero reported service excess in the last matching pass. All hires passed the expected 90-minute rule when selected. The final unsmoothed check still found over-budget journeys and unresolved metering. All three are unsettled. No physical admissions, held or stranded vehicles, or empirical accuracy were measured.

* **Distributed.** About 40,370 additional jobs fell below the limit, with effectively unchanged employment. The last update met the 30 s price tolerance, but 33,140 commutes still exceeded budget after repricing. The daily mean was already well below an hour.
* **One centre.** Employment increased by about 30,290. Only 14,411 more positions fell below budget. The mean rose by 3.1 minutes. Last-round assignment changes and prediction error both grew. In round two 4.4% changed as employment recovered from 1.83 to 1.91 million. By round fourteen 20.6% changed despite the modest 0.43% net employment change. A stable total can hide substantial reshuffling.
* **Four centres.** About 40,214 more hires accompanied 30,828 fewer under-budget positions. The mean stayed within 55–65 minutes but the share below 90 minutes declined. Comparing only the average would miss that loss.

Only the distributed layout met the loose last-round targets for assignment changes (under 2%), net employment change (under 0.25% of workers) and expected mean shift (under 60 s). The change in average pay per employed worker within the final round was below 0.03% everywhere. Between-turn metropolitan pay stability remains unmeasured. No layout achieved both the mean objective and at least 90% of hires strictly below 90 minutes.

### GP-052 · Is the signal too weak?

After seeing GP-051 we registered one additional single-centre comparison. Increase the gain from 1,200 to 4,800 equivalent seconds. Keep the 1,800 s per-gate cap, 80% persistence, frozen inputs, routes and every other setting unchanged. This test is available only through the benchmark.

| Single centre | Filled jobs | Under 90 | Share of hires | Mean min | Changed | Restored | Final error (min) | Largest price shift (s) | Runtime (s) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 6G | 3,116,799 | 1,986,120 | 63.72% | 81.9 | 20.57% | 136,347 | 38.21 | 233.2 | 154.1 |
| Fourfold gain | 3,092,207 | 2,081,470 | 67.31% | 77.1 | 18.87% | 152,732 | 35.25 | 923.7 | 171.4 |

The stronger response put 95,351 more positions below 90 minutes while filling 24,593 fewer overall. The mean hiring penalty rose from 19 to 70.4 equivalent minutes. The run stayed unsettled. Final estimated queues retained 1,987 virtual offers, metering residual was 43.99, deferred offers were 834,112 and spillback risks numbered 1,284. No workers departed. There were 1,907,793 unmatched workers, fewer than 0.001 unresolved workers and less than 0.001 unmet shopping visits. The last matching pass reported zero local service excess. Thread allocations were 3.82 GB and peak working set was 0.96 GB.

**Decision.** Keep 6G optional, retain the original gain, and keep the three-round method as the default. Stronger pricing on its own did not solve the single-centre case. This experiment distinguishes a preference for less congested jobs from a coordinated limit on hiring. For a home facing the same penalty on all available jobs, the common exponential factor cancels when proposals are normalized. The bridge and corridor tests demonstrate the difference. At metropolitan scale, multiple employers can still refill the same overloaded approach together. The results are consistent with that mechanism but cannot establish it as the sole cause.

A useful next diagnostic would measure how much proposed hiring remains on the same road after workers switch employers, especially when comparing different employment centres. A subsequent change to routes or shared capacity constraints needs a separate comparison.

### Local interface check

The 548,000-resident Uniform zoning map preview in Godot 4.7.2 showed about 246,427 filled jobs. All assigned journeys were below the limit in the final check. The mean was 21.4 minutes, coverage was 62.6% of all positions and the mean absolute time discrepancy was 8.7 seconds. The largest price change still exceeded the 30 s limit at 34.4 s, so the preview showed **Unsettled**. Changing the hiring method cleared the preview. No turn was committed. This is a local interface observation on an editable save outside the synthetic timing study.

### Reproduce

Working tree based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8` with the planning changes. Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428. Each benchmark process warms up on one small market. GP-051 measures one cold solve per synthetic layout, sequentially. GP-052 measures one additional solve on the one-centre layout only. The generator and settings are in `tests/MarketTests.cs`. SHA-256 covers the parcels, active sector counts and settings. The 2,000-block layouts have the same roads, homes, retail and total jobs, with 4.64 million office jobs distributed differently.

Times include graph construction, route compilation, initialization, all matching and pricing rounds and the independent final check. The estimator groups 144 bins of 600 seconds into 19 periods. No LTM step applies. Times exclude project compilation, startup, scenario generation, input hashing, result serialization, UI, commit and save. Allocation counts are cumulative on the executing thread. GP-051 process peak was 1.53 GB and can include earlier layouts. GP-049 ran separately. Machine load makes small timing differences inconclusive. The 180 s target is per layout. These synthetic checks supply no independent empirical validation. GP-027 remains open.

The GP-051 measurements preceded exposing the last gate prices to the inspector, moving the penalty row reset to the start of the cost sweep and parameterizing the existing price gain for GP-052. Each pricing update still has exactly one such sweep. The standard gain is unchanged.

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/shadow-' + [guid]::NewGuid().ToString('N')
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.ShadowMetropolis
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.StrongPrices
```
