# Profiling a developing turn

Use the default **Fractional + spillback + adaptive routes** with shopping feedback. The benchmark compiles the project's Model and Io sources directly. The same [profiler](../../../src/Model/SimulationProfile.cs) works in the game and the console benchmark. No generation of instrumented C# files is needed.

## Collect a profile

From the repository root, run one command at a time in PowerShell.

```powershell
python tools/la-preview/benchmark/run.py --suburban --preview --audit-opening --fingerprint
python tools/la-preview/benchmark/run.py --district --adaptive --fingerprint
python tools/la-preview/benchmark/run.py --ten-minutes --adaptive
```

Add `--no-profile` to skip stage measurement. For smaller comparisons, `--fingerprint` hashes the directed costs, employment and visits, catchments, economic reports, census, development changes, review, expectations and all feedback rounds with their elapsed seconds removed. Hashing happens after the clock stops. It materializes travel rows and JSON in memory, so leave it off for metropolitan runs. Console audits are compiled using optional partial methods. See the [benchmark options](README.md) for timer boundaries and exit codes.

For game diagnostics, put `--profile-turn` after the Godot user argument separator `--` with the project's Godot 4.7.2 .NET executable. The game prints a profile to the Godot console after a new calculation or cancellation. The in-game calculation excludes the main-thread snapshot, publishing a turn, saving and drawing the result. A reused preview does no new simulation work. Profiling is off by default in gameplay and no profile is serialized.

In a test or diagnostic tool, wrap the synchronous simulation on the thread doing the work.

```csharp
var profile = new SimulationProfile();
var result = profile.Measure(() => new TurnSnapshot(city, library).Calculate(evolve: true));
Console.WriteLine(profile);
```

Use a new instance for each calculation. The active profiler is thread-local and cleared in a finally block. Keep asynchronous waits outside the measurement. On exceptions the active stages close and the report remains available with `Completed == false`. Completion and economic convergence are independent.

Each row accumulates across calls. Total time and bytes include nested work. Self time and bytes exclude nested work, so use the self columns for ranking and summation. The root total equals the sum of all self values before display rounding. Bytes come from the synchronous calculation thread's managed allocation counter. This excludes file-backed storage, native allocations and other threads. A cancelled row includes work up to cancellation. Operation counts refer to recorded operations, including repeated attempts. They do not measure unique workers, customers or vehicles.

## Where to make changes

1. [TurnSnapshot](../../../src/Model/BlockStock.cs) captures editor inputs. [SimulationGrid](../../../src/Model/SimulationGrid.cs) supplies the regular or adaptive site order, economic stocks, road graph, parking, floor and population inputs.
2. [TurnPipeline](../../../src/Model/TurnPipeline.cs) runs the shared transport and markets calculation, census, development proposal and reporting. The existing per-placement validation still guards publication.
3. [EmploymentFeedback](../../../src/Model/EmploymentFeedback.cs) selects the [feedback method](../../../src/Model/FeedbackMethod.cs), builds the network key, prepares routes, checks departures, assigns parking and starts a fresh workspace. Each update prices the previous assignment, checks convergence, updates expected costs, routes work, evaluates the market and audits the result. Keep the final independent review and 5,400 s daily eligibility rule intact.
4. [WorkAccess.Evaluate](../../../src/Model/WorkAccess.cs) delegates joint hiring and road clearing to [LabourMarket](../../../src/Model/LabourMarket.cs), then runs trade and catchment measurement. [Market.Open](../../../src/Model/Market.cs) initializes the economic offers. Compatibility constructors for standalone test fixtures live in [the test assembly](../../../tests/StandalonePlanning.cs).
5. [TurnWorkspace](../../../src/Model/TurnWorkspace.cs) belongs to one solve after worker departures and parking. Worker counts, available workers, positions by qualification, sector slots, premiums and parking-adjusted capacities remain fixed within that solve. Changing travel costs, wage acceptance, payroll, grants and returned assignments remain independent. Qualification matrices are cleared between matches. Proposal buffers grow as needed and only their logical extents are read. The final census reuses the economic monitor's rent bid storage after clearing old bids. A graph cache hit never reuses prior economic stocks.

