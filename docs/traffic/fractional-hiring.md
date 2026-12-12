# Fractional hiring and the 90-minute boundary

The [6G comparison](congestion-prices.md) adds shared congestion prices to this method. Select **Fractional hiring** in the hiring menu to run 6F alone.

In **Traffic simulation → Job access**, turn on **Fractional hiring** and choose **Preview turn**. The choice applies to **Next turn** on either tab. Changing it clears the preview. Advancing saves the selected mode and the outcome. New cities and saves without the field still start with the three-round method. **Test averaging** remains an independent, preview-only control without office pay or retail feedback.

Treat **Unsettled** as provisional. A preview prices the proposed employment and shopping trips on fixed routes. It cannot verify finite road storage, spillback or physical journey completion. The road layer shows the last matching pass. The final commute check estimates the costs of the resulting trips in a separate pass.

## 6E · Diagnosing reversals

The [scenario registry](validation/scenarios.json) specifies GP-047 through GP-049. **Show hiring rounds** lists employment and assignment changes for each round. The main question is how much employment survives the traffic it generates.

* **Changed** measures the share of workers changing workplace or employment status. Each home keeps the common part at each workplace and the common part still without a job. Sector changes within a workplace are invisible to this measure.
* **Lost** counts previous hires that fail the updated expected commute limit. **Other changes** is the remaining changed quantity, including new hires. **Restored** measures a reversal. For three consecutive quantities a, b and c on the same home and workplace pair, count `max(0, min(a,c) − b)`. This can overlap other changes. These are aggregate flows. There are no individual worker identities.
* **RawRejected** evaluates previous hires at their own unsmoothed traffic costs. **RawOverBudget** evaluates the proposed hires against that same prior traffic. **Above90** comes from independently pricing the final allocation. Eligibility uses the sum of expected outward and return times, inclusive of 5,400 seconds. The performance share counts only journeys strictly below that threshold. Position coverage divides by all positions, including unfilled ones.
* Each round records absolute changes in employment as a workforce share, expected mean daily commute and average pay per employed worker. Wage offers stay fixed within a turn. A shift in the mix of filled jobs can still change average pay. **MeanAbsoluteError** in the final check sums the absolute outward and return prediction errors per assigned worker. A late outbound and early return cannot cancel.

### GP-047 · Isolating demand sensitivity

One home and one office have 3,600 potential matches and one-hour peaks. With a morning service rate of 1,800 vehicles per hour, the analytic mean round trip near the boundary for x assigned workers is

```text
40 + 384 / (50 / 3.6) + (x − 1800) + 3900 × (1 + 0.15 × (x / 20000)^4) seconds
```

Holding demand fixed gives 5,399.05 s at 3,231 and 5,400.05 s at 3,232. With ordinary matching, 3,600 workers lose eligibility, all return on the next pass and the office ends the calculation full with every commute over budget on repricing. A binary response misses a feasible intermediate quantity. Both a cold and a repeat fractional solve settle near 3,231.95 people. The remainder stay in the city, with corresponding vacancies. Raising morning service to 2,700 fills all jobs. Closing the return connection instead leaves no legal round trip and triggers the existing departure rule.

## 6F · Adjusting employment quantities

1. Keep the existing free-flow departure screen. Freeze stocks, routes, offers and shopping preferences for one solve. Begin with ordinary wage-sensitive hiring. Store allocations separately by qualification tier and by office or ordinary offer before merging workplaces for traffic.
2. Price work and shopping on the existing network. Update expected delays by 25% on the first pass, then 12.5%, increasing to 50% after a round with at most 1% changed and at most 0.01 previous workers over budget before smoothing. Fixed routes let the solver recover unsmoothed costs from the delay update without an extra route traversal.
3. Drop every ineligible match immediately. Remember its last overloaded quantity during this solve. If the trip reopens and the current unsmoothed estimate is legal, retry half of that quantity. Otherwise an entire workforce can return together. No dormant allocation claims an employee or vacancy.
4. For a legal match whose own demand pushes it over budget, first try half. Once observations bracket 5,400 s, interpolate between quantities with a trial step between 5% and 95% of the interval. Discard inconsistent bounds as traffic shifts. A local estimate can go stale when several origins share a road. It is never a guaranteed road capacity.
5. Reserve 80% of other eligible flows. Scale trial reservations against both available workers and available positions. Match the remainder with the existing wage, vacancy and exchange rules, excluding offers currently under test for that home. Recompute payroll and staffed retail capacity, then reallocate shopping visits. Recheck both margins, including numerical residuals.
6. Stop after at most 14 rounds. Early stopping requires the [ordinary stability checks](turns.md), at most 0.01 previous workers over budget before smoothing and at most 30 s remaining mean directional cost discrepancy for the previous allocation. A small update alone can hide a large discrepancy when smoothing is strong. Reprice the final demand separately. Settlement also requires at most 30 s final mean absolute error, no material over-budget commutes or outstanding queue and metering residuals, and settled congestion. If this check fails with rounds left, reuse the same traffic estimate to continue hiring. The limit on rounds is deterministic. The runtime objective is a review target.

GP-048 tests equal homes sharing a road, access to a local alternative, restricted hiring, mixed office and retail staffing, sales, pay, preview cancellation and commit. The history test covers both modes across save and reload. Only the ordinary travel expectations and turn outcomes persist. Local trial bounds expire before the next turn.

## GP-049 · Metropolitan comparison

Compare the [ordinary GP-046 results](validation/market-results.json) with [fractional results by round](validation/fractional-results.json). All three pairs have identical input hashes. Employment counts are millions. Under 90 uses the independent final check. The two ‘of’ columns distinguish commute quality among filled jobs from coverage of all positions.

