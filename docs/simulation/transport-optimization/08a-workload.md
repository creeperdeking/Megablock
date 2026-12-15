# 8A · Where a smaller transport network could save work

15 December 2026 · [GP-182](../../traffic/validation/scenarios.json) · Los Angeles 2019 · [Implementation plan](08-implementation-plan.md) · [Interactive workload map](08a-la-workload.html) · [Measurement data](08a-results.json)

**Decision.** Start 8B with two separate experiments. Test earlier use of the existing path reconciliation on the detailed graph. Then test collapsing simple boulevard sections on a four-block grid while retaining individual constraints. Measure them separately before combining them. Keep the current detailed calculation as the control.

The workload is much less concentrated than the delay map suggests. LA had **428 million repeated supply visits** in its first pressure calculation. Only **0.9%** were on the 870 roads with at least a minute of work delay. At the same time, a large fraction of work journeys used identical middle sections. That makes shared route pricing worth testing alongside a smaller congestion calculation.

This study measures the current solver. No roads, grants, eligibility rules or feedback rounds were removed. The full LA turn and speedup of a reduced solver remain unmeasured. The earlier 2–4× estimate is a hypothesis and should not be used for planning.

## 1. How much of the network could we aggregate?

The opening used 110,750 of 122,490 directed links and 938,829 movements, including local entries and trip ends. Of those active roads, **105,397 carried both work and shopping demand**. The four classes can have separate costs but need shared service and storage.

We applied each partition to the same detailed trace. Every partition retains strategic links, wider roads, bridges and crossings between leaves. A road is *flagged* here if a request exceeded road or signal service in a bin or the estimator reported blocked entry. This covers 5,390 roads. An initial service reduction can later be superseded by a shortage upstream. The flags identify constraints to inspect, not proven causes of congestion.

| LA partition | Leaves | Explicit links | Revisits on internal links | Road-to-road supply cuts wholly internal | Flagged links inside |
| --- | ---: | ---: | ---: | ---: | ---: |
| Fixed two blocks | 4,597 | 35,726 | 65.4% | 41.5% | 1,698 |
| Fixed four blocks | 1,433 | 21,562 | 76.2% | 58.7% | 1,975 |
| Fixed eight blocks | 475 | 14,374 | 81.7% | 68.4% | 2,108 |
| Fixed sixteen blocks | 160 | 10,798 | 84.6% | 73.3% | 2,174 |
| [Step 4 route search](04-transport-areas.md) | 3,092 | 29,778 | 67.4% | 44.9% | 1,759 |
| [Split at 60 s of work delay](08-quadtree-simulation.md) | 815 | 20,114 | 77.2% | 63.2% | 1,472 |
| Split on blocked entry | 565 | 16,792 | 80.4% | 67.3% | 1,636 |
| Split on any flag, retain affected leaves | 2,691 | 49,544 | 53.0% | 38.5% | 0 |
| Split on any flag, retain flagged roads | 2,691 | 30,142 | 68.4% | 46.5% | 0 |
| **Four blocks and individual flagged roads** | **1,433** | **23,537** | **74.6%** | **55.7%** | **0** |
| Eight blocks and individual flagged roads | 475 | 16,482 | 80.1% | 65.0% | 0 |

Splitting starts at 16 blocks and stops when the flagged link becomes explicit or the leaf reaches two blocks. Unless specified, the last affected leaves remain detailed. These are counts before replacement resources. An internal visit can still be necessary. The final two rows use knowledge of the opening to measure potential. A cold start needs structural checks, and later rounds can expose new constraints.

**What could we actually join first?** We tested the narrower case of two consecutive directed links within a four-block leaf. Requiring exactly one incoming and one outgoing graph link, unchanged capacity and no site access at the join gave 1,060 mainline joins across LA and zero ordinary unprotected boulevard joins. Opposite directions count as branches in this strict test. The highway candidates accounted for 2.3% of revisits on their upstream links.

Allowing unused directions to remain available for routing but considering just the observed opening movements gave 16,087 possible local joins. We required one used successor and one used predecessor across all classes, no intervening site access, and equal capacity. Excluding signal-controlled transitions and pairs with service reductions, blocked entry or peak queues above one millionth left **15,031 candidates**. Their upstream links accounted for **74.25 million revisits, or 17.3%**. That is a more realistic first test than assuming 74.6% of the work will disappear. Recheck the movement pattern after every reassignment. Never delete an unused legal turn.

