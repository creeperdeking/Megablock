# GP-164 ? Grouped wage bids and road refills

The live developing turn still uses fractional hiring, spillback, adaptive routing and shopping feedback. These changes reduce temporary records and repeated grant calculations. Every positive bid still contributes to demand. No minimum bid, destination cap, shortened commute budget or new behavioural assumption.

## What changes

* In a repeat wage pass, a contiguous range in willingness order already has a common amount of labour and sum of gravity weights. Instead of storing or spilling one proposal record per slot, keep the boundaries, room and weight for each range. Freeze openings before any grant. Once all homes have contributed to demand, replay the exact expression `room * ((openings[slot] * decay) / weight)` in the same order, then multiply by the acceptance factor. Earlier workers' awards cannot alter another home's wage ledger. Never use live vacancies to reconstruct a bid.
* Store at most 16 ranges per home. A more fragmented row reconstructs the original ranges from frozen openings and its own still-untouched bookings at acceptance. This is a memory bound, independent of which workers qualify. New allocations and road retries still establish new offers. Unpriced repeat allocations retain their existing buffer.
* Workplaces with several slots at the same home and site use the same directional grant. Compute it once for that pair within a batch. Keep all original slots when adding loads, reloading the amounts that passed both peaks, releasing cuts and reconciling pay. A direct tree used by both peaks needs one minimum calculation when link grants are identical. Detour trees and the shares activating them remain directional.
* After a refill, check both peak constraints on roads with an increment. No other road can change its remaining room under frozen service. Propagate both availability bits together along shared suffixes. The initial all-tier grant stays separate from the batch grant. Rebuild the masks on each new initial check.

This preserves the number and order of labour-market passes, including the second refill when required. An aggregate reservation or payroll calculation would need a separate design and validation decision. The independent corridor audit still applies.

## Matched district results

Working tree based on `a40efef`. Single synchronous .NET 8.0.34 x64 Release runs, 144 daily bins of 600 seconds. Cold start from a copied city. Time from snapshot through in-memory commit or cancellation. Exclude compilation, input load, fingerprint serialization, UI and history writes. Cumulative managed allocations include short-lived work. Peak working set includes input load. No edits to the player's save. The [GP-163 comparison](sparse-employment.md) used the same city, template library, district selection and live method.

One dense district turn with 253 placements and 298 quadtree areas per revision. Both produced the same outcome hash across all 30 updates and remained unsettled. Both reported 399,715.345 employed, 1,341.10 s mean daily commute, 158,789.766 served visits and 113,505.667 unmet visits. Held, residual and deferred demand were zero. Estimated queued and outstanding demand were each below 2e-9. These are planning estimates. No empirical or physical journey validation.

| Dense measure | GP-163 | GP-164 |
|---|---:|---:|
| Work offers | 59,816,066 | 59,816,066 |
| Repeat wage offers | 3,315,745 individual records inferred from matched run | 40,916 stored ranges for 3,315,745 offers |
| Road batches / retries | 285 / 130 | 285 / 130 |
| Refill requests | 32,683,837 | 32,683,837 |
| Managed allocation in work proposals | 1,111.25 MB | 951.21 MB |
| Cumulative managed allocation | 7,968.5 MB | 7,810.5 MB |
| Peak process memory | 629.6 MB | 634.4 MB |
| Refill commit time | 1.20 s | 1.12 s |
| Whole turn | 93.78 s | 138.12 s |

The new run shared 56,091 direct tree folds. It evaluated 28,239,594 directional home/workplace grants in constrained batches. The number of all requests includes unconstrained batches that never evaluate a grant, so doubling the request count is not a matched baseline for that metric. No repeat row needed reconstruction on this crop. Grouping reduced the count of stored repeat records by 98.8%. Record count and byte reduction are different metrics.

The wall time regressed in this comparison. Unmodified stages were also slower, including reservation pay (10.62 to 14.76 s) and retention (15.21 to 22.19 s). A single pair of runs cannot isolate the cause. No evidence of a whole-turn speedup or a lower process memory peak on this district.

## Los Angeles 2019

One guarded run on the full map with 12,726 placements and 5,638 simulation areas. The ten-minute cutoff interrupted the second constrained tier at 600.30 s. The previous run finished two constrained tiers by its cutoff. Neither reached the first feedback update. Final city outcomes, convergence, queues, held, stranded, deferred and unmet demand remain unmeasured for the metro.

| Matched milestone | Previous seconds | Grouped seconds |
|---|---:|---:|
| Through graph and shortest paths | 93.14 | 164.43 |
| Through market setup | 128.27 | 218.29 |
| Five initial payrolls after market setup | 124.34 | 142.62 |
| Joint capacity check and first constrained tier after initial payrolls | 121.05 | 220.12 |
| Total through first constrained payroll | 373.66 | 581.02 |

Cumulative proposal counts matched at each completed payroll, including 388,143,244 at the fifth and 460,469,567 at the sixth (includes shopping). The following figures describe the work done by the new build up to cancellation.

* The allocator processed 101,543,311 repeat wage offers using 246,180 stored ranges and 25 on-demand row reconstructions. This avoids the temporary file stream for those offers. It still visits the weighted slots when summing demand and accepting grants.
* The first constrained tier made two batches including one retry. Both needed grant calculations. For 41,965,003 slot requests the new code computed 57,725,680 directional pair grants instead of 83,930,006 separate slot legs, 31.2% fewer. It shared 9,799 direct tree folds. It still reloaded the awarded quantities and checked remaining room.
* The two refills took 24.84 s for request loads, 0.02 s for limits, 34.91 s for grants and reload and 3.66 s for commit. Initial publication of remaining road room took 1.38 s compared with 5.18 s previously. Work proposals still cost 96.83 s, retention 69.88 s, reservation pay 43.00 s and work acceptance 15.02 s. These stage totals cover different portions of the calculation than in the previous run.
* Cumulative allocation was 24,163 MB and peak working set 5,451 MB. Available commit before loading was 5.26 GiB compared with 8.28 GiB previously. The workloads at cancellation differ. Do not extrapolate memory savings, a full turn time or a machine-independent speed ratio from these runs.

This pass reduced the representation cost of fractional offers and repeated grant work. It did not reduce the number of positive contracts that enter wage sorting, retention, payroll and later matching. A policy that deliberately limits that set would change the economic allocation and needs separate evaluation.

## Reproduce

Run separately from the project root. Fingerprint only the district.

```powershell
python tools/la-preview/benchmark/run.py --district --fingerprint data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
python tools/la-preview/benchmark/run.py --ten-minutes data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~CompactBidTests|FullyQualifiedName~SharedRouteTests|FullyQualifiedName~BidOptimizationTests|FullyQualifiedName~TurnPipelineTests|FullyQualifiedName~TurnStorageTests"
```

Local timing logs are `tools/la-preview/out/compact/{dense,full}.log` and `tools/la-preview/out/sparse/{final,full}.log`.

| Input or result | SHA-256 |
|---|---|
| City | 76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664 |
| Library | 35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3 |
| Dense district | C54D47ABBE88A3727E00C5F5D0BC52A08589B0FA56F52ED7F33CAB37E4D63DE3 |
| Previous Model and Io | 33171e74bf2b123b3c42fb646ab652a09adea6192dea5b374571ea1ec8d7710e |
| Grouped Model and Io | b6642732ccb436087d68efcf50f7ed0e84653d037f1f678f91207e82b45e470f |
| Dense outcome, both runs | 09F3C6247D24AD0BFC2EDD9DACA647724F27193B685F5B58DCA449B7C25D6C68 |