| Layout | Method | Filled | Under 90 | Of filled | Of positions | Mean min | Changed last round | Seconds |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| Distributed | Ordinary | 5.000 | 4.951 | 99.02% | 99.02% | 40.2 | 16.69% | 37.0 |
| Distributed | Fractional | 5.000 | 4.926 | 98.53% | 98.53% | 42.8 | 0.67% | 181.1 |
| One centre | Ordinary | 3.277 | 1.656 | 50.54% | 33.13% | 98.8 | 43.83% | 32.4 |
| One centre | Fractional | 3.087 | 1.972 | 63.88% | 39.43% | 78.8 | 20.03% | 119.9 |
| Four centres | Ordinary | 4.361 | 2.032 | 46.60% | 40.65% | 112.6 | 55.36% | 49.3 |
| Four centres | Fractional | 4.184 | 3.459 | 82.68% | 69.19% | 61.6 | 13.05% | 141.7 |

### Last fractional round

| Layout | Net change / workforce | Mean shift (s) | Mean pay shift | Lost | Other changes | Restored | Final error (min) |
|---|---:|---:|---:|---:|---:|---:|---:|
| Distributed | 0.00% | 13.3 | 0.000% | 9,873 | 23,535 | 666 | 1.81 |
| One centre | 0.65% | 95.9 | 0.003% | 408,072 | 593,416 | 143,733 | 35.82 |
| Four centres | 0.80% | 24.2 | 0.015% | 181,369 | 471,269 | 193,823 | 12.90 |

### Outstanding risks

| Layout | Unmatched | Residual workers | Over 90 | Unmet visits | Deferred offers | Meter residual | Spillback risks | Allocated GB |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Distributed | 0 | 0.0019 | 73,510 | 0.0000 | 818,009 | 9.74 | 2344 | 6.40 |
| One centre | 1,913,491 | 0.0004 | 1,114,800 | 0.0100 | 850,116 | 46.11 | 1294 | 3.79 |
| Four centres | 815,855 | 0.0015 | 724,825 | 0.0000 | 1,048,472 | 48.28 | 1705 | 3.86 |

### Decision

Keep fractional hiring opt-in. All three layouts used 14 rounds and remained unsettled. All accepted matches were eligible at the expected costs used for selection. The final unsmoothed check tells a different story.

* In the distributed layout only 0.67% changed workplace or employment status in the final round. The final check still found about 24,300 more over-budget commutes than the ordinary method. Runtime slightly exceeded 180 seconds.
* A single centre gained about 315,000 under-budget matches while losing about 190,000 total hires. The first round removed 4.11 million assignments at the eligibility boundary. Employment then recovered from 1.83 million in round one to 1.91 million in round two and 3.19 million by round twelve. Large changes resumed as shared approaches filled. On the final pass 408,000 workers lost eligibility, and another 593,000 changed for other reasons.
* Four centres gained about 1.43 million under-budget matches but lost about 177,000 total hires. The final mean of 61.6 minutes met the 55–65 minute objective. Only 82.68% of filled jobs and 69.19% of all positions were below 90 minutes.

The loose last-round review targets are under 2% changed workers, 0.25% workforce change in employment and 60 s change in the expected mean. Only the distributed case met all three. Within-round changes in average pay were small in every case. The separate 0.5% pay stability objective **between comparable turns** remains unmeasured at metropolitan scale. No layout met both commute objectives. A shorter mean alone is no reason to lengthen journeys.

In all three fractional runs there were zero departures, zero pending final virtual offers and zero reported local service excess in the last matching pass. Deferred offers are counted separately. Unmatched counts include workers who could not take a job under the current trial bounds. These figures cannot establish a need to leave the city. The final checks still found metering inconsistencies. No physical admissions, held or stranded vehicles, or empirical accuracy were measured. The process peak was 1.51 GB.

The corridor test shows that controlling quantities can resolve a single overload. At metropolitan scale, many pairs draw on the same roads and a reduction for one pair can be offset by other hires. A useful next test would coordinate hiring across pairs that share a binding constraint. Keep that experiment separate from route changes so the effects can be distinguished.

### Reproduce

Working tree based on `9e7887619cfbed1271b7a8bc151c2fd7cd6b73d8` with the economic changes. Windows x64, Intel Core i5-10210U, .NET 8 Release, SDK 8.0.428. One sequential sample per synthetic layout after a tiny warmup. Each layout has 2,000 blocks, ten million residents, five million workers and five million positions, including 4.64 million office jobs. Only the distribution of office jobs changes. See [market inputs](markets.md) for the controls. SHA-256 input hashes in the JSON cover parcels, sectors and settings.

The recorded runs preceded a correction to early stopping. After an otherwise stable pass, a failed independent check now uses any remaining rounds. No round in these three traces reached that branch. The ordinary comparison uses the archived GP-046 run.

Time includes the cold network build, route compilation, initialization, all matching and pricing rounds and the final check. The fixed-route estimator groups 144 bins of 600 seconds into 19 periods. No LTM step applies. Times exclude project compilation, startup, scenario generation, input hashing, result serialization, UI, commit and save. Allocations are cumulative on the executing thread. Peak working set is process-wide and can include earlier layouts. GP-046 was measured separately. Machine load makes small timing differences inconclusive. The synthetic timing and commute checks provide no empirical validation. GP-027 remains open.

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/frac-' + [guid]::NewGuid().ToString('N')
& 'C:\Program Files\dotnet\dotnet.exe' test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.FractionalMetropolis
```