- **First candidate.** Boulevard links 86163 → 9049 meet at cell coordinates (30720, 41088). Each has 3,600 vehicle-equivalents/hour of capacity. The four daily class amounts match exactly. The first link accumulated 15,727 revisits. Retain the downstream signal cost and compare all interval grants after expansion.
- **Counterexample.** The four-block square starting at block (100, 124) has 65 blocked roads and 66 long-delay flags. The square at (136, 184) has the most revisits, 1,325,042. Keep shared approaches and receiving space visible while reducing the work that propagates between them. The map assigns links by their start node.

## 2. Where does the repeated calculation occur?

A visit is one call to the forward supply check for a road. Each active road receives one initial visit per active ten-minute bin. The 440,660,142 visits therefore include 12,625,500 initial visits and 428,034,642 revisits. A single visit can check four classes, reduce multiple grants and schedule another visit. A scheduled visit need not occur if the solver reaches its path fallback first.

| Infrastructure | Directed links | Revisits | Share of revisits |
| --- | ---: | ---: | ---: |
| Boulevards | 115,832 | 374,598,707 | 87.5% |
| Highway mainlines | 3,256 | 30,803,924 | 7.2% |
| Ramps | 2,904 | 18,749,316 | 4.4% |
| Freeway connectors | 498 | 3,882,695 | 0.9% |

74,291 roads were revisited. The busiest 1% of all links accounted for 4.0% of revisits, and the busiest 10% for 32.1%. Blocked roads accounted for 1.1%. The busiest individual road, ramp 121923, received 16,143 extra visits with about 0.03 s of estimated work delay. Optimising only delayed roads would miss most of the calculation.

### How far do changes propagate?

A supply cut reduces the grant on a movement. It can leave the next road short of inflow. In the reverse direction, insufficient space can constrain an incoming movement. We counted actual positive forward cuts during ordinary sweeps and the separate storage restrictions between roads. Local starts, trip ends and path corrections are excluded from this table.

| Class | Forward cuts between roads | Storage restrictions between roads | Largest connected cycle group, roads | Four-block squares touched |
| --- | ---: | ---: | ---: | ---: |
| Work outward | 133,409,101 | 2,985 | 36,930 | 826 |
| Work return | 342,753,641 | 20,336 | 42,748 | 868 |
| Shopping outward | 204,405,014 | 25,594 | 23,272 | 754 |
| Shopping return | 192,859,155 | 24,628 | 21,662 | 718 |

For each class we linked roads where a grant was cut at least once. 65.1% of 873,426,911 forward cuts joined roads in the same multi-road strongly connected component. This is a union across the day. A path can include changes at different times, so it shows possible dependencies without establishing a simultaneous traffic loop or the cause of any delay.

On the fixed four-block grid, 58.7% of forward cuts joined two interior links, 25.1% joined an interior and an explicit link, and 16.2% joined two explicit links. Only 24.3% of the 73,543 storage restrictions were wholly internal. In the dense district, 89.1% were wholly internal. **A boundary must exchange grants both ways, and an interior must still enforce storage.** Solving every square independently would miss both effects.

### The cost of the last sweeps

After the first 64 sweeps per interval, 349.2 million visits remained. Of 626.5 million class shortages, 81.7% were below `1e-6` vehicle-equivalents. This is a reporting band only. We preserved the original supply tolerance of `1e-12`. Thirty of 114 active intervals reached 384 sweeps. These intervals accounted for 56.2% of visits. The busiest interval began at 21:10, with 10,584,341 visits.

Two separate replays took snapshots of actual grants at sweep boundaries, outside the band timers. The quantity column sums reductions to local movement grants. One journey can contribute at multiple roads. These quantities cannot be interpreted as distinct trips, time lost or errors in accessibility.

| Supply work | Replay 1, s | Replay 2, s | Net reduction in local grants |
| --- | ---: | ---: | ---: |
| Sweeps 1–64 | 34.32 | 18.62 | 31,316,082.04 |
| 65–128 | 49.47 | 28.17 | 46,642.67 |
| 129–256 | 56.66 | 35.98 | 395.89 |
| 257–384 | 18.25 | 11.91 | 0.1103 |
| Path completion and rechecks | 6.44 | 4.18 | 0.0000113 |

