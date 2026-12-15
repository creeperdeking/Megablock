# Wage bids, job exchanges and road capacity

14 December 2026 · [Reproduce the benchmark](README.md) · [Earlier LA run](routing.md)

## What is frozen?

[Market](../../../src/Model/Market.cs) opens office and ordinary offers separately in each qualification tier. The pay pool and travel expectations remain fixed during one call to [AllocateCapacity](../../../src/Model/TrafficDemand.cs). The number of open slots can only fall. Once a slot is excluded by access, willingness, a price bracket or a zero weight, it cannot become a positive proposal later in the same call. Even a weight that underflows cannot recover with less capacity.

[PayBids](../../../src/Model/PayBids.cs) now keeps the willingness limit, bookings and exponential travel weight together for offers encountered by each home. One integer per potential slot locates an offer in that row. The first pass sorts by willingness and slot ID. Later passes multiply the same exponential by the **remaining** vacancies and recalculate every cumulative limit on spending the worker pool. The proposal and acceptance order stays fixed. A retry after a road cut rebuilds the candidate set, even when it uses the same ledger of bookings. Retained and priority offers remain protected. The final [wage check](../../../src/Model/ReservationWages.cs) still audits every hire in increasing net pay order with the original row index as the tiebreaker.

[Job exchanges](../../../src/Model/WorkAccess.cs) wait to build donor lists until an unmatched home lacks a direct option. An existing wage offer already has a slot index. Using it to locate the [accepted assignment](../../../src/Model/AssignmentRows.cs) avoids rebuilding a full row index each time the search switches between a donor and the waiting home. The remaining room for a known offer can also be found at the end of its tied group using the current row's cumulative bounds. A new hire invalidates those bounds. A swap to a lower wage still tests the affected interval of willingness limits. Only original hires can donate. The search still permits just one exchange and ranks equal costs by slot ID.

## Road checks

[CorridorBudget](../../../src/Model/CorridorBudget.cs) continues to reserve both directions and to apply the tighter grant over all branches carrying work. It reloads accepted work in the original order before computing spare capacity. The timing probes split requests, the actual service inequalities, the grant and reload sweep and the final additions to committed usage. Add those four intervals to compare with the former combined refill time. Recomputing open roads and reviewing rejected offers are timed separately.

On managed maps [WorkDirection](../../../src/Model/WorkDirection.cs) can reuse contiguous road lists for the direct and alternate branches of each destination. It builds these on demand within a 16 MiB road and offset array budget per direction, falling back to following existing suffixes when full. A rebuilt detour drops the old list. Shares, limits and loads are always read afresh.

For large maps, [WorkTree](../../../src/Model/WorkTree.cs) keeps compact mapped trees. Return bids for a home repeatedly use the same destination. After 16 nonempty lookups the return reader copies that tree's steps in one sequential read. Each branch retains one scratch buffer, replaced when a different tree becomes hot. Outbound bids still follow mapped suffixes. Neither strategy stores all LA paths. The number of road additions still depends on the total length of the bid paths.

## Hiring history and memory

The first full run with the faster allocator completed two priced tiers but the Windows available commit guard stopped the third at 559.10 s. It reached 858,746,122 proposals. Cumulative managed allocations reached 27,615 MB and the peak process working set was 9,124 MB. Keeping both a separate editable history of every skill tier and a second set of reporting rows in memory was particularly expensive on this dense opening.

The large-map path now writes inactive rows to temporary [WorkRowFile](../../../src/Model/WorkRowFile.cs) files. During the initial assignment each tier keeps references to the original slot arrays through the final pay audit. The audit updates those arrays before filtering zero grants. The tier stores these rows before [Market](../../../src/Model/Market.cs) merges slots into sites. Later clearing and feedback can restore the active tier with the original slot order and double-precision amounts. Live price brackets, including dormant entries, stay in memory with their row and position. [BehaviourSample](../../../src/Model/BehaviourReport.cs) records the separate merged workplace rows for household reporting using the same file format. These files are local to the solve, are deleted on close and do not enter the save. This trades disk traffic and space for lower retained managed memory. The reservation pay timer now includes writing the tier's history.

## Correctness checks

