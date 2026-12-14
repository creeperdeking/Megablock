# City simulation validation

**Current model** · Use the developing turn with **Fractional + spillback + adaptive routes** and shopping feedback. Read the [decision study](../../simulation/validation/decision-stability.md) for the current comparison. Discuss any older model with the user and obtain agreement before running it. Historical results retain their original method.

[scenarios.json](scenarios.json) is the canonical inventory. Entries marked `ARCHIVED` retain their original hypotheses and test names. Run them on the local Git branch `codex/archive-traffic-diagnostics`. Its validation guide covers the physical and strategic benchmarks. The original L10 hashes and evidence remain historical references. GP-027 is still unmeasured.

For GP-115 through GP-127, see the [reference cities](../../simulation/validation/reference-cities.md) for paired openings, hypotheses, run commands and observations. [GP-128](../../simulation/validation/highway-crossing.md) traces the highway ramps and shopping pressure across hiring rounds.

[GP-129 through GP-131](../../simulation/validation/shopping-feedback.md) cover shopping feedback, shared road availability and recovery on the same bridge.

## Running from the repository root

Use .NET 8 and the project test dependencies. Normal discovery skips opt-in workloads.

```powershell
dotnet build Megablock.csproj --nologo -v q
dotnet test tests/Megablock.Tests.csproj -c Release
```

For a metropolitan turn benchmark, set `$env:MEGABLOCK_BENCH = '1'` and run `dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~MarketTests.Metropolis`. Set `MEGABLOCK_RESULTS` to a new directory for each run. Remove the opt-in variable after the benchmark.

GP-077 and GP-078 cover [directional spillback](../spillback.md). The optional saved-layout study requires local city files and does not change standard turn pricing.

GP-089 runs eight developing turns on the local **Uniform zoning** save. With the opt-in environment variables above, use `dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~HomeChoiceTests.UniformConvergence`. The output `uniform-convergence.json` includes the starting city hash, round cap, feedback history and independent final checks. Only the in-memory session advances. See [fractional spillback](../spillback.md) for interpretation.

GP-090 covers [economic stability](../economic-stability.md). For GP-091 use the same UniformConvergence command as GP-089 on an isolated copy of the input. Phase 8E saves each round's outcomes, with a window from round five onward. Verify them against the final review and the occupied rental value before development. Older results omit those fields.

GP-094 to GP-097 cover business access, commercial viability and [diagnostic rents](../business.md). The GP-096 opt-in test `BusinessTests.Uniform` records a single developing preview including both rent summaries. GP-098 uses the original 2006 Uniform zoning layout and runs 40 in-memory turns, so allow considerably more time than for one preview. Use an isolated copy with the original opening city, zone, road and template designs. In PowerShell, set `$env:MEGABLOCK_BENCH='1'` and `$env:MEGABLOCK_RESULTS` to a separate output directory, then run `dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~ZoningTests.UniformInterventions`. The output is `uniform-interventions.json`. Check the input hash and [case definitions](../uniform-interventions.md) before comparing results.

GP-101 covers [dwelling supply, household size and sharing](../housing.md), including the legacy area conversion, stock preservation, vacancies and turn history. GP-102 runs one developing turn on the local Uniform zoning city. Set `MEGABLOCK_BENCH=1` and `MEGABLOCK_RESULTS` to an output folder and run `dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~DwellingTests`. The current output is `rent-sharing.json`. The age-only comparison is `shared-households.json`. GP-104 tests bounded rent responses, pooled and independent affordability, recovery and replay. GP-103 tests fixed age-based sharing, pooled family budgets, individually affordable roommate shares and multigenerational housing and job choice.

GP-105 compares [sixteen years of household formation](../sharing-years.md) with rent-responsive and age-only sharing. Use the same opt-in environment variables and run `dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~SharingStudy.UniformYears`. The two series and per-turn block files are written to the selected results directory. Each case loads a fresh copy of the same save.

GP-106 and GP-107 cover [local rents, subdivision and the migration checks](../housing-market.md). Set `MEGABLOCK_BENCH=1` and `MEGABLOCK_RESULTS` to an empty output folder. Run `dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~SharingStudy.HousingMarket` to regenerate the three sets of eight turns. The baseline uses 9D.4, smooth uses 9D.5 and split enables both changes. The test scans all jobs with capacity left at the entry step, including planned offers, and compares them with the bounded shortlist. It measures the opening and closing inventory against those same jobs. GP-107 runs in the regular suite.

GP-108 and GP-109 cover [same-turn vacancy chains](../vacancy-chains.md). The regular tests include the GP-107 timing control, released homes, demand protection, constrained jobs, the shared worker allowance, saved reports and rewind. With the opt-in environment above, run `dotnet test tests/Megablock.Tests.csproj -c Release --filter FullyQualifiedName~SharingStudy.VacancyYears`. This writes `chains.json` and eight per-block files in the chosen results folder. The comparison uses the `split` case in [GP-106](housing-market.json). The benchmark checks the 2006 Uniform zoning hash, so use the unchanged starting save.



GP-099 checks local priority for retirees, fallback to distant homes, competing origins, repeated previews and transfer of a whole age cohort. GP-100 checks business margin calibration independently of support and closure decisions. See the [paired results](../calibration.md) for the frozen assignment comparison and the two developing cases. The GP-098 output includes the migration totals for each case. Compare the number of people aged 65+ with each district's population and with the opening population exposed to departure. Local moves are transfers inside the city.

## Registry lifecycle

ACTIVE means an executable check, CHARACTERIZATION means a diagnostic with an open limitation, and NOT_IMPLEMENTED requires a missing capability and future acceptance conditions. Record execution separately. Add a paired deterministic hypothesis before editing a feature. Activate its pending cases in the same change. A hard failure blocks acceptance. GP-013 conserves mass now and retains a separate known starvation example. GP-014 is opt-in. GP-027 has no independent observations.

## Archived physical and strategic measurements

The remaining sections describe the historical benchmarks. Run them from the archive branch.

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

GP-110 through GP-112 cover [portable retirement housing equity and operating decisions](../business.md). The two-turn Uniform zoning benchmark uses `SharingStudy.BusinessYears`.

GP-113 checks [versioned assumptions](../../simulation/assumptions.md), saved inputs and historical compatibility. GP-114 compares the pre-extraction outcomes of both Uniform zoning turns to the current calculation. See the [parity procedure](../../simulation/validation/README.md) and [fixed digests](parameter-parity.json).
