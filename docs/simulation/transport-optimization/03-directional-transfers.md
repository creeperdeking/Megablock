# Step 3 · Local directional transfer matrices

15 December 2026 · [GP-176](../../traffic/validation/scenarios.json) · Model 1.9.0 · local working tree based on `a40efef`

## Hypothesis

A reverse work-route search can share the cost of crossing a neighbourhood with other destinations priced in the same direction. Test at least 20% lower search time including compilation and expansion on each district. Require the same connectivity and daily eligibility, at most 0.000001 seconds of price difference, and unchanged paths and city outcomes before adoption.

## What a transfer represents

[DirectionalTransfers](../../../src/Model/DirectionalTransfers.cs) divides the surface network into squares 512 cells wide, twice the standard block width. This is a first test size, independent of the economic grid. It keeps crossing roads, highways, ramps, connectors, wider arterials and bridges in the undirected road skeleton explicit. The bridge check only chooses boundaries. All routing follows directed links with positive capacity.

Each column ends at a particular directed exit road. A local reverse search records one row per reachable incoming road and one per internal access node. Missing cells imply no local path at those prices. Two roads crossing the same side of an area have distinct identities. Each entry stores seconds and a path sharing its remaining roads with other entries.

```text
entry road A → local road B → exit road C → next area
| charge A, turn A→B, B and turn B→C | charge C here
```

The incoming road determines the turn. This also covers a transfer consisting of just an entry road and its turn onto the exit. A destination gets one terminal column seeded from its real access nodes. A parcel with multiple gates may start or end the trip on either side of a boundary. No road can pass through the parcel. The existing price calculation adds access, parking and same-site times.

The compiler runs once for each peak at the first adaptive detour decision. A new search over the columns chooses the remaining route to each destination. It expands the path into a [WorkTree](../../../src/Model/WorkTree.cs) of original roads and turns. Later rounds reprice those detailed paths and update their shares, matching the existing timing of route choice. Recompiling with new prices can change a local route. A new solve rebuilds the matrices after edits.

Each road, signal phase and storage limit retains its existing owner. The matrix grants no capacity. Expanded paths pass through the normal hiring, corridor and spillback checks. Shopping keeps its own routing and contributes to the same road pressure. The prototype targets detour construction only. It leaves free-flow compilation, recurring route sweeps and the shopping calculation intact.

## Controlled checks

* Two arrivals share a 3,600 vehicle/hour exit. The last ten-minute interval requests 500 work and 150 shopping vehicle-equivalents. The existing finite-storage estimate serves 600, leaving 50 pending across the two purposes. The test checks the common road ID, storage, service and both ledgers.
* A through-phase delay makes a longer bypass cheaper. Closing that movement retains the alternative. Opening a separate closed road makes the shorter route available after recompilation.
* Three cell widths exercise internal journeys, two entrances on the same side, multiple gates, a shared access node, disconnected sites and one-way travel. Outward 1,800 s and return 3,600 s qualify. Adding one second to the return puts the day over budget.
* In the live bridge test, the missing highway exit blocks crossing hires. Opening it brings them back. Both versions agree on every pair's final eligibility and on departures. The edited preview rejects the old routes and compiles fresh matrices for both peaks.

## Paired search results

The two district audits used the first live congestion prices in each direction, before the market switched paths. The metropolitan sample used zero road and turn delays, with 96 evenly spaced active destination indices in each direction. Every search checked all 5,638 possible origins on that map. The full-map timing measures just those 192 searches. It cannot predict how many roads will tie under congestion.

| Metric | Suburban LA | Dense LA | LA opening sample |
| --- | ---: | ---: | ---: |
| Areas | 48 | 298 | 5,638 |
| Nodes | 488 | 1,226 | 47,962 |
| Directed roads | 1,246 | 3,112 | 122,490 |
| Explicit exit roads per peak | 316 | 848 | 35,726 |
| Crossing cells per peak | 2,128 | 6,212 | 238,617 |
| Internal origin cells per peak | 1,160 | 7,072 | 131,192 |
| Morning + evening destinations | 46 + 47 | 298 + 294 | 96 + 96 |
| Detailed search | 0.1646 s | 0.5791 s | 7.4718 s |
| Two matrix compilations | 0.0403 s | 0.0399 s | 0.7219 s |
| Queries including expansion | 0.1161 s | 0.3429 s | 3.4443 s |
| **Time reduction including compilation** | **5.0%** | **33.9%** | **44.2%** |
| Allocated MB, detailed | 3.264 | 54.940 | 526.992 |
| Allocated MB, compilation and queries | 1.730 | 12.991 | 116.156 |
| Detailed links settled | 115,506 | 1,840,528 | 23,506,560 |
| Local links settled during compilation | 17,228 | 57,700 | 1,800,418 |
| Local links settled at destinations | 5,786 | 58,946 | 12,965 |
| Explicit links settled during queries | 29,016 | 500,240 | 6,857,088 |
| Detailed links retained by control | 18,601 | 376,805 | 3,565,211 |
| Detailed links after expansion | 18,601 | 376,805 | 3,600,851 |

