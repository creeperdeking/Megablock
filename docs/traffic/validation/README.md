# Traffic gameplay validation

[scenarios.json](scenarios.json) is the canonical inventory. [baseline-manifest.json](baseline-manifest.json) pins the original L10 run, input and series hashes. The [migration report](../ltm10-migration.md) records execution results. Never refresh a hash to conceal a failed comparison.

## Running from the repository root

Use .NET 8 and the project test dependencies. Normal discovery skips opt-in workloads. All fast gameplay, analytical, registry, deterministic 5×5 and extended allocator checks run by default.

```powershell
dotnet build Megablock.csproj --nologo -v q
dotnet test tests/Megablock.Tests.csproj -c Release
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_CASE = 'L10'
$env:MEGABLOCK_BINS = '144'
$env:MEGABLOCK_RESULTS = '.godot/validation-' + [guid]::NewGuid().ToString('N')
foreach ($sample in 1,2,3) {
    $env:MEGABLOCK_ID = "$sample"
    dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~TrafficStudy.ColdRun
    if ($LASTEXITCODE) { throw 'Cold run failed' }
}
Remove-Item Env:MEGABLOCK_BENCH
```

Each process warms a two-link fixture before compiling the actual cold run. Use SmallL10 for the synthetic export, L5 or SmallL5 for resolution diagnostics. The city workload requires the exact local Uniform zoning save. Missing or different input is unavailable evidence. Files are created exclusively, so use a fresh folder. IDs ending in 1 also save gzip-compressed JSON and check L10 parity after timing. The arrays In, Out, End, Queue and Time are link-major, Arrivals is key-major, all with stride 144. Key = 4 × destination + 2 × purpose + leg. Storage and Demand give denominators and assigned outward volumes. JSON summaries retain by-key totals, corrected time per bin, access stock, overload diagnostics and work.

## Representative weekday

Run the normal suite first with the benchmark environment variable unset. Filter on WeekdayTests for the deterministic activity fixtures. For the single-day and finer-grid matrix use these commands after the Release test build.

~~~powershell
$env:MEGABLOCK_BENCH = '1'
$env:MEGABLOCK_RESULTS = '.godot/weekday-' + [guid]::NewGuid().ToString('N')
foreach ($case in 'cold1','cold2','cold3','small','smallfine') {
    $env:MEGABLOCK_ID = $case
    dotnet test tests/Megablock.Tests.csproj -c Release --no-build --filter FullyQualifiedName~WeekdayTests.Measure
    if ($LASTEXITCODE) { throw 'Weekday failed' }
}
Remove-Item Env:MEGABLOCK_BENCH
~~~

Each invocation warms a tiny separate round trip. Keep builds, profilers and other runs out of the measurement window. The city workload requires the frozen save. The small case uses the synthetic parcel generator. Use the same preview commands above with ID audit1 for a grant audit. SavedCityStaticBuckets independently replays both routing directions. Do not equate returns that would be desired at free flow with measured releases.

GP-017 checks actual admission, causal eligibility, assignment and scheduled release. GP-017E characterizes remaining bias under positive bottleneck service. Investigate false early release above both five vehicles and 10% of affected demand, window errors over ten percentage points, persistent wrong-origin availability or intervention reversal. GP-018 checks paired weekday changes, progress and cancellation. GP-018A measures single days of 144 bins. Reconcile offers with home completions and all remaining inventory at midnight. Zero admission with positive assigned arrivals, causal violations or duplicate grants fail regardless of timing. Review combined time sensitivity over 5%, complete weekday integration over 60 s, bins over 1 s and activity overhead over 20%. These performance objectives do not change hard tolerances.

## Registry lifecycle

ACTIVE means an executable check, CHARACTERIZATION means a diagnostic with an open limitation, and NOT_IMPLEMENTED requires a missing capability and future acceptance conditions. Record execution separately. Add a paired deterministic hypothesis before editing a feature. Activate its pending cases in the same change. A hard failure blocks acceptance. GP-013 conserves mass now and retains a separate known starvation example. GP-014 is opt-in. GP-027 has no independent observations.

## Measurement

