# Step 4 · Selective transport area aggregation

15 December 2026 · [GP-177](../../traffic/validation/scenarios.json) · Model 1.9.0 · working tree based on `a40efef`

## What should merge?

The [fixed matrices](03-directional-transfers.md) use squares two blocks wide. Joining four squares can turn boundary roads into local streets, saving priority queue work on every detour search. The price is a potentially larger matrix. A parent with many crossings can connect each exit to many more entrances and internal access points than its children did.

[TransferAreas](../../../src/Model/TransferAreas.cs) builds a transport quadtree from occupied squares, independent of the economic grid. It considers aligned parents four, eight and sixteen blocks wide. Each parent competes against the best partition already found below it. A merge must remove an explicit crossing, avoid increasing the estimated number of matrix cells, and reduce the estimated work. Ties keep the children. The final partition can contain several sizes.

The planner never hides highways, ramps, connectors, wider arterials or bridges identified on the road skeleton. It counts physically disconnected components separately. For estimating size only, it treats local streets as undirected. That gives an upper bound on the number of cells when some directions are unavailable. The [matrix compiler](../../../src/Model/DirectionalTransfers.cs) still checks each original directed road, turn price and closure. An estimated connection cannot create a route.

### Selection cost

For each connected component inside an area, let E be the number of outgoing boundary roads, I the incoming boundary roads, A the distinct access nodes, G the number of parcel references to those nodes, L the internal roads plus incoming roads, R the full graph's road count and Q the total number of active destination searches across both peaks. Define D(n) as the number of bits in a positive integer, with D(0) = 1.

```text
Estimated cells = E × (I + A)
Global search work = Q × (estimated cells + E × D(R))
Local search work = 2 × (E + G) × L × D(L)
```

The first term counts cell checks plus an allowance for queue operations. The second charges local compilation and terminal searches in both directions. The planner sums the two estimates over components. These are engineering estimates, not measured seconds. Counting every access reference also charges inactive parcels and can overstate local work. No formula changes travel times, wages or eligibility.

Selection runs once per solve at the first adaptive detour decision. Both peaks share boundaries, then compile separate matrices using their own prices. Only selected areas need priced columns. Each selected path expands to the original roads and turns. Shared service, storage, work grants, shopping and spillback still use the detailed network. New solves rebuild the hierarchy, including after road or access edits.

## Acceptance and checks

The review target is at least 10% lower combined selection, compilation and query time than the fixed grid on the LA sample and dense district. All comparisons retain fractional hiring, spillback, adaptive routes, the ordinary cold opening and live shopping feedback. At frozen prices require identical access and daily eligibility and at most 0.000001 s difference per leg. Equal-price route changes are diagnostic. For live outcomes check final eligibility, settlement, employment, mean daily commute and served shopping. The predeclared review ranges are 0.1% for employment and served visits and one second for mean commute.

* A sparse ring spanning four base squares merges to one eight-block area. Two neighbouring junctions with eight separate exits each stay split. The estimated and compiled cell counts agree on that bidirectional graph.
* Managed and mapped trees cover asymmetric prices, shared access, disconnected sites and a closed movement. The signal and road resource tests keep a common 600 vehicle-equivalent exit limit for 650 requests in a ten-minute bin, leaving 50 pending.
* The live bridge edit starts with zero crossing hires. Adding the missing exit restores crossing hires, rebuilds both matrices from one fresh partition and preserves every final eligibility classification against the detailed control.

## Full LA opening sample

The 2019 graph contains 47,962 nodes, 122,490 directed links and 5,638 economic areas. The transport partition shrank from 4,597 occupied squares to **3,092 areas**. It retained 2,831 two-block areas and selected 157 four-block, 65 eight-block and 39 sixteen-block areas. Of the candidate parents that removed a crossing, 1,085 were rejected because they would increase the estimated cell count.

The planner used the expected workload of 5,400 active home and 5,266 active job roots. The actual diagnostic searched 96 evenly spaced roots per direction, once each, at zero added delay. It checked all possible origins against the detailed search. Selection and both matrix compilations are charged in full to those 192 queries.