For a new expensive stage, use `using var phase = SimulationProfile.Stage("name");` and `phase.Next("next name");` at a sequential boundary. Nested scopes account for child work. Use `SimulationProfile.Count("name", amount);` for a batch of operations. Keep names constant and avoid timing each candidate or road individually. [GP-158](../../../docs/traffic/validation/scenarios.json) covers profiling parity, cancellation, route reuse after an edit and accounting across stages.

## Grid, capacity and comparison boundaries

### Simulation sites

A solver index refers to a site. Every site has one gate, one economic stock and one parcel. The regular grid preserves placement order, including for rectangular designs. The adaptive grid records original indices in `SimulationArea.Members`. Each dense quarter links to the same parent and receives one quarter of its extensive quantities. Pooled sites retain the occupied footprint and use the original street graph. [AdaptiveGrid](../../../src/Model/AdaptiveGrid.cs) owns the quadtree rules, access estimates and member-level check before forced departures. [SimulationGrid](../../../src/Model/SimulationGrid.cs) projects economic quantities.

Hiring, the economic monitor, household estimates, residential values and development use site stocks directly. The template ID of the first member has no meaning for a pooled site. The game uses `CalculateTurn` for preview and commit. See [quadtree turns](quadtree-turns.md) for the placement, stock and archive rules. The original unbound diagnostic remains read-only.

### Accessibility

[TurnAccessibility](../../../src/Model/TurnAccessibility.cs) compiles the live free-flow exclusions once per solve after departure screening and parking, even on a route-cache hit. An unreachable leg rules out the pair for both purposes. A minimum daily commute above the inclusive 5,400 s budget rules it out for new work only. Unknown or uncertain bounds stay candidates for dynamic evaluation. No per-leg cutoff applies. The highest worker qualification at each origin bounds the tiers that can accept offers. Economic slots already encode minimum job qualifications.

Each purpose uses up to one bit per destination per origin. Fully reachable rows need no bit storage. These are exclusions, so passing the filter grants nothing. Current directional costs, willingness to work, staffing and capacity are checked again. The full catchment sweep still records over-budget, unknown and unreachable opportunities. The candidate tables never supply evidence for forced exits or alter prior history.

### Work capacity

[CorridorBudget](../../../src/Model/CorridorBudget.cs) owns the directed service windows, remaining service and road grant reports. It accepts quantities in workers. Its two directional route tables convert to vehicles with the same attendance and mode assumptions. The route split stays fixed throughout clearing.

1. `Prepare` resets the round, takes accepted bids grouped by home and workplace site, prices both legs and reloads the amounts that fit. Only a constrained first pass enables refill.
2. [LabourMarket](../../../src/Model/LabourMarket.cs) runs a provisional paid assignment and, only if constrained, one further matching pass with a fresh payroll. [FractionalHiring](../../../src/Model/FractionalHiring.cs) retains the secured share and proposes new matches against openings. `Refill` takes slot rows, a slot-to-site lookup and a release callback. It prices the full batch before compacting those rows in place. The labour market returns each cut to pay, worker and vacancy balances. A rejected worker with another feasible, willing opening counts as unresolved. Each constrained tier gets at most one retry.
3. [WorkAccess](../../../src/Model/WorkAccess.cs) uses the cleared payroll for shopping. The independently reloaded demand passes through `Verify`. The joint spillback estimate and shopping admission remain separate. These are estimated costs and planning capacities.

### Intermediate housing and final census

[HouseholdBasis](../../../src/Model/HouseholdEstimates.cs) freezes the post-departure age profile and baseline household mix across observations. Each [economic observation](../../../src/Model/EconomicStability.cs) recalculates income, rent-dependent sharing, budgets, occupancy and residential value against the new assignment. [RentMarket](../../../src/Model/RentMarket.cs) shares the marginal pricing and adjustment formula. The monitor only asks for quotes to value occupied dwellings. Its bid lists are cleared before reuse.