One paired pass per input on .NET 8.0.34 x64 Release, single-threaded, 144 ten-minute bins. The measurement includes the search, tree construction, temporary buffers and any mapped tree writes. It excludes input loading, route preparation, comparisons and later market calculations. Allocation is cumulative on the calculation thread and excludes mapped storage. The matrix reuses search buffers, so these results include that benefit. For the live audits the profiler counts both control and ordinary searches. The table counts only the control, half their combined link totals. The other profile counters cover both peaks. The opening diagnostic took 115.088 s after input load, allocated 5,723.7 MB cumulatively and peaked at 2,806.4 MB resident memory.

### Same time, different roads

| Check | Suburban LA | Dense LA | LA opening sample |
| --- | ---: | ---: | ---: |
| Reachable directed prices checked, including local trips | 4,464 | 176,416 | 1,082,304 |
| Different morning paths | 0 | 9 | 226,067 |
| Different return paths | 0 | 4 | 279,929 |
| Largest absolute price gap | 0 s | 0 s | 7.28 × 10⁻¹² s |
| Round trips checked with parking | 2,162 | 87,612 | 9,216 |
| Feasible at detour prices | 2,162 | 87,612 | 5,403 |
| Changed eligibility | 0 | 0 | 0 |

Every audited search agreed on road access. Morning and return roots were sampled independently, so the complete-day check covers the intersection of those samples. It uses the two cheapest detour legs at the frozen prices, before blending with direct routes. In the dense district five destination trees chose at least one different path. In the zero-delay LA sample all 192 did. Reordering the queue and grouping additions across boundaries can break ties differently. Expanding a route restores all its physical resources, but two equally fast routes may consume different resources.

## Live previews using the expanded paths

These are separate cold runs on the two districts. Both use the developing fractional spillback method with adaptive routes, shopping feedback and independent final review. The detailed control hashes match the [previous full searches](01-bounded-commuting.md). Each district used one paired audit and one experimental preview. Times below include the whole preview after loading, without saving a city. The audit also ran both searches and a path comparison. Its total is unsuitable as a performance baseline.

| Metric | Suburban LA | Dense LA |
| --- | ---: | ---: |
| Detailed audit including comparison | 4.9172 s | 67.5869 s |
| Experimental preview | 4.3763 s | 45.6411 s |
| Experimental detour construction, both peaks | 0.0947 s | 0.3259 s |
| First route update after construction | 0.0149 s | 0.2426 s |
| Remaining route updates, total | 0.1530 s | 2.0060 s |
| Route observations, total | 0.0579 s | 0.8663 s |
| Cumulative managed MB, audit / preview | 242.4 / 235.8 | 4,921.8 / 4,804.8 |
| Peak working set MB, audit / preview | 235.2 / 249.5 | 678.5 / 640.0 |
| Rounds and settlement, both | 8, settled | 30, unsettled |
| Assigned workers, both | 32,872.893 | 399,649.504 |
| Unmatched / unresolved, both | 72,655.948 / 0 | 33,026.019 / 21,150.200 |
| Positive assignment pairs, detailed / expanded | 2,162 / 2,162 | 75,471 / 75,459 |
| Reviewed daily commute, both | 1,082.555 s | 1,333.324 s |
| Served / unmet visits, both | 32,754.181 / 30,563.124 | 158,390.334 / 113,905.100 |
| Reviewed pending and queued, detailed / expanded | 4.18 × 10⁻¹¹ / 4.18 × 10⁻¹¹ | 4.27 × 10⁻⁹ / 4.26 × 10⁻⁹ |

Both districts had zero departures, zero held or deferred demand, zero metering residual, 100% of assigned workers strictly below 90 minutes and zero above budget. These rounded figures describe estimates. No physical journeys were loaded. Metropolitan convergence, full-turn time and empirical accuracy remain unmeasured.

