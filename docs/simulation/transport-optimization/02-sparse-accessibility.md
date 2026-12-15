# Step 2 · Sparse work accessibility and route state

15 December 2026 · [GP-175](../../traffic/validation/scenarios.json) · Model 1.9.0 · local working tree based on `a40efef`

## What we tested

The hypothesis was that storing only potentially useful work pairs could cut the active work tables by at least 30% in LA. We set a second review threshold of at most 10% slower repeated observations. Both require exact results. The prototype is opt-in. The live developing turn still uses fractional hiring, spillback, adaptive routes, shopping feedback, the ordinary cold opening and prior directional expectations on a compatible warm start. The experiment keeps the full road searches so it can isolate storage changes.

## Which pairs survive

[WorkPairs](../../../src/Model/WorkPairs.cs) builds two indices after departure screening. One lists workplaces by home and the other lists homes by workplace. Positive worker and job stocks define the original rectangle. Each index keeps the original order, using a bit per position and a count before each 64-bit word. A single bid can look up its packed position without a search. A sweep visits set bits in order. A full row uses its existing positions, and a city with no removable pairs uses the rectangular path.

The screen uses both free-flow directions including access. It keeps a commute with legs of 1,800 and 3,600 seconds, an unknown bound and every potentially feasible job with zero bids. It rejects a proven 5,401 second day and a missing return. Parking availability, qualifications, current delay, pay and road grants still apply at their own stages. Every solve rebuilds the index, including after road edits.

Two details matter for exact reporting.

* A finite over-budget day cannot split across routes. During a public price update the full method takes the cheaper path for each leg. The prototype writes those same prices directly into the published table, preserving the original arithmetic. The pair needs no route history.
* A one-way journey may have a finite leg with a slowly changing route share. It keeps a reporting slot so that leg remains exact. The work screen still rejects the pair. Two missing directions require no slot.

## Travel table audit

| Consumer | Treatment |
| --- | --- |
| [TravelTable](../../../src/Model/TravelTable.cs), [WorkDirection](../../../src/Model/WorkDirection.cs), [WorkNetwork](../../../src/Model/WorkNetwork.cs) | Pack the two directional legs, route flags, observed time and previous shares. Managed rows and large delete-on-close mappings use the same positions. Private observations, share updates and grants visit retained pairs. |
| [WorkOffers](../../../src/Model/WorkOffers.cs), [refills](../../../src/Model/RefillBatch.cs) | Store one home-ordered offer, use the reverse index for morning loads and forward rows for evening loads. Keep bid order and shared corridor limits. |
| [EmploymentCandidates](../../../src/Model/EmploymentCandidates.cs), [districts](../../../src/Model/EmploymentDistricts.cs), [fractional hiring](../../../src/Model/FractionalHiring.cs) | Reprice active candidates and pack cached ordinary job weights. Rebuild willingness each tier. District geometry and actual bid prices still read shared travel tables. |
| [Independent review](../../../src/Model/CommuteOutcomes.cs), [household reporting](../../../src/Model/BehaviourReport.cs) | Reprice actual shares independently. Save a private packed snapshot of both legs instead of copying two full free-flow squares. |
| [AccessRoutes](../../../src/Model/AccessRoutes.cs), [feedback](../../../src/Model/EmploymentFeedback.cs), [parking](../../../src/Model/Parking.cs), [route trees](../../../src/Model/WorkTree.cs) | Keep legal paths, direct trees, full free-flow times and the reverse view for departures, reuse and non-work travel. A path may cross an area with excluded jobs. |
| [WorkAccess](../../../src/Model/WorkAccess.cs), [catchments](../../../src/Model/TurnAccessibility.cs), [market](../../../src/Model/Market.cs), [neutral offers](../../../src/Model/NeutralOffers.cs) | Keep published prices for office access, hypothetical locations, unrestricted comparisons and reporting. Catchments still scan all sites in order to count excluded mass. Individual costs retain uncertain and unmeasured states. The existing aggregate groups both under unknown. |
| [Traffic demand](../../../src/Model/TrafficDemand.cs), [shopping](../../../src/Model/ShoppingAllocation.cs) | Keep independent shopping times, grants and service access beyond the work budget. |

