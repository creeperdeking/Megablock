# 8B.2 · Shortening the forward supply calculation

15 December 2026 · [GP-184](../../traffic/validation/scenarios.json) · [8B.1](08b1-early-reconciliation.md) · [Implementation plan](08-implementation-plan.md)

**Decision. Keep this prototype benchmark-only.** On the LA opening, median complete pricing took **125.04 s with detailed roads and 124.77 s with sections**. Sections took longer in two of three paired observations. They removed just 0.83% of forward visits and missed the 20% pricing target in both districts. No assigned worker crossed the 90-minute budget. Two unassigned pairs did.

Keep detailed roads with 128 sweeps and local resets as the experimental reference. The game still uses its 384-sweep default. Defer 8C for this candidate. The next measurement I recommend is splitting the 66–69 s spent building and verifying movements into work loading, shopping loading, turn aggregation and corridor verification. This comparison cannot predict complete LA Next turn runtime.

## What actually gets smaller

The [compiler](../../../tools/la-preview/benchmark/AreaWorkSections.cs) works from the four classes of directed requests in one **Fractional + spillback + adaptive routes** opening with shopping feedback. The full graph serves routing, signals and reporting. The experiment removes intermediate dependencies from the repeated forward sweeps. It retains all physical road slots for the rest of the estimate.

1. **Find a through movement.** Both links must stay inside one fixed four-block leaf. Protect highways, ramps, other strategic links, bridges, boundary crossings and wider boulevards. Require positive, equal capacity and no internal site access, U-turn or signal-controlled movement. All represented classes must agree on one successor and one predecessor. Count starts and ends when checking branches. Select disjoint pairs in link order so two shortcuts never claim the same road. Keep unused legal turns on the graph. Recompile from new movements after reassignment.
2. **Check the current interval.** Apply normal signal and capacity limits first. Keep each pair separate if either road has any opening queue, a proposed grant was cut by service, the first road has more inflow than it can pass or the internal requests disagree. This is deliberately stricter than the [8A screen](08a-workload.md), which used observed peak queues above one millionth after the fact. No candidate list from the control is fed into the trial.
3. **Project and solve.** For a qualifying pair A → B, A has a single internal grant per active class. Set the incoming amount at B to the proposed inflow at A. Redirect the forward updates that reached A to B and remove A from the frontier. The grant can only decrease. The downstream turn, class mix and signal service retain their detailed limits.
4. **Restore.** Put back the original neighbours and write the accepted per-class amount to A's inflow, its outgoing grant and B's inflow. Reject any increase, negative value or failed hard check. Restore before path reconciliation at 128 sweeps or as soon as proportional work finishes. Detailed storage can still send restrictions back over the join. Run the normal one-time commit, running delays, signal overlap and gate pricing. This avoids pooling space or assigning an average travel time to a square.

The [benchmark](../../../tools/la-preview/benchmark/AreaWorkSectionStudy.cs) uses a fresh solver on each pass. It can restart from frozen demand with all roads detailed on a failed expansion or solver exception. The failed attempt stays in elapsed time. The comparison checker rejects fallbacks as performance evidence. A failed identity or ledger audit invalidates the run. The planning estimate does not load physical journeys.

## Measurement design