The [final census](../../../src/Model/Households.cs) independently rebuilds the household basis after the final review. Only this stage calculates the full affordability fit at those quotes, solo affordability, independent housing demand and relocation offers. It supplies the closing reports and development proposal. The paired checks in [GP-160](../../../tests/MarketStageTests.cs) compare occupied rent against the final census before development across two commits.

### Method selection

[FeedbackMethod](../../../src/Model/FeedbackMethod.cs) selects the active developing turn once per solve. Fractional hiring with spillback, adaptive routes and shopping feedback uses one corridor allocator. [ComparisonFeedback](../../../src/Model/Comparisons/ComparisonFeedback.cs) holds the alternate setup, weighting, shadow prices and reopening policy. [ComparisonReservations](../../../src/Model/Comparisons/ComparisonReservations.cs) implements reserved and queued allocation. [ComparisonGrowth](../../../src/Model/Comparisons/ComparisonGrowth.cs) holds the earlier delay-only control. Shared routing, accounting, review and reporting stay in the common pipeline. Keep recorded method flags and warm-start keys intact.

[GP-159](../../../tests/SimulationBoundaryTests.cs) tests site alignment, method selection and independent two-leg refill. It inspects comparison dispatch without running historical forecasts. GP-157 and GP-158 continue to cover stock conservation, commit restrictions, cancellation and reuse.

## LA 2019 regression evidence

The first two commands above were run before and after the change. These use the same current developing model, a cold start, 144 bins of 600 seconds and up to 30 feedback updates. Both runs use the demography pause. The input differs from the earlier [adaptive grid benchmark](adaptive.md). Compare only within the pairs here.

One instrumented Release process per cell on .NET 8.0.34 x64. The timer includes snapshot construction through development. It excludes compilation, loading the scratch copy, fingerprinting, the UI and publication. Cumulative managed MB includes fingerprinting and repeated allocations. Peak working set also includes loading. Timings are observations on a shared machine, with no control over clock speed or other load.

| Crop | Before seconds | After seconds | Before managed MB | After managed MB | Before peak MB | After peak MB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Suburban, 140 placements, opening audit | 8.54 | 4.75 | 742.1 | 578.7 | 423.6 | 366.9 |
| Dense, 298 adaptive areas | 112.12 | 148.47 | 8,259.5 | 7,973.7 | 844.0 | 676.3 |

The suburban case settled after eight updates. Each run recorded 130 passes, 1,075,690 offers, 30,563.12 unmet visits and 7.36e-11 queued and outstanding. The opening audit independently enumerated all 16,129 offers of the first tier both before and after the parking price adjustment. Free-flow table hashes matched at all four checks.

The dense case ran 30 updates and remained unsettled. Each run recorded 1,161 passes, 62,457,950 offers, 113,505.67 unmet visits and 1.93e-9 queued and outstanding. Both crops had zero held stock, deferred demand and residual offers. The outcome hashes matched exactly within each pair. The dense slowdown is a possible regression. No full metropolitan timing or empirical validation was attempted for this refactor.

**Timing follow-up.** The same dense run with `--no-profile` took 160.96 s and allocated 7,973.6 MB cumulatively. A fresh copy of the pre-refactor benchmark from `a40efef` took 119.45 s and allocated 8,259.5 MB. Both repeated the exact dense result hash, pass count and offer count. The two refactored observations were slower than both baseline observations. Turning off profiling did not recover the difference. These single-process observations cannot establish the profiler overhead or isolate the cause. Treat the runtime change as unresolved. Check repeated, interleaved runs under controlled machine load before relying on a speed comparison.

The dense profile recorded five slot plans built, 305 reuses, 63 matching buffer reuses and 448 proposal buffer reuses. The biggest self times were 22.35 s to grant and reload road refills, 21.95 s for retaining contracts and 21.58 s to request refill capacity. Request and grant work traverses both travel directions. For future optimization, check the per-link margins, wage limits and trip order against identical inputs before drawing conclusions from speed.

### Reproduction identifiers