Work after sweep 128 took **81.35 s (49.3%)** in replay 1 and **52.07 s (52.7%)** in replay 2. The amount adjusted after 128 sweeps was **0.00126%** of the whole reduction. The original method still completed the reconciliation, including six supply path rechecks. Test switching earlier to the existing `FinishSupply` and `RecheckPaths` machinery. Compare 64, 128 and 384 on the same inputs, including the cost and possible failure of finding more paths. Never truncate the process or drop the remaining shortage. The time after a threshold is an opportunity to investigate, not a measured saving.

## 3. How many journeys really share a route?

We inspected every positive opening assignment and admitted road-shopping record in both directions. Work used the opening direct trees. Shopping retained all tied paths and their weights. The 4,167 same-site work records and 4,973 same-site shopping records were counted separately. Of 27,043,592 shopping records, 27,016,319 had positive road quantities. This leaves 8,245,108 work and 27,011,346 shopping relationships between sites per direction. These are fractional relationships. Each has its own quantity.

Group the sites by the set of transport leaves their actual access nodes touch. A four-block grid produced 2,449 access groups and 1,802,280 ordered work market pairs. Eight blocks produced 854 groups and only 212,965 work market pairs. Treating every pair as one route would greatly overstate reuse.

For each leg we took the entire directed road sequence from its first explicit link to its last, **including interior roads between them**. This excludes local approaches and departures. A sequence can consist of one retained link. If no such link exists the leg is local. For shopping, all positive branches must agree on the sequence to count as unambiguous. Splits confined to local approaches can still qualify. Grouping uses a rolling 64-bit signature, with a small collision risk. No grant or price is assigned using a signature.

| Width | Leg | Unambiguous nonlocal records | Distinct sections within each destination, summed | Distinct citywide | Volume on repeated sections | Share of weighted road steps inside repeated sections |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 4 | Work outward | 8,192,078 | 4,056,057 | 2,325,213 | 76.8% | 61.5% |
| 4 | Work return | 8,192,164 | 4,388,045 | 2,367,618 | 77.9% | 63.0% |
| 8 | Work outward | 8,112,317 | 2,917,368 | 1,182,042 | 83.5% | 63.0% |
| 8 | Work return | 8,112,498 | 3,207,667 | 1,204,453 | 84.1% | 63.9% |
| 4 | Shopping outward | 11,494,559 | 4,905,068 | 2,095,488 | 36.3% | 32.2% |
| 4 | Shopping return | 11,494,559 | 4,908,016 | 2,095,488 | 36.3% | 32.2% |
| 8 | Shopping outward | 16,730,608 | 4,624,666 | 1,284,261 | 52.8% | 44.1% |
| 8 | Shopping return | 16,730,608 | 4,671,565 | 1,284,261 | 52.8% | 44.1% |

Volume weights use assigned workers or admitted road-shopping quantities between sites. The last column weights each road traversal by that quantity and includes local and ambiguous travel in the denominator. It measures overlap, not CPU time. A section used by two relationships must still be computed at least once. Current destination trees already share suffixes. The within-destination column is a comparison of the same sections, not a count of current solver operations.

- **Work.** Four-block outward trips used 2,187,236 distinct pairs of first and last roads but 2,325,213 distinct intervening sequences. Endpoints alone lose alternatives. Across destinations the count fell 42.7% relative to grouping within each destination. Moving to eight blocks halved the number of sequences but added only 1.5 percentage points of shared outward road steps because the local approaches grew.
- **Shopping.** On four blocks, 57.7% of inter-site volume had conflicting paths and 2.8% was local. On eight blocks, 38.6% was ambiguous and 7.6% local. Preserve weighted alternatives and both-leg admission checks. Test sharing only agreed portions.
- **Audit.** Reconstructed weighted road steps, converted to vehicle-equivalents with the live mode and attendance factors, matched the frozen totals within `1e-8` relative for both widths and all classes. These totals were 74.834 million outward and 74.839 million return work road uses and 40.413 million per shopping direction. This check covers aggregate route loading. It does not validate any shortcut on changed prices.

## 4. What recurs between rounds?

We ran complete cold developing previews of the suburban and dense LA extracts, including live reallocation, shopping feedback and independent review. An opening plus eight updates gives nine pricing passes. Opening plus 30 updates gives 31.