The opening assignments and admitted shopping rows come from [GP-180](07-combined-routing.md#reproduce). The test reconstructs the original routes, aggregates all movement classes, verifies the work corridor budget and shares that immutable input between sides. Both use coordinated signals, 144 intervals of 600 seconds, **128 forward sweeps with local search resets**, unchanged reverse storage and the original path limits. Detailed grants and directional prices must reproduce the GP-183 fingerprint for the corresponding city before interpreting a trial.

The engineering target in the [plan](08-implementation-plan.md#comparison-and-decision) is at least 20% lower median complete pricing time **in both districts**, with no unexplained eligibility changes. Every comparison must satisfy the service and storage tolerances of 1e-7 and absolute balance of 1e-5 per class. These controls are independent of whether the trial runs faster.

**Complete pricing time** charges each side the same measured aggregation and verification cost once, plus its own `PriceFrozen` pass. The latter covers solver setup, section selection, projection, expansion, path reconciliation, reverse storage, commit, signal costs and reporting. It excludes the separately timed per-interval grant copy, hashing, comparison and digest audit. The instrumentation still incurs some bookkeeping. File I/O for price checkpoints, initial market and network setup, and the independent travel comparison are outside this metric. No market feedback runs on the experimental prices.

## LA timings

The first launch ran two pairs in opposite order. The second launch counted forward visits and the first reason for each rejected join. Each detailed and reduced digest matched its earlier counterpart. None of the LA or district runs used fallback.

| Pair | Order | Shared aggregation and verification | Detailed profile | Section profile | Detailed complete | Section complete |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | Detailed first | 68.835 s | 56.209 s | 57.472 s | 125.044 s | 126.306 s |
| 2 | Sections first | 68.835 s | 56.414 s | 55.936 s | 125.248 s | 124.771 s |
| 3 | Detailed first | 66.085 s | 52.996 s | 54.093 s | 119.081 s | 120.177 s |

The ratio of medians gives a 0.22% saving. Taking the median of within-pair changes gives a 0.92% slowdown. There is no reliable improvement. Median compilation, projection and expansion costs were 0.058, 0.521 and 0.323 s. Median path time fell from 3.60 to 3.44 s. Median gross profile times including audit were 59.12 and 59.05 s. The median audit costs alone were 2.99 and 3.14 s.

The control allocates an extra 856 MB on its first pass to retain all grant values for comparison. Excluding that one-time copy, observed managed allocations per profile were about 502 MB detailed and 509 MB with sections. Peak working sets were 4,430 and 5,245 MB across the two launches, including route setup and the audit. Memory measurements cover the diagnostic and cannot be extrapolated to a live turn.

### Why so little work disappeared

| Opening | Structural candidates | Disjoint pairs | Joined pair-intervals | Retained pair-intervals | Detailed forward visits | Section forward visits | Reduction |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| LA | 15,804 | 14,984 | 423,022 | 1,285,154 | 220,224,414 | 218,395,164 | 0.83% |
| Dense | 50 | 50 | 1,229 | 3,921 | 1,244,767 | 1,240,632 | 0.33% |
| Suburban | 146 | 146 | 3,793 | 11,099 | 97,512 | 93,719 | 3.89% |

The 8A screen measured past activity under 384 sweeps. This compiler must choose before seeing the outcome, using the current movement pattern and a 128-sweep cap. Its disjoint pairs were usable in **24.8%** of LA pair-intervals. Each bypass removes one initial visit but may remove few revisits. In the suburban district the visit reduction equalled exactly the number of initial checks bypassed.

Of the LA rejections, 1,116,141 first failed on an opening queue. **1,115,116 of those had at most 0.000001 vehicle-equivalents combined on the two roads**. Another 168,841 first failed the inflow or internal grant check, and 172 first failed the service check. All 3,653 dense and 11,003 suburban queue rejections were also in that tiny band. These counts describe the first failed condition only. They do not prove that the other checks would pass or that the affected intervals are expensive.

This exact-zero requirement limits what the experiment establishes. A future test could carry the small opening stock explicitly through a section and separately count how many late revisits that unlocks. Never clear a queue or relax a ledger tolerance to make it eligible. The result here applies to disjoint pairs and leaves broader network reduction open.

### District timings

Each district had two independent launches of six paired comparisons, alternating the execution order within each launch. Times are medians of twelve observations on each side, in milliseconds. One aggregation per launch was charged equally to each trial. The last column also checks how the saving varied within matched pairs.

| District | Aggregation by launch | Detailed profile | Section profile | Detailed complete | Section complete | Change in median time | Median paired saving |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Dense | 94.93 / 104.35 | 293.03 | 315.07 | 397.38 | 410.00 | 3.18% slower | 0.07% |
| Suburban | 22.01 / 23.87 | 81.00 | 76.18 | 104.22 | 98.18 | 5.80% faster | 4.88% |

The small timing differences are noisy. Neither summary clears the target. For the dense and suburban districts respectively, the extended run spent a median 2.87 and 0.39 ms compiling, 2.36 and 5.09 ms projecting, and 0.41 and 1.35 ms expanding. Grant audits across both launches took 113.0 / 126.7 ms in the dense district and 33.9 / 29.1 ms in the suburban district, detailed / sections. Median profile allocations were 13.29 / 13.48 MB and 4.34 / 4.42 MB. Peak process working sets were 270–272 MB and 199–204 MB.

## Constraints and costs

The detailed LA day used 110,750 active roads, 938,829 movements and 114 active intervals. Both versions switched to path reconciliation in 62 intervals. Searches fell from 2,782,000 to 2,656,287. After expansion 11,220,660 of 107,026,506 grants differed. The sum of absolute differences was 178.976 local vehicle-equivalents, with a largest single difference of 0.997. A single journey contributes on multiple roads. These quantities cannot be interpreted as people or lost trips.

| LA check | Detailed | Through sections |
| --- | ---: | ---: |
| Largest service excess | 9.10e-13 | 7.96e-13 |
| Largest storage excess | 1.46e-12 | 1.82e-12 |
| Largest absolute class imbalance | 1.37e-7 | 1.41e-7 |
| Recorded rounding | 4.17e-7 | 4.28e-7 |
| End queue | 4.35e-7 | 4.45e-7 |
| Held, deferred and residual offers | 0 | 0 |
| Roads with blocked entry | 829 | 829 |

The blocked set was identical. Unmet shopping remained fixed at 2,199,919.98 LA visits, 115,586.42 dense visits and 30,563.12 suburban visits. Each district passed the analytical checks. Final queues were below 7.2e-9 in the dense opening and 4.2e-11 in the suburban opening with zero held, deferred and residual offers. Repeated downstream requests do not constitute additional vehicle stock.

### LA door-to-door review

The [review](../../../tools/la-preview/benchmark/AreaWorkReview.cs) includes access, parking and both directions, using raw costs and the original opening paths. The two sets of work and shopping prices were checked on every road and signal gate. The largest gate differences were 0.70648 s for work and 0.00819 s for shopping. The table reports absolute differences in seconds, with worker and visit weights for assigned journeys and one vote per reachable pair for opportunities. Daily differences compare the sums of both legs.

| Sample | Weight | Mean outward | Mean return | Mean daily | Median daily | 95th percentile | Max daily |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Reachable work pairs | 28,425,736 | 0.000915 | 0.000296 | 0.001152 | 0.000136 | 0.004578 | 0.70507 |
| Assigned workers | 4,444,298.51 | 0.000306 | 0.000103 | 0.000397 | 0.000012 | 0.002030 | 0.70507 |
| Admitted shopping visits | 2,793,208.26 | 0.000102 | 0.000043 | 0.000134 | 0.000020 | 0.000378 | 0.01238 |

All 8,249,275 assigned pairs remained reachable. The largest total absolute worker-weighted differences by home and by workplace were 9.88 worker-seconds at home 3391 and 35.80 at job site 2481. Across all reachable opportunities the corresponding totals were 62.76 pair-seconds at home 2521 and 52.36 at job site 2511. Indices refer to the opening simulation sites.

All 27,016,319 positive shopping rows remained reachable. The largest total absolute visit-weighted differences were 1.73 visit-seconds at home 2714 and 6.02 at destination 2483. The audit took 367.99 s including setup, with 6,578.7 MB cumulative managed allocation and 6,462.1 MB peak working set. Its purpose was to compare both sets of prices. The diagnostic stops before completing a forecast.

Of 28,436,400 work pairs, 10,664 were disconnected at free flow and under both price sets. No free-flow classification changed. The 128-sweep detailed control had 9,965,605 pairs within the inclusive 5,400 s daily budget and 1,786,221 within five minutes either side. **No assigned worker crossed the budget.** Two unassigned pairs lost raw eligibility and none gained it. Neither originally had even 0.002 s of headroom. Projecting the inflow one road farther changes the order in which the forward solver distributes cuts and the remaining work at the 128-sweep handoff.

| Home → work site | Detailed seconds | Section seconds |
| --- | ---: | ---: |
| 3479 → 5033 | 5399.998768 | 5400.009731 |
| 3484 → 3183 | 5399.999344 | 5400.001418 |

Both districts had zero raw budget crossings. The largest change in an assigned daily commute was below 1.41e-8 s in the dense district and 1.28e-11 s in the suburban one. The largest shopping round-trip differences were below 1.21e-10 s and 1.03e-12 s respectively. These are frozen opening comparisons. Later employment, shopping choices, convergence and intervention responses remain unmeasured.

| District | Reachable pairs | Assigned workers | Worker median / 95th percentile in seconds | Admitted visits | Visit median / 95th percentile in seconds |
| --- | ---: | ---: | ---: | ---: | ---: |
| Dense | 87,612 | 397,812.93 | 2.27e-13 / 9.09e-12 | 156,709.01 | 1.14e-13 / 1.82e-12 |
| Suburban | 2,162 | 32,872.89 | 0 / 5.23e-12 | 32,754.18 | 0 / 4.55e-13 |

## Reproduce

Use the [GP-180 capture commands](07-combined-routing.md#reproduce) to create the three opening checkpoints. Run from the repository root. The district commands include the price review. LA uses a separate review process to respect the ten-minute guard. The two LA price files come from the first pair and the second pair reverses execution order. Run each command serially.

```powershell
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --nologo -v q -p:UseSharedCompilation=false
$dll = "tools/la-preview/benchmark/bin/Release/net8.0/Benchmark.dll"
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
$logs = @()
function Invoke-SectionStudy([string]$name, [string[]]$options) {
    $log = "tools/la-preview/out/gp184-$name.log"
    dotnet $dll --preview @options $city | Out-File $log -Width 4096 -Encoding utf8
    if ($LASTEXITCODE -ne 0) { throw "Incomplete run $name" }
    if ($name -ne "review") { $script:logs += $log }
}
Invoke-SectionStudy dense @("--district","--la-routing-sections")
Invoke-SectionStudy suburban @("--suburban","--la-routing-sections")
Invoke-SectionStudy la @("--la-routing-sections-repeat")
Invoke-SectionStudy review @("--la-routing-sections-review")
Invoke-SectionStudy sub2 @("--suburban","--la-routing-sections")
Invoke-SectionStudy dense2 @("--district","--la-routing-sections")
Invoke-SectionStudy la2 @("--la-routing-sections")
python tools/la-preview/benchmark/section_profile.py @logs
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~.SectionTests|FullyQualifiedName~SupplyChecks|FullyQualifiedName~TrafficRegistryTests|FullyQualifiedName~TransferAreaTests"
```

The [section tests](../../../tests/SectionTests.cs) cover two independent paths in a leaf, local trips, a changed branch, access, signal gates, capacity differences, boundary crossings, an upstream service restriction and a late shared work and shopping limit with short storage. The existing mixed-level tests check the separate routing partition. This experiment uses uniform four-block transport leaves. The game and benchmark built without warnings or errors. All 133 selected live, analytical and registry tests passed.

### SHA-256 records

Working tree based on `a40efef`, .NET 8.0.34 X64 Release, one solver thread. See the [original inputs](07-combined-routing.md#reproduce) and [128-sweep control](08b1-early-reconciliation.md#sha-256-records). The second build added visit and retention counters and travel distributions. Raw logs and replay checkpoints stay in ignored local output.

| Item | SHA-256 |
| --- | --- |
| Model and IO | `36ca7a6ae0553279e3327c487641ec70276879389dbd6e004c40b58f0737a1dd` |
| First benchmark DLL | `7CBE60F75935C749DD422909C900E0E89A66D936FA91B0E726EFB1C9C869E6D5` |
| Extended benchmark DLL | `4D07B624B9A8ABEDC8EC2053B55CF854C71E9BC264ED49836B4D855ED6291F7B` |
| LA detailed price file | `402EFAC2F92F19349F017515DAF620A4FF8B1597C3A2AEE5FB401EE82C12C6CD` |
| LA reduced price file | `A295AF3A826924C78B8AB12B190BB5DD7330519727F3D4476119FD2CCBD058D3` |
| LA reduced grant and price digest | `3E4C0AEB9DE76F66F2B32143F1E2E3EC8269AF6970681D29BD7A75EA3C1B27C0` |