Revision `a40efef` and the refactored working tree. SHA256 digests are computed by the benchmark, including local source line endings for Model and Io.

| Input or output | SHA256 |
| --- | --- |
| City | `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664` |
| Library | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| Suburban input | `5AD1D3B03181B731405840BD07B8560E8A858B1964AA75B90B75ACF15AAE5366` |
| Dense input | `C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3` |
| Model and Io before | `26391be991671ff9c3c112aa55a7f48758091ca32f471683a239bc970c0cf52c` |
| Model and Io before, repeat from Git archive | `ea79515264c5c490a4eb398c6935a4d82381e2cc71ed5456da6f862350ebcd82` |
| Model and Io after | `c6b9f51ae19311fed337342c429f7f66700371585b9ef7c6a24b2271f7061cec` |
| Suburban outcome | `7FACD2A1B696C489EB251C78F3BB41C8543A2CC539ED8B135C4B2FBFAAD8F690` |
| Dense outcome | `B58A11E11A52C75966530CB9F9B08462DA934CABCC88BE2B9911B98E2D0DB852` |

Local evidence is under `tools/la-preview/out` in `refactor-before.log`, `refactor-final.log`, `refactor-adaptive-before.log`, `refactor-adaptive-final.log` `refactor-repeat.log`, `refactor-plain.log` and `refactor-tests.log`.

## Follow-up after priorities 4 to 6

Working tree based on `a40efef` including priorities 1 to 3. Model and Io SHA-256 was `3d45c237ae41df37bbd13949d5d79452b0ecc9f9e7981c456f61ec4a77541f11`. The two district commands above used the same inputs, Release configuration and timing boundaries, with one cold process per crop and profiling enabled. Both matched the recorded district input and outcome hashes above. Allocation passes, proposals, held, queued, outstanding, deferred and residual demand and unmet visits also matched.

| Crop | Seconds | Cumulative managed MB | Peak process MB | Feedback |
| --- | ---: | ---: | ---: | --- |
| Suburban regular grid | 5.60 | 578.1 | 348.7 | Settled at 8 updates |
| Dense adaptive grid | 149.03 | 7,972.5 | 639.9 | Unsettled at 30 updates |

These checks establish outcome parity for the two crops. The dense runtime concern remains open. There is no full LA timing, physical journey measurement or empirical validation in this comparison. Historical options were compiled and their selection checked without running historical forecasts. The selected Release suite passed 60 tests. Local logs are `refactor-grid-suburban.log`, `refactor-grid-dense.log` and `refactor-grid-tests.log` under `tools/la-preview/out`.

## Accessibility, labour and census follow-up

Working tree based on `a40efef` including the six earlier changes. Model and Io SHA-256 was `e4b871111fd2c3081ef51f9a134cdcf6fe6dadffd814b91710c25aba146f96c9`. The two commands at the top used the same district hashes, developing method with shopping feedback, 144 ten-minute service bins, Release runtime and timing boundaries as above. One profiled cold run per district. Outcome hashes, proposal and allocation pass counts, queued and outstanding demand, unmet visits, held stock, deferred demand and residual offers matched the prior rows exactly.

| District | Seconds | Cumulative managed MB | Peak process MB | Joint checks | Constrained | Feedback |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Suburban regular grid | 4.91 | 577.4 | 362.8 | 9 | 0 | Settled at 8 updates |
| Dense adaptive grid | 97.21 | 7,964.6 | 673.7 | 31 | 31 | Unsettled at 30 updates |

Each run built the bounds once, computed household composition twice (once for monitoring and once for the independent close) and ran one final census. The opening market explains the extra joint check. The dense district recorded 130 tier retries. Neither small district had an unreachable or over-budget free-flow pair. GP-160 separately checks those cases, including file-backed costs. The timings on this shared machine cannot establish a speedup or predict metropolitan runtime. No full LA forecast or empirical calibration was attempted.

The selected Release suite passed 72 tests. Local logs are `refactor-market-dense.log`, `refactor-market-suburban.log` and `refactor-market-tests.log` under `tools/la-preview/out`.
