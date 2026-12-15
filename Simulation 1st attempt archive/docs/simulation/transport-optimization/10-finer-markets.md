# 10 · Finer markets for a ten-minute LA turn

15 December 2026 · [GP-186](../../traffic/validation/scenarios.json) · [Earlier coarse run](09-coarse-markets.md) · [Market map](09-la-markets.html)

**Use the 513-market setting for the ten-minute experiment.** It ran all 30 updates and committed the 2019–2021 turn in memory in **552.24 seconds**, leaving 47.76 seconds of headroom. The 459-market setting gives more margin on a busy machine. Each setting ran once. Both forecasts remained unsettled. These options are available in the benchmark. The game defaults and saved city are unchanged.

## Resolution rule

Start with squares of **8 × 8 blocks**, 6.144 km on a side. Sum the residents and active jobs of the actual occupied blocks in each square. Split once into **4 × 4** children, 3.072 km on a side, if the sum strictly exceeds the threshold. Give empty land no weight. This simple measure favours dense housing, job centres and mixed districts. It does not predict where congestion will occur.

The [implementation](../../../tools/la-preview/benchmark/AreaWorkMacro.cs) decides before building the two travel trees for a pooled area. The normal housing and connectivity checks can still require finer subdivisions. A lone block keeps its own gate. Both resolutions share the same 47,962 nodes and 122,490 directed links. Neither resolution creates a connection across a gap in the roads.

The [16-block experiment](09-coarse-markets.md) used the same internal travel estimate and pooled entrances. Shorter tiles make more trips cross an area boundary and contribute to estimated congestion. Trips within a market still bypass road pressure. Neighbouring blocks on opposite sides of a boundary can have quite different estimated costs.

## What changed in LA

The ordinary adaptive grid has 5,638 areas. The three experiments start with the same 12,726 blocks, 16,653,561 residents, 8,326,781 workers and 6,260,740 active jobs. The coarse **map** uses an earlier four-update preview with a 128-sweep handoff. The coarse **table row** below uses the complete 30-update turn with a 16-sweep handoff for a matched runtime and outcome comparison.

| Markets | Time to commit | Jobs filled | Mean daily commute | Above 90 minutes | Served visits | Unmet visits |
|---|---:|---:|---:|---:|---:|---:|
| 140 · 16 × 16 | 151.66 s | 6,255,776 | 42.23 min | 124,491 | 3,607,683 | 1,388,385 |
| 459 · split above 200,000 | 500.00 s | 6,241,770 | 44.60 min | 31,605 | 3,834,613 | 1,161,456 |
| 513 · split above 170,000 | 552.24 s | 6,221,146 | 43.49 min | 31,073 | 3,820,449 | 1,175,620 |

**513 markets.** Splitting 35 busy roots produced 140 smaller markets covering 2,215 blocks, 5.53 million residents and 2.39 million jobs. There were 346 larger markets and 27 single blocks. Within-market workers numbered 226,359 (3.64%). The final pressure calculation had 66,753 active links and 1,112 estimated blocked roads. Mean outbound and return costs were 19.71 and 23.78 minutes. There were 261,531 unmatched workers, 1,844,103 unresolved workers and 39,593 vacant jobs. The final update still changed 1.47% by the assignment metric. The extra 52 seconds more than doubled the blocks receiving finer treatment. The citywide share of within-market commutes barely changed. Player intervention responses remain untested.

**459 markets.** Splitting 17 busy roots produced 68 smaller markets covering 1,073 blocks. Another 364 markets kept their 8 × 8 extent and 27 single blocks remained. Within-market workers numbered 227,360 (3.64%). The final pressure calculation had 62,550 active links and 1,169 estimated blocked roads. The mean outbound and return costs were 20.51 and 24.09 minutes. There were 261,639 unmatched workers, 1,823,372 unresolved workers and 18,970 vacant jobs. The final update still changed 1.42% by the assignment metric. The forecast was unsettled.

For comparison, initial hiring before any pricing was 6.02 million at 16 × 16 and 4.95 million at the 200,000 threshold. The ordinary grid's earlier [GP-180 opening](07-combined-routing.md) assigned 4.44 million. These figures measure sensitivity to resolution. A full ordinary-grid result is unavailable.

## Timing and checks

Compare cold **Fractional + spillback + adaptive routes** developing turns with live shopping, local resets, forward reconciliation after 16 sweeps and the usual 30-update limit. Each calculation starts with a snapshot and includes the opening economy, feedback, independent final repricing, development and the in-memory commit back to individual placements. The commit checks stocks, employment and served visits. The benchmark loads a disposable copy. It excludes compilation, input copying, loading, UI, disk history, persistence and map generation.

Runs use the LA 2019 save, .NET 8.0.34 x64 Release, one simulation thread, 144 intervals of 600 seconds and a 600-second cancellation guard. The solver checks maximum service and storage excess against 1e-7 and absolute demand imbalance per class against 1e-5. Unresolved workers, unmatched workers and unfinished road demand are separate measures. These are planning estimates. No physical journeys or empirical accuracy were measured.

Base revision a40efef with local changes. City SHA-256 `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`, library `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`.

The 459-market turn spent 167.11 s in pricing across 31 passes. Managed allocation totalled 29,117 MB with a peak working set of 2,834 MB. Maximum storage and service excesses were below 2.5e-12 and absolute class imbalance below 4e-9. Pending and queued estimates finished below 1.3e-8. Held and deferred demand, meter residuals and forced departures were zero.

The 513-market turn spent 179.02 s in pricing across 31 passes. Managed allocation totalled 32,358 MB with a peak working set of 3,544 MB. Maximum storage and service excesses were below 2e-12 and absolute class imbalance below 5.1e-9. Pending and queued estimates finished below 1.5e-8. Held and deferred demand, meter residuals and forced departures were zero. Raw profiles are local at `tools/la-preview/out/gp186-busy200.log` and `gp186-busy170.log`. Both runs used benchmark SHA-256 `6A171A2FD60F1F82822A0B34A4DDB9B52ED68F7EEF3C91186C98F06B2F855F9B`.

## Reproduce

Run from the project root. Omit `--macro-map` for timing alone. To refresh the offline comparison, include it and run the matching Python commands. Map export happens after timing. It rebuilds the ordinary partition from the unmodified opening copy.

```powershell
$city = 'data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json'
$bin = 'tools/la-preview/out/gp186-bin'
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --no-restore -o $bin
dotnet "$bin/Benchmark.dll" --macro=8 --macro-split=200000 --macro-map $city
python tools/la-preview/benchmark/market_map.py --split 200000
dotnet "$bin/Benchmark.dll" --macro=8 --macro-split=170000 --macro-map $city
python tools/la-preview/benchmark/market_map.py --split 170000
```