| Metric | Fixed two-block grid | Selected areas |
| --- | ---: | ---: |
| Explicit exit roads per peak | 35,726 | 29,778 |
| Crossing cells per peak | 238,617 | 210,983 |
| Internal access cells per peak | 131,192 | 139,049 |
| Total cells per peak, estimate and actual | 369,809 | 350,032 |
| Local links settled during compilation | 1,800,418 | 2,047,114 |
| Terminal links settled | 12,965 | 17,400 |
| Explicit links settled during queries | 6,857,088 | 5,717,376 |
| Detailed links retained after expansion | 3,600,851 | 3,603,039 |
| Selection | — | 0.1259 s |
| Compilation for both peaks | 0.7334 s | 0.6993 s |
| Queries including expansion | 3.5779 s | 3.2637 s |
| **Combined** | **4.3113 s** | **4.0889 s** |
| Cumulative managed MB for these stages | 115.867 | 118.099 |

Removing 16.6% of explicit crossings reduced the cell count by only 5.3%. Larger areas connect more internal origins to each remaining exit. Query time fell 8.8%, with a **5.2% saving including setup**. The detailed search took 8.7059 s, settled 23,506,560 links and allocated 526.992 MB. The 53.0% saving against that baseline includes the work from [step 3](03-directional-transfers.md).

Across 1,082,304 reachable directed prices, the largest difference from the detailed search was 7.28 × 10⁻¹² s. All 9,216 sampled daily classifications agreed, including 5,403 feasible pairs with parking. There were 227,276 different morning paths and 268,979 different return paths at effectively equal prices. These leg counts include unassigned opportunities.

The diagnostic stopped before the market. The full process after loading took 172.549 s including graph preparation and audits, allocated 5,841.5 MB cumulatively and peaked at 2,847.0 MB resident memory. Focused tests overlapped part of graph preparation. No full-city feedback, queue, shopping, settlement or complete turn result was measured.

## Live district checks

The [paired study](../../../tools/la-preview/benchmark/TransferStudy.cs) ran all three methods at the detailed preview's first adaptive detour prices. Each pass included every active destination in both directions. The table gives counts per pass and times summed over three repeats. Query times include expansion. Path comparisons and the subsequent market are outside these times.

| Metric | Suburban | Dense |
| --- | ---: | ---: |
| Active searches per pass | 93 | 592 |
| Fixed → selected areas | 49 → 48 | 81 → 74 |
| Exit roads per peak | 316 → 314 | 848 → 818 |
| Cells per peak | 3,288 → 3,288 | 13,284 → 13,188 |
| Explicit links settled | 29,016 → 28,830 | 500,240 → 482,480 |
| Detailed search | 0.3283 s | 1.4869 s |
| Fixed compilation + queries | 0.0458 + 0.1968 s | 0.0566 + 0.8191 s |
| Selected planning + compilation + queries | 0.0251 + 0.0456 + 0.2012 s | 0.0159 + 0.0470 + 0.8056 s |
| **Combined fixed → selected** | **0.2426 → 0.2719 s** | **0.8757 → 0.8685 s** |
| Managed MB, detailed / fixed / selected | 9.793 / 5.181 / 5.066 | 164.811 / 38.950 / 38.807 |

The suburban partition chose one four-block area and the dense partition chose three. The rest stayed two blocks wide. All 2,162 suburban and 87,612 dense active daily pairs were feasible at these prices. Access, leg prices and eligibility agreed exactly. The dense district changed nine outward and four return paths compared with detailed searches. The suburban district changed none.

### Effects on residents

