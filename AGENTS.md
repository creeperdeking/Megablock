# Screenshots without opening a window

Use this to check a UI change. Do not launch the game on the desktop, and do not drive the user's screen.

Godot's `--headless` driver only has the dummy renderer, so it cannot draw the interface. The capture below still uses the Windows renderer, but the window is hidden, unfocusable, and parked off-screen. It never comes to the foreground.

## Build

Build with the .NET SDK. Do not use `godot --headless --build-solutions`.

```powershell
& "C:\Program Files\dotnet\dotnet.exe" build "c:\Users\alexi\MEGADocuments\Projets\Megablock\Megablock.csproj" --nologo -v q
```

The Godot binary is `C:\Program Files (x86)\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe`.

## Capture

`Main` reads a user argument, `--capture`, followed by a PNG path. Arguments after `--` are user arguments. While that path is set, the window is forced to 1440×900 at (-3200, -3200), the block editor tab is selected, and after a few frames the root viewport is saved. The process then quits and does not write `city.json`.

```powershell
$shot = Join-Path $env:TEMP "megablock-capture.png"
if (Test-Path $shot) { Remove-Item $shot -Force }
$godot = "C:\Program Files (x86)\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
$arg = "--path `"c:\Users\alexi\MEGADocuments\Projets\Megablock`" -w --resolution 1440x900 --position -3200,-3200 --audio-driver Dummy -- --capture `"$shot`""
$proc = Start-Process -FilePath $godot -ArgumentList $arg -PassThru -WindowStyle Hidden
if (-not $proc.WaitForExit(25000)) {
    Stop-Process -Id $proc.Id -Force
    throw "Capture timed out"
}
Get-Item $shot
```

`-w` asks for a normal window instead of the project's maximized mode. `--position -3200,-3200` places it off the desktop. `-WindowStyle Hidden` keeps the process from showing a taskbar window. `--audio-driver Dummy` stays silent.

The PNG is the result. Read that file to check the layout. A nonzero exit after the file exists can still be a finished capture, because the process is quitting. If the file is missing, the capture failed.

The current capture always opens the Block editor tab. To check the map, or another tab, change the tab selected in `Main._Process` before running it again.

## Panning and zooming

A performance problem while panning the map is also a zooming problem, and the reverse. When you investigate one, measure the other before you stop. Both move the camera, and both have to refresh anything whose position, width, or spacing is defined in screen pixels.

## Transport, accessibility and city outcomes: design and acceptance policy

### Product objective

This is a strategic city-building game, not a traffic engineering simulator. The city score ultimately reflects the benefits residents can obtain from the city and the drawbacks they experience. Transport is a means of accessing employment, services and amenities, at a cost in time and resources. Congestion is an intermediate mechanism, not the ultimate output.

The primary transport deliverables are credible door-to-door travel costs, accessible opportunities, capacity-constrained employment allocation, service accessibility and residential attractiveness, and credible changes in those outcomes after player decisions. The player should be able to identify important infrastructure constraints and assess useful remedies. Low traffic or low congestion alone is not success: inaccessible employment, unmet needs and suppressed activities can make an uncongested city unsuccessful. Proximity, mixed land use and non-car access can be as valuable as additional road capacity.

Prefer the least computationally expensive model that satisfies these objectives. Performance and metropolitan scalability are first-class design constraints. Do not spend computation resolving individual trajectories, precise queue locations, exact queue-drain times or historical solver differences unless their effect on gameplay justifies the cost. Do not misrepresent an approximation as a physically loaded network.

### Commuting budget and accessibility

- The intended recurring work-commute rule is a maximum of 5,400 s (90 min) **per working day, outward and return combined**, not 90 min per leg. Use expected door-to-door morning and evening costs, including applicable access, waiting and transfer time. Directions and departure conditions can differ. Do not impose two independent 2,700 s limits. A 1,800 s outward trip and a 3,300 s return are feasible; a 1,800 s outward trip and a 4,200 s return are not.
- Treat this as a game-design constraint on expected employment choice, not a universal empirical law or a timeout on physical vehicles. The intended default excludes recurring employment choices above the budget. Any exceptional population group, tolerance or alternative policy requires an explicit design decision. A smooth attractiveness penalty approaching the limit may be tested, but do not silently change the limit. Unexpected realised delays may exceed it; retain all live vehicles, activity credits and return obligations.
- Exploit safe free-flow lower bounds: reject a new home/work candidate if no legal round trip exists or the sum of its minimum outward and return costs exceeds 5,400 s. A bounded search must allow asymmetric legs and account for all supported feasible modes and access policies. Rebuild invalidated candidates after infrastructure or policy changes. Do not prune an existing trip or its return because its expected or realised journey now exceeds the budget.
- Estimate travel costs for feasible but currently unassigned opportunities as well as loaded OD pairs. Zero observed flow does not mean zero travel time, nor does it mean a destination is inaccessible. Preserve explicit unreachable, over-budget, uncertain and not-measured states. Use sparse candidate relationships and avoid dense all-city OD-by-time arrays unless justified by measurement.
- Distinguish potential accessibility (quality, quantity and reachability of opportunities), realised employment/service allocation and unmet needs. Employment allocation must not exceed available workers or job capacity. Apply analogous service capacity constraints where the feature models them. A resident cannot receive the realised benefit of every accessible job or service. Keep persons, jobs, activities, vehicle tours and journey legs in separate units and ledgers.
- Use purpose-specific service accessibility and time costs; do not apply the work commute limit indiscriminately to shopping or other activities. Evaluate housing attractiveness through the actual benefits, costs and opportunities available to residents, not road saturation alone.
- Account for unmet, suppressed or infeasible activities rather than silently redistributing all potential demand or rewarding fewer trips as an improvement. Distinguish a behavioural choice not to travel from physical denial of a scheduled departure. Do not count the same benefit or lost time twice in the city score (for example, both commuting time and the same lost discretionary time as independent full penalties).
- Accessibility, employment choice, demand and congestion form a feedback loop. When this feedback is implemented, use bounded planning-turn updates, explicit convergence diagnostics and stable expectations; avoid reassignment every physical step. Keep fixed-demand transport comparisons separate from behavioural/economic comparisons. Report unsettled allocations and over-budget realised or expected commutes honestly. Do not invent a utility formula, score weighting, relocation policy, mode choice or service budget without an explicit design decision.

These are permanent design requirements for future accessibility and economic work, not a claim that the current implementation already supports them. Do not introduce the commuting cutoff, demand suppression or employment reassignment into a frozen solver experiment unless its scope explicitly calls for it.

### Active engine and scope

The mixed multicommodity LTM is the sole production road propagation engine, with a nominal maximum step of 20 s, reduced for the shortest characteristic travel time and aligned to the 600 s reporting grid. Keep finer steps of the same implementation for testing. CTM is historical and archived in Git; do not restore it, add a CTM option or require CTM parity.

Do not implement strict FIFO, lane changes, explicit pocket geometry, agent simulation or alternate physical engines without evidence of a material gameplay problem and an explicit design decision. Future infrastructure may require new node types and shared resource constraints; validate these as features, not as excuses to redesign propagation. Experimental strategic estimators may be investigated independently of the production LTM; their adoption requires an explicit decision supported by gameplay and performance evidence.

### Non-negotiable correctness, by model scope

For all models:
- Respect legal connectivity, closures and physically feasible minimum travel costs. Distinguish desired demand, estimated demand/throughput and actual loaded throughput. Never describe a statistical estimate as measured physical movement, speed, occupancy or empirical accuracy.
- Preserve the applicable population, employment, activity and demand accounting. No negative stocks or unrecorded numerical removals. Do not hide unmet demand, inaccessible destinations, unfinished journeys or unrepresented mechanisms. Use SI units with explicit interface conversions.

For engines claiming to load journeys:
- Conserve fractional vehicles globally and by applicable destination/purpose/leg and activity ledger. Record numerical removals explicitly. Enforce the applicable shared road, movement and node service capacities. No unphysical mass transfer beyond documented floating-point tolerance. Do not create trips from denied offers, rounding losses or scheduled return demand alone.
- Preserve causal travel and arrival-backed returns. Statistical origin attribution must be constrained and tested. Keep queued, admitted, in-transit, parked, released, completed and unpaid-request quantities distinct. Do not create a return from a planned departure or an unsupported estimated arrival.
- Preserve closed-road and closed-movement semantics and prevent double allocation of shared resources. Use frozen inputs and explicit allocation/commit boundaries appropriate to the model. Record actual grants, not repeated attempts, for admission and arrival accounting.

For production LTM specifically:
- Enforce actual road storage, sending, receiving and node service capacities, physical travel and backward-wave delays, and simultaneous commit from frozen prior state. Preserve existing physical invariants, grant order and deterministic same-configuration refactor regressions. Do not weaken these requirements to accommodate an estimator.

For statistical accessibility and delay estimators:
- An estimator is not required to simulate finite road storage, spillback, individual vehicles or exact grant sequences. Local analytical service limits must be respected in its queue calculations; audit inconsistencies between those calculations and estimated OD flows. Label unresolved capacity inconsistencies, approximation risks and omitted spillback explicitly.
- Estimated OD arrival profiles are estimates, not actual LTM arrivals. They may inform strategic opportunity and time-cost calculations; they must not be used to credit the existing physical activity ledger. Before promoting a model to a journey loader, demonstrate conservative capacity-constrained arrivals and return accounting. Never claim conservation alone proves throughput feasibility or correct home attribution.

### Acceptance hierarchy

1. **Correctness for the claimed scope.** Hard routing, accounting, analytical and applicable physical checks pass. Preserve existing production invariants. No fabricated opportunities, capacity, arrivals or benefits.
2. **City outcomes and accessibility.** Credible expected outward/return OD costs; reachable jobs and services; employment allocation and unmatched workers; residential attractiveness; activity access; and city-score response when those features exist. Judge accuracy by affected residents and opportunity catchments, including near the 5,400 s work budget, not only citywide averages. Validate actual changes in outcomes after infrastructure and land-use interventions.
3. **Actionable constraints and credible transport costs.** Identify meaningful demand/service/supply constraints, distinguish potential overload from proven binding resources and secondary symptoms, and estimate the direction and approximate benefit of interventions. Travel-time and delay integrals, arrival profiles and completion fractions are supporting metrics. Do not require exact secondary queue maps or congestion timings. Congestion can move elsewhere; not every road must improve.
4. **Robustness and performance.** Prefer stable accessibility and economic outcomes under reasonable numerical settings. Among models meeting the preceding requirements sufficiently for their intended use, select the fastest and simplest. Treat modest transport-level discrepancies as acceptable when their downstream gameplay effects are immaterial. Profile representative workloads, including compilation and any choice-feedback iterations. Prefer bounded passes, sparse data, indexed state and predictable workload over exact event timing. Do not accept an unbounded event explosion merely for numerical precision.

The hierarchy is not a requirement to implement every city-score feature before continuing current transport experiments. Test implemented features now and register the others with activation requirements. A diagnostic may be useful without qualifying as a production journey loader. Do not replace the production engine on fixture results alone.

### Numerical targets and evidence

The gameplay validation registry specifies metrics, tolerance formulas, scenario-specific direction/range tests and performance targets. They are engineering review targets, not professional calibration standards. Broad travel-time and delay calibration targets apply only when credible, comparable independent reference data exist. Mark unavailable empirical validation as NOT_MEASURED. LTM10 is a useful detailed numerical comparator, not empirical truth; finer LTM steps are diagnostics. Do not restore CTM comparison gates.

For strategic estimator comparisons, report population- or demand-weighted OD cost errors and affected opportunity counts, not only aggregate vehicle-hours. Include direction-specific costs, the distribution around the work budget, feasible/infeasible classification, per-home and per-employment catchment results and intervention ranking/benefits when available. Compare the same input, route policy, mode, time horizon and cost definition. For unfinished journeys distinguish censored transport exposure from completed-trip means; never reward a model for leaving more trips unfinished. Report accuracy coverage and unavailable OD costs, especially for untravelled opportunities. Use analytical fixtures and independent evidence where available. Do not silently relax hard tolerances, regenerate golden results or weaken scenarios after seeing outcomes; document and justify intentional changes.

### Permanent gameplay validation and workflow

- Add or extend a deterministic scenario with a predeclared hypothesis, controlled baseline/intervention, metrics, review thresholds and expected direction/range. Retain existing hard-physics tests. Separate fixed-routing loading, route-choice/demand feedback and economic outcome tests.
- Extend the existing registry, rather than create a competing library, to cover: asymmetric work commutes and the 5,400 s boundary; an attractive but unreachable/over-budget employer; competition for limited jobs; congestion shrinking a labour catchment; a new connection expanding a catchment; closer jobs or services reducing time costs; disconnected low-traffic neighbourhoods; and meaningful residential attractiveness and city-score responses. Include unassigned but feasible OD opportunities, and behaviour that suppresses optional travel without hiding unmet needs. Add highway and non-car accessibility tests when their prerequisites exist.
- Test supported features now and register unsupported scenarios as NOT_IMPLEMENTED with prerequisites and acceptance specifications; do not report fake passes. Activate scenarios when their prerequisites are implemented. Keep GP-027 independent empirical validation open until measured.
- Run normal regressions and appropriate opt-in benchmarks; state revision, input hashes, actual step/bin, run scope, repeats, timing boundaries, allocation and measurement limitations. Report pending/held/stranded stock and unserviceable demand; do not equate complete outbound simulation or exogenous both-leg loading with full-day endogenous activity traffic.
- Prefer a bounded investigation with an explicit decision. Do not defer core gameplay features indefinitely to refine solver realism. Do not add a new model solely to resolve differences between numerical approximations. Keep experiment results and reference artifacts reproducible; verify archive recovery and note local-only evidence.

### Strategic screening and OD delay models (experimental)

Static assignment, time-aligned free-flow profiles, independent point queues, the semi-dynamic point-queue loader C and the proposed C3 OD delay estimator are experiments, not additional production road engines. Their intended value is cheap expected travel costs, accessibility analysis and actionable infrastructure constraints.

- Distinguish unconstrained desired demand, capacity-constrained throughput and spatial congestion. A virtual queue is not physical occupancy; a predicted overload is not a proven cause. Test upstream metering, shared constraints, closed movements and omitted spillback rather than summing independent queues as verified city delay.
- For C3 use the approved bounded path/profile estimation experiment, with deterministic inputs and a fixed pass budget. Audit route sampling, downstream metering, residual capacity inconsistency, minimum costs, unfinished demand and extreme congestion. Do not create a new exact event-driven loader inside C3.
- Validate improvement decisions and adverse effects on other traffic, not merely agreement between congestion maps. As accessibility features become available, prioritize OD cost distributions, opportunity reachability and employment/score outcomes over matching aggregate LTM traffic alone. If a necessary cost or outcome cannot be observed in the reference, mark it unmeasured rather than synthesizing a comparison.
- A strategic model need not reproduce finite-storage spillback everywhere; measure the consequences and make the scope explicit. LTM finite-storage invariants stay unchanged. No promotion without a documented decision, suitable metropolitan tests and a credible account of what the approximation misses.
- Keep current feasibility experiments deterministic and single-threaded, with immutable compiled inputs; do not parallelize to obtain a favourable number. This is an experimental control, not a permanent ban on parallelism. Future optimized implementations should use clear state ownership, explicit synchronization and deterministic reductions where applicable.

### Current development state

The LTM remains the sole production engine. Stage 6F.5A and the C3 OD delay experiment were performance limited (docs/traffic/stage6f5a-results.md and docs/traffic/validation/strategic/c3-results.md). Retain matched LTM10 references, frozen demand and the existing scope restrictions. Do not implement the commuting cutoff or accessibility feedback in those matched runs.

The separate Job access planning view compares free-flow access, unconstrained-by-time employment and employment with the 5,400 s daily budget. A single exchange can recover some avoidable unmatched workers. Longer chains remain a known limitation. See docs/traffic/job-access.md and GP-028 through GP-035. The planning assignments never fund physical activities.

The optional Phase 3 congestion estimate (docs/traffic/congestion.md, GP-032 and GP-036) prices fixed demand, then reports one trial rematch. It does not feed that rematch back into congestion. Keep unsettled metering, omitted spillback, deferred gate demand and unfinished local queues visible. Treat service tests as estimates until intervention benefits are validated.

Preview turn and Next turn use the separate bounded employment feedback calculation (docs/traffic/turns.md, GP-037 through GP-040, GP-042). Workers leave only if existing compatible jobs are all demonstrably too far at free flow or unreachable. Never infer departures from competition, unsettled prices or numerical residuals. Freeze the remaining residents and job stocks, update expectations on fixed routes up to three times by default and reprice the final demand. Report the mean daily commute and the share strictly below 90 minutes separately from the inclusive 5,400 s eligibility rule. City format 2 stores placement stocks, departures and travel expectations. GP-041 and GP-043 investigate adaptive averaging under a 180 s review target. Keep the optional qualification experiment separate from job sectors. No automatic development or physical activity credits follow from this planning estimate.

Standard planning turns now include phases 6A–6D (docs/traffic/markets.md, GP-044 through GP-046). Freeze economic offers and shopping times within a turn. Allocate separate office and ordinary slots within qualification tiers. Recompute visit capacity from staffed retail and active floor. Only served visits contribute to estimated pressure. Keep GP-039, Test averaging, fixed access comparisons and physical traffic independent of this economic feedback. Metropolitan convergence and empirical calibration remain open.

Economic phases 6E–6F add diagnostics and optional fractional hiring for up to 14 rounds (docs/traffic/fractional-hiring.md, GP-047 through GP-049). Keep the final independent commute check, separate tier and sector capacities, and explicit unsettled status. The fractional method remains experimental.

Phase 6G optionally adds directional congestion prices to fractional hiring (docs/traffic/congestion-prices.md, GP-050 through GP-052). Use these prices only for hiring preferences and exchange ordering. Keep the 5,400 s budget, actual travel estimates, pay and departures independent of the penalties. All three GP-051 metropolitan runs remained unsettled. Keep standard and unpriced fractional hiring available as controls.

Full-day LTM results remain provisional while runtime, overnight carryover and statistical origin accuracy are open. Congestion-aware routing, highways, internal block networks and the full accessibility/economic feedback are subsequent features. See docs/traffic/validation/README.md and docs/traffic/validation/strategic/README.md. Update this status as milestones are actually completed; the product objective and acceptance hierarchy remain permanent.