[BidOptimizationTests](../../../tests/BidOptimizationTests.cs) requires a fresh candidate set after a capacity cut and only one cost evaluation per slot during repeated bidding in the same allocation. It compares wage room to a direct prefix scan and tests a five-worker exchange in which the first donor can move only two workers. Two road branches share an approach. A quarter grant on the detour must constrain the whole hire, including the direct branch. The test verifies both managed and mapped storage and checks that replacing the detour invalidates the cached road sequence.

A local deterministic comparison with revision `5faef4912e85df0528e9818e1d89de64b2d7df0a` used 101 synthetic wage markets, including a 1,024-home, 1,200-slot case. It exercised priority, equal pay limits, inaccessible offers, multiple passes and transfers. In 56 cases transfers recovered workers. The serialized allocations, including 604,181 accepted pairs, both margins, residuals and recovered workers, had the same SHA256 in both builds (`6B398D16BA5AB68DDB3368E75E8F0F45ECBE359CEF4BD51D542645C9D607FBBA`). This comparison covers the allocation algorithm alone, before the new storage step. The runner is local under `tools/la-preview/out/bid-parity`.

The return direction now writes the home-by-job offer amounts once in home order. Both directions use those same amounts. Morning destinations read columns in stripes of 64, evening destinations read complete rows, and neither sweep changes the order of sums. Reloads overwrite every row, including empty ones. This replaces two full clears and two scattered writes per pair. For the live method, the two legs and the shared offer value together occupy eleven doubles per home/job pair, down from twelve. The separate reservation controls keep their own per-leg bookings. A rectangular two-home, 69-job test crosses the stripe boundary and requires identical road totals in each direction after clearing a home, in both storage modes. Offer generation and the work cost tally now check cancellation between homes.

## Measurements

One fresh .NET 8.0.34 x64 Release process per case on Windows. The source is based on `5faef4912e85df0528e9818e1d89de64b2d7df0a` with local changes. Each city run uses Fractional + spillback + adaptive routes, live development, shopping feedback, paused demography and 144 bins of 600 seconds. Cold start, 30 updates allowed. Elapsed time starts before the turn snapshot and ends after the in-memory commit or cancellation. Compilation, input loading, UI, archiving and saving are excluded. The tests use copies. No time extrapolation from the district. Machine load, file caching and paging vary across runs. Cumulative allocation measures churn. The process working set includes resident mapped pages.

### Full Los Angeles, 12,726 blocks

The earlier [routing study](routing.md) finished one opening wage tier before the ten-minute limit. After the hiring, exchange and file changes all five reached payroll at 590.71 s. The first tier covers 112,904,214 proposals in both versions. The following are differences of cumulative allocation clocks since the opening shopping allocation. The earlier run stopped before another proposal pass finished. These nested times exclude applicant setup, the pay audit and payroll.

| First wage tier | Before (s) | With tier files (s) | Final (s) |
| --- | ---: | ---: | ---: |
| Generate proposals | 47.40 | 27.46 | 25.76 |
| Accept proposals | 4.37 | 6.99 | 4.13 |
| Exchange jobs | 33.65 | 8.37 | 7.14 |
| Finalize rows | 5.59 | 5.18 | 5.24 |
| Combined | 91.00 | 47.99 | 42.27 |

The acceptance time varied between runs. On the final build the four measured intervals together fell about 54% against the baseline. The first reservation pay audit including history storage took 10.64 s compared with 14.93 s previously. The time before priced bids also varied substantially, so timings from single runs cannot isolate the effect of each change. In the first run with tier files the five tiers together added 516,202,666 wage proposals, with 1,150,391,519 total proposals through opening payroll in 78 passes. The managed heap at the second payroll was 2,502 MB compared with about 6,100 MB without tier files. Free RAM at launch also differed (5.95 versus 3.65 GiB).

That run requested cancellation at 600 s but returned at 848.96 s. Its last interval of 258.26 s included work after the fifth payroll before cancellation was observed. It does not isolate a complete road grant. Peak working set reached 8,764 MB and cumulative managed allocation reached 45,487 MB. This motivated the single offer table, finer road timing probes and cancellation checks described above.

