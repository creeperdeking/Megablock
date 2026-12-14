# Bounded queues for shared work capacity

In **City simulation**, select **Queued capacity + adaptive routes**, then **Preview turn**. This mode allows a bypass on either leg and reserves shared capacity. The comparison method **Adaptive routes** uses congestion estimates without reserving capacity. Fixed queued routes and the strict [6H reservations](network-hiring.md) remain test controls. The turn summary saves the method and final queue diagnostics.

The **Work capacity** layer shows how much of the tightest service window each road or turn has reserved. Select a road to see separate peak planned waits for the road, left turn and through/right movement. A resource can be full with no waiting if there is no spare service after the peak. **Road pressure** shows the last congestion estimate used for matching. **Final check** prices the trips implied by the last assignment. The estimates can differ.

## What the planner guarantees

The maximum planned wait is ten minutes per road or turn, one reporting interval. This is an experimental gameplay parameter. The daily eligibility limit remains 5,400 s for the two legs combined. Several resources on the route may delay a commute. The existing free-flow screen still governs departures. Failure to win road capacity keeps a worker unmatched in the city.

Service is frozen for the hiring round. Roads retain their directional capacities. At signals, the greater of the current and preceding work fractions in each direction keeps a phase available for a possible queue. The signal allocator still splits a single green budget. This sizing adjustment is included in the comparison. Actual work requests use the original departure curves. Previous served shopping trips use their own curves and are deducted from every bin, including the bin used to clear a peak.

For one resource let `A[b]` be outward plus returning work vehicles requesting service in bin `b`, after attendance, mode share and occupancy. Let `C[b]` be available service after shopping. For every contiguous interval `i..j` apply

```text
sum(A[i..j]) <= sum(C[i..min(j+1, 143)])
```

These overlapping limits ensure that the same spare service cannot be promised twice. No unused capacity before a request is credited. There is no borrowing from tomorrow. With arrival and service rates uniform inside each bin, checking the boundaries suffices for the one-bin deadline. A queue starting earlier than an empty work bin must clear in that bin.

[WorkQueue](../../src/Model/WorkQueue.cs) skips redundant starts within a constant run, sorts intervals once by the relative shares of morning and evening requests and drops dominated constraints per resource. Each remaining bound is linear in the two daily work volumes. [SharedService](../../src/Model/SharedService.cs) applies those bounds to the original simultaneous proposals and to each ordered retry. When both legs use a resource, a retry reserves them together. All qualification tiers share that reservation ledger.

An independent replay reloads the actual work assignments. At each resource it updates `Q[b] = max(0, Q[b-1] + A[b] - C[b])` and checks `Q[b] <= C[b+1]`, with zero service after midnight. Reload tolerance is 1e-6 daily vehicles per direction, deadline tolerance 1e-7 vehicles. Peak waiting time checks endpoints and where current service runs out within a bin. Local vehicle-hours integrate the queue, including partial-bin clearance. A second replay substitutes shopping after rehiring and reports the largest deadline shortfall. A shortfall over 1e-7 rules out settlement.

### Interpreting delay

The local replay deliberately assumes aligned demand at each gate. Its hours can count the same trip at multiple constraints. Commute times use the existing congestion estimate with upstream metering, road running times and signal waits. These costs feed back into the next matching round and are independently recomputed on final demand. Adding the reservation replay's hours to those times would charge some delays twice. The ten-minute limit applies to the frozen plan only. Updated shopping, recalculated signals and unsettled metering can change the eventual estimate. Over-budget final commutes are reported. This strategic model omits physical storage, spatial spillback, arrivals and physical activity credits. There is no LTM step, held vehicle stock or stranded vehicle stock in the estimate. Independent empirical validation (GP-027) remains open.

## GP-058 controlled checks

A one-hour pulse with 3,600 potential commuters and service of 1,800 vehicles/hour grants 1,800 hires under the strict limit. One more bin admits 300 additional hires. The queue peaks at 300, clears by the deadline, and integrates to 175 vehicle-hours. Mean outward wait is five minutes. A two-hour pulse allows all 3,600 hires with no queue. Ending the original pulse at midnight leaves only 1,800 places.

Tests also cover a shared signal, overlapping peaks using the same gate on both legs, shopping taking part of the clearance interval and a commute whose predicted wait pushes it over budget. An independent comparison enumerates every time interval for twelve custom profiles at twenty-one ratios of work traffic.

When the same two bottlenecks occur in series, each road's reservation screen sees the aligned pulse. The commute estimate meters demand through the first bottleneck. A 40 s free-flow trip costs 341.5 s, comprising the original 40 s, 300 s of queueing and 1.5 s of running delay on the second road. The evening-only case puts the five-minute average wait on the return leg.

## GP-059 metropolitan results

The three layouts each have 2,000 blocks, ten million residents, five million workers and five million positions. Each solve starts cold. Compare against the corresponding strict method on the same road network and economic inputs. Counts are rounded from fractional workers. **Positions under 90** divides final commutes strictly under 90 minutes by all five million positions. **Above 90** counts hires exceeding the budget at final repricing. **Changed** measures workers switching job or employment status in the last round.

