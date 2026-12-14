# Los Angeles shopping allocation

14 December 2026 · [Run the benchmarks](README.md) · [Previous measurements](employment.md)

## Which information survives each pass?

[Market](../../../src/Model/Market.cs) needs customer totals to set initial prices and variety when no previous economy exists. The old calculation built and sorted the full list of visits from every home and discarded those lists immediately. Subsequent allocations, including the first priced allocation, need those lists for road admission, travel times, baskets and feedback.

[ShoppingAllocation](../../../src/Model/ShoppingAllocation.cs) uses the same capacity rule in both cases. Every pass freezes visits left per home and slots left per shop. Each home splits its demand in proportion to capacity weighted by travel time and shop benefit. Each oversubscribed shop grants the same fraction of each proposal. Shop access requires a valid return leg. The employment budget applies only to work.

The allocator retains the two margins, the ordered open shops, one weight sum per home and one grant fraction per shop for each pass. It reads both directions in rows and recomputes each proposal from those values to debit the margins in their original order. This avoids buffering millions of proposals on disk. Subtracting a single aggregate grant per shop could change the last few bits and affect later passes.

A final sweep merges repeated grants per home and shop in pass order before counting customers. Sorting can be skipped during initialization since each store appears once per home and sees the same sequence of additions. Priced allocations still sort in the original order and pass every positive trip to the existing road calculation. Parking losses, unavailable capacity, numerical residuals and subsequent denials remain separate. The cost tables and staffing can change between calls. No proposals survive across calls.

For H homes, S stores and P passes, the retained allocation scratch is proportional to P × (H + S), plus one row and the travel readers. P is bounded by the existing 48-pass limit. The travel tables, priced trip lists and road admission data are separate. Dense proposal work still scales as H × S per pass. Recomputing exponential weights trades arithmetic for less storage and fewer random reads. There is no distance truncation or sampling.

## Verification

[ShoppingAllocationTests](../../../tests/ShoppingAllocationTests.cs) uses the previous buffered allocation as an exact reference. It checks customer totals, assigned visits, unused capacity, unmet visits, residuals and the order and amounts of priced trips. Cases include transposed and file-backed costs, disconnected or unknown legs, equal shares, underflow, absent capacity and repeated offers. A return connection to five slots must recover all five unmet visits even though the round trip is 6,000 seconds.

## Measurements

### Full LA opening

The 12,726-block LA save produced 118,754,451 neutral shopping proposals in each version. The first pass had 97,075,603 offers and the second had 21,267,764. The counts include smaller subsequent passes. The old run stopped during market setup. Its probes had already recorded proposal generation, acceptance and row finalization. We can compare these completed substeps by subtracting the cumulative allocation timers at the end of opening employment from those after shopping.

| Opening shopping work | Buffered | Streamed |
|---|---:|---:|
| Proposal generation | 29.08 s | 4.17 s |
| Capacity grants | 14.14 s | 4.72 s |
| Finalize rows | 10.53 s | 4.62 s |
| Sum of timed substeps | 53.76 s | 13.51 s |

The streamed final sweep includes validation and adding up customers. The old finalization timer excluded the subsequent visit validation and customer sums. The new whole neutral allocation checkpoint took **13.53 seconds**. The first proposal pass ended with 970 MB on the managed heap compared with 2,558 MB in the previous run. These figures include other live objects and depend on collection timing.

**The full turn still exceeds the 600-second target.** The new run finished routing and parking at 234.70 s, free-flow employment at 333.10 s, network setup at 451.91 s and opening employment at 533.73 s. Initial shopping costs took 12.67 s. The remaining market setup after shopping took 13.50 s. At 573.44 s the first wage-based employment allocation could start. It proposed 56,090,624 offers in the first tier before cancellation at 600.06 s. No feedback price or full-city outcome was computed. Metropolitan unmet visits, queues, held, outstanding, deferred and residual demand and convergence remain unknown.

