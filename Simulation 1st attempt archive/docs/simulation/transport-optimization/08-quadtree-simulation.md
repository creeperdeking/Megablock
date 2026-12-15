# Simulating traffic at quadtree resolution

15 December 2026 · [GP-181](../../traffic/validation/scenarios.json) · Model 1.9.0 · local working tree based on `a40efef`

See the [8A–8C implementation plan](08-implementation-plan.md) for grid interaction, the migration from detailed pricing and the tests for each stage.

**Recommendation.** Let each transport area describe how traffic can cross it, which movements compete and where a queue can block another movement. Run the recurring supply calculation on those shared resources. Retain the detailed map for legal connectivity, edits, access and local fallback. The economic grid can keep its own resolution.

The [LA diagnostic](../../../tools/la-preview/benchmark/QuadtreeStudy.cs) measures how many individual roads this might leave. The reduced congestion calculation is still a proposal. Preview, Next turn and the live fractional employment, spillback, adaptive routing and shopping calculation are unchanged.

## What takes time

[Steps 3 and 6](07-combined-routing.md) reduced sampled routing time by 47.7%. After a search, each route still expands to original roads and turns. The [pressure calculation](../../../src/Model/SpillbackStudy.cs) repeatedly visits the resulting movements in four classes covering work and shopping in both directions. Cutting an outgoing grant can leave the next road short of traffic, which can trigger another cut downstream.

| First LA pressure calculation, one GP-180 replay | Seconds |
| --- | ---: |
| Load demand and verify corridor budgets | 104.27 |
| **Reconcile downstream grants with available supply** | **178.47** |
| Limit entry for available storage, including subsequent reconciliation | 0.72 |
| Other profile work including bin preparation and commit | 16.89 |
| Total | 300.36 |

Supply took 91% of the 196.09 s profile across 114 active ten-minute intervals. Even eliminating the entire supply pass leaves about 122 s for this first pressure calculation. A faster turn also needs cheaper demand aggregation, grants and route pricing. The opening market alone took 436.55 s in a separate run. Full-turn time remains unmeasured.

## How much detail would LA retain?

We rebuilt the 47,962-node graph and compared six partitions of its 122,490 directed links. All keep 7,266 protected links plus each other link crossing a leaf boundary. Protection uses the [existing compiler](../../../src/Model/DirectionalTransfers.cs) for strategic roads, wider boulevards and bridges on the undirected road skeleton. A future solve also needs directed access and closure checks.

We flagged a link if **any one** of its road, left-turn or through/right work delays reached the test threshold in either direction of the commute. We used the first raw prices before smoothing. Each directed link counts once. The thresholds probe sensitivity and have no effect on travel costs or eligibility.

At **60 seconds**, 870 links were flagged citywide. The last two columns count explicit links after retaining either the flagged internal links alone or every internal link in a leaf with an internal flag.

| Partition | Occupied leaves | Protected or crossing | Internal flags | Affected leaves | Keep flagged links | Keep affected leaves detailed |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 2 blocks wide | 4,597 | 35,726 | 362 | 114 | 36,088 | 38,934 |
| 4 blocks | 1,433 | 21,562 | 419 | 96 | 21,981 | 32,562 |
| 8 blocks | 475 | 14,374 | 452 | 77 | 14,826 | 47,492 |
| 16 blocks | 160 | 10,798 | 463 | 49 | 11,261 | 85,176 |
| [Step 4 routing partition](04-transport-areas.md) | 3,092 | 29,778 | 367 | 114 | 30,145 | 34,408 |
| **Split around internal flags** | **815** | **16,906** | **362** | **114** | **17,268** | **20,114** |

The last row starts sixteen blocks wide. Split a square into four while it contains an unprotected flagged internal link and the square is wider than two blocks. A flagged road that becomes a crossing stays explicit automatically. Other branches can remain coarse. In the last column we keep all streets of affected two-block leaves.

| Delay criterion | Flagged citywide | Refined leaves | Explicit links with affected leaves detailed | Share of original links |
| --- | ---: | ---: | ---: | ---: |
| Any positive delay | 109,205 | 4,454 | 118,558 | 96.8% |
| At least 30 s | 7,503 | 3,597 | 64,922 | 53.0% |
| At least 60 s | 870 | 815 | 20,114 | 16.4% |
| At least 120 s | 513 | 657 | 17,972 | 14.7% |

**The trigger matters.** In the step 4 partition, 5,749 internal links crossed the 30 s threshold. Only 424 had that much delay on the road itself. The other 5,325 qualified through a turn price alone. At 60 s, 354 of 367 qualified on the road itself. Preserve signal costs even where we can represent an ordinary wait without a separate road queue.

These are counts of retained original links, before adding any replacement movements, shared constraints or local checks. The snapshot contains neither per-bin movements nor shopping prices, queues, binding constraints or the identities of the 829 blocked roads. A cheap road can carry important traffic. A long signal wait can occur without a shortage of road space. We cannot infer safe removals, a speedup or a production threshold from these counts. The first detailed prices are also unavailable at a cold start.

## How a turn could work

