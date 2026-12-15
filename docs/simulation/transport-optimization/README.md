# Metropolitan transport optimization blueprint

**15 December 2026 · Planning · Model 1.9.0**

[Interactive LA map · Compare 513, 459 and 140 markets with the ordinary 5,638 areas](09-la-markets.html)

**Goal** — Complete Next turn on the full Los Angeles 2019 save in under 10 minutes, while preserving the consequences of player decisions. Keep the live developing **Fractional + spillback + adaptive routes** method with shopping feedback. Read the [project policy](../../../AGENTS.md) before running experiments.

**Latest result** — [Finer markets](10-finer-markets.md) completed the LA calculation and in-memory commit with **513 markets in 552.24 s**. A 459-market turn took 500.00 s. Both used 30 updates, remained unsettled and are opt-in. The game retains its ordinary grid.

**Decision test** — [The pooled model misses the suburban bypass and reverses the dense jobs effect](12-decision-response.md). Test market entrances and ramp access on the settled suburban case before changing resolution again. [Explore the 8A workload map](08a-la-workload.html).

## Proposed architecture

The two proposals attack different costs. **Bounded searches** reduce how much of the city each search needs to explore. **Directional transfer matrices** reduce how much road detail the search needs to process inside each area it visits.

```text
                         Player-designed city
                                  │
               ┌──────────────────┴──────────────────┐
               ▼                                     ▼
       Economic quadtree                     Transport quadtree
       Homes and workers                     Local crossing times
       Jobs and shops                        Shared capacity and storage
       Internal access                       Legal entry and exit points
               │                                     │
               │                              Explicit road network
               │                              Highways and exits
               │                              Major corridors and crossings
               └──────────────────┬──────────────────┘
                                  ▼
                       Bounded accessibility
                    Sparse travel-time tables
                                  │
                                  ▼
                ┌────────── Feedback round ──────────┐
                │ Employment, wages and road grants  │
                │ Shopping and road admission        │
                │ Congestion and spillback           │
                │ Updated routes and access costs    │
                │ Convergence check                  │
                └─────────────────┬──────────────────┘
                                  ▼
                    Independent final travel check
                     Census, housing and development
                                  ▼
                             City update
```

The two quadtrees can have different resolutions. A sparsely populated area around a major interchange may need one economic area but several distinct transport connections. A dense residential neighbourhood may need four economic areas even when all four use the same pair of arterial roads. Each home and workplace must retain access to the correct side of the road network.

## What Los Angeles tells us today

The [LA 2019 profile](../../../tools/la-preview/benchmark/live-districts.md) covered 12,726 editable blocks, 5,638 economic areas, 47,962 road nodes and 122,490 directed links. The live wage auction grouped compatible bids into 1,500 districts. [AdaptiveGrid](../../../src/Model/AdaptiveGrid.cs) changes the access points used by the economic areas but retains the detailed road graph underneath them.

The opening took **8 min 30 s**. The last completed checkpoint came **34 min 42 s** into the turn, before the first feedback update finished. Full-turn time remains unmeasured.

| Measured stage | Time | What to investigate |
| --- | ---: | --- |
| Adaptive work routing | 17 min 42 s | Separate initial detour construction from recurring cost updates. Later rounds reuse the trees. |
| Congestion pricing and spillback | 4 min 57 s | Separate demand aggregation from interval-by-interval congestion calculations. |
| Shopping road capacity | 3 min 24 s | Loading the roads took 126 s and checking paths took 77 s. Choosing shops took just 6 s separately. |
| Labour market | 2 min 41 s | Count offers avoided when fewer workplaces need detailed evaluation. |
| Route observations | 2 min 01 s | Measure how many route trees and home–workplace pairs still need repricing. |
| Expectations and shopping costs | 1 min 32 s | Preserve shopping access when work searches become bounded. |
| Free-flow route compilation | 1 min 30 s | Count nodes and links searched per destination. |

Even eliminating the entire adaptive work routing stage would leave about **17 minutes** of measured work. This is why the plan also targets repeated road traversals and dense travel tables.

### How much could bounded searches save in LA?

| Opening work-access screen | Ordered area pairs |
| --- | ---: |
| All possible pairs, including same-area trips, 5,638² | 31,787,044 |
| Over 90 minutes at free flow | 14,133,558 |
| No legal round trip | 11,274 |
| Remaining after those two exclusions | **17,642,212** |