All physics uses fractional vehicles, seconds, metres, veh/s and veh/m. Convert to veh/h or minutes only at presentation boundaries. Measure from actual grants and committed stocks. For each fixture define evaluation horizon, loading interval, recovery/drain interval, and initial inventory. Distinguish day cutoff from optional drain; never use a longer horizon for one alternative without disclosure.

| Metric | Definition / use |
|---|---|
| Scheduled served offers | Unique road-bound vehicle demand in the schedule; exclude separately reported intrablock/unserviceable demand. Include direct zero-road completions consistently in their own category if the fixture has them. |
| Admissions and arrivals | Actual accepted source grants and sink grants by applicable key and time; internal link admissions/discharges are traversals, not unique journeys. |
| Inventory and occupancy | Pending + eligible link stock and stock / physical storage, cross-checked against A−B. This is not a measured spatial queue length. |
| Source queue | Persistent offered but not admitted vehicles, by access and applicable key. Do not accumulate repeated rejected boundary requests as fresh demand. |
| Road vehicle-time | Sum over links and steps of h × (N0+N1)/2. Report total veh·s, excluding activity parking. |
| External queue vehicle-time | Sum over access queues and steps of h × (Q0+Q1)/2. Report separately. Endpoint integration is a numerical estimate, not individual observed waiting. |
| Mean road/combined travel time | For empty-start, fully drained, fixed completed demand: respective vehicle-time integral / completed road journeys. For non-drained runs report inventory, completed fraction and vehicle-time over the horizon; do not call the quotient exact average completed-trip time. Distinguish vehicle from person travel and separate connector/intrablock time. |
| Congestion delay | On comparable completed demand, total road+source vehicle-time minus free-flow route vehicle-time, with consistent access connector convention. Compute free-flow baseline from admitted/scheduled route-weighted path lengths and free-flow velocities or a matched uncongested run. Do not subtract the free-flow baseline of trips still in transit from a truncated integral without accounting for censoring. |
| Bottleneck evidence | Time spent constrained by sending/service/receiving, actual granted flow, sustained upstream occupancy, external queues, and location of the binding constraint. Count denied attempt volumes separately (not unique vehicles). |
| Congestion map | Directional per-link occupancy, duration above e.g. half storage, measured flow and constraint causes, aggregated to connected corridors. Occupancy alone does not distinguish stopped traffic from high flow. |
| Local accessibility | Arrival fraction by activity time window, actual access admissions and held waiting/stock; after 6D, by origin subject to attribution uncertainty. Avoid treating lower city-wide vehicle-time as proof that all blocks benefit. |
| Infrastructure effect | Paired absolute and relative change in delays, throughput, hotspot extent and accessibility for a controlled intervention, with displaced congestion and demand/routing changes separately reported. |
| Runtime and memory | Demand compile, physical setup, integration incl. normal reporting, end-to-end wall, slowest reporting bin, arrays estimate, working set, allocation/GC, work counters and actual step. |

Use robust absolute-plus-relative differences; if the reference is effectively zero, report an absolute difference and mark relative error unavailable. A vehicle in a queue is not an extra vehicle. Before Stage 6D a suitable network invariant is `initial + cumulative unique offers = external stock + road stock + destination completions + explicit boundary egress + numerical removals`, with scope adjusted to a closed network or open fixture. After Stage 6D, distinguish a new outbound vehicle from its return leg: parked, return queued, travelling back and home-completed inventories partition the same physical vehicles. Do not count a return release as creation of another vehicle in the global tour ledger.

## Acceptance

The numbers below are **initial game-design engineering thresholds**, not traffic engineering standards or evidence of real-world calibration. They can be revised with documented designer approval and a measured reason. Predeclare thresholds before inspecting a candidate's results. Retain old measurements; do not replace them with a convenient new golden value.