| Metric | Suburban | Dense |
| --- | ---: | ---: |
| Status | Settled at 8 updates | Unsettled at 30 updates |
| Supply revisits, opening → last | 0 → 0 | 931,441 → 84,115 |
| Blocked roads, opening → last | 0 → 0 | 388 → 58 |
| Roads with service reductions or blocking, opening → last | 0 → 0 | 642 → 214 |
| Active road comparisons across successive passes | 7,702 | 91,871 |
| Exactly identical incident movement quantities | 0 | 0 |
| Change within 1% across all comparisons | 34.4% | 33.4% |
| Change within 1% at the last update | 90.2% | 50.6% |
| Untouched four-block areas across successive passes | 0 of 78 | 0 of 750 |

For each road, align every incoming and outgoing movement by neighbour and class, including external starts and ends. Missing movements count as zero. Divide the sum of absolute changes by the larger total across the two passes, using roads active in either movement list. The 1% band is descriptive. Even a small change near a service limit may affect neighbours. The [step 6 cache trial](06-route-updates.md) independently found that fewer than 0.04% of checked observed work suffix costs could be reused in either district.

The dense opening accounted for 24.4% of all 3,819,314 revisits on that preview. Across subsequent updates, 37.6% of revisits were on roads within the 1% band. By the final pass, 119 of 214 flagged roads had been clear at opening. With a partition split around opening flags and affected two-block interiors kept detailed, **99 previously hidden roads** became flagged at least once. For the fixed four-block partition retaining only individually flagged roads, that number rose to 166. This is a reason to check interiors during feedback and reactivate detailed resources on demand.

The dense preview still had 21,150.2 unresolved workers and 113,905.1 unmet shopping visits. The suburban preview had zero unresolved workers and 30,563.1 unmet visits. Final outstanding estimates were under `4e-9` vehicle-equivalents in both, all queued. Held, deferred and residual offers were zero. Settled status and economic outcomes are separate. The districts cannot establish metropolitan recurrence.

## What to build next

1. **On the detailed graph, profile an earlier switch to path reconciliation.** Check service, storage, class balance, remaining queues, timing and changed grants on the frozen demand. Compare all price vectors, the 5,400 s daily classifications and the consequences of changed traffic before considering adoption. This targets work that crosses many cells.
2. **Test a small group of through paths.** Begin with the example above. Keep the four-block boundaries, real access points and individual constraints. Recalculate affected paths whenever an interior gets a new branch or a service limit binds. Compare reconstruction, expansion and fallback costs against the original. Include a blocked shared exit and an independent exit as a counterexample.
3. **Reuse route structure across destinations.** Keep movements and resource references available to both work and shopping. Recompute amounts and prices with live inputs. Compare four and eight blocks before choosing defaults. Keep the economic grid and member-level departure checks unchanged.

The [ten-minute objective](README.md) applies to a whole turn. Even the original 436.55 s opening plus 104.27 s loading and verification left about 59 s for every other stage in that cross-run comparison. Measure the effect on loading and market feedback before making any end-to-end projection.

## Measurement and reproduction

