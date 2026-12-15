# Los Angeles turn memory study

14 December 2026 · [How to run](README.md) · [Baseline](results.md)

**The full opening now fits. The full turn has not completed within ten minutes.** The performance target is under 600 seconds from pressing Next turn to a completed turn on the 12,726-block opening. The command-line benchmark measures only the calculation and in-memory commit. A pass there would still need an end-to-end check including the archive and UI.

## What was measured

One run per implementation on the same Los Angeles 2019 opening. Both used the live developing calculation, fractional hiring, spillback, adaptive routes, shopping feedback, paused demography and the existing 30-update limit. Each price would cover 144 ten-minute bins. Neither full-map run reached pricing. The city's traffic, economic and development outcomes remain unmeasured.

| Interval or metric | First compact implementation | Timed implementation |
|---|---:|---:|
| Load outside timer | 13.72 s | 12.74 s |
| Snapshot | 0.89 s | 0.96 s |
| Road graph | 26.66 s | 4.15 s |
| Network key and table setup | 0.60 s | 0.65 s |
| Junctions and all destination searches and policies | 466.85 s | 367.40 s |
| Departure screening and parking | 4.29 s | 2.97 s |
| Cumulative through parking | 499.29 s | 376.14 s |
| Initial free-flow job assignment | Outside scope | 223.98 s, interrupted |
| Peak process working set through measured endpoint | 1,463 MB | 3,944 MB |
| Cumulative managed allocations through endpoint | 38,891 MB | 13,965 MB |

The first run used `--routes-only`. The second used `--ten-minutes` and stopped at 600.12 s. Both compiled 47,273 road nodes and 120,674 directed links. The second run's first three job tiers generated 49,310,687 initial offers each. Twelve recorded allocation iterations generated 161,458,749 proposals. Generating offers took 108.71 s and accepting them took 11.68 s within the unfinished assignment. Cumulative allocation includes reclaimed objects. The measured peaks cover different endpoints. Builds and tests ran during portions of both measurements. Treat the times as indicative.

## Changes and remaining limits

- [TravelTable](../../../src/Model/TravelTable.cs) keeps one directed free-flow table and uses its transpose for returns. Repriced directions stay independent. The historical binary format remains unchanged.
- [PackedPolicies](../../../src/Model/AccessRoutes.Packed.cs) stores one bit for each possible continuation or parcel entry, plus the ordered list of reachable nodes. A traversal reconstructs equal-path probabilities in the original order and precision. The timed run stored 1,473,199,300 bytes of policies and 1,295,608,608 bytes of travel times. Their combined **2.58 GiB** is about 86% smaller than the original 18.69 GiB estimate. The original size was extrapolated from a 256-destination sample.
- The second implementation reuses route-search buffers and writes choices during compilation. Perimeter checks filter by frontage line. The graph builder reads the parcel access list once.
- [AssignmentRows](../../../src/Model/AssignmentRows.cs) indexes one origin at a time and records insertion order for worker exchanges. Large proposal lists use temporary batches until all demand is known. Every proposal still faces the same frozen capacity test.
- [WorkNetwork](../../../src/Model/WorkNetwork.cs) shares direct destination trees across peaks, retains separate detours and stores history only for worker origins and job destinations. [WorkTree](../../../src/Model/WorkTree.cs) drops unused branches. The live method uses six doubles plus flags per directional pair. With the opening's 11,427 worker origins and 9,627 job destinations, the two sets of leg values would occupy 9.84 GiB plus flags, with 2.46 GiB for prior costs and shares. These are size estimates before screening. The full-map run did not reach these allocations.
- At 3,072 blocks the game switches to private, temporary file storage for large tables and trees. Files are marked for deletion on close. Views can remain live while a result or reusable route cache references them. This trades disk space and I/O for a smaller managed heap. Full-turn peak disk and memory remain unknown. Accepted worker flows, hiring history and shopping rows can still grow with the number of eligible pairs.
- After the timed run, the final implementation also reuses policy decoding buffers, bounds the pay-limit cache to one home, sizes accepted rows from the first proposal count, transfers the final arrays directly and reuses merged totals where no behaviour sample retains them. These changes have separate regression coverage. Their full-map timing and peak memory are unmeasured.

## Completed district run

The final sources completed the [same 253-block cutout](results.md) once in 106.96 s (2019 to 2021, 30 updates and 31 prices). The earlier runs took 90.63 and 89.29 s. Cumulative managed allocations fell from 9,747.8 to 6,792.5 MB. Peak working set was 640.4 MB, within the previous 565.9–649.0 MB range. The district ran slower in this observation. Machine load varied and the comparison does not isolate a cause. The largest timed intervals were the first and second corridor refill checks, including review and merging, at 49.06 seconds combined.

The final run reproduced the earlier reported 39,019,384 proposals in 1,148 allocation iterations, 1.84 × 10⁻⁹ estimated vehicles queued, zero held, zero residual offers, zero deferred gate demand and 114,029.68 estimated unserved shopping visits. The result was still unsettled. District timing does not predict the full metropolitan turn.

## Verification

The 25-block fixture in [TurnStorageTests](../../../tests/TurnStorageTests.cs) contains shops, overlapping job and home locations and a disconnected block. The acceptance criterion is identical fingerprints across managed and forced file-backed storage for the city, growth, hiring, shopping and travel costs. Both paths passed. A separate local build of the pre-change model at `5faef4912e85df0528e9818e1d89de64b2d7df0a` produced the same five fingerprints on the same fixture. The remaining checks include asymmetric and non-finite times, alternating wage limits, donor order, proposal batches and archive round trips. The .NET game build succeeded. All 22 selected tests passed.

The LA city and library hashes match the [baseline](results.md). The active and named city files were unchanged. Release .NET 8.0.34 x64, single-threaded solver. Model and IO SHA-256 values follow.

| Run | Source hash |
|---|---|
| First compact opening | `93496ec5fd366b8708d30f76837c1d8b0213a70a3c73a8d06d06343046ca6f1b` |
| Timed LA attempt | `dce86d23cffb44a107971b155dc1d6439b7243cc4036d2fba9c18cb1d127ba22` |
| Final sources | `5820d195d0fa5d391165bedbbeb7c73dd69c9f6e334f1cc4a7e214b8b883681a` |
