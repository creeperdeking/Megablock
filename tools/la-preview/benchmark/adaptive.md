# Adaptive simulation areas on Los Angeles 2019

In City simulation, choose **Fractional + spillback + adaptive routes** and **Adaptive preview · Experimental**. Selecting a coloured area identifies its original blocks or the quarter of its parent. Click **Cancel** to stop. Use the ordinary preview for block edits. Next turn recalculates at the original placement resolution.

The experiment runs the developing turn through employment, adaptive routing, shared road capacity, shopping feedback, economic monitoring, independent review, housing and the development proposal. It produces area estimates. The game refuses to commit them. Distributing post-turn housing, wages, rents and business changes back to individual properties would require local capacity and history checks. No aggregate stock, new street or area report is saved.

## Geographic model

[AdaptiveGrid.cs](../../../src/Model/AdaptiveGrid.cs) rebuilds the [atlas partition](../quadtree/README.md) from live sites. The map must use aligned 768 m squares. Check up to sixteen actual members in each 4×4 square, descending to 2×2 and then 1×1 if the parent fails. Empty land contributes nothing. Require at least two members, fewer than 10,200 residents plus active jobs combined, at most 3,200 of each per member, and at most 600 s between every ordered pair. Search the real directed roads out to that radius. The test includes both access times, can leave the square, and cannot use closed links. Differing housing completion ratios or existing home divisions prevent pooling because a single stock cannot represent them exactly.

A site strictly above 10,200 becomes four 384 m squares with equal fractional quantities. Keep its saved borders, highways and ramps. Add one north–south and one east–west local street with one lane each way. Each quarter has its own access points. No density estimate within the original tile is available.

**Costs.** The atlas uses unparked access for merge eligibility. Live parking uses 50 s of circulation per connector or within a single block, halved for a quarter. Within a merged area take the mean of ordered free-flow member trips weighted by residents plus jobs at both ends, including same-site trips, using equal weights when all sites are empty. Internal travel adds time but does not put flow on individual links. External trips use the original access points of the member with the lowest weighted mean two-way road time, plus half that mean per connector. This keeps a real road entry and approximates access to it. It can concentrate traffic, change hiring near the 5,400 s daily boundary and change parking availability. Any proposed worker exclusion is rechecked against the detailed gates. If one member has a feasible compatible commute the whole affected tier stays.

**Accounting.** [AdaptiveTurn.cs](../../../src/Model/AdaptiveTurn.cs) sums actual members, including worker and job counts by qualification, office and retail profiles, home mix, usable floor, parking, population bins and projected vital changes. It applies local density to design quantities once. Shares are recomputed from counts. Parking and land area exclude holes. Merged and quarter sites have fresh market histories. Pooling can change household formation, parking competition, local wages and development decisions. Use the opening scenario for comparisons. Measured traffic and empirical LA calibration remain unavailable.

## Measurement protocol

Use the paired [commands](README.md) separately. Each observation is one instrumented Release process on .NET 8.0.34 x64, with a scratch copy of the input. Clock from snapshot construction through development, including grid construction, excluding load, compilation, UI, archive and commit. The earlier full regular-grid benchmark would have included an in-memory commit but never reached it. Allow 30 updates and a separate review, 144 ten-minute bins, shopping feedback, demographic pause, 90 minutes per workday including the return. Report settlement independently of completion. The full runs request cooperative cancellation at 600 s and have an available-commit guard. Cumulative managed allocations count repeated allocations. Peak working set includes file-backed pages. Neither quantity is a direct measure of live managed data.

The expectation is lower metropolitan cost where merges dominate, with possible regressions where dense blocks split. Success requires a full LA turn below 600 s. See [GP-157](../../../docs/traffic/validation/scenarios.json) and [the deterministic tests](../../../tests/AdaptiveGridTests.cs) for the separate inventory, access and non-publication checks.

## Findings

**The metro run missed the ten-minute target.** The grid reproduced the offline opening counts in 10.04 s including the street graph. It converted 12,726 originals into 446 areas of side four, 1,730 of side two, 3,226 singles and 236 quarters from 59 dense originals. This preserves 16,653,561.445 residents and 6,260,739.788 active jobs. The graph grew from 47,273 nodes and 120,674 directed links to 47,956 and 122,394. One directed double table fell from 1,295,608,608 to 254,296,352 bytes.

