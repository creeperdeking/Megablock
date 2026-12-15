# Quadtree turns / GP-161

14 December 2026. Working tree based on a40efef. The city still consists of editable placements. Preview turn, Next turn and previews after occupancy edits call [TurnSnapshot.CalculateTurn](../../../src/Model/AdaptiveTurn.cs). An unchanged forecast can be committed once. The active method is Fractional + spillback + adaptive routes with shopping feedback. The grid also applies when a player explicitly selects a comparison method.

## What is saved

- [AdaptiveGrid](../../../src/Model/AdaptiveGrid.cs) tries 4 by 4 and 2 by 2 groups on the aligned grid. Empty members contribute nothing. Merges require at least two blocks, under 10,200 residents plus jobs, at most 3,200 of each in any member, and a directed free-flow trip of at most 600 s for every ordered pair. Housing completion ratios must agree. Keep divided homes, pending local removals and incompatible inventory data separate. Rectangular or off-grid placements keep their own gates.
- An aligned block above 10,200 becomes four equal quarters with two local streets for this calculation. Internal journeys in merged areas use averaged costs without explicit pressure on the local links. External access uses a representative real gate. See the [original experiment](adaptive.md). These are strategic estimates.
- [TurnProjection](../../../src/Model/TurnProjection.cs) and [AreaStocks](../../../src/Model/AreaStocks.cs) publish only a live result bound to its opening snapshot. Reunite quarters, retain the original placement IDs and density limits, pool population profiles by resident weights, distribute net moves into available housing and apportion changes in active and built jobs separately by sector. Check stock balances before publication. A merged area cannot start a second vacancy observation in another building. Pending removal eligibility is limited to local vacancy.
- A merged neighbourhood estimates employment by worker and job shares. The exact census, economic and growth reports belong to the simulation areas. Matching membership and quarter IDs recover those histories on the next turn. When membership changes, staffing and sales are estimated from placement shares. The old area's full income, rent and hiring-preference history cannot be transferred exactly. Residents and wages within one area are approximations. The citywide occupied count derived from individual placements can differ from the area census.
- [TurnHistory](../../../src/Io/TurnHistory.cs) checks the area partition and reads travel matrices by area count. Archives without a partition retain the historical one-to-one interpretation. A report loaded from history is read-only. Previous turn restores the opening city. Save game remains manual.

The benchmark defaults to a quadtree turn with an in-memory commit on a disposable copy. Use `--preview` for no commit and `--regular` to explicitly request a placement-resolution grid for comparison. The raw `CalculateAdaptive` fixture is still read-only.

## Measurements

One cold Release run per input, .NET 8.0.34 x64, 144 bins of 600 seconds. Measured from snapshot through in-memory commit or cancellation. Excludes loading, compilation, Godot, archive compression and disk publication. The district crops miss opportunities and roads outside their boundaries. The full opening was timed on the existing quadtree before the publication changes. Compilation and checks overlapped some of this run. Both district runs include the new publication path. Later safeguards for incomplete dwelling data, quarter labour and balance checks were covered by tests. No player save advanced.

| Input | Blocks | Areas | Seconds | Updates | Peak process MB | Allocated MB |
|---|---:|---:|---:|---|---:|---:|
| Full LA opening | 12,726 | 5,638 | 600.09 | 0, cancelled during first refill | 5,653 | 21,927 |
| Suburban | 140 | 48 | 4.07 | 8, settled | 232 | 233 |
| Dense | 253 | 298 | 111.71 | 30, unsettled | 645 | 7,908 |

A final `--grid-only` check on the shipping code reproduced all four counts in 6.58 seconds from snapshot through partitioning. Full LA had 3,226 original cells, 1,730 groups of width two, 446 groups of width four and 236 quarters. Total residents 16,653,561 and active jobs 6,260,740. Cumulative allocation measures churn. The peak process measurement includes the load. Memory requirements for the remaining rounds and archive are unknown. Four uncompressed travel matrices alone contain about 1.02 GB of binary64 values.

Full opening profile, using exclusive stage times except for the disjoint route preparation subtree:

| Work | Seconds | Share of 600 s |
|---|---:|---:|
| Corridor loads, limits, offers, grants and initial refill requests | 263.5 | 43.9% |
| Work proposals, rows, acceptance, exchanges, reservation pay, retention and payroll | 197.3 | 32.9% |
| Route preparation | 101.3 | 16.9% |
| Remaining setup and calculations | 38.0 | 6.3% |

The initial road check alone took about 206 seconds before refill. There were 425.5 million proposals across all passes. Work proposals allocated 9.54 GB and exchanges 4.92 GB. These are repeated operations on fractional demand. No completed metropolitan assignment, demand residual, convergence or physical journey throughput was measured.

In the dense turn, refill requests plus grants and reload used 31.90 s exclusive. Retention took 16.37 s, reservation pay 9.74 s and work proposals 9.56 s. Restoring editable blocks took 0.032 s dense and 0.017 s suburban. Both district runs had zero held stock, deferred demand and residual offers, with less than 2e-9 queued and outstanding. Unserved shopping was 113,505.67 dense and 30,563.12 suburban. The model estimates strategic costs and does not track physical vehicle stocks.

## Estimate and priorities

Assume 30 updates. At the fifth opening payroll the full case had 388,143,244 cumulative proposals in 298.838 s. The dense case had 1,878,366 in 2.007 s. Scaling just the remaining 109.706 s of the dense run by the ratio of proposals gives 6.38 hours including the measured opening. Scaling by the ratio of all possible site pairs, (5,638 / 298) squared, gives 10.99 hours. These are sensitivity scenarios, not bounds. Road path lengths, binding corridors, subsequent rounds and settlement can change the cost considerably. The 600 s limit was exceeded before a single update. There is no measured full-turn speedup.

Start with repeated corridor loading, limits and grants in [CorridorBudget](../../../src/Model/CorridorBudget.cs). Measure repeated visits to the same directed path and resource bins while preserving joint grants and the independent review. Then tackle retention and proposal scans. Route preparation is expensive once per cold solve. It cannot explain the recurring cost alone.

## Reproduction

Run from the repository root with the named save appended to each command. The first command now exercises the current live path.

```powershell
python tools/la-preview/benchmark/run.py --ten-minutes data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
python tools/la-preview/benchmark/run.py --suburban data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
python tools/la-preview/benchmark/run.py --district data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
```

The final partition check is in `tools/la-preview/out/quad-current-grid.log`. Local logs under `tools/la-preview/out` are `quad-next-full.log`, `quad-next-suburban.log` and `quad-next-dense.log`. SHA-256 identifiers follow.

| Input | SHA-256 |
|---|---|
| City | 76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664 |
| Library | 35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3 |
| Dense | C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3 |
| Suburban | 5AD1D3B03181B731405840BD07B8560E8A858B1964AA75B90B75ACF15AAE5366 |
| Final grid check model and Io | 3f2d8af99ca6ae79adbeb5e7317c418ca05152cf1192e31666aa1bfc0a91df73 |
| Full opening model and Io | e4b871111fd2c3081ef51f9a134cdcf6fe6dadffd814b91710c25aba146f96c9 |
| District model and Io | f8d34d753211fee379456bcd286671cecab63fd3ad8a4c353293287fd30e55b1 |