| Layout | Queued routes | Strict hires | Queued hires | Extra hires | Positions under 90 | Mean min | Above 90 | Changed | Time (s) |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| distributed | adaptive | 4,921,054 | 4,930,642 | 9,588 | 98.61% | 11.5 | 0.35 | 0.88% | 97.8 |
| one | adaptive | 1,896,082 | 1,991,736 | 95,654 | 39.83% | 10.0 | 93.44 | 2.42% | 63.8 |
| four | adaptive | 2,462,778 | 2,610,951 | 148,173 | 52.22% | 11.2 | 114.80 | 4.08% | 66.3 |
| distributed | fixed | 4,915,952 | 4,924,817 | 8,865 | 98.50% | 11.3 | 0.00 | 0.57% | 78.4 |
| one | fixed | 1,876,072 | 1,943,684 | 67,611 | 38.87% | 9.6 | 19.32 | 0.23% | 57.8 |
| four | fixed | 2,437,025 | 2,574,568 | 137,543 | 51.49% | 10.7 | 8.74 | 0.83% | 64.1 |

| Layout | Routes | Queued resources | Unmatched | Overlap | Pending | Metering residual | Deferred | Risk flags | Unmet visits |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| distributed | adaptive | 1,207 | 69,358 | 58.45 | 0 | 2.62 | 206 | 0 | 0 |
| one | adaptive | 804 | 3,008,264 | 61.29 | 0 | 20.75 | 9,119 | 29 | 23,028 |
| four | adaptive | 1,293 | 2,389,049 | 83.79 | 0 | 25.74 | 16,404 | 49 | 0 |
| distributed | fixed | 1,231 | 75,183 | 32.43 | 0 | 2.65 | 188 | 0 | 0 |
| one | fixed | 716 | 3,056,316 | 0.08 | 0 | 19.65 | 7,244 | 21 | 10,992 |
| four | fixed | 1,283 | 2,425,432 | 0.84 | 0 | 19.10 | 16,152 | 48 | 0 |

**Overlap** is the largest local work shortfall in vehicles at a deadline after shopping changes. **Pending**, **metering residual** and **deferred** refer to estimated gate volumes. A trip can encounter several gates. Risk flags are the estimator's warnings about possible spillback. Unmet visits remain separate from employment.

### Decision

Keep both methods optional. The extra interval increased employment and below-budget positions on every input. Fixed routes had less than 1% turnover in all three cities. Adaptive routes filled more jobs but exceeded the 2% diagnostic turnover target in both concentrated layouts. Under either method net employment changed by less than 0.25% of the workforce on the last update.

All six runs finished within 180 seconds and used the full five rounds. No workers left, and fewer than 0.01 workers remained numerically unresolved per run. The frozen plans used the full ten-minute allowance on some resources. No reserved work was left at midnight. Replayed deadline excess was below 9e-12 vehicles, consistent with floating-point noise. All local congestion service checks passed.

**No run settled.** Shopping changes broke local deadlines on replay, and metering residuals remained above the settlement threshold. Final pricing also moved some commutes over budget. At least 99.99% of hires were under 90 minutes in every layout, but the concentrated layouts still had millions of unfilled positions. The 55–65 minute mean target was missed throughout. Short commutes reflect a strong selection for proximity under the current hiring and retry policy.

The next useful comparison would vary departure peak width in the concentrated cities with the same daily demand, while holding the route policy fixed. Measure whether the reachable workforce changes enough to explain the remaining vacancies. A second controlled test could keep shopping reservations stable during matching and compare missed deadlines after retail hiring.

## Godot preview

On the editable Uniform zoning map (548,000 residents), a hidden Godot 4.7.2 .NET preview showed 171 resources with planned queues. The selected road had 19% of work capacity reserved and no wait on its main link. The left turn reached 100% and the ten-minute wait limit. The final estimate averaged 17.6 minutes per daily commute and was unsettled, including an 11.2-vehicle local deadline shortfall after changes to shopping. Switching to fixed queued routes cleared the preview. No turn was committed. This UI check is separate from the synthetic benchmarks.

## Reproduction and limits

Windows x64, Intel Core i5-10210U, .NET SDK 8.0.428, Release, working tree based on `4150727a616507e2aa589a9a9d965ed0281681e5` including the uncommitted network and queue changes. One cold solve per method and layout after a tiny warmup, sequentially on one thread. Timing includes graph creation, compilation of routes and bounds, market preparation, feedback and independent final pricing. It excludes project build, startup, scenario generation, input hashing, serialization, UI and saving. The congestion estimate groups 144 ten-minute bins into 19 periods. Deadline replay examines all 144 bins. Cumulative allocations per solve on the executing thread ranged from 3.34 to 6.19 GB. Process peak was 1.97 GB and includes earlier runs. Small timing differences on this machine are inconclusive.

[GP-059 raw traces](validation/work-queue-results.json) contain the individual SHA-256 values and round diagnostics. Input hashes cover parcels, active sector counts and settings. The [GP-056 strict controls](validation/spare-results.json) ran separately before the inactive-site correction. The [combined strict repeat](validation/network-confirmation.json) after that correction reproduced its outcomes. The strict benchmark can be repeated on the current code with the last command below. Use `Review.Filled` for all employment. The top-level `filled` field counts offices only.

```powershell
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
& $dotnet build Megablock.csproj --nologo -v q
& $dotnet test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/queue-' + [guid]::NewGuid().ToString('N')
$env:MEGABLOCK_NETWORK_MODE = 'None'
& $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.QueuedCapacity
& $dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~MarketTests.SpareCapacity
```