| Full LA opening, cumulative seconds | Regular | Adaptive |
| --- | ---: | ---: |
| Graph and shortest paths ready | 170.88 | 112.64 |
| Free assignment complete | 216.30 | 134.69 |
| First market staffing | 253.45 | 147.55 |
| Opening shopping allocation | 276.62 | 155.26 |
| Fifth tier bidding and exchanges complete | 587.78 | 302.23 |
| Fifth payroll complete | Unfinished | 311.35 |
| Cooperative cancellation | 600.11 | 600.10 |

Through the fifth hiring tier the cumulative proposal count fell from 1,150,391,519 to 388,014,199. Through cancellation the regular and adaptive processes peaked at 8,201 and 6,285 MB working set and allocated 43,939 and 22,422 MB cumulatively. Neither reached the first congestion pricing pass. Queue, held, outstanding, deferred, unmet demand, settlement and total runtime for LA remain unmeasured. These are elapsed times on different runs of the same input, with variable machine load. They do not measure an end-to-end speedup.

The adaptive opening spent 37.24 s on proposed corridor loads, 51.90 s on limits, 6.31 s on accepted offers, 42.20 s on accepted loads and 45.27 s on grants. A further 77.28 s elapsed in the first refill request pass before cancellation. These completed and partial intervals total about 260 s. Profile repeated outward and return path traversals in `CorridorBudget.Refill` next. Preserve per-link loads, both directions, bid order, grant limits and the independent review.

| Isolated crop | Areas | Seconds | Updates | Settled | Peak MB | Cumulative MB |
| --- | ---: | ---: | ---: | --- | ---: | ---: |
| Lower density, regular | 140 | 7.44 | 8 | Yes | 444.5 | 729.5 |
| Lower density, adaptive | 48 | 4.09 | 8 | Yes | 225.3 | 293.4 |
| Dense, regular | 253 | 120.25 | 30 | No | 652.3 | 5,414.5 |
| Dense, adaptive | 298 | 159.49 | 30 | No | 683.9 | 8,221.0 |

The lower-density crop kept all 488 nodes and 1,246 links. Both runs had 211,057.682 residents, 105,528.841 workers, 32,872.893 jobs filled, zero departures, 32,754.181 served visits and 30,563.124 unmet. Mean daily commute rose from 1,076.43 s to 1,082.55 s. All measured commutes were below 90 minutes. Elapsed time fell 45%.

The dense crop split 26 sites and pooled only 44 originals into 11 groups. Proposals grew from 39.02 to 62.36 million. Elapsed time rose 33%. Unmet shopping fell from 114,029.68 to 113,597.56 in the two unsettled estimates. All four completed runs had zero held stock, deferred demand and residual offers, with less than 2.1e-9 queued and outstanding. Both crops lose outside opportunities. Neither represents the regional economy.

Local logs under `tools/la-preview/out` are `bids-shared-full.log`, `adaptive-full.log`, `regular-district.log`, `adaptive-district.log`, `regular-suburban.log` and `adaptive-suburban.log`.

## Inputs

- Base revision `5faef49` plus local work. SHA256 covers Model and Io sources before instrumentation.
- City `2AE56A628D6CB2F7B3466C90B72A61CAB760D80A59DEA540893150006DB7D177`
- Library `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3`
- Lower-density district `5AD1D3B03181B731405840BD07B8560E8A858B1964AA75B90B75ACF15AAE5366`
- Dense district `431CACA51D68A8A9B1EC262D5C4E5D8B72822CC2066F7A6429DB45FC04EF9A5D`
- [Prior full regular grid](bids.md) and regular dense crop `20e1e193ad0fed5d0b4498d1ef4e854a8bb7ccd8dcd67e617d26adf7aaf6de1a`
- Dense adaptive crop `6ebdb5d496c04f3fd45651236dba056a08a523bc031959afa85390e1b5b36008`
- Full adaptive and suburban pair `26391be991671ff9c3c112aa55a7f48758091ca32f471683a239bc970c0cf52c`. This adds a commit guard and protection for previously subdivided homes. The LA opening has no such homes.