These remaining square tables and the full path trees limit the overall saving. The index itself still scans the active rectangle once and uses compact bitmaps. This experiment makes no linear scaling claim.

## Correctness checks

The [index tests](../../../tests/SparseWorkTests.cs) cover managed and memory-mapped rows, empty rows, multiple 64-bit words, gaps in site IDs, one-way access, unknown costs, a cheaper over-budget bypass, and recovery after a price falls. The [corridor and bridge tests](../../../tests/BoundedCommuteTests.cs) compare every final home and workplace catchment, every directional price including excluded jobs, shopping times, employment flows, departures, feedback rounds, expectations and independent review. An incompatible but travel-feasible job gets zero workers. A missing highway exit prevents crossing hires and opening the exit brings them back.

On the 64-block corridor the committed city, development, hiring, shopping and price fingerprints matched across two consecutive turns. Each kept 104 of 112 active pairs and settled after nine updates. Each used a fresh snapshot and committed only to an in-memory test session.

| Independent review | Cold turn | Next turn with warm expectations |
| --- | ---: | ---: |
| Assigned workers | 7,739.144 | 7,734.467 |
| Unmatched workers | 260.856 | 265.533 |
| Mean daily commute | 1,745.868 s | 1,734.069 s |
| Strictly below 90 minutes | 100% | 100% |
| Assigned above 90 minutes | 0 | 0 |
| Pending and queued | 2.23 × 10⁻¹² | 2.37 × 10⁻¹² |
| Held, deferred, metering residual | 0 | 0 |
| Unmet shopping visits | 3.69 × 10⁻¹⁸ | 9.37 × 10⁻¹⁶ |

Labour residuals were below 4 × 10⁻¹⁴. These are planning estimates. No physical journeys were loaded. Empirical accuracy remains unmeasured.

## LA opening study

The 2019 input contains 12,726 blocks, 5,638 simulation areas, 47,962 nodes and 122,490 directed links. The 5,400 positive worker sites and 5,266 job sites produce 28,436,400 pairs. **16,346,884** survived, including unassigned opportunities. There were no extra one-way reporting slots. The 16,055,369 figure in the earlier study includes parking restrictions that do not enter this index.

The index took 0.243 s to build and allocated 11.603 MB on the managed thread. These are decimal MB of numeric payload, computed from the actual row counts. The two legs use five doubles each and history uses three. The index includes both bitmaps and prefix counts.

| Work buffers | Rectangular MB | Packed MB |
| --- | ---: | ---: |
| Both legs | 2,274.912 | 1,307.751 |
| Previous cost and two shares | 682.474 | 392.325 |
| Additional index payload | 0 | 10.750 |
| **Total at observation** | **2,957.386** | **1,710.826** |
| Offer buffer when requested later | 227.491 | 130.775 |
| Private review snapshot when requested later | 508.593 | 261.550 |

The measured dimensions imply **1.247 GB less mapped numeric storage net of index payload (42.2%)** at observation. The final two rows are projections for separate later stages. This accounting excludes flags, row descriptors, offsets, alignment, allocator overhead, scratch buffers and shared tables. Mapped file sizes differ from resident memory and cumulative managed allocation.

### Measurement boundary

One Release process per layout, .NET 8.0.34 x64, single-threaded solve, 144 bins of 600 seconds. Each process ran three observations on the same detailed direct trees with zero road delays, after departures, parking and free assignment. This exercises the actual directional sweeps and observation history including cold page access. The digest pass reads the outward, return and prior total as binary64 values in active home and workplace order for every free-flow candidate. Input load, setup and digest are outside the observation timers. Other builds and tests overlapped part of route preparation, so setup and process totals are descriptive only.

| Measurement | Rectangular | Packed |
| --- | ---: | ---: |
| Observation 1 | 61.6482 s | 54.7380 s |
| Observation 2 | 53.1430 s | 50.3948 s |
| Observation 3 | 60.3987 s | 50.0735 s |
| Median | 60.3987 s | 50.3948 s |
| Managed allocation per observation | 5.880 MB | 5.880 MB |
| Road steps visited per observation | 198,097,446 | 198,097,446 |
| Digest pass | 7.7794 s | 8.8837 s |
| Process peak working set | 4,797.5 MB | 3,792.3 MB |
| Cumulative managed allocation | 5,089.7 MB | 5,094.2 MB |
| Incomplete turn including setup and digest | 338.951 s | 330.098 s |