| Level | Gate / screening rule |
|---|---|
| Hard ledger | Existing network/key tolerance `max(1e−7 veh, 1e−10 × relevant cumulative offered mass)`; link tolerance `max(1e−9 veh, 32 × binary64 machine epsilon × relevant cumulative scale)`, or independently justified existing tighter tests. Never use .NET `double.Epsilon` as binary64 machine epsilon. Preserve fixture-specific analytical tolerances. |
| Hard physics | No above-tolerance negative stock, storage/capacity/service violation, illegal destination/turn, spurious bypass of a physical closure, transfer before eligibility, same-step use of inflow or missing return credit. Each shared resource charged once. Verify independent ledgers; clamps are not a substitute for accounting. |
| Closure/recovery | Finite pulse drains after reopening within analytical/event-grid tolerance where the fixture has sufficient downstream service and no gridlock. Otherwise explicitly account for pending/stranded stock. Legitimate gridlock is not numerical disappearance. Known threshold tails are characterization until resolved; full-day release gate stays open. |
| Analytical fixture | Exact aligned cumulative tests to existing tolerance; fractional delays against the piecewise-linear history oracle, nonaligned events with explicit time-grid approximation. Not a blanket 20% exemption for incorrect formulas. |
| City travel-time calibration | Target mean comparable journey time within roughly 15–20% of a credible independent reference, and mean/total congestion delay within roughly 20–30%. Compare matching demand, geometry, time, modes and vehicle/person definitions; if unavailable, mark empirical calibration NOT_MEASURED. Do not treat old CTM or an arbitrary national commute average as empirical truth. |
| City time-step sensitivity | Against the same LTM at a finer safe grid, prefer ≤5% combined vehicle-time difference and broad arrival/accessibility stability. Report all-road flow L1, hotspot and per-access differences as diagnostics; no CTM matching requirement. |
| Local sensitivity | As initial review triggers (not automatic rejection): >20% change in material controlled access throughput, or >2 s change in average external wait per served trip citywide; flag local queues increasing by both ≥5 vehicles and ≥50% where sustained/relevant. Investigate bottleneck cause, affected demand and access consequences. Never hide local defects behind a city average. |
| Hotspots | Deliberately binding constraints should create identifiable upstream delay/queue and a plausible recovery; relieve them with a controlled intervention. For a city compare persistent corridors, severity and cause rather than exact cell/link episodes. No hard threshold for matching each historical link or exact crossing time. |
| Infrastructure effect | In deliberately isolated, binding fixtures, expect the intervention to materially improve the targeted metric (e.g. ≥5% reduction in upstream delay or ≥5% throughput gain when predeclared and physically feasible); never demand this for a nonbinding intervention. Whole-network improvements depend on routing, demand and displaced bottlenecks. Require explainable trade-offs, not universal monotonicity. |
| Performance | Outbound 208-block reference: initial ≤10 s to 09:00, ≤60 s day, ≤1 s slowest physics bin; preferred ≤5 s, ≤25 s, ≤0.3 s. Report historical L10 8.57/30.87/0.68 s separately from new measurements. Prefer faster among gameplay-valid options. These targets are objectives, not permission to break conservation or remove features. Full-day with returns has its own new baseline; record the cost rather than treating an outbound timing as the full-day target already achieved. |

The observed L10 local throughput change (+6.6%) and mean added external wait (+0.73 s) are accepted known sensitivity at adoption. The peak queue increase and approach 637 redistribution remain documented. Do not restart the engine study to resolve them. Use the existing fork and future activity tests to ensure they do not produce unbelievable gameplay. For future changes in nominal step, routing or geometry, require an explicit choice supported by scenario results and actual timing; a review trigger prompts a bounded investigation, not mandatory return to CTM or a full new solver.

Performance/credibility are a trade-off only **after hard correctness**. If an active scenario fails its predeclared mandatory mechanism or capacity check, fix it or disclose a blocking issue; do not approve based on faster timing. If a soft screen triggers, write the physical explanation, affected fraction of demand, magnitude, uncertainty and accept/defer/fix decision. If real-world observations are unavailable, clearly distinguish synthetic plausibility from measured calibration.

## Strategic scenarios

GP-S01 through GP-S13 live in [strategic/scenarios.json](strategic/scenarios.json). GP-S10 through GP-S13 are the C3 estimator. They cover free-flow profiles, independent point queues and the experimental point-queue loader. A virtual queue cannot pass a spatial spillback assertion; those rows stay `NOT_REPRESENTED`. A missing causal metropolitan comparison stays `NOT_MEASURED`. Exogenous city loading is in [the Stage 6F.5A report](../stage6f5a-results.md). Instructions and the earlier recommendation are in [strategic/README.md](strategic/README.md) and [the Stage 6F report](../stage6f1-6f5-results.md).