The screen excludes **44.5%** of the full table. A pass that currently does equal work for every pair could therefore process about **1.8× fewer pairs**. The [earlier employment study](../../../tools/la-preview/benchmark/labour-grid.md) counted 16,055,369 feasible active home–workplace pairs, including unassigned opportunities. That study also required active workers and jobs. Its count uses a narrower population than the all-area screen.

The time saving could be much smaller than 44.5%. Some hiring loops already skip those pairs. Several destinations share parts of the same route, and a route to a feasible job can pass through an area whose jobs are out of reach. Count actual road visits before claiming a routing speedup.

## Proposal 1 · Make the city smaller from each commuter's perspective

Imagine adding a distant suburb to a growing city. If even the fastest legal round trip from Santa Monica takes more than 90 minutes, its jobs need no detailed wage or commute evaluation for a Santa Monica worker. A new express connection could change that conclusion next turn.

### A. Apply the limit during routing

Today [TurnAccessibility](../../../src/Model/TurnAccessibility.cs) reads already-built travel tables and marks exclusions. The expensive work starts earlier in [AccessRoutes](../../../src/Model/AccessRoutes.cs) and [WorkTree.Detour](../../../src/Model/WorkTree.cs).

1. Establish conservative minimum times for outward and return travel. Include unavoidable access, egress, parking, waiting and transfer costs where applicable. When uncertain, use an underestimate and retain the candidate.
2. Reject a new work choice only if no legal round trip exists or the **sum** of those minima exceeds 5,400 seconds for every permitted option. Use free flow for this permanent screen. A congested trip can become feasible again after another feedback round.
3. Stop exploring a search branch only when the bound rules out **every** relevant destination beyond it. A reverse search serves many origins. Excluding one home–job pair does not justify stopping that search. Preserve paths needed for other purposes.
4. Rebuild affected bounds when roads, access rules or available modes change. Preserve the existing departure checks and final independent commute review.

### B. Store and process sparse accessibility tables

Store a row of potentially feasible destinations for each home and a reverse index for workplace catchments. Keep separate outward and return costs. Reuse the candidate lists across rounds while updating current costs, hiring eligibility and road grants.

Preserve the distinction between **unreachable**, **over budget**, **uncertain** and **not measured** in [work-access reports](../../../src/Model/WorkAccess.cs). Keep enough information to count excluded opportunities by home and by workplace. An unassigned but feasible job still contributes to accessibility. Zero assigned commuters says nothing about travel time.

Audit every consumer of [TravelTable](../../../src/Model/TravelTable.cs), including catchment reports and [route observations](../../../src/Model/WorkNetwork.cs). A sparse search saves little if subsequent stages still initialize, copy or traverse the full square matrix. Shopping has its own travel rules and must retain the routes it needs.

### C. Preserve asymmetric journeys

The rule is **90 minutes per working day, outward and return combined**, measured door to door. The two legs can use different roads and face different delays. Two independent 45-minute limits would wrongly reject the second and third examples.

| Outward | Return | Daily total | Work eligibility by time |
| ---: | ---: | ---: | --- |
| 45 min | 45 min | 90 min | Eligible |
| 30 min | 55 min | 85 min | Eligible |
| 60 min | 25 min | 85 min | Eligible |
| 30 min | 60 min | 90 min | Eligible |
| 30 min | 60 min 1 s | 90 min 1 s | Over budget |
| 50 min | 50 min | 100 min | Over budget |
| 20 min | No legal return | Unreachable | Ineligible |

For example, a proven minimum return of 25 minutes leaves **65 minutes** for the outward leg. If the return minimum is unknown, the search cannot assume 45 minutes. Keep eligibility at exactly 5,400 seconds distinct from reporting the share of workers strictly below 90 minutes.

### D. Explore adaptive commuting catchments

The **maximum catchment** contains every opportunity that survives the legal free-flow round-trip screen. The **initial catchment** orders exploration using an estimate of travel conditions. The **updated catchment** uses current directional prices. These sets can have holes. A fast highway can put a distant workplace within reach even if a nearby one across a barrier is inaccessible.

On a cold start, first measure uniform speed fractions of 40%, 50%, 60%, 70%, 80%, 90% and 100%. Hold access and parking times fixed. At uniform density on a featureless plane, halving speed would quarter the area covered. Measure the actual number of pairs, settled links and previously assigned workers retained before choosing an initialization rule. On a compatible warm start, the prior turn's directional delays are a better starting hypothesis to test. Rebuild invalid bounds after edits.

For example, a 55-minute free-flow day could look like 95 minutes initially and 70 minutes after pricing. Keep that pair available even if it receives no bids. Explore beyond the initial estimate, including distant highway destinations and unassigned opportunities. Vacancies, unmatched workers and changed links can set priorities. They cannot establish that the remaining opportunities are irrelevant.

