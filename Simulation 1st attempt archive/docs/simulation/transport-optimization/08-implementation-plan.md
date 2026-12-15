# Implementation plan for quadtree transport

15 December 2026 · Steps 8A–8C · Proposal based on the working tree at `a40efef`

**Goal.** Complete a full Los Angeles 2019 Next turn in under ten minutes while preserving the consequences of player decisions. Keep **Fractional + spillback + adaptive routes** on the live developing turn with shopping feedback. The simulation estimates costs and traffic pressure. It does not load physical journeys.

**Recommendation.** Share the map, the road graph and the rules for locating a square. Let the economy and transport choose their own leaves. Start by measuring where the detailed solver repeats work. Introduce the reduced calculation behind a benchmark switch, then move one consumer at a time onto it. Keep detailed pricing available throughout.

| Step | Question | Deliverable | Decision |
| --- | --- | --- | --- |
| [8A](#8a-identify-what-can-be-aggregated) | Which repeated calculations can an area absorb? | A workload profile and a proposed partition over the same detailed traffic | Choose a first type of corridor to reduce or keep the detailed network |
| [8B](#8b-build-a-reduced-congestion-solver) | Can fewer resources reproduce the important constraints? | Paired detailed and reduced prices on identical movements | Proceed to feedback only if the comparison is correct and faster |
| [8C](#8c-integrate-the-reduced-network-into-next-turn) | Do player decisions still have credible effects? | Paired developing turns, intervention results and full costs | Decide explicitly whether to adopt the implementation |

The [GP-181 study](08-quadtree-simulation.md) established the size of candidate partitions. [Step 8A measurements](08a-workload.md) cover the LA opening and full district previews. [8B.1](08b1-early-reconciliation.md) tests the forward supply solver on that same network. [8B.2](08b2-boulevard-sections.md) compares short boulevard sections on frozen movements. Feedback on a reduced network remains open.

## Why start with supply

In the [GP-180 LA replay](07-combined-routing.md), one pressure calculation took 300.36 s. Loading and verifying demand took 104.27 s. Within the remaining 196.09 s, reconciling downstream grants with available supply took 178.47 s. The separate storage pass took 0.72 s. Storage can still determine which exit blocks, even when checking it is cheap.

Splitting around internal delays of at least 60 s left 20,114 of 122,490 directed links explicit. At 30 s that rose to 64,922. Most additional flags came from turns. Neither count includes replacement resources or tells us where the solver spends its time. **Use delay as a clue. Select areas using observed work, shared constraints and legal access.** The opening market itself took 436.55 s in a separate run. A faster supply pass alone cannot establish the ten-minute goal.

## How the grids should interact

### What exists today

[CalculateTurn](../../../src/Model/AdaptiveTurn.cs) builds a [SimulationGrid](../../../src/Model/SimulationGrid.cs) through [AdaptiveGrid](../../../src/Model/AdaptiveGrid.cs). [TurnPipeline](../../../src/Model/TurnPipeline.cs) runs transport and markets on that grid, then projects census and development. Keep that order and the existing site indices.

| Representation | Owns | How it changes |
| --- | --- | --- |
| Editable placements and detailed streets | Block identities, original stocks, street geometry, directed roads, junctions and legal access | Player edits and committed development |
| Economic grid | Simulation sites, membership, workers, jobs, shops, housing and parking | Current rules consider activity, local access and compatible stocks. Aligned squares range from half a block to four blocks. Rectangular and off-grid placements stay separate. |
| Transport grid | Which movements share service or storage, which road sections stay explicit, and where delay is estimated | Begin with the existing two-, four-, eight- and sixteen-block squares. Preserve individual streets wherever even the smallest square is too coarse. |

The economic grid already affects the graph. Subdividing a dense block adds internal streets. A merged neighbourhood uses a real member's access nodes and an allowance for local travel. `AdaptiveGrid.CheckExit` retains detailed member access for potential worker departures. Preserve all three behaviours while changing transport resolution.

[TransferAreas](../../../src/Model/TransferAreas.cs) currently selects an optional routing partition when [WorkNetwork.Begin](../../../src/Model/WorkNetwork.cs) first constructs detours. [DirectionalTransfers](../../../src/Model/DirectionalTransfers.cs) finds legal local paths and expands them onto detailed roads. Its selection criterion estimates search and matrix costs. Congestion needs its own criterion and must be ready **before the first pressure calculation**, earlier than the first detour search.

### One spatial hierarchy with two independent choices of detail

Use the same cell coordinates, aligned square keys `(side, x, y)`, floor division for negative coordinates, and parent and child operations. Initially derive transport keys from graph nodes after the economic grid has built the streets. Leave economic grouping untouched. Once tests confirm that every existing membership and access node survives, share the coordinate helpers. A single materialised tree can wait until profiling shows a benefit.

```text
Editable blocks and road plan
         |
         v
AdaptiveGrid builds detailed roads and economic gates
         |
         +----> Economic sites ----> Work and shopping choices
         |                                  |
         |                           Routes and shares
         |                                  v
         +----> Directed graph ----> Shared transport resources
                    |                       |
             Legal path checks       Service and storage
                                            |
                              Directional costs and grants
                                            |
                                  Back to economic sites
```

**Join through real access nodes.** For each economic site, map every existing gate access node to its transport leaf and legal directed entrances and exits. Keep the reverse mapping for pricing and invalidation. Several sites can share a leaf, and a site's gate can touch several leaves. A shared square never grants a connection across a barrier. Keep the existing representative gate for a merged site. Adding all members as freely interchangeable entrances would create shortcuts.

For example, three homes can reach the same eastbound bridge through two different approaches. Calculate the shared bridge pressure once. Each home's cost still includes its own access, approach, turns, bridge crossing, onward route and applicable parking. Price the return independently. A trip between two different sites in the same leaf still uses local resources. Preserve the existing same-site travel rule separately.

### What the compiler should produce

| Proposed data | Contents and lifetime |
| --- | --- |
| Site access map | Economic site and gate → actual access nodes → transport leaves. Rebuild whenever the graph or ordered gates change. |
| Movement catalogue | Legal entry-to-exit, origin-to-exit, entry-to-destination and local-only paths. Store base times, alternative paths and ordered references to constraints. Retain the original road and turn references for audits. |
| Shared resources | Each retained directed road, service limit, signal conflict or storage constraint has one owner. A boundary crossing is charged once even when its neighbours have different sizes. Record which movements use each resource. |
| Round and interval state | Rebuild demand from current assignments and route shares. Keep work outward, work return, shopping outward and shopping return separate. Reset queues to the same starting state for each independent pricing pass. |

A parent replaces its children for a given calculation. Never grant capacity at both levels. The step 4 partition had 350,032 transfer entries per peak. Giving every entry a queue would duplicate shared service and could increase the workload. Keep path lookups separate from the smaller set of resources that actually constrain them.

## 8A Identify what can be aggregated

**Hypothesis.** A substantial share of repeated supply work occurs along local paths where the same reduction propagates through several streets. If most work is concentrated at irreducible merges, cycles or protected crossings, prioritise those specific solver operations instead.

1. **Capture a reproducible round.** Start with the dense district, repeat on the suburban district, then use the LA opening. Extend the [GP-180 replay](../../../tools/la-preview/benchmark/CombinedStudy.cs). Immediately after `AccessRoutes.Aggregate` and `WorkNetwork.Verify` in [CongestionEstimate.Price](../../../src/Model/CongestionEstimate.cs), freeze the exact `Demand` arrays, directed arcs, offsets, unmet visits, graph and gate order, settings and signal policy. Retain assignments, paths and shares for journey cost checks. The saved GP-180 work prices alone cannot answer this question.
2. **Count the work.** Extend the benchmark partial hooks in [SpillbackStudy](../../../src/Model/SpillbackStudy.cs), following [TurnProfile](../../../tests/TurnProfile.cs). Use indexed counters and sparse records for dependencies. Avoid logging every sweep. Confirm that enabling counters leaves all prices, grants, balances and stopping decisions unchanged. Time an uninstrumented control separately.
3. **Trace propagation.** Attribute each actual grant reduction to its source, affected neighbour, class, bin and reason. Track scheduling separately because multiple changes can schedule a road once. Distinguish the first local restriction from roads revisited downstream or upstream. A repeated visit tells us where the solver spends effort. Test a widening separately to see whether it would help.
4. **Compare partitions on the same trace.** Include detailed roads, fixed four-block squares, the step 4 selection and selective splits from sixteen to two blocks. Compare internal and cross-boundary work, replacement movements, shared resources and memory. Report roads with high delay but little repeated work and the reverse. Use later district rounds as a separate check against fitting the opening alone.

| Observation point | Counters and interpretation |
| --- | --- |
| `Step`, `Signals` | Active movements, requested and granted quantities, shared users, service reductions and signal waits by class |
| `Solve`, `LimitSupply`, `CutSupply` | First visits, revisits, classes checked, grant changes, reductions forwarded downstream and work in late sweeps |
| `LimitStorage` | Available space, binding intervals, blocked entry and reductions propagated upstream |
| `FinishSupply`, `FinishStorage`, `RecheckPaths` | Path searches, links scanned, cycles, residuals and corrections outside normal sweeps |
| Bin commit | Queued, held, deferred and unfinished quantities, rounding and per-class balance. Keep counts of local grant cuts separate from unique trip demand. |

**Decision for 8B.** Produce a ranked list of candidate interiors and a map of the constraints that must survive. Start with through paths whose intermediate roads have no independent access, branching, conflicting service or binding storage. Estimate the work left after inserting replacement movements. Reject a merge if it loses a legal access distinction, duplicates a shared resource or increases estimated work. Document the reasons for rejected merges. Replay a held-out district before choosing a rule for LA.

## 8B Build a reduced congestion solver

The [8A result](08a-workload.md#what-to-build-next) led to two separate experiments. [8B.1](08b1-early-reconciliation.md) measures earlier path reconciliation on the detailed graph, with the original 384-sweep control and all hard checks. [8B.2](08b2-boulevard-sections.md) compares simple boulevard sections on the four-block partition, with 128 sweeps and local resets on both sides to isolate the effect of contraction.

**Hypothesis.** Replacing suitable local paths with fewer supply dependencies will reduce the cost of a complete pricing pass while preserving the availability and cost of important journeys.

### Build in three increments

1. **Identity case.** Add a benchmark entry beside `CongestionEstimate.PriceFrozen`. Feed both calculations the immutable 8A input with spillback explicitly enabled and coordinated signals. Give each run fresh mutable state. First represent every detailed road and turn individually, preserving iteration order. Require identical results before contracting anything. Reuse the current service, signal, ledger and storage rules.
2. **Reduce simple corridors.** Compile only the first class of paths accepted in 8A. Combine requests by class when they traverse the same ordered resources with compatible entry, exit and timing. Derive local starts and ends from the original directed movements. Preserve actual turns and route shares. Never reconstruct turns by multiplying marginal flows. Keep every significant merge, diverge, sole connection, strategic road, phase conflict and storage interaction explicit until separately validated.
3. **Run and audit.** Solve on the reduced movements. Return directional work and shopping prices through an adapter to the current detailed gate order. Reconstruct detailed loads for checks, including where a collapsed path would exceed local service or storage. Preserve free-flow time, slower running, signal coordination and the existing credit for overlapping queue and signal waits. Charge each cost once. If a valid price cannot be recovered, use detailed pricing for that region.

Freezing demand means identical route choices, assignments, admitted shopping, departure profiles and starting conditions. Keep the 144 intervals of 600 seconds. Do not rerun hiring, redistribute unmet visits, suppress long commutes or let either implementation choose its own detours during this comparison.

### Constraints and fallback

For each interval and class, outgoing grants cannot exceed the opening queue plus accepted inflow. Across all four classes, enforce each shared service limit and bound the combined ending queue by the available storage. Preserve simultaneous discharge and entry. Run forward supply reconciliation before restricting entry for storage. A change to a boundary grant must reach both neighbouring areas.

A shared approach with room for 600 vehicle-equivalents receiving 500 work and 150 shopping requests can serve at most 600 that interval. Account for the remaining 50 at the stage that withheld them. A blocked east exit may impede a northbound movement where they share space. It cannot consume the storage of a separate parallel street. Summing all storage inside a square would hide that distinction.

Keep the partition fixed during a pass. If a constraint fails, identify the affected dependencies, restore detail and restart the entire pricing pass from its frozen inputs. For the prototype, allow one refined retry, then fall back to the detailed calculation of the same method. Record every fallback and charge its time. Discard incomplete results on cancellation. A run that falls back everywhere demonstrates correctness of recovery only.

### Comparison and decision

Extend the [scenario registry](../../traffic/validation/scenarios.json) before running each comparison. Build on [supply cycles](../../../tests/SupplyChecks.cs), [shared exits and bridge edits](../../../tests/DirectionalTransferTests.cs) and [mixed sizes](../../../tests/TransferAreaTests.cs). Add a local-only journey, two isolated streets in one square, a shared approach versus independent exits, a coarse-to-fine crossing and a bottleneck that first binds late in the day.

- **Hard checks.** Preserve legal connectivity, closures, free-flow minima, nonnegative stocks and the existing accounting tolerances. The current storage profile checks service and storage excess against `1e-7` and per-class balance against `1e-5`. Retain the solver's tighter internal checks. Report all unmet, held, queued, deferred, residual and rounding quantities.
- **Costs and access.** Compare outbound, return and daily errors weighted by workers or visits, plus unassigned opportunities by home and employer. Report median, 95th percentile, worst affected areas, coverage and every classification change near 5,400 s. Distinguish zero observed demand from an unknown price. No change in free-flow eligibility is acceptable.
- **Performance.** Measure compilation, projection, solve, expansion, audit, fallback, allocations and peak memory separately. Report both the solver alone and the complete pressure calculation. Include the same detailed aggregation cost on both sides until 8C replaces it.

**Proposed review target.** First require exact analytical fixtures and a matching identity pass. For the first corridor prototype, aim for at least 20% lower median complete pricing time in both districts with no unexplained eligibility changes. This is a proposed engineering target. If a broader approximation becomes necessary, agree on the allowed cost and accessibility differences before testing it. Retain the detailed implementation if gains disappear after reconstruction or fallback.

## 8C Integrate the reduced network into Next turn

**Hypothesis.** Reusing the same transport resources for route loading, road grants and pricing will reduce repeated work across feedback rounds while preserving the direction and approximate size of player-visible changes.

### Migration order

| Increment | Change | Check before continuing |
| --- | --- | --- |
| 1. Observe a live turn | Build the transport partition after `SimulationGrid.Adaptive` has established the graph and gates. Run 8B alongside detailed pricing. Only detailed results drive [EmploymentFeedback](../../../src/Model/EmploymentFeedback.cs). | Compare each round on identical inputs, including the final assignment. No diagnostic state enters a save. |
| 2. Feed back reduced prices | In an isolated developing preview, return reduced prices through the gate adapter. Keep detailed routing, road grants, shopping admission and free-flow screening initially. | Separate immediate pricing errors from changes caused by later hiring, shopping or route choices. |
| 3. Load routes directly | Teach [AccessRoutes.Aggregate](../../../src/Model/AccessRoutes.cs) and `WorkNetwork.Load` to accumulate route shares onto ordered transport resources. Retain a detailed audit path. | Compare work and shopping by class and boundary on frozen routes. Confirm the full road expansion has actually left the repeated calculation. |
| 4. Move grants and route pricing | Map [CorridorBudget](../../../src/Model/CorridorBudget.cs), [ShoppingRoads.Admit](../../../src/Model/ShoppingRoads.cs) and directional route pricing onto the shared resource catalogue, one consumer at a time. | Preserve work service windows, shop admission and the pressure estimator as distinct calculations. Count only admitted road visits in pressure. Check denied visits and unfilled jobs explicitly. |
| 5. Exercise the full turn | Run the standard [turn pipeline](../../../src/Model/TurnPipeline.cs) with independent final review, census, housing and development on isolated copies. | Verify preview, commit, rewind and reload before any decision to enable the option in normal play. |

Keep the ordinary cold opening. Observe unsmoothed prices on the previous assignment's actual route shares before adjusting retained hires. Update work and shopping expectations separately. Preserve the existing detour choice, feedback limit, convergence monitor and [final commute review](../../../src/Model/CommuteOutcomes.cs). For validation, also reprice each candidate's final assignment once on detailed roads. Report this audit separately from normal turn time.

Keep every feasible unassigned opportunity available for repricing. Preserve asymmetric door-to-door costs, parking and the inclusive **5,400 s daily** employment limit. Report the share strictly below 90 minutes separately. Shopping remains unrestricted by that limit. Only the detailed member check can establish a forced departure. A coarse estimate, missing price or unsettled allocation cannot justify one.

### Edits and subsequent turns

- Start by rebuilding the partition per solve. Use structural checks for a cold city. A previous profile may guide refinement where its network and access identities still match. A previous turn's zero flow cannot close a path.
- Keep the transport partition stable across feedback rounds. When demand exposes an unsafe collapse, restore detail and replay from a consistent checkpoint. If previously used prices or route choices become invalid, restart the turn comparison from its opening snapshot.
- Rebuild affected crossings, ancestors, neighbouring interfaces and dependent routes after edits. New links can improve paths that never used the edited area. Start with full invalidation for topology changes. Optimise incremental invalidation only after it matches a clean rebuild.
- Keep economic history keyed to `SimulationGrid.AreaId`. Version reduced expectations separately in `EmploymentFeedback.NetworkKey` with the representation, ordered gates and partition identity. Recompute demand-dependent checks even when the network key matches. Never reuse incompatible prices or publish benchmark checkpoints as turn history.

### Decide on gameplay evidence

For each intervention, run an unchanged city and its edited copy under both implementations. Compare **the change caused by the edit** as well as the two absolute outcomes. Keep the city, economic grid rules, settings, starting expectations policy and round budget matched. Allow legal route differences. Investigate when they materially affect residents.

| Intervention | Expected observation |
| --- | --- |
| Reconnect a closed bridge | Previously isolated compatible jobs enter the catchment if the round trip is affordable. No access through the closed bridge. |
| Add a bypass around a congested approach | The useful alternative attracts traffic and improves access for the intended neighbourhood. Report any losses elsewhere. |
| Widen a road upstream of an unchanged bottleneck | The remaining bottleneck still limits service. Extra upstream capacity cannot create downstream capacity. |
| Move compatible jobs or staffed shops closer | Compare travel time, hiring, served visits and unmet demand for the affected residents, including local-only trips. |
| Edit a road or add a dense block near a leaf boundary | Rebuilt access, prices and economic membership agree with a clean rebuild of the edited city. |

Report employment, unmatched and unresolved workers, vacancies, wage and qualification effects, daily commute distribution, eligible jobs by area, shopping served and denied, queues, convergence rounds and unsettled status. Include housing and development outcomes where affected. Compare the same round as well as the final result when stopping times differ.

For citywide comparisons, start with the [step 4 district review ranges](04-transport-areas.md) of 0.1% for employment and served visits and one second for mean daily commute. Review neighbourhood losses and intervention reversals independently. Agree on local review ranges before running approximate comparisons. A citywide average cannot establish that an isolated neighbourhood still works.

### Measurement and release decision

Run deterministic single-threaded Release comparisons. Record revision, input and model hashes, settings, bins, partition counts, repeats and timing boundaries. Alternate the order of paired runs and aim for three measured district pairs after warm-up. Measure the cold LA opening and a subsequent turn separately. Include grid construction, compilation, every feedback round, final review, development and reporting. Show input loading, staging and any extra diagnostic replay separately. Label interrupted runs as partial.

**Adopt only after an explicit review.** Require the hard checks, credible intervention results, honest convergence reporting and a measured end-to-end benefit. The metropolitan goal remains a complete LA Next turn under ten minutes. Until measured, record it as open. Keep the current detailed default and preserve recorded historical methods.

## First work item · completed in [8A](08a-workload.md)

Add a benchmark-only 8A observer to the dense district's first live pricing pass. Produce a per-road table of visits, productive cuts, downstream rescheduling, storage blocking and shared users. Roll it up over the three candidate partitions. Check the observer against the uninstrumented result and repeat on the suburban district. Use that comparison to name the first corridor and the first counterexample for 8B.
