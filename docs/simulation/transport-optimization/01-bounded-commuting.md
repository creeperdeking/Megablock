# 01 · Bounded commuting on the detailed road graph

**GP-173 · 14–15 December 2026 · Model 1.9.0 · Prototype**

**Decision.** Keep the exact bound available for further trials. On a paired LA sample it cut detour construction from **27.65 s to 14.09 s** and preserved all 1,554,767 checked paths. The game still uses the original search. The capped metropolitan forecast did not reach detours, and the prototype can change the displayed times of jobs already proven outside the budget.

**Next action.** Use the exact candidate set for [step 2](README.md#progress-tracker). Measure the cost of storing and repricing each candidate. Keep the two directions and both catchment indexes. A useful independent test would reuse the large search buffers across destinations. The bounded search still allocates nearly as many managed bytes as the full search.

## What changed

The [registered prediction](../../traffic/validation/scenarios.json) was that the search could stop earlier without changing connectivity, eligibility or the routes of possible hires. The review threshold was 10% less construction time on a matched LA sample. The live method throughout was **Fractional + spillback + adaptive routes** with shopping feedback. All calculations were single-threaded on the detailed road graph.

1. Keep the shared free-flow searches intact. They serve shopping, departure checks, access reports and direct work routes. Use [the existing bounds](../../../src/Model/TurnAccessibility.cs) for a new work choice. Both legal legs together must take at most 5,400 s. Missing or uncertain minima cannot prove an exclusion. The screen omits parking penalties, a safe underestimate.
2. Before the first update, [index access nodes](../../../src/Model/DetourTargets.cs) for active homes in the morning and active workplaces on return. Include unassigned and currently congested possibilities. Rebuild the index for each solve. The original network key still controls reuse of free-flow routes after edits.
3. Keep the original [reverse search](../../../src/Model/WorkTree.cs) over directed links, including turn costs. With nonnegative prices, the first settled entrance gives an origin's minimum. Count a shared entrance for all origins it serves. Finish all ties at the last required cost so the original entrance order still decides between equal paths. An excluded workplace never blocks a through road. An unresolved target forces the search to continue until the queue empties.
4. Reuse those paths during feedback. A price above budget can fall again. For pairs excluded at free flow, the prototype keeps the priced direct route in place of a detour. The finite cost can change, while the exclusion and the distinction from disconnected pairs remain. Shopping retains its own full policy. The final independent commute review is unchanged.

## Los Angeles 2019

One cold full-city run of the original search reached the opening at 499.435 s. Shopping road loads took 135.274 s and grants took 65.981 s. The ten-minute guard cancelled the run at 600.09 s during congestion pricing. The peak process working set was 5,972.1 MB and cumulative managed allocation was 23,801.6 MB. The detour change begins **after** this checkpoint. Full-turn time, settlement, final employment, pending queues, unmet shopping and development remain unmeasured for LA.

The separate [paired search diagnostic](../../../tools/la-preview/benchmark/DetourStudy.cs) reached the same 5,638 sites, 47,962 nodes and 122,490 directed links. The free-flow screen agreed with direct commute classification on all 28,436,400 active home–workplace pairs, retaining 16,346,884 before parking. The broader all-area screen retained 17,642,212 of 31,787,044 pairs. These populations differ.

At zero delay, take the midpoint of each of 256 equal rank intervals in the ordered lists of 5,266 workplace and 5,400 home destinations. Alternate which search runs first. Compare the full ordered road list for **every** retained inter-area origin in each sampled tree. All 786,236 outward and 768,531 return paths matched. This covers sampled destinations across the map. It does not establish route parity at the first congested LA update.

| Same 512 searches | Full | Bounded | Reduction |
| --- | ---: | ---: | ---: |
| Directed links settled | 62,684,160 | 28,077,559 | 55.2% |
| Links kept in trees | 9,507,484 | 4,433,102 | 53.4% |
| Construction including target index | 27.6458 s | 14.0894 s | 49.0% |
| One cost sweep over stored paths | 1.7729 s | 0.7616 s | 57.0% |
| Managed allocation during construction | 1,403.34 MB | 1,402.89 MB | <0.1% |
| Tree payload, before file padding | 87.61 MB | 47.01 MB | 46.3% |

Construction includes making the mapped trees. The savings combine stopping after the last needed entrance with retaining branches only for active, potentially eligible origins. This comparison does not isolate those effects. Indexing the bounded targets took 0.0053 s and 2.985 MB. Payload is eight bytes per retained step plus four per site per tree. A cost sweep here visits the paths once. Recurring work updates also read travel tables, update shares and evaluate responses. They are timed separately below. The entire diagnostic including setup, audits and the speed experiment ran for 260.182 s, with 16,265.6 MB cumulative managed allocation and a 2,930.2 MB peak working set. Its profile correctly labels the turn incomplete.

## Would a smaller initial catchment help?

**Use a speed estimate for priority only.** At half speed, LA retains 34.7% of the maximum pairs. The uniform-plane prediction was 25%. The sampled searches still settle 29.4% of the links visited at the maximum bound. But the smaller catchment initially leaves out about **1.25 million** of the 4.44 million assigned worker equivalents in the recorded opening. Even at 90% speed about 186,000 fall outside it. These are potential misses before exploration, not predicted job losses.

The [speed screen](../../../tools/la-preview/benchmark/catchments.py) varies only the road part of each round trip. For a speed fraction `f`, add `road seconds × (1/f − 1)` to the opening time. Hold connector times, internal trips and applicable parking increments fixed. A uniform multiplier preserves road path ordering at zero delay, so we use the original queue priorities and actually stop each search at its new target set. No guessed speeds enter the simulation.

| Speed | All area pairs | Uniform-plane prediction | Active pairs with parking | Mean / median destinations per active home | Settled links in 512 searches |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 100% | 17,642,212 | 17.64 M | 16,055,369 | 2,973 / 3,569.5 | 28,077,559 |
| 90% | 15,616,322 | 14.29 M | 14,216,693 | 2,633 / 3,159.5 | 24,184,869 |
| 80% | 13,375,122 | 11.29 M | 12,175,634 | 2,255 / 2,672.5 | 20,144,493 |
| 70% | 10,987,472 | 8.64 M | 9,998,679 | 1,852 / 2,059 | 16,058,563 |
| 60% | 8,536,274 | 6.35 M | 7,761,370 | 1,437 / 1,498 | 12,019,277 |
| 50% | 6,115,928 | 4.41 M | 5,554,895 | 1,029 / 1,023 | 8,268,144 |
| 40% | 3,887,424 | 2.82 M | 3,528,616 | 653 / 629.5 | 5,006,223 |

All-area pairs include same-area travel before parking. The prediction multiplies that baseline by `f²`. Active pairs require positive workers and jobs after parking shares, with both parking costs included. Destination statistics use all 5,400 active homes. Link counts use active origins before parking, following the safe search. These numbers measure the size of the first search, excluding any later expansion.

| Speed | Workers without compatible jobs | Jobs without compatible workers | Opening relationships retained | Opening workers retained |
| ---: | ---: | ---: | ---: | ---: |
| 100% | 0 | 152.6 | 100% | 100% |
| 90% | 0 | 152.6 | 90.61% | 95.81% |
| 80% | 0 | 152.6 | 79.79% | 91.77% |
| 70% | 131.7 | 568.2 | 66.96% | 86.84% |
| 60% | 2,602.4 | 568.2 | 52.96% | 80.41% |
| 50% | 5,447.1 | 568.2 | 38.89% | 71.86% |
| 40% | 6,903.3 | 568.2 | 25.59% | 60.36% |

The first two columns count parking-adjusted qualification tiers with **no** reachable compatible counterpart, before wages or competition. No departures follow from this hypothetical screen. The last two columns compare with the saved [GP-170 district bidding opening](../../../tools/la-preview/benchmark/district-bids.md), 8,249,275 positive relationships carrying 4,444,298.51 workers. We checked the live travel digest and both stock vectors against that export. There is no settled full-city assignment for comparison.

The geographical effect is uneven. Split home centres at median map coordinates (25,984, 37,632 cells), with increasing y southward. At half speed the southeast keeps only a quarter of its active pairs. A search driven solely by unemployment would miss many losses because a single nearby compatible job keeps a tier out of the zero-access count.

| Home quadrant | Active pairs retained at 50% | Assigned workers retained at 50% | Assigned workers retained at 90% |
| --- | ---: | ---: | ---: |
| Northwest | 41.0% | 79.5% | 97.6% |
| Northeast | 38.0% | 72.9% | 95.7% |
| Southwest | 33.7% | 76.7% | 97.8% |
| Southeast | 24.6% | 62.2% | 93.2% |

Prioritizing a smaller catchment would need a way to avoid some later work. Exploring the whole frontier before clearing wages can consume the initial saving. Deferring offers across rounds can change the congestion and wages that determine future access. Test such a policy separately against full exploration, including new highways and unassigned opportunities.

## Live checks

The [new tests](../../../tests/BoundedCommuteTests.cs) cover the seven daily-budget examples, a closed return, a tied second entrance, shared access, an expensive workplace on a useful bypass, congestion recovery and a shop outside the work catchment. They compare live turns on both sides of a highway exit edit and on a 64-block corridor with feasible and over-budget jobs. An early test assumed a reachable workplace would receive no hires. Fractional bidding reached every eligible site in that fixture. We kept the original corridor and added a second one with an explicit skill mismatch to guarantee a reachable pair with no bid. Both require identical eligible times, all classifications, hiring, shopping prices, directional expectations, departures, round diagnostics and the independent final review.

Both LA crops produced identical outcome hashes with the original and bounded searches. That includes all directed final costs, hiring, shopping, catchments, expectations, census and development. Neither crop excluded any pairs at free flow. Stopping after the last active entrance still drops some links. Tracking the entrances cost more than it saved in both short construction measurements. If adopted, bypass the index on turns without exclusions.

| One cold preview per case | Suburban full | Suburban bounded | Dense full | Dense bounded |
| --- | ---: | ---: | ---: | ---: |
| Settled links | 115,506 | 108,072 | 1,840,528 | 1,791,076 |
| Detour construction, both directions | 0.0784 s | 0.0882 s | 0.5490 s | 1.0286 s |
| First route update after construction | 0.0119 s | 0.0165 s | 0.2377 s | 0.3090 s |
| Later route updates combined | 0.0983 s | 0.0842 s | 2.2621 s | 2.3253 s |
| Complete preview | 3.1699 s | 2.9086 s | 51.0387 s | 52.9948 s |
| Cumulative managed MB | 236.8 | 236.8 | 4,850.5 | 4,850.4 |
| Peak process MB | 235.2 | 242.2 | 652.7 | 687.0 |

The 48-site suburb settled after eight updates. Its 32,872.9 filled positions had a mean daily commute of 1,082.55 s. There were 72,655.9 unmatched workers, zero unresolved workers and 30,563.1 unmet shopping visits. The 298-site dense crop stayed **unsettled at 30 updates** with 399,649.5 filled positions, 1,333.32 s mean daily commute, 33,026.0 unmatched workers, 21,150.2 unresolved workers and 113,905.1 unmet visits. In both crops all filled positions reviewed below 90 minutes. Final checks reported zero held and deferred demand, zero metering residual, and pending queues below 5 × 10⁻⁹. These are planning estimates. No physical journeys or stranded vehicle stocks were simulated. Empirical accuracy remains NOT_MEASURED.

## Reproduction

Local working tree based on `a40efef` with pre-existing edits. Release .NET 8.0.34 x64, 144 daily bins of 600 seconds. The turn timer begins at the snapshot and includes profiling, warmup and garbage collection. It excludes compilation, input copies and loading, Godot, fingerprint serialization and disk publication. Peak and process allocation counters can include fingerprinting. Benchmarks ran sequentially. Some builds and tests overlapped city preparation, and the separate matrix analysis overlapped later speed trials. Treat single-run timings as descriptive. The paired search times exclude setup of the city, path comparison and the speed trials. All city runs used copies. No save was advanced.

Run from the repository root. The full-city first-update command returns 3 on timeout. The sample intentionally stops before the market. Its log prints the scratch folder containing `connectors.csv`. The two live crop commands use the same compiled executable for each pair.

```powershell
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
python tools/la-preview/benchmark/run.py --first-update $city
python tools/la-preview/benchmark/run.py --detour-sample $city
$bench = "tools/la-preview/benchmark/bin/Release/net8.0/Benchmark.dll"
foreach ($crop in "--suburban","--district") {
    dotnet $bench $crop --preview --fingerprint --ten-minutes $city
    dotnet $bench $crop --preview --fingerprint --ten-minutes --bounded-detours $city
}
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~BoundedCommuteTests|FullyQualifiedName~TrafficRegistryTests"
python -m unittest discover -s tools/la-preview/benchmark -p "test_*.py"
```

The speed screen requires Python 3.11+ and NumPy. Use the existing GP-170 district-bid export if available. To create a current opening export, use `python tools/la-preview/benchmark/run.py --labour-grid --ten-minutes $city` and use the folder printed in its log. Keep the provenance of each opening. The screen checks the entire travel file and both stock vectors, then verifies that all positive opening assignments survive at 100%.

These are the local-only directories used for this record. Substitute the corresponding output folders when rerunning.

```powershell
$opening = "tools/la-preview/out/labour-grid/metro-0ef3b3a49a5f446494bd212e40ac00d7"
$sample = "tools/la-preview/out/benchmark/f18c9d3f8660485897416ff8cc26d9db"
python tools/la-preview/benchmark/catchments.py $opening "$sample/connectors.csv"
```

The project built without warnings or errors. The live and analytical selection passed 67 C# checks covering GP-173, the registry, route sharing, turn pipeline, adaptive grid, simulation boundaries, market stages, labour grid, corridors, candidates, district bidding, compact bids, parameter catalogue, default turn and supply and storage cycles. Five Python checks passed. Historical simulation controls were excluded.

### SHA-256 records

| Input or result | SHA-256 |
| --- | --- |
| LA city | `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664` |
| Library | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| Original model and IO | `7ef21beee0d06d78ade2ec194b0c66f3c669717e6f8b3c43df3b03620b9950e5` |
| Prototype model and IO | `135f34185c2257629bca6b70f49bb8d73506165c702790281ea1df865ea9f8a7` |
| Prototype benchmark DLL | `A5892C3C183A84C26E05325E653B5A01EFD3B995F87359123A3B4ECBF0A0DC38` |
| Opening travel, both sources | `e0f3a5ed8d6fd9b16f1c76345f95d45570fba986778065746fb2d7da6a03f34b` |
| GP-170 areas | `d39c380c07a230d8fbefbf9d0ecb32fee8fe9cc73a4b8b836fd5c116a906aa76` |
| GP-170 opening flows | `5b45d6c75059a12a35fe4bf4cf33f8914d5cdd9734d770c0c96aff4574b10d08` |
| Connectors and active stocks | `c7d5bcf3c73a169820495a2edbce618c8f090f875ae74a73353a738209ec7747` |
| Suburban input | `5AD1D3B03181B731405840BD07B8560E8A858B1964AA75B90B75ACF15AAE5366` |
| Suburban outcome, both searches | `93E8003B67D65E73A8942BB3E36C4549408840E3F16156A9C3E590F1EFCB1211` |
| Dense input | `C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3` |
| Dense outcome, both searches | `3BC715CD67FD29CAF2346E7770FAD34F3DCDC0C75AE6F08CD02F938904E52309` |