Peak process working set rose from 7,020 to 7,852 MB and cumulative managed allocation from 10,030 to 12,186 MB across the two differently completed runs. The later run reached priced hiring, with 4,365 MB on the managed heap at that point. Avoid inferring a whole-turn memory reduction from the opening savings. The largest completed intervals were routing (227 s) and work network setup (119 s). Priced hiring and road bids still need metropolitan profiling.

### Matched input comparison

The standalone `--shopping-kernel` run used 3,072 synthetic sites with 2,304 open shops, asymmetric mapped costs and fixed supplies. In one Release process it ran each pair three times, reversing order on the second repeat. The timings include allocation and customer aggregation and exclude cost-table creation, comparison, road admission and forecasting. The table shows medians and cumulative managed allocations per invocation. Both versions use the same allocation rule.

| Case | Offers per call | Buffered | Streamed | Buffered MB | Streamed MB |
|---|---:|---:|---:|---:|---:|
| Opening totals | 12,466,176 | 4.065 s | 1.233 s | 139.08 | 0.54 |
| Priced trips | 13,885,440 | 4.839 s | 1.632 s | 143.26 | 113.98 |

Every visit margin and every priced trip matched exactly. The priced case retains all 7,077,888 final home–shop entries. Synthetic results isolate the algorithm and do not predict a full LA round.

### Completed district and regression checks

The 253-block district completed in 91.01 seconds versus 87.68 seconds in the previous run. Total priced shopping allocation fell from 0.388 to 0.304 seconds. Processing road bids and loads remained the largest interval at 38.63 seconds. Managed allocations were 5,118 MB cumulatively and peak working set was 628 MB. The district excludes outside opportunities and trips and does not establish a whole-turn speedup.

Both runs reached 2021 with 30 updates and 31 prices, still unsettled. They matched at 1,148 allocation passes, 39,019,384 proposals, 114,029.67519235704 unmet shopping visits, 1.8354653798366481 × 10⁻⁹ estimated vehicles queued and outstanding, zero held, zero residual offers and zero deferred gate demand. The opening audit found 60,467 highest-tier offers both before and after parking. It checked all 64,009 parking pairs.

The game built with no errors or warnings. All 48 selected tests passed, including shopping, return-road capacity, storage, employment, pay and corridor checks. A local comparison of the 25-block reference city with revision `5faef4912e85df0528e9818e1d89de64b2d7df0a` matched both the first developing turn (eight updates) and the next with prior prices (seven updates). The [fingerprints](../../../tests/OutcomeFingerprint.cs) cover city state, development, hiring, shopping and directed costs, excluding elapsed time and the parameter record. Free-flow employment and both opportunity catchments also matched.

### Scope and inputs

City measurements used one fresh .NET 8.0.34 Release run per case with fractional hiring, spillback, adaptive routes, live shopping feedback, paused demography and 144 ten-minute bins. The district used `--district --audit-opening` and the full map used `--ten-minutes`. The timer covers snapshot creation through in-memory commit or cancellation. Build, loading, UI, archiving and disk saves are excluded. Test compilation overlapped part of the full routing stage. Machine load, paging and collection timing can vary. These are planning estimates with no physical vehicle loading. Independent empirical accuracy is unmeasured.

| SHA256 | Value |
|---|---|
| City | `2AE56A628D6CB2F7B3466C90B72A61CAB760D80A59DEA540893150006DB7D177` |
| Library | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| Clipped district | `431CACA51D68A8A9B1EC262D5C4E5D8B72822CC2066F7A6429DB45FC04EF9A5D` |
| Model and IO before | `91a6ef993f549876d904fea679dc9fc9a8579a76a614ea8cfd4ae0b0a9f73d34` |
| Model and IO after | `ccfc565d39acc38894fd3f80130680074ac8fd9575113d14e19a52ad4ee13b09` |

The runner hashes source files before adding timing probes to disposable copies. Local logs in `tools/la-preview/out` include `shopping-full.log`, `shopping-district.log`, `shopping-kernel.log` and the earlier `employment-full.log` and `employment-district.log`.