One separate cold preview per district used the selected matrices throughout feedback. Each reproduced the corresponding fixed-area preview fingerprint from [step 3](03-directional-transfers.md#sha-256-records). Both fresh detailed control fingerprints also matched that record. The two methods agreed at the precision below.

| Outcome | Suburban | Dense |
| --- | ---: | ---: |
| Feedback updates | 8, settled | 30, unsettled |
| Assigned workers | 32,872.893 | 399,649.504 |
| Unmatched / unresolved | 72,655.948 / 0 | 33,026.019 / 21,150.200 |
| Mean reviewed daily commute | 1,082.555 s | 1,333.324 s |
| Served / unmet shopping visits | 32,754.181 / 30,563.124 | 158,390.334 / 113,905.100 |
| Changed final eligibility / pairs checked | 0 / 2,304 | 0 / 88,804 |
| Sum of absolute assignment changes, workers | 1.80 × 10⁻¹¹ | 5.00 × 10⁻⁹ |
| Mean absolute leg differences summed, weighted by detailed assignment | 3.82 × 10⁻¹² s | 2.15 × 10⁻¹¹ s |
| Maximum outward / return / shopping differences, seconds | 1.49 × 10⁻¹¹ / 4.89 × 10⁻¹² / 1.09 × 10⁻¹¹ | 7.21 × 10⁻⁷ / 3.19 × 10⁻¹⁰ / 3.84 × 10⁻¹⁰ |

The detailed and experimental assignments differed slightly in floating-point arithmetic. The dense district lost 39 positive pairs and gained 27, together representing less than 4 × 10⁻¹⁷ workers. Both districts had zero departures, all assigned workers strictly below 90 minutes, and zero held demand, deferred offers and metering residual at review. Reviewed pending demand was queued and below 5 × 10⁻⁹ vehicle-equivalents in each case. The dense preview flagged 58 blocked roads. These are planning estimates. No physical journeys were loaded. Independent empirical accuracy remains unmeasured.

The experimental previews took 4.143 s suburban and 65.525 s dense after loading, allocating 231.372 and 4,749.662 MB respectively. Recurring route updates took 0.128 and 2.684 s and observations took 0.067 and 1.355 s. The two-preview processes allocated 491.6 and 9,905.5 MB cumulatively and peaked at 255.7 and 836.7 MB resident. A build overlapped part of dense feedback and tests overlapped part of the detailed replay, outside the paired search timings. Use the paired measurements for speed comparisons. The process totals include diagnostics.

## Decision

Keep selective aggregation **opt-in**. It passed the access and outcome checks. Savings over the fixed grid missed the 10% target on both LA (5.2%) and the dense district (0.8%). The suburb took 12.1% longer, an extra 9.8 ms per pass. These short timings are sensitive to runtime noise. Fewer boundaries help, but paths still expand onto the detailed network and recurring feedback still traverses it. Keep equal-time route changes diagnostic and focus on their effects on residents.

For step 5, first measure shopping travel times, available alternatives and unmet visits where nearby shops fill up. A shopping cutoff requires a separate gameplay decision. Leave the daily work budget specific to employment.

## Reproduce

Run separately in the project root. Each benchmark uses isolated input files and a 600-second cancellation guard. The metropolitan sample stops before the market. Each district comparison runs the experimental preview first, then a fresh detailed preview with three audits at the same live detour prices. The order of the three query methods rotates by root and repeat. Process totals include both previews.

```powershell
$city = "data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json"
$run = "tools/la-preview/benchmark/run.py"
dotnet test tests/Megablock.Tests.csproj -c Release --filter "FullyQualifiedName~TransferAreaTests|FullyQualifiedName~DirectionalTransferTests"
python $run --preview --merge-areas --transfer-sample $city
python $run --preview --merge-areas --transfer-compare --fingerprint --suburban $city
python $run --preview --merge-areas --transfer-compare --fingerprint --district $city
```

The game project built with zero warnings and errors. All 92 selected live and analytical checks passed, including 14 focused transfer cases, the existing sparse and bounded experiments, supply, storage, route compilation and registry validation.

Local Release runs used .NET 8.0.34 X64, a single solver thread and 144 ten-minute bins. No saves were committed. The city, library, district inputs and outcome SHA-256 values match the [step 3 records](03-directional-transfers.md#sha-256-records). The district harness added repeat audits after the LA sample with unchanged model and IO code.

| SHA-256 record | Digest |
| --- | --- |
| Model and IO | `7c10794667edaaf94c85f575c53592be989c0e96bf61c76e7c479bf4cccfc899` |
| LA sample benchmark DLL | `3A8C29BD623E93FED804A2F4F246EBD20640B8E4BEA86AAA634CEDA05F07810C` |
| District benchmark DLL | `A46C623E9D8B30CD3A14D4E62B22882B0EA4B48D951A843A1DC21B5F71695338` |