The hashes agreed for all 16,346,884 candidate observations. The median fell **16.6%**. Total time across the three passes fell 11.4%. Three repeats in one process per layout give limited timing evidence. These runs stopped before detour construction, market feedback, shopping, queues and final review. Full LA turn time, convergence, economic outcomes and unfinished demand remain unmeasured here.

## Decision

The prototype cleared the storage and observation thresholds. Keep it available for comparisons. Before changing gameplay defaults, test a large live assignment with exclusions and congested detours. The packed morning offer reader looks up home rows by workplace. Its random access could cost more than the rectangular reader's contiguous stripes. The LA observation study did not exercise this reader.

Proceed to step 3. Both layouts still traverse the same road trees. Start with one local transfer matrix in which two legal movements share a constrained exit. Check directional times, missing turns and joint capacity against the detailed roads before testing a larger district.

## Verification and provenance

The project built without warnings or errors. All 76 selected live and analytical checks passed, including registry validation. The LA pair used one benchmark binary, run first with packing, then without. The final source also shares site indices, packs the hiring cache and freezes a compact final review. Those additions were covered by the live tests. The LA timings above belong to the observation build.

One final suburban preview with the option enabled retained all 2,162 active pairs, testing the rectangular fallback. The output hash matched the [earlier full-search control](01-bounded-commuting.md). This 48-site preview took 4.1695 s excluding input load and allocated 237.3 MB cumulatively. It settled after eight updates. Outward and return detours took 0.0631 and 0.0521 s, settling 115,506 links. The first update took 0.0153 s after construction, seven recurring updates took 0.1163 s in total, and nine observations took 0.0502 s. The independent review found 32,872.893 assigned workers, 72,655.948 unmatched, zero unresolved, mean daily commute 1,082.55 s and 100% strictly below 90 minutes. Pending and queued estimates were 4.18 × 10⁻¹¹, held and deferred were zero and unmet shopping was 30,563.124 visits.

| SHA-256 record | Digest |
| --- | --- |
| LA city | `76468F5C48C7E3CFEF785D38566723A6A6219E5BEDE5FC321B1EB357F933A664` |
| Library | `35674D3D434BDF118981C1E614439D63FC3EE5BC095A9351076FF89FF0E374B3` |
| Observation model and IO | `79d87c555f577dc77dbeed3ae33c0dfa1354fef07847fd4e2c167357d37c82c0` |
| Observation benchmark DLL | `3726D30FB4D4A9CBA28D8D31544A72FE893877EAFF19210F176C5D5183C042E4` |
| Candidate observations, both layouts | `366E90887F4A2A649C129DF29111F45BCE7B634AA510EC06FF7BF242A25EA545` |
| Final model and IO | `a293e507b75a6cb9e2685dfd156cbf49e97d34023c242d7688d72b5393101e54` |
| Final benchmark DLL | `3EFB66B78C639CC80DB57A5EFCD006738BA788AD7C137F1ED4DA5A58B12B83EB` |
| Suburban outcome | `93E8003B67D65E73A8942BB3E36C4549408840E3F16156A9C3E590F1EFCB1211` |

## Reproduce

Run the two measurements separately from the project root. Both start from the same isolated city inputs and request cancellation at 600 seconds. The observation study stops deliberately before the market. Omit `--observe-work` to run a complete preview, for example on `--suburban`. Keep `--bounded-detours` off for the storage comparison.

```powershell
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
python tools/la-preview/benchmark/run.py --preview --observe-work $city
python tools/la-preview/benchmark/run.py --preview --observe-work --sparse-work $city
python tools/la-preview/benchmark/run.py --preview --suburban --sparse-work --fingerprint $city
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~SparseWorkTests|FullyQualifiedName~BoundedCommuteTests"
```
