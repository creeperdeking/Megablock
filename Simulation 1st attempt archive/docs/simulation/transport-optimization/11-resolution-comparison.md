# 11 · What changes at 513 markets?

15 December 2026 · GP-187 · [Grid settings](10-finer-markets.md) · [Market map](09-la-markets.html)

**Employment totals conceal meaningful changes in travel estimates.** The detailed LA run reached the opening market and its first price calculation. No detailed metropolitan turn completed. The full-turn comparisons below use isolated districts. The [513-market LA turn](10-finer-markets.md) took 552.24 seconds and remained unsettled after 30 updates. Its final commute of 43.49 minutes has no matched citywide reference.

## Same LA opening, each grid's own assignment

Both use the same 2019 inputs, 8,326,781 workers, 6,260,740 jobs, 122,490 directed links and live shopping. Each grid makes its own assignment. First pricing uses the ordinary 384-sweep handoff on both sides to match the saved [GP-183](08b1-early-reconciliation.md) control. This occurs before any route or hiring feedback. The 513-market opening assignment exactly reproduced the totals in the earlier full run, which uses a 16-sweep handoff once pricing begins.

| Opening measure | 5,638 ordinary areas | 513 markets |
|---|---:|---:|
| Assigned workers | 4,444,299 | 4,874,474 |
| Unmatched workers | 170,313 | 148,527 |
| Unresolved workers | 3,712,169 | 3,303,780 |
| Served shopping visits | 2,796,148 | 3,050,644 |
| Unmet shopping visits | 2,199,920 | 1,945,425 |
| Mean daily commute after first pricing | 49.22 min | 46.91 min |
| Assigned within 5,400 s inclusive | 3,885,588 | 4,221,503 |
| Share within budget | 87.43% | 86.60% |
| Estimated blocked roads | 829 | 1,014 |

Pooling added about 430,175 opening assignments. About 408,389 of the difference corresponds arithmetically to a smaller unresolved balance. It would be premature to call that many additional jobs accessible. Both first prices had less than 2e-6 estimated queued demand and zero held demand.

## Same LA workers, different estimates

The [paired review](../../../tools/la-preview/benchmark/AreaWorkMarketReview.cs) takes all 8,249,275 positive home–work rows in the ordinary opening, weighted by 4,444,299 assigned workers. Every detailed area, including every quarter, maps to exactly one pooled market. For each row, read the detailed cost and the pooled cost for the corresponding two markets. No assigned weight lacked a price. The assignment weights are identical. Each grid still has its own travel paths, parking, work and shopping pressure. The result combines the changes in those mechanisms.

| Minutes per assigned worker | Ordinary | Pooled | Mean absolute difference |
|---|---:|---:|---:|
| Outbound | 21.76 | 20.79 | 4.62 |
| Return | 27.46 | 27.31 | 8.34 |
| Daily | 49.22 | 48.10 | 11.77 |

The mean daily commute falls by 1.11 minutes before rounding. **66.65%** of workers see a difference above five minutes and **25.69%** above fifteen minutes. The pooled price changes which side of the inclusive 5,400-second daily limit **348,791 workers (7.85%)** fall on. Some 193,499 move above the limit and 155,293 move within it. These are classifications on repricing, not actual job changes. For the 209,760 workers within five minutes of the threshold on the detailed grid, 90,459 (43.13%) switch sides.

The 48.10-minute pooled mean here differs from the 46.91 minutes in the opening table because the worker weights change. Roughly 290,483 detailed assignments have both endpoints in one pooled market. Their pooled price includes estimated internal time but their trips create no internal road load in that representation.

## Complete district turns

Each pair uses the same isolated crop, streets, opening stocks, 16-sweep handoff with local resets, up to 30 feedback updates and independent repricing. The only configured difference within a pair is the market grid. The pooled rule splits 8 × 8 roots above 170,000 residents plus active jobs. Cropping removes outside routes and jobs and changes which roots split. Neither district measures a neighbourhood inside a running metro.

| Outcome | Dense ordinary | Dense pooled | Suburban ordinary | Suburban pooled |
|---|---:|---:|---:|---:|
| Areas | 298 | 15 | 48 | 4 |
| Assigned workers | 399,734 | 399,924 | 32,873 | 32,873 |
| Unmatched / unresolved | 33,026 / 21,066 | 53,881 / 21 | 72,656 / 0 | 72,656 / 0 |
| Mean out / back, minutes | 10.51 / 11.76 | 13.77 / 14.91 | 8.99 / 9.05 | 5.99 / 6.00 |
| Mean daily commute, minutes | 22.26 | 28.69 | 18.04 | 11.98 |
| Above 90 minutes after review | 0 | 21,408 | 0 | 0 |
| Working inside the home area | 0.35% | 7.70% | 3.17% | 33.84% |
| Served visits | 158,375 | 153,690 | 32,754 | 32,754 |
| Unmet visits | 113,921 | 118,606 | 30,563 | 30,563 |
| Blocked roads | 56 | 46 | 0 | 0 |
| Updates / settled | 30 / no | 30 / no | 8 / yes | 5 / yes |
| Seconds to in-memory commit | 58.18 | 5.49 | 3.88 | 0.75 |
| Cumulative managed MB | 4,984 | 572 | 237 | 46 |
| Peak process MB | 698 | 206 | 236 | 177 |

In the dense crop the mean rises by 6.42 minutes and served shopping falls 2.96%. The suburban mean falls by 6.06 minutes despite identical hiring and shopping totals. The sign reversal makes a single correction to all travel times a poor choice. Test the cost of internal trips and access to pooled entrances separately. Internal trips bypass the roads and all members share the same entrances. The comparisons change both mechanisms together.

All district turns have zero forced departures, held and deferred demand, and residual road offers. Final estimated queues are below 4e-9. Maximum storage and service excess were below 4e-12 and per-class imbalance below 8e-10. These are strategic estimates. The ordinary grid is a numerical reference. Independent empirical accuracy remains unmeasured.

## Reproduce

Base a40efef plus working-tree changes. Same [LA city and library hashes](10-finer-markets.md#timing-and-checks), Release .NET 8.0.34 x64, 144 × 600 s intervals, single-threaded, one run per case. Live developing Fractional + spillback + adaptive routes with shopping. Turn times include the snapshot, feedback, development and in-memory commit, excluding loading, fingerprinting, UI and disk history. The suburban timing includes different stopping rounds. No LA turn speedup can be computed here. District runs used the GP-186 binary. GP-187 adds the two opening diagnostics below. Local logs are under `tools/la-preview/out/gp187-*.log`.

Use the local GP-180 opening and GP-183 supply-384 files documented in [8B.1](08b1-early-reconciliation.md#reproduce). The two opening commands deliberately stop before feedback. The benchmark reads only the work rows from the GP-180 opening and uses the detailed price checkpoint, which already incorporates shopping pressure. The district commands need no checkpoints.

```powershell
$city = 'data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json'
$bin = 'tools/la-preview/out/gp187-bin'
dotnet build tools/la-preview/benchmark/Benchmark.csproj -c Release --no-restore -o $bin
dotnet "$bin/Benchmark.dll" --preview --la-routing-market-opening $city
dotnet "$bin/Benchmark.dll" --preview --la-routing-market-review $city
foreach ($area in '--district','--suburban') {
    dotnet "$bin/Benchmark.dll" $area --fingerprint --macro=0 $city
    dotnet "$bin/Benchmark.dll" $area --fingerprint --macro=8 --macro-split=170000 $city
}
```
