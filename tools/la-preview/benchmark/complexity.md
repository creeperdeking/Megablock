# Los Angeles computational cost study

14 December 2026 · [Reproduce](README.md) · [Previous memory study](storage.md)

**The full LA turn still exceeds the 600-second target.** The [checked run](#checked-run-after-the-file-lifetime-fix) reached the fifth parking-adjusted qualification tier on all 12,726 blocks before cancellation. All measurements here use fractional hiring with spillback and adaptive routes, live development, shopping feedback, paused demography and the existing 30-update limit. One price covers 144 ten-minute bins. No gameplay settings were changed.

## What changed

- [DestinationSearch](../../../src/Model/DestinationSearch.cs) builds a contiguous list of open incoming roads once. Repeated reverse searches use reusable time buckets instead of heap operations for every relaxation. A node improved within the current bucket can run again. The last bucket accepts arbitrarily long paths. The 16-second grouping affects processing order only. Distances, the final comparison sort, route ties, policy sweep order and probabilities retain double precision. This is a label-correcting search, with no claim of linear worst-case time.
- [TravelTable](../../../src/Model/TravelTable.cs) reads complete rows or transposes 64 columns at a time for sequential sweeps. Gate minima already used to build the route policy supply the directed times. The opposite direction still has its own cost. Parking and repricing use independent writable copies.
- [NeutralOffers](../../../src/Model/NeutralOffers.cs) screens each home against sites with jobs once per frozen neutral assignment. It saves the ordered eligible sites and the exact exponential decay, with a temporary file on large maps. For H homes, J job sites and E eligible pairs, this replaces repeated H × J eligibility and exponential evaluations with at most H × J once, then scans the eligible rows. Dense cases are still quadratic. Remaining workers, openings, demand totals, acceptance and exchanges are recalculated per tier. A different price matrix gets a different index.
- Allocation passes for priced hiring and shopping filter vacancies once per pass in original slot order. No cached neutral offer is reused for priced hiring, shopping, or the next feedback round. The 5,400-second inclusive work budget still applies to the combined journey.

## Measurement boundaries

The active opening and its named slot both have SHA256 `2AE56A628D6CB2F7B3466C90B72A61CAB760D80A59DEA540893150006DB7D177`. Roads, templates and zones together have SHA256 `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`. The district after clipping has SHA256 `431CACA51D68A8A9B1EC262D5C4E5D8B72822CC2066F7A6429DB45FC04EF9A5D`.

Each run used a fresh .NET 8.0.34 Release process and a scratch copy. The calculation timer starts at snapshot creation and includes the in-memory commit when reached. It excludes compilation, load, Godot, UI, turn archiving and disk save. Cancellation is cooperative. Cumulative managed allocations include reclaimed memory. Peak process working set includes mapped pages and loading. Runs are single observations on a shared machine. Builds and tests overlapped part of the full-map routing run.

## Full opening

The earlier compact run and the first optimization pass used the same 47,273 nodes and 120,674 links. Times below are cumulative seconds from the start unless labelled as intervals.

| Checkpoint | [Earlier run](storage.md) | First optimization pass |
|---|---:|---:|
| Route compilation interval | 367.40 | 250.49 |
| Routes complete | 373.16 | 257.45 |
| Departures and parking complete | 376.14 | 261.65 |
| First tier initial offers | 402.05 | 267.39 |
| Third tier initial offers | 507.29 | 291.60 |
| First free-flow assignment complete | Not reached | 378.70 |
| Work network complete | Not reached | 519.63 |

The first pass reached the fifth free-flow tier at 338.68 seconds. Each of the first five tiers generated 49,310,687 initial offers. The first three tiers also reproduced the earlier second-pass counts of 7,198,360, 4,980,919 and 1,336,688. The run stopped during the parking-adjusted assignment at 600.26 seconds, before the first price. Peak working set reached 6,922.9 MB and cumulative managed allocation reached 28,106 MB. The old run stopped earlier in the algorithm, at 3,943.7 MB peak and 13,964.6 MB cumulative. These are different endpoints.

One observation needed a separate check. This first run logged 87,487,783 first-pass offers after parking. Under an unchanged first-tier supply and nonnegative parking costs the count cannot increase. Treat the affected offer counts and downstream totals in that run as unreliable. The benchmark now supports `--audit-opening` to check this directly.

## Follow-up

After that run, the working tree gained the following optimizations.

- [AssignmentRows](../../../src/Model/AssignmentRows.cs) uses a binary search during exchanges on ordered rows. Switching between two people no longer requires rebuilding an entire destination lookup when both rows are ordered. Out-of-order additions and wage-ordered rows keep the original lookup and donor order.
- [WorkTree](../../../src/Model/WorkTree.cs) writes packed roads and entry indices in batches. [AccessRoutes](../../../src/Model/AccessRoutes.cs) reuses the construction buffers across destinations. Market and wage sweeps read the two frozen cost rows once per home.
- [CorridorBudget](../../../src/Model/CorridorBudget.cs) now traces the direct and detour branches when finding tightest road grants and reuses them to add accepted load. It keeps only the current pair's two directions. It still applies the tighter leg to both directions and adds contributions in the original order. This last change concerns feedback, after the stages reached by the full-map runs.

The next two diagnostic runs found 58,626,494 and 71,633,564 eligible first-tier pairs when revisiting the same free-flow state after network setup. Both exceeded the 49,310,687 generated earlier. The second run also checked all first-tier destinations and weights when generated and confirmed the original count. The later readings disagreed across identical inputs. Both diagnostics stopped on the mismatch.

The temporary file underlying each memory-mapped view had been marked for deletion on close and closed immediately after mapping. [TravelTable](../../../src/Model/TravelTable.cs) now retains that file handle for the lifetime of the view, including transposed and shared views and packed trees. The discrepancy disappeared in the next run. This is evidence for a storage lifetime problem. There was no OS-level paging trace to prove the precise mechanism.

### Checked run after the file lifetime fix

Model and IO SHA256 `1002fa9fe630208e6d3324af3b0a7d562111542fe6f1a35fb6becb886e253fc7`. This run used `--ten-minutes --audit-opening`. It includes the cost of the extra checks. The SHA256 of the entire free table was `DB7C426FE179A8E77138B1EA7E9969800674B8D4A945B62564928B8C8B79AADA` after screening, free employment assignment, network setup and parking calculations. The audit checked both parking increments on all 161,951,076 pairs. Independent enumeration and the actual first proposal pass agreed on 49,310,687 free offers and 48,198,015 with parking. Per-home checks also agreed on the exact ordered sites and weights. These are potential first-tier offers, not people hired or jobs created.

| Checkpoint | Cumulative seconds |
|---|---:|
| All routes complete | 202.62 |
| Departures and parking complete | 205.67 |
| Free-flow assignment complete | 339.59 |
| Directional work network ready | 443.96 |
| Parking-adjusted first-tier offers checked | 498.93 |

The last run reached the fifth parking-adjusted qualification tier at 586.45 seconds. The 600-second cancellation request took effect at 602.86 seconds during the opening assignment. There were 38 allocation passes with 515,434,402 proposals. Offer generation including direct checks took 83.87 seconds, acceptance 28.16 seconds, and the parking audit 19.07 seconds. Those intervals overlap the checkpoints above. Peak working set was 7,349.3 MB and cumulative managed allocation was 25,080.3 MB. This run got further than the previous memory study and used more memory at its peak.

**Decision.** The active model still misses the ten-minute target. No full-map run reached the first traffic price. Metropolitan queues, held, deferred and residual demand, shopping shortfalls, employment, settlement and development outcomes remain unmeasured. These are planning estimates, with no physical loading or empirical validation. The district results below are separate.

A next investigation should measure which opening outputs are actually read by the game and turn archive, then look for exact ways to avoid duplicate work between the free and parking-adjusted assignments. The two sets of eligible pairs differ. Reusing the same hires would change the simulation. The large number of positive offers also limits what faster lookups alone can achieve. Any proposed pruning or aggregation that changes the set of job choices needs its own gameplay decision and outcome checks.

## Completed district and checks

Before the backing file fix, the isolated 253-block district completed once in 110.78 seconds before the bid traversal change and once in 107.93 seconds with it, including the opening cost audit in the second run. The earlier memory-study run took 106.96 seconds. There is no demonstrated district-wide speedup over the memory study. The measured bid and road-load interval fell from 49.57 to 46.79 seconds. The final district run allocated 6,797.7 MB cumulatively and peaked at 637.0 MB working set.

Both runs reached 2021 after 30 updates and 31 prices. They remained unsettled. Both reproduced the earlier 1,148 allocation passes and 39,019,384 proposals, 1.8354653798366481 × 10⁻⁹ estimated vehicles queued and outstanding, zero held, zero residual offers, zero deferred gate demand and 114,029.67519235704 unmet shopping visits. On this district, both opening offer counts and their independent checks were 60,467. Removing the rest of the city changes travel and competition. These results cannot stand in for metropolitan outcomes.

The game build and 32 selected regression tests passed. [ComplexityTests](../../../tests/ComplexityTests.cs) compares every node label on a directed fixture with the original heap search, checks mapped reverse-view stripes, and compares changing-tier offers with direct enumeration. The test set includes cutoff, disconnection, donor, shared-road, archive and storage checks. A separate local comparison against `5faef4912e85df0528e9818e1d89de64b2d7df0a` reproduced the 25-block developing turn's five fingerprints for the committed city, growth, hiring, shopping and costs.

Working tree model and IO SHA256 digests, in order of implementation, are `f60f6d6231aaef1f8b15513b332d56acc17f870ae8b109567797647caca92657` (first optimization pass), `7d78250bcc6c942d891cb69dac4e7262fe77f3c32649a67fe43fcc757ed95f45` (batched trees and ordered exchanges), and `3748f8e18ef90ae5dd1af8d90925a1c5549ef85a21b9c29fcefb5e7058f2e5b7` (bid traversal change). The digest excludes the benchmark's inserted diagnostics. Logs are local under `tools/la-preview/out`.
