# 9 · How fast can a coarse LA economy run?

15 December 2026 · [GP-185](../../traffic/validation/scenarios.json) · [Benchmark](../../../tools/la-preview/benchmark/README.md)

[Explore the LA market map](09-la-markets.html#coarse) · Select a market to see its residents, active jobs and estimated internal commutes. Switch to **Ordinary grid** to compare the actual partitions at the same zoom. The coarse layer comes from the unsettled four-update run with the 128-sweep handoff.

**151.66 seconds for a cold LA Next turn, including the in-memory commit from 2019 to 2021.** All 30 updates and 31 pressure calculations ran. The forecast remained unsettled. The calculation fits the 600 s budget with time to spare. There is no complete ordinary LA turn time from which to compute an end-to-end speedup.

## What that speed costs

The first 16×16 solve used 15,829 active directed links. By the final review the estimate had 432 blocked roads. There were no forced departures. On the final assignment the mean outbound trip took 20.46 minutes and the return 21.77 minutes.

| LA run | Seconds | Assigned | Daily minutes | Above 90 min | Served visits | Unmet visits |
|---|---:|---:|---:|---:|---:|---:|
| 16×16 preview, 4 updates | 40.82 | 6,253,693 | 40.80 | 164,676 | 3,586,253 | 1,409,816 |
| 8×8 preview, 4 updates | 100.44 | 6,230,730 | 42.20 | 56,770 | 3,784,039 | 1,212,029 |
| 16×16 turn, 30 updates | 151.66 | 6,255,776 | 42.23 | 124,491 | 3,607,683 | 1,388,385 |

**Changing resolution.** The 8×8 preview used 408 markets and 56,367 active links at final review, with 885 blocked roads versus 308 in the 16×16 preview. It estimated roughly 198,000 more served visits. Outbound and return means were 19.25 and 22.94 minutes. There were 326,958 unmatched and 1,769,092 unresolved workers. No departures, held demand, deferred demand or residual road offers were reported. Pending demand was below 7e-9. Allocation totalled 7,554 MB with a 2,898 MB peak working set. Its fourth update changed 2.86% and it remained unsettled. The geography makes a large difference even with the update count fixed.

**Changing the update budget.** Just 2,083 more assignments separate the short and long 16×16 estimates. That hides large shifts. The unmatched count fell from 1,790,329 to 820,811 while unresolved workers rose from 282,758 to 1,250,193. The final update still changed 1.72% by the solver's assignment metric. There were 4,964 vacant jobs. Repricing put 98.01% of assigned workers strictly below 90 minutes. Above-budget assignments are a forecast error after congestion feedback.

For these two runs queue and pending estimates were below 2e-9 in the final checks. Held and deferred demand and residual road offers were zero. Across the 31 passes the maximum storage excess was 9.04e-12, maximum service excess 5.69e-13 and maximum absolute class imbalance 5.02e-10 or less. These checks cover demand represented on the roads. They cannot detect traffic omitted inside tiles.

The long run spent 55.41 s in congestion pricing, including 12.06 s in the forward supply stage. Restoring editable blocks took 0.12 s. Cumulative managed allocations were 17,542 MB and peak working set 1,675 MB. The short preview allocated 4,087 MB and peaked at 1,510 MB.

**Does this depend on cutting the sweep count?** With the [8B.1 handoff at 128 sweeps](08b1-early-reconciliation.md), 16×16 markets and four updates, LA took **43.73 s including commit**. The supply stage took 7.95 s versus 2.24 s in the four-update preview above. The runs have different commit boundaries and build instrumentation. The important result is that both fit inside one minute.

This 128-sweep run placed 6,252,954 workers. **1,050,573 (16.8%) worked within their own tile**, bypassing the road calculation. Mean daily travel was 40.74 minutes with 180,412 above budget, 304 blocked roads, 3,591,103 visits served and 1,404,965 unmet. There were 1,109,487 unmatched and 964,339 unresolved workers. No departures, held or deferred demand or residual road offers were reported. Queued and pending demand were below 3e-9. Managed allocations totalled 4,127 MB and peak working set reached 1,486 MB. This run also remained unsettled.

**Next experiment.** Keep 16×16 markets for a fast initial forecast. Refine to 4×4 around major employment centres and roads the player changes. Measure whether adding a bypass, closing a crossing and placing jobs near homes move the affected residents' costs and opportunities in credible directions. None of those intervention responses has been validated here.

## Matched dense district

Use the isolated x92–107, y118–133 crop with 253 placements. Each row is a cold four-update preview with exactly the same 16-sweep handoff, shopping, final review and development. Only the market partition changes. All three remained unsettled.

| Market grid | Areas | Seconds | Assigned | Daily minutes | Above 90 min | Blocked roads | Served visits |
|---|---:|---:|---:|---:|---:|---:|---:|
| Ordinary | 298 | 9.76 | 399,171 | 23.38 | 0 | 106 | 158,147 |
| 4×4 | 20 | 2.46 | 399,945 | 23.08 | 2,000 | 50 | 157,184 |
| 16×16 | 4 | 0.81 | 399,945 | 17.71 | 0 | 0 | 146,776 |

The 16×16 version ran **12.1× faster** here. It erased every blocked road in the crop, cut the average daily commute by 5.7 minutes and lost 7.2% of served visits. The 4×4 version ran **4.0× faster** and kept the mean commute within 18 seconds, even as around 2,000 workers crossed the budget in the final review. Choosing a grid by total jobs alone would miss all of this. The isolated crop excludes through traffic and outside opportunities.

## What we approximated

The [previous experiment](08b2-boulevard-sections.md) removed less than 1% of forward visits. This experiment changes the unit of economic choice. One market can cover **256 original blocks**. For 16×16 tiles the LA area count drops from 5,638 to 140 and the directed table from 31,787,044 to 19,600 slots. This affects hiring, shopping, demand aggregation, congestion, subsequent choices and development together.

- Use the existing placement quadtree with a larger root. Ignore population, local activity and the ten-minute merge threshold. Keep the housing compatibility checks, pending removals, rectangular exceptions and quarter streets. If the area cannot merge, recursively try its four children. A lone dense block can still split into quarters.
- Choose the member nearest the population-plus-jobs centroid. From its first detailed gate, run one forward and one reverse free-flow tree. Require both directions to each member gate, including quarters. Retain the detailed forced-departure check. No exit follows solely from a bad pooled estimate.
- Pool all member entrances. Let R be the activity-weighted mean one-way road time to the centre, averaged over both directions, excluding connectors. Charge ordinary circulation plus R at each external endpoint. Inside the tile use circulation plus 1.33 R per leg. The 1.33 factor is an uncalibrated guess for trips between two members. Internal trips generate no road pressure. A peripheral entrance can serve a whole tile.
- Keep all 47,962 nodes and 122,490 directed links, including highways and ramps. Switch from proportional sweeps to the existing forward reconciliation after 16 sweeps with local resets. Keep the storage, path and capacity checks. No boulevard sections. Check each pass for absolute class imbalance above 1e-5 or service or storage excess above 1e-7.
- Run **Fractional + spillback + adaptive routes** with live shopping, the combined 5,400 s work budget, final independent repricing and development. Only the benchmark and tests implement the [optional hooks](../../../tools/la-preview/benchmark/AreaWorkMacro.cs). The game defaults are unchanged.

## Opening comparison

Same LA city and library as [GP-180](07-combined-routing.md). Both have 16,653,561 residents, 8,326,781 workers, 6,260,740 active jobs and 39,848,024 parking spaces before allocation. The time runs from the snapshot through the opening market, before any pressure solve. Different builds and single observations limit timing precision.

| Opening | Areas | Seconds | Assigned | Unresolved workers | Served visits | Unmet visits |
|---|---:|---:|---:|---:|---:|---:|
| Ordinary adaptive grid, GP-180 | 5,638 | 436.55 | 4,444,299 | 3,712,169 | 2,796,148 | 2,199,920 |
| 8×8, short preview | 408 | 22.81 | 5,299,945 | 2,835,918 | 3,088,861 | 1,907,208 |
| 16×16, short preview | 140 | 13.07 | 6,015,284 | 2,003,768 | 3,093,569 | 1,902,499 |

The roughly 33× speedup at 16×16 applies to this opening only. The extra 1.57 million initial assignments represent a change to the estimate. Pooling can hide competition, local congestion, poor access and the value of improving a street. The detailed opening itself has substantial unresolved hiring. These estimates cannot establish a true employment level.

## Reproduce

From the project root, run one process at a time. Each configuration here was measured once. Every command loads a disposable copy. Omitting `--preview` includes the in-memory commit and redistribution to editable blocks. The timer excludes copying, loading, saving, UI, history and disk publication. A ten-minute guard applies to the calculation.

```powershell
$city = 'data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json'
$bin = 'tools/la-preview/out/gp185-bin'
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --no-restore -o $bin
dotnet "$bin/Benchmark.dll" --macro=16 $city
dotnet "$bin/Benchmark.dll" --macro=16 --macro-rounds=4 --macro-128 $city
dotnet "$bin/Benchmark.dll" --preview --macro=16 --macro-rounds=4 --macro-128 --macro-map $city
python tools/la-preview/benchmark/market_map.py
dotnet "$bin/Benchmark.dll" --preview --macro=16 --macro-rounds=4 $city
dotnet "$bin/Benchmark.dll" --preview --macro=8 --macro-rounds=4 $city
foreach ($width in 0,4,16) {
    dotnet "$bin/Benchmark.dll" --preview --district "--macro=$width" --macro-rounds=4 $city
}
```

Based on a40efef plus working-tree changes. Release .NET 8.0.34 x64, cold single-threaded calculations, 144 × 600 s intervals. City SHA-256 `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`, library `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`. Logs stay local under `tools/la-preview/out/gp185-*.log`. These are strategic estimates. Physical vehicle movements and independent empirical accuracy are unmeasured.