**The final full-city run did not meet the 600 s target.** It finished bidding and exchanges for all five tiers at 587.78 s and stopped at 600.11 s in the fifth reservation pay and history interval. The four earlier tiers had finished payroll. It reached the same 1,150,391,519 proposals and 78 passes, allocated 43,939 MB cumulatively and peaked at 8,201 MB working set. Because the cutoff came earlier in the algorithm, this run cannot measure full-city road performance or verify cancellation during that phase. No full-city congestion price, feedback outcome, remaining queues, deferred demand or unmet shopping total is available.

Market setup finished at 296.21 s. Graph and shortest paths took 166.41 s, free assignment 42.86 s and opening assignment 37.06 s. After setup, the five hiring intervals took 207.51 s and the first four reservation pay intervals took 56.50 s. The next performance question is how to reduce the hundreds of millions of home-to-job offers evaluated and retained across tiers. Any change must keep unassigned opportunities measurable and preserve the round-trip eligibility rule, worker and slot margins, wage limits and road checks.

### Completed district turn

The same 253 blocks, 30 sections and 28 exits were isolated in both `--district --audit-opening` runs. The test removes trips across the crop. Both runs checked all 64,009 parking pairs and found 60,467 highest-tier offers. Both made 39,019,384 proposals in 1,148 passes.

| Interval or resource | Before | Final |
| --- | ---: | ---: |
| Whole turn | 78.47 s | 61.15 s |
| First job allocation | 6.00 s | 5.98 s |
| Reservation pay | 5.08 s | 5.33 s |
| Refill requests | 17.81 s | 7.50 s |
| Refill service limits | 0.012 s | 0.013 s |
| Refill grants and reload | 15.73 s | 7.54 s |
| Refill commit | 0.005 s | 0.005 s |
| **Four refill intervals** | **33.56 s** | **15.06 s** |
| Cumulative managed allocation | 5,118 MB | 5,415 MB |
| Peak process working set | 623 MB | 657 MB |

The reduction was 55% for the four refill intervals and 22% end to end. Most of the gain came from reusing road paths. Memory use rose on this smaller case. The district had very little job exchange work (about 3 ms).

Both reached 2021 after 30 updates and **remained unsettled**. Both reported 1.8354653798366481e-9 queued and outstanding, zero held, zero residual offers, zero deferred and 114,029.67519235704 unmet shopping visits. The planner estimates demand and queues. It does not physically load journeys or measure stranded vehicles. Independent empirical validation remains open.

The game built with no warnings or errors and 57 selected tests passed. [TurnStorageTests](../../../tests/TurnStorageTests.cs) runs the same developing turn with managed and forced mapped storage and checks equality. A separate local comparison with the base revision on a 25-block reference city matched both the first turn (eight updates) and the next with prior prices (seven updates). [Fingerprints](../../../tests/OutcomeFingerprint.cs) cover city state, development, hiring, shopping and directed costs, excluding elapsed time and the parameter record. Free employment and opportunity catchments also matched.

### Inputs and code

| Input or source | SHA256 |
| --- | --- |
| City | `2AE56A628D6CB2F7B3466C90B72A61CAB760D80A59DEA540893150006DB7D177` |
| Library | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| District | `431CACA51D68A8A9B1EC262D5C4E5D8B72822CC2066F7A6429DB45FC04EF9A5D` |
| Before this study | `d49dcbb6a7f87551ad75e14d522d74a9086b8b61d7d58b13560e9af622b6bcf9` |
| Faster bidding and road paths, in-memory history | `ee168831829813e3932dd176187afd03c11c61f60c58d21899673b456d1df7b2` |
| With tier files | `d5c1cfd200313dfa6da71e5418c0caee561aba2f4b4d5aa158e059cd4c4a3d6a` |
| Final with shared road offers | `20e1e193ad0fed5d0b4498d1ef4e854a8bb7ccd8dcd67e617d26adf7aaf6de1a` |

Code hashes cover Model and Io sources before instrumentation. Local evidence under `tools/la-preview/out` includes `routing-full.log`, `bids-before.log`, `bids-full.log`, `bids-stored-full.log`, `bids-shared-full.log`, `bids-stored-district.log`, `bids-tests.log` and `employment-parity`. Use the commands in the [benchmark README](README.md) to reproduce city measurements.