1. **Compile from the editable network.** Keep directed entry and exit points, internal starts and ends, local-only journeys and legal alternatives. Record the free-flow cost and an ordered list of shared resources for each movement. Separate disconnected streets and one-way access. Rebuild invalidated areas and their ancestors after road, junction or access edits. A new bypass must be discoverable without previous traffic.
2. **Choose resolution by the work it saves.** Preserve strategic links, sole connections, conflicting turns, constrained merges and shared approaches. Split where an interior cannot represent their interaction. Give each constraint one owner, including at a coarse-to-fine boundary. A parent replaces its children only if its movement and constraint counts justify it. Use structural checks on cold starts. Prior prices can prioritise inspection. Keep a partition fixed during a comparison and restart from frozen inputs if a local check fails.
3. **Aggregate demand directly.** Work grants, shopping admission and congestion use the same resource identifiers and compatible capacity definitions. Sum route shares into the four movement classes. Preserve rejected and unmet demand separately. A transfer lookup references the resources it consumes. Giving every lookup its own queue would create 350,032 entries per peak in step 4 and duplicate shared capacity.
4. **Solve each 600 s interval.** Reconcile each class's outflow against its prior queue and admitted inflow. Apply joint service, signal and storage limits across classes. Propagate blocked receiving space to the appropriate upstream movement. Keep unresolved, queued, held and deferred quantities visible. Fall back to the detailed local subgraph if the location of storage or competing exits changes which traffic can proceed.
5. **Return costs to the economy.** Price direct and alternative paths from the same resources, including unused feasible opportunities. Charge each connector, turn and boundary once. Preserve signal coordination and the existing queue overlap rule. Update work and shopping expectations separately. Retain the inclusive 5,400 s combined daily rule, asymmetric legs, parking, the independent final review and settlement diagnostics.

For example, 500 work and 150 shopping requests reaching one empty approach in the same interval face a common 600-unit limit. At least 50 vehicle-equivalents must remain pending or be denied at the appropriate stage. Giving each exit its own 600-unit limit would admit all 650. Conversely, a full east exit should hold up a northbound movement only where they actually share constrained space. A single queue for the square loses that distinction.

## First implementation experiment

**Replay one district with fixed demand and routes before changing feedback.** Instrument the current estimator to count active movements, supply revisits, grant reductions, binding service, blocked entries and spillback dependencies by leaf and interval. Compare the step 4 partition, a fixed four-block cut and selective refinement on identical inputs. Count replacement resources and cross-area dependencies too. This tests whether the expensive revisits actually disappear into compressible interiors.

Start with simple through corridors. Where several movements use the same directed sequence of retained resources, aggregate their quantities by class while retaining their separate time and access records. Keep splits, merges and access points explicit until local audits show they can be summarised. Check reconstructed internal loads against the detailed bounds. Recompute from the original frozen demand whenever bounds fail. Include compilation, fallback and audit time in every comparison.

| Controlled test | Required observation |
| --- | --- |
| Shared exit, opposing directions, local-only shopping | No duplicate service or storage, lost requests, cross-direction borrowing or missing local load |
| Closed connection, then a new bridge | Zero invented reachability, reopening restores legal opportunities even without previous traffic |
| Blocked exit with shared and independent approaches | Blocking reaches the shared approach and leaves the independent one usable |
| Congested corridor, then a bypass | Compare changes in door-to-door costs, employment within budget, unmet shopping and neighbourhoods adversely affected |

Keep the fixed-demand comparison separate from subsequent live district previews. Report cost distributions, classifications around 90 minutes, affected residents and jobs, unassigned opportunities, settlement and the independent final review. Different legal routes are acceptable. Review any reversal in the effect of a player decision. Set quantitative review ranges before testing an approximate solver. No gameplay change follows from this structural study.

## Reproduce

Use the [GP-180 opening and price commands and input hashes](07-combined-routing.md#reproduce) to prepare the local checkpoint. Recreate it after any model, setting or input change. The reader checks the city, library, format and gate count. Compare the model and price digests separately because the file contains no topology or model hash.

```powershell
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~QuadtreeStudyTests|FullyQualifiedName~TransferAreaTests|FullyQualifiedName~TrafficRegistryTests"
python tools/la-preview/benchmark/run.py --preview --la-routing-areas data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
```

One final structural pass, .NET 8.0.34 X64 Release, one solver thread. The benchmark stops before travel matrices or hiring. It used the 10,666 opening roots for the step 4 selection estimate and reproduced both its leaf and explicit road counts. Cumulative managed allocation for the profiled setup and diagnostic was 391.5 MB. No solver timing comparison was run here. The [fixture](../../../tests/QuadtreeStudyTests.cs) checks return turns, threshold equality, protected roads, boundary changes, local fallback and invalid prices.

| SHA-256 | Digest |
| --- | --- |
| Model and IO | `c2812be44daa45b46b7ddc67101a569710a30d5a877f32b3d583212598ceb1e7` |
| Benchmark DLL | `53D399E1932D7A9887F384C2B4CBE99388DDCE05CC10DE130B0376D5EC2C0E59` |
| GP-180 work prices | `B06925509A6789506A12637A01B40C61DC65E93EF525A8741BD32EB828443261` |