Changing the order alone saves no search work if every opportunity still needs evaluation. For exact results, skip a group only with a proof that it cannot affect this calculation. Otherwise complete the search before clearing competing offers. Any experiment deferring candidates across rounds needs a separate comparison against the full solve, systematic coverage and an independent check for missed opportunities before declaring settlement. No speed fraction changes hiring, departure or shopping rules.

### When would routing approach linear scaling?

Let **N** be the number of economic areas and **K** the average number of candidate destinations per area. Pair processing can fall from O(N²) to O(NK). If a bounded search visits **L** road links on average, a priority-queue search per area on a bounded-degree road graph costs roughly O(NL log L).

Both can approach O(N) as a city expands geographically if K and L stay roughly constant. Denser districts, finer subdivision and faster highways can increase both. Measure K and L separately. LA's current screen still leaves about 3,129 candidate areas per origin on average.

## Proposal 2 · Compile local boulevard movements by direction

Compile the ordinary streets of each transport area into a **directional transfer matrix**. A route entering at the west boundary can look up how it might leave to the east, north or south. The player still edits the underlying streets. The compiler derives the matrix from those streets and refreshes it after edits.

```text
                              North
                                ↕
                      ┌─────────┴─────────┐
                      │         │         │
              West ↔──┤═════════╪═════════├──↔ East
                      │         │         │
                      │ Homes ──┤         │
                      └─────────┬─────────┘
                                ↕
                              South
```

### What a matrix entry means

Rows represent actual **entry points** and columns represent actual **exit points**. Compass directions are shorthand in this example. A 4×4 area with three roads crossing its northern boundary might require three separate northern connections. Combining them could invent a route across a railway or a river.

This hypothetical block has a strong east–west boulevard and a weaker north–south road. Each cell gives free-flow seconds and a movement's upper capacity in vehicles per hour when considered alone. Dashes indicate no legal movement in this example. The values illustrate the design and have no empirical calibration.

| Enter from ↓ / Exit toward → | North | East | South | West |
| --- | ---: | ---: | ---: | ---: |
| North | — | 80 s / 1,200 | 95 s / 1,200 | 85 s / 900 |
| East | 80 s / 1,200 | — | 85 s / 900 | 55 s / 3,600 |
| South | 95 s / 1,200 | 85 s / 900 | — | 80 s / 1,200 |
| West | 85 s / 900 | 55 s / 3,600 | 80 s / 1,200 | — |

Store each direction independently. One-way streets, turning restrictions, signal priorities and access ramps can make the reverse movement slower or impossible. Include internal origins and destinations so residents can leave, workers can arrive and local trips can remain inside the area. Charge each connector and boundary crossing once.

### The subtle part is shared capacity

Suppose the west approach can serve 3,600 vehicles per hour. In one interval, through traffic requests 3,000 veh/h and left turns request 900 veh/h. Each request fits its own cell, yet their combined 3,900 veh/h exceeds the approach capacity by 300 veh/h. Over ten minutes, at least **50 vehicle-equivalents** must wait or remain unserved under those assumptions.

For that approach, the matrix needs a shared constraint in addition to the individual movement limits.

```text
west → east + west → north + west → south ≤ 3,600 veh/h
west → north                              ≤   900 veh/h
```

The same principle applies to two approaches merging into one exit, conflicting signal phases, a bridge used by several routes and a road lying on the boundary of two areas. Give each physical constraint one owner. Work and shopping must draw on the same available capacity.

### What to compile and what to recompute

1. **Compile legal paths.** Identify real boundary crossings and internal access points. For each legal movement, record free-flow time, the underlying roads and turns it consumes, shared bottlenecks and storage. Preserve meaningful alternatives when congestion can change the best path.
2. **Update costs during feedback.** Combine demand on shared resources before estimating delay. An obstructed east exit can reduce west-to-east throughput and back up the shared approach. Keep that effect visible to adjacent areas. A fixed independent delay formula per cell would miss it.
3. **Keep strategic infrastructure explicit.** Retain highways, ramps, interchanges, major arterial corridors, bridges, tunnels and sole connections. Keep detailed roads around any bottleneck whose competing movements or spillback cannot be reproduced reliably by the matrix.
4. **Merge only where useful.** Check that the parent preserves legal connectivity, internal access and shared constraints. Count the resulting entry–exit combinations. A parent with many crossings can cost more to traverse than its children.
5. **Respond to edits.** Recompile changed areas, affected neighbours and parent summaries. Invalidate dependent routes and accessibility bounds, including routes that could use a newly opened shortcut. Keep enough detail to explain the bottleneck to the player.