Neither experimental outcome was bitwise identical to its control. Even with identical suburban paths, the expanded tree visits shared branches in a different order. Tiny differences in floating-point sums can propagate into the result. In the dense district the number of positive assignment pairs also changed.

The separate `--transfer-compare` replay reproduced both dense fingerprints. It checked all 88,804 ordered area pairs and found **zero final eligibility changes**. The 39 pairs that went to zero accounted for 8.31 × 10⁻¹⁸ workers. The 27 newly positive pairs accounted for 2.27 × 10⁻¹⁷ workers. Across all pairs the absolute differences summed to 5.00 × 10⁻⁹ workers. The maximum absolute price differences were 7.21 × 10⁻⁷ s outward, 3.19 × 10⁻¹⁰ s homeward and 3.84 × 10⁻¹⁰ s for shopping. Weighting each pair by its detailed assignment, the mean sum of absolute leg differences was 2.15 × 10⁻¹¹ s. The net loss of 12 positive pairs was numerical noise.

## Decision

Keep the matrix opt-in. The dense district cleared the search-time target and the suburban district missed it. The price and eligibility checks passed. The path and exact outcome checks did not. The observed district differences were negligible for residents, but the high rate of different routes in the free-flow sample means the same conclusion cannot yet be extended to full LA. The active gameplay calculation remains unchanged.

For step 4, test each proposed merge against its children at the same prices. Count crossing cells and internal accesses, measure compilation plus queries, and reject merges that lose legal movements or shared constraints. Track which changed paths carry meaningful demand. A shared deterministic rule for choosing between equally fast routes and ordering shared-branch sums would make comparisons easier. Changing the live tie rule would need its own decision.

The .NET project built with zero warnings and errors. All 85 selected live and analytical checks passed, including GP-176, route compilation, bridge edits, the existing sparse and bounded experiments, supply and storage checks and scenario registry validation.

## Reproduce

Run each command separately from the project root. All benchmark flags below enable the 600-second limit. Each uses an isolated copy of the input. The [paired audit](../../../tools/la-preview/benchmark/TransferStudy.cs) alternates search order by root and compares the two detailed paths after expansion. The normal search drives the rest of the audit turn. The experimental preview uses the expanded paths throughout the market. The opening sample stops before feedback.

```powershell
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
$run = "tools/la-preview/benchmark/run.py"
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~DirectionalTransferTests"
python $run --preview --suburban --transfer-audit --fingerprint $city
python $run --preview --district --transfer-audit --fingerprint $city
python $run --preview --transfer-sample $city
python $run --preview --suburban --transfer-work --fingerprint $city
python $run --preview --district --transfer-work --fingerprint $city
python $run --preview --district --transfer-compare --fingerprint $city
```

### SHA-256 records

Both districts use the [same source and district boundaries as step 1](01-bounded-commuting.md). The paired search build measured the matrix before adding the separate preview switch and a cycle check in expansion. The comparison build adds the final pair audit to the benchmark with the same model as the experimental previews.

| Input or result | Digest |
| --- | --- |
| LA city | `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664` |
| Library | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| Paired model and IO | `97f39cf065ece2f3a6cdf2a4b8366e949a9260f1ac0f3a3c4eea053f04a5e0d6` |
| Paired benchmark DLL | `F566D95E2DB908D861C43DAD748BB67F00F20944AAC22C713DB7B3940F1CC082` |
| Preview model and IO | `af6460b7960337a74ab00293ef5c08940fdc108ee77dc660933027a67a9dd9fe` |
| Preview benchmark DLL | `4295E3E752FFB5ED3CF6C60349562F3FCAFCAA30652D421E44D344E7D00DCA37` |
| Comparison benchmark DLL | `44419AE8492BD0BFC28F4247C4406364B3A897A82C508B20A8B94E50D49CD190` |
| Suburban input | `5AD1D3B03181B731405840BD07B8560E8A858B1964AA75B90B75ACF15AAE5366` |
| Suburban control | `93E8003B67D65E73A8942BB3E36C4549408840E3F16156A9C3E590F1EFCB1211` |
| Suburban preview | `76A86FD7F06D98732AC24883CF862E15884EAB10F6667B07A5CDB12EFCCA6471` |
| Dense input | `C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3` |
| Dense control | `3BC715CD67FD29CAF2346E7770FAD34F3DCDC0C75AE6F08CD02F938904E52309` |
| Dense preview | `BA9A5071C901BE49C8C5437EA7BBF588BFCC669B78919EEEEB79739C3DE6545F` |