[GP-182](../../traffic/validation/scenarios.json) extends [GP-180](07-combined-routing.md#reproduce) and [GP-181](08-quadtree-simulation.md). We used the same LA city, library and district inputs, live developing Fractional + spillback + adaptive routes with shopping feedback, coordinated signals, cold expectations, one calculation thread and 144 intervals of 600 seconds. Local .NET 8.0.34 X64 Release builds were based on `a40efef` with working tree changes. These are planning estimates. No physical journeys or independent empirical accuracy were measured.

- **Inputs.** The [capture](../../../tools/la-preview/benchmark/AreaWork.cs) replayed the GP-180 assignments and admitted shopping, verified the work corridor budget and froze ordered demands, arcs and offsets. The pressure replay reconstructs all streets and junctions. It omits destination policy compilation because the movements are already fixed. All partitions use the full economic access gates. The first LA observer build initially selected routing areas without the access gates. We rebuilt the map with the complete gates before analysis, reproducing GP-177's 3,092 areas and 29,778 explicit links. The movement arrays and pressure calculation were unaffected.
- **Checks.** All four LA pressure replays reproduced all 367,470 GP-180 work delay pairs. The [observer](../../../tools/la-preview/benchmark/AreaWorkTrace.cs), counter-free control with hashing, and both timing replays matched on the SHA-256 digest of every committed movement grant and the work and shopping price vectors. District observer and control matched at every pass and on the complete non-timing outcome fingerprint. The [route census](../../../tools/la-preview/benchmark/AreaWorkPaths.cs) ran once per grid width. [Analysis](../../../tools/la-preview/benchmark/area_profile.py) checks link counts, interval totals and digests. The 107 selected .NET checks included the registry, routing, supply, storage, shopping, economic grid and [path identity](../../../tests/AreaWorkTests.cs). Four [Python tests](../../../tools/la-preview/benchmark/test_area_profile.py) cover cycles, boundaries and changed demand.
- **Accounting.** Maximum LA service excess was `9.10e-13`, storage excess `1.88e-12` and absolute class balance error `4.10e-7`. Pending demand was `1.354e-6` vehicle-equivalents queued with `1.346e-6` recorded rounding. Held and deferred demand and residual offers were zero. The [opening](07-combined-routing.md#la-opening-demand) still had 3.71 million unresolved workers and 2.20 million unmet shopping visits.
- **Timing.** Replay 1 overlapped other local work. No other benchmark ran during replay 2. Supply band totals exclude grant snapshotting, compilation, demand assembly, per-bin preparation, storage, commit, file output, final review and development. The second replay took 117.43 s after input load including setup, timing diagnostics and hashing, allocated 797.6 MB cumulatively and peaked at 563.5 MB resident. Machine load varied, so compare the fractions of each run spent in each band. The four-block and eight-block path analyses allocated 2,585.6 and 1,326.9 MB cumulatively and peaked at 2,782.1 and 2,019.5 MB resident. Never add process times to estimate a turn.

### Run locally

Prepare the opening and prices using [the GP-180 commands](07-combined-routing.md#reproduce). The recorded checkpoints predate the observer hooks. Those partial methods compile out of the game. Regenerate the checkpoints if the solver, inputs, settings or gate ordering change. Outputs stay under `tools/la-preview/out`. The last command also refreshes this directory's JSON and offline map. Use Python with NumPy and pandas.

```powershell
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --nologo -v q
$dll = "tools/la-preview/benchmark/bin/Release/net8.0/Benchmark.dll"
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
function Invoke-AreaMeasurement([string]$name, [string[]]$options) {
    dotnet $dll --preview @options $city | Out-File "tools/la-preview/out/gp182-$name.log" -Width 4096 -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw "Incomplete measurement $name" }
}
Invoke-AreaMeasurement freeze @("--la-routing-freeze")
Invoke-AreaMeasurement la-control @("--area-control")
Invoke-AreaMeasurement la @("--area-trace")
Invoke-AreaMeasurement la-tail @("--area-tail")
Invoke-AreaMeasurement la-tail2 @("--area-tail")
Invoke-AreaMeasurement paths4 @("--area-paths=4")
Invoke-AreaMeasurement paths8 @("--area-paths=8")
foreach ($area in @("dense","suburban")) {
    $district = if ($area -eq "dense") { "--district" } else { "--suburban" }
    Invoke-AreaMeasurement "$area-control" @($district,"--fingerprint","--area-control")
    Invoke-AreaMeasurement $area @($district,"--fingerprint","--area-trace")
}
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~AreaWorkTests|FullyQualifiedName~QuadtreeStudyTests|FullyQualifiedName~SupplyChecks|FullyQualifiedName~TrafficRegistryTests"
python tools/la-preview/benchmark/test_area_profile.py
python tools/la-preview/benchmark/area_profile.py --publish
```

### SHA-256 records

| Item | Digest |
| --- | --- |
| [GP-180 original inputs and model](07-combined-routing.md#reproduce) | See the linked table for opening demand, initial prices, city and library |
| Model and IO with diagnostic hooks | `b1e7c6795c1781bf86653e41e9dbf9943029739832d70ba4b82abe0e555f3890` |
| Frozen movements | `F62A133A37F852EC52C916B6A055EF382D9943941EDEA494702847A650AE8F44` |
| LA grants and directional prices | `06B4E44E330FFC6831F1DE5177ECB63EF8CF9A97160739CC61B7FACDF0FF646F` |
| Suburban outcome | `93E8003B67D65E73A8942BB3E36C4549408840E3F16156A9C3E590F1EFCB1211` |
| Dense outcome | `3BC715CD67FD29CAF2346E7770FAD34F3DCDC0C75AE6F08CD02F938904E52309` |
