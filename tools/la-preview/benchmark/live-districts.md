# GP-171 and GP-172 | Los Angeles 2019 live district bidding

The game uses district bids in Preview turn and Next turn from model version 1.9.0. Both use the developing Fractional + spillback + adaptive routes method with shopping feedback. The [GP-170 study](district-bids.md) records the earlier matched comparison. Timings here describe the adopted algorithm on one cold opening and part of the first feedback update.

## Where the time went

**The opening took 8 min 30 s. The first update was still pricing congestion at the ten-minute target.** The original diagnostic ran without a timeout. It was stopped during the revised market calculation. The last completed checkpoint was 34 min 42 s into the run. The totals below exclude all work after that checkpoint.

The first table groups disjoint stages. Labour includes the wage auction, road checks and retries inside labour clearing. Remaining work includes preliminary assignments, market setup and other smaller tasks. Work routing includes building outward and return detours for the first update and updating commute costs. Later updates reuse the trees. The interruption prevented a separate measurement of detour construction. All times are elapsed seconds on the calculation thread.

| Stage | Time (s) | Share of measured time |
| --- | ---: | ---: |
| Adaptive work routes, including initial detours | 1,062.22 | 51.0% |
| Congestion pricing with spillback | 296.97 | 14.3% |
| Shopping road capacity checks | 203.98 | 9.8% |
| Labour market | 160.91 | 7.7% |
| Observing assigned route shares and delays | 120.71 | 5.8% |
| Updating expectations and shopping costs | 91.68 | 4.4% |
| Initial free-flow route compilation | 89.92 | 4.3% |
| Remaining opening work | 49.06 | 2.4% |
| Retail visit allocation | 6.36 | 0.3% |
| Total through work routes | 2,081.82 | 100% |

**Prioritize adaptive work routing.** Measure detour search separately from the cost sweeps. Even eliminating this entire stage would leave about 17 minutes of measured work. Shopping road checks are another promising target. Accumulating shopping loads took 125.83 s and assigning capacity along paths took 76.79 s. Choosing shops took only 6.36 s in the main market.

The opening finished at 510.235 s at the start of feedback. The next four cumulative checkpoints were 807.202 s after pricing, 927.916 s after route observations, 1,019.595 s after expectations and 2,081.815 s after work routing. These differences include logging overhead. The ranking covers only completed stages. The revised market, later rounds and final review have no measured times here.

## Profiler detail

The second table breaks down the opening alone. Each row excludes its children. Rounding can affect the final digit.

| Stage | Opening (s) |
| --- | ---: |
| shopping road loads | 125.83 |
| shopping path grants | 76.79 |
| work proposals | 48.27 |
| route choices | 27.61 |
| route sort | 26.48 |
| refill grants and reload | 26.01 |
| district proposals | 25.54 |
| route search | 18.55 |
| refill requests | 12.59 |
| direct trees | 12.31 |
| corridor limits | 7.69 |
| refill commit | 7.67 |
| accessibility catchments | 6.72 |
| retention | 6.62 |
| district acceptance | 5.76 |
| Other stages | 75.77 |
| Total | 510.23 |

## What changed

- Build the workplace districts once from free-flow access on the adaptive grid. Maps with 1,500 or fewer simulation sites keep individual bids. Above that size, aim for 1,500 districts. Leave more if the pairwise limits of four block widths and ten minutes each way prevent further merges.
- Retain the initial sample of 64 offers. Pool compatible vacancies during the first dense completion pass. For a given home, every open member must qualify and the spread of daily commutes must be at most 300 seconds. Preserve the 5,400-second inclusive round-trip budget, tier, sector, wage and pay limits. Split accepted quantities back to actual jobs before road checks. Local assignments and road demand can change. See the [employment rules](../../../docs/simulation/systems/employment.md).
- Invalidate old travel expectations when the bidding policy changes. This leaves saved history intact. The opening produced 24,410,452 pay-accepted contracts and 19,956,473 refill requests, matching the prototype's counts.
- GP-172 addresses a failure in the first attempt at interval 32. Reducing a path grant on a later road left an earlier road over supply by 1.0232e-12. The solver now rechecks and reduces actual grants in bounded passes before committing. The supply and storage tolerances remain 1e-12 and 1e-10. The interrupted run is excluded from both tables.

## Measurement record

One cold Release run on .NET 8.0.34 x64, single-threaded, based on `a40efef` with local changes. The LA save contains 12,726 blocks. The adaptive grid produced 5,638 sites and 1,500 employment districts. The graph contained 47,962 nodes and 122,490 directed links. The estimator used 144 intervals of 600 seconds.

Timing begins at the snapshot and the reported interval ends after work routing. It includes profiling, progress output, runtime warmup and garbage collection. It excludes compilation, copying the inputs, the 16.97 s load, Godot, disk publication and any subsequent simulation stages. The process working set was 4,613.5 MB at the start of feedback. Peak working set and final allocation counters were unavailable after interruption.

This run stopped before completing the revised assignment, convergence evaluation, final independent commute review, census, housing, development or commit. Later rounds can have different workloads. Final settlement, queues, unmet demand, empirical accuracy and full-turn duration remain unmeasured. These are planning estimates. No physical journeys were loaded. No saved turn was advanced.

### SHA-256 digests

- Model and IO sources `7ef21beee0d06d78ade2ec194b0c66f3c669717e6f8b3c43df3b03620b9950e5`
- Benchmark DLL `6BA7BFD6D708850310CDCE8C43B0EC8D57C21EC42317813CDD6C0293AB480750`
- City `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664`
- Library `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`

## Reproduce

Run from the repository root with the same save and library. The diagnostic now requests cancellation after 600 seconds of elapsed time from the snapshot or stops after the first audit, whichever comes first. This limits new LA runs to the early part of the measurements above. The original longer run predates this guard. Cancellation is cooperative. A timeout returns code 3 and the profiler labels the result incomplete. The opening report requires a completed opening. With two snapshots the phase report labels a partial update separately.

```powershell
python tools/la-preview/benchmark/run.py --first-update data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json | Out-File -Encoding utf8 tools/la-preview/out/first-update.log
python tools/la-preview/benchmark/rank_stages.py tools/la-preview/out/first-update.log --phases
python tools/la-preview/benchmark/rank_stages.py tools/la-preview/out/first-update.log --opening-only --top 15
```