### How much could this help LA?

The current graph averages **21.7 directed links per economic area**. A prototype that reduced 122,490 links to 25,000–45,000 comparable routing connections would have roughly **2.7–4.9× fewer connections**. That range is a design hypothesis. Matrix lookups, shared constraints, explicit corridors and extra boundary points all cost time.

If a particular stage traversed one quarter as many links and explored half as many destinations, it could do **8× less traversal work**. This requires independent reductions in the same stage. The LA pair counts do not establish that independence. Benchmark each change separately, then together, before extrapolating to a complete turn.

## Progress tracker

| Step | Work | Status |
| --- | --- | --- |
| 1A–1B | [Bound commuting searches and measure the LA speed screen](01-bounded-commuting.md) | Prototype and screen complete |
| 1C | [Test starting work speeds with full candidate coverage](01c-work-start.md) | Complete. Keep free-flow cold starts |
| 2 | [Store sparse accessibility and routing tables](02-sparse-accessibility.md) | Opt-in prototype complete |
| 3 | [Compile local directional transfer matrices](03-directional-transfers.md) | Opt-in prototype complete. Equal-time route changes are diagnostic |
| 4 | [Aggregate transport areas hierarchically](04-transport-areas.md) | Opt-in prototype complete. Below the 10% speed target |
| 5 | [Consider bounded shopping searches](05-shopping-reach.md) | Diagnostic complete. Keep shopping unrestricted |
| 6 | [Recompute only affected routes and costs between feedback rounds](06-route-updates.md) | Opt-in trials complete. Keep the general cache off and test the single pass at scale |
| 3 + 6 | [Combine fixed transfers and the single price and response pass](07-combined-routing.md) | Opt-in comparison complete on congested LA inputs and live districts |
| Quadtree simulation | [Represent congestion and capacity inside transport areas](08-quadtree-simulation.md) | LA partition diagnostic complete. Reduced solver proposed |
| 8A | [Identify what can be aggregated](08a-workload.md) | Measured on the LA opening and two complete district previews |
| 8B.1 | [Earlier forward supply reconciliation](08b1-early-reconciliation.md) | Measured on the detailed LA opening and two live district previews |
| 8B.2 | [Compile through boulevard sections](08b2-boulevard-sections.md) | Measured on identical opening demand and routes. Performance target missed |
| 8C | [Integrate the reduced network into Next turn](08-implementation-plan.md#8c-integrate-the-reduced-network-into-next-turn) | On hold for this prototype. Requires a faster candidate |
| 9 | [Coarse metropolitan markets on detailed roads](09-coarse-markets.md) | LA in-memory turn below ten minutes. Local traffic and economic distortions measured |
| 10 | [Finer markets for a ten-minute LA turn](10-finer-markets.md) | 8 × 8 roots with 4 × 4 busy districts. Both tested settings completed below ten minutes |
| 11 | [Compare 513 markets with 5,638 areas](11-resolution-comparison.md) | Matched opening prices and complete district turns. 7.85% of assigned workers change sides of the daily budget on opening repricing |
| 12 | [Compare the response to a bypass and a job relocation](12-decision-response.md) | Twelve district turns. The approximation misses material benefits and reverses some effects |

### How to validate the first prototype

Extend the [scenario registry](../../traffic/validation/scenarios.json). Run the current and bounded searches on identical inputs with the detailed road graph. Require zero changes in legal connectivity and commute eligibility. Compare the feasible destinations for every home, including jobs that received no bids.

| Test | Expected result |
| --- | --- |
| All asymmetric journeys in the table above | Both searches agree at 5,400 seconds and one second beyond it. |
| Attractive job across a barrier | No crossing hire while disconnected. Add a legal connection within budget and verify that the job enters the catchment. |
| A feasible route passes through an area with an over-budget workplace | The reachable job remains available after pruning. |
| Congestion pushes a feasible job above budget, then eases | The job remains a candidate for repricing and becomes eligible again. |
| A shop lies outside the work catchment | Work pruning leaves its shopping route and cost unchanged. |

Record links explored, pairs retained, memory and elapsed time. Separate initial detour construction from recurring route updates. Use the [benchmark](../../../tools/la-preview/benchmark/README.md) with a 600-second cutoff for LA. Label partial runs and compare matching checkpoints.

For each step, add a numbered Markdown note in this folder, starting with `01-bounded-commuting.md`. Link it from the table and record the hypothesis, revision, inputs, checks, measurements, decision and next action.
